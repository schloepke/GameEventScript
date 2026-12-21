// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

// The states a host holds across handler invocations (specs/HostRuntime.md#state-cache): per type, identity, projection and
// party the last answered state with a version and the version its answer carried, which the first read of a later
// invocation passes to the resolver as the held version. Only types with versions are held, never the host's own stores.
// The least recently used entries go beyond the limit; an entry the running or paused invocation read stays until it ends.
internal sealed class GesHandleCache(int limit)
{
    internal const int DefaultLimit = 1024;

    // One held state. The entries of one object form a chain from the one the index holds.
    internal sealed class Entry(GesHandle handle, int party)
    {
        internal GesHandle Handle { get; } = handle;
        internal string Projection => Handle.Projection;
        internal int Party { get; } = party;
        internal GesHandleState State { get; set; }

        // The version the answer carried, which the resolver compares a later call's held version with: for a type
        // versioned by hash(#ges) the hash of the schema it answered.
        internal GesValue AnswerVersion { get; set; }

        internal Entry? Next { get; set; }
        internal Entry? Newer { get; set; }
        internal Entry? Older { get; set; }
        internal long Pin { get; set; }

        private GesHandle? _fullAlias;
        private GesHandle? _fullVersionAlias;

        // The handles of the full view without and with the version, kept so a later invocation caches them without allocating.
        internal GesHandle FullAlias => _fullAlias ??= Handle.WithView(default, "");

        internal GesHandle FullVersionAlias(GesValue version)
            => _fullVersionAlias is { } alias && GesHandleStates.VersionEquals(alias.Version, version) ? alias : _fullVersionAlias = Handle.WithView(version, "");
    }

    private readonly Dictionary<GesHandle, Entry> _objects = new();
    private Entry? _newest;
    private Entry? _oldest;
    private long _stamp = 1;
    private bool _pinning;

    internal int Limit { get; } = limit;
    internal int Count { get; private set; }
    internal long Evictions { get; private set; }

    // Whether the cache holds states of the type: one with versions that is no internal store, while the limit allows any.
    internal bool Holds(GesHandleType type) => Limit > 0 && type.Version != GesHandleVersionKind.None && !type.IsInternal;

    // The entry for the handle's object, view and the party; a handle with a version finds only an entry of that version.
    internal Entry? Find(GesHandleType type, GesHandle handle, int party)
    {
        if (Count == 0 || !Holds(type) || !_objects.TryGetValue(handle, out var entry)) return null;
        while (entry is not null && (entry.Party != party || !string.Equals(entry.Projection, handle.Projection, StringComparison.Ordinal))) entry = entry.Next;
        if (entry is null || (handle.HasVersion && !GesHandleStates.VersionEquals(entry.State.Version, handle.Version))) return null;
        return entry;
    }

    // Keeps the checked answer to a read of the handle as the most recently used entry; an answer without a state or a
    // version drops the entry. `held` is the entry the read found, if any.
    internal Entry? Store(GesHandleType type, GesHandle handle, int party, in GesHandleState state, Entry? held)
    {
        if (!Holds(type)) return null;
        var version = state.AnswerVersion;
        var entry = held ?? Lookup(handle, party);
        if (version.IsNothing)
        {
            if (entry is not null) Remove(entry);
            return null;
        }

        if (entry is null)
        {
            entry = new Entry(handle.HasVersion ? handle.WithView(default, handle.Projection) : handle, party);
            if (_objects.TryGetValue(handle, out var first)) entry.Next = first.Next;
            if (first is null) _objects.Add(entry.Handle, entry);
            else first.Next = entry;
            Count++;
        }
        else Unlink(entry);

        entry.State = state;
        entry.AnswerVersion = version;
        entry.Pin = _pinning ? _stamp : 0;
        entry.Older = _newest;
        if (_newest is not null) _newest.Newer = entry;
        _newest = entry;
        _oldest ??= entry;
        if (Count > Limit) Trim();
        return entry;
    }

    // Keeps an entry whose state an unchanged answer kept as the most recently used one.
    internal Entry Touch(Entry entry)
    {
        entry.Pin = _pinning ? _stamp : 0;
        if (ReferenceEquals(_newest, entry)) return entry;
        Unlink(entry);
        entry.Older = _newest;
        if (_newest is not null) _newest.Newer = entry;
        _newest = entry;
        _oldest ??= entry;
        return entry;
    }

    private Entry? Lookup(GesHandle handle, int party)
    {
        if (!_objects.TryGetValue(handle, out var entry)) return null;
        while (entry is not null && (entry.Party != party || !string.Equals(entry.Projection, handle.Projection, StringComparison.Ordinal))) entry = entry.Next;
        return entry;
    }

    // A handler invocation starts: the entries it reads stay until it ends, beyond the limit if needed.
    internal void BeginInvocation() => _pinning = true;

    internal void EndInvocation()
    {
        if (!_pinning) return;
        _pinning = false;
        _stamp++;
        if (Count > Limit) Trim();
    }

    private void Trim()
    {
        for (var entry = _oldest; entry is not null && Count > Limit;)
        {
            var newer = entry.Newer;
            if (!_pinning || entry.Pin != _stamp)
            {
                Remove(entry);
                Evictions++;
            }

            entry = newer;
        }
    }

    // Drops every entry of the object, of any view and party.
    internal void Forget(GesHandle handle)
    {
        if (Count == 0 || !_objects.Remove(handle, out var entry)) return;
        for (; entry is not null; entry = entry.Next)
        {
            Unlink(entry);
            Count--;
        }
    }

    // Drops every entry of the type.
    internal void Forget(string typeName)
    {
        for (var entry = _oldest; entry is not null;)
        {
            var newer = entry.Newer;
            if (string.Equals(entry.Handle.TypeName, typeName, StringComparison.Ordinal)) Remove(entry);
            entry = newer;
        }
    }

    internal void Clear()
    {
        _objects.Clear();
        _newest = null;
        _oldest = null;
        Count = 0;
    }

    private void Remove(Entry entry)
    {
        Unlink(entry);
        Count--;
        var first = _objects[entry.Handle];
        if (ReferenceEquals(first, entry))
        {
            if (entry.Next is { } next)
            {
                _objects.Remove(entry.Handle);
                _objects.Add(next.Handle, next);
            }
            else _objects.Remove(entry.Handle);
            return;
        }

        while (!ReferenceEquals(first.Next, entry)) first = first.Next!;
        first.Next = entry.Next;
    }

    private void Unlink(Entry entry)
    {
        if (entry.Newer is { } newer) newer.Older = entry.Older;
        else if (ReferenceEquals(_newest, entry)) _newest = entry.Older;
        if (entry.Older is { } older) older.Newer = entry.Newer;
        else if (ReferenceEquals(_oldest, entry)) _oldest = entry.Newer;
        entry.Newer = null;
        entry.Older = null;
    }
}
