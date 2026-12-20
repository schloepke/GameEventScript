// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptNetwork
@_spi(Network) import GameEventScriptRuntime
import XCTest

private let source = """
    schema :Workflow as { name: :Text max 16 }
    schema :WorkflowLease as { user: :Number integer between 0 and 99 }
    handle @Workflow of :Workflow with id :Number integer between 0 and 99
    handle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s
    wire schema :Tick as { v: :Number integer between 0 and 255 }

    network :Desk as {
      party user: :Number integer between 0 and 99
      server sends :Tick reliable
      server owns @Workflow accepting changes from client
      server owns @WorkflowLease accepting changes from client
    }
    """

/// Leases at the ends of a connection (specs/Network.md#leases) where the corpus cannot reach: callbacks that call back into the
/// connection, sessions that end once, changes that come while a connection resolves entries, usage errors, lifetimes and
/// allocations.
final class NetworkLeaseTests: XCTestCase {
    func testAPollWithLeasesAndNothingDueAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let desk = try Desk()
            try desk.take(1, 1)
            XCTAssertEqual(desk.client.answer, GesTransactionReason.none)
            XCTAssertEqual(desk.end.nextDeadline, desk.pair.now + 10_000_000)
            let handler: (GesNetworkEndEvent) throws -> Void = { _ in }
            for _ in 0..<100 { try desk.end.poll(handler) }
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<1000 {
                try desk.end.poll(handler)
                _ = desk.end.nextDeadline
            }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            XCTAssertEqual(sample.allocations, 0)
        #endif
    }

    func testThePolicyMayCallTheEnd() throws {
        // Each callback takes away what the grant needs, while the request that asked is being received.
        let callbacks: [((Desk) throws -> Void, GesTransactionReason)] = [
            ({ try $0.end.setParty(user(8), client: 0) }, .refused),
            ({ try $0.end.storeListener.storeChanged("Workflow", created: [], changed: [], removed: [entry(1)]) }, .refused),
            ({ $0.leases.close(try $0.end.leaseSession(client: 0, type: $0.lease)) }, .refused),
            ({ $0.leases.release(entry(2)) }, .none),
            ({ _ in throw GesApiError.invalidOperation("policy") }, .refused),
        ]
        for (callback, reason) in callbacks {
            let desk = try Desk()
            try desk.subscribe()
            try desk.take(2, 1)
            desk.policy.onDecide = { [unowned desk] in try callback(desk) }
            try desk.take(1, 2)
            XCTAssertEqual(desk.client.answer, reason)
            XCTAssertEqual(try desk.end.connection(client: 0).state, .connected)
            XCTAssertEqual(desk.leases.holder(of: entry(1)) != nil, reason == .none)
            XCTAssertEqual(try desk.holds(1), reason == .none)
        }
    }

    func testThePolicyAndAListenerMayCloseTheClient() throws {
        let desk = try Desk()
        desk.policy.onDecide = { [unowned desk] in try desk.end.close(client: 0, detail: "bye") }
        try desk.take(1, 1)
        XCTAssertEqual(desk.pair.client.connection.state, .closed)
        XCTAssertNil(desk.leases.holder(of: entry(1)))
        XCTAssertFalse(desk.leases.isOpen(1))
        XCTAssertEqual(desk.policy.failures, 0)

        let heard = try Desk()
        try heard.subscribe()
        let listener = Listener { [unowned heard] created, _ in if !created.isEmpty { try heard.end.close(client: 0, detail: "bye") } }
        heard.leases.attach(listener)
        try heard.take(1, 1)
        XCTAssertEqual(heard.pair.client.connection.state, .closed)
        XCTAssertNil(heard.leases.holder(of: entry(1)))
        XCTAssertEqual(heard.policy.failures, 0)
    }

    func testAChangeDuringAResolveIsPushedAfterIt() throws {
        let desk = try Desk()
        try desk.subscribe()
        _ = try desk.pair.client.connection.changeRoute.subscribe(.forStore("Workflow"))
        try desk.poll()
        try desk.take(1, 1)
        desk.client.events.removeAll()
        let other = desk.leases.openSession()
        desk.entries.onResolve = { [unowned desk] in
            desk.entries.onResolve = nil
            XCTAssertTrue(try desk.leases.request(request(1, 1, overwrite: true), session: other).accepted)
        }
        desk.entries.states[entry(1)] = state("next")
        try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [entry(1)], removed: [])
        try desk.poll()
        // The frame that was being built leaves first, then the removal and the equal lease of the other session.
        XCTAssertEqual(desk.client.events, [0, 1, 1])
        XCTAssertTrue(try desk.holds(1))
        XCTAssertEqual(desk.leases.holder(of: entry(1))?.session, other)
    }

    func testEachClientHasOneSessionUntilItLeaves() throws {
        let desk = try Desk()
        XCTAssertEqual(try desk.end.leaseSession(client: 0, type: desk.lease), 1)
        XCTAssertEqual(try desk.end.leaseSession(client: 0, type: desk.lease.root!), 0)
        try desk.take(1, 1)
        let server = try desk.end.connection(client: 0)
        desk.pair.client.close("bye")
        try desk.poll()
        XCTAssertEqual(server.leaseSession(desk.lease), 0)
        XCTAssertFalse(desk.leases.isOpen(1))
        XCTAssertNil(desk.leases.holder(of: entry(1)))

        // The session that came next is another one, and releasing the end closes what is open once.
        XCTAssertEqual(desk.leases.openSession(), 2)
        let next = try Desk()
        try next.take(1, 1)
        next.end.release()
        next.end.release()
        XCTAssertFalse(next.leases.isOpen(1))
        XCTAssertNil(next.leases.holder(of: entry(1)))
        XCTAssertThrowsError(try next.end.addLeases(next.leases))
    }

    func testAnEndNobodyReleasedLeavesNothingBehind() throws {
        let policy = Policy()
        var desk: Desk? = try Desk(policy: policy)
        weak var end = desk!.end
        let leases = desk!.leases
        try desk!.take(1, 1)
        desk = nil
        XCTAssertNil(end)
        // The leases live on without the end's listener.
        XCTAssertTrue(leases.release(entry(1)))
        XCTAssertEqual(policy.failures, 0)
        weak var gone: GesLeases?
        do {
            let other = try Desk()
            gone = other.leases
            try other.take(1, 1)
        }
        XCTAssertNil(gone)
    }

    func testAConnectionWithoutAnEndEnforcesLeases() throws {
        let set = try GesSchemaSet(parsing: source)
        let network = try set.network("Desk").bind()
        let (workflow, lease) = (try set.handleType("Workflow"), try set.handleType("WorkflowLease"))
        let policy = Policy()
        let leases = try GesLeases(type: lease, clock: GesVirtualClock(), policy: policy)
        let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: .inProcess())
        let client = try GesNetworkConnection.makeClient(network: network, token: [1], now: 0, options: .inProcess())
        try move(client, server)
        try server.accept()
        try move(server, client)
        XCTAssertThrowsError(try server.useLeases(leases, session: 1))
        XCTAssertThrowsError(try client.useLeases(leases, session: leases.openSession()))
        try server.useLeases(leases, session: 1)
        XCTAssertThrowsError(try server.useLeases(leases, session: 1))
        XCTAssertThrowsError(try server.own(lease, resolver: leases.resolver, party: 1))
        XCTAssertEqual(server.leaseSession(lease), 1)
        try server.own(workflow, resolver: Workflows(), party: 1)

        try client.changeRoute.send(1, key: nil, operations: request(1, 1).operations, overwrite: false)
        try move(client, server)
        XCTAssertEqual(leases.holder(of: entry(1))?.session, 1)
        try server.storeListener.storeChanged("Workflow", created: [], changed: [], removed: [entry(1)])
        XCTAssertNil(leases.holder(of: entry(1)))
        server.close("bye")
        XCTAssertFalse(leases.isOpen(1))

        // A connection that closed before closes the session it is given; one that refused its client opened none.
        let late = leases.openSession()
        let closed = try GesNetworkConnection.makeServer(network: network, now: 0, options: .inProcess())
        closed.close("bye")
        try closed.useLeases(leases, session: late)
        XCTAssertFalse(leases.isOpen(late))
    }

    func testAnEndTakesOnlyLeasesItCanEnforce() throws {
        let desk = try Desk()
        XCTAssertThrowsError(try desk.end.addLeases(desk.leases))
        XCTAssertThrowsError(try desk.end.connection(client: 0).own(desk.lease, resolver: desk.leases.resolver, party: 1))
        XCTAssertThrowsError(try desk.end.leaseSession(client: 7, type: desk.lease))

        let pair = try GesNetworkPair.synchronous(network: GesSchemaSet(parsing: source).network("Desk").bind(), token: [1])
        defer { pair.release() }
        try pair.server.connection(client: 0).own(desk.lease, resolver: desk.leases.resolver, party: 1)
        XCTAssertThrowsError(try pair.server.addLeases(desk.leases))
        XCTAssertEqual(pair.server.nextDeadline, .max)
    }

    func testOnlyTheEntryOfALeaseIsAskedFor() throws {
        let desk = try Desk()
        try desk.subscribe()
        try desk.take(1, 1)
        var asked = 0
        desk.entries.onResolve = { asked += 1 }
        try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [entry(2)], removed: [])
        XCTAssertEqual(asked, 0)
        try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [entry(1), entry(2)], removed: [])
        XCTAssertEqual(asked, 1)
        desk.client.events.removeAll()
        try desk.poll()
        XCTAssertEqual(desk.client.events, [])
    }

    func testAFailingSourceOfTheEntryClosesTheConnection() throws {
        let desk = try Desk()
        try desk.subscribe()
        desk.entries.onResolve = { throw GesApiError.invalidOperation("database") }
        XCTAssertTrue(try desk.leases.request(request(1, 1), session: desk.leases.openSession()).accepted)
        try desk.poll()
        XCTAssertEqual(desk.pair.client.connection.state, .closed)
        XCTAssertFalse(try desk.holds(1))
    }

    // Connections of one end that see the leases through the same feed but the entries through sources or parties of their own.
    func testEachConnectionSeesTheLeasesOfItsEntries() throws {
        let set = try GesSchemaSet(parsing: source)
        let network = try set.network("Desk").bind()
        let (workflow, lease) = (try set.handleType("Workflow"), try set.handleType("WorkflowLease"))
        let leases = try GesLeases(type: lease, clock: GesVirtualClock(), policy: Policy())
        let hiding = Workflows()
        hiding.hidden.insert(entry(1))
        let byParty = ByParty()
        let sources: [(any GesHandleResolver, Int)] = [(Workflows(), 1), (hiding, 1), (byParty, 1), (byParty, 2)]
        var pairs: [(server: GesNetworkConnection, client: GesNetworkConnection)] = []
        for (entries, party) in sources {
            let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: .inProcess())
            let client = try GesNetworkConnection.makeClient(network: network, token: [1], now: 0, options: .inProcess())
            try move(client, server)
            try server.accept()
            try server.useLeases(leases, session: leases.openSession())
            try server.own(workflow, resolver: entries, party: party)
            try move(server, client)
            _ = try client.changeRoute.subscribe(.forStore("WorkflowLease"))
            try move(client, server)
            try move(server, client)
            pairs.append((server, client))
        }
        XCTAssertTrue(try leases.request(request(1, 1), session: leases.openSession()).accepted)
        for pair in pairs { try move(pair.server, pair.client) }
        XCTAssertEqual(try pairs.map { try $0.client.store(lease)["1"] != nil }, [true, false, false, true])
    }

    // A handler of a view calls views, the connection and the end as it likes; nobody hears a change twice.
    func testAChangeOfAViewMayCallBack() throws {
        let desk = try Desk()
        try desk.subscribe()
        let connection = desk.pair.client.connection
        let first = try GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry(1))
        let second = try GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry(1))
        let other = try GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry(2))
        var late: GesLeaseView?
        var heard: [String] = []
        first.onChange = { [unowned first] in
            heard.append("first \(first.state)")
            if first.state != .mine { return }
            second.detach()
            XCTAssertTrue(try! other.acquire())
            let view = try! GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry(1))
            XCTAssertEqual(view.state, .mine)
            view.onChange = { [unowned view] in heard.append("late \(view.state)") }
            late = view
        }
        second.onChange = { heard.append("second") }
        other.onChange = { [unowned other] in
            heard.append("other \(other.state)")
            if other.state == .mine { connection.close("bye") }
        }
        XCTAssertTrue(try first.acquire())
        try desk.poll()
        XCTAssertEqual(heard, ["first mine", "other mine", "first unknown", "late unknown", "other unknown"])
        XCTAssertEqual(first.lostReason, .session)
        XCTAssertEqual(second.lostReason, .session)
        XCTAssertNotNil(late)
    }

    func testAConnectionDoesNotKeepItsViews() throws {
        let desk = try Desk()
        try desk.subscribe()
        var view: GesLeaseView? = try GesLeaseView(connection: desk.pair.client.connection, leaseType: desk.lease, entry: entry(1))
        weak var gone = view
        XCTAssertTrue(try view!.acquire())
        view = nil
        XCTAssertNil(gone)
        try desk.poll()
        // The lease of the session outlives the view, and the next view of the entry shows it.
        XCTAssertNotNil(desk.leases.holder(of: entry(1)))
        let next = try GesLeaseView(connection: desk.pair.client.connection, leaseType: desk.lease, entry: entry(1))
        XCTAssertEqual(next.state, .mine)
    }

    func testAPollWithViewsAndNoEventAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let desk = try Desk()
            try desk.subscribe()
            let connection = desk.pair.client.connection
            let first = try GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry(1))
            let second = try GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry(2))
            try first.acquire(idleMicroseconds: 60_000_000)
            try desk.poll()
            XCTAssertEqual(first.state, .mine)
            let handler: (GesNetworkEndEvent) throws -> Void = { _ in }
            for _ in 0..<100 { try desk.pair.client.poll(handler) }
            XCTAssertTrue(ges_allocation_begin())
            var sent = false
            for _ in 0..<1000 {
                try desk.pair.client.poll(handler)
                sent = first.acted() || second.release() || sent
            }
            let sample = ges_allocation_end()
            XCTAssertFalse(sent)
            XCTAssertTrue(sample.valid)
            XCTAssertEqual(sample.allocations, 0)
        #endif
    }

    // Random work of two views of two entries on a client that comes and goes and of other sessions: whenever the packets have
    // settled, a view shows its lease exactly while the client's session holds it.
    func testAViewFollowsTheLease() throws {
        var states: [GesLeaseViewState: Int] = [:]
        var lost: [GesLeaseLostReason: Int] = [:]
        for seed: UInt64 in 1...40 {
            var options = GesNetworkOptions.inProcess()
            options.resumeWindowMicroseconds = 8_000_000
            let policy = try GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 100, maxDelayMicroseconds: 1000, jitterPercent: 0, resume: seed % 3 != 0)
            let desk = try Desk(options: options, reconnect: policy)
            desk.resumes = true
            try desk.subscribe()
            let connection = desk.pair.client.connection
            let views = try (1...2).map { try GesLeaseView(connection: connection, leaseType: desk.lease, entry: entry($0)) }
            let other = desk.leases.openSession()
            var state = seed
            for step in 1...150 {
                state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
                let pick = Int(truncatingIfNeeded: (state >> 33) & 0x7FFF_FFFF)
                let id = Int64(pick % 2 + 1)
                let view = views[pick % 2]
                switch pick / 8 % 11 {
                case 0, 1, 2: if pick % 8 > 3 { try view.takeOver(idleMicroseconds: pick % 3 == 0 ? 6_000_000 : nil) } else { try view.acquire() }
                case 3: view.release()
                case 4: view.acted()
                case 5: _ = try desk.leases.request(request(id, 1, overwrite: pick % 8 > 2), session: other)
                case 6: desk.leases.release(entry(id))
                case 7: try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [], removed: [entry(id)])
                case 8: if connection.state == .connected { try desk.pair.dropTransport() }
                case 9: try desk.pair.advance(by: Int64(pick % 7) * 1_000_000)
                default: if let connected = desk.connected { try desk.end.setParty(user(Int64(pick % 5)), client: connected) }
                }
                if pick % 3 == 0 { continue }
                for _ in 0..<6 {
                    try desk.poll()
                    try desk.pair.advance(by: 1000)
                }
                try desk.poll()
                let at = "Seed \(seed), step \(step)."
                XCTAssertEqual(connection.state, .connected, at)
                let session = try desk.end.leaseSession(client: desk.connected!, type: desk.lease)
                for id: Int64 in 1...2 {
                    let holder = desk.leases.holder(of: entry(id))
                    let shown = views[Int(id) - 1]
                    XCTAssertEqual(shown.state, holder == nil ? .free : holder!.session == session ? .mine : .other, at)
                    XCTAssertEqual(shown.holder.isNothing, holder == nil, at)
                    XCTAssertFalse(shown.state == .mine && shown.lostReason != nil, at)
                    states[shown.state, default: 0] += 1
                    if let reason = shown.lostReason { lost[reason, default: 0] += 1 }
                }
            }
        }
        for state in [GesLeaseViewState.mine, .other, .free] { XCTAssertGreaterThan(states[state] ?? 0, 600, "\(state)") }
        for reason in [GesLeaseLostReason.takenOver, .ended, .session] { XCTAssertGreaterThan(lost[reason] ?? 0, 100, "\(reason)") }
    }

    // Random work of a client that comes and goes and of other sessions: what the client holds equals the leases whenever the
    // packets have settled.
    func testAClientsStoreFollowsTheLeases() throws {
        var (own, others, hidden) = (0, 0, 0)
        for seed: UInt64 in 1...40 {
            var options = GesNetworkOptions.inProcess()
            options.resumeWindowMicroseconds = 8_000_000
            let policy = try GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 100, maxDelayMicroseconds: 1000, jitterPercent: 0, resume: seed % 3 != 0)
            let desk = try Desk(options: options, reconnect: policy)
            desk.resumes = true
            try desk.subscribe()
            let other = desk.leases.openSession()
            var state = seed
            for step: Int64 in 1...150 {
                state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
                let pick = Int(truncatingIfNeeded: (state >> 33) & 0x7FFF_FFFF)
                let id = Int64(pick % 2 + 1)
                switch pick / 8 % 11 {
                case 0, 1: try desk.pair.client.connection.changeRoute.send(step, key: nil, operations: request(id, step).operations, overwrite: pick % 8 > 3)
                case 2:
                    let release = try GesChangeOperation(verb: .remove, typeName: "WorkflowLease", entry: request(id, 1).operations[0].entry, field: nil)
                    try desk.pair.client.connection.changeRoute.send(step, key: nil, operations: [release], overwrite: false)
                case 3, 4: _ = try desk.leases.request(request(id, 1, overwrite: pick % 8 > 2), session: other)
                case 5: desk.leases.release(entry(id))
                case 6: try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [], removed: [entry(id)])
                case 7: if desk.pair.client.connection.state == .connected { try desk.pair.dropTransport() }
                case 8: try desk.pair.advance(by: Int64(pick % 7) * 1_000_000)
                case 9:
                    if desk.entries.hidden.remove(entry(id)) == nil { desk.entries.hidden.insert(entry(id)) }
                    try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [entry(id)], removed: [])
                default: if let connected = desk.connected { try desk.end.setParty(user(Int64(pick % 5)), client: connected) }
                }
                if pick % 3 == 0 { continue }
                for _ in 0..<6 {
                    try desk.poll()
                    try desk.pair.advance(by: 1000)
                }
                try desk.poll()
                let at = "Seed \(seed), step \(step)."
                XCTAssertEqual(desk.pair.client.connection.state, .connected, at)
                for id: Int64 in 1...2 {
                    let holder = desk.leases.holder(of: entry(id))
                    let shown = !desk.entries.hidden.contains(entry(id))
                    XCTAssertEqual(holder != nil && shown, try desk.holds(id), at)
                    if holder != nil && !shown { hidden += 1 }
                    if holder?.session == other { others += 1 } else if holder != nil { own += 1 }
                }
            }
            XCTAssertEqual(desk.policy.failures, 0)
        }
        XCTAssertGreaterThan(own, 1000)
        XCTAssertGreaterThan(others, 1000)
        XCTAssertGreaterThan(hidden, 300)
    }

    // The end and the owner's host enforce the same leases, registered at either first: the host checks the requests the end passed
    // on with the session the connection names, and every change of a lease reaches the client once.
    func testAnEndAndTheOwnersHostShareLeases() throws {
        for hostFirst in [true, false] {
            let set = try GesSchemaSet(parsing: source)
            let (workflow, lease) = (try set.handleType("Workflow"), try set.handleType("WorkflowLease"))
            let pair = try GesNetworkPair.synchronous(network: set.network("Desk").bind(), token: [1], options: .inProcess())
            let leases = try GesLeases(type: lease, clock: pair.server.clock, policy: Policy())
            let rows = Rows()

            func makeHost() throws -> GameEventScriptHost {
                let host = try GameEventScriptHost.makeBuilder().withClock(pair.server.clock).withHandleSource(rows, for: workflow).withLeases(leases)
                    .withStoreListener(pair.server.storeListener, for: "Workflow").build()
                _ = try host.start()
                return host
            }

            var made = hostFirst ? try makeHost() : nil
            try pair.server.addLeases(leases)
            if made == nil { made = try makeHost() }
            let host = made!
            var answer: GesTransactionReason?
            var updates = 0
            var received: GesChangeRequest?
            var onRequest: (() throws -> Void)?

            func poll() throws {
                for _ in 0..<3 {
                    try pair.client.poll { event in
                        if event.kind == .changeAnswered { answer = event.reason }
                        if event.kind == .storeUpdated { updates += 1 }
                    }
                    var pending: GesChangeRequest?
                    try pair.server.poll { event in
                        if event.kind == .clientConnected { try pair.server.connection(client: event.client).own(workflow, resolver: rows, party: 1, host: host) }
                        if event.kind == .changeRequested { pending = event.changeRequest }
                    }
                    if let pending {
                        try onRequest?()
                        received = pending
                        host.submitChangeRequest(pending, sink: try pair.server.connection(client: 0).changeAnswers)
                    }
                    while !host.isIdle { _ = try host.executeFrame(opcodeBudget: 1_000) }
                }
            }

            func send(_ transaction: Int64, _ verb: GesChangeVerb, _ id: Int64, _ field: String? = nil, _ operand: GesValue = .nothing) throws {
                let operation = try GesChangeOperation(verb: verb, typeName: "Workflow", entry: entry(id), field: field, operand: operand)
                try pair.client.connection.changeRoute.send(transaction, key: nil, operations: [operation], overwrite: false)
                try poll()
            }

            try poll()
            _ = try pair.client.connection.changeRoute.subscribe(.forStore("WorkflowLease"))
            try poll()
            try pair.client.connection.changeRoute.send(1, key: nil, operations: request(1, 1).operations, overwrite: false)
            try poll()
            XCTAssertEqual(answer, GesTransactionReason.none)
            XCTAssertEqual(updates, 1)

            // The holder's request passes both checks, since the connection names its session.
            try send(2, .set, 1, "name", .text("next"))
            XCTAssertEqual(answer, GesTransactionReason.none)
            XCTAssertEqual(received?.leaseSession(for: lease), try pair.server.leaseSession(client: 0, type: lease))

            // One that passed the end while the entry was free meets the lease of another session at the host.
            onRequest = { XCTAssertTrue(try leases.request(request(2, 9), session: leases.openSession()).accepted) }
            try send(3, .set, 2, "name", .text("next"))
            onRequest = nil
            XCTAssertEqual(answer, .leased)
            XCTAssertEqual(updates, 2)

            // The host's own commit removes a leased entry, which ends its lease for the client and the host once.
            try send(4, .remove, 1)
            XCTAssertEqual(answer, GesTransactionReason.none)
            XCTAssertNil(leases.holder(of: entry(1)))
            XCTAssertEqual(updates, 3)
            XCTAssertNil(try pair.client.connection.store(lease)["1"])
            XCTAssertNotNil(try pair.client.connection.store(lease)["2"])
        }
    }
}

