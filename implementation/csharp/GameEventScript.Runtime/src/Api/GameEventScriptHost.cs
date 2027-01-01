// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;
using static GameEventScript.Runtime.Vm.GesVirtualMachine.StateValue;

namespace GameEventScript.Api;

/// <summary>
/// Serial message host for native handlers and optional GameEventScript programs.
/// The portable core performs no synchronization and creates no worker threads.
/// </summary>
public sealed partial class GameEventScriptHost
{
    private const int NormalPriority = 0;
    internal const int DefaultRegisterLimit = 512;
    private readonly GesRandomGenerator _random;
    private readonly IGesRuntimeObserver? _observer;
    private readonly IGesProfiler? _profiler;
    private readonly IGesExtensionRegistry _extensionRegistry;
    private readonly IGesExternalTypeRegistry _externalTypeRegistry;
    private readonly GesRuntimeLimits _limits;
    private readonly IGesPublishSink? _publishSink;
    private readonly Dictionary<string, GesSubscriptionEntry[]> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GesSubscriptionEntry[]> _byName = new(StringComparer.Ordinal);
    private readonly GesMessageQueue _queue = new(16);
    private readonly GesContext _context;
    private GesVirtualMachine? _vm;
    private GesPendingMessage _activeMessage;
    // Host-local send IDs start at 1; 0 reports a send without an ID.
    private long _lastSendId;
    private GesSubscriptionEntry? _activeHandler;
    private bool _hasActiveMessage;
    private bool _scriptHandlerActive;
    private GesProgramInstance? _instances;
    private GesSubscriptionEntry? _nativeSubscriptions;
    private long _nextRegistrationId;
    private long _nextRegistrationOrder;
    private int _stepExecutedOpcodes;
    private int _stepProcessedMessages;
    private int _stepEmittedMessages;
    private int _stepPublishedMessages;
    private GesDiagnostic? _stepRuntimeDiagnostic;
    // Whether the active handler already reported a runtime error; its random-scope cleanup is then expected recovery.
    private bool _activeHandlerFailed;
    private int _pendingVmWarmupCapacity;
    private GesRandomGenerator.ScopeBoundary _activeRandomBoundary;

    internal GameEventScriptHost(
        GesRandomGenerator random,
        IGesRuntimeObserver? observer,
        IGesExtensionRegistry? extensionRegistry,
        IGesExternalTypeRegistry? externalTypeRegistry,
        GesRuntimeLimits? limits,
        IGesPublishSink? publishSink, IGesClock? clock = null, IGesProfiler? profiler = null, int handleCacheLimit = GesHandleCache.DefaultLimit)
    {
        _random = random ?? throw new ArgumentNullException(nameof(random));
        _observer = observer;
        _profiler = profiler;
        _extensionRegistry = extensionRegistry ?? GesEmptyExtensionRegistry.Instance;
        _externalTypeRegistry = externalTypeRegistry ?? GesEmptyExternalTypeRegistry.Instance;
        _limits = limits ?? GesRuntimeLimits.Default;
        _publishSink = publishSink;
        _clock = clock ?? new GesSystemClock();
        HandleCache = new GesHandleCache(handleCacheLimit);
        Storage = new GesStorage(_limits.MaxTransactionLog, new CallClock(this), this) { PendingLimit = _limits.MaxPendingTransactions };
        Storage.Keys.MaxKeys = _limits.MaxIdempotencyKeys;
        Storage.Keys.MaxKeysPerParty = _limits.MaxIdempotencyKeysPerParty;
        _compensationImages.MaxImages = _limits.MaxCompensationImages;
        HandleResolvers.Add(GesHandleType.TransactionTypeName, new GesHandleBinding(GesHandleType.Transaction, Storage.Log));
        HandleResolvers.Add(GesHandleType.ConflictTypeName, new GesHandleBinding(GesHandleType.Conflict, Storage.Conflicts));
        _context = new GesContext(this, _random, _limits, _extensionRegistry, _observer);
    }

    // The internal stores of the loaded Programs, the storage limit and the transaction log (specs/HostRuntime.md#storage).
    internal GesStorage Storage { get; }

    /// <summary>
    /// Creates a builder for an independent host.
    /// </summary>
    /// <returns>A new mutable builder with the portable default configuration.</returns>
    public static GesHostBuilder CreateBuilder() => new();
    /// <summary>
    /// Gets the number of logical messages waiting behind the currently active message.
    /// </summary>
    public int PendingMessageCount => _queue.Count + _startupQueue.Count + (_delayed?.Count ?? 0) + _heldCount + ChangeWorkCount;
    /// <summary>
    /// Gets a value indicating whether no message is active or queued.
    /// </summary>
    public bool IsIdle => !_hasActiveMessage && PendingMessageCount == 0 && ReportCount == 0 && !HasChangeDeadline;
    internal GesVirtualMachine? VirtualMachine => _vm;

