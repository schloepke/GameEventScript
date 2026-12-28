// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// Host-owned context shared by native and GameEventScript handlers. An extension function that an exported function calls
/// without a host gets one of its <see cref="GesFunctionCaller"/> instead. The sends of a function call wait until it returns.
/// </summary>
public sealed class GesContext : IGesMessageReceiver
{
    private readonly GameEventScriptHost? _host;
    // Set for a function call: what it sends is held here until the function returns (specs/HostRuntime.md#sends-of-a-call).
    private readonly GesFunctionSends? _sends;
    // Set for a function call of the host, which holds what the call sends and sets (GameEventScriptHostHolding.cs).
    private readonly bool _isCall;
    private readonly IGesRuntimeObserver? _runtimeObserver;

    internal GesContext(GameEventScriptHost host, GesRandomGenerator random, GesRuntimeLimits runtimeLimits, IGesExtensionRegistry extensionRegistry, IGesRuntimeObserver? runtimeObserver)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        Random = random ?? throw new ArgumentNullException(nameof(random));
        RuntimeLimits = runtimeLimits ?? throw new ArgumentNullException(nameof(runtimeLimits));
        ExtensionRegistry = extensionRegistry ?? GesEmptyExtensionRegistry.Instance;
        _runtimeObserver = runtimeObserver;
        RuntimeBudget = new GesRuntimeBudget(this, RuntimeLimits);
    }

    // The context of a prepared function of a host, with its own random state and budget.
    internal GesContext(GameEventScriptHost host, GesContext handlers, GesRandomGenerator random)
        : this(host, random, handlers.RuntimeLimits, handlers.ExtensionRegistry, handlers.RuntimeObserver)
    {
        _isCall = true;
        RuntimeBudget.HostBudget = handlers.RuntimeBudget;
    }

    internal GesContext(GesFunctionSends sends, GesRandomGenerator random, GesRuntimeLimits runtimeLimits, IGesExtensionRegistry extensionRegistry)
    {
        _sends = sends;
        Random = random;
        RuntimeLimits = runtimeLimits;
        ExtensionRegistry = extensionRegistry;
        RuntimeBudget = new GesRuntimeBudget(this, runtimeLimits);
    }

    // What only a host has. A function that needs it is refused before it runs, so a call without a host never gets here.
    private GameEventScriptHost Host => _host ?? throw new InvalidOperationException("The function runs without a host.");

    /// <summary>
    /// Gets the host-owned random generator currently scoped to this callback.
    /// </summary>
    public GesRandomGenerator Random { get; }
    /// <summary>
    /// Gets the immutable runtime limits configured for the owning host.
    /// </summary>
    public GesRuntimeLimits RuntimeLimits { get; }
    /// <summary>
    /// Gets the extension registry used when programs are linked into the owning host.
    /// </summary>
    public IGesExtensionRegistry ExtensionRegistry { get; }
    /// <summary>
    /// Gets the number of logical messages waiting in the host queue, for a function call of the host with the places its sends
    /// will take; for a function called without a host the sends it holds.
    /// </summary>
    public int PendingMessageCount => _host is { } host ? host.PendingMessageCount + (_isCall ? host.HeldCallPlaces : 0) : _sends!.Count;

    // The host's internal stores and transactions.
    internal GesStorage Storage => Host.Storage;

    // The host's wall clock reading of the running logical message in milliseconds since 1970-01-01T00:00Z (specs/HostRuntime.md#wall-clock).
    internal long WallMilliseconds => Host.ReadWallClock();

    internal IGesRuntimeObserver? RuntimeObserver => _runtimeObserver;
    /// <summary>
    /// Gets a value indicating whether the host has neither active nor queued work; never for a function call.
    /// </summary>
    public bool IsIdle => !_isCall && _host?.IsIdle == true;

    internal GesRuntimeBudget RuntimeBudget { get; }
    internal bool Send(GameEventScriptMessage message, bool publish, long microseconds)
        => _sends is { } sends ? SendHeld(sends, message, publish)
            : _isCall ? !Random.HasActiveScopeFault && _host!.HoldSend(message, publish, microseconds)
            : _host!.SendFromContext(message, publish, microseconds);

    // The timer name is a string or a GesHandle; a handle name differs from every Text name.
    internal bool SendNamed(GameEventScriptMessage message, bool publish, long microseconds, object name, bool repeat)
        => !(_isCall && Random.HasActiveScopeFault) && Host.SendNamedFromContext(message, publish, microseconds, name, repeat);

    internal bool CancelTimers(int mode, object? name) => Host.CancelFromContext(mode, name);

    // A subscription of the running instance to a store (handle null) or a handle's target (specs/HostRuntime.md#subscriptions).
    internal bool Subscribe(string typeName, GesHandle? handle, bool root) => !(_isCall && Random.HasActiveScopeFault) && Host.SubscribeFromContext(typeName, handle, root, true);

    internal bool Unsubscribe(string typeName, GesHandle? handle, bool root) => !(_isCall && Random.HasActiveScopeFault) && Host.SubscribeFromContext(typeName, handle, root, false);

    // A deferred send that waits for a condition on a handle (specs/HostRuntime.md#deferred-sends).
    internal bool Watch(GameEventScriptMessage message, bool publish, GesWatchCondition condition, bool every, object? name, GesHandle? key, string typeName, int boundIndex)
        => !(_isCall && Random.HasActiveScopeFault) && Host.WatchFromContext(message, publish, condition, every, name, key, typeName, boundIndex);

    internal void FireStoreWatchers() => Host.FireStoreWatchers();

    internal void SendChange() => Host.SendChangeFromContext();

    // Script sends hold no refs, so they skip the check of the public entry points.
    internal bool EmitUnchecked(GameEventScriptMessage message)
        => !string.IsNullOrWhiteSpace(message.Name) && (_sends is { } sends ? !Random.HasActiveScopeFault && sends.Emit(message)
            : _isCall ? !Random.HasActiveScopeFault && _host!.HoldEmit(message)
            : _host!.EmitFromContext(message));

    internal GesPublishResult PublishUnchecked(GameEventScriptMessage message)
        => string.IsNullOrWhiteSpace(message.Name) ? default
            : _sends is { } sends ? Random.HasActiveScopeFault ? default : sends.Publish(message)
            : _isCall ? Random.HasActiveScopeFault ? default : _host!.HoldPublish(message)
            : _host!.PublishFromContext(message);

    // A send whose result the function reads. As in a host it succeeds without a recipient, and a full queue is a limit.
    private bool SendHeld(GesFunctionSends sends, GameEventScriptMessage message, bool publish)
    {
        if (Random.HasActiveScopeFault) return false;
        if (sends.IsFullFor(message))
        {
            RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxQueuedMessages), "Message queue limit reached.", sends.QueueLimit);
            return false;
        }

        if (publish) sends.Publish(message);
        else sends.Emit(message);
        return true;
    }

    // What a call that sends into this context asks before it holds a message: whether someone receives it, whether the queue
    // has room beside `reserved` places the call holds already, and whether a sink takes publications. A context of a call
    // adds the places it holds itself.
    internal bool HasRecipient(GameEventScriptMessage message) => _sends is { } sends ? sends.HasRecipient(message) : _host!.HasRecipient(message);

    internal bool HasRoom(int reserved) => _sends is { } sends ? sends.HasRoom(reserved) : _host!.HasRoom(reserved);

    internal bool HasPublishSink => _sends is { } sends ? sends.HasPublishSink : _host!.HasPublishSink;

    internal int QueueLimit => _sends is { } sends ? sends.QueueLimit : RuntimeLimits.MaxQueuedMessages;

    internal void RejectInternal(GameEventScriptMessage message)
    {
        if (_sends is { } sends) sends.RejectInternal(message);
        else _host!.RejectInternal(message);
    }

    /// <summary>
    /// Enqueues a message for local host dispatch without invoking the publish sink.
    /// </summary>
    /// <param name="message">The immutable message to enqueue.</param>
    /// <returns><see langword="true"/> when the local queue accepted the message; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public bool Emit(GameEventScriptMessage message)
    {
        _ = message ?? throw new ArgumentNullException(nameof(message));
        GameEventScriptHost.RejectRefs(message);
        return EmitUnchecked(message);
    }

    /// <summary>
    /// Creates and locally enqueues an argumentless message.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <returns><see langword="true"/> when the local queue accepted the message; otherwise <see langword="false"/>.</returns>
    public bool Emit(string message) => Emit(GameEventScriptMessage.Create(message));
    /// <summary>
    /// Creates and locally enqueues a message with ordered arguments.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <param name="arguments">The ordered argument pairs; their order is part of the message signature.</param>
    /// <returns><see langword="true"/> when the local queue accepted the message; otherwise <see langword="false"/>.</returns>
    public bool Emit(string message, IReadOnlyList<GesMessageArgument> arguments) => Emit(GameEventScriptMessage.Create(message, arguments));

    /// <summary>
    /// Enqueues a message locally and then offers it to the configured synchronous publish sink.
    /// </summary>
    /// <param name="message">The immutable message to publish.</param>
    /// <returns>The independent local and outbound acceptance result.</returns>
    /// <remarks>A sink rejection or exception never rolls back successful local enqueue.</remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesPublishResult Publish(GameEventScriptMessage message)
    {
        _ = message ?? throw new ArgumentNullException(nameof(message));
        GameEventScriptHost.RejectRefs(message);
        return PublishUnchecked(message);
    }

    /// <summary>
    /// Creates and publishes an argumentless message.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <returns>The independent local and outbound acceptance result.</returns>
    public GesPublishResult Publish(string message) => Publish(GameEventScriptMessage.Create(message));
    /// <summary>
    /// Creates and publishes a message with ordered arguments.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <param name="arguments">The ordered argument pairs; their order is part of the message signature.</param>
    /// <returns>The independent local and outbound acceptance result.</returns>
    public GesPublishResult Publish(string message, IReadOnlyList<GesMessageArgument> arguments) => Publish(GameEventScriptMessage.Create(message, arguments));

    internal GesRandomGenerator.ScopeBoundary BeginHandler()
    {
        RuntimeBudget.Reset();
        return Random.MarkScopeBoundary();
    }

    // A function call, with its own step limit; 0 is no limit.
    internal GesRandomGenerator.ScopeBoundary BeginCall(int stepLimit)
    {
        RuntimeBudget.Reset(stepLimit);
        return Random.MarkScopeBoundary();
    }

    internal GesRandomGenerator.ScopeBoundary BeginRandomBoundary()
        => Random.MarkScopeBoundary();

    internal GesRandomGenerator.ScopeBoundaryFault EndRandomBoundary(GesRandomGenerator.ScopeBoundary boundary)
    {
        var fault = Random.ReleaseScopeBoundary(boundary);
        if (fault == GesRandomGenerator.ScopeBoundaryFault.LimitExceeded)
        {
            RuntimeBudget.Exhaust(
                nameof(GesRuntimeLimits.MaxRandomScopeDepth),
                "Random scope depth exceeds the configured limit.",
                RuntimeLimits.MaxRandomScopeDepth);
        }
        return fault;
    }

    internal void RecordRandomScopeLimitReached()
        => RuntimeBudget.Exhaust(
            nameof(GesRuntimeLimits.MaxRandomScopeDepth),
            "Random scope depth exceeds the configured limit.",
            RuntimeLimits.MaxRandomScopeDepth);

    internal void RecordRuntimeLimitReached(string limitName, string detail, int limit)
        => _runtimeObserver?.RuntimeLimitReached(limitName, detail, limit);

    // A resolver's not-visible answer, which only the observer learns of (specs/HostRuntime.md#handles).
    internal void RecordHandleNotVisible(string symbol)
        => _runtimeObserver?.RuntimeError(new GesDiagnostic(GesDiagnosticPhase.Runtime, GesDiagnosticCodes.RuntimeHandleNotVisible,
            $"{symbol} is not visible to the asking party.", Symbol: symbol));
}
