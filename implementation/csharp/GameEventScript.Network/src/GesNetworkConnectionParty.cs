// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// The party values of a connection (specs/Network.md#party-values): the embedding sets them, the visibility rules of the
// stores this side owns read them, and a change re-tests what the other side holds and pushes what it changes.
public sealed partial class GesNetworkConnection
{
    private static readonly GesValue NoPartyValues = GesValue.GesMap([], []);

    // The party values as a Map from name to value, and that Map, which the rules read.
    private GesValue _partyValues = NoPartyValues;
    private GesValueMap _partyMap = NoPartyValues.AsMap()!;
    // The hash of the party values, which groups the connections of a push round (specs/Network.md#push-work).
    private int _partyHash = PartyHash(NoPartyValues.AsMap()!);

    // The reusable scope the visibility rules read an entry's state through, so that a test allocates nothing.
    private readonly GesSchemaValues.StateScope _ruleScope = new();

    // How deep resolvers of this connection's stores are running: a party change from inside one is a usage error.
    private int _resolverDepth;

    // Whether a party change re-tests what the other side holds: an entry held at the same content hash takes the version
    // the resolver now answered.
    private bool _retesting;

    /// <summary>
    /// Gets the party values the embedding set with <see cref="SetParty"/> (specs/Network.md#party-values): a Map from each
    /// set value's name to its value, handles without version; empty when none is set and once the connection closed.
    /// </summary>
    public GesValue Party => _partyValues;

    /// <summary>
    /// Sets all party values of the other side's party at once (specs/Network.md#party-values), which the visibility rules
    /// of the stores this side owns read (specs/Network.md#visibility-rules). A value the call does not name, or names with
    /// <c>nothing</c>, becomes absent; Nothing or an empty Map clears all. Values never travel. Setting the values the
    /// connection holds already does nothing. Otherwise, while connected, the call re-tests at once every entry of every store
    /// this side owns, with a rule or not, because each resolve call passes the party values and a resolver may hide entries
    /// by them: the entries the other side holds and those its subscriptions cover, resolved without the held versions. It
    /// queues, per store with a change, one pushed frame with the entries that became visible or changed and
    /// <c>notVisible</c> markers for the held entries that no longer are, so that a message sent after the call arrives after
    /// them; a store whose answers did not change pushes nothing. Before the handshake the values are kept for it;
    /// once the connection closed the call has no effect, and a closed connection forgets its values.
    /// <para>
    /// GES authenticates no party: the embedding sets the values after its own login and must clear them at logout itself,
    /// for example with <c>SetParty(default)</c>, or the other side keeps seeing what the old values showed. Party values
    /// describe rights and accounts such as a profile, a role or a team, which change rarely; what changes every tick,
    /// such as what a player currently sees, belongs to the engine's interest management
    /// (specs/Network.md#party-values).
    /// </para>
    /// </summary>
    /// <param name="values">A Map or Record keyed by party values of the network, or Nothing.</param>
    /// <exception cref="ArgumentException">The values are no Map or Record, name a value the network does not declare, or
    /// hold a value that does not fit its declared type (a handle of its type, a Boolean, a tag of its closed set, a number
    /// of its kind, unit and range); nothing changes.</exception>
    /// <exception cref="InvalidOperationException">The call comes from inside a resolver this connection runs, while it
    /// resolves or lists entries.</exception>
    public void SetParty(GesValue values)
    {
        if (_resolverDepth > 0) throw new InvalidOperationException("Party values cannot change while a resolver of the connection runs.");
        var party = GesSchemaValues.PartyValues(Network.Network.Parties, values, nameof(values));
        if (State == GesNetworkState.Closed) return;
        var map = party.AsMap()!;
        if (SameParty(_partyMap, map)) return;
        _partyValues = party;
        _partyMap = map;
        _partyHash = PartyHash(map);
        if (_leases is null)
        {
            RetestStores();
            return;
        }

        // A lease never passes from one user to the next (specs/Network.md#leases). What that begins or ends is pushed after the
        // entries the new values show, like every lease.
        var share = OwnerShare!;
        share.Depth++;
        try
        {
            ReleaseLeases();
            RetestStores();
        }
        finally
        {
            share.Leave();
        }
    }

    private void RetestStores()
    {
        // Every owned store re-tests, with a rule or not: each resolve call passes the party values, and a resolver may hide
        // entries by them on its own (specs/Network.md#party-values).
        for (var index = 0; index < _storeLinks.Length && Live; index++)
            if (_storeLinks[index].LeaseRoot is null) RetestStore(_storeLinks[index], index);
        if (!Network.HasLeaseStores) return;
        // A lease follows the entry it stands for, whatever the order of the stores.
        for (var index = 0; index < _storeLinks.Length && Live; index++)
            if (_storeLinks[index].LeaseRoot is not null) RetestStore(_storeLinks[index], index);
    }

    // Owner: re-tests a store this side owns. One answer serves all views of a type; the first one re-tests them together.
    private void RetestStore(Link link, int index)
    {
        if (!link.Owner || link.Binding is not { } binding) return;
        if (!link.Several) Serving(link, () => Retest(index, link, binding));
        else if (ReferenceEquals(link.Views[0], link.Store)) Serving(link, () => RetestViews(link, binding));
    }

