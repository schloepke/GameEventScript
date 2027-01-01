// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Leases at the owning side of a connection (specs/Network.md#leases): the store of a lease type is served from GesLeases, the
// other side's session follows the connection's, its requests for leases are decided on arrival, and a change request against
// another session's lease is refused before the application hears of it.
extension GesNetworkConnection {
    /// Enforces leases on a connection without a server end (specs/Network.md#leases); a server end uses
    /// ``GesNetworkServerEnd/addLeases(_:)`` instead.
    ///
    /// The connection serves the lease type's store, when the network lists it, in place of a call of
    /// `own(_:resolver:party:host:)`, decides the other side's requests for leases, pushes every lease that begins or ends, refuses
    /// a change request against another session's lease with `GesTransactionReason.leased`, and suspends, resumes and closes the
    /// session with its own state. The embedding opens the session, calls `GesLeases.advance()` at `GesLeases.nextDeadline`, reports
    /// removed entries of the leased type through ``storeListener`` or `GesLeases.removed(_:)`, and closes the connection before it
    /// drops it, which ends the session.
    /// - Parameters:
    ///   - leases: The leases; several connections may share them, each with a session of its own.
    ///   - session: The other side's session, which `GesLeases.openSession()` gave. A connection that is closed already closes it.
    /// - Throws: `GesApiError.invalidArgument` when the session is not open, this side owns no store of the leased type, the
    ///   connection has leases of the type or another source for its store already, or the network declares the type differently;
    ///   `GesApiError.invalidOperation` when the call comes from inside a resolver this connection runs.
    public func useLeases(_ leases: GesLeases, session: Int64) throws {
        if !leases.isOpen(session) { throw GesApiError.invalidArgument("The session \(session) is not open.") }
        if resolverDepth > 0 { throw GesApiError.invalidOperation("A connection takes no leases while one of its resolvers runs.") }
        try requireLeases(leases)
        if ownerShare == nil { ownerShare = GesNetworkOwnerShare() }
        addLeases(GesNetworkLeaseFeed(leases, storeListener, ownerShare!), session)
    }

    /// The other side's session in the leases of a type, for `GesLeases.mayChange(_:session:)`, `GesLeases.check(_:session:)` and
    /// the like.
    /// - Parameter type: The lease type.
    /// - Returns: The number of the session; 0 before the connection is connected, once it closed and without leases of the type.
    public func leaseSession(_ type: GesHandleType) -> Int64 { findLeases(type.name)?.session ?? 0 }

    private func findLeases(_ typeName: String) -> GesNetworkLeaseSession? { leases.first { $0.leases.type.name == typeName } }

    // Throws unless this side can enforce the leases.
    func requireLeases(_ leases: GesLeases) throws {
        let type = leases.type
        let root = type.root!
        guard let owned = network.views(root.name).first, storeLinks[owned.index].owner else { throw Self.noStore(root.name, true) }
        if findLeases(type.name) != nil { throw GesApiError.invalidArgument("The leases of '@\(type.name)' are in use already.") }
        guard let view = network.views(type.name).first else { return }
        if !view.type.isLease || view.type.root!.name != root.name { throw GesApiError.invalidArgument("The network declares '@\(type.name)' differently.") }
        if storeLinks[view.index].binding != nil { throw GesApiError.invalidArgument("The store of '@\(type.name)' has another source already.") }
    }

    // Takes leases over with the session the embedding opened, or with 0 to open one with the connection.
    func addLeases(_ feed: GesNetworkLeaseFeed, _ session: Int64) {
        let added = GesNetworkLeaseSession(feed, session)
        leases.append(added)
        let views = network.views(feed.leases.type.name)
        if let first = views.first {
            let binding = GesHandleBinding(type: first.type, resolver: feed)
            for view in views {
                storeLinks[view.index].leases = added
                storeLinks[view.index].binding = binding
            }
        }
        if session == 0 && live { added.session = feed.leases.openSession() }
        if state == .suspended {
            feed.leases.suspend(added.session)
        } else if state == .closed {
            closeLeases()
        }
        for view in views { serveWaitingSubscriptions(view.index, storeLinks[view.index]) }
    }

    // The connection connected with a new session.
    func openLeases() {
        for lease in leases where lease.opens && lease.session == 0 { lease.session = lease.leases.openSession() }
    }

    func suspendLeases() {
        for lease in leases { lease.leases.suspend(lease.session) }
    }

