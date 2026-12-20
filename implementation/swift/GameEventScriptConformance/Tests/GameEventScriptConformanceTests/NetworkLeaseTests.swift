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

    // Random work of a client that comes and goes and of other sessions: what the client holds equals the leases whenever the
    // packets have settled.
    func testAClientsStoreFollowsTheLeases() throws {
        var (own, others) = (0, 0)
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
                switch pick / 8 % 10 {
                case 0, 1: try desk.pair.client.connection.changeRoute.send(step, key: nil, operations: request(id, step).operations, overwrite: pick % 8 > 3)
                case 2:
                    let release = try GesChangeOperation(verb: .remove, typeName: "WorkflowLease", entry: request(id, 1).operations[0].entry, field: nil)
                    try desk.pair.client.connection.changeRoute.send(step, key: nil, operations: [release], overwrite: false)
                case 3, 4: _ = try desk.leases.request(request(id, 1, overwrite: pick % 8 > 2), session: other)
                case 5: desk.leases.release(entry(id))
                case 6: try desk.end.storeListener.storeChanged("Workflow", created: [], changed: [], removed: [entry(id)])
                case 7: if desk.pair.client.connection.state == .connected { try desk.pair.dropTransport() }
                case 8: try desk.pair.advance(by: Int64(pick % 7) * 1_000_000)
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
                    XCTAssertEqual(holder != nil, try desk.holds(id), at)
                    if holder?.session == other { others += 1 } else if holder != nil { own += 1 }
                }
            }
            XCTAssertEqual(desk.policy.failures, 0)
        }
        XCTAssertGreaterThan(own, 1000)
        XCTAssertGreaterThan(others, 1000)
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
    var states: [GesHandle: GesValue] = [entry(1): state("one"), entry(2): state("two")]
    var onResolve: (() throws -> Void)?

    func resolve(_ call: GesHandleResolveCall) throws {
        try onResolve?()
        if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
    }

    func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }
}
