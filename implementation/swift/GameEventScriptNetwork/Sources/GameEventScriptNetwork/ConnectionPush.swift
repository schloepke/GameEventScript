// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

// The shared push round (specs/Network.md#push-work): one store change pushed to all connections of an owning side at once. The
// connections whose resolve calls see the same inputs form a group, which the resolver answers once per entry; the owner entry
// table checks, encodes and hashes each answered state once and writes each entry record once per base the receivers hold.
// What remains per connection is its coverage, the comparison with what it holds and its pushed frame.
extension GesNetworkConnection {
    // Owner: pushes the changed entries of a store that the receiver's subscriptions cover as one pushed frame.
    func pushChanges(_ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        Self.pushRound([self], typeName, created, changed, removed)
    }

    // Pushes one store change to every connection that owns the store and has subscriptions: each receives one pushed frame
    // with the changed entries its subscriptions cover, as if it had pushed alone. A failing resolver closes the connections of
    // its group, an entry that fits no frame or a full send queue the connection concerned.
    static func pushRound(_ connections: [GesNetworkConnection], _ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        var round: GesNetworkPushRound?
        defer { round?.end() }
        for connection in connections {
            guard connection.live, let store = connection.network.findStore(typeName) else { continue }
            let link = connection.storeLinks[store.index]
            if !link.owner || link.binding == nil || link.subscribers.isEmpty { continue }
            let entries = connection.ownerEntries(link)
            if round == nil {
                // A resolver that commits a change while a round runs starts a round of its own.
                let shared = connection.ownerShare!.round
                round = shared.running ? GesNetworkPushRound() : shared
                round!.begin(typeName, created, changed, removed)
            }
            if round!.identities.isEmpty { return }
            round!.add(connection, link, store.index, entries)
        }
        guard let round else { return }
        for group in 0..<round.groupCount { round.group(at: group).push(round) }
    }

    // Owner: writes the pushed frame of one connection from its group's answers: for each covered entry the marker or the entry
    // record the owner entry table wrote for the base the connection holds; nothing when no entry changed for it.
    func writePushed(_ link: GesNetworkStoreLink, _ index: Int, _ entries: GesNetworkOwnerEntries, _ round: GesNetworkPushRound, _ group: GesNetworkPushGroup, _ member: Int) {
        if !live { return }
        do {
            storeBody.clear()
            storeCount = 0
            var written = false
            for position in group.positions[member] {
                let id = round.ids[position]
                var unchanged = group.unchanged[position]
                var state = group.states[position]
                var owned = group.owned[position]
                // Unchanged answers the group's held version; a connection that holds another one takes the answer without it.
                if unchanged, !(link.held[id].map { GesHandleStates.versionEquals($0.answer, group.passed[position]) } ?? false) {
                    unchanged = false
                    state = group.freshStates[position]
                    owned = group.freshOwned[position]
                }
                let notVisible = state?.notVisible ?? false
                let answer = state?.answerVersion ?? .nothing
                guard let entry = try putEntry(link, entries, round.identities[position], id, notVisible, answer, unchanged, owned, true) else { continue }
                if entry.count + GesNetworkStoreLink.headerBytes > link.frameLimit {
                    _ = fail(GesNetworkCodes.storeFailed, link.type.name)
                    return
                }
                if storeBody.length + entry.count + GesNetworkStoreLink.headerBytes > link.frameLimit && !writeEntriesPage(index, GesNetworkStoreLink.pushed, false) { return }
                storeBody.writeBytes(entry)
                storeCount += 1
                written = true
            }
            if written { _ = writeEntriesPage(index, GesNetworkStoreLink.pushed, true) }
        } catch {
            _ = failStore(link, error)
        }
    }

    // Resolves the group's entries once: each call passes the version the group's first connection holding the entry holds and
    // the group's party values. Unchanged answers for a connection that holds another version are resolved once more without
    // one. The visibility rule runs once per entry with the group's party values.
    func resolveGroup(_ link: GesNetworkStoreLink, _ entries: GesNetworkOwnerEntries, _ round: GesNetworkPushRound, _ group: GesNetworkPushGroup) throws {
        let binding = link.binding!
        let modelChecks = link.host?.modelChecks ?? false
        for position in group.union {
            var passed = GesValue.nothing
            for member in group.members {
                guard let holding = member.link.held[round.ids[position]] else { continue }
                passed = holding.answer
                break
            }
            group.passed[position] = passed
            _ = storeBatch.add(round.identities[position], link.type, link.projection, link.party, heldVersion: passed, partyValues: partyValues)
        }
        try resolveBatch(link, entries, round, group, binding, modelChecks, group.union, fresh: false)

        group.again.removeAll(keepingCapacity: true)
        for position in group.union where group.unchanged[position] {
            for member in 0..<group.members.count {
                if let holding = group.members[member].link.held[round.ids[position]], GesHandleStates.versionEquals(holding.answer, group.passed[position]) { continue }
                if !group.covers(member, position) { continue }
                group.again.append(position)
                break
            }
        }
        if group.again.isEmpty { return }
        for position in group.again {
            _ = storeBatch.add(round.identities[position], link.type, link.projection, link.party, heldVersion: .nothing, partyValues: partyValues)
        }
        try resolveBatch(link, entries, round, group, binding, modelChecks, group.again, fresh: true)
    }