    /// <summary>
    /// Validates and links an immutable program into this host and registers all of its handlers.
    /// </summary>
    /// <param name="program">The portable program to load. The program remains reusable by other hosts.</param>
    /// <param name="priority">The dispatch priority shared by the program's handlers. Higher values run first; equal priorities retain registration order.</param>
    /// <returns>A host-local instance handle that can detach the program.</returns>
    /// <remarks>
    /// Loading is atomic. When initialization needs a queue slot, capacity is checked before any host
    /// registration or VM preparation. A full queue rejects loading with the link diagnostic
    /// <c>link.initializationQueueFull</c>; the unchanged host can retry after pending messages are processed.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The initial start failed, or loading was called reentrantly from startup or script execution.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="program"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesProgramFormatException">Thrown when the program is structurally or semantically invalid.</exception>
    /// <exception cref="GesDynamicLinkException">Thrown when runtime bindings are unavailable, the program exceeds host limits, or its initialization cannot fit in the queue.</exception>
    public GesProgramInstance Load(GameEventScriptProgram program, int priority = NormalPriority)
    {
        if (_starting || _executingScript || _startResult is { State: not GesStartState.Ready })
            throw new InvalidOperationException("Loading is not allowed during initialization, script execution, or after a failed start without a reset.");
        _ = program ?? throw new ArgumentNullException(nameof(program));
        program.EnsureValid();
        var maxRegisterCount = Math.Min(
            ushort.MaxValue,
            _limits.MaxRegisterValues > 0 ? _limits.MaxRegisterValues : DefaultRegisterLimit);
        var maxCallStackDepth = Math.Min(ushort.MaxValue, Math.Max(0, _limits.MaxCallDepth));
        if (program.RequiredRegisterCount > maxRegisterCount)
        {
            throw LinkError(
                GesDiagnosticCodes.LinkRequiredRegisterCountExceeded,
                $"Program requires {program.RequiredRegisterCount} registers but the host limit is {maxRegisterCount}.",
                program);
        }

        if (program.RequiredCallStackDepth > maxCallStackDepth)
        {
            throw LinkError(
                GesDiagnosticCodes.LinkRequiredCallStackDepthExceeded,
                $"Program requires call-stack depth {program.RequiredCallStackDepth} but the host limit is {maxCallStackDepth}.",
                program);
        }

        var declared = DeclareStores(program);
        GesLinkedProgram linked;
        try
        {
            linked = new GesLinkedProgram(program, _extensionRegistry, _externalTypeRegistry, HandleResolvers);
            foreach (var (typeName, _) in linked.ChangeRequestHandlers)
            {
                if (Storage.IsInternal(typeName) || Storage.Store(typeName) is not { } store)
                    throw LinkError(GesDiagnosticCodes.LinkInvalidChangeRequestHandler, $"The host has no source for '@{typeName}' that takes change requests.", program);
                if (store.ReadOnly && _changeParticipants?.ContainsKey(typeName) != true)
                    throw LinkError(GesDiagnosticCodes.LinkInvalidChangeRequestHandler, $"The source of '@{typeName}' is read only and the host has no participant for it.", program);
            }

            if (IsMessageQueueFull)
            {
                for (var index = 0; index < linked.Handlers.Length; index++)
                {
                    if (!GesSystemEndpoints.IsInitializationName(linked.Handlers[index].Signature.Name)) continue;
                    throw LinkError(GesDiagnosticCodes.LinkInitializationQueueFull, "The host message queue has no capacity for program initialization.", program);
                }
            }
        }
        catch
        {
            ForgetStores(declared);
            throw;
        }

        _vm ??= new GesVirtualMachine((ushort)maxRegisterCount, (ushort)maxCallStackDepth) { ModelChecks = ModelChecks, HandleCache = HandleCache };
        if (!_vm.PrepareCapacity(linked))
            _pendingVmWarmupCapacity = Math.Max(_pendingVmWarmupCapacity, linked.RequiredRegisterCapacity);

        var registrationId = NextRegistrationId();
        linked.Profiler = _profiler?.CreateProgramProfiler(program);
        var instance = new GesProgramInstance(this, registrationId, program, linked, ++_loads);
        var initialization = new List<GesSubscriptionEntry>();
        // Handlers of one signature follow each other and are registered together, because each registration copies those before it.
        var group = new List<GesSubscriptionEntry>();
        for (var index = 0; index < linked.Handlers.Length; index++)
        {
            var handler = linked.Handlers[index];
            var entry = GesSubscriptionEntry.ForScript(instance, handler, priority, _nextRegistrationOrder++);
            if (GesSystemEndpoints.IsInitializationName(handler.Signature.Name))
                initialization.Add(entry);
            else
            {
                if (group.Count > 0 && !group[0].SharesRegistration(entry)) Register(group);
                group.Add(entry);
            }
        }

        if (group.Count > 0) Register(group);
        instance.NextRegistration = _instances;
        _instances = instance;
        ChangeHandlers();
        if (initialization.Count > 0)
        {
            var message = GameEventScriptMessage.CreateInitialization();
            instance.Initialization = Sort(initialization.ToArray());
            // No host callbacks occur between the capacity check and this initialization enqueue.
            var pending = new GesPendingMessage(message, instance.Initialization, [], ++_lastSendId, instance);
            _idleSinceMicroseconds = null;
            if (IsReady) _queue.Enqueue(pending);
            else _startupQueue.Enqueue(pending);
        }

        else if (IsReady) instance.StartResult = new(GesStartState.Ready);
        return instance;
    }

