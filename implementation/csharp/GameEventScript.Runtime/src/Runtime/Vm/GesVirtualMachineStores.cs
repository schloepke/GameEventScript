// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

// Store reads `@X[:count]`, `@X[:keys]`, `@X[:values]`, `@X[:entries]` and the same of one root's parts `@X(root)`
// (specs/Language.md#stores, specs/HostRuntime.md#stores).
internal partial class GesVirtualMachine
{
    internal enum StoreSelector : byte
    {
        Count,
        Keys,
        Values,
        Entries,
    }

    private static readonly string[] StoreEntryKeys = ["key", "value"];
    private static readonly Comparison<GesHandle> HandleOrder = static (left, right) => left.CompareTo(right);

    // The handles each store or root's parts the running invocation listed, in key order; null for a type that does not
    // enumerate. It survives pauses and ends with the invocation like the state cache. Of a resolver with several views each
    // projection has handles of its own, which carry it; of any other the view is empty.
    private Dictionary<(string Type, GesHandle? Root, string View), GesHandle[]?>? _storeHandles;

    // The enumerations of sources that run in the invocation, one per type and root.
    private Dictionary<(string Type, GesHandle? Root), StoreEnumeration>? _storeEnumerations;

    private void ClearStoreHandles() => _storeHandles?.Clear();

    // The opcode handlers of the eight store reads; with the Iterate flag a read of keys, values or entries writes an
    // iterator that reads the store lazily (specs/Bytecode.md#canonical-opcode-field-map).
    private void ExecuteCountStore(ushort destinationRegister, ushort typeTextPointer) => ReadStore(destinationRegister, typeTextPointer, StoreSelector.Count, 0);

    private void ExecuteKeysOfStore(ushort destinationRegister, ushort typeTextPointer, byte flags) => ReadStore(destinationRegister, typeTextPointer, StoreSelector.Keys, flags);

    private void ExecuteValuesOfStore(ushort destinationRegister, ushort typeTextPointer, byte flags) =>
        ReadStore(destinationRegister, typeTextPointer, StoreSelector.Values, flags);

    private void ExecuteEntriesOfStore(ushort destinationRegister, ushort typeTextPointer, byte flags) =>
        ReadStore(destinationRegister, typeTextPointer, StoreSelector.Entries, flags);

    private void ExecuteCountParts(ushort destinationRegister, ushort typeTextPointer, in GesValue rootValue) =>
        ReadStoreParts(destinationRegister, typeTextPointer, rootValue, StoreSelector.Count, 0);

    private void ExecuteKeysOfParts(ushort destinationRegister, ushort typeTextPointer, in GesValue rootValue, byte flags) =>
        ReadStoreParts(destinationRegister, typeTextPointer, rootValue, StoreSelector.Keys, flags);

    private void ExecuteValuesOfParts(ushort destinationRegister, ushort typeTextPointer, in GesValue rootValue, byte flags) =>
        ReadStoreParts(destinationRegister, typeTextPointer, rootValue, StoreSelector.Values, flags);

    private void ExecuteEntriesOfParts(ushort destinationRegister, ushort typeTextPointer, in GesValue rootValue, byte flags) =>
        ReadStoreParts(destinationRegister, typeTextPointer, rootValue, StoreSelector.Entries, flags);

    private void ReadStore(ushort destinationRegister, ushort typeTextPointer, StoreSelector selector, byte flags)
    {
        if (StoreBinding(new HandleTypeText(FetchStringByPointer(typeTextPointer)), out var projection) is not { } binding)
        {
            SetNothing(destinationRegister);
            return;
        }

        ReadStore(destinationRegister, binding, projection, null, selector, flags);
    }

