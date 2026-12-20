// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptRuntime
import XCTest

/// The parts of a host's leases the portable suite `runtime.host-leases` cannot reach: usage errors, callbacks that call back,
/// several hosts, lifetimes and allocations.
final class HostLeasesTests: XCTestCase {
    func testTheLeasesAreTheOnlySourceOfTheirType() throws {
        let (leases, _) = try create(GesVirtualClock())
        let builder = GameEventScriptHost.makeBuilder()
        try builder.withLeases(leases)
        XCTAssertThrowsError(try builder.withLeases(leases))
        XCTAssertThrowsError(try builder.withHandleStorage(leases.type))
        XCTAssertThrowsError(try builder.withChangeRoute(Route(), for: leases.type))
        XCTAssertThrowsError(try builder.withChangeValidator(Decisions(), for: "WorkflowLease"))
        XCTAssertThrowsError(try builder.withChangeParticipant(Decisions(), for: "WorkflowLease"))
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withChangeRoute(Route(), for: leases.type).withLeases(leases))
    }

    func testARequestNamesOneSessionPerLeaseType() throws {
        let type = try create(GesVirtualClock()).leases.type
        let request = remove(1)
        XCTAssertEqual(request.leaseSession(for: type), 0)
        let named = try request.withLeaseSession(3, for: type)
        let other = try named.withLeaseSession(4, for: type)
        XCTAssertEqual(request.leaseSession(for: type), 0)
        XCTAssertEqual(named.leaseSession(for: type), 3)
        XCTAssertEqual(other.leaseSession(for: type), 4)
        XCTAssertThrowsError(try request.withLeaseSession(-1, for: type))
        XCTAssertThrowsError(try request.withLeaseSession(1, for: type.root!))
    }

    // The policy and the listeners run inside the leases, which the host may be calling from its pump: calls back into the leases
    // work, pumping or resetting the host from there does not, and the host applies what they caused at its next boundary.
    func testCallbacksOfTheLeasesMayCallBackDuringAPump() throws {
        let clock = GesVirtualClock()
        let (leases, policy) = try create(clock)
        let host = try makeHost(leases, clock)
        let session = leases.openSession()
        for id in 1...3 { XCTAssertTrue(try leases.request(take(Int64(id)), session: session).accepted) }
        try pump(host)
        var rejected = 0
        policy.onRemoved = { [unowned leases, unowned host] id in
            if id == 1 { leases.release(entry(2)) }
            leases.advance()
            do { _ = try host.executeFrame(opcodeBudget: 100) } catch { rejected += 1 }
            do { try host.reset() } catch { rejected += 1 }
        }
        let answers = Answers()
        host.submitChangeRequest(try remove(1).withLeaseSession(session, for: leases.type), sink: answers)
        try pump(host)
        XCTAssertEqual(rejected, 4)
        XCTAssertEqual(answers.reasons, [.none])
        XCTAssertNil(leases.holder(of: entry(2)))
        XCTAssertNotNil(leases.holder(of: entry(3)))

        // The deadline of the last one passes while the host is idle, which it stays, and the next frame ends the lease.
        policy.trace.removeAll()
        try clock.advance(by: 10_000_000)
        XCTAssertTrue(host.isIdle)
        _ = try host.executeFrame(opcodeBudget: 1_000)
        XCTAssertEqual(policy.trace, ["-3"])
        XCTAssertEqual(rejected, 6)
        XCTAssertEqual(policy.failures, 0)
        XCTAssertTrue(host.isIdle)
    }

    func testSeveralHostsShareLeases() throws {
        let clock = GesVirtualClock()
        let (leases, policy) = try create(clock)
        let owner = try makeHost(leases, clock)
        let reader = try GameEventScriptHost.makeBuilder().withClock(clock).withLeases(leases).build()
        _ = try reader.start()
        XCTAssertTrue(try leases.request(take(1), session: leases.openSession()).accepted)
        XCTAssertFalse(owner.isIdle)
        XCTAssertFalse(reader.isIdle)
        try pump(owner)
        try pump(reader)
        XCTAssertTrue(owner.isIdle && reader.isIdle)
        // Leases are no storage of a host: it prints them only by name.
        XCTAssertEqual(try reader.printStores(), "")
        XCTAssertTrue(try reader.printStores(["WorkflowLease"]).hasPrefix(":Store(@WorkflowLease)\n1: "))

        // A host that does not own the root ends nothing with its reset; the owner does, unless it keeps its storage.
        try reader.reset()
        try owner.reset(keepStorage: true)
        XCTAssertNotNil(leases.holder(of: entry(1)))
        try owner.reset()
        XCTAssertNil(leases.holder(of: entry(1)))
        XCTAssertEqual(policy.trace, ["+1", "-1"])
        XCTAssertTrue(owner.isIdle)
    }

    func testTheLeasesKeepNoHostAlive() throws {
        let clock = GesVirtualClock()
        let (leases, policy) = try create(clock)
        weak var dropped: GameEventScriptHost?
        try autoreleasepool {
            let host = try makeHost(leases, clock)
            dropped = host
        }
        XCTAssertNil(dropped)
        XCTAssertTrue(try leases.request(take(1), session: leases.openSession()).accepted)
        XCTAssertEqual(policy.trace, ["+1"])
    }

    func testAPumpWithoutADueLeaseAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let clock = GesVirtualClock()
            let (leases, _) = try create(clock)
            let host = try makeHost(leases, clock)
            let counter = Counter()
            _ = try host.subscribe(GesMessageSignature(name: "Ping", parameters: []), handler: counter)
            let session = leases.openSession()
            for id in 0..<8 { _ = try leases.request(take(Int64(id)), session: session) }
            let message = try GameEventScriptMessage(name: "Ping", arguments: [])

            func round() throws {
                try host.receive(message)
                _ = try host.executeFrame(opcodeBudget: 1_000)
            }

            for _ in 0..<1000 { try round() }
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<1000 { try round() }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            XCTAssertEqual(sample.allocations, 0)
            XCTAssertEqual(counter.count, 2000)
        #endif
    }

    private func create(_ clock: GesVirtualClock) throws -> (leases: GesLeases, policy: Policy) {
        let set = try GesSchemaSet(
            parsing: """
                schema :Workflow as { name: :Text max 16 }
                schema :WorkflowLease as { holder: :Text max 8 }
                handle @Workflow of :Workflow with id :Number integer between 0 and 99
                handle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s
                """
        )
        let policy = Policy()
        let leases = try GesLeases(type: try set.handleType("WorkflowLease"), clock: clock, policy: policy)
        leases.attach(policy)
        return (leases, policy)
    }

    // A host with three stored workflows and the leases.
    private func makeHost(_ leases: GesLeases, _ clock: GesVirtualClock) throws -> GameEventScriptHost {
        let host = try GameEventScriptHost.makeBuilder().withClock(clock).withHandleStorage(leases.type.root!).withLeases(leases).build()
        _ = try host.start()
        XCTAssertTrue(try host.loadStores(":Store(@Workflow)\n1: [name: 'a']\n2: [name: 'b']\n3: [name: 'c']\n").isCommitted)
        return host
    }

    private func pump(_ host: GameEventScriptHost) throws {
        for _ in 0..<10 where !host.isIdle { _ = try host.executeFrame(opcodeBudget: 1_000) }
    }
}