    // Declares the internal store of each `handle` of the Program, roots before the types keyed by them, and returns the
    // names of the stores it created, which a failed Load takes back. A type another loaded Program declared with the
    // same hash shares its store.
    private List<string>? DeclareStores(GameEventScriptProgram program)
    {
        List<(string Name, GesStoreTypeLayout Layout)>? pending = null;
        foreach (var bind in program.Bindings.Entries)
            if (bind.Kind == GesBinaryBindKind.StoreType)
                (pending ??= []).Add((program.StringConstants.Resolve(bind.Name), GesStoreTypeLayout.Read(bind.ArgumentNames)));
        if (pending is null) return null;
        List<string>? created = null;
        try
        {
            while (pending.Count > 0)
            {
                var progress = false;
                for (var index = 0; index < pending.Count; index++)
                {
                    var (name, layout) = pending[index];
                    GesHandleType? root = null;
                    if (layout.Rooted)
                    {
                        var rootName = program.StringConstants.Resolve(layout.RootName);
                        if (!HandleResolvers.TryGetValue(rootName, out var rootBinding))
                        {
                            if (pending.Exists(item => item.Name == rootName)) continue;
                            throw LinkError(GesDiagnosticCodes.LinkMismatchedStoreType, $"The internal handle type {name} is keyed by {rootName}, which no Program declares.", program);
                        }

                        // An external root links through the Program's HandleType binding, which checks its schema hash.
                        root = rootBinding.Type;
                    }

                    pending.RemoveAt(index--);
                    progress = true;
                    var key = layout.Parted || !layout.Rooted ? layout.Key(layout.Parted) : default;
                    var type = GesHandleType.CreateInternal(name, program.StringConstants.Resolve(layout.StateName), key, root, layout.Parted);
                    if (HandleResolvers.TryGetValue(name, out var existing) && existing.Resolver is not GesInternalStore { Type.IsInternal: true })
                        throw LinkError(GesDiagnosticCodes.LinkMismatchedStoreType, $"The handle type {name} has a resolver of the host and cannot be declared internal.", program);
                    // The validator knows only the store's own key; the root's key is known once the root is linked.
                    if (layout.EntryBytes < 8 + KeyBytes(type))
                        throw LinkError(GesDiagnosticCodes.LinkMismatchedStoreType, $"The internal handle type {name} declares fewer entry bytes than its key needs.", program);
                    var store = Storage.Declare(type, layout.Hash, layout.EntryBytes, out var made)
                        ?? throw LinkError(GesDiagnosticCodes.LinkMismatchedStoreType, $"A loaded Program declares the internal handle type {name} differently.", program);
                    if (!made) continue;
                    HandleResolvers.Add(name, new GesHandleBinding(type, store));
                    (created ??= []).Add(name);
                }

                if (!progress) throw LinkError(GesDiagnosticCodes.LinkMismatchedStoreType, "The internal handle types of the Program are keyed in a cycle.", program);
            }
        }
        catch
        {
            ForgetStores(created);
            throw;
        }

        return created;
    }

    // The bytes of a type's key at its largest: a Text 2 plus its maximum length, an integer 8; a part adds to its root's key.
    private static long KeyBytes(GesHandleType type)
        => type.Id is { } id ? KeyBytes(id) : (type.Root is { } root ? KeyBytes(root) : 0) + (type.Part is { } part ? KeyBytes(part) : 0);

    private static long KeyBytes(GesHandleKey key) => key.IsText ? 2 + key.MaxLength : 8;

    // Takes back the stores a failed Load created, newest first, so a keyed type goes before its root.
    private void ForgetStores(List<string>? created)
    {
        if (created is null) return;
        for (var index = created.Count - 1; index >= 0; index--)
        {
            HandleResolvers.Remove(created[index]);
            Storage.Forget(created[index]);
        }
    }

    private static GesDynamicLinkException LinkError(string code, string message, GameEventScriptProgram program)
        => new(new GesDiagnostic(
            GesDiagnosticPhase.Link,
            code,
            message,
            ProgramName: program.ModuleName));

    /// <summary>
    /// Subscribes a native handler to an exact message signature.
    /// </summary>
    /// <param name="message">The message name.</param>
    /// <param name="parameterNames">The ordered parameter names that form the signature.</param>
    /// <param name="handler">The synchronous native handler.</param>
    /// <param name="priority">The dispatch priority. Higher values run first; equal priorities retain registration order.</param>
    /// <returns>An idempotently removable subscription handle.</returns>
    public GesSubscription Subscribe(string message, IReadOnlyCollection<string> parameterNames, IGesNativeMessageHandler handler, int priority = NormalPriority)
        => Subscribe(GesMessageSignature.Create(message, parameterNames), handler, null, null, priority);

    /// <summary>
    /// Subscribes a native handler to an exact message signature.
    /// </summary>
    /// <param name="signature">The exact ordered message signature.</param>
    /// <param name="handler">The synchronous native handler.</param>
    /// <param name="priority">The dispatch priority. Higher values run first; equal priorities retain registration order.</param>
    /// <returns>An idempotently removable subscription handle.</returns>
    public GesSubscription Subscribe(GesMessageSignature signature, IGesNativeMessageHandler handler, int priority = NormalPriority)
        => Subscribe(signature, handler, null, null, priority);

    /// <summary>
    /// Subscribes a native handler to an exact message signature and optional tag constraints.
    /// </summary>
    /// <param name="signature">The exact ordered message signature.</param>
    /// <param name="handler">The synchronous native handler.</param>
    /// <param name="matchingTags">Tags all of which must be present, or <see langword="null"/> for no required tags.</param>
    /// <param name="withoutTags">Tags all of which must be absent, or <see langword="null"/> for no exclusions.</param>
    /// <param name="priority">The dispatch priority. Higher values run first; equal priorities retain registration order.</param>
    /// <returns>An idempotently removable subscription handle.</returns>
    public GesSubscription Subscribe(
        GesMessageSignature signature,
        IGesNativeMessageHandler handler,
        IReadOnlyCollection<string>? matchingTags,
        IReadOnlyCollection<string>? withoutTags = null,
        int priority = NormalPriority)
    {
        _ = signature ?? throw new ArgumentNullException(nameof(signature));
        _ = handler ?? throw new ArgumentNullException(nameof(handler));
        var registrationId = NextRegistrationId();
        var entry = GesSubscriptionEntry.ForNative(registrationId, signature, handler,
            GesMessageTags.Create(matchingTags),
            GesMessageTags.Create(withoutTags),
            matchArguments: true, priority, _nextRegistrationOrder++);
        Register([entry]);
        entry.NextNativeRegistration = _nativeSubscriptions;
        _nativeSubscriptions = entry;
        return new GesSubscription(this, registrationId);
    }

