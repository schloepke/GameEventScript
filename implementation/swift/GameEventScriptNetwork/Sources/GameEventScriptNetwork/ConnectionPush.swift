// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The shared push round (specs/Network.md#push-work): one store change pushed to all connections of an owning side at once. The
// connections whose resolve calls see the same inputs form a group, which the resolver answers once per entry; the owner entry
// table checks, encodes and hashes each answered state once and writes each entry record once per base the receivers hold.
// The round finds the stores once and each changed entry's slot in an owner entry table once; what remains per connection and
// view is its coverage, the comparison with what it holds by slot number and its pushed frame. A type with several views has one
// store per view: a connection joins its group once per view it subscribes to, and one answer serves all of them.
extension GesNetworkConnection {
    // Owner: pushes the changed entries of a type that the receiver's subscriptions cover as one pushed frame per view.
    func pushChanges(_ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        Self.pushRound([self], typeName, created, changed, removed)
        if !leases.isEmpty && !removed.isEmpty { removeLeased(typeName, removed) }
    }

    // Pushes one change of a type to every connection that owns it and has subscriptions: each receives per view, in store order,
    // one pushed frame with the changed entries its subscriptions cover, as if it had pushed alone. A failing resolver closes the connections of
    // its group, an entry that fits no frame or a full send queue the connection concerned.
    static func pushRound(_ connections: [GesNetworkConnection], _ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        let share = connections.first?.ownerShare
        share?.depth += 1
        defer { share?.leave() }
        pushEntries(connections, typeName, created, changed, removed)
        if !removed.isEmpty { pushRootRemovals(connections, typeName, removed) }
        if let first = connections.first, first.network.hasLeaseStores { pushLeases(connections, typeName, created, changed, removed) }
    }

    // Removes the attached entries of the roots an owner reports as removed from each connection that holds them, as one pushed
    // frame per attached type, without asking their resolver and whether or not the connection covers the root or them
    // (specs/Network.md#attached-types).
    private static func pushRootRemovals(_ connections: [GesNetworkConnection], _ typeName: String, _ removed: [GesHandle]) {
        var roots: [GesHandle]?
        for connection in connections {
            if !connection.live { continue }
            for store in connection.network.attachedStores(typeName) {
                let link = connection.storeLinks[store.index]
                if !link.owner || link.held.isEmpty { continue }
                if roots == nil { roots = sortedUnique(removed.filter { $0.typeName == typeName }.map { $0.withView(.nothing, "") }) }
                connection.pushRootRemovals(link, store.index, roots!)
            }
        }
    }

    private func pushRootRemovals(_ link: GesNetworkStoreLink, _ index: Int, _ roots: [GesHandle]) {
        var identities: [GesHandle] = []
        for held in link.held.values where Self.hasRoot(roots, held.slot.identity) { identities.append(held.slot.identity) }
        if identities.isEmpty { return }
        identities.sort { GesEntryDelta.compare($0, $1) < 0 }
        storeBody.clear()
        storeCount = 0
        let entries = ownerEntries(link)
        do {
            for identity in identities {
                let id = GesNetworkStoreLink.Key(GesStore.entryId(identity))
                var slot = entries.find(id)
                guard let entry = try putEntry(link, entries, identity, id, &slot, link.heldOf(slot), false, .nothing, false, nil, true, nil) else { continue }
                if storeBody.length + entry.count + GesNetworkStoreLink.headerBytes > link.frameLimit && !writeEntriesPage(index, GesNetworkStoreLink.pushed, false) { return }
                storeBody.writeBytes(entry)
                storeCount += 1
            }
            _ = writeEntriesPage(index, GesNetworkStoreLink.pushed, true)
        } catch {
            _ = failStore(link, error)
        }
    }

    // Whether the sorted roots name the root of an attached entry.
    private static func hasRoot(_ roots: [GesHandle], _ identity: GesHandle) -> Bool {
        var low = 0
        var high = roots.count - 1
        while low <= high {
            let middle = Int(UInt(bitPattern: low + high) >> 1)
            let order = GesHandle.compareKey(roots[middle].id, identity.id)
            if order == 0 { return true }
            if order < 0 { low = middle + 1 } else { high = middle - 1 }
        }
        return false
    }