    // Owner: re-tests the entries the receiver holds and those its subscriptions cover without the held versions, which do
    // not cover the old party values, and queues the changes as one pushed frame.
    private bool Retest(int index, Link link, GesHandleBinding binding)
    {
        IReadOnlyList<GesHandle>? listed = null;
        var identities = Retested(link, binding, ref listed);
        if (identities.Count == 0) return true;
        _retesting = true;
        try
        {
            ResolveStates(link, binding, identities, withoutHeld: true);
            return ServeEntries(index, link, identities, true, Link.Pushed, resolved: true);
        }
        finally
        {
            _retesting = false;
        }
    }

    // Owner: re-tests every view of a type with several as Retest does one: each entry any view needs is resolved once, then each
    // view tests its own entries and queues its changes, in store order.
    private bool RetestViews(Link first, GesHandleBinding binding)
    {
        IReadOnlyList<GesHandle>? listed = null;
        var identities = new List<GesHandle>[first.Views.Length];
        var union = new List<GesHandle>();
        for (var view = 0; view < identities.Length; view++)
        {
            identities[view] = Retested(_storeLinks[first.Views[view].Index], binding, ref listed);
            union.AddRange(identities[view]);
        }

        SortUnique(union);
        if (union.Count == 0) return true;
        var modelChecks = first.Host?.ModelChecks ?? false;
        if (first.LeaseRoot is not null) ShowRoots(first, union, null);
        _retesting = true;
        try
        {
            foreach (var identity in union) _storeBatch.Add(identity, first.Type, null, first.Party, default, _partyValues);
            _resolverDepth++;
            try
            {
                GesHandleStates.ResolveMany(binding, _storeBatch);
            }
            finally
            {
                _resolverDepth--;
            }

            var full = new GesHandleState?[union.Count];
            for (var view = 0; view < identities.Length && Live; view++)
            {
                var index = first.Views[view].Index;
                var link = _storeLinks[index];
                var entries = OwnerEntries(link);
                _storeStates.Clear();
                _storeUnchanged.Clear();
                _storeOwned.Clear();
                var call = 0;
                foreach (var identity in identities[view])
                {
                    // Both lists are in identity order, and the union holds every identity.
                    while (union[call].CompareTo(identity) != 0) call++;
                    var state = Checked(link, entries, _storeBatch[call], GesStore.EntryId(identity), modelChecks, link.Store.Visibility, ref full[call], out var owned);
                    if (link.LeaseRoot is not null && (state.NotVisible || !_rootsShown[call])) (state, owned) = (default, null);
                    _storeStates.Add(state);
                    _storeUnchanged.Add(false);
                    _storeOwned.Add(owned);
                }

                if (!ServeEntries(index, link, identities[view], true, Link.Pushed, resolved: true)) return false;
            }

            return true;
        }
        finally
        {
            _storeBatch.End();
            _retesting = false;
        }
    }

    // Owner: the entries of a store a party change re-tests, in identity order: those the receiver holds and those its
    // subscriptions cover. A store or root target covers what the resolver lists, which the views of a type share in `listed`;
    // one that cannot list was refused at subscribe time.
    private List<GesHandle> Retested(Link link, GesHandleBinding binding, ref IReadOnlyList<GesHandle>? listed)
    {
        var identities = new List<GesHandle>();
        foreach (var holding in link.Held.Values) identities.Add(holding.Slot.Identity);
        foreach (var subscriber in link.Subscribers.Values)
        {
            var target = subscriber.Target;
            if (target.Kind == GesSubscriptionKind.Entry)
            {
                identities.Add(target.Handle!.WithView(default, ""));
                continue;
            }

            listed ??= ListHandles(binding) ?? [];
            foreach (var handle in listed)
            {
                if (handle is null || handle.TypeName != link.Type.Name) throw GesHandleStates.InvalidHandles(link.Type, "a handle of another type");
                var identity = handle.WithView(default, "");
                if (Link.Covers(target, identity)) identities.Add(identity);
            }
        }

        SortUnique(identities);
        return identities;
    }

    private static void SortUnique(List<GesHandle> identities)
    {
        identities.Sort(static (left, right) => left.CompareTo(right));
        var kept = 0;
        for (var position = 0; position < identities.Count; position++)
            if (kept == 0 || identities[kept - 1].CompareTo(identities[position]) != 0) identities[kept++] = identities[position];
        identities.RemoveRange(kept, identities.Count - kept);
    }

    // A closed connection forgets its party values.
    private void ForgetParty()
    {
        _partyValues = NoPartyValues;
        _partyMap = NoPartyValues.AsMap()!;
        _partyHash = PartyHash(_partyMap);
    }

    // Whether two sets of party values are equal, value by value.
    private static bool SameParty(GesValueMap left, GesValueMap right)
    {
        if (left.Length != right.Length) return false;
        for (var index = 0; index < left.Length; index++)
            if (!string.Equals(left.KeyAt(index), right.KeyAt(index), StringComparison.Ordinal) || !left.ValueAt(index).Equals(right.ValueAt(index))) return false;
        return true;
    }
}