    /// <summary>
    /// Subscribes a native handler by message name without constraining the argument signature.
    /// </summary>
    /// <param name="messageName">The message name to match.</param>
    /// <param name="handler">The synchronous native handler.</param>
    /// <param name="matchingTags">Tags all of which must be present, or <see langword="null"/> for no required tags.</param>
    /// <param name="withoutTags">Tags all of which must be absent, or <see langword="null"/> for no exclusions.</param>
    /// <param name="priority">The dispatch priority. Higher values run first; equal priorities retain registration order.</param>
    /// <returns>An idempotently removable subscription handle.</returns>
    public GesSubscription SubscribeMessageName(
        string messageName,
        IGesNativeMessageHandler handler,
        IReadOnlyCollection<string>? matchingTags = null,
        IReadOnlyCollection<string>? withoutTags = null,
        int priority = NormalPriority)
    {
        if (string.IsNullOrWhiteSpace(messageName)) throw new ArgumentException("Message name must not be empty.", nameof(messageName));
        _ = handler ?? throw new ArgumentNullException(nameof(handler));
        var registrationId = NextRegistrationId();
        var entry = GesSubscriptionEntry.ForNative(registrationId, GesMessageSignature.Create(messageName, []), handler,
            GesMessageTags.Create(matchingTags),
            GesMessageTags.Create(withoutTags),
            matchArguments: false, priority, _nextRegistrationOrder++);
        Register([entry]);
        entry.NextNativeRegistration = _nativeSubscriptions;
        _nativeSubscriptions = entry;
        return new GesSubscription(this, registrationId);
    }

    /// <summary>
    /// Enqueues one externally received message for local dispatch only.
    /// </summary>
    /// <param name="message">The immutable message to enqueue.</param>
    /// <returns><see langword="true"/> when the host queue accepted the message; otherwise <see langword="false"/>.</returns>
    /// <remarks>The matching handler snapshot is captured when the message is enqueued. This method never invokes the publish sink or pumps the host.</remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public bool Receive(GameEventScriptMessage message)
    {
        _ = message ?? throw new ArgumentNullException(nameof(message));
        RejectRefs(message);
        if (!IsReady || message.Name.Length == 0 || GesSystemEndpoints.IsInitializationName(message.Name)) return false;
        return EnqueueMessage(message) != 0;
    }

    /// <summary>
    /// Turns the ref a handle read from a document carries into a version through the resolver of its type.
    /// </summary>
    /// <param name="handle">The handle; one without a ref is returned unchanged.</param>
    /// <returns>The handle carrying the version its resolver named for the ref, or <see langword="null"/> when the resolver returned Nothing because no such ref exists.</returns>
    /// <remarks>Messages and values passed to the host must not contain refs; see specs/HostRuntime.md#handles.</remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="handle"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesHandleException">No resolver is registered for the type, the resolver failed, or it returned no valid version.</exception>
    /// <exception cref="GesFatalRuntimeException">The resolver threw one; it is rethrown unchanged.</exception>
    public GesHandle? ResolveRef(GesHandle handle)
    {
        _ = handle ?? throw new ArgumentNullException(nameof(handle));
        if (handle.Ref.IsNothing) return handle;
        GesHandleBinding? binding = null;
        HandleResolvers.TryGetValue(handle.TypeName, out binding);
        return GesHandleStates.ResolveRef(binding, handle);
    }

    // The resolvers by handle type name: those the builder registered, the transaction log and the internal store of each
    // `handle` a loaded Program declares (specs/HostRuntime.md#storage). Linked Programs share this dictionary.
    internal Dictionary<string, GesHandleBinding> HandleResolvers { get; } = new(StringComparer.Ordinal);

    // Whether model answers are checked like Record answers (GesHostBuilder.WithModelChecks).
    internal bool ModelChecks { get; init; }

