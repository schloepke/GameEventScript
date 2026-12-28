// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

// Handle members, type checks and lazy state reads (specs/Language.md#handles, specs/HostRuntime.md#handles).
internal partial class GesVirtualMachine
{
    private static readonly string[] PartIdKeys = ["part", "root"];
    private static readonly string[] RootIdKeys = ["root"];

    // The states the running handler invocation has read; it survives pauses and ends with the invocation.
    private Dictionary<GesHandle, GesHandleState>? _handleStates;
    // The running message's snapshot: its `resolved` arguments and the handles that came with it, each with whether it was
    // answered missing (specs/HostRuntime.md#resolved-arguments).
    private GesHeldSnapshot? _heldSnapshot;
    private GesHandleResolveCall? _handleResolveCall;
    private GesHandleResolveBatch? _handleResolveBatch;
    // The host's plans for projecting lazy states lazily (specs/HostRuntime.md#lazy-records), made at the first state read.
    private GesProjectedRecordPlans? _projectionPlans;

    private GesProjectedRecordPlans ProjectionPlans => _projectionPlans ??= new GesProjectedRecordPlans();
    private HashSet<GesHandle>? _handleBatchSeen;
    // The Lists of the message that hold handles, collected at the first uncached read of the invocation.
    private List<GesValueSlice>? _handleLists;
    private bool _handleListsCollected;
    private GesContext? _handleContext;
    // The handle object the invocation read last and its state, so the members a script reads one after another find it
    // without a lookup; dropped with every state the invocation forgets.
    private GesHandle? _lastHandle;
    private GesHandleState _lastState;
    // The binding found last and the bindings of the Program it belongs to.
    private GesHandleBinding? _lastBinding;
    private IReadOnlyDictionary<string, GesHandleBinding>? _lastBindings;

    // The party state reads are for: 0 for the host itself (specs/HostRuntime.md#handles).
    internal int HandleParty { get; set; }

    // Whether model answers are checked like Record answers (GesHostBuilder.WithModelChecks).
    internal bool ModelChecks { get; set; }

    // Set for a machine that runs exported functions without a host: what only a host knows then ends the call instead of
    // reading as missing (specs/HostRuntime.md#calls-without-a-host).
    internal bool WithoutHost { get; init; }

    private void RequireHost(GesHandle handle)
    {
        if (WithoutHost) throw NeedsHost(handle.ToString());
    }

    private static GesVmException NeedsHost(string symbol)
        => new(new GesDiagnostic(GesDiagnosticPhase.Runtime, GesDiagnosticCodes.RuntimeFunctionNeedsHost, $"{symbol} is read, which needs a host.", Symbol: symbol));

    // The states the host holds across invocations (specs/HostRuntime.md#state-cache).
    internal GesHandleCache? HandleCache { get; set; }

    // The same for reads of a type; none for one of which a function call holds changes.
    private GesHandleCache? CacheOf(GesHandleBinding binding) => binding.IsStaged ? null : HandleCache;

    // Set for the machine of a host's function calls: a handler may be paused beside it, whose invocation of the cache goes on.
    internal bool RunsCalls { get; init; }

    // The types of which the running function call changed an entry, each with what answers its reads
    // (specs/HostRuntime.md#transaction-of-a-call); null before the first and for a machine of handlers.
    private Dictionary<string, GesHandleBinding>? _staged;

    private GesHandleBinding? StagedBinding(string typeName) => _staged is { } staged && staged.TryGetValue(typeName, out var binding) ? binding : null;

    // Has the call read an entry its block changed as the block left it. `revision` is what it read before, or -1.
    internal void Stage(GesInternalStore store, GesHandle key, long revision, bool isStructural)
    {
        var staged = _staged ??= new Dictionary<string, GesHandleBinding>(StringComparer.Ordinal);
        if (!staged.ContainsKey(store.Type.Name) && ActiveProgram!.HandleResolvers is { } resolvers && resolvers.TryGetValue(store.Type.Name, out var binding))
            staged.Add(store.Type.Name, store.StagedBinding ??= new GesHandleBinding(binding.Type, new GesStagedSource(Storage, store, binding.Resolver), binding.Kind));
        ForgetHandleState(key, revision, isStructural);
    }

    // Has the call read the committed stores again, after its commit.
    internal void EndStaging()
    {
        _staged?.Clear();
        ClearHandleStates();
    }