// The arguments of these helpers are valid.
private func entry(_ id: Int64) -> GesHandle { try! GesHandle(typeName: "Workflow", id: .integer(id)) }

private func take(_ id: Int64) -> GesChangeRequest {
    let operation = try! GesChangeOperation(verb: .set, typeName: "WorkflowLease", entry: GesHandle(typeName: "WorkflowLease", keyedBy: entry(id)), path: nil)
    return try! GesChangeRequest(author: 1, transaction: 1, operations: [operation])
}

private func remove(_ id: Int64) -> GesChangeRequest {
    try! GesChangeRequest(author: 1, transaction: 1, operations: [GesChangeOperation(verb: .remove, typeName: "Workflow", entry: entry(id), path: nil)])
}

private final class Policy: GesLeasePolicy, GesStoreListener {
    var trace: [String] = []
    var onRemoved: ((Int64) -> Void)?
    private(set) var failures = 0

    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision { .grant(.record(typeName: "WorkflowLease", keys: ["holder"], values: [.text("ada")])) }

    func failed(_ error: any Error) { failures += 1 }

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) {
        trace += created.map { "+\($0.id.asInteger)" } + removed.map { "-\($0.id.asInteger)" }
        for entry in removed { onRemoved?(entry.id.asInteger) }
    }
}

private final class Answers: GesChangeAnswerSink {
    var reasons: [GesTransactionReason] = []

    func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { reasons.append(answer.reason) }
}

private final class Counter: GesNativeMessageHandler {
    private(set) var count = 0

    func handle(_ message: GameEventScriptMessage, context: GesContext) throws { count += 1 }
}

private final class Decisions: GesChangeValidator, GesChangeParticipant {
    func validate(_ typeName: String, request: GesChangeRequest) throws -> GesChangeDecision? { .accept }

    func decide(_ proposal: GesChangeProposal) throws -> GesChangeDecision? { .accept }
}

private final class Route: GesChangeRoute {
    func send(_ transactionId: Int64, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool) throws {}

    func compensate(_ transactionId: Int64, typeName: String) throws {}

    func subscribe(_ target: GesSubscriptionTarget) throws -> Bool { false }

    func unsubscribe(_ target: GesSubscriptionTarget) throws {}

    func subscribesStore(_ typeName: String, projection: String) throws -> Bool { false }
}
