// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

// The shared push round (specs/Network.md#push-work): one store change pushed to all connections of an owning side at once. The
// connections whose resolve calls see the same inputs form a group, which the resolver answers once per entry; the owner entry
// table checks, encodes and hashes each answered state once and writes each entry record once per base the receivers hold.
// The round finds the store once and each changed entry's slot in the owner entry table once; what remains per connection is
// its coverage, the comparison with what it holds by slot number and its pushed frame.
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
        var network: GesBoundNetwork?
        var store: GesNetworkStore?
        for connection in connections {
            if !connection.live { continue }
            // The connections of a server end share their network: its store is found once.
            if connection.network !== network {
                network = connection.network
                store = connection.network.findStore(typeName)
            }
            guard let store else { continue }
            let link = connection.storeLinks[store.index]
            if !link.owner || link.binding == nil || link.subscribers.isEmpty { continue }
            let entries = connection.ownerEntries(link)
            if round == nil {
                // A resolver that commits a change while a round runs starts a round of its own.
                let shared = connection.ownerShare!.round
                round = shared.running ? GesNetworkPushRound() : shared
                round!.begin(typeName, created, changed, removed, entries)
            }
            if round!.identities.isEmpty { return }
            round!.add(connection, link, store.index, entries)
        }
        guard let round else { return }
        for group in 0..<round.groupCount { round.group(at: group).push(round) }
    }

    // Owner: writes the pushed frame of one connection from its group's answers: for each covered entry the marker or the entry
    // record the owner entry table wrote for the base the connection holds; nothing when no entry changed for it. Each entry
    // takes one lookup by slot number in the held map; the group's entry keeps the record of the last base written.
    func writePushed(_ link: GesNetworkStoreLink, _ index: Int, _ entries: GesNetworkOwnerEntries, _ round: GesNetworkPushRound, _ group: GesNetworkPushGroup, _ member: Int) {
        if !live { return }
        do {
            storeBody.clear()
            storeCount = 0
            var written = false
            let all = group.coversAll[member]
            let listed = group.positions[member]
            for item in 0..<(all ? round.identities.count : listed.count) {
                let position = all ? item : listed[item]
                let pushed = group.entries[position]
                var slot = round.slot(entries, position)
                let held = link.heldOf(slot)
                // Unchanged answers the group's held version; a connection that holds another one takes the answer without it.
                var unchanged = pushed.unchanged
                let fresh = unchanged && !(held.map { GesHandleStates.versionEquals($0.answer, pushed.passed) } ?? false)
                if fresh { unchanged = false }
                let state = fresh ? pushed.freshState : pushed.state
                let entry = try putEntry(
                    link,
                    entries,
                    round.identities[position],
                    round.ids[position],
                    &slot,
                    held,
                    state?.notVisible ?? false,
                    state?.answerVersion ?? .nothing,
                    unchanged,
                    fresh ? pushed.freshOwned : pushed.owned,
                    true,
                    pushed
                )
                round.keep(entries, position, slot)
                guard let entry else { continue }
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
                guard let holding = member.link.heldOf(round.slot(member.entries, position)) else { continue }
                passed = holding.answer
                break
            }
            group.entries[position].passed = passed
            _ = storeBatch.add(round.identities[position], link.type, link.projection, link.party, heldVersion: passed, partyValues: partyValues)
        }
        try resolveBatch(link, entries, round, group, binding, modelChecks, group.union, fresh: false)

        group.again.removeAll(keepingCapacity: true)
        for position in group.union where group.entries[position].unchanged {
            let pushed = group.entries[position]
            for member in 0..<group.members.count {
                let (_, memberLink, _, memberEntries) = group.members[member]
                if let holding = memberLink.heldOf(round.slot(memberEntries, position)), GesHandleStates.versionEquals(holding.answer, pushed.passed) { continue }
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
            let pushed = group.entries[position]
            if fresh {
                pushed.freshState = state
                pushed.freshOwned = owned
            } else {
                pushed.unchanged = storeBatch[call].answer == .unchanged
                pushed.state = state
                pushed.owned = owned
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

// The scratch of one push round: the changed identities in identity order with their entry ids and their slots in the owner
// entry table of the first connection, and the groups of connections.
final class GesNetworkPushRound {
    private var byKey: [GesNetworkConnection.PushKey: GesNetworkPushGroup] = [:]
    private var groups: [GesNetworkPushGroup] = []
    private var covered: [Int] = []
    private(set) var groupCount = 0
    private(set) var identities: [GesHandle] = []
    private(set) var ids: [GesNetworkStoreLink.Key] = []
    private(set) var running = false
    // The slot of each changed identity in the round's table, nil while no connection holds it; looked up once per round.
    private var slots: [GesNetworkOwnerSlot?] = []
    // The owner entry table the slots belong to: that of the round's first connection.
    private var entries: GesNetworkOwnerEntries?

    func group(at index: Int) -> GesNetworkPushGroup { groups[index] }

    // Collects the changed identities of the type once for all connections.
    func begin(_ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle], _ entries: GesNetworkOwnerEntries) {
        running = true
        self.entries = entries
        entries.beginRound()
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
        for identity in identities {
            let id = GesNetworkStoreLink.Key(GesStore.entryId(identity))
            ids.append(id)
            slots.append(entries.find(id))
        }
    }

    // The slot of a changed identity in a connection's table, nil when no connection holds it: the round's for its own table,
    // looked up by entry id in another.
    func slot(_ entries: GesNetworkOwnerEntries, _ position: Int) -> GesNetworkOwnerSlot? {
        if entries !== self.entries { return entries.find(ids[position]) }
        guard let slot = slots[position], !slot.removed else { return nil }
        return slot
    }

    // Keeps the slot a connection took for a changed identity in the round's table for the connections after it.
    func keep(_ entries: GesNetworkOwnerEntries, _ position: Int, _ slot: GesNetworkOwnerSlot?) {
        if let slot, entries === self.entries, slots[position] !== slot { slots[position] = slot }
    }

    // Adds a connection to the group of its resolve inputs with the changed entries its subscriptions cover: all of them when one
    // covers the whole store.
    func add(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ index: Int, _ entries: GesNetworkOwnerEntries) {
        covered.removeAll(keepingCapacity: true)
        let all = link.coversStore
        if !all {
            let targets = link.targets
            for position in 0..<identities.count where targets.contains(where: { GesNetworkStoreLink.covers($0, identities[position]) }) {
                covered.append(position)
            }
            if covered.isEmpty { return }
        } else if identities.isEmpty {
            return
        }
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
        group.add(connection, link, index, entries, all ? nil : covered)
    }

    func end() {
        for group in 0..<groupCount { groups[group].end() }
        groupCount = 0
        byKey.removeAll(keepingCapacity: true)
        identities.removeAll(keepingCapacity: true)
        ids.removeAll(keepingCapacity: true)
        slots.removeAll(keepingCapacity: true)
        entries?.endRound()
        entries = nil
        running = false
    }
}

// One group of a push round: its connections with the entries each covers, and per changed entry the version passed, the
// answer and, for connections that hold another version than the group's, the answer without a held version.
final class GesNetworkPushGroup {
    private var marked: [Bool] = []
    private var markedAll = false
    private var count = 0
    private(set) var members: [(connection: GesNetworkConnection, link: GesNetworkStoreLink, index: Int, entries: GesNetworkOwnerEntries)] = []
    // The positions each member covers, in identity order, unless it covers all; the lists are reused from round to round.
    private(set) var positions: [[Int]] = []
    private(set) var coversAll: [Bool] = []
    // The positions any member covers, in identity order, and those resolved once more without a held version.
    private(set) var union: [Int] = []
    var again: [Int] = []
    // The answers of each changed entry, reused from round to round.
    private(set) var entries: [GesNetworkPushEntry] = []

    func begin(_ count: Int) {
        self.count = count
        if entries.count >= count { return }
        while entries.count < count { entries.append(GesNetworkPushEntry()) }
        marked = Array(repeating: false, count: count)
    }

    // Adds a member with the positions it covers, nil for all of them.
    func add(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ index: Int, _ entries: GesNetworkOwnerEntries, _ covered: [Int]?) {
        if members.count == positions.count { positions.append([]) }
        positions[members.count].removeAll(keepingCapacity: true)
        if let covered {
            positions[members.count].append(contentsOf: covered)
            for position in covered { marked[position] = true }
        } else {
            markedAll = true
        }
        coversAll.append(covered == nil)
        members.append((connection, link, index, entries))
    }

    // Whether a member covers a position.
    func covers(_ member: Int, _ position: Int) -> Bool {
        if coversAll[member] { return true }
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
        for position in 0..<round.identities.count where markedAll || marked[position] { union.append(position) }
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
            entries[position].clear()
        }
        markedAll = false
        members.removeAll(keepingCapacity: true)
        coversAll.removeAll(keepingCapacity: true)
        union.removeAll(keepingCapacity: true)
        again.removeAll(keepingCapacity: true)
    }
}

// The answers of one changed entry in a push group: the version passed, the answer, the answer without a held version, and the
// entry record last written for a base with the state and base it was written for, which the next member holding the same base
// takes without asking the owner entry table again.
final class GesNetworkPushEntry {
    var passed = GesValue.nothing
    var state: GesHandleState?
    var unchanged = false
    var owned: GesNetworkOwnedState?
    var freshState: GesHandleState?
    var freshOwned: GesNetworkOwnedState?
    var memoOwned: GesNetworkOwnedState?
    var memoBase: GesNetworkEncoding?
    var memoRecord: [UInt8]?

    func clear() {
        passed = .nothing
        state = nil
        unchanged = false
        owned = nil
        freshState = nil
        freshOwned = nil
        memoOwned = nil
        memoBase = nil
        memoRecord = nil
    }
}