    private void ClearHandleStates()
    {
        if (!RunsCalls) HandleCache?.EndInvocation();
        else _staged?.Clear();
        _lastHandle = null;
        _lastState = default;
        _handleStates?.Clear();
        _handleLists?.Clear();
        _handleListsCollected = false;
        _handleContext = null;
        _heldSnapshot = null;
        ClearStoreHandles();
        EndStoreEnumerations();
    }

    // Empties every state cache, for a host reset that clears the stores.
    internal void ClearHandleCaches() => ClearHandleStates();

    // Drops what the running invocation and its message's snapshot hold of an entry a commit wrote, so later reads see
    // the committed state (specs/HostRuntime.md#storage). `revision` is the entry's revision before the commit, or -1
    // for a new entry; a structural change (an insert or a removal) also drops the cached handle lists of stores, and any
    // change ends the running enumerations of the entry's type.
    internal void ForgetHandleState(GesHandle key, long revision, bool structural)
    {
        if (structural) ClearStoreHandles();
        EndStoreEnumerations(key.TypeName);
        if (!RunsCalls) HandleCache?.Forget(key);
        _lastHandle = null;
        _lastState = default;
        if (_handleStates is { Count: > 0 } states) Forget(states, key, revision);
        if (_heldSnapshot is { } held)
        {
            if (held.States.Count > 0) Forget(held.States, key, revision);
            if (structural && held.Missing.Count > 0 && held.Missing.ContainsKey(key)) held.Missing.Remove(key);
        }
    }

    private static void Forget(Dictionary<GesHandle, GesHandleState> states, GesHandle key, long revision)
    {
        // The views of the entry through projections go too: a write can change what they hold and whether it passes their rules.
        List<GesHandle>? views = null;
        foreach (var known in states.Keys)
            if (known.Projection.Length > 0 && known.Equals(key)) (views ??= []).Add(known);
        if (views is not null)
            foreach (var view in views) states.Remove(view);
        if (!states.ContainsKey(key) && revision < 0) return;
        states.Remove(key);
        if (revision >= 0) states.Remove(key.WithView(GesValue.GesInteger(revision), ""));
    }

    // Seeds the invocation's state cache with the snapshot of the message it runs for (specs/HostRuntime.md#resolved-arguments).
    internal void SeedHandleSnapshot(GesHeldSnapshot? snapshot)
    {
        if (!RunsCalls) HandleCache?.BeginInvocation();
        if (snapshot is null) return;
        _heldSnapshot = snapshot;
        var states = _handleStates ??= new Dictionary<GesHandle, GesHandleState>(GesHandleStateComparer.Instance);
        foreach (var entry in snapshot.States) Cache(states, entry.Key, entry.Value);
    }

    // The parts of a handle type text `@Name`, `@Name(:P)`, `@Name~` or `@Name(:P)~`, located without allocating.
    private readonly struct HandleTypeText
    {
        internal HandleTypeText(string text)
        {
            Text = text;
            Versioned = text[text.Length - 1] == '~';
            var end = text.Length - (Versioned ? 1 : 0);
            var open = text.IndexOf('(');
            if (open < 0 || open >= end)
            {
                NameLength = end - 1;
                ProjectionStart = 0;
                ProjectionLength = 0;
            }
            else
            {
                NameLength = open - 1;
                ProjectionStart = open + 2;
                ProjectionLength = end - 1 - ProjectionStart;
            }
        }

        internal string Text { get; }
        internal int NameLength { get; }
        internal int ProjectionStart { get; }
        internal int ProjectionLength { get; }
        internal bool Versioned { get; }
        internal bool Projected => ProjectionLength > 0;

        internal bool NamesType(string typeName) => typeName.Length == NameLength && string.CompareOrdinal(typeName, 0, Text, 1, NameLength) == 0;

        internal bool NamesProjection(string projection)
            => projection.Length == ProjectionLength && string.CompareOrdinal(projection, 0, Text, ProjectionStart, ProjectionLength) == 0;

        internal string Projection => Text.Substring(ProjectionStart, ProjectionLength);
    }

    // `@Name` matches a handle of that type with the full view, `@Name(:P)` one whose view is `P` or can narrow to it,
    // and `~` one that also carries a version.
    private bool IsHandleType(in GesValue value, string typeName)
    {
        if (value.ObjectValue is not GesHandle handle) return false;
        var text = new HandleTypeText(typeName);
        if (!text.NamesType(handle.TypeName) || text.Versioned && !handle.HasVersion) return false;
        if (!text.Projected) return handle.Projection.Length == 0;
        return handle.Projection.Length == 0 || text.NamesProjection(handle.Projection) || CanNarrow(handle, text.Projection);
    }