    private void ReadStoreParts(ushort destinationRegister, ushort typeTextPointer, in GesValue rootValue, StoreSelector selector, byte flags)
    {
        // Only a handle of the root type names a root; any other value, like a type without a resolver, reads nothing.
        if (StoreBinding(new HandleTypeText(FetchStringByPointer(typeTextPointer)), out var projection) is not { } binding || binding.Type.Part is null ||
            binding.Type.Root is not { } rootType || rootValue.ObjectValue is not GesHandle given || given.HasPart ||
            !string.Equals(given.TypeName, rootType.Name, StringComparison.Ordinal))
        {
            SetNothing(destinationRegister, in rootValue);
            return;
        }

        ReadStore(destinationRegister, binding, projection, given.WithView(default, ""), selector, flags);
    }

    private void ReadStore(ushort destinationRegister, GesHandleBinding binding, GesSchema? projection, GesHandle? root, StoreSelector selector, byte flags)
    {
        // A filtered view lists only the objects that pass its rules, which its states tell.
        var filtered = projection?.Declaration.IsFiltered == true;
        if ((flags & (byte)GesInstructionFlag.Iterate) == 0)
        {
            var handles = StoreHandles(binding, projection, root, filtered || selector is StoreSelector.Values or StoreSelector.Entries);
            if (projection is null || handles is null) WriteStore(destinationRegister, binding, handles, selector);
            else WriteStoreView(destinationRegister, binding, projection, handles, selector);
            return;
        }

        // A lazy read takes the handles once, then reads each state when the iteration reaches it; a source that
        // enumerates delivers each state with its handle, unless only the keys are read.
        var key = (binding.Type.Name, root);
        StoreIterator? iterator = null;
        var states = filtered || selector != StoreSelector.Keys;
        if (!binding.HasViews && (states || _storeEnumerations?.ContainsKey(key) == true) && (_storeHandles is null || !_storeHandles.ContainsKey((key.Name, root, ""))) &&
            StoreEnumerationOf(binding, root) is { } enumeration)
            iterator = new StoreIterator(this, binding, projection, selector, null, enumeration);

        if (iterator is null && StoreHandles(binding, projection, root, states) is { } listed) iterator = new StoreIterator(this, binding, projection, selector, listed, null);
        if (iterator is null) SetNothing(destinationRegister);
        else SetIterator(destinationRegister, iterator);
    }

    private GesHandleBinding? StoreBinding(string typeName)
        => StagedBinding(typeName) is { } staged ? staged : ActiveProgram!.HandleResolvers is { } resolvers && resolvers.TryGetValue(typeName, out var binding) ? binding : null;

    // The binding of a store's type and the projection it is read through, if any; null when the host has no resolver of
    // the type or the type no such projection.
    private GesHandleBinding? StoreBinding(in HandleTypeText text, out GesSchema? projection)
    {
        projection = null;
        if (StoreBinding(text.Text.Substring(1, text.NameLength)) is not { } binding) return null;
        if (!text.Projected) return binding;
        projection = binding.Type.FindProjection(text.Projection);
        return projection is null ? null : binding;
    }

    // A store read through a projection: the handles carry the view, the states are projected, and a filtered view keeps
    // only the objects that pass its rules.
    private void WriteStoreView(ushort destinationRegister, GesHandleBinding binding, GesSchema projection, GesHandle[] handles, StoreSelector selector)
    {
        var filtered = projection.Declaration.IsFiltered;
        if (selector == StoreSelector.Count && !filtered)
        {
            SetInteger(destinationRegister, handles.Length);
            return;
        }

        if (filtered || selector != StoreSelector.Keys) StoreStates(binding, handles, binding.HasViews ? projection : null);
        var elements = new List<GesValue>(handles.Length);
        foreach (var handle in handles)
        {
            var state = filtered || selector != StoreSelector.Keys ? StoreView(binding, projection, handle).State : default;
            if (filtered && state.IsNothing) continue;
            if (selector != StoreSelector.Count) elements.Add(StoreElement(selector, handle.WithView(default, projection.Name), state));
            else elements.Add(default);
        }

        if (selector == StoreSelector.Count) SetInteger(destinationRegister, elements.Count);
        else SetList(destinationRegister, elements.ToArray());
    }

