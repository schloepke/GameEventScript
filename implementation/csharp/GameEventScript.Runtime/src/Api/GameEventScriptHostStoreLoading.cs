// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The root path a loaded document is read under; it names the document in diagnostics.
    private const string LoadedDocumentPath = "snapshot.gesd";

    /// <summary>
    /// Replaces the entries of handle types with those of a store document (specs/HostRuntime.md#loading-stores), as one
    /// ordinary transaction: it gets an id and an <c>@Transaction</c> entry, commits all types or none, follows the rules of a
    /// block and fires the creation, change and removal sends of the replaced entries.
    /// </summary>
    /// <param name="document">The text of a store document whose header names the types.</param>
    /// <param name="types">
    /// The handle type names without <c>@</c> to replace; <see langword="null"/> replaces every type of the header that the
    /// host knows. Types the list does not name stay untouched.
    /// </param>
    /// <returns>The transaction's id and outcome.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="types"/> holds <see langword="null"/> or a name twice.</exception>
    /// <exception cref="InvalidOperationException">
    /// The host is executing a callback, pumping, or has a paused script handler.
    /// </exception>
    /// <exception cref="GesStoreException">
    /// The document cannot be read for the types, for example because it exceeds <see cref="StoreDocumentLimits"/>, or its header
    /// does not name a requested type; nothing was loaded.
    /// </exception>
    public GesStoreLoadResult LoadStores(string document, IReadOnlyList<string>? types = null)
    {
        if (document is null) throw new ArgumentNullException(nameof(document));
        var limits = StoreDocumentLimits;
        var names = LoadedTypeNames(document, types, limits);
        RequireStoreAccess("load stores");
        _operationDepth++;
        try { return LoadNamedStores(document, names, limits); }
        finally { _operationDepth--; }
    }

    private GesStoreLoadResult LoadNamedStores(string document, string[] names, GesDocumentLimits limits)
    {
        // A type the host cannot replace rejects the whole load before the document is read.
        var reason = GesTransactionReason.None;
        var handleTypes = new List<GesHandleType>(names.Length);
        Dictionary<string, (GesLinkedProgram Program, GesBindingSegment.Entry Constructor)>? constructors = null;
        foreach (var name in names)
        {
            var refusal = LoadRefusal(name, ref constructors);
            if (refusal != GesTransactionReason.None)
            {
                if (reason == GesTransactionReason.None) reason = refusal;
                continue;
            }

            handleTypes.Add(HandleResolvers[name].Type);
        }

        if (reason != GesTransactionReason.None) return CommitLoad(null, reason);
        var builder = constructors is null ? null : new InternalStates(this, constructors);
        if (builder is not null)
        {
            // The defaults of an internal store come from its constructor without arguments.
            foreach (var type in handleTypes)
            {
                var store = Storage.Store(type.Name)!;
                if (!type.IsInternal || store.HasDefaults) continue;
                if (builder.Defaults(type) is not { } defaults) return CommitLoad(null, GesTransactionReason.FieldRule);
                store.SetDefaults(defaults);
            }
        }

        var read = new GesStore.Reading(handleTypes.ToArray(), (root, path) => path == LoadedDocumentPath ? document : null, new(StringComparer.Ordinal), limits, builder, missingRoots: true)
            .Stores([new GesStoreRoot("", LoadedDocumentPath)], null);
        return CommitLoad(read, GesTransactionReason.None);
    }

    // Reads store files as `ges document check --program` does: an internal type of a loaded Program is built by its record
    // constructor, as LoadStores builds it, and every other type as GesStore.Read reads it, each file with the host's store document
    // limits. The host's state stays unchanged.
    internal IReadOnlyList<GesStore> ReadStores(IReadOnlyList<GesHandleType> types, IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files)
    {
        Dictionary<string, (GesLinkedProgram Program, GesBindingSegment.Entry Constructor)>? constructors = null;
        foreach (var type in types)
            if (type is { IsInternal: true } && StateConstructor(type) is { } constructor)
                (constructors ??= new(StringComparer.Ordinal))[type.Name] = constructor;
        return GesStore.Read(types, roots, files, null, StoreDocumentLimits, constructors is null ? null : new InternalStates(this, constructors));
    }

    // The internal handle type that a loaded Program declares under the name, or null.
    internal GesHandleType? InternalHandleType(string name)
        => HandleResolvers.TryGetValue(name, out var binding) && binding.Type.IsInternal ? binding.Type : null;

    // Whether the name is the state of an internal handle type that a loaded Program declares.
    internal bool IsInternalState(string name)
    {
        foreach (var binding in HandleResolvers.Values)
            if (binding.Type.IsInternal && binding.Type.StateName == name) return true;
        return false;
    }

    // The requested names, or the types of the header the host knows; a header that cannot be read yields none, so that
    // reading reports its error. A requested type the readable header does not name is store.typeNotInHeader.
    private string[] LoadedTypeNames(string document, IReadOnlyList<string>? types, GesDocumentLimits limits)
    {
        var syntax = GesDocumentReader.ReadStore(document, limits.Scalars, limits.Items);
        var readable = syntax.IsStore && syntax.Diagnostic is null;
        if (types is null) return readable ? Array.FindAll(syntax.TypeNames, HandleResolvers.ContainsKey) : [];
        var names = new string[types.Count];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < names.Length; index++)
        {
            var name = types[index] ?? throw new ArgumentException("A type name is null.", nameof(types));
            if (!seen.Add(name)) throw new ArgumentException($"The type name {name} is given twice.", nameof(types));
            names[index] = name;
        }

        foreach (var name in names)
        {
            if (!readable || Array.IndexOf(syntax.TypeNames, name) >= 0) continue;
            var (line, column) = GesDocumentSyntax.Location(document, syntax.HeaderOffset);
            var location = new GesSourceLocation(LoadedDocumentPath, line, column, ModuleName: "");
            throw new GesStoreException([new GesStoreDiagnostic(GesStoreException.TypeNotInHeader, $"The header does not name @{name}.", location, "", null, null)]);
        }

        return names;
    }

    // Loading and printing stores read and replace committed state, so they wait for the host to be idle. A block is open
    // here only while a load stages the entries of a native source, which could call them.
    private void RequireStoreAccess(string action)
    {
        if (_callbackDepth > 0 || _pumping || _starting || _executingScript || _scriptHandlerActive || Storage.InBlock)
            throw new InvalidOperationException($"A host cannot {action} from its own callback, while it pumps or while a script handler is paused.");
    }

    // Why a type cannot be loaded: no known store, a cache, a read-only source or the log, or an internal type whose
    // declaring Program is gone. An internal type records its constructor.
    private GesTransactionReason LoadRefusal(string name, ref Dictionary<string, (GesLinkedProgram, GesBindingSegment.Entry)>? constructors)
    {
        if (!HandleResolvers.TryGetValue(name, out var binding)) return GesTransactionReason.NotOwned;
        if (ReferenceEquals(binding.Type, GesHandleType.Transaction)) return GesTransactionReason.ReadOnly;
        if (Storage.Store(name) is not { } store) return GesTransactionReason.NotOwned;
        if (store.ReadOnly) return GesTransactionReason.ReadOnly;
        if (!binding.Type.IsInternal) return GesTransactionReason.None;
        if (ReferenceEquals(binding.Type, GesHandleType.Conflict))
        {
            // Parked conflicts are read without a constructor, but through the host's builder like every internal type.
            constructors ??= new(StringComparer.Ordinal);
            return GesTransactionReason.None;
        }

        if (StateConstructor(binding.Type) is not { } constructor) return GesTransactionReason.NotOwned;
        (constructors ??= new(StringComparer.Ordinal)).Add(name, constructor);
        return GesTransactionReason.None;
    }

    // The record constructor of an internal type's state in a loaded Program that declares the type.
    private (GesLinkedProgram, GesBindingSegment.Entry)? StateConstructor(GesHandleType type)
    {
        for (var instance = _instances; instance is not null; instance = instance.NextRegistration)
        {
            var linked = instance.LinkedProgram;
            var declares = false;
            foreach (var bind in linked.Program.Bindings.Entries)
                if (bind.Kind == GesBinaryBindKind.StoreType && linked.FetchString(bind.Name) == type.Name)
                {
                    declares = true;
                    break;
                }

            if (!declares) continue;
            foreach (var bind in linked.RecordConstructors)
                if (bind.Kind == GesBinaryBindKind.Record && linked.FetchString(bind.Name) == type.StateName)
                    return (linked, bind);
        }

        return null;
    }

    // Runs the load's transaction: each read type is replaced by its entries, or the block is rejected with `reason`.
    private GesStoreLoadResult CommitLoad(GesStore[]? read, GesTransactionReason reason)
    {
        Storage.Begin();
        Storage.BeginLoad();
        long id;
        try
        {
            StageLoad(read, reason);
            id = Storage.Commit(_context.RuntimeObserver, _vm);
        }
        catch
        {
            // A fatal error leaves nothing of the load behind.
            Storage.Discard();
            throw;
        }

        if (Storage.Events.Count > 0) FireStoreWatchers();
        return new GesStoreLoadResult(id, Storage.Log.Outcome(id) ?? GesTransactionReason.None, Orphans(read));
    }

    private void StageLoad(GesStore[]? read, GesTransactionReason reason)
    {
        if (reason != GesTransactionReason.None) Storage.Reject(reason);
        for (var index = 0; read is not null && index < read.Length && !Storage.Rejected; index++)
        {
            var store = Storage.Store(read[index].Type.Name)!;
            if (!ShadowSource(store)) break;
            Storage.Replace(store);
            foreach (var entry in read[index].Entries)
            {
                var row = Storage.Upsert(store, entry.Handle.WithoutVersion());
                var fields = Storage.Scratch(store.FieldCount);
                if (!store.ReadRecord(entry.Value, fields))
                {
                    Storage.Reject(GesTransactionReason.TypeMismatch);
                    break;
                }

                fields.CopyTo(Storage.Fields(row));
            }
        }
    }

    // The entries the load would leave without their root, each with its position in the document that holds it.
    private GesStoreOrphan[] Orphans(GesStore[]? read)
    {
        if (Storage.Orphans is not { } handles) return [];
        var positions = new Dictionary<GesHandle, GesSourceLocation>();
        foreach (var store in read!)
            foreach (var entry in store.Entries)
                positions[entry.Handle.WithoutVersion()] = entry.Origin;
        var orphans = new GesStoreOrphan[handles.Count];
        for (var index = 0; index < orphans.Length; index++)
            orphans[index] = new GesStoreOrphan(handles[index], positions.TryGetValue(handles[index], out var origin) ? origin : null);
        return orphans;
    }

    // Loads every entry of a writable native source into its shadow, so the commit hands the source what changed; a
    // source that does not list or resolve its entries rejects the load, while a fatal error it throws goes through.
    private bool ShadowSource(GesInternalStore store)
    {
        if (store.Source is null) return true;
        try
        {
            var binding = HandleResolvers[store.Type.Name];
            if (GesHandleStates.Handles(binding, null) is not { } handles)
            {
                Storage.Reject(GesTransactionReason.SourceFailed);
                return false;
            }

            var call = new GesHandleResolveCall();
            var states = new List<(GesHandle Handle, GesValue State)>(handles.Count);
            foreach (var handle in handles)
            {
                if (Storage.HasRow(store, handle)) continue;
                var state = GesHandleStates.Resolve(binding, call, handle, null, 0, ModelChecks);
                if (state.NotVisible)
                {
                    Storage.Reject(GesTransactionReason.SourceFailed);
                    return false;
                }

                states.Add((handle, state.State));
            }

            // In key order each entry goes to the end, whatever order the source lists them in; the first answer of a handle counts.
            var order = new int[states.Count];
            for (var index = 0; index < order.Length; index++) order[index] = index;
            Array.Sort(order, (left, right) => states[left].Handle.CompareTo(states[right].Handle) is var compared and not 0 ? compared : left.CompareTo(right));
            foreach (var index in order) Storage.Shadow(store, states[index].Handle, states[index].State);

            return true;
        }
        catch (Exception exception) when (GesHandleStates.IsSourceFailure(exception))
        {
            Storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }
    }

    // Builds the state of an internal entry with its type's record constructor, which applies defaults, clamps and
    // computes fields, as a write in a block does.
    private sealed class InternalStates(GameEventScriptHost host, Dictionary<string, (GesLinkedProgram Program, GesBindingSegment.Entry Constructor)> constructors)
        : GesInternalStates
    {
        internal GesValue? Defaults(GesHandleType type)
        {
            var (program, constructor) = constructors[type.Name];
            var arguments = new GesValue[constructor.ArgumentNames.Count];
            return Construct(program, constructor, arguments, out var state, out _) ? state : null;
        }

        internal override bool Build(GesHandleType type, GesValue written, out GesValue state, out string? field, out string code, out string message)
        {
            state = default;
            field = null;
            code = "";
            message = "";
            if (ReferenceEquals(type, GesHandleType.Conflict)) return BuildConflict(written, out state, out field, out code, out message);
            var (program, constructor) = constructors[type.Name];
            var map = (GesValueMap)written.ObjectValue!;
            var names = new string[constructor.ArgumentNames.Count];
            for (var index = 0; index < names.Length; index++) names[index] = program.FetchString(constructor.ArgumentNames[index]);

            // Computed fields are no constructor arguments, so a document never writes them.
            for (var index = 0; index < map.Length; index++)
                if (Array.IndexOf(names, map.KeyAt(index)) < 0)
                {
                    field = map.KeyAt(index);
                    code = GesSchemaDocumentCheck.UnknownField;
                    message = $"The state :{type.StateName} of @{type.Name} has no written field {field}.";
                    return false;
                }

            var arguments = new GesValue[names.Length];
            for (var index = 0; index < names.Length; index++)
                if (map.Get(names[index]) is { } value)
                    arguments[index] = value;
            if (!Construct(program, constructor, arguments, out state, out var diagnostic))
            {
                code = diagnostic!.Code;
                message = diagnostic.Message;
                return false;
            }

            // A field rule turned a written value into nothing.
            var built = ((GesCustomObject)state.ObjectValue!).Map;
            for (var index = 0; index < names.Length; index++)
                if (!arguments[index].IsNothing && built.Get(names[index]) is not { IsNothing: false })
                {
                    field = names[index];
                    code = GesSchemaDocumentCheck.OutOfRange;
                    message = $"The field {field} of :{type.StateName} breaks its rule.";
                    return false;
                }

            return true;
        }

        // A parked conflict: its author and transaction are integral Numbers, its other fields Texts, each one optional.
        private static bool BuildConflict(GesValue written, out GesValue state, out string? field, out string code, out string message)
        {
            state = default;
            field = null;
            code = "";
            message = "";
            var map = (GesValueMap)written.ObjectValue!;
            var names = GesInternalStore.ConflictFields;
            var values = new GesValue[names.Length];
            for (var index = 0; index < map.Length; index++)
            {
                var name = map.KeyAt(index);
                var slot = Array.IndexOf(names, name);
                var value = map.ValueAt(index);
                if (slot < 0)
                {
                    field = name;
                    code = GesSchemaDocumentCheck.UnknownField;
                    message = $"A parked conflict has no field {name}.";
                    return false;
                }

                var number = name is "author" or "transaction";
                var fits = number
                    ? value.ValueKind == GesBytecodeTypeKind.Integer && value.Unit == GesQuantityUnit.UnitNone
                    : value.ValueKind == GesBytecodeTypeKind.Text;
                if (!fits)
                {
                    field = name;
                    code = GesSchemaDocumentCheck.FieldType;
                    message = $"The field {name} of a parked conflict is {(number ? "an integral :Number" : "a :Text")}.";
                    return false;
                }

                values[slot] = value;
            }

            state = GesValue.GesRecord(GesHandleType.ConflictTypeName, names, values);
            return true;
        }

        private bool Construct(GesLinkedProgram program, GesBindingSegment.Entry constructor, GesValue[] arguments, out GesValue state, out GesDiagnostic? diagnostic)
        {
            var context = host._context;
            var boundary = context.BeginHandler();
            try
            {
                return host._vm!.Construct(program, constructor.EntryAddress, arguments, context, out state, out diagnostic);
            }
            finally
            {
                context.EndRandomBoundary(boundary);
            }
        }
    }
}