    // Whether the host's type knows the handle's view and the projection, and the projection narrows the view.
    private bool CanNarrow(GesHandle handle, string projection)
    {
        if (HandleBinding(handle) is { } binding)
            return binding.Type.FindProjection(handle.Projection) is { } view && binding.Type.FindProjection(projection) is { } target && target.Declaration.Narrows(view.Declaration);
        RequireHost(handle);
        return false;
    }

    // The binding of the handle's type; the last one found is kept for the reads that follow, of its Program.
    private GesHandleBinding? HandleBinding(GesHandle handle)
    {
        if (ActiveProgram!.HandleResolvers is not { } resolvers) return null;
        if (_staged is not null && StagedBinding(handle.TypeName) is { } staged) return staged;
        if (_lastBinding is { } last && ReferenceEquals(_lastBindings, resolvers) && string.Equals(last.Type.Name, handle.TypeName, StringComparison.Ordinal)) return last;
        if (!resolvers.TryGetValue(handle.TypeName, out var binding)) return null;
        _lastBindings = resolvers;
        _lastBinding = binding;
        return binding;
    }

    // A handle passing to a parameter or field of a projected type: an unpinned view drops the version, a pinned one
    // carries the projection's version (specs/Language.md#projections). Nothing when the version cannot be computed or
    // the object is outside a filtered view.
    private void CastHandleView(ushort destinationRegister, in GesValue value, GesHandle handle, in HandleTypeText text)
    {
        if (text.NamesProjection(handle.Projection))
        {
            SetValue(destinationRegister, in value);
            return;
        }

        var projection = text.Projection;
        var binding = HandleBinding(handle);
        if (binding is null) RequireHost(handle);
        var target = binding?.Type.FindProjection(projection);
        // A filtered view holds only the objects that pass its rules, so passing to one reads the state.
        var filtered = target?.Declaration.IsFiltered == true;
        GesHandle narrowed;
        if (!text.Versioned && !filtered) narrowed = handle.WithView(default, projection);
        else if (target is null) narrowed = null!;
        else if (!filtered && binding!.Type.Version != GesHandleVersionKind.GesHash) narrowed = handle.WithView(handle.Version, projection);
        else
        {
            GesHandleState state;
            if (binding!.HasViews && !handle.HasVersion) state = ResolveHandleState(handle.WithView(default, projection));
            else
            {
                var wider = ResolveHandleState(handle);
                state = wider.State.IsNothing ? default : NarrowUncharged(binding.Type, handle.WithView(default, projection), target, wider);
            }

            if (state.State.IsNothing) narrowed = null!;
            else
            {
                var version = !text.Versioned ? default : binding.Type.Version == GesHandleVersionKind.GesHash ? state.Version : handle.Version;
                narrowed = handle.WithView(version, projection);
                (_handleStates ??= new Dictionary<GesHandle, GesHandleState>(GesHandleStateComparer.Instance)).TryAdd(narrowed, state);
            }
        }

        if (narrowed is null)
        {
            SetNothing(destinationRegister);
            return;
        }

        var result = new GesValue();
        result.SetHandle(narrowed);
        SetValue(destinationRegister, in result);
    }

    // A narrower view of a cached wider state, as the host derives it for itself: the projection and a content hash build
    // maps without charging the handler, and a lazy result charges this host when a script builds its map.
    private GesHandleState NarrowUncharged(GesHandleType type, GesHandle handle, GesSchema projection, in GesHandleState wider)
    {
        var budget = _budget;
        var running = budget?.SuspendCharges() ?? false;
        try
        {
            var state = GesHandleStates.Narrow(type, handle, projection, wider, ProjectionPlans);
            TargetState(in state);
            return state;
        }
        finally
        {
            budget?.ResumeCharges(running);
        }
    }

    // A projection the host computes for a script, without charging the maps it builds.
    private GesValue ProjectUncharged(GesResolvedDeclaration projection, in GesValue state)
    {
        var budget = _budget;
        var running = budget?.SuspendCharges() ?? false;
        try
        {
            return GesSchemaValues.Project(projection, state, ProjectionPlans);
        }
        finally
        {
            budget?.ResumeCharges(running);
        }
    }

