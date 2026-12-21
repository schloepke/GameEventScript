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
// The round finds the stores once and each changed entry's slot in an owner entry table once; what remains per connection and
// view is its coverage, the comparison with what it holds by slot number and its pushed frame. A type with several views has one
// store per view: a connection joins its group once per view it subscribes to, and one answer serves all of them.
public sealed partial class GesNetworkConnection
{
    private GesNetworkConnection[]? _self;

    // The owner work this connection shares with the other connections of its server end; a lone connection owns its own.
    internal GesNetworkOwnerShare? OwnerShare { get; set; }

    // Owner: pushes the changed entries of a type that the receiver's subscriptions cover as one pushed frame per view.
    private void PushChanges(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
    {
        PushRound(_self ??= [this], typeName, created, changed, removed);
        if (_leases is not null && removed is { Count: > 0 }) RemoveLeased(typeName, removed);
    }

    // Pushes one change of a type to every connection that owns it and has subscriptions: each receives per view, in store order,
    // one pushed frame with the changed entries its subscriptions cover, as if it had pushed alone. A failing resolver closes the connections of its
    // group, an entry that fits no frame or a full send queue the connection concerned.
    internal static void PushRound(
        IReadOnlyList<GesNetworkConnection> connections, string typeName, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed)
    {
        if (typeName is null || connections.Count == 0) return;
        var share = connections[0].OwnerShare;
        if (share is not null) share.Depth++;
        try
        {
            PushEntries(connections, typeName, created, changed, removed);
            if (removed is { Count: > 0 }) PushRootRemovals(connections, typeName, removed);
            if (connections[0].Network.HasLeaseStores) PushLeases(connections, typeName, created, changed, removed);
        }
        finally
        {
            share?.Leave();
        }
    }

    // Removes the attached entries of the roots an owner reports as removed from each connection that holds them, as one pushed
    // frame per attached type, without asking their resolver and whether or not the connection covers the root or them
    // (specs/Network.md#attached-types).
    private static void PushRootRemovals(IReadOnlyList<GesNetworkConnection> connections, string typeName, IReadOnlyList<GesHandle> removed)
    {
        List<GesHandle>? roots = null;
        foreach (var connection in connections)
        {
            if (!connection.Live) continue;
            foreach (var store in connection.Network.AttachedStores(typeName))
            {
                var link = connection._storeLinks[store.Index];
                if (!link.Owner || link.Held.Count == 0) continue;
                if (roots is null)
                {
                    roots = [];
                    foreach (var handle in removed)
                        if (handle is not null && handle.TypeName == typeName) roots.Add(handle.WithView(default, ""));
                    SortUnique(roots);
                }

                connection.PushRootRemovals(link, store.Index, roots);
            }
        }
    }

    private void PushRootRemovals(Link link, int index, List<GesHandle> roots)
    {
        List<GesHandle>? identities = null;
        foreach (var held in link.Held.Values)
        {
            var identity = held.Slot.Identity;
            if (HasRoot(roots, identity)) (identities ??= []).Add(identity);
        }

        if (identities is null) return;
        identities.Sort(static (left, right) => left.CompareTo(right));
        _storeBody.Clear();
        _storeCount = 0;
        var entries = OwnerEntries(link);
        foreach (var identity in identities)
        {
            var id = GesStore.EntryId(identity);
            var slot = entries.Find(id);
            var entry = PutEntry(link, entries, identity, id, ref slot, link.HeldOf(slot), false, default, false, null, true, null, out _);
            if (_storeBody.Length + entry.Length + Link.HeaderBytes > link.FrameLimit && !WriteEntriesPage(index, Link.Pushed, false)) return;
            _storeBody.WriteBytes(entry);
            _storeCount++;
        }

        WriteEntriesPage(index, Link.Pushed, true);
    }

    // Whether the sorted roots name the root of an attached entry.
    private static bool HasRoot(List<GesHandle> roots, GesHandle identity)
    {
        int low = 0, high = roots.Count - 1;
        while (low <= high)
        {
            var middle = (int)((uint)(low + high) >> 1);
            var order = GesHandle.CompareKey(roots[middle].Id, identity.Id);
            if (order == 0) return true;
            if (order < 0) low = middle + 1;
            else high = middle - 1;
        }

        return false;
    }

    // Pushes the changed entries of the type itself.
    private static void PushEntries(
        IReadOnlyList<GesNetworkConnection> connections, string typeName, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed)
    {
        GesNetworkPushRound? round = null;
        GesBoundNetwork? network = null;
        GesNetworkStore[] views = [];
        try
        {
            foreach (var connection in connections)
            {
                if (!connection.Live) continue;
                // The connections of a server end share their network: its stores are found once.
                if (!ReferenceEquals(connection.Network, network))
                {
                    network = connection.Network;
                    views = network.Views(typeName);
                }

                for (var view = 0; view < views.Length; view++)
                {
                    var index = views[view].Index;
                    var link = connection._storeLinks[index];
                    if (!link.Owner || link.Binding is null || link.Subscribers.Count == 0) continue;
                    var entries = connection.OwnerEntries(link);
                    if (round is null)
                    {
                        round = connection.OwnerShare!.Round;
                        // A resolver that commits a change while a round runs starts a round of its own.
                        if (round.Running) round = new GesNetworkPushRound();
                        round.Begin(views[view].Type, created, changed, removed);
                    }

                    if (round.Identities.Count == 0) return;
                    round.Add(connection, link, index, view, entries);
                }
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
    private void WritePushed(Link link, int index, GesNetworkOwnerEntries entries, GesNetworkPushRound round, GesNetworkPushPart part, List<int> positions)
    {
        if (!Live) return;
        try
        {
            _storeBody.Clear();
            _storeCount = 0;
            var written = false;
            var slots = round.Slots(part.View);
            foreach (var position in positions)
            {
                var pushed = part.At(position);
                var slot = slots.Slot(round, entries, position);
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
                if (!ReferenceEquals(slot, taken)) slots.Keep(entries, position, slot);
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

    // The members of a push group: connections whose resolve calls see the same resolver, host, party and party values and whose
    // owner share and network give them the same entry tables. The link is that of any of the connection's views of the type,
    // which have these inputs in common.
    internal readonly record struct PushKey(GesNetworkConnection Connection, Link Link);

    internal sealed class PushKeyComparer : IEqualityComparer<PushKey>
    {
        internal static readonly PushKeyComparer Instance = new();

        public bool Equals(PushKey left, PushKey right)
            => ReferenceEquals(left.Connection.OwnerShare, right.Connection.OwnerShare) && ReferenceEquals(left.Connection.Network, right.Connection.Network) &&
               ReferenceEquals(left.Link.Binding!.Resolver, right.Link.Binding!.Resolver) &&
               ReferenceEquals(left.Link.Host, right.Link.Host) && left.Link.Party == right.Link.Party &&
               left.Connection._partyHash == right.Connection._partyHash && SameParty(left.Connection._partyMap, right.Connection._partyMap) &&
               (left.Link.LeaseRoot is null || SameSource(left.Link.LeaseRoot, right.Link.LeaseRoot!));

        // The sight of a lease needs the answers for the entry it stands for as well.
        private static bool SameSource(Link left, Link right)
            => ReferenceEquals(left.Binding?.Resolver, right.Binding?.Resolver) && ReferenceEquals(left.Host, right.Host) && left.Party == right.Party;

        public int GetHashCode(PushKey key)
            => HashCode.Combine(RuntimeHelpers.GetHashCode(key.Link.Binding!.Resolver), RuntimeHelpers.GetHashCode(key.Connection.OwnerShare!), key.Link.Party, key.Connection._partyHash);
    }

    // Resolves the group's entries once: each call passes the version the group's first connection holding the entry holds
    // and the group's party values. Unchanged answers for a connection that holds another version are resolved once more
    // without one. The visibility rule runs once per entry with the group's party values.
    internal void ResolveGroup(GesNetworkPushRound round, GesNetworkPushGroup group)
    {
        var part = group.Members[0].Part;
        var link = part.Link!;
        if (link.Several)
        {
            ResolveViews(link, round, group);
            return;
        }

        var entries = part.Entries!;
        var slots = round.Slots(part.View);
        var binding = link.Binding!;
        var modelChecks = link.Host?.ModelChecks ?? false;
        var rule = link.Store.Visibility;
        foreach (var position in group.Union)
        {
            var passed = default(GesValue);
            foreach (var member in group.Members)
            {
                if (member.Link.HeldOf(slots.Slot(round, member.Entries, position)) is not { } holding) continue;
                passed = holding.Answer;
                break;
            }

            part.At(position).Passed = passed;
            _storeBatch.Add(round.Identities[position], link.Type, link.Asked, link.Party, passed, _partyValues);
        }

        ResolveBatch(link, entries, round, group, part, binding, modelChecks, rule, group.Union, false);

        group.Again.Clear();
        foreach (var position in group.Union)
        {
            var pushed = part.At(position);
            if (!pushed.Unchanged) continue;
            for (var member = 0; member < group.Members.Count; member++)
            {
                var (_, memberLink, _, memberEntries, _) = group.Members[member];
                if (memberLink.HeldOf(slots.Slot(round, memberEntries, position)) is { } holding && GesHandleStates.VersionEquals(holding.Answer, pushed.Passed)) continue;
                if (!group.Covers(member, position)) continue;
                group.Again.Add(position);
                break;
            }
        }

        if (group.Again.Count == 0) return;
        foreach (var position in group.Again) _storeBatch.Add(round.Identities[position], link.Type, link.Asked, link.Party, default, _partyValues);
        ResolveBatch(link, entries, round, group, part, binding, modelChecks, rule, group.Again, true);
    }

    // Resolves the group's entries once for all views of a type with several: each call asks for the full state and passes no
    // version, because the views hold different parts of it. Each view then filters and projects the answer through its owner
    // entry table and tests its own visibility rule.
    private void ResolveViews(Link link, GesNetworkPushRound round, GesNetworkPushGroup group)
    {
        var modelChecks = link.Host?.ModelChecks ?? false;
        foreach (var position in group.Union) _storeBatch.Add(round.Identities[position], link.Type, null, link.Party, default, _partyValues);
        try
        {
            ResolveMembers(group, link.Binding!);
            for (var call = 0; call < _storeBatch.Count; call++)
            {
                var position = group.Union[call];
                GesHandleState? full = null;
                for (var view = 0; view < group.PartCount; view++)
                {
                    var part = group.PartAt(view);
                    if (!part.Covers(position)) continue;
                    var pushed = part.At(position);
                    pushed.State = Checked(part.Link!, part.Entries!, _storeBatch[call], round.Ids[position], modelChecks, part.Link!.Store.Visibility, ref full, out var owned);
                    pushed.Owned = owned;
                }
            }
        }
        finally
        {
            _storeBatch.End();
        }

        if (link.LeaseRoot is not null) HideLeases(link, round, group, group.Union, false);
    }

    // Asks the resolver for the batch while no member may change its party values.
    private void ResolveMembers(GesNetworkPushGroup group, GesHandleBinding binding)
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
    }

    private void ResolveBatch(
        Link link, GesNetworkOwnerEntries entries, GesNetworkPushRound round, GesNetworkPushGroup group, GesNetworkPushPart part, GesHandleBinding binding, bool modelChecks,
        GesResolvedComputed? rule, List<int> positions, bool fresh)
    {
        try
        {
            ResolveMembers(group, binding);
            for (var call = 0; call < _storeBatch.Count; call++)
            {
                var position = positions[call];
                GesHandleState? full = null;
                var state = Checked(link, entries, _storeBatch[call], round.Ids[position], modelChecks, rule, ref full, out var owned);
                var pushed = part.At(position);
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

        if (link.LeaseRoot is not null) HideLeases(link, round, group, positions, fresh);
    }

    // Closes the connections of a group whose resolver failed.
    internal static void FailGroup(GesNetworkPushGroup group, Exception exception)
    {
        foreach (var member in group.Members) member.Connection.FailStore(member.Link, exception);
    }

    internal void PushMember(GesNetworkPushRound round, GesNetworkPushGroup group, int member)
    {
        var (_, link, index, entries, part) = group.Members[member];
        WritePushed(link, index, entries, round, part, group.Positions[member]);
    }
}

// The scratch of one push round: the changed identities in identity order with their entry ids, per view of the type their
// slots in an owner entry table, and the groups of connections.
internal sealed class GesNetworkPushRound
{
    private readonly Dictionary<GesNetworkConnection.PushKey, GesNetworkPushGroup> _byKey = new(GesNetworkConnection.PushKeyComparer.Instance);
    private readonly List<GesNetworkPushGroup> _groups = [];
    private readonly List<int> _covered = [];
    // The positions of all changed identities, which the members covering the whole store share.
    private readonly List<int> _all = [];
    private readonly List<GesNetworkPushSlots> _slots = [];
    private int _groupCount;

    internal List<GesHandle> Identities { get; } = [];

    internal List<string> Ids { get; } = [];

    internal bool Running { get; private set; }

    internal int GroupCount => _groupCount;

    internal GesNetworkPushGroup GroupAt(int index) => _groups[index];

    // The slots of the changed identities in the tables of a view, by its position among the type's views.
    internal GesNetworkPushSlots Slots(int view) => _slots[view];

    // Collects the changed identities of the type once for all connections.
    internal void Begin(GesHandleType type, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed)
    {
        Running = true;
        Collect(type, created);
        Collect(type, changed);
        Collect(type, removed);
        Identities.Sort(static (left, right) => left.CompareTo(right));
        var kept = 0;
        for (var position = 0; position < Identities.Count; position++)
            if (kept == 0 || Identities[kept - 1].CompareTo(Identities[position]) != 0) Identities[kept++] = Identities[position];
        Identities.RemoveRange(kept, Identities.Count - kept);
        foreach (var identity in Identities) Ids.Add(GesStore.EntryId(identity));
    }

    // A handle of another type, or whose id of several values is not spelled canonically, names no entry.
    private void Collect(GesHandleType type, IReadOnlyList<GesHandle>? handles)
    {
        if (handles is null) return;
        foreach (var handle in handles)
            if (handle is not null && handle.TypeName == type.Name && type.TakesId(handle)) Identities.Add(handle.WithView(default, ""));
    }

    // Adds a connection to the group of its resolve inputs with the changed entries its subscriptions to one view cover: all of
    // them when one covers the whole store, which the members share.
    internal void Add(GesNetworkConnection connection, GesNetworkStoreLink link, int index, int view, GesNetworkOwnerEntries entries)
    {
        while (_slots.Count <= view) _slots.Add(new GesNetworkPushSlots());
        _slots[view].Begin(this, entries);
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
        var key = new GesNetworkConnection.PushKey(connection, link);
        if (!_byKey.TryGetValue(key, out var group))
        {
            if (_groupCount == _groups.Count) _groups.Add(new GesNetworkPushGroup());
            group = _groups[_groupCount++];
            _byKey.Add(key, group);
        }

        group.Add(connection, link, index, view, entries, Identities.Count, covered, ReferenceEquals(covered, _all));
    }

    internal void End()
    {
        for (var group = 0; group < _groupCount; group++) _groups[group].End();
        _groupCount = 0;
        _byKey.Clear();
        Identities.Clear();
        Ids.Clear();
        _all.Clear();
        foreach (var slots in _slots) slots.End();
        Running = false;
    }
}

// The slots of a round's changed identities in the owner entry table of one view, that of the first connection that subscribes to
// the view, each null while no connection holds the identity; looked up once per round.
internal sealed class GesNetworkPushSlots
{
    private readonly List<GesNetworkOwnerSlot?> _slots = [];
    private GesNetworkOwnerEntries? _entries;

    internal void Begin(GesNetworkPushRound round, GesNetworkOwnerEntries entries)
    {
        if (_entries is not null) return;
        _entries = entries;
        entries.BeginRound();
        foreach (var id in round.Ids) _slots.Add(entries.Find(id));
    }

    // The slot of a changed identity in a connection's table, null when no connection holds it: the round's for its own
    // table, looked up by entry id in another.
    internal GesNetworkOwnerSlot? Slot(GesNetworkPushRound round, GesNetworkOwnerEntries entries, int position)
    {
        if (!ReferenceEquals(entries, _entries)) return entries.Find(round.Ids[position]);
        var slot = _slots[position];
        return slot is { Removed: true } ? null : slot;
    }

    // Keeps the slot a connection took for a changed identity in the round's table for the connections after it.
    internal void Keep(GesNetworkOwnerEntries entries, int position, GesNetworkOwnerSlot? slot)
    {
        if (slot is not null && ReferenceEquals(entries, _entries)) _slots[position] = slot;
    }

    internal void End()
    {
        _slots.Clear();
        _entries?.EndRound();
        _entries = null;
    }
}

// One group of a push round: its members, one per connection and subscribed view with the entries covered there, and per view
// the answers of the changed entries.
internal sealed class GesNetworkPushGroup
{
    private readonly List<List<int>> _positionPool = [];
    private readonly List<GesNetworkPushPart> _parts = [];
    private int _pooled;

    // The members in connection order, those of one connection in store order.
    internal List<(GesNetworkConnection Connection, GesNetworkStoreLink Link, int Index, GesNetworkOwnerEntries Entries, GesNetworkPushPart Part)> Members { get; } = [];

    internal List<List<int>> Positions { get; } = [];

    // The positions any member covers, in identity order, and those resolved once more without a held version.
    internal List<int> Union { get; } = [];

    internal List<int> Again { get; } = [];

    // The parts by view; one without a member covers nothing.
    internal int PartCount => _parts.Count;

    internal GesNetworkPushPart PartAt(int view) => _parts[view];

    // Adds a member with the positions it covers; positions shared by every member covering all are kept, not copied.
    internal void Add(GesNetworkConnection connection, GesNetworkStoreLink link, int index, int view, GesNetworkOwnerEntries entries, int count, List<int> covered, bool all)
    {
        while (_parts.Count <= view) _parts.Add(new GesNetworkPushPart(_parts.Count));
        var part = _parts[view];
        part.Begin(link, entries, count);
        Members.Add((connection, link, index, entries, part));
        if (all)
        {
            Positions.Add(covered);
            part.CoverAll();
            return;
        }

        if (_pooled == _positionPool.Count) _positionPool.Add([]);
        var positions = _positionPool[_pooled++];
        positions.Clear();
        positions.AddRange(covered);
        Positions.Add(positions);
        part.Cover(covered);
    }

    // Whether a member covers a position.
    internal bool Covers(int member, int position) => Positions[member].BinarySearch(position) >= 0;

    private bool Covered(int position)
    {
        foreach (var part in _parts)
            if (part.Covers(position)) return true;
        return false;
    }

    // Resolves the group's entries once and writes every member's pushed frame.
    internal void Push(GesNetworkPushRound round)
    {
        Union.Clear();
        for (var position = 0; position < round.Identities.Count; position++)
            if (Covered(position)) Union.Add(position);
        try
        {
            Members[0].Connection.ResolveGroup(round, this);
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
        _pooled = 0;
        foreach (var part in _parts) part.End();
        Members.Clear();
        Positions.Clear();
        Union.Clear();
        Again.Clear();
    }
}

// One view in a push group: the store and entry table of its first member, whose answers the others share, the positions its
// members cover, and per changed entry the version passed, the answer and, for connections that hold another version than the
// group's, the answer without a held version.
internal sealed class GesNetworkPushPart(int view)
{
    private GesNetworkPushEntry[] _entries = [];
    private bool[] _covered = [];
    private bool _all;
    private int _count;

    // The view's position among the type's views.
    internal int View { get; } = view;

    internal GesNetworkStoreLink? Link { get; private set; }

    internal GesNetworkOwnerEntries? Entries { get; private set; }

    // The answers of a changed entry, reused from round to round.
    internal GesNetworkPushEntry At(int position) => _entries[position];

    internal bool Covers(int position) => _all || position < _count && _covered[position];

    internal void CoverAll() => _all = true;

    internal void Cover(List<int> positions)
    {
        foreach (var position in positions) _covered[position] = true;
    }

    internal void Begin(GesNetworkStoreLink link, GesNetworkOwnerEntries entries, int count)
    {
        if (Link is not null) return;
        Link = link;
        Entries = entries;
        _count = count;
        if (_entries.Length >= count) return;
        var known = _entries.Length;
        Array.Resize(ref _entries, count);
        for (var position = known; position < count; position++) _entries[position] = new GesNetworkPushEntry();
        _covered = new bool[count];
    }

    internal void End()
    {
        Array.Clear(_covered, 0, _count);
        for (var position = 0; position < _count; position++) _entries[position].Clear();
        _all = false;
        _count = 0;
        Link = null;
        Entries = null;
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

    // Turns an answer that is not visible into missing, for a lease; whether a state is left.
    internal bool HideUnseen(bool fresh)
    {
        var state = fresh ? FreshState : State;
        if (state.NotVisible) Hide(fresh);
        return !state.State.IsNothing || !fresh && Unchanged;
    }

    // Makes the answer missing.
    internal void Hide(bool fresh)
    {
        if (fresh)
        {
            FreshState = default;
            FreshOwned = null;
            return;
        }

        State = default;
        Owned = null;
        Unchanged = false;
    }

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
