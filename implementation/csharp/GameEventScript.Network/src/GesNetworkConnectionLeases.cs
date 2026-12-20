// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// Leases at the owning side of a connection (specs/Network.md#leases): the store of a lease type is served from GesLeases, the
// other side's session follows the connection's, its requests for leases are decided on arrival, and a change request against
// another session's lease is refused before the application hears of it.
public sealed partial class GesNetworkConnection
{
    // The leases this side enforces, each with the other side's session; null without any.
    private List<GesNetworkLeaseSession>? _leases;

    // The leases whose entry must show, with their positions in the answers they belong to, and whether it does.
    private readonly List<int> _sightPositions = [];
    private readonly List<GesHandle> _sightLeases = [];
    private readonly List<bool> _rootsShown = [];

    /// <summary>
    /// Enforces leases on a connection without a server end (specs/Network.md#leases); a server end uses
    /// <see cref="GesNetworkServerEnd.AddLeases"/> instead. The connection serves the lease type's store, when the network lists
    /// it, in place of a call of <see cref="Own"/>, decides the other side's requests for leases, pushes every lease that begins
    /// or ends, refuses a change request against another session's lease with <see cref="GesTransactionReason.Leased"/>, and
    /// suspends, resumes and closes the session with its own state. The embedding opens the session, calls
    /// <see cref="GesLeases.Advance"/> at <see cref="GesLeases.NextDeadline"/> and reports removed entries of the leased type
    /// through <see cref="StoreListener"/> or <see cref="GesLeases.Removed"/>.
    /// </summary>
    /// <param name="leases">The leases; several connections may share them, each with a session of its own.</param>
    /// <param name="session">The other side's session, which <see cref="GesLeases.OpenSession"/> gave. A connection that is closed already closes it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="leases"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The session is not open, this side owns no store of the leased type, the connection has leases of the type or another
    /// source for its store already, or the network declares the type differently.
    /// </exception>
    /// <exception cref="InvalidOperationException">The call comes from inside a resolver this connection runs.</exception>
    public void UseLeases(GesLeases leases, long session)
    {
        if (leases is null) throw new ArgumentNullException(nameof(leases));
        if (!leases.IsOpen(session)) throw new ArgumentException($"The session {session} is not open.", nameof(session));
        if (_resolverDepth > 0) throw new InvalidOperationException("A connection takes no leases while one of its resolvers runs.");
        RequireLeases(leases);
        var feed = new GesNetworkLeaseFeed(leases, StoreListener, OwnerShare ??= new GesNetworkOwnerShare());
        AddLeases(feed, session);
    }