    // A lazy state the invocation keeps charges this host's handler when a script builds its full map; a projected lazy
    // state charges through the state it projects (specs/HostRuntime.md#lazy-records).
    private void TargetState(in GesHandleState state)
    {
        if (_budget is not { } budget) return;
        if (state.State.ObjectValue is GesCustomObject { Lazy: { } lazy }) lazy.Target(budget.LazyTarget);
        if (state.Full.ObjectValue is GesCustomObject { Lazy: { } full }) full.Target(budget.LazyTarget);
    }

    // Reads a member of a handle: the meta members `@...` read the identity and the local view without a state read
    // (specs/Language.md#handle-meta-members), every other member reads the resolved state. A constant member name (`keyPointer`
    // of the string pool) reads a lazy state by the field index the linked Program caches per name and shape; a dynamic
    // one reads by name. Neither builds a lazy state's map (specs/HostRuntime.md#lazy-records).
    private void ReadHandleMember(ushort destinationRegister, string key, GesHandle handle, int keyPointer = -1)
    {
        if (key.Length > 1 && key[0] == '@')
        {
            ReadHandleMetaMember(destinationRegister, key, handle);
            return;
        }

        var state = ResolveHandleState(handle).State;
        if (state.ObjectValue is GesCustomObject record)
        {
            if (keyPointer >= 0 && record.Lazy is { } lazy)
            {
                var index = ActiveProgram!.MemberIndex((ushort)keyPointer, lazy.Shape);
                if (index >= 0)
                {
                    var read = lazy.ReadField(index);
                    SetValue(destinationRegister, in read);
                    return;
                }
            }
            else if (record.Fields is GesValueMap fields)
            {
                var index = fields.IndexOfKey(key, ref ActiveProgram!.KeyPlace(InstructionPointer - 1));
                if (index >= 0)
                {
                    SetValue(destinationRegister, in fields.ValueList[index]);
                    return;
                }
            }
            else if (record.Get(key) is { } field)
            {
                SetValue(destinationRegister, in field);
                return;
            }
        }

        SetNothing(destinationRegister);
    }

    private void ReadHandleMetaMember(ushort destinationRegister, string key, GesHandle handle)
    {
        switch (key)
        {
            // `@id` of a type with a part reads part and root; of a type with a root and without a part, which holds its
            // root's id as its own, only the root; otherwise the plain id. `@rootId` is `@id` of a statically known type
            // with a root. The id of several values of a type the host knows reads as its value.
            case "@id":
            case "@rootId":
                var type = HandleBinding(handle)?.Type;
                // An id of several values is spelled as JSON, which only the host's type turns into its values.
                if (WithoutHost && handle.Id is { ValueKind: GesBytecodeTypeKind.Text } spelled && spelled.AsText() is ['[' or '{', ..] && ActiveProgram!.DeclaredHandleType(handle.TypeName) is null)
                    RequireHost(handle);
                if (handle.HasPart)
                {
                    var values = new GesValue[2];
                    values[0] = handle.Part;
                    values[1] = IdOf(handle, type);
                    SetMap(destinationRegister, new GesValueMap(PartIdKeys, values));
                }
                else if (key == "@rootId" || type?.Root is not null) SetMap(destinationRegister, new GesValueMap(RootIdKeys, [IdOf(handle, type)]));
                else if (type?.IdForm is not null)
                {
                    var value = IdOf(handle, type);
                    SetValue(destinationRegister, in value);
                }
                else
                {
                    var id = handle.Id;
                    SetValue(destinationRegister, in id);
                }

                return;
            case "@version":
                var version = handle.Version;
                SetValue(destinationRegister, in version);
                return;
            case "@part":
                if (handle.HasPart)
                {
                    var part = handle.Part;
                    SetValue(destinationRegister, in part);
                }
                else SetNothing(destinationRegister);

                return;
            // Without a static type the root type is the one the host's type names, if it is known.
            case "@root":
                var keyed = HandleBinding(handle)?.Type ?? (WithoutHost ? ActiveProgram!.DeclaredHandleType(handle.TypeName) : null);
                if (keyed is null) RequireHost(handle);
                if (keyed?.Root is { } rootType) SetRootHandle(destinationRegister, rootType.Name, handle);
                else SetNothing(destinationRegister);
                return;
            case "@cached":
                SetBoolean(destinationRegister, HandleCached(handle));
                return;
            case "@resolved":
                SetBoolean(destinationRegister, HandleResolved(handle));
                return;
            case "@missing":
                if (HandleMissing(handle) is { } missing) SetBoolean(destinationRegister, missing);
                else SetNothing(destinationRegister);
                return;
        }

        // `@Root` names the statically known root type of an attached or keyed type.
        if (key[1] is >= 'A' and <= 'Z') SetRootHandle(destinationRegister, key.Substring(1), handle);
        else SetNothing(destinationRegister);
    }

