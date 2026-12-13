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
    /// connection holds already does nothing. Otherwise, while connected, the call re-tests at once every entry of a store
    /// whose rule reads a changed value that the other side holds or that its subscriptions cover, and queues, per store, one
    /// pushed frame with the entries that became visible and <c>notVisible</c> markers for the held entries that no longer
    /// are, so that a message sent after the call arrives after them. Before the handshake the values are kept for it;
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
    /// <exception cref="InvalidOperationException">The call comes from inside a resolver this connection runs.</exception>
    public void SetParty(GesValue values)
    {
        if (_resolverDepth > 0) throw new InvalidOperationException("Party values cannot change while a resolver of the connection runs.");
        var party = GesSchemaValues.PartyValues(Network.Network.Parties, values, nameof(values));
        if (State == GesNetworkState.Closed) return;
        var map = party.AsMap()!;
        var previous = _partyMap;
        if (SameParty(previous, map)) return;
        _partyValues = party;
        _partyMap = map;
        if (State != GesNetworkState.Connected) return;
        for (var index = 0; index < _storeLinks.Length && State == GesNetworkState.Connected; index++)
        {
            var link = _storeLinks[index];
            if (!link.Owner || link.Binding is not { } binding || link.Store.Visibility is not { } rule) continue;
            if (!ReadsChanged(link.RuleParties ??= RuleParties(rule.Expression), previous, map)) continue;
            Serving(link, () => Retest(index, link, binding));
        }
    }

    // Owner: re-tests the entries the receiver holds and those its subscriptions cover without the held versions, which do
    // not cover the old party values, and queues the changes as one pushed frame.
    private bool Retest(int index, Link link, GesHandleBinding binding)
    {
        var identities = new List<GesHandle>();
        foreach (var holding in link.Held.Values) identities.Add(holding.Identity);
        IReadOnlyList<GesHandle>? listed = null;
        var listing = false;
        foreach (var subscriber in link.Subscribers.Values)
        {
            var target = subscriber.Target;
            if (target.Kind == GesSubscriptionKind.Entry)
            {
                identities.Add(target.Handle!.WithView(default, ""));
                continue;
            }

            // A store or root target covers what the resolver lists; one that cannot list was refused at subscribe time.
            if (!listing)
            {
                listed = GesHandleStates.Handles(binding, null);
                listing = true;
            }

            foreach (var handle in listed ?? [])
            {
                if (handle is null || handle.TypeName != link.Type.Name) throw GesHandleStates.InvalidHandles(link.Type, "a handle of another type");
                var identity = handle.WithView(default, "");
                if (Link.Covers(target, identity)) identities.Add(identity);
            }
        }

        if (identities.Count == 0) return true;
        identities.Sort((left, right) => left.CompareTo(right));
        var kept = 0;
        for (var position = 0; position < identities.Count; position++)
            if (kept == 0 || identities[kept - 1].CompareTo(identities[position]) != 0) identities[kept++] = identities[position];
        identities.RemoveRange(kept, identities.Count - kept);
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

    // A closed connection forgets its party values.
    private void ForgetParty()
    {
        _partyValues = NoPartyValues;
        _partyMap = NoPartyValues.AsMap()!;
    }

    // Whether two sets of party values are equal, value by value.
    private static bool SameParty(GesValueMap left, GesValueMap right)
    {
        if (left.Length != right.Length) return false;
        for (var index = 0; index < left.Length; index++)
            if (!string.Equals(left.KeyAt(index), right.KeyAt(index), StringComparison.Ordinal) || !left.ValueAt(index).Equals(right.ValueAt(index))) return false;
        return true;
    }

    // Whether a rule reads a party value that differs between the two sets.
    private static bool ReadsChanged(string[] names, GesValueMap previous, GesValueMap current)
    {
        foreach (var name in names)
        {
            var before = previous.Get(name);
            var after = current.Get(name);
            if (before is null != after is null || before is { } old && !old.Equals(after!.Value)) return true;
        }

        return false;
    }

    // The names of the party values a rule reads, each once.
    private static string[] RuleParties(GesComputedNode node)
    {
        var names = new List<string>();
        var pending = new Stack<GesComputedNode>();
        pending.Push(node);
        while (pending.TryPop(out var current))
        {
            if (current.Op == GesComputedOp.Party && !names.Contains(current.Path[0])) names.Add(current.Path[0]);
            foreach (var child in current.Children) pending.Push(child);
        }

        return names.ToArray();
    }
}