    // The session goes on: the same one, or after a reconnect a new one of the other side, which holds nothing.
    func resumeLeases(renewed: Bool) {
        for lease in leases {
            if renewed { lease.leases.releaseSession(lease.session) }
            lease.leases.resume(lease.session)
        }
    }

    // The other side's party values changed, so its leases belong to somebody else.
    func releaseLeases() {
        for lease in leases { lease.leases.releaseSession(lease.session) }
    }

    // The connection closed, or its end is released: each session ends once. A lone connection also stops listening.
    func closeLeases() {
        for lease in leases {
            let session = lease.session
            if session == 0 { continue }
            lease.session = 0
            lease.leases.close(session)
            if !lease.opens { lease.feed.stop() }
        }
    }

    // Ends the leases on entries of a leased type that their owner removed.
    func removeLeased(_ typeName: String, _ removed: [GesHandle]) {
        for lease in leases { lease.feed.rootChanged(typeName, removed) }
    }

    // Owner: grants the operations on the store of a lease type (specs/Network.md#lease-requests-on-a-connection). Only the full
    // record's line grants any. Giving a lease back needs no more; everything else needs the right to change the leased entry and,
    // while a lease stands, to its record. False when it closed the connection.
    func checkLeaseRights(
        _ link: GesNetworkStoreLink,
        _ lease: GesNetworkLeaseSession,
        _ operations: [GesChangeOperation],
        _ stores: [Int],
        _ index: Int,
        _ rights: inout [Bool]
    ) throws -> Bool {
        for position in stores.indices where stores[position] == index && rights[position] {
            rights[position] = link.projection == nil
            let operation = operations[position]
            guard rights[position], operation.verb != .remove, operation.verb != .removeAll, let entry = operation.entry else { continue }
            guard let may = try mayChangeRoot(link.type.root!, entry) else { return false }
            rights[position] = may && (lease.leases.holder(of: entry).map { mayHold(link, entry, $0.state) } ?? true)
        }
        return true
    }

    // Owner: whether the other side may change a leased entry through at least one view of its type: the view accepts changes and
    // shows the entry, which passes the view's rule for changes. Nil when a failing resolver closed the connection.
    private func mayChangeRoot(_ type: GesHandleType, _ entry: GesHandle) throws -> Bool? {
        let root = try GesHandle(typeName: type.name, id: entry.id)
        if !GesStore.fits(type, root) { return false }
        for view in network.views(type.name) where view.acceptsChanges {
            let link = storeLinks[view.index]
            var found = false
            let served = serving(link) {
                try resolveStates(link, link.binding!, [root], withoutHeld: true)
                let answered = storeStates[0]
                found = try !answered.state.isNothing && (!view.hasChangeRule || shown(link, root, answered, changing: true))
                return true
            }
            if !served { return nil }
            if found { return true }
        }
        return false
    }

    // Owner: pushes the leases of changed entries of their root after them, since a lease shows only with its entry; a lease whose
    // sight and record are the same sends nothing. Only entries with a lease are asked for.
    static func pushLeases(_ connections: [GesNetworkConnection], _ typeName: String, _ created: [GesHandle], _ changed: [GesHandle], _ removed: [GesHandle]) {
        let first = connections[0]
        guard let lease = first.network.views(typeName).first?.type.leaseTypeName, !first.network.views(lease).isEmpty else { return }
        let known = first.ownerShare?.leases(lease)
        var leased: [GesHandle] = []
        for handles in [created, changed, removed] {
            for handle in handles where handle.typeName == typeName && (known == nil || known!.holder(of: handle) != nil) {
                // The key of a handle of the root fits its lease type, which takes its form from the root.
                if let entry = try? GesHandle(typeName: lease, id: handle.id) { leased.append(entry) }
            }
        }
        if !leased.isEmpty { pushEntries(connections, lease, [], leased, []) }
    }