    // The id of a handle, or of its root: for an id of several values (specs/Schemas.md#ids-of-several-values) the List or
    // Record its canonical text stands for, nothing for a text that is not canonical, which names no object; otherwise the
    // Number or Text itself.
    private static GesValue IdOf(GesHandle handle, GesHandleType? type)
    {
        if (type?.IdForm is not { } form) return handle.Id;
        return type.TakesId(handle) ? form.Value(handle.Id.AsText()) : default;
    }

    // The root's handle, from the root's id, without a version.
    private void SetRootHandle(ushort destinationRegister, string rootName, GesHandle handle)
    {
        var root = new GesValue();
        root.SetHandle(GesHandle.FromWire(rootName, handle.Id, default, default, false));
        SetValue(destinationRegister, in root);
    }

    // Whether a native source holds an entry, for a creation or removal watch that may already hold
    // (specs/HostRuntime.md#sources): asked like a read of this invocation, with its party and states; null when the
    // source does not let the party see the entry. A failing source fails the handler as a failing read does.
    internal bool? SourceHolds(GesHandle key)
    {
        if (HandleBinding(key) is not { } binding) return false;
        if (ResolverContains(binding, key) is { } contained) return contained;
        var state = ResolveHandleState(key);
        return state.NotVisible ? null : !state.State.IsNothing;
    }

    // `h.@cached`: on an authoritative resolver whether the object exists, on a cache whether it holds the object, a
    // state of this message's snapshot included (specs/HostRuntime.md#resolver-authority).
    private bool HandleCached(GesHandle handle)
    {
        RequireHost(handle);
        if (SnapshotMissing(handle) is { } missing) return !missing;
        if (HandleBinding(handle) is not { } binding) return false;
        if (ResolverContains(binding, handle) is { } contained) return contained;
        return binding.Resolver.Authority == GesHandleAuthority.Authoritative && Exists(binding, handle);
    }

    // `h.@resolved`: always on an authoritative resolver; on a cache for a handle of this message's snapshot and for a
    // pinned handle the cache holds in exactly that version.
    private bool HandleResolved(GesHandle handle)
    {
        RequireHost(handle);
        if (HandleBinding(handle) is not { } binding || binding.Resolver.Authority == GesHandleAuthority.Authoritative) return true;
        return SnapshotMissing(handle) is not null || handle.HasVersion && ResolverContains(binding, handle) == true;
    }

    // `h.@missing`: whether the object is missing where that is known, otherwise nothing.
    private bool? HandleMissing(GesHandle handle)
    {
        RequireHost(handle);
        if (SnapshotMissing(handle) is { } missing) return missing;
        if (HandleBinding(handle) is not { } binding) return true;
        if (binding.Resolver.Authority == GesHandleAuthority.Authoritative)
            return !(ResolverContains(binding, handle) ?? Exists(binding, handle));
        return handle.HasVersion && ResolverContains(binding, handle) == true ? false : null;
    }

    // Whether this message's snapshot holds the object: false when it was resolved present, true when missing, null when
    // the snapshot does not hold it.
    private bool? SnapshotMissing(GesHandle handle)
        => _heldSnapshot?.Find(handle, out _);

    private static bool? ResolverContains(GesHandleBinding binding, GesHandle handle)
    {
        if (!binding.Type.TakesId(handle)) return false;
        try
        {
            return binding.Resolver.Contains(handle);
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw GesHandleStates.Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{handle.TypeName} failed.", handle.ToString(), exception);
        }
    }

    // Whether an authoritative resolver's object exists: a type with state reads the full state, a type without state
    // lists its objects.
    private bool Exists(GesHandleBinding binding, GesHandle handle)
    {
        if (binding.Type.HasState) return !ResolveHandleState(handle.WithView(default, binding.HasViews ? handle.Projection : "")).State.IsNothing;
        IReadOnlyList<GesHandle>? handles;
        try
        {
            handles = binding.Resolver.Handles(binding.Type.Part is null ? null : GesHandle.FromWire(binding.Type.Root!.Name, handle.Id, default, default, false));
        }
        catch (GesFatalRuntimeException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw GesHandleStates.Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{handle.TypeName} failed.", handle.ToString(), exception);
        }

        if (handles is null) return false;
        for (var index = 0; index < handles.Count; index++)
            if (handles[index] is { } listed && listed.Equals(handle)) return true;
        return false;
    }

