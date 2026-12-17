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
// What remains per connection is its coverage, the comparison with what it holds and its pushed frame.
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
        try
        {
            foreach (var connection in connections)
            {
                if (!connection.Live || connection.Network.FindStore(typeName) is not { } store) continue;
                var link = connection._storeLinks[store.Index];
                if (!link.Owner || link.Binding is null || link.Subscribers.Count == 0) continue;
                var entries = connection.OwnerEntries(link);
                if (round is null)
                {
                    round = connection.OwnerShare!.Round;
                    // A resolver that commits a change while a round runs starts a round of its own.
                    if (round.Running) round = new GesNetworkPushRound();
                    round.Begin(typeName, created, changed, removed);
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
    // record the owner entry table wrote for the base the connection holds; nothing when no entry changed for it.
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
                var id = round.Ids[position];
                var unchanged = group.Unchanged[position];
                var state = group.States[position];
                var owned = group.Owned[position];
                // Unchanged answers the group's held version; a connection that holds another one takes the answer without it.
                if (unchanged && !(link.Held.TryGetValue(id, out var holding) && GesHandleStates.VersionEquals(holding.Answer, group.Passed[position])))
                {
                    unchanged = false;
                    state = group.FreshStates[position];
                    owned = group.FreshOwned[position];
                }

                var entry = PutEntry(link, entries, round.Identities[position], id, in state, unchanged, owned, true, out var write);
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
                if (!member.Link.Held.TryGetValue(round.Ids[position], out var holding)) continue;
                passed = holding.Answer;
                break;
            }

            group.Passed[position] = passed;
            _storeBatch.Add(round.Identities[position], link.Type, link.Projection, link.Party, passed, _partyValues);
        }

        ResolveBatch(link, entries, round, group, binding, modelChecks, rule, group.Union, false);

        group.Again.Clear();
        foreach (var position in group.Union)
        {
            if (!group.Unchanged[position]) continue;
            for (var member = 0; member < group.Members.Count; member++)
            {
                if (group.Members[member].Link.Held.TryGetValue(round.Ids[position], out var holding) && GesHandleStates.VersionEquals(holding.Answer, group.Passed[position])) continue;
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
                if (fresh)
                {
                    group.FreshStates[position] = state;
                    group.FreshOwned[position] = owned;
                    continue;
                }

                group.Unchanged[position] = _storeBatch[call].Answer == GesHandleResolveCall.AnswerKind.Unchanged;
                group.States[position] = state;
                group.Owned[position] = owned;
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

// The scratch of one push round: the changed identities in identity order with their entry ids, and the groups of connections.
internal sealed class GesNetworkPushRound
{
    private readonly Dictionary<GesNetworkConnection.PushKey, GesNetworkPushGroup> _byKey = new(GesNetworkConnection.PushKeyComparer.Instance);
    private readonly List<GesNetworkPushGroup> _groups = [];
    private readonly List<int> _covered = [];
    private readonly List<GesSubscriptionTarget> _targets = [];
    private int _groupCount;

    internal List<GesHandle> Identities { get; } = [];

    internal List<string> Ids { get; } = [];

    internal bool Running { get; private set; }

    internal int GroupCount => _groupCount;

    internal GesNetworkPushGroup GroupAt(int index) => _groups[index];

    // Collects the changed identities of the type once for all connections.
    internal void Begin(string typeName, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed)
    {
        Running = true;
        Collect(typeName, created);
        Collect(typeName, changed);
        Collect(typeName, removed);
        Identities.Sort(static (left, right) => left.CompareTo(right));
        var kept = 0;
        for (var position = 0; position < Identities.Count; position++)
            if (kept == 0 || Identities[kept - 1].CompareTo(Identities[position]) != 0) Identities[kept++] = Identities[position];
        Identities.RemoveRange(kept, Identities.Count - kept);
        foreach (var identity in Identities) Ids.Add(GesStore.EntryId(identity));
    }

    private void Collect(string typeName, IReadOnlyList<GesHandle>? handles)
    {
        if (handles is null) return;
        foreach (var handle in handles)
            if (handle is not null && handle.TypeName == typeName) Identities.Add(handle.WithView(default, ""));
    }

    // Adds a connection to the group of its resolve inputs with the changed entries its subscriptions cover.
    internal void Add(GesNetworkConnection connection, GesNetworkStoreLink link, int index, GesNetworkOwnerEntries entries)
    {
        _covered.Clear();
        _targets.Clear();
        var all = false;
        foreach (var subscriber in link.Subscribers.Values)
        {
            all |= subscriber.Target.Kind == GesSubscriptionKind.Store;
            _targets.Add(subscriber.Target);
        }

        for (var position = 0; position < Identities.Count; position++)
        {
            if (!all)
            {
                var covered = false;
                foreach (var target in _targets) covered |= GesNetworkStoreLink.Covers(target, Identities[position]);
                if (!covered) continue;
            }

            _covered.Add(position);
        }

        if (_covered.Count == 0) return;
        var key = new GesNetworkConnection.PushKey(connection, link, entries);
        if (!_byKey.TryGetValue(key, out var group))
        {
            if (_groupCount == _groups.Count) _groups.Add(new GesNetworkPushGroup());
            group = _groups[_groupCount++];
            group.Begin(Identities.Count);
            _byKey.Add(key, group);
        }

        group.Add(connection, link, index, entries, _covered);
    }

    internal void End()
    {
        for (var group = 0; group < _groupCount; group++) _groups[group].End();
        _groupCount = 0;
        _byKey.Clear();
        Identities.Clear();
        Ids.Clear();
        Running = false;
    }
}

// One group of a push round: its connections with the entries each covers, and per changed entry the version passed, the
// answer and, for connections that hold another version than the group's, the answer without a held version.
internal sealed class GesNetworkPushGroup
{
    private readonly List<List<int>> _positionPool = [];
    private bool[] _union = [];
    private int _count;

    internal List<(GesNetworkConnection Connection, GesNetworkStoreLink Link, int Index, GesNetworkOwnerEntries Entries)> Members { get; } = [];

    internal List<List<int>> Positions { get; } = [];

    // The positions any member covers, in identity order, and those resolved once more without a held version.
    internal List<int> Union { get; } = [];

    internal List<int> Again { get; } = [];

    internal GesValue[] Passed { get; private set; } = [];

    internal GesHandleState[] States { get; private set; } = [];

    internal bool[] Unchanged { get; private set; } = [];

    internal GesNetworkOwnedState?[] Owned { get; private set; } = [];

    internal GesHandleState[] FreshStates { get; private set; } = [];

    internal GesNetworkOwnedState?[] FreshOwned { get; private set; } = [];

    internal void Begin(int count)
    {
        _count = count;
        if (Passed.Length >= count) return;
        Passed = new GesValue[count];
        States = new GesHandleState[count];
        Unchanged = new bool[count];
        Owned = new GesNetworkOwnedState?[count];
        FreshStates = new GesHandleState[count];
        FreshOwned = new GesNetworkOwnedState?[count];
        _union = new bool[count];
    }

    internal void Add(GesNetworkConnection connection, GesNetworkStoreLink link, int index, GesNetworkOwnerEntries entries, List<int> covered)
    {
        if (Positions.Count == _positionPool.Count) _positionPool.Add([]);
        var positions = _positionPool[Positions.Count];
        positions.Clear();
        positions.AddRange(covered);
        Positions.Add(positions);
        Members.Add((connection, link, index, entries));
        foreach (var position in covered) _union[position] = true;
    }

    // Whether a member covers a position.
    internal bool Covers(int member, int position) => Positions[member].BinarySearch(position) >= 0;

    // Resolves the group's entries once and writes every member's pushed frame.
    internal void Push(GesNetworkPushRound round)
    {
        Union.Clear();
        for (var position = 0; position < round.Identities.Count; position++)
            if (_union[position]) Union.Add(position);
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
        Array.Clear(States, 0, _count);
        Array.Clear(Owned, 0, _count);
        Array.Clear(FreshStates, 0, _count);
        Array.Clear(FreshOwned, 0, _count);
        Array.Clear(Passed, 0, _count);
        Members.Clear();
        Positions.Clear();
        Union.Clear();
        Again.Clear();
    }
}