    // The state of an object through a projection, narrowed from the full state the invocation read and cached for the
    // view's handle; a resolver with several views answered it itself.
    private GesHandleState StoreView(GesHandleBinding binding, GesSchema projection, GesHandle handle)
    {
        var states = _handleStates!;
        var view = handle.WithView(default, projection.Name);
        if (states.TryGetValue(view, out var known)) return known;
        var narrowed = NarrowUncharged(binding.Type, view, projection, states[handle]);
        states[view] = narrowed;
        return narrowed;
    }

    private void WriteStore(ushort destinationRegister, GesHandleBinding binding, GesHandle[]? handles, StoreSelector selector)
    {
        if (handles is null)
        {
            SetNothing(destinationRegister);
            return;
        }

        switch (selector)
        {
            case StoreSelector.Count:
                SetInteger(destinationRegister, handles.Length);
                return;
            case StoreSelector.Keys:
            {
                var keys = new GesValue[handles.Length];
                for (var index = 0; index < handles.Length; index++) keys[index].SetHandle(handles[index]);
                SetList(destinationRegister, keys);
                return;
            }
        }

        var states = StoreStates(binding, handles, null);
        if (selector == StoreSelector.Values)
        {
            SetList(destinationRegister, states);
            return;
        }

        var entries = new GesValue[handles.Length];
        for (var index = 0; index < handles.Length; index++)
        {
            var pair = new GesValue[2];
            pair[0].SetHandle(handles[index]);
            pair[1] = states[index];
            entries[index].SetMap(new GesValueMap(StoreEntryKeys, pair, 2));
        }

        SetList(destinationRegister, entries);
    }

    // The resolver's handles of the store, or of one root's parts, checked, without version or view and in key order; the
    // first answer of the invocation is reused. A read of states prefers the source's enumeration, a read of keys or the
    // count its listing, which reads no state.
    private GesHandle[]? StoreHandles(GesHandleBinding binding, GesSchema? projection, GesHandle? root, bool states)
    {
        var cache = _storeHandles ??= new Dictionary<(string Type, GesHandle? Root, string View), GesHandle[]?>();
        var view = binding.HasViews && projection is not null ? projection.Name : "";
        var key = (binding.Type.Name, root, view);
        if (cache.TryGetValue(key, out var cached)) return cached;
        // A running enumeration answers every read of its store, so the invocation lists it once. Several views are only listed.
        var running = _storeEnumerations?.ContainsKey((binding.Type.Name, root)) == true;
        var listed = (states || running) && !binding.HasViews ? null : GesHandleStates.Handles(binding, root, view);
        if (listed is null && !binding.HasViews && StoreEnumerationOf(binding, root) is { } enumeration)
        {
            // An enumerating source lists its handles with their states; draining it caches both.
            using var drain = new StoreIterator(this, binding, null, StoreSelector.Keys, null, enumeration);
            while (drain.Next().HasValue)
            {
            }

            return cache[key];
        }

        if (states && !binding.HasViews) listed = GesHandleStates.Handles(binding, root);
        GesHandle[]? handles = null;
        if (listed is not null)
        {
            var type = binding.Type;
            var hasPart = type.Part is not null;
            handles = new GesHandle[listed.Count];
            for (var index = 0; index < handles.Length; index++)
            {
                var handle = listed[index];
                if (handle is null) throw GesHandleStates.InvalidHandles(type, "a missing handle");
                if (!string.Equals(handle.TypeName, type.Name, StringComparison.Ordinal) || handle.HasPart != hasPart)
                    throw GesHandleStates.InvalidHandles(type, $"the handle {handle} of another type");
                if (root is not null && !GesHandle.FromWire(root.TypeName, handle.Id, default, default, false).Equals(root))
                    throw GesHandleStates.InvalidHandles(type, $"the handle {handle} of another root");
                handles[index] = handle.WithView(default, view);
            }

            Array.Sort(handles, HandleOrder);
            for (var index = 1; index < handles.Length; index++)
                if (handles[index].Equals(handles[index - 1]))
                    throw GesHandleStates.InvalidHandles(type, $"the handle {handles[index]} twice");
        }

        cache[key] = handles;
        return handles;
    }