    // `h as :State` gives the whole state of a handle with the full view, `h as :P` the state of a projection that is the
    // handle's view or narrows it; anything else is nothing.
    private bool TryCastHandleState(ushort destinationRegister, GesHandle handle, string typeName)
    {
        RequireHost(handle);
        if (HandleBinding(handle) is not { } binding) return false;
        var type = binding.Type;
        if (handle.Projection.Length == 0 && string.Equals(type.StateName, typeName, StringComparison.Ordinal))
        {
            var full = ResolveHandleState(handle).State;
            SetValue(destinationRegister, in full);
            return true;
        }

        if (type.FindProjection(typeName) is not { } target) return false;
        if (!string.Equals(handle.Projection, typeName, StringComparison.Ordinal) &&
            (handle.Projection.Length > 0 && (type.FindProjection(handle.Projection) is not { } view || !target.Declaration.Narrows(view.Declaration))))
        {
            return false;
        }

        // A resolver with several views answers the projection itself; a pinned handle keeps the state of its version.
        if (binding.HasViews && !handle.HasVersion && !string.Equals(handle.Projection, typeName, StringComparison.Ordinal)) handle = handle.WithView(default, typeName);
        var wider = ResolveHandleState(handle);
        var state = string.Equals(handle.Projection, typeName, StringComparison.Ordinal) || wider.State.IsNothing
            ? wider.State
            : ProjectUncharged(target.Declaration, wider.State);
        SetValue(destinationRegister, in state);
        return true;
    }

    // `c as :P` of a Record of a schema the projection P narrows: the Record of P with the taken fields, read along their
    // paths (specs/Language.md#projections). The projection comes from a handle type of the host whose state P narrows.
    private bool TryProjectRecord(ushort destinationRegister, in GesValue value, string recordName, string typeName)
    {
        if (ActiveProgram!.HandleResolvers is not { } resolvers)
        {
            // Only a host knows the projections of its handle types.
            if (WithoutHost && !ActiveProgram.NamesRecordType(typeName)) throw NeedsHost(":" + typeName);
            return false;
        }

        foreach (var binding in resolvers.Values)
        {
            if (binding.Type.FindProjection(typeName) is not { } target) continue;
            for (var source = target.Declaration.Source; source is not null; source = source.Source)
            {
                if (!string.Equals(source.Name, recordName, StringComparison.Ordinal)) continue;
                GesValue projected;
                try
                {
                    projected = ProjectUncharged(target.Declaration, value);
                }
                catch (GesWireException)
                {
                    projected = default;
                }

                if (projected.IsNothing) SetInvalidCast(destinationRegister, in value);
                else SetValue(destinationRegister, in projected);
                return true;
            }

            return false;
        }

        return false;
    }

    // The state of the object through the handle's view, or nothing when it is missing or not visible; the first answer
    // of the invocation is reused, and a cached full state serves narrower views unless the resolver keeps several.
    private GesHandleState ResolveHandleState(GesHandle handle)
    {
        if (ReferenceEquals(handle, _lastHandle)) return _lastState;
        // The host's own checks, hashes and projections of an answer build maps without charging the handler.
        var budget = _budget;
        var running = budget?.SuspendCharges() ?? false;
        GesHandleState state;
        try
        {
            state = ResolveHandleState1(handle);
        }
        finally
        {
            budget?.ResumeCharges(running);
        }

        _lastHandle = handle;
        _lastState = state;
        return state;
    }
    private GesHandleState ResolveHandleState1(GesHandle handle)
    {
        var states = _handleStates ??= new Dictionary<GesHandle, GesHandleState>(GesHandleStateComparer.Instance);
        if (states.TryGetValue(handle, out var cached)) return cached;
        RequireHost(handle);
        // Without a resolver, which only a read without a static type reaches, the object reads as missing.
        if (HandleBinding(handle) is not { } binding) return default;
        // A type without state has nothing to read; its resolver only lists objects and answers refs.
        if (!binding.Type.HasState) return default;
        // An id of several values that is not spelled canonically names no entry, so it reads as missing.
        if (!binding.Type.TakesId(handle)) return default;
        GesSchema? projection = null;
        if (handle.Projection.Length > 0)
        {
            projection = binding.Type.FindProjection(handle.Projection) ?? throw new GesVmException(new GesDiagnostic(GesDiagnosticPhase.Runtime,
                GesDiagnosticCodes.RuntimeInvalidHandleState, $"@{handle.TypeName} has no projection :{handle.Projection}.", Symbol: handle.ToString()));
            if (!binding.HasViews && CachedFull(states, handle) is { } wider)
            {
                var narrowed = GesHandleStates.Narrow(binding.Type, handle, projection, wider, ProjectionPlans);
                TargetState(in narrowed);
                states[handle] = narrowed;
                return narrowed;
            }
        }

        var cache = CacheOf(binding);
        var held = cache?.Find(binding.Type, handle, HandleParty);
        // A read of the version an earlier read without one picked up finds that state through the object the host holds.
        if (handle.HasVersion && held is not null && states.TryGetValue(held.Handle, out var picked) && GesHandleStates.VersionEquals(picked.Version, handle.Version))
            return picked;
        if (ResolveBatch(binding, handle, projection, states)) return states[handle];

        // The first read of the invocation passes the version of a state the host holds; an unchanged answer keeps it, and
        // the entry only moves up in use order.
        var call = _handleResolveCall ??= new GesHandleResolveCall { Projections = ProjectionPlans };
        var resolved = GesHandleStates.Resolve(binding, call, handle, projection, HandleParty, ModelChecks, held);
        var entry = held is not null && call.Unchanged ? cache!.Touch(held) : cache?.Store(binding.Type, handle, HandleParty, resolved, held);
        Cache(states, handle, in resolved, entry, binding.Resolver is GesInternalStore);
        return resolved;
    }