    /// <summary>Gets the other side's session in the leases of a type, for <see cref="GesLeases.MayChange"/>, <see cref="GesLeases.Check"/> and the like.</summary>
    /// <param name="type">The lease type.</param>
    /// <returns>The number of the session; 0 before the connection is connected, once it closed and without leases of the type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    public long LeaseSession(GesHandleType type)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        return FindLeases(type.Name)?.Session ?? 0;
    }

    private GesNetworkLeaseSession? FindLeases(string typeName) => _leases?.Find(lease => lease.Leases.Type.Name == typeName);

    // Throws unless this side can enforce the leases.
    internal void RequireLeases(GesLeases leases)
    {
        var type = leases.Type;
        var root = Network.Views(type.Root!.Name);
        if (root.Length == 0 || !_storeLinks[root[0].Index].Owner) throw NoStore(type.Root.Name, true);
        if (FindLeases(type.Name) is not null) throw new ArgumentException($"The leases of '@{type.Name}' are in use already.", nameof(leases));
        var views = Network.Views(type.Name);
        if (views.Length == 0) return;
        if (!views[0].Type.IsLease || views[0].Type.Root!.Name != type.Root.Name) throw new ArgumentException($"The network declares '@{type.Name}' differently.", nameof(leases));
        if (_storeLinks[views[0].Index].Binding is not null) throw new ArgumentException($"The store of '@{type.Name}' has another source already.", nameof(leases));
    }

    // Takes leases over with the session the embedding opened, or with 0 to open one with the connection.
    internal void AddLeases(GesNetworkLeaseFeed feed, long session)
    {
        var added = new GesNetworkLeaseSession(feed, session);
        (_leases ??= []).Add(added);
        var views = Network.Views(feed.Leases.Type.Name);
        var binding = views.Length == 0 ? null : new GesHandleBinding(views[0].Type, feed);
        foreach (var view in views)
        {
            var link = _storeLinks[view.Index];
            link.Leases = added;
            link.Binding = binding;
        }

        if (session == 0 && Live) added.Session = feed.Leases.OpenSession();
        if (State == GesNetworkState.Suspended) feed.Leases.Suspend(added.Session);
        else if (State == GesNetworkState.Closed) CloseLeases();
        foreach (var view in views) ServeWaitingSubscriptions(view.Index, _storeLinks[view.Index]);
    }

    // The connection connected with a new session.
    private void OpenLeases()
    {
        if (_leases is null) return;
        foreach (var lease in _leases)
            if (lease.Opens && lease.Session == 0) lease.Session = lease.Leases.OpenSession();
    }

    private void SuspendLeases()
    {
        if (_leases is null) return;
        foreach (var lease in _leases.ToArray()) lease.Leases.Suspend(lease.Session);
    }

    // The session goes on: the same one, or after a reconnect a new one of the other side, which holds nothing.
    private void ResumeLeases(bool renewed)
    {
        if (_leases is null) return;
        foreach (var lease in _leases.ToArray())
        {
            if (renewed) lease.Leases.ReleaseSession(lease.Session);
            lease.Leases.Resume(lease.Session);
        }
    }

    // The other side's party values changed, so its leases belong to somebody else.
    private void ReleaseLeases()
    {
        foreach (var lease in _leases!.ToArray()) lease.Leases.ReleaseSession(lease.Session);
    }

    // The connection closed, or its end is disposed: each session ends once. A lone connection also stops listening.
    internal void CloseLeases()
    {
        if (_leases is null) return;
        foreach (var lease in _leases.ToArray())
        {
            var session = lease.Session;
            if (session == 0) continue;
            lease.Session = 0;
            lease.Leases.Close(session);
            if (!lease.Opens) lease.Feed.Stop();
        }
    }

    // Ends the leases on entries of a leased type that their owner removed.
    private void RemoveLeased(string typeName, IReadOnlyList<GesHandle> removed)
    {
        foreach (var lease in _leases!.ToArray()) lease.Feed.RootChanged(typeName, removed);
    }

    // Owner: grants the operations on the store of a lease type (specs/Network.md#lease-requests-on-a-connection). Only the full
    // record's line grants any. Giving a lease back needs no more; everything else needs the right to change the leased entry and,
    // while a lease stands, to its record. False when it closed the connection.
    private bool CheckLeaseRights(Link link, GesNetworkLeaseSession lease, int index, bool[] rights)
    {
        for (var position = 0; position < rights.Length; position++)
        {
            if (_changeStores[position] != index || !rights[position]) continue;
            rights[position] = link.Projection is null;
            var operation = _changeOperations[position];
            if (!rights[position] || operation.Verb is GesChangeVerb.Remove or GesChangeVerb.RemoveAll || operation.Entry is not { } entry) continue;
            if (!MayChangeRoot(link.Type.Root!, entry, out var may)) return false;
            rights[position] = may && (lease.Leases.Holder(entry) is not { } holder || MayHold(link, entry, holder.State));
        }

        return true;
    }

    // Owner: whether the other side may change a leased entry through at least one view of its type: the view accepts changes and
    // shows the entry, which passes the view's rule for changes. False when a failing resolver closed the connection.
    private bool MayChangeRoot(GesHandleType type, GesHandle entry, out bool may)
    {
        var found = may = false;
        var root = new List<GesHandle> { GesHandle.Create(type.Name, entry.Id) };
        if (!GesStore.Fits(type, root[0])) return true;
        foreach (var view in Network.Views(type.Name))
        {
            if (!view.AcceptsChanges) continue;
            var link = _storeLinks[view.Index];
            if (!Serving(link, () =>
                {
                    ResolveStates(link, link.Binding!, root, withoutHeld: true);
                    var answered = _storeStates[0];
                    found = !answered.State.IsNothing && (view.ChangeRule is not { } rule || Shown(link, rule, root[0], in answered));
                    return true;
                })) return false;
            if (found) break;
        }

        may = found;
        return true;
    }

    // Owner: pushes the leases of changed entries of their root after them, since a lease shows only with its entry; a lease whose
    // sight and record are the same sends nothing. Only entries with a lease are asked for.
    private static void PushLeases(
        IReadOnlyList<GesNetworkConnection> connections, string typeName, IReadOnlyList<GesHandle>? created, IReadOnlyList<GesHandle>? changed, IReadOnlyList<GesHandle>? removed)
    {
        var first = connections[0];
        if (first.Network.Views(typeName) is not { Length: > 0 } roots || roots[0].Type.LeaseTypeName is not { } lease || first.Network.Views(lease) is not { Length: > 0 }) return;
        List<GesHandle>? leased = null;
        GesNetworkLeaseFeed? feed = null;
        if (first.OwnerShare?.Feeds is { } feeds)
            foreach (var known in feeds)
                if (known.Leases.Type.Name == lease) feed = known;
        Collect(created);
        Collect(changed);
        Collect(removed);
        if (leased is not null) PushEntries(connections, lease, null, leased, null);

        void Collect(IReadOnlyList<GesHandle>? handles)
        {
            if (handles is null) return;
            foreach (var handle in handles)
                if (handle is not null && handle.TypeName == typeName && (feed is null || feed.Leases.Holder(handle) is not null)) (leased ??= []).Add(GesHandle.Create(lease, handle.Id));
        }
    }

    // Owner: whether at least one view of the leased type shows the other side the entry of each lease, into _rootsShown. The
    // resolver answers once per entry for all views. Without a source nothing shows, and a failing one closes the connection, or
    // in a push round every connection of the group, like any failing resolver.
    private void ShowRoots(Link link, List<GesHandle> leases, GesNetworkPushGroup? group)
    {
        _rootsShown.Clear();
        var root = link.LeaseRoot!;
        if (root.Binding is not { } binding)
        {
            foreach (var _ in leases) _rootsShown.Add(false);
            return;
        }

        var modelChecks = root.Host?.ModelChecks ?? false;
        try
        {
            foreach (var lease in leases) _storeBatch.Add(GesHandle.Create(root.Type.Name, lease.Id), root.Type, root.Asked, root.Party, default, _partyValues);
            if (group is null)
            {
                _resolverDepth++;
                try
                {
                    GesHandleStates.ResolveMany(binding, _storeBatch);
                }
                finally
                {
                    _resolverDepth--;
                }
            }
            else ResolveMembers(group, binding);

            for (var call = 0; call < _storeBatch.Count; call++)
            {
                GesHandleState? full = null;
                var shown = false;
                var id = GesStore.EntryId(_storeBatch[call].Handle);
                foreach (var view in root.Views)
                {
                    var shows = _storeLinks[view.Index];
                    shown = !Checked(shows, OwnerEntries(shows), _storeBatch[call], id, modelChecks, view.Visibility, ref full, out _).State.IsNothing;
                    if (shown) break;
                }

                _rootsShown.Add(shown);
            }
        }
        finally
        {
            _storeBatch.End();
        }
    }

    // Owner: turns the answers for leases the other side may not see into missing, which is what no lease looks like.
    private void HideLeases(Link link, List<GesHandle> identities)
    {
        _sightPositions.Clear();
        _sightLeases.Clear();
        for (var position = 0; position < identities.Count; position++)
        {
            if (_storeStates[position].NotVisible) _storeStates[position] = default;
            else if (_storeUnchanged[position] || !_storeStates[position].State.IsNothing) AddSight(position, identities[position]);
        }

        if (_sightLeases.Count == 0) return;
        ShowRoots(link, _sightLeases, null);
        for (var index = 0; index < _sightPositions.Count; index++)
        {
            if (_rootsShown[index]) continue;
            var position = _sightPositions[index];
            _storeStates[position] = default;
            _storeUnchanged[position] = false;
            _storeOwned[position] = null;
        }
    }

    // The same for the answers of a push group, in every view.
    private void HideLeases(Link link, GesNetworkPushRound round, GesNetworkPushGroup group, List<int> positions, bool fresh)
    {
        _sightPositions.Clear();
        _sightLeases.Clear();
        foreach (var position in positions)
        {
            var shown = false;
            for (var view = 0; view < group.PartCount; view++)
                if (group.PartAt(view) is var part && part.Covers(position)) shown |= part.At(position).HideUnseen(fresh);
            if (shown) AddSight(position, round.Identities[position]);
        }

        if (_sightLeases.Count == 0) return;
        ShowRoots(link, _sightLeases, group);
        for (var index = 0; index < _sightPositions.Count; index++)
        {
            if (_rootsShown[index]) continue;
            for (var view = 0; view < group.PartCount; view++)
                if (group.PartAt(view) is var part && part.Covers(_sightPositions[index])) part.At(_sightPositions[index]).Hide(fresh);
        }
    }

    private void AddSight(int position, GesHandle lease)
    {
        _sightPositions.Add(position);
        _sightLeases.Add(lease);
    }

    // Owner: whether the line of a lease store shows the other side a record and lets it change it. That a view shows the leased
    // entry is part of the right to change it (MayChangeRoot).
    private bool MayHold(Link link, GesHandle entry, GesValue record)
    {
        var state = new GesHandleState(record, default);
        return (link.Store.Visibility is not { } visible || Shown(link, visible, entry, in state)) && (link.Store.ChangeRule is not { } rule || Shown(link, rule, entry, in state));
    }

    // Owner: whether a store of a received request has the source its operations need: a lease store also that of the leased type.
    private bool HasSource(int store)
    {
        var link = _storeLinks[store];
        return link.Binding is not null && (link.Leases is null || _storeLinks[Network.Views(link.Type.Root!.Name)[0].Index].Binding is not null);
    }

    // Owner: decides a request with an operation on a lease store and answers it; what it begins or ends is pushed before. False
    // when it closed the connection.
    private bool DecideLease(int index, int store, long transaction, bool overwrite, GesValue key)
    {
        var link = _storeLinks[store];
        var lease = link.Leases!;
        // Giving a lease back needs no right to the entry, so a store that accepts no changes may have no party here; nobody reads it.
        var author = Math.Max(1, _storeLinks[Network.Views(link.Type.Root!.Name)[0].Index].Party);
        var request = new GesChangeRequest(author, transaction, _changeOperations, overwrite, key);
        _changeOperations.Clear();
        var decision = lease.Leases.Answer(request, lease.Session, _partyValues, record => MayHold(link, request.Operations[0].Entry!, record));
        // The application may have closed the connection in its policy or a listener.
        return Live && Answered(SendChangeAnswer(index, transaction, decision.Reason, decision.Detail, 0, decision.Issues));
    }

    // Owner: names the other side's sessions in a request, for a host that checks the leases once more when it decides it.
    private GesChangeRequest WithSessions(GesChangeRequest request)
    {
        foreach (var lease in _leases!)
            if (lease.Session != 0) request = request.WithLeaseSession(lease.Leases.Type, lease.Session);
        return request;
    }

    // Owner: the operations of a request that change an entry another session leases, in ascending order; null for none.
    private List<GesChangeIssue>? CheckLeases(GesChangeRequest request)
    {
        List<GesChangeIssue>? leased = null;
        foreach (var lease in _leases!.ToArray())
        {
            var issues = lease.Leases.Check(request, lease.Session);
            if (issues.Count > 0) (leased ??= []).AddRange(issues);
        }

        leased?.Sort(static (left, right) => left.Operation.CompareTo(right.Operation));
        return leased;
    }
}

