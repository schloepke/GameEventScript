// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

private typealias Link = GesNetworkStoreLink

// The party values of a connection (specs/Network.md#party-values): the embedding sets them, the visibility rules of the
// stores this side owns read them, and a change re-tests what the other side holds and pushes what it changes.
extension GesNetworkConnection {
    // The party values of a connection without any: an empty Map, made once and immutable, so sharing it is safe.
    nonisolated(unsafe) static let noPartyValues = GesValue.map(keys: [], values: [])

    /// The party values the embedding set with `setParty(_:)` (specs/Network.md#party-values): a Map from each set value's
    /// name to its value, handles without version; empty when none is set and once the connection closed.
    public var party: GesValue { partyValues }

    /// Sets all party values of the other side's party at once (specs/Network.md#party-values), which the visibility rules
    /// of the stores this side owns read (specs/Network.md#visibility-rules). A value the call does not name, or names with
    /// `nothing`, becomes absent; Nothing or an empty Map clears all. Values never travel. Setting the values the connection
    /// holds already does nothing. Otherwise, while connected, the call re-tests at once every entry of every store this side
    /// owns, with a rule or not, because each resolve call passes the party values and a resolver may hide entries by them:
    /// the entries the other side holds and those its subscriptions cover, resolved without the held versions. It queues, per
    /// store with a change, one pushed frame with the entries that became visible or changed and `notVisible` markers for the
    /// held entries that no longer are, so that a message sent after the call arrives after them; a store whose answers did
    /// not change pushes nothing. Before the handshake the values are kept for it; once the connection
    /// closed the call has no effect, and a closed connection forgets its values.
    ///
    /// GES authenticates no party: the embedding sets the values after its own login and must clear them at logout itself,
    /// for example with `setParty(.nothing)`, or the other side keeps seeing what the old values showed. Party values
    /// describe rights and accounts such as a profile, a role or a team, which change rarely; what changes every tick, such as
    /// what a player currently sees, belongs to the engine's interest management (specs/Network.md#party-values).
    /// - Parameter values: A Map or Record keyed by party values of the network, or Nothing.
    /// - Throws: `GesApiError.invalidArgument` when the values are no Map or Record, name a value the network does not
    ///   declare, or hold a value that does not fit its declared type (a handle of its type, a Boolean, a tag of its closed
    ///   set, a number of its kind, unit and range); nothing changes. `GesApiError.invalidOperation` when the call comes from
    ///   inside a resolver this connection runs, while it resolves or lists entries.
    public func setParty(_ values: GesValue) throws {
        if resolverDepth > 0 { throw GesApiError.invalidOperation("Party values cannot change while a resolver of the connection runs.") }
        let checked = try GesSchemaValues.checkedPartyValues(network.network, values)
        if state == .closed { return }
        let map = checked.asMap!
        if partyMap == map { return }
        partyValues = checked
        partyMap = map
        partyHash = map.hashValue
        if leases.isEmpty { return retestStores() }
        // A lease never passes from one user to the next (specs/Network.md#leases). What that begins or ends is pushed after the
        // entries the new values show, like every lease.
        let share = ownerShare!
        share.depth += 1
        defer { share.leave() }
        releaseLeases()
        retestStores()
    }

    private func retestStores() {
        // Every owned store re-tests, with a rule or not: each resolve call passes the party values, and a resolver may hide
        // entries by them on its own (specs/Network.md#party-values).
        for index in storeLinks.indices where live && storeLinks[index].leaseRoot == nil { retestStore(index) }
        if !network.hasLeaseStores { return }
        // A lease follows the entry it stands for, whatever the order of the stores.
        for index in storeLinks.indices where live && storeLinks[index].leaseRoot != nil { retestStore(index) }
    }

    // Owner: re-tests a store this side owns. One answer serves all views of a type; the first one re-tests them together.
    func retestStore(_ index: Int) {
        let link = storeLinks[index]
        guard link.owner, let binding = link.binding else { return }
        if !link.several {
            _ = serving(link) { try retest(index, link, binding) }
        } else if link.views[0] === link.store {
            _ = serving(link) { try retestViews(link, binding) }
        }
    }