    // A full state the invocation already read for the same object and version, or for the object without a version.
    private static GesHandleState? CachedFull(Dictionary<GesHandle, GesHandleState> states, GesHandle handle)
    {
        if (states.TryGetValue(handle.WithView(handle.Version, ""), out var full) && !full.State.IsNothing) return full;
        if (handle.HasVersion && states.TryGetValue(handle.WithView(default, ""), out full) && !full.State.IsNothing) return full;
        return null;
    }

    // Caches a state for the invocation under the handle and the views it also answers; a state the host holds lends the
    // handles of the full view, so a later invocation adds them without allocating. The host's own storage (`isOwn`) gives the same
    // state again for the version it has, and a change makes the invocation forget both, so it needs no handle for the version.
    private void Cache(Dictionary<GesHandle, GesHandleState> states, GesHandle handle, in GesHandleState resolved, GesHandleCache.Entry? held = null, bool isOwn = false)
    {
        states[handle] = resolved;
        TargetState(in resolved);
        if (resolved.NotVisible) _handleContext?.RecordHandleNotVisible(handle.ToString());
        // A read without a version picks up the resolved one, so a later read of that version sees the same state; a
        // state the host holds is found through its object instead, without a handle for the version.
        if (!handle.HasVersion && !resolved.Version.IsNothing && held is null && !isOwn) states.TryAdd(handle.WithView(resolved.Version, handle.Projection), resolved);
        if (resolved.Full.IsNothing) return;
        var full = new GesHandleState(resolved.Full, resolved.FullVersion);
        states.TryAdd(held?.FullAlias ?? handle.WithView(default, ""), full);
        if (!resolved.FullVersion.IsNothing) states.TryAdd(held?.FullVersionAlias(resolved.FullVersion) ?? handle.WithView(resolved.FullVersion, ""), full);
    }

    // Adds a read to a batch with the version of a state the host holds.
    private GesHandleResolveCall AddCall(GesHandleResolveBatch batch, GesHandleBinding binding, GesHandle handle, GesSchema? projection)
        => batch.Add(handle, binding.Type, projection, HandleParty, CacheOf(binding)?.Find(binding.Type, handle, HandleParty) is { } held ? held.AnswerVersion : default);

    // Checks a batch call's answer and caches it for the invocation and the host.
    private void CacheChecked(Dictionary<GesHandle, GesHandleState> states, GesHandleBinding binding, GesHandleResolveCall call)
    {
        var cache = CacheOf(binding);
        var held = cache?.Find(binding.Type, call.Handle, HandleParty);
        // The check's own maps never charge the handler.
        var budget = _budget;
        var running = budget?.SuspendCharges() ?? false;
        GesHandleState state;
        try
        {
            state = held is null ? GesHandleStates.Check(binding.Type, call, ModelChecks) : GesHandleStates.Check(binding.Type, call, ModelChecks, held.State);
        }
        finally
        {
            budget?.ResumeCharges(running);
        }

        Cache(states, call.Handle, state, cache?.Store(binding.Type, call.Handle, HandleParty, state, held));
    }