    // Pushes the changed entries of the type itself.
    static func pushEntries(_ connections: [GesNetworkConnection], _ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        var round: GesNetworkPushRound?
        defer { round?.end() }
        var network: GesBoundNetwork?
        var views: [GesNetworkStore] = []
        for connection in connections {
            if !connection.live { continue }
            // The connections of a server end share their network: its stores are found once.
            if connection.network !== network {
                network = connection.network
                views = connection.network.views(typeName)
            }
            for view in 0..<views.count {
                let index = views[view].index
                let link = connection.storeLinks[index]
                if !link.owner || link.binding == nil || link.subscribers.isEmpty { continue }
                let entries = connection.ownerEntries(link)
                if round == nil {
                    // A resolver that commits a change while a round runs starts a round of its own.
                    let shared = connection.ownerShare!.round
                    round = shared.running ? GesNetworkPushRound() : shared
                    round!.begin(views[view].type, created, changed, removed)
                }
                if round!.identities.isEmpty { return }
                round!.add(connection, link, index, view, entries)
            }
        }
        guard let round else { return }
        for group in 0..<round.groupCount { round.group(at: group).push(round) }
    }

    // Owner: writes the pushed frame of one connection from its group's answers: for each covered entry the marker or the entry
    // record the owner entry table wrote for the base the connection holds; nothing when no entry changed for it. Each entry
    // takes one lookup by slot number in the held map; the group's entry keeps the record of the last base written.
    func writePushed(
        _ link: GesNetworkStoreLink,
        _ index: Int,
        _ entries: GesNetworkOwnerEntries,
        _ part: GesNetworkPushPart,
        _ round: GesNetworkPushRound,
        _ group: GesNetworkPushGroup,
        _ member: Int
    ) {
        if !live { return }
        do {
            storeBody.clear()
            storeCount = 0
            var written = false
            let all = group.coversAll[member]
            let listed = group.positions[member]
            let slots = round.slots(part.view)
            for item in 0..<(all ? round.identities.count : listed.count) {
                let position = all ? item : listed[item]
                let pushed = part.entries[position]
                var slot = slots.slot(round, entries, position)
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
                slots.keep(entries, position, slot)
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
    func resolveGroup(_ round: GesNetworkPushRound, _ group: GesNetworkPushGroup) throws {
        let part = group.members[0].part
        let link = part.link!
        if link.several { return try resolveViews(link, round, group) }
        let entries = part.ownerEntries!
        let slots = round.slots(part.view)
        let binding = link.binding!
        let modelChecks = link.host?.modelChecks ?? false
        for position in group.union {
            var passed = GesValue.nothing
            for member in group.members {
                guard let holding = member.link.heldOf(slots.slot(round, member.entries, position)) else { continue }
                passed = holding.answer
                break
            }
            part.entries[position].passed = passed
            _ = storeBatch.add(round.identities[position], link.type, link.asked, link.party, heldVersion: passed, partyValues: partyValues)
        }
        try resolveBatch(link, entries, round, group, part, binding, modelChecks, group.union, fresh: false)
        if link.leaseRoot != nil { try hideLeases(link, round, group, group.union, fresh: false) }

        group.again.removeAll(keepingCapacity: true)
        for position in group.union where part.entries[position].unchanged {
            let pushed = part.entries[position]
            for member in 0..<group.members.count {
                let (_, memberLink, _, memberEntries, _) = group.members[member]
                if let holding = memberLink.heldOf(slots.slot(round, memberEntries, position)), GesHandleStates.versionEquals(holding.answer, pushed.passed) { continue }
                if !group.covers(member, position) { continue }
                group.again.append(position)
                break
            }
        }
        if group.again.isEmpty { return }
        for position in group.again {
            _ = storeBatch.add(round.identities[position], link.type, link.asked, link.party, heldVersion: .nothing, partyValues: partyValues)
        }
        try resolveBatch(link, entries, round, group, part, binding, modelChecks, group.again, fresh: true)
        if link.leaseRoot != nil { try hideLeases(link, round, group, group.again, fresh: true) }
    }

    // Resolves the group's entries once for all views of a type with several: each call asks for the full state and passes no
    // version, because the views hold different parts of it. Each view then filters and projects the answer through its owner
    // entry table and tests its own visibility rule.
    private func resolveViews(_ link: GesNetworkStoreLink, _ round: GesNetworkPushRound, _ group: GesNetworkPushGroup) throws {
        try answerViews(link, round, group)
        if link.leaseRoot != nil { try hideLeases(link, round, group, group.union, fresh: false) }
    }

    private func answerViews(_ link: GesNetworkStoreLink, _ round: GesNetworkPushRound, _ group: GesNetworkPushGroup) throws {
        defer { storeBatch.end() }
        let modelChecks = link.host?.modelChecks ?? false
        for position in group.union {
            _ = storeBatch.add(round.identities[position], link.type, nil, link.party, heldVersion: .nothing, partyValues: partyValues)
        }
        try resolveMembers(group, link.binding!)
        for call in 0..<storeBatch.count {
            let position = group.union[call]
            var full: GesHandleState?
            for part in group.parts where part.covers(position) {
                let (state, owned) = try checked(part.link!, part.ownerEntries!, storeBatch[call], round.ids[position], modelChecks, &full)
                let pushed = part.entries[position]
                pushed.state = state
                pushed.owned = owned
            }
        }
    }

    // Asks the resolver for the batch while no member may change its party values.
    func resolveMembers(_ group: GesNetworkPushGroup, _ binding: GesHandleBinding) throws {
        for member in group.members { member.connection.resolverDepth += 1 }
        defer { for member in group.members { member.connection.resolverDepth -= 1 } }
        try GesHandleStates.resolveMany(binding, storeBatch)
    }

    private func resolveBatch(
        _ link: GesNetworkStoreLink,
        _ entries: GesNetworkOwnerEntries,
        _ round: GesNetworkPushRound,
        _ group: GesNetworkPushGroup,
        _ part: GesNetworkPushPart,
        _ binding: GesHandleBinding,
        _ modelChecks: Bool,
        _ positions: [Int],
        fresh: Bool
    ) throws {
        defer { storeBatch.end() }
        try resolveMembers(group, binding)
        for call in 0..<storeBatch.count {
            let position = positions[call]
            var full: GesHandleState?
            let (state, owned) = try checked(link, entries, storeBatch[call], round.ids[position], modelChecks, &full)
            let pushed = part.entries[position]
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
    // The members of a push group: connections whose resolve calls see the same resolver, host, party and party values and whose
    // owner share and network give them the same entry tables. The link is that of any of the connection's views of the type,
    // which have these inputs in common. A resolver that is no class is told apart by the connection's binding, so its
    // connection forms a group of its own.
    struct PushKey: Hashable {
        let connection: GesNetworkConnection
        let link: GesNetworkStoreLink
        let resolver: AnyObject

        init(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink) {
            self.connection = connection
            self.link = link
            resolver = Self.source(link.binding)!
        }

        static func == (left: Self, right: Self) -> Bool {
            left.connection.ownerShare === right.connection.ownerShare && left.connection.network === right.connection.network && left.resolver === right.resolver
                && left.link.host === right.link.host && left.link.party == right.link.party
                && left.connection.partyHash == right.connection.partyHash && left.connection.partyMap == right.connection.partyMap
                && (left.link.leaseRoot == nil || sameSource(left.link.leaseRoot!, right.link.leaseRoot!))
        }

        // The sight of a lease needs the answers for the entry it stands for as well.
        private static func sameSource(_ left: GesNetworkStoreLink, _ right: GesNetworkStoreLink) -> Bool {
            left.host === right.host && left.party == right.party && source(left.binding) === source(right.binding)
        }

        private static func source(_ binding: GesHandleBinding?) -> AnyObject? {
            guard let binding else { return nil }
            return type(of: binding.resolver) is AnyClass ? binding.resolver as AnyObject : binding
        }

        func hash(into hasher: inout Hasher) {
            hasher.combine(ObjectIdentifier(resolver))
            hasher.combine(ObjectIdentifier(connection.ownerShare!))
            hasher.combine(link.party)
            hasher.combine(connection.partyHash)
        }
    }
}

// The scratch of a push round checks no exclusivity at run time: one round uses it at a time and every access is a single read or
// write, while the checks cost a measurable part of a push to many connections.

// The scratch of one push round: the changed identities in identity order with their entry ids, per view of the type their
// slots in an owner entry table, and the groups of connections.
final class GesNetworkPushRound {
    @exclusivity(unchecked) private var byKey: [GesNetworkConnection.PushKey: GesNetworkPushGroup] = [:]
    @exclusivity(unchecked) private var groups: [GesNetworkPushGroup] = []
    @exclusivity(unchecked) private var covered: [Int] = []
    @exclusivity(unchecked) private(set) var groupCount = 0
    @exclusivity(unchecked) private(set) var identities: [GesHandle] = []
    @exclusivity(unchecked) private(set) var ids: [GesNetworkStoreLink.Key] = []
    @exclusivity(unchecked) private(set) var running = false
    @exclusivity(unchecked) private var slots: [GesNetworkPushSlots] = []

    func group(at index: Int) -> GesNetworkPushGroup { groups[index] }

    // The slots of the changed identities in the tables of a view, by its position among the type's views.
    func slots(_ view: Int) -> GesNetworkPushSlots { slots[view] }

    // Collects the changed identities of the type once for all connections.
    func begin(_ type: GesHandleType, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        running = true
        for handles in [created, changed, removed] {
            // A handle of another type, or whose id of several values is not spelled canonically, names no entry.
            for handle in handles where handle.typeName == type.name && type.takesId(handle) { identities.append(handle.withView(.nothing, "")) }
        }
        identities.sort { GesEntryDelta.compare($0, $1) < 0 }
        var kept = 0
        for position in 0..<identities.count where kept == 0 || GesEntryDelta.compare(identities[kept - 1], identities[position]) != 0 {
            identities[kept] = identities[position]
            kept += 1
        }
        identities.removeSubrange(kept...)
        for identity in identities { ids.append(GesNetworkStoreLink.Key(GesStore.entryId(identity))) }
    }

    // Adds a connection to the group of its resolve inputs with the changed entries its subscriptions to one view cover: all of
    // them when one covers the whole store.
    func add(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ index: Int, _ view: Int, _ entries: GesNetworkOwnerEntries) {
        while slots.count <= view { slots.append(GesNetworkPushSlots()) }
        slots[view].begin(self, entries)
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
        let key = GesNetworkConnection.PushKey(connection, link)
        let group: GesNetworkPushGroup
        if let known = byKey[key] {
            group = known
        } else {
            if groupCount == groups.count { groups.append(GesNetworkPushGroup()) }
            group = groups[groupCount]
            groupCount += 1
            byKey[key] = group
        }
        group.add(connection, link, index, view, entries, identities.count, all ? nil : covered)
    }

    func end() {
        for group in 0..<groupCount { groups[group].end() }
        groupCount = 0
        byKey.removeAll(keepingCapacity: true)
        identities.removeAll(keepingCapacity: true)
        ids.removeAll(keepingCapacity: true)
        for view in slots { view.end() }
        running = false
    }
}

// The slots of a round's changed identities in the owner entry table of one view, that of the first connection that subscribes to
// the view, each nil while no connection holds the identity; looked up once per round.
final class GesNetworkPushSlots {
    @exclusivity(unchecked) private var slots: [GesNetworkOwnerSlot?] = []
    @exclusivity(unchecked) private var entries: GesNetworkOwnerEntries?

    func begin(_ round: GesNetworkPushRound, _ entries: GesNetworkOwnerEntries) {
        if self.entries != nil { return }
        self.entries = entries
        entries.beginRound()
        for id in round.ids { slots.append(entries.find(id)) }
    }

    // The slot of a changed identity in a connection's table, nil when no connection holds it: the round's for its own table,
    // looked up by entry id in another.
    func slot(_ round: GesNetworkPushRound, _ entries: GesNetworkOwnerEntries, _ position: Int) -> GesNetworkOwnerSlot? {
        if entries !== self.entries { return entries.find(round.ids[position]) }
        guard let slot = slots[position], !slot.removed else { return nil }
        return slot
    }

    // Keeps the slot a connection took for a changed identity in the round's table for the connections after it.
    func keep(_ entries: GesNetworkOwnerEntries, _ position: Int, _ slot: GesNetworkOwnerSlot?) {
        if let slot, entries === self.entries, slots[position] !== slot { slots[position] = slot }
    }

    func end() {
        slots.removeAll(keepingCapacity: true)
        entries?.endRound()
        entries = nil
    }
}

// One group of a push round: its members, one per connection and subscribed view with the entries covered there, and per view
// the answers of the changed entries.
final class GesNetworkPushGroup {
    // The members in connection order, those of one connection in store order.
    @exclusivity(unchecked) private(set) var members: [(connection: GesNetworkConnection, link: GesNetworkStoreLink, index: Int, entries: GesNetworkOwnerEntries, part: GesNetworkPushPart)] = []
    // The positions each member covers, in identity order, unless it covers all; the lists are reused from round to round.
    @exclusivity(unchecked) private(set) var positions: [[Int]] = []
    @exclusivity(unchecked) private(set) var coversAll: [Bool] = []
    // The positions any member covers, in identity order, and those resolved once more without a held version.
    @exclusivity(unchecked) private(set) var union: [Int] = []
    @exclusivity(unchecked) var again: [Int] = []
    // The parts by view; one without a member covers nothing.
    @exclusivity(unchecked) private(set) var parts: [GesNetworkPushPart] = []

    // Adds a member with the positions it covers of the round's count, nil for all of them.
    func add(_ connection: GesNetworkConnection, _ link: GesNetworkStoreLink, _ index: Int, _ view: Int, _ entries: GesNetworkOwnerEntries, _ count: Int, _ covered: [Int]?) {
        while parts.count <= view { parts.append(GesNetworkPushPart(parts.count)) }
        let part = parts[view]
        part.begin(link, entries, count)
        if members.count == positions.count { positions.append([]) }
        positions[members.count].removeAll(keepingCapacity: true)
        if let covered {
            positions[members.count].append(contentsOf: covered)
        }
        part.cover(covered)
        coversAll.append(covered == nil)
        members.append((connection, link, index, entries, part))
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
        for position in 0..<round.identities.count where parts.contains(where: { $0.covers(position) }) { union.append(position) }
        do {
            try members[0].connection.resolveGroup(round, self)
        } catch {
            for member in members { _ = member.connection.failStore(member.link, error) }
            return
        }
        for member in 0..<members.count {
            let (connection, link, index, entries, part) = members[member]
            connection.writePushed(link, index, entries, part, round, self, member)
        }
    }

    // Forgets the round's answers, so that the group keeps no state alive until the next round.
    func end() {
        for part in parts { part.end() }
        members.removeAll(keepingCapacity: true)
        coversAll.removeAll(keepingCapacity: true)
        union.removeAll(keepingCapacity: true)
        again.removeAll(keepingCapacity: true)
    }
}

// One view in a push group: the store and entry table of its first member, whose answers the others share, the positions its
// members cover, and per changed entry the version passed, the answer and, for connections that hold another version than the
// group's, the answer without a held version.
final class GesNetworkPushPart {
    // The view's position among the type's views.
    let view: Int
    @exclusivity(unchecked) private(set) var link: GesNetworkStoreLink?
    @exclusivity(unchecked) private(set) var ownerEntries: GesNetworkOwnerEntries?
    // The answers of each changed entry, reused from round to round.
    @exclusivity(unchecked) private(set) var entries: [GesNetworkPushEntry] = []
    @exclusivity(unchecked) private var marked: [Bool] = []
    @exclusivity(unchecked) private var markedAll = false
    @exclusivity(unchecked) private var count = 0

    init(_ view: Int) { self.view = view }

    func covers(_ position: Int) -> Bool { markedAll || position < count && marked[position] }

    // Marks the positions a member covers, nil for all of them.
    func cover(_ positions: [Int]?) {
        guard let positions else {
            markedAll = true
            return
        }
        for position in positions { marked[position] = true }
    }

    func begin(_ link: GesNetworkStoreLink, _ entries: GesNetworkOwnerEntries, _ count: Int) {
        if self.link != nil { return }
        self.link = link
        ownerEntries = entries
        self.count = count
        if self.entries.count >= count { return }
        while self.entries.count < count { self.entries.append(GesNetworkPushEntry()) }
        marked = Array(repeating: false, count: count)
    }

    func end() {
        for position in 0..<count {
            marked[position] = false
            entries[position].clear()
        }
        markedAll = false
        count = 0
        link = nil
        ownerEntries = nil
    }
}

// The answers of one changed entry in a push group: the version passed, the answer, the answer without a held version, and the
// entry record last written for a base with the state and base it was written for, which the next member holding the same base
// takes without asking the owner entry table again.
final class GesNetworkPushEntry {
    @exclusivity(unchecked) var passed = GesValue.nothing
    @exclusivity(unchecked) var state: GesHandleState?
    @exclusivity(unchecked) var unchanged = false
    @exclusivity(unchecked) var owned: GesNetworkOwnedState?
    @exclusivity(unchecked) var freshState: GesHandleState?
    @exclusivity(unchecked) var freshOwned: GesNetworkOwnedState?
    @exclusivity(unchecked) var memoOwned: GesNetworkOwnedState?
    @exclusivity(unchecked) var memoBase: GesNetworkEncoding?
    @exclusivity(unchecked) var memoRecord: [UInt8]?

    // Turns an answer that is not visible into missing, for a lease; whether a state is left.
    func hideUnseen(fresh: Bool) -> Bool {
        guard let state = fresh ? freshState : self.state else { return false }
        if state.notVisible { hide(fresh: fresh) }
        return !state.state.isNothing || !fresh && unchanged
    }

    // Makes the answer missing.
    func hide(fresh: Bool) {
        if fresh {
            freshState = nil
            freshOwned = nil
            return
        }
        state = nil
        owned = nil
        unchanged = false
    }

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
