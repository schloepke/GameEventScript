// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// The shared push round (specs/Network.md#push-work): one store change pushed to all connections of an owning side at once. The
// connections whose resolve calls see the same inputs form a group, which the resolver answers once per entry; the owner entry
// table checks, encodes and hashes each answered state once and writes each entry record once per base the receivers hold.
// The round finds the store once and each changed entry's slot in the owner entry table once; what remains per connection is
// its coverage, the comparison with what it holds by slot number and its pushed frame.
public sealed partial class GesNetworkConnection
{
    private GesNetworkConnection[]? _self;

    // The owner work this connection shares with the other connections of its server end; a lone connection owns its own.
    internal GesNetworkOwnerShare? OwnerShare { get; set; }

    // Owner: pushes the changed entries of a store that the receiver's subscriptions cover as one pushed frame.
    private void PushChanges(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        => PushRound(_self ??= [this], typeName, created, changed, removed);

    // Pushes one store change to every connection that owns the store and has subscriptions: each receives one pushed frame with
    // the changed entries its subscriptions cover, as if it had pushed alone. A failing resolver closes the connections of its
    // group, an entry that fits no frame or a full send queue the connection concerned.
    internal static void PushRound(
        IReadOnlyList<GesNetworkConnection> connections, string typeName, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed)
    {
        if (typeName is null) return;
        GesNetworkPushRound? round = null;
        GesBoundNetwork? network = null;
        GesNetworkStore? store = null;
        try
        {
            foreach (var connection in connections)
            {
                if (!connection.Live) continue;
                // The connections of a server end share their network: its store is found once.
                if (!ReferenceEquals(connection.Network, network))
                {
                    network = connection.Network;
                    store = network.FindStore(typeName);
                }

                if (store is null) continue;
                var link = connection._storeLinks[store.Index];
                if (!link.Owner || link.Binding is null || link.Subscribers.Count == 0) continue;
                var entries = connection.OwnerEntries(link);
                if (round is null)
                {
                    round = connection.OwnerShare!.Round;
                    // A resolver that commits a change while a round runs starts a round of its own.
                    if (round.Running) round = new GesNetworkPushRound();
                    round.Begin(typeName, created, changed, removed, entries);
                }

                if (round.Identities.Count == 0) return;
                round.Add(connection, link, store.Index, entries);
            }

            if (round is null) return;
            for (var group = 0; group < round.GroupCount; group++) round.GroupAt(group).Push(round);
        }
        finally
        {
            round?.End();
        }
    }

    // Owner: writes the pushed frame of one connection from its group's answers: for each covered entry the marker or the entry
    // record the owner entry table wrote for the base the connection holds; nothing when no entry changed for it. Each entry
    // takes one lookup by slot number in the held map; the group's entry keeps the record of the last base written.
    private void WritePushed(Link link, int index, GesNetworkOwnerEntries entries, GesNetworkPushRound round, GesNetworkPushGroup group, List<int> positions)
    {
        if (!Live) return;
        try
        {
            _storeBody.Clear();
            _storeCount = 0;
            var written = false;
            foreach (var position in positions)
            {
                var pushed = group.At(position);
                var slot = round.Slot(entries, position);
                var held = link.HeldOf(slot);
                // Unchanged answers the group's held version; a connection that holds another one takes the answer without it.
                var unchanged = pushed.Unchanged;
                var fresh = unchanged && !(held is not null && GesHandleStates.VersionEquals(held.Answer, pushed.Passed));
                if (fresh) unchanged = false;
                var state = fresh ? pushed.FreshState : pushed.State;
                var taken = slot;
                var entry = PutEntry(
                    link, entries, round.Identities[position], round.Ids[position], ref slot, held, state.NotVisible, state.AnswerVersion, unchanged,
                    fresh ? pushed.FreshOwned : pushed.Owned, true, pushed, out var write);
                if (!ReferenceEquals(slot, taken)) round.Keep(entries, position, slot);
                if (!write) continue;
                if (entry.Length + Link.HeaderBytes > link.FrameLimit)
                {
                    Fail(GesNetworkCodes.StoreFailed, link.Type.Name);
                    return;
                }

                if (_storeBody.Length + entry.Length + Link.HeaderBytes > link.FrameLimit && !WriteEntriesPage(index, Link.Pushed, false)) return;
                _storeBody.WriteBytes(entry);
                _storeCount++;
                written = true;
            }

            if (written) WriteEntriesPage(index, Link.Pushed, true);
        }
        catch (Exception exception) when (exception is GesVmException or GesWireException or ArgumentException or InvalidOperationException)
        {
            FailStore(link, exception);
        }
    }

    // Closes the connection for a failed owner answer: the detail the peer receives names the type; the error's message stays on
    // this side as the closed event's cause.
    private bool FailStore(Link link, Exception exception)
    {
        if (State != GesNetworkState.Closed) _closeCause = Cause(exception);
        return Fail(GesNetworkCodes.StoreFailed, link.Type.Name);
    }

    // A hash of the party values, which groups connections in a push round; equal values have equal hashes.
    private static int PartyHash(GesValueMap map)
    {
        var hash = new HashCode();
        for (var index = 0; index < map.Length; index++)
        {
            hash.Add(map.KeyAt(index), StringComparer.Ordinal);
            hash.Add(map.ValueAt(index));
        }

        return hash.ToHashCode();
    }

    // The members of a push group: connections whose resolve calls see the same resolver, host, party, party values and entry table.
    internal readonly record struct PushKey(GesNetworkConnection Connection, Link Link, GesNetworkOwnerEntries Entries);

    internal sealed class PushKeyComparer : IEqualityComparer<PushKey>
    {
        internal static readonly PushKeyComparer Instance = new();

        public bool Equals(PushKey left, PushKey right)
            => ReferenceEquals(left.Entries, right.Entries) && ReferenceEquals(left.Link.Binding!.Resolver, right.Link.Binding!.Resolver) &&
               ReferenceEquals(left.Link.Host, right.Link.Host) && left.Link.Party == right.Link.Party &&
               left.Connection._partyHash == right.Connection._partyHash && SameParty(left.Connection._partyMap, right.Connection._partyMap);

        public int GetHashCode(PushKey key)
            => HashCode.Combine(RuntimeHelpers.GetHashCode(key.Link.Binding!.Resolver), RuntimeHelpers.GetHashCode(key.Entries), key.Link.Party, key.Connection._partyHash);
    }

    // Resolves the group's entries once: each call passes the version the group's first connection holding the entry holds
    // and the group's party values. Unchanged answers for a connection that holds another version are resolved once more
    // without one. The visibility rule runs once per entry with the group's party values.
    internal void ResolveGroup(Link link, GesNetworkOwnerEntries entries, GesNetworkPushRound round, GesNetworkPushGroup group)
    {
        var binding = link.Binding!;
        var modelChecks = link.Host?.ModelChecks ?? false;
        var rule = link.Store.Visibility;
        foreach (var position in group.Union)
        {
            var passed = default(GesValue);
            foreach (var member in group.Members)
            {
                if (member.Link.HeldOf(round.Slot(member.Entries, position)) is not { } holding) continue;
                passed = holding.Answer;
                break;
            }

            group.At(position).Passed = passed;
            _storeBatch.Add(round.Identities[position], link.Type, link.Projection, link.Party, passed, _partyValues);
        }

        ResolveBatch(link, entries, round, group, binding, modelChecks, rule, group.Union, false);

        group.Again.Clear();
        foreach (var position in group.Union)
        {
            var pushed = group.At(position);
            if (!pushed.Unchanged) continue;
            for (var member = 0; member < group.Members.Count; member++)
            {
                var (_, memberLink, _, memberEntries) = group.Members[member];
                if (memberLink.HeldOf(round.Slot(memberEntries, position)) is { } holding && GesHandleStates.VersionEquals(holding.Answer, pushed.Passed)) continue;
                if (!group.Covers(member, position)) continue;
                group.Again.Add(position);
                break;
            }
        }

        if (group.Again.Count == 0) return;
        foreach (var position in group.Again) _storeBatch.Add(round.Identities[position], link.Type, link.Projection, link.Party, default, _partyValues);
        ResolveBatch(link, entries, round, group, binding, modelChecks, rule, group.Again, true);
    }

    private void ResolveBatch(
        Link link, GesNetworkOwnerEntries entries, GesNetworkPushRound round, GesNetworkPushGroup group, GesHandleBinding binding, bool modelChecks, GesResolvedComputed? rule,
        List<int> positions, bool fresh)
    {
        try
        {
            foreach (var member in group.Members) member.Connection._resolverDepth++;
            try
            {
                GesHandleStates.ResolveMany(binding, _storeBatch);
            }
            finally
            {
                foreach (var member in group.Members) member.Connection._resolverDepth--;
            }

            for (var call = 0; call < _storeBatch.Count; call++)
            {
                var position = positions[call];
                var state = Checked(link, entries, _storeBatch[call], round.Ids[position], modelChecks, rule, out var owned);
                var pushed = group.At(position);
                if (fresh)
                {
                    pushed.FreshState = state;
                    pushed.FreshOwned = owned;
                    continue;
                }

                pushed.Unchanged = _storeBatch[call].Answer == GesHandleResolveCall.AnswerKind.Unchanged;
                pushed.State = state;
                pushed.Owned = owned;
            }
        }
        finally
        {
            _storeBatch.End();
        }
    }

    // Closes the connections of a group whose resolver failed.
    internal static void FailGroup(GesNetworkPushGroup group, Exception exception)
    {
        foreach (var member in group.Members) member.Connection.FailStore(member.Link, exception);
    }

    internal void PushMember(GesNetworkPushRound round, GesNetworkPushGroup group, int member)
    {
        var (_, link, index, entries) = group.Members[member];
        WritePushed(link, index, entries, round, group, group.Positions[member]);
    }
}

// The scratch of one push round: the changed identities in identity order with their entry ids and their slots in the owner
// entry table of the first connection, and the groups of connections.
internal sealed class GesNetworkPushRound
{
    private readonly Dictionary<GesNetworkConnection.PushKey, GesNetworkPushGroup> _byKey = new(GesNetworkConnection.PushKeyComparer.Instance);
    private readonly List<GesNetworkPushGroup> _groups = [];
    private readonly List<int> _covered = [];
    // The positions of all changed identities, which the members covering the whole store share.
    private readonly List<int> _all = [];
    private int _groupCount;