    // A ref never reaches the VM; the check runs before anything is enqueued.
    // A message that would carry an internal handle out of the host is a fault (specs/HostRuntime.md#storage).
    internal void RejectInternal(GameEventScriptMessage message)
    {
        var index = GesHandleStates.InternalArgument(message, Storage);
        if (index < 0) return;
        var label = message.Arguments.NameAt(index);
        var symbol = message.Name + "." + (label.Length > 0 ? label : index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        throw GesHandleStates.Fault(GesDiagnosticCodes.RuntimeInternalHandleOutbound, $"{symbol} holds a handle of an internal type, which never leaves the host.", symbol);
    }

    internal static void RejectRefs(GameEventScriptMessage message)
    {
        var index = GesHandleStates.RefArgument(message);
        if (index < 0) return;
        var label = message.Arguments.NameAt(index);
        throw GesHandleStates.UnresolvedRef(message.Name + "." + (label.Length > 0 ? label : index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Synchronously advances the serial host until the supplied number of script opcodes is used up.
    /// </summary>
    /// <param name="opcodeBudget">The positive scheduler budget for this call. Native handlers remain atomic and do not consume opcode units.</param>
    /// <returns>A value-type summary of work performed and the resulting host state.</returns>
    /// <remarks>A handler never pauses inside a <c>transaction</c> block, so a frame that reaches its budget there runs over it until
    /// the block ends, at most up to <see cref="GesRuntimeLimits.MaxExecutionSteps"/> of that handler. The result counts the
    /// overrun; the next frame gets the budget it is given. The caller must serialize access to a host. A handler may enqueue and change future subscriptions, but must not recursively pump this host.</remarks>
    /// <exception cref="InvalidOperationException">The host is not ready or is already executing a callback.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="opcodeBudget"/> is not positive.</exception>
    public GesExecutionResult ExecuteFrame(int opcodeBudget)
    {
        if (opcodeBudget <= 0) throw new ArgumentOutOfRangeException(nameof(opcodeBudget), "Opcode budget must be greater than zero.");
        if (!IsReady) throw new InvalidOperationException("Start the host successfully before processing messages.");
        if (_pumping || _storageCallback) throw new InvalidOperationException("A host cannot be pumped recursively.");
        _pumping = true;
        try { return ExecuteFrameCore(opcodeBudget); }
        finally { _pumping = false; UpdateIdleDuration(); }
    }

    private int RunScriptSlice(int maxSteps)
    {
        int executed;
        _executingScript = true;
        try { executed = _vm!.RunSlice(_context, maxSteps); }
        finally { _executingScript = false; }
        // Only a frame that runs over a budget near the largest one could count further.
        _stepExecutedOpcodes = (int)Math.Min((long)_stepExecutedOpcodes + executed, int.MaxValue);
        if (_initializationInstance is not null) _initializationOpcodes = (int)Math.Min((long)_initializationOpcodes + executed, int.MaxValue);
        return executed;
    }

    private GesExecutionResult ExecuteFrameCore(int opcodeBudget)
    {
        BeginStep();
        var remaining = opcodeBudget;
        var runtimeLimitReached = false;
        // A handler that resumes sees the leases of this frame.
        if (_hasActiveMessage && _leases is not null) AdvanceLeases();

        while (remaining > 0)
        {
            if (!_hasActiveMessage)
            {
                if (_leases is not null) AdvanceLeases();
                if (!_starting && ReportCount > 0) ApplyReports();
                if (!_starting && _heldArrived) ReleaseHeld();
                if (!_starting) PromoteDelayed();
                if (!_starting) ExpireChanges();
                if (!_starting && _limits.MaxProcessedMessagesPerRun > 0 && _stepProcessedMessages >= _limits.MaxProcessedMessagesPerRun && (_queue.Count > 0 || ChangeWorkCount > 0))
                {
                    _context.RecordRuntimeLimitReached(nameof(GesRuntimeLimits.MaxProcessedMessagesPerRun), "Message processing limit reached before the host became idle.", _limits.MaxProcessedMessagesPerRun);
                    runtimeLimitReached = true;
                    break;
                }
                if (!_starting && ChangeWorkCount > 0)
                {
                    ProcessNextChange();
                    _stepProcessedMessages++;
                    continue;
                }

                if (!StartNextMessage()) break;
            }

            if (_scriptHandlerActive)
            {
                remaining -= RunScriptSlice(remaining);
                // A handler never pauses inside a transaction block. No limit leaves a slice of int.MaxValue steps, so a block may
                // take several.
                while (Storage.InBlock && _vm!.State == Processing && !_context.RuntimeBudget.IsExhausted)
                {
                    _context.RuntimeBudget.EndNextSliceWithBlock();
                    _ = RunScriptSlice(int.MaxValue);
                }

                if (_context.RuntimeBudget.IsExhausted)
                {
                    _vm!.Reset();
                    CompleteActiveHandler();
                    FailInitialization(GesStartState.RuntimeLimitReached);
                    runtimeLimitReached = true;
                    break;
                }

                if (_vm!.State == Processing) break;
                if (_vm.State == Error)
                {
                    RecordRuntimeError(_vm.ErrorDiagnostic ?? CreateRuntimeDiagnostic(
                        GesDiagnosticCodes.RuntimeUnhandledFailure,
                        "The VM entered an error state without a diagnostic."));
                    _vm.Reset();
                    CompleteActiveHandler();
                    FailInitialization(GesStartState.RuntimeError);
                    if (_starting) break;
                    continue;
                }

                _vm.Reset();
                CompleteActiveHandler();
                if (_initializationInstance is not null && _context.RuntimeBudget.IsExhausted)
                {
                    FailInitialization(GesStartState.RuntimeLimitReached);
                    runtimeLimitReached = true;
                    break;
                }
                if (_initializationInstance is not null && _initializationDiagnostic is not null)
                {
                    FailInitialization(GesStartState.RuntimeError);
                    if (_starting) break;
                }
                continue;
            }

            var next = _activeMessage.NextMatching();
            if (next is null)
            {
                CompleteInitialization();
                _hasActiveMessage = false;
                _stepProcessedMessages++;
                if (_activeMessage.Timer is { } timer) CompleteTimerDispatch(timer);
                continue;
            }

            if (next.ResolvedArguments is not null)
            {
                var (argument, failure) = SkippedArgument(next);
                if (argument >= 0)
                {
                    SkipDispatch(next, argument, failure);
                    continue;
                }
            }

            StartHandler(next);
            if (next.NativeHandler is not null)
            {
                try { next.NativeHandler.Handle(_activeMessage.Message, _context); }
                catch (GesFatalRuntimeException exception) { RecordRuntimeError(exception.Diagnostic); }
                catch (Exception exception)
                {
                    RecordRuntimeError(CreateRuntimeDiagnostic(
                        GesDiagnosticCodes.RuntimeNativeHandlerFailure,
                        "Native message handler failed.",
                        GesRuntimeExceptionText.Describe(exception)));
                }
                CompleteActiveHandler();
                if (_context.RuntimeBudget.IsExhausted)
                {
                    runtimeLimitReached = true;
                    break;
                }
                continue;
            }

            try
            {
                _executingScript = true;
                _vm!.Begin(next.Instance!.LinkedProgram, _activeMessage.Message,
                    next.MatchArguments, next.EntryAddress, next.DispatchSignatureId, _context);
                _vm.SeedHandleSnapshot(_activeMessage.Snapshot);
            }
            catch (GesFatalRuntimeException exception)
            {
                RecordRuntimeError(exception.Diagnostic);
                _vm!.Reset();
                CompleteActiveHandler();
                FailInitialization(GesStartState.RuntimeError);
                if (_starting) break;
                continue;
            }
            finally { _executingScript = false; }
            _scriptHandlerActive = true;
        }

        return CreateResult(runtimeLimitReached);
    }

    /// <summary>
    /// Synchronously pumps until idle, only future messages remain, or a runtime boundary stops execution.
    /// </summary>
    /// <returns>A value-type aggregate of all internally executed frames.</returns>
    /// <remarks>The caller must serialize access to a host. No thread or task is created. Future-only work returns Waiting without sleeping.</remarks>
    /// <exception cref="InvalidOperationException">The host is not ready or is already executing a callback.</exception>
    public GesExecutionResult RunToCompletion()
    {
        var totalOpcodes = 0;
        var totalProcessed = 0;
        var totalEmitted = 0;
        var totalPublished = 0;
        GesExecutionResult step;
        do
        {
            step = ExecuteFrame(int.MaxValue);
            totalOpcodes += step.ExecutedOpcodes;
            totalProcessed += step.ProcessedMessages;
            totalEmitted += step.EmittedMessages;
            totalPublished += step.PublishedMessages;
        }
        while (step.State == GesExecutionState.Paused &&
               (step.ExecutedOpcodes > 0 || step.ProcessedMessages > 0 || step.EmittedMessages > 0 || step.PublishedMessages > 0));

        return new GesExecutionResult(step.State, totalOpcodes, totalProcessed, totalEmitted, totalPublished, step.Diagnostic);
    }

    // Whether the running handler left a random scope that refuses its sends; what a function call sends was checked before.
    private bool HasScopeFault => _call is null && _random.HasActiveScopeFault;

    internal bool EmitFromContext(GameEventScriptMessage message)
    {
        // Pumping already rejects Reset, so the hot path skips the guard.
        if (_pumping) return EmitFromContextCore(message);
        _callbackDepth++;
        try { return EmitFromContextCore(message); }
        finally { _callbackDepth--; }
    }

    private bool EmitFromContextCore(GameEventScriptMessage message)
    {
        var id = HasScopeFault ? 0 : EnqueueMessage(message, _initializationInstance is not null);
        _stepEmittedMessages++;
        if (_initializationInstance is not null) _initializationEmits++;
        _observer?.MessageEmitted(message, id, id != 0);
        return id != 0;
    }

    internal GesPublishResult PublishFromContext(GameEventScriptMessage message)
    {
        // Pumping already rejects Reset, so the hot path skips the guard.
        if (_pumping) return PublishFromContextCore(message);
        _callbackDepth++;
        try { return PublishFromContextCore(message); }
        finally { _callbackDepth--; }
    }

    private GesPublishResult PublishFromContextCore(GameEventScriptMessage message)
    {
        RejectInternal(message);
        if (_initializationInstance is not null) _initializationPublishes++;
        var randomScopeFault = HasScopeFault;
        // A publish owns its ID even without local recipients; the local entry reuses it.
        var id = randomScopeFault ? 0 : ++_lastSendId;
        var localAccepted = !randomScopeFault && EnqueueMessage(message, _initializationInstance is not null, id) != 0;
        if (_initializationInstance is not null)
        {
            if (randomScopeFault)
            {
                _stepPublishedMessages++;
                _observer?.MessagePublished(message, 0, default);
                return default;
            }
            _initializationPublications ??= new();
            _initializationPublications.Add(new(message, id, localAccepted, _initializationInstance));
            _stepPublishedMessages++;
            return new(localAccepted, false, false, !randomScopeFault && _publishSink is not null);
        }
        var attempted = !randomScopeFault && _publishSink is not null;
        var outboundAccepted = false;
        if (attempted)
        {
            try { outboundAccepted = _publishSink!.Publish(message); }
            catch (Exception exception)
            {
                outboundAccepted = false;
                _observer?.RuntimeError(CreateRuntimeDiagnostic(
                    GesDiagnosticCodes.RuntimePublishSinkFailure,
                    "Publish sink failed.",
                    GesRuntimeExceptionText.Describe(exception)));
            }
        }

        var result = new GesPublishResult(localAccepted, attempted, outboundAccepted);
        _stepPublishedMessages++;
        _observer?.MessagePublished(message, id, result);
        return result;
    }

    private void BeginStep()
    {
        _stepExecutedOpcodes = 0;
        _stepProcessedMessages = 0;
        _stepEmittedMessages = 0;
        _stepPublishedMessages = 0;
        _stepRuntimeDiagnostic = null;
    }

    private GesExecutionResult CreateResult(bool runtimeLimitReached)
        => new(_stepRuntimeDiagnostic is not null
                ? GesExecutionState.RuntimeError
                : runtimeLimitReached
                ? GesExecutionState.RuntimeLimitReached
                : IsIdle ? GesExecutionState.Completed
                : !_hasActiveMessage && _queue.Count == 0 && !_starting ? GesExecutionState.Waiting : GesExecutionState.Paused,
            _stepExecutedOpcodes, _stepProcessedMessages, _stepEmittedMessages, _stepPublishedMessages,
            _stepRuntimeDiagnostic);

    private void RecordRuntimeError(GesDiagnostic diagnostic)
    {
        var programName = diagnostic.ProgramName ?? RunningProgramName;
        var handlerName = diagnostic.HandlerName ?? RunningName;
        if (programName != diagnostic.ProgramName || handlerName != diagnostic.HandlerName)
            diagnostic = diagnostic with { ProgramName = programName, HandlerName = handlerName };
        _stepRuntimeDiagnostic ??= diagnostic;
        if (_activeHandler is not null) _activeHandlerFailed = true;
        if (_initializationInstance is not null) _initializationDiagnostic ??= diagnostic;
        _observer?.RuntimeError(diagnostic);
    }

    // The program and the signature of the running function call or handler, which diagnostics name.
    private string? RunningProgramName => _call is { } call ? call.ProgramName : _activeHandler?.Instance?.Program.ModuleName;

    private string? RunningName => _call is { } call ? call.Function.SignatureId : _activeHandler?.DispatchSignatureId;

    private GesDiagnostic CreateRuntimeDiagnostic(string code, string message, string? technicalDetails = null)
        => new(
            GesDiagnosticPhase.Runtime,
            code,
            message,
            ProgramName: RunningProgramName,
            HandlerName: RunningName,
            TechnicalDetails: technicalDetails);

    // The wall clock that `:host.now()` reads, the system's by default, and its reading for the running logical message, which the
    // first call takes (specs/HostRuntime.md#wall-clock).
    internal IGesWallClock WallClock { get; init; } = SystemWallClock;

    internal static readonly GesSystemWallClock SystemWallClock = new();
    private long _wallReading;
    private bool _wallRead;

    internal long ReadWallClock()
    {
        if (_wallRead) return _wallReading;
        _wallReading = WallClock.UnixMilliseconds;
        _wallRead = true;
        return _wallReading;
    }

    private bool StartNextMessage()
    {
        if (!(_starting ? _startupQueue : _queue).Dequeue(out _activeMessage)) return false;
        _wallRead = false;
        _initializationInstance = _activeMessage.Initialization;
        _initializationOpcodes = _initializationEmits = _initializationPublishes = 0;
        _initializationDiagnostic = null;
        _hasActiveMessage = true;
        if (_activeMessage.Timer is { } timer) StartTimerDispatch(timer);
        else if (_activeMessage.Watcher is { } watcher) StartWatchDispatch(watcher, _activeMessage.Id);
        return true;
    }

    private void StartHandler(GesSubscriptionEntry handler)
    {
        _activeHandler = handler;
        _activeHandlerFailed = false;
        _activeRandomBoundary = _context.BeginHandler();
        _observer?.DispatchStarted(_activeMessage.Message, _activeMessage.Id, handler.DispatchSignatureId);
    }

    private void CompleteActiveHandler()
    {
        // A handler that ends inside a transaction block, by a fault or a limit, ends the block without writing it.
        if (Storage.InBlock) Storage.Discard();
        var handler = _activeHandler;
        var randomFault = _context.EndRandomBoundary(_activeRandomBoundary);
        // Only this handler's own failure suppresses the scope diagnostics, not one of an earlier handler or message.
        if (!_activeHandlerFailed && !_context.RuntimeBudget.IsExhausted)
        {
            if (randomFault == GesRandomGenerator.ScopeBoundaryFault.BoundaryUnderflow)
            {
                RecordRuntimeError(CreateRuntimeDiagnostic(
                    GesDiagnosticCodes.RuntimeRandomStackUnderflow,
                    "Random scope pop crossed the active handler boundary."));
            }
            else if (randomFault == GesRandomGenerator.ScopeBoundaryFault.Unbalanced)
            {
                RecordRuntimeError(CreateRuntimeDiagnostic(
                    GesDiagnosticCodes.RuntimeRandomScopeImbalance,
                    "Random scopes were not balanced when the handler returned."));
            }
        }
        _scriptHandlerActive = false;
        _activeHandler = null;
        if (_pendingVmWarmupCapacity > 0 && _vm is not null && _vm.PrepareCapacity(_pendingVmWarmupCapacity))
            _pendingVmWarmupCapacity = 0;
        if (handler is not null) _observer?.DispatchCompleted(_activeMessage.Message, _activeMessage.Id, handler.DispatchSignatureId);
    }

    // Enqueues under a fresh send ID, or under the ID a publish reserved. Returns that ID, or 0 when nothing was enqueued.
    private long EnqueueMessage(GameEventScriptMessage message, bool initializationOutput = false, long reservedId = 0)
    {
        if (string.IsNullOrWhiteSpace(message.Name)) return 0;
        var exact = Get(_exact, message.SignatureId);
        var names = Get(_byName, message.Name);
        if (!HasMatch(message, exact, names))
        {
            if (GesSystemEndpoints.IsUndeliverableName(message.Name)) return 0;
            exact = Get(_exact, GesSystemEndpoints.UndeliverableSignatureId);
            names = Get(_byName, GesSystemEndpoints.UndeliverableName);
            if (!HasMatch(message, exact, names)) return 0;
        }

        var id = reservedId != 0 ? reservedId : _lastSendId + 1;
        if (!EnqueuePlan(new GesPendingMessage(message, exact, names, id, initializationOutput: initializationOutput ? _initializationInstance : null), initializationOutput)) return 0;
        if (reservedId == 0) _lastSendId = id;
        return id;
    }

    // Watchers, the repeats waiting for a pending change request and what a function call holds take places in the queue as well.
    private bool IsMessageQueueFull => _limits.MaxQueuedMessages > 0 && PendingMessageCount + WatchingCount + _waitingRepeats + _heldPlaces >= _limits.MaxQueuedMessages;

    // The questions of a function call that holds its sends for this host (GesContext).
    internal bool HasRecipient(GameEventScriptMessage message)
        => HasMatch(message, Get(_exact, message.SignatureId), Get(_byName, message.Name)) ||
           !GesSystemEndpoints.IsUndeliverableName(message.Name) && HasMatch(message, Get(_exact, GesSystemEndpoints.UndeliverableSignatureId), Get(_byName, GesSystemEndpoints.UndeliverableName));

    internal bool HasRoom(int reserved) => _limits.MaxQueuedMessages <= 0 || PendingMessageCount + WatchingCount + _waitingRepeats + _heldPlaces + reserved < _limits.MaxQueuedMessages;

    internal bool HasPublishSink => _publishSink is not null;

    private bool EnqueuePlan(GesPendingMessage message, bool initializationOutput)
    {
        ReplaceLatest(message.Message.SignatureId);
        if (IsMessageQueueFull)
        {
            if (initializationOutput)
                _context.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxQueuedMessages), "Initialization message queue limit reached.", _limits.MaxQueuedMessages);
            else
                _context.RecordRuntimeLimitReached(nameof(GesRuntimeLimits.MaxQueuedMessages),
                    $"Message queue limit reached. Dropped '{message.Message.Name}'.", _limits.MaxQueuedMessages);
            return false;
        }

        if (!Admit(message)) return false;
        _idleSinceMicroseconds = null;
        return true;
    }

    // Registers entries that share their registration and priority, in registration order, and empties the list.
    private void Register(List<GesSubscriptionEntry> added)
    {
        var index = added[0].MatchArguments ? _exact : _byName;
        var key = added[0].RegistrationKey;
        index[key] = index.TryGetValue(key, out var entries) ? Insert(entries, added) : [.. added];
        added.Clear();
        ChangeHandlers();
    }

    private bool Remove(GesSubscriptionEntry entry)
    {
        var index = entry.MatchArguments ? _exact : _byName;
        var key = entry.MatchArguments ? entry.Signature.SignatureId : entry.Signature.Name;
        if (!index.TryGetValue(key, out var entries)) return false;
        var updated = Remove(entries, entry);
        if (ReferenceEquals(updated, entries)) return false;
        if (updated.Length == 0) index.Remove(key); else index[key] = updated;
        ChangeHandlers();
        return true;
    }

    internal bool IsInstanceAttached(long registrationId)
    {
        for (var current = _instances; current is not null; current = current.NextRegistration)
            if (current.RegistrationId == registrationId) return true;
        return false;
    }

    internal bool DetachInstance(long registrationId)
    {
        GesProgramInstance? previous = null;
        var current = _instances;
        while (current is not null && current.RegistrationId != registrationId)
        {
            previous = current;
            current = current.NextRegistration;
        }

        if (current is null) return false;
        if (previous is null) _instances = current.NextRegistration;
        else previous.NextRegistration = current.NextRegistration;
        current.NextRegistration = null;
        RemoveInstanceRegistrations(current);
        ChangeHandlers();
        _callbackDepth++;
        try
        {
            DetachTimers(current);
            DetachWatchers(current);
            DetachSubscriptions(current);
        }
        finally { _callbackDepth--; }
        return true;
    }

    internal bool IsSubscriptionRegistered(long registrationId)
    {
        for (var current = _nativeSubscriptions; current is not null; current = current.NextNativeRegistration)
            if (current.RegistrationId == registrationId) return true;
        return false;
    }

    internal bool Unsubscribe(long registrationId)
    {
        GesSubscriptionEntry? previous = null;
        var current = _nativeSubscriptions;
        while (current is not null && current.RegistrationId != registrationId)
        {
            previous = current;
            current = current.NextNativeRegistration;
        }

        if (current is null) return false;
        if (previous is null) _nativeSubscriptions = current.NextNativeRegistration;
        else previous.NextNativeRegistration = current.NextNativeRegistration;
        current.NextNativeRegistration = null;
        return Remove(current);
    }

    private void RemoveInstanceRegistrations(GesProgramInstance instance)
    {
        var handlers = instance.LinkedProgram.Handlers;
        for (var handlerIndex = 0; handlerIndex < handlers.Length; handlerIndex++)
        {
            var handler = handlers[handlerIndex];
            if (GesSystemEndpoints.IsInitializationName(handler.Signature.Name)) continue;
            var index = handler.MatchArguments ? _exact : _byName;
            var key = handler.MatchArguments ? handler.Signature.SignatureId : handler.Signature.Name;
            if (!index.TryGetValue(key, out var entries)) continue;
            var updated = Remove(entries, instance);
            if (ReferenceEquals(updated, entries)) continue;
            if (updated.Length == 0) index.Remove(key); else index[key] = updated;
        }
    }

    private long NextRegistrationId()
    {
        if (_nextRegistrationId == long.MaxValue)
            throw new InvalidOperationException("The host registration ID space is exhausted.");
        return ++_nextRegistrationId;
    }

    private static GesSubscriptionEntry[] Get(Dictionary<string, GesSubscriptionEntry[]> index, string key)
        => index.TryGetValue(key, out var entries) ? entries : [];

    private static bool HasMatch(GameEventScriptMessage message, GesSubscriptionEntry[] exact, GesSubscriptionEntry[] names)
    {
        for (var index = 0; index < exact.Length; index++) if (exact[index].Matches(message)) return true;
        for (var index = 0; index < names.Length; index++) if (names[index].Matches(message)) return true;
        return false;
    }

    // No earlier entry stands between the added ones, because they share their priority and are the newest.
    private static GesSubscriptionEntry[] Insert(GesSubscriptionEntry[] entries, List<GesSubscriptionEntry> added)
    {
        var result = new GesSubscriptionEntry[entries.Length + added.Count];
        var target = entries.Length;
        while (target > 0 && GesSubscriptionEntry.Compare(added[0], entries[target - 1]) < 0) target--;
        Array.Copy(entries, 0, result, 0, target);
        added.CopyTo(result, target);
        Array.Copy(entries, target, result, target + added.Count, entries.Length - target);
        return result;
    }

    private static GesSubscriptionEntry[] Remove(GesSubscriptionEntry[] entries, GesSubscriptionEntry entry)
    {
        var index = Array.IndexOf(entries, entry);
        if (index < 0) return entries;
        if (entries.Length == 1) return [];
        var result = new GesSubscriptionEntry[entries.Length - 1];
        Array.Copy(entries, 0, result, 0, index);
        Array.Copy(entries, index + 1, result, index, entries.Length - index - 1);
        return result;
    }

    private static GesSubscriptionEntry[] Remove(GesSubscriptionEntry[] entries, GesProgramInstance instance)
    {
        var removedCount = 0;
        for (var index = 0; index < entries.Length; index++)
            if (ReferenceEquals(entries[index].Instance, instance)) removedCount++;
        if (removedCount == 0) return entries;
        if (removedCount == entries.Length) return [];
        var result = new GesSubscriptionEntry[entries.Length - removedCount];
        var target = 0;
        for (var index = 0; index < entries.Length; index++)
            if (!ReferenceEquals(entries[index].Instance, instance)) result[target++] = entries[index];
        return result;
    }

    private static GesSubscriptionEntry[] Sort(GesSubscriptionEntry[] entries)
    {
        Array.Sort(entries, GesSubscriptionEntry.Compare);
        return entries;
    }


}