private func entry(_ id: Int64) -> GesHandle { try! GesHandle(typeName: "Workflow", id: .integer(id)) }

private func state(_ name: String) -> GesValue { .record(typeName: "Workflow", keys: ["name"], values: [.text(name)]) }

private func user(_ id: Int64) -> GesValue { .map(keys: ["user"], values: [.integer(id)]) }

private func request(_ id: Int64, _ transaction: Int64, overwrite: Bool = false) throws -> GesChangeRequest {
    let operation = try GesChangeOperation(verb: .set, typeName: "WorkflowLease", entry: GesHandle(typeName: "WorkflowLease", id: .integer(id)), field: nil)
    return try GesChangeRequest(author: 1, transaction: transaction, operations: [operation], overwrite: overwrite)
}

private func move(_ from: GesNetworkConnection, _ to: GesNetworkConnection) throws {
    var buffer = [UInt8](repeating: 0, count: 65536)
    while true {
        let count = try buffer.withUnsafeMutableBytes { try from.transmit(into: $0) }
        if count == 0 { return }
        try buffer.withUnsafeBytes { try to.receive(UnsafeRawBufferPointer(rebasing: $0[0..<count]), now: 0) }
    }
}

// A server end with workflows, their leases and one connected client.
private final class Desk {
    final class Client {
        var events: [Int] = []
        var answer: GesTransactionReason?
    }