    internal List<GesHandle> Identities { get; } = [];

    internal List<string> Ids { get; } = [];

    // The slot of each changed identity in the round's table, null while no connection holds it; looked up once per round.
    private readonly List<GesNetworkOwnerSlot?> _slots = [];

    // The owner entry table the slots belong to: that of the round's first connection.
    private GesNetworkOwnerEntries? _entries;

    internal bool Running { get; private set; }

    internal int GroupCount => _groupCount;

    internal GesNetworkPushGroup GroupAt(int index) => _groups[index];

    // Collects the changed identities of the type once for all connections.
    internal void Begin(
        string typeName, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed, GesNetworkOwnerEntries entries)
    {
        Running = true;
        _entries = entries;
        entries.BeginRound();
        Collect(typeName, created);
        Collect(typeName, changed);
        Collect(typeName, removed);
        Identities.Sort(static (left, right) => left.CompareTo(right));
        var kept = 0;
        for (var position = 0; position < Identities.Count; position++)
            if (kept == 0 || Identities[kept - 1].CompareTo(Identities[position]) != 0) Identities[kept++] = Identities[position];
        Identities.RemoveRange(kept, Identities.Count - kept);
        foreach (var identity in Identities)
        {
            var id = GesStore.EntryId(identity);
            Ids.Add(id);
            _slots.Add(entries.Find(id));
        }
    }