    private func resolveBatch(
        _ link: GesNetworkStoreLink,
        _ entries: GesNetworkOwnerEntries,
        _ round: GesNetworkPushRound,
        _ group: GesNetworkPushGroup,
        _ binding: GesHandleBinding,
        _ modelChecks: Bool,
        _ positions: [Int],
        fresh: Bool
    ) throws {
        defer { storeBatch.end() }
        for member in group.members { member.connection.resolverDepth += 1 }
        do {
            defer { for member in group.members { member.connection.resolverDepth -= 1 } }
            try GesHandleStates.resolveMany(binding, storeBatch)
        }
        for call in 0..<storeBatch.count {
            let position = positions[call]
            let (state, owned) = try checked(link, entries, storeBatch[call], round.ids[position], modelChecks)
            if fresh {
                group.freshStates[position] = state
                group.freshOwned[position] = owned
            } else {
                group.unchanged[position] = storeBatch[call].answer == .unchanged
                group.states[position] = state
                group.owned[position] = owned
            }
        }
    }

    // Closes the connection for a failed owner answer: the detail the peer receives names the type; the error's description
    // stays on this side as the closed event's cause.
    func failStore(_ link: GesNetworkStoreLink, _ error: any Error) -> Bool {
        if state != .closed { closeCause = Self.cause(error) }
        return fail(GesNetworkCodes.storeFailed, link.type.name)
    }
}

extension GesNetworkConnection {
    // The members of a push group: connections whose resolve calls see the same resolver, host, party, party values and
    // entry table. A resolver that is no class is told apart by the connection's binding, so its connection forms a group of
    // its own.
    struct PushKey: Hashable {
        let connection: GesNetworkConnection
        let link: GesNetworkStoreLink
        let entries: GesNetworkOwnerEntries
        let resolver: AnyObject

        init(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ entries: GesNetworkOwnerEntries) {
            self.connection = connection
            self.link = link
            self.entries = entries
            let binding = link.binding!
            resolver = type(of: binding.resolver) is AnyClass ? binding.resolver as AnyObject : binding
        }

        static func == (left: Self, right: Self) -> Bool {
            left.entries === right.entries && left.resolver === right.resolver && left.link.host === right.link.host && left.link.party == right.link.party
                && left.connection.partyHash == right.connection.partyHash && left.connection.partyMap == right.connection.partyMap
        }

        func hash(into hasher: inout Hasher) {
            hasher.combine(ObjectIdentifier(resolver))
            hasher.combine(ObjectIdentifier(entries))
            hasher.combine(link.party)
            hasher.combine(connection.partyHash)
        }
    }
}

// The scratch of one push round: the changed identities in identity order with their entry ids, and the groups of connections.
final class GesNetworkPushRound {
    private var byKey: [GesNetworkConnection.PushKey: GesNetworkPushGroup] = [:]
    private var groups: [GesNetworkPushGroup] = []
    private var covered: [Int] = []
    private var targets: [GesSubscriptionTarget] = []
    private(set) var groupCount = 0
    private(set) var identities: [GesHandle] = []
    private(set) var ids: [GesNetworkStoreLink.Key] = []
    private(set) var running = false

    func group(at index: Int) -> GesNetworkPushGroup { groups[index] }

    // Collects the changed identities of the type once for all connections.
    func begin(_ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        running = true
        for handles in [created, changed, removed] {
            for handle in handles where handle.typeName == typeName { identities.append(handle.withView(.nothing, "")) }
        }
        identities.sort { GesEntryDelta.compare($0, $1) < 0 }
        var kept = 0
        for position in 0..<identities.count where kept == 0 || GesEntryDelta.compare(identities[kept - 1], identities[position]) != 0 {
            identities[kept] = identities[position]
            kept += 1
        }
        identities.removeSubrange(kept...)
        for identity in identities { ids.append(.init(GesStore.entryId(identity))) }
    }