    let pair: GesNetworkPair
    let workflow: GesHandleType
    let lease: GesHandleType
    let leases: GesLeases
    let policy: Policy
    let entries = Workflows()
    let client = Client()
    // Whether the end resumes a client whose hello names a previous one, and the client that connected last.
    var resumes = false
    var connected: Int?

    var end: GesNetworkServerEnd { pair.server }

    init(options: GesNetworkOptions? = nil, reconnect: GesNetworkReconnect? = nil, policy: Policy = Policy()) throws {
        let set = try GesSchemaSet(parsing: source)
        self.policy = policy
        workflow = try set.handleType("Workflow")
        lease = try set.handleType("WorkflowLease")
        pair = try .synchronous(network: set.network("Desk").bind(), token: [1], options: options ?? .inProcess(), reconnect: reconnect)
        leases = try GesLeases(type: lease, clock: pair.server.clock, policy: policy)
        try pair.server.addLeases(leases)
        try poll()
    }

    func subscribe() throws {
        _ = try pair.client.connection.changeRoute.subscribe(.forStore("WorkflowLease"))
        try poll()
    }

    func take(_ id: Int64, _ transaction: Int64) throws {
        try pair.client.connection.changeRoute.send(transaction, key: nil, operations: request(id, transaction).operations, overwrite: false)
        try poll()
    }