// The leases of one type on one connection: the feed and the number of the other side's session, 0 while it has none.
internal sealed class GesNetworkLeaseSession(GesNetworkLeaseFeed feed, long session)
{
    internal GesNetworkLeaseFeed Feed { get; } = feed;

    internal GesLeases Leases => Feed.Leases;

    internal long Session { get; set; } = session;

    // Whether the connection opens the session itself when it connects.
    internal bool Opens { get; } = session == 0;
}

// Connects leases with the connections of one owning side: it hears every lease that begins or ends and pushes it, and is the
// source of the lease store. A change that comes while a connection resolves or writes entries waits until that is done, since a
// connection builds one frame at a time.
internal sealed class GesNetworkLeaseFeed : IGesStoreListener, IGesHandleResolver
{
    private readonly IGesStoreListener _target;
    private readonly GesNetworkOwnerShare _share;
    private readonly Queue<(IReadOnlyList<GesHandle> Created, IReadOnlyList<GesHandle> Removed)> _waiting = new();

    // The entries whose end is being pushed late. Until the end of a lease is pushed, its entry answers missing: a lease that began
    // there since is a change of its own, which follows.
    private IReadOnlyList<GesHandle>? _ending;
    private bool _flushing;

    internal GesNetworkLeaseFeed(GesLeases leases, IGesStoreListener target, GesNetworkOwnerShare share)
    {
        Leases = leases;
        _target = target;
        _share = share;
        (share.Feeds ??= []).Add(this);
        leases.Attach(this);
    }