    // Owner: whether at least one view of the leased type shows the other side the entry of each lease, into rootsShown. The
    // resolver answers once per entry for all views. Without a source nothing shows, and a failing one closes the connection, or
    // in a push round every connection of the group, like any failing resolver.
    func showRoots(_ link: GesNetworkStoreLink, _ leases: [GesHandle], _ group: GesNetworkPushGroup?) throws {
        rootsShown.removeAll(keepingCapacity: true)
        let root = link.leaseRoot!
        guard let binding = root.binding else {
            for _ in leases { rootsShown.append(false) }
            return
        }
        let modelChecks = root.host?.modelChecks ?? false
        defer { storeBatch.end() }
        for lease in leases {
            _ = storeBatch.add(try GesHandle(typeName: root.type.name, id: lease.id), root.type, root.asked, root.party, heldVersion: .nothing, partyValues: partyValues)
        }
        if let group {
            try resolveMembers(group, binding)
        } else {
            resolverDepth += 1
            defer { resolverDepth -= 1 }
            try GesHandleStates.resolveMany(binding, storeBatch)
        }
        for call in 0..<storeBatch.count {
            var full: GesHandleState?
            var shown = false
            let id = GesNetworkStoreLink.Key(GesStore.entryId(storeBatch[call].handle))
            for view in root.views where !shown {
                let shows = storeLinks[view.index]
                shown = try !checked(shows, ownerEntries(shows), storeBatch[call], id, modelChecks, &full).0.state.isNothing
            }
            rootsShown.append(shown)
        }
    }

    // Owner: turns the answers for leases the other side may not see into missing, which is what no lease looks like.
    func hideLeases(_ link: GesNetworkStoreLink, _ identities: [GesHandle]) throws {
        sightPositions.removeAll(keepingCapacity: true)
        sightLeases.removeAll(keepingCapacity: true)
        for position in identities.indices {
            if storeStates[position].notVisible {
                storeStates[position] = GesHandleStates.missingState
            } else if storeUnchanged[position] || !storeStates[position].state.isNothing {
                addSight(position, identities[position])
            }
        }
        if sightLeases.isEmpty { return }
        try showRoots(link, sightLeases, nil)
        for index in sightPositions.indices where !rootsShown[index] {
            let position = sightPositions[index]
            storeStates[position] = GesHandleStates.missingState
            storeUnchanged[position] = false
            storeOwned[position] = nil
        }
    }

    // The same for the answers of a push group, in every view.
    func hideLeases(_ link: GesNetworkStoreLink, _ round: GesNetworkPushRound, _ group: GesNetworkPushGroup, _ positions: [Int], fresh: Bool) throws {
        sightPositions.removeAll(keepingCapacity: true)
        sightLeases.removeAll(keepingCapacity: true)
        for position in positions {
            var shown = false
            for part in group.parts where part.covers(position) {
                if part.entries[position].hideUnseen(fresh: fresh) { shown = true }
            }
            if shown { addSight(position, round.identities[position]) }
        }
        if sightLeases.isEmpty { return }
        try showRoots(link, sightLeases, group)
        for index in sightPositions.indices where !rootsShown[index] {
            for part in group.parts where part.covers(sightPositions[index]) { part.entries[sightPositions[index]].hide(fresh: fresh) }
        }
    }

    private func addSight(_ position: Int, _ lease: GesHandle) {
        sightPositions.append(position)
        sightLeases.append(lease)
    }

    // Owner: whether the line of a lease store shows the other side a record and lets it change it. That a view shows the leased
    // entry is part of the right to change it (mayChangeRoot).
    private func mayHold(_ link: GesNetworkStoreLink, _ entry: GesHandle, _ record: GesValue) -> Bool {
        GesSchemaValues.shows(link.store, state: record, handle: entry, party: partyMap, scope: ruleScope)
            && GesSchemaValues.changes(link.store, state: record, handle: entry, party: partyMap, scope: ruleScope)
    }

    // Owner: whether a store of a received request has the source its operations need: a lease store also that of the leased type.
    func hasSource(_ store: Int) -> Bool {
        let link = storeLinks[store]
        return link.binding != nil && (link.leases == nil || storeLinks[network.views(link.type.root!.name)[0].index].binding != nil)
    }

    // Owner: decides a request with an operation on a lease store and answers it; what it begins or ends is pushed before. False
    // when it closed the connection.
    func decideLease(_ index: Int, _ store: Int, _ transaction: Int64, _ operations: [GesChangeOperation], _ overwrite: Bool, _ key: GesValue?) throws -> Bool {
        let link = storeLinks[store]
        let lease = link.leases!
        // Giving a lease back needs no right to the entry, so a store that accepts no changes may have no party here; nobody reads it.
        let author = max(1, storeLinks[network.views(link.type.root!.name)[0].index].party)
        let request = try GesChangeRequest(author: author, transaction: transaction, operations: operations, overwrite: overwrite, key: key)
        let decision = lease.leases.answer(request, session: lease.session, partyValues: partyValues) { self.mayHold(link, operations[0].entry!, $0) }
        // The application may have closed the connection in its policy or a listener.
        return live && answered(sendChangeAnswer(index, transaction, decision.reason, decision.detail, 0, decision.issues))
    }