    // Owner: re-tests the entries the receiver holds and those its subscriptions cover without the held versions, which do
    // not cover the old party values, and queues the changes as one pushed frame.
    private func retest(_ index: Int, _ link: GesNetworkStoreLink, _ binding: GesHandleBinding) throws -> Bool {
        var listed: [GesHandle]?
        let identities = try retested(link, binding, &listed)
        if identities.isEmpty { return true }
        retesting = true
        defer { retesting = false }
        try resolveStates(link, binding, identities, withoutHeld: true)
        return try serveEntries(index, link, identities, true, Link.pushed, resolved: true)
    }

    // Owner: re-tests every view of a type with several as retest does one: each entry any view needs is resolved once, then each
    // view tests its own entries and queues its changes, in store order.
    private func retestViews(_ first: GesNetworkStoreLink, _ binding: GesHandleBinding) throws -> Bool {
        var listed: [GesHandle]?
        var identities: [[GesHandle]] = []
        var union: [GesHandle] = []
        for view in first.views {
            let needed = try retested(storeLinks[view.index], binding, &listed)
            union.append(contentsOf: needed)
            identities.append(needed)
        }
        union = Self.sortedUnique(union)
        if union.isEmpty { return true }
        let modelChecks = first.host?.modelChecks ?? false
        if first.leaseRoot != nil { try showRoots(first, union, nil) }
        retesting = true
        defer {
            storeBatch.end()
            retesting = false
        }
        for identity in union { _ = storeBatch.add(identity, first.type, nil, first.party, heldVersion: .nothing, partyValues: partyValues) }
        do {
            resolverDepth += 1
            defer { resolverDepth -= 1 }
            try GesHandleStates.resolveMany(binding, storeBatch)
        }
        var full = [GesHandleState?](repeating: nil, count: union.count)
        for view in 0..<identities.count where live {
            let index = first.views[view].index
            let link = storeLinks[index]
            let entries = ownerEntries(link)
            storeStates.removeAll(keepingCapacity: true)
            storeUnchanged.removeAll(keepingCapacity: true)
            storeOwned.removeAll(keepingCapacity: true)
            var call = 0
            for identity in identities[view] {
                // Both lists are in identity order, and the union holds every identity.
                while GesEntryDelta.compare(union[call], identity) != 0 { call += 1 }
                var (state, owned) = try checked(link, entries, storeBatch[call], .init(GesStore.entryId(identity)), modelChecks, &full[call])
                if link.leaseRoot != nil && (state.notVisible || !rootsShown[call]) { (state, owned) = (GesHandleStates.missingState, nil) }
                storeStates.append(state)
                storeUnchanged.append(false)
                storeOwned.append(owned)
            }
            if try !serveEntries(index, link, identities[view], true, Link.pushed, resolved: true) { return false }
        }
        return true
    }

    // Owner: the entries of a store a party change re-tests, in identity order: those the receiver holds and those its
    // subscriptions cover. A store or root target covers what the resolver lists, which the views of a type share in `listed`;
    // one that cannot list was refused at subscribe time.
    private func retested(_ link: GesNetworkStoreLink, _ binding: GesHandleBinding, _ listed: inout [GesHandle]?) throws -> [GesHandle] {
        var identities: [GesHandle] = link.held.values.map(\.slot.identity)
        for subscriber in link.subscribers.values {
            let target = subscriber.target
            if target.kind == .entry {
                identities.append(target.handle!.withView(.nothing, ""))
                continue
            }
            let handles = try listed ?? listHandles(binding) ?? []
            listed = handles
            for handle in handles {
                if handle.typeName != link.type.name { throw GesHandleStates.invalidHandles(link.type, "a handle of another type") }
                let identity = handle.withView(.nothing, "")
                if Link.covers(target, identity) { identities.append(identity) }
            }
        }
        return Self.sortedUnique(identities)
    }

    // A closed connection forgets its party values.
    func forgetParty() {
        partyValues = Self.noPartyValues
        partyMap = Self.noPartyValues.asMap!
        partyHash = partyMap.hashValue
    }
}