    // The slot of a changed identity in a connection's table, null when no connection holds it: the round's for its own
    // table, looked up by entry id in another.
    internal GesNetworkOwnerSlot? Slot(GesNetworkOwnerEntries entries, int position)
    {
        if (!ReferenceEquals(entries, _entries)) return entries.Find(Ids[position]);
        var slot = _slots[position];
        return slot is { Removed: true } ? null : slot;
    }

    // Keeps the slot a connection took for a changed identity in the round's table for the connections after it.
    internal void Keep(GesNetworkOwnerEntries entries, int position, GesNetworkOwnerSlot? slot)
    {
        if (slot is not null && ReferenceEquals(entries, _entries)) _slots[position] = slot;
    }

    private void Collect(string typeName, IReadOnlyList<GesHandle>? handles)
    {
        if (handles is null) return;
        foreach (var handle in handles)
            if (handle is not null && handle.TypeName == typeName) Identities.Add(handle.WithView(default, ""));
    }

    // Adds a connection to the group of its resolve inputs with the changed entries its subscriptions cover: all of them when one
    // covers the whole store, which the members share.
    internal void Add(GesNetworkConnection connection, GesNetworkStoreLink link, int index, GesNetworkOwnerEntries entries)
    {
        List<int> covered;
        if (link.CoversStore)
        {
            if (_all.Count != Identities.Count)
                for (var position = _all.Count; position < Identities.Count; position++) _all.Add(position);
            covered = _all;
        }
        else
        {
            _covered.Clear();
            var targets = link.Targets;
            for (var position = 0; position < Identities.Count; position++)
            {
                var identity = Identities[position];
                foreach (var target in targets)
                {
                    if (!GesNetworkStoreLink.Covers(target, identity)) continue;
                    _covered.Add(position);
                    break;
                }
            }

            covered = _covered;
        }

        if (covered.Count == 0) return;
        var key = new GesNetworkConnection.PushKey(connection, link, entries);
        if (!_byKey.TryGetValue(key, out var group))
        {
            if (_groupCount == _groups.Count) _groups.Add(new GesNetworkPushGroup());
            group = _groups[_groupCount++];
            group.Begin(Identities.Count);
            _byKey.Add(key, group);
        }

        group.Add(connection, link, index, entries, covered, ReferenceEquals(covered, _all));
    }