    // Owner: names the other side's sessions in a request, for a host that checks the leases once more when it decides it.
    func withSessions(_ request: GesChangeRequest) -> GesChangeRequest {
        leases.reduce(request) { $1.session == 0 ? $0 : $0.namingSession($1.session, $1.leases.type) }
    }

    // Owner: the operations of a request that change an entry another session leases, in ascending order; empty for none.
    func checkLeases(_ request: GesChangeRequest) -> [GesChangeIssue] {
        var leased: [GesChangeIssue] = []
        for lease in leases { leased += lease.leases.check(request, session: lease.session) }
        leased.sort { $0.operation < $1.operation }
        return leased
    }
}

// The leases of one type on one connection: the feed and the number of the other side's session, 0 while it has none.
final class GesNetworkLeaseSession {
    let feed: GesNetworkLeaseFeed
    var session: Int64

    // Whether the connection opens the session itself when it connects.
    let opens: Bool

    init(_ feed: GesNetworkLeaseFeed, _ session: Int64) {
        self.feed = feed
        self.session = session
        opens = session == 0
    }

    var leases: GesLeases { feed.leases }
}

// Connects leases with the connections of one owning side: it hears every lease that begins or ends and pushes it, and is the
// source of the lease store. A change that comes while a connection resolves or writes entries waits until that is done, since a
// connection builds one frame at a time. The connections and their end keep the feed, which the leases and the share do not
// retain, so that an end nobody closed leaves no listener behind.
final class GesNetworkLeaseFeed: GesHandleResolver {
    // Listens to the leases for a feed, without retaining it.
    private final class Relay: GesStoreListener {
        weak var feed: GesNetworkLeaseFeed?

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
            try feed?.heard(created, removed)
        }
    }

    let leases: GesLeases
    private weak var target: (any GesStoreListener)?
    private unowned let share: GesNetworkOwnerShare
    private let relay = Relay()
    private var waiting: [(created: [GesHandle], removed: [GesHandle])] = []

    // The entries whose end is being pushed late. Until the end of a lease is pushed, its entry answers missing: a lease that began
    // there since is a change of its own, which follows.
    private var ending: [GesHandle] = []
    private var flushing = false

    init(_ leases: GesLeases, _ target: any GesStoreListener, _ share: GesNetworkOwnerShare) {
        self.leases = leases
        self.target = target
        self.share = share
        relay.feed = self
        share.add(self)
        leases.attach(relay)
    }

    deinit { leases.detach(relay) }

    func stop() {
        leases.detach(relay)
        share.remove(self)
    }

    func rootChanged(_ typeName: String, _ removed: [GesHandle]) {
        if typeName == leases.type.root!.name { leases.removed(removed) }
    }

    private func heard(_ created: [GesHandle], _ removed: [GesHandle]) throws {
        if share.depth > 0 || flushing {
            waiting.append((created, removed))
        } else {
            try target?.storeChanged(leases.type.name, created: created, changed: [], removed: removed)
        }
    }

    // Pushes the changes that waited, in order.
    func flush() {
        if waiting.isEmpty || flushing { return }
        flushing = true
        defer {
            ending = []
            flushing = false
        }
        while !waiting.isEmpty {
            let change = waiting.removeFirst()
            ending = change.removed
            // A listener of the network never throws: a failing connection closes.
            try? target?.storeChanged(leases.type.name, created: change.created, changed: [], removed: change.removed)
        }
    }

    func resolve(_ call: GesHandleResolveCall) throws {
        if Self.names(ending, call.handle) || waiting.contains(where: { Self.names($0.removed, call.handle) }) { return try call.setMissing() }
        try leases.resolver.resolve(call)
    }

    private static func names(_ ended: [GesHandle], _ handle: GesHandle) -> Bool { ended.contains { GesHandle.keyEquals($0.id, handle.id) } }

    func handles(root: GesHandle?) throws -> [GesHandle]? { try leases.resolver.handles(root: root) }
}