    // The full state of the handle at `index`, or of its view with a projection, resolving it with up to StoreBatch uncached
    // handles after it in one batch.
    private GesValue StoreStateAt(GesHandleBinding binding, GesHandle[] handles, int index, GesSchema? projection)
    {
        var states = _handleStates ??= new Dictionary<GesHandle, GesHandleState>(GesHandleStateComparer.Instance);
        if (states.TryGetValue(handles[index], out var known)) return known.State;
        var batch = _handleResolveBatch ??= new GesHandleResolveBatch();
        try
        {
            for (var next = index; next < handles.Length && batch.Count < StoreBatch; next++)
                if (!states.ContainsKey(handles[next]))
                    AddCall(batch, binding, handles[next], projection);
            GesHandleStates.ResolveMany(binding, batch);
            for (var call = 0; call < batch.Count; call++) CacheChecked(states, binding, batch[call]);
        }
        finally
        {
            batch.End();
        }

        return states[handles[index]].State;
    }

    // The state an enumerating source delivered with its handle, checked and normalized like a resolver's answer and
    // cached, unless the invocation already holds one.
    private GesValue StoreStateDelivered(GesHandleBinding binding, GesHandle listed, GesHandle handle, GesValue state)
    {
        var states = _handleStates ??= new Dictionary<GesHandle, GesHandleState>(GesHandleStateComparer.Instance);
        if (states.TryGetValue(handle, out var known)) return known.State;
        var batch = _handleResolveBatch ??= new GesHandleResolveBatch();
        try
        {
            var call = batch.Add(handle, binding.Type, null, HandleParty);
            if (listed.HasVersion) call.SetState(state, listed.Version);
            else call.SetState(state);
            CacheChecked(states, binding, call);
        }
        finally
        {
            batch.End();
        }

        return states[handle].State;
    }

    // The value of one element of a store read: the handle, its state or an entry Map of both.
    private static GesValue StoreElement(StoreSelector selector, GesHandle handle, GesValue state)
    {
        var value = default(GesValue);
        switch (selector)
        {
            case StoreSelector.Keys:
                value.SetHandle(handle);
                break;
            case StoreSelector.Values:
                value = state;
                break;
            default:
                var pair = new GesValue[2];
                pair[0].SetHandle(handle);
                pair[1] = state;
                value.SetMap(new GesValueMap(StoreEntryKeys, pair, 2));
                break;
        }

        return value;
    }

    private const int StoreBatch = 32;

    // The lazy iteration of a store read: over the handles the invocation listed, reading each uncached state when it is
    // reached together with the next uncached ones, or over the shared enumeration of a source.
    private sealed class StoreIterator : IGesIterator, IDisposable
    {
        private readonly GesVirtualMachine _vm;
        private readonly GesHandleBinding _binding;
        private readonly GesSchema? _projection;
        private readonly bool _filtered;
        private readonly StoreSelector _selector;
        private readonly GesHandle[]? _handles;
        private StoreEnumeration? _enumeration;
        private int _index;

        internal StoreIterator(GesVirtualMachine vm, GesHandleBinding binding, GesSchema? projection, StoreSelector selector, GesHandle[]? handles,
            StoreEnumeration? enumeration)
        {
            _vm = vm;
            _binding = binding;
            _projection = projection;
            _filtered = projection?.Declaration.IsFiltered == true;
            _selector = selector;
            _handles = handles;
            _enumeration = enumeration;
            if (enumeration is not null) enumeration.Readers++;
        }