    internal void End()
    {
        for (var group = 0; group < _groupCount; group++) _groups[group].End();
        _groupCount = 0;
        _byKey.Clear();
        Identities.Clear();
        Ids.Clear();
        _slots.Clear();
        _all.Clear();
        _entries?.EndRound();
        _entries = null;
        Running = false;
    }
}

// One group of a push round: its connections with the entries each covers, and per changed entry the version passed, the
// answer and, for connections that hold another version than the group's, the answer without a held version.
internal sealed class GesNetworkPushGroup
{
    private readonly List<List<int>> _positionPool = [];
    private GesNetworkPushEntry[] _entries = [];
    private bool[] _union = [];
    private bool _unionAll;
    private int _pooled;
    private int _count;

    internal List<(GesNetworkConnection Connection, GesNetworkStoreLink Link, int Index, GesNetworkOwnerEntries Entries)> Members { get; } = [];

    internal List<List<int>> Positions { get; } = [];

    // The positions any member covers, in identity order, and those resolved once more without a held version.
    internal List<int> Union { get; } = [];

    internal List<int> Again { get; } = [];

    // The answers of a changed entry, reused from round to round.
    internal GesNetworkPushEntry At(int position) => _entries[position];

    internal void Begin(int count)
    {
        _count = count;
        if (_entries.Length >= count) return;
        var known = _entries.Length;
        Array.Resize(ref _entries, count);
        for (var position = known; position < count; position++) _entries[position] = new GesNetworkPushEntry();
        _union = new bool[count];
    }

    // Adds a member with the positions it covers; positions shared by every member covering all are kept, not copied.
    internal void Add(GesNetworkConnection connection, GesNetworkStoreLink link, int index, GesNetworkOwnerEntries entries, List<int> covered, bool all)
    {
        Members.Add((connection, link, index, entries));
        if (all)
        {
            Positions.Add(covered);
            _unionAll = true;
            return;
        }

        if (_pooled == _positionPool.Count) _positionPool.Add([]);
        var positions = _positionPool[_pooled++];
        positions.Clear();
        positions.AddRange(covered);
        Positions.Add(positions);
        foreach (var position in covered) _union[position] = true;
    }

    // Whether a member covers a position.
    internal bool Covers(int member, int position) => Positions[member].BinarySearch(position) >= 0;

    // Resolves the group's entries once and writes every member's pushed frame.
    internal void Push(GesNetworkPushRound round)
    {
        Union.Clear();
        for (var position = 0; position < round.Identities.Count; position++)
            if (_unionAll || _union[position]) Union.Add(position);
        var (first, link, _, entries) = Members[0];
        try
        {
            first.ResolveGroup(link, entries, round, this);
        }
        catch (Exception exception) when (exception is GesVmException or GesWireException or ArgumentException or InvalidOperationException)
        {
            GesNetworkConnection.FailGroup(this, exception);
            return;
        }

        for (var member = 0; member < Members.Count; member++) Members[member].Connection.PushMember(round, this, member);
    }

    // Forgets the round's answers, so that the group keeps no state alive until the next round.
    internal void End()
    {
        Array.Clear(_union, 0, _count);
        _unionAll = false;
        _pooled = 0;
        for (var position = 0; position < _count; position++) _entries[position].Clear();
        Members.Clear();
        Positions.Clear();
        Union.Clear();
        Again.Clear();
    }
}

// The answers of one changed entry in a push group: the version passed, the answer, the answer without a held version, and the
// entry record last written for a base with the state and base it was written for, which the next member holding the same base
// takes without asking the owner entry table again.
internal sealed class GesNetworkPushEntry
{
    internal GesValue Passed { get; set; }

    internal GesHandleState State { get; set; }

    internal bool Unchanged { get; set; }

    internal GesNetworkOwnedState? Owned { get; set; }

    internal GesHandleState FreshState { get; set; }

    internal GesNetworkOwnedState? FreshOwned { get; set; }

    internal GesNetworkOwnedState? MemoOwned { get; set; }

    internal GesNetworkEncoding? MemoBase { get; set; }

    internal byte[]? MemoRecord { get; set; }

    internal void Clear()
    {
        Passed = default;
        State = default;
        Unchanged = false;
        Owned = null;
        FreshState = default;
        FreshOwned = null;
        MemoOwned = null;
        MemoBase = null;
        MemoRecord = null;
    }
}