    internal GesLeases Leases { get; }

    internal void Stop()
    {
        Leases.Detach(this);
        _share.Feeds!.Remove(this);
    }

    internal void RootChanged(string typeName, IReadOnlyList<GesHandle> removed)
    {
        if (string.Equals(typeName, Leases.Type.Root!.Name, StringComparison.Ordinal)) Leases.Removed(removed);
    }

    public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
    {
        if (_share.Depth > 0 || _flushing) _waiting.Enqueue((created, removed));
        else _target.StoreChanged(typeName, created, changed, removed);
    }

    // Pushes the changes that waited, in order.
    internal void Flush()
    {
        if (_waiting.Count == 0 || _flushing) return;
        _flushing = true;
        try
        {
            while (_waiting.Count > 0)
            {
                var (created, removed) = _waiting.Dequeue();
                _ending = removed;
                _target.StoreChanged(Leases.Type.Name, created, [], removed);
            }
        }
        finally
        {
            _ending = null;
            _flushing = false;
        }
    }

    public void Resolve(GesHandleResolveCall call)
    {
        if (IsEnding(call.Handle)) call.SetMissing();
        else Leases.Resolver.Resolve(call);
    }

    public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => Leases.Resolver.Handles(root);

    private bool IsEnding(GesHandle handle)
    {
        if (Names(_ending, handle)) return true;
        foreach (var (_, removed) in _waiting)
            if (Names(removed, handle)) return true;
        return false;
    }

    private static bool Names(IReadOnlyList<GesHandle>? ended, GesHandle handle)
    {
        if (ended is null) return false;
        foreach (var ending in ended)
            if (GesHandle.KeyEquals(ending.Id, handle.Id)) return true;
        return false;
    }
}