    func holds(_ id: Int64) throws -> Bool { try pair.client.connection.store(lease)[String(id)] != nil }

    func poll() throws {
        for _ in 0..<3 {
            try pair.client.poll { event in
                if event.kind == .changeAnswered { client.answer = event.reason }
                if event.kind == .storeUpdated { client.events.append(event.route) }
            }
            try pair.server.poll { event in
                switch event.kind {
                case .connecting where resumes && event.previous >= 0: try end.resume(client: event.client, previous: event.previous)
                case .clientConnected:
                    connected = event.client
                    try end.connection(client: event.client).own(workflow, resolver: entries, party: 1)
                case .clientDisconnected where connected == event.client: connected = nil
                default: break
                }
            }
        }
    }
}

private final class Policy: GesLeasePolicy {
    var onDecide: (() throws -> Void)?
    private(set) var failures = 0

    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision {
        try onDecide?()
        return .grant(.record(typeName: "WorkflowLease", keys: ["user"], values: [.integer(7)]))
    }

    func failed(_ error: any Error) { failures += 1 }
}

private final class Listener: GesStoreListener {
    private let heard: ([GesHandle], [GesHandle]) throws -> Void

    init(_ heard: @escaping ([GesHandle], [GesHandle]) throws -> Void) { self.heard = heard }

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws { try heard(created, removed) }
}

private final class Workflows: GesHandleResolver {
    var hidden: Set<GesHandle> = []
    var states: [GesHandle: GesValue] = [entry(1): state("one"), entry(2): state("two")]
    var onResolve: (() throws -> Void)?

    func resolve(_ call: GesHandleResolveCall) throws {
        try onResolve?()
        if hidden.contains(call.handle) { try call.setNotVisible() } else if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
    }

    func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }
}

// The workflows as a writable source of the owner's host.
private final class Rows: GesHandleSource {
    private var states: [GesHandle: GesValue] = [entry(1): state("one"), entry(2): state("two")]

    var authority: GesHandleAuthority { .authoritative }

    func resolve(_ call: GesHandleResolveCall) throws { if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() } }

    func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }

    func commit(_ changes: [GesHandleChange]) throws { for change in changes { states[change.handle] = change.kind == .removed ? nil : change.state } }
}

// Shows its entries to party 2 only.
private final class ByParty: GesHandleResolver {
    func resolve(_ call: GesHandleResolveCall) throws {
        if call.party == 2 { try call.setState(state("flow")) } else { try call.setNotVisible() }
    }

    func handles(root: GesHandle?) throws -> [GesHandle]? { [entry(1)] }
}