    // Resolves the read handle together with the other uncached handles of its type, projection and part shape in a List of
    // the message, with the read's version rule (specs/HostRuntime.md#handles). False when no such List has another handle.
    private bool ResolveBatch(GesHandleBinding binding, GesHandle handle, GesSchema? projection, Dictionary<GesHandle, GesHandleState> states)
    {
        if (!_handleListsCollected) CollectHandleLists();
        if (_handleLists is not { Count: > 0 } lists) return false;
        for (var listIndex = 0; listIndex < lists.Count; listIndex++)
        {
            var list = lists[listIndex];
            var found = false;
            for (var index = 0; index < list.Length && !found; index++)
                found = list[index].ObjectValue is GesHandle element && element.Equals(handle) &&
                        (!handle.HasVersion || GesHandleStates.VersionEquals(element.Version, handle.Version));
            if (!found) continue;
            var batch = _handleResolveBatch ??= new GesHandleResolveBatch { Projections = ProjectionPlans };
            var seen = _handleBatchSeen ??= new HashSet<GesHandle>(GesHandleStateComparer.Instance);
            try
            {
                AddCall(batch, binding, handle, projection);
                seen.Add(handle);
                for (var index = 0; index < list.Length; index++)
                {
                    if (list[index].ObjectValue is not GesHandle element || !string.Equals(element.TypeName, handle.TypeName, StringComparison.Ordinal) ||
                        !string.Equals(element.Projection, handle.Projection, StringComparison.Ordinal) || element.HasPart != handle.HasPart)
                    {
                        continue;
                    }

                    var other = element.WithView(handle.HasVersion ? element.Version : default, handle.Projection);
                    if (states.ContainsKey(other) || !seen.Add(other) || !binding.Type.TakesId(other)) continue;
                    AddCall(batch, binding, other, projection);
                }

                if (batch.Count == 1) return false;
                GesHandleStates.ResolveMany(binding, batch);
                for (var index = 0; index < batch.Count; index++) CacheChecked(states, binding, batch[index]);
                return true;
            }
            finally
            {
                batch.End();
                seen.Clear();
            }
        }

        return false;
    }

    // Collects the Lists of the message's arguments, at any depth, that hold a handle.
    private void CollectHandleLists()
    {
        _handleListsCollected = true;
        if (ProcessingMessage is not { } message) return;
        var arguments = message.Arguments;
        Stack<GesValue>? pending = null;
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments.ValueAt(index);
            // A handle itself is no List; only containers can hold one.
            if (!argument.MayHoldHandle || argument.ValueKind == GesBytecodeTypeKind.Handle) continue;
            (pending ??= new Stack<GesValue>()).Push(argument);
        }

        if (pending is null) return;
        while (pending.TryPop(out var value))
        {
            switch (value.ValueKind)
            {
                case GesBytecodeTypeKind.List:
                {
                    var items = value.AsList();
                    var holds = false;
                    for (var index = 0; index < items.Length; index++)
                    {
                        if (items[index].ObjectValue is GesHandle) holds = true;
                        else if (items[index].MayHoldHandle) pending.Push(items[index]);
                    }

                    if (holds) (_handleLists ??= new List<GesValueSlice>()).Add(items);
                    break;
                }
                case GesBytecodeTypeKind.Message when value.ObjectValue is GameEventScriptMessage inner:
                    for (var index = 0; index < inner.Arguments.Count; index++)
                        if (inner.Arguments.ValueAt(index).MayHoldHandle) pending.Push(inner.Arguments.ValueAt(index));
                    break;
                // A lazy Record holds handles only in its Handle and Nested fields; they are read without building its map.
                case GesBytecodeTypeKind.Custom when value.ObjectValue is GesCustomObject { Lazy: { } lazy }:
                {
                    var kinds = lazy.Shape.Kinds;
                    for (var index = 0; index < kinds.Length; index++)
                    {
                        if (kinds[index] is not (GesRecordFieldKind.Handle or GesRecordFieldKind.Nested)) continue;
                        var field = lazy.ReadField(index);
                        if (field.MayHoldHandle) pending.Push(field);
                    }

                    break;
                }
                case GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom when value.AsMap() is { } map:
                    for (var index = 0; index < map.Length; index++)
                        if (map.ValueAt(index).MayHoldHandle) pending.Push(map.ValueAt(index));
                    break;
                case GesBytecodeTypeKind.Nothing when value.ObjectValue is GesFailure failure:
                    pending.Push(failure.Details);
                    break;
            }
        }
    }
}