        public GesIteratorResult Next()
        {
            while (true)
            {
                GesHandle handle;
                GesValue state;
                if (_handles is not null)
                {
                    if (_index >= _handles.Length) return default;
                    handle = _handles[_index];
                    state = _selector == StoreSelector.Keys && !_filtered ? default : _vm.StoreStateAt(_binding, _handles, _index, _binding.HasViews ? _projection : null);
                    _index++;
                }
                else
                {
                    if (_enumeration is null || !_enumeration.Read(_index, out handle, out state))
                    {
                        Dispose();
                        return default;
                    }

                    _index++;
                }

                // Through a projection the state narrows to the view, and a filtered view skips the objects outside it.
                if (_projection is not null)
                {
                    if (_selector != StoreSelector.Keys || _filtered) state = _vm.StoreView(_binding, _projection, handle).State;
                    if (_filtered && state.IsNothing) continue;
                    handle = handle.WithView(default, _projection.Name);
                }

                var element = StoreElement(_selector, handle, state);
                return new GesIteratorResult(in element);
            }
        }

        // A read that ends early lets go of the enumeration, which ends with its last reader.
        public void Dispose()
        {
            var enumeration = _enumeration;
            _enumeration = null;
            if (enumeration is not null && --enumeration.Readers == 0) enumeration.End();
        }
    }

    // A source's enumeration of a store or of one root's parts, read once per invocation and shared by every read of the
    // same type and root while it runs: it checks that the handles ascend strictly in key order, keeps each entry with its
    // checked state and, once complete, records the handles for the invocation. It ends, disposing the source, when it
    // completes, fails, loses its last reader, a commit changes an entry of its type or the invocation ends.
    private sealed class StoreEnumeration
    {
        private readonly GesVirtualMachine _vm;
        private readonly GesHandleBinding _binding;
        private readonly GesHandle? _root;
        private readonly List<GesHandle> _handles = [];
        private readonly List<GesValue> _states = [];
        private IEnumerator<(GesHandle Handle, GesValue State)>? _source;
        private bool _changed;

        internal StoreEnumeration(GesVirtualMachine vm, GesHandleBinding binding, GesHandle? root, IEnumerator<(GesHandle Handle, GesValue State)> source)
        {
            _vm = vm;
            _binding = binding;
            _root = root;
            _source = source;
        }

        internal int Readers { get; set; }

        // The entry at `index`, enumerating up to it; false past the last one.
        internal bool Read(int index, out GesHandle handle, out GesValue state)
        {
            while (index >= _handles.Count)
            {
                if (_source is null && _changed)
                    throw GesHandleStates.Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The store @{_binding.Type.Name} changed while a read enumerated it.",
                        "@" + _binding.Type.Name);
                if (_source is null || !Advance())
                {
                    handle = null!;
                    state = default;
                    return false;
                }
            }

            handle = _handles[index];
            state = _states[index];
            return true;
        }

        private bool Advance()
        {
            try
            {
                if (!MoveNext(out var listed, out var delivered))
                {
                    (_vm._storeHandles ??= new Dictionary<(string Type, GesHandle? Root, string View), GesHandle[]?>())[(_binding.Type.Name, _root, "")] = _handles.ToArray();
                    End();
                    return false;
                }

                var type = _binding.Type;
                if (listed is null) throw GesHandleStates.InvalidHandles(type, "a missing handle");
                if (!string.Equals(listed.TypeName, type.Name, StringComparison.Ordinal) || listed.HasPart != (type.Part is not null))
                    throw GesHandleStates.InvalidHandles(type, $"the handle {listed} of another type");
                if (_root is not null && !GesHandle.FromWire(_root.TypeName, listed.Id, default, default, false).Equals(_root))
                    throw GesHandleStates.InvalidHandles(type, $"the handle {listed} of another root");
                GesHandleStates.CheckListed(type, listed);
                var handle = listed.WithView(default, "");
                if (_handles.Count > 0 && _handles[_handles.Count - 1].CompareTo(handle) >= 0)
                    throw GesHandleStates.InvalidHandles(type, $"the handle {handle} out of key order");
                var state = _vm.StoreStateDelivered(_binding, listed, handle, delivered);
                _handles.Add(handle);
                _states.Add(state);
                return true;
            }
            catch
            {
                // A failed enumeration fails the read; its source is disposed at once.
                End();
                throw;
            }
        }

