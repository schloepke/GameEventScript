// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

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
        if !live { return }
        // Every owned store re-tests, with a rule or not: each resolve call passes the party values, and a resolver may hide
        // entries by them on its own (specs/Network.md#party-values).
        var index = 0
        while index < storeLinks.count && live {
            let link = storeLinks[index]
            let store = index
            index += 1
            guard link.owner, let binding = link.binding else { continue }
            _ = serving(link) { try retest(store, link, binding) }
        }
    }

    // Owner: re-tests the entries the receiver holds and those its subscriptions cover without the held versions, which do
    // not cover the old party values, and queues the changes as one pushed frame.
    private func retest(_ index: Int, _ link: GesNetworkStoreLink, _ binding: GesHandleBinding) throws -> Bool {
        var identities: [GesHandle] = link.held.values.map(\.slot.identity)
        var listed: [GesHandle]?
        var listing = false
        for subscriber in link.subscribers.values {
            let target = subscriber.target
            if target.kind == .entry {
                identities.append(target.handle!.withView(.nothing, ""))
                continue
            }
            // A store or root target covers what the resolver lists; one that cannot list was refused at subscribe time.
            if !listing {
                listed = try listHandles(binding)
                listing = true
            }
            for handle in listed ?? [] {
                if handle.typeName != link.type.name { throw GesHandleStates.invalidHandles(link.type, "a handle of another type") }
                let identity = handle.withView(.nothing, "")
                if Link.covers(target, identity) { identities.append(identity) }
            }
        }
        if identities.isEmpty { return true }
        identities.sort { GesEntryDelta.compare($0, $1) < 0 }
        var kept = 0
        for position in identities.indices where kept == 0 || GesEntryDelta.compare(identities[kept - 1], identities[position]) != 0 {
            identities[kept] = identities[position]
            kept += 1
        }
        identities.removeLast(identities.count - kept)
        retesting = true
        defer { retesting = false }
        try resolveStates(link, binding, identities, withoutHeld: true)
        return try serveEntries(index, link, identities, true, Link.pushed, resolved: true)
    }

    // A closed connection forgets its party values.
    func forgetParty() {
        partyValues = Self.noPartyValues
        partyMap = Self.noPartyValues.asMap!
        partyHash = partyMap.hashValue
    }
}