/// <summary>The outcome of <see cref="GameEventScriptHost.LoadStores"/>: the id of its transaction and why it was rejected.</summary>
public sealed class GesStoreLoadResult
{
    internal GesStoreLoadResult(long transactionId, GesTransactionReason reason, GesStoreOrphan[] orphans)
    {
        TransactionId = transactionId;
        Reason = reason;
        Orphans = new GesReadOnlyArray<GesStoreOrphan>(orphans);
    }

    /// <summary>Gets the id of the load's transaction, which <c>@Transaction</c> lists.</summary>
    public long TransactionId { get; }

    /// <summary>Gets why the load was rejected, or <see cref="GesTransactionReason.None"/> when it was committed.</summary>
    public GesTransactionReason Reason { get; }

    /// <summary>Gets a value indicating whether the load was committed.</summary>
    public bool IsCommitted => Reason == GesTransactionReason.None;

    /// <summary>
    /// Gets every entry the load would have left without its root, in handle order, when <see cref="Reason"/> is
    /// <see cref="GesTransactionReason.MissingRoot"/>; empty otherwise (specs/HostRuntime.md#loading-stores).
    /// </summary>
    public IReadOnlyList<GesStoreOrphan> Orphans { get; }
}

/// <summary>An entry that a rejected load would have left without its root: one of the document, or one the host keeps.</summary>
public sealed class GesStoreOrphan
{
    internal GesStoreOrphan(GesHandle handle, GesSourceLocation? origin)
    {
        Handle = handle;
        Origin = origin;
    }

    /// <summary>Gets the handle of the entry, without a version.</summary>
    public GesHandle Handle { get; }

    /// <summary>
    /// Gets the position of the entry's key in the loaded document, as <see cref="GesStoreEntry.Origin"/> gives it;
    /// <see langword="null"/> for an entry of the host's storage that the document does not hold.
    /// </summary>
    public GesSourceLocation? Origin { get; }
}