    // Adds a connection to the group of its resolve inputs with the changed entries its subscriptions cover.
    func add(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ index: Int, _ entries: GesNetworkOwnerEntries) {
        covered.removeAll(keepingCapacity: true)
        targets.removeAll(keepingCapacity: true)
        var all = false
        for subscriber in link.subscribers.values {
            all = all || subscriber.target.kind == .store
            targets.append(subscriber.target)
        }
        for position in 0..<identities.count where all || targets.contains(where: { GesNetworkStoreLink.covers($0, identities[position]) }) {
            covered.append(position)
        }
        if covered.isEmpty { return }
        let key = GesNetworkConnection.PushKey(connection, link, entries)
        let group: GesNetworkPushGroup
        if let known = byKey[key] {
            group = known
        } else {
            if groupCount == groups.count { groups.append(GesNetworkPushGroup()) }
            group = groups[groupCount]
            groupCount += 1
            group.begin(identities.count)
            byKey[key] = group
        }
        group.add(connection, link, index, entries, covered)
    }

    func end() {
        for group in 0..<groupCount { groups[group].end() }
        groupCount = 0
        byKey.removeAll(keepingCapacity: true)
        identities.removeAll(keepingCapacity: true)
        ids.removeAll(keepingCapacity: true)
        running = false
    }
}

// One group of a push round: its connections with the entries each covers, and per changed entry the version passed, the
// answer and, for connections that hold another version than the group's, the answer without a held version.
final class GesNetworkPushGroup {
    private var marked: [Bool] = []
    private var count = 0
    private(set) var members: [(connection: GesNetworkConnection, link: GesNetworkStoreLink, index: Int, entries: GesNetworkOwnerEntries)] = []
    // The positions each member covers, in identity order; the lists are reused from round to round.
    private(set) var positions: [[Int]] = []
    // The positions any member covers, in identity order, and those resolved once more without a held version.
    private(set) var union: [Int] = []
    var again: [Int] = []
    var passed: [GesValue] = []
    var states: [GesHandleState?] = []
    var unchanged: [Bool] = []
    var owned: [GesNetworkOwnedState?] = []
    var freshStates: [GesHandleState?] = []
    var freshOwned: [GesNetworkOwnedState?] = []

    func begin(_ count: Int) {
        self.count = count
        if passed.count >= count { return }
        passed = Array(repeating: .nothing, count: count)
        states = Array(repeating: nil, count: count)
        unchanged = Array(repeating: false, count: count)
        owned = Array(repeating: nil, count: count)
        freshStates = Array(repeating: nil, count: count)
        freshOwned = Array(repeating: nil, count: count)
        marked = Array(repeating: false, count: count)
    }

    func add(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ index: Int, _ entries: GesNetworkOwnerEntries, _ covered: [Int]) {
        if members.count == positions.count { positions.append([]) }
        positions[members.count].removeAll(keepingCapacity: true)
        positions[members.count].append(contentsOf: covered)
        members.append((connection, link, index, entries))
        for position in covered { marked[position] = true }
    }

    // Whether a member covers a position.
    func covers(_ member: Int, _ position: Int) -> Bool {
        let list = positions[member]
        var low = 0
        var high = list.count
        while low < high {
            let middle = (low + high) / 2
            if list[middle] < position { low = middle + 1 } else { high = middle }
        }
        return low < list.count && list[low] == position
    }

    // Resolves the group's entries once and writes every member's pushed frame.
    func push(_ round: GesNetworkPushRound) {
        union.removeAll(keepingCapacity: true)
        for position in 0..<round.identities.count where marked[position] { union.append(position) }
        let (first, link, _, entries) = members[0]
        do {
            try first.resolveGroup(link, entries, round, self)
        } catch {
            for member in members { _ = member.connection.failStore(member.link, error) }
            return
        }
        for member in 0..<members.count {
            let (connection, link, index, entries) = members[member]
            connection.writePushed(link, index, entries, round, self, member)
        }
    }

    // Forgets the round's answers, so that the group keeps no state alive until the next round.
    func end() {
        for position in 0..<count {
            marked[position] = false
            states[position] = nil
            owned[position] = nil
            freshStates[position] = nil
            freshOwned[position] = nil
            passed[position] = .nothing
        }
        members.removeAll(keepingCapacity: true)
        union.removeAll(keepingCapacity: true)
        again.removeAll(keepingCapacity: true)
    }
}