        private bool MoveNext(out GesHandle? handle, out GesValue state)
        {
            try
            {
                if (_source!.MoveNext())
                {
                    (handle, state) = _source.Current;
                    return true;
                }
            }
            catch (GesFatalRuntimeException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw GesHandleStates.Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The source of @{_binding.Type.Name} failed to enumerate.",
                    "@" + _binding.Type.Name, exception);
            }

            handle = null;
            state = default;
            return false;
        }

        // Ends an enumeration whose type a commit changed: a reader that reaches past the entries already read fails
        // instead of stopping early, also when the source had none left, since an ended source is asked nothing more.
        internal void EndChanged()
        {
            if (_source is null) return;
            _changed = true;
            End();
        }

        // Disposes the source and stops sharing the enumeration; the entries already read stay readable.
        internal void End()
        {
            var source = _source;
            if (source is null) return;
            _source = null;
            var key = (_binding.Type.Name, _root);
            if (_vm._storeEnumerations is { } running && running.TryGetValue(key, out var current) && ReferenceEquals(current, this)) running.Remove(key);
            source.Dispose();
        }
    }

    // The enumeration of the store or of one root's parts that runs in the invocation, or a new one when the source
    // enumerates; null when it does not.
    private StoreEnumeration? StoreEnumerationOf(GesHandleBinding binding, GesHandle? root)
    {
        var key = (binding.Type.Name, root);
        if (_storeEnumerations is { } running && running.TryGetValue(key, out var current)) return current;
        if (GesHandleStates.Enumerate(binding, root) is not { } source) return null;
        var enumeration = new StoreEnumeration(this, binding, root, source);
        (_storeEnumerations ??= new Dictionary<(string Type, GesHandle? Root), StoreEnumeration>())[key] = enumeration;
        return enumeration;
    }

    // Ends the running enumerations of one type, whose entries a commit changed: a later read enumerates afresh, and a
    // read still running fails when it needs another entry.
    private void EndStoreEnumerations(string type)
    {
        if (_storeEnumerations is not { Count: > 0 } running) return;
        List<StoreEnumeration>? stale = null;
        foreach (var (key, enumeration) in running)
            if (string.Equals(key.Type, type, StringComparison.Ordinal)) (stale ??= []).Add(enumeration);
        if (stale is null) return;
        foreach (var enumeration in stale) enumeration.EndChanged();
    }

    // Ends the enumerations still running when the invocation ends, also after a fault.
    private void EndStoreEnumerations()
    {
        if (_storeEnumerations is not { Count: > 0 } running) return;
        var open = new List<StoreEnumeration>(running.Values);
        running.Clear();
        foreach (var enumeration in open) enumeration.End();
    }

    // The full states of the handles, or those of their view with a projection, nothing for a missing or invisible one;
    // uncached ones resolve in one batch.
    private GesValue[] StoreStates(GesHandleBinding binding, GesHandle[] handles, GesSchema? projection)
    {
        var states = _handleStates ??= new Dictionary<GesHandle, GesHandleState>(GesHandleStateComparer.Instance);
        var batch = _handleResolveBatch ??= new GesHandleResolveBatch();
        try
        {
            foreach (var handle in handles)
                if (!states.ContainsKey(handle))
                    AddCall(batch, binding, handle, projection);
            if (batch.Count > 0)
            {
                GesHandleStates.ResolveMany(binding, batch);
                for (var index = 0; index < batch.Count; index++) CacheChecked(states, binding, batch[index]);
            }
        }
        finally
        {
            batch.End();
        }

        var values = new GesValue[handles.Length];
        for (var index = 0; index < handles.Length; index++) values[index] = states[handles[index]].State;
        return values;
    }
}
