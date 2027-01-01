// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

/// The parts of the leases the portable suite `api.leases` cannot reach: callbacks that call back, clocks near their end,
/// allocations and long random runs against a model.
final class LeasesTests: XCTestCase {
    private static let source = """
        schema :Workflow as { name: :Text max 16 }
        schema :WorkflowLease as { holder: :Text max 8 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 99
        handle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s
        """

    private static func type() throws -> GesHandleType { try GesSchemaSet(parsing: source).handleType("WorkflowLease") }

    func testOnlyALeaseTypeHasLeasesAndOnlyOpenSessionsAsk() throws {
        let (leases, clock, policy) = try create()
        XCTAssertEqual(leases.type.root?.leaseTypeName, "WorkflowLease")
        XCTAssertNil(leases.type.leaseTypeName)
        XCTAssertThrowsError(try GesLeases(type: leases.type.root!, clock: clock, policy: policy))
        XCTAssertThrowsError(try GesLeases(type: leases.type, clock: clock, policy: policy, maxPerSession: 0))
        XCTAssertThrowsError(try leases.request(set(1), session: 1))
        let session = leases.openSession()
        XCTAssertThrowsError(try leases.request(change(.remove, "Workflow", entry(1)), session: session))
        leases.close(session)
        XCTAssertThrowsError(try leases.request(set(1), session: session))
        XCTAssertEqual(policy.trace, [])
    }

    func testThePolicyReceivesThePartyValuesAndReadersTheRecord() throws {
        let (leases, _, policy) = try create()
        let session = leases.openSession()
        XCTAssertTrue(try leases.request(set(1), session: session, partyValues: .map(keys: ["user"], values: [.text("ada")])).accepted)
        XCTAssertEqual(policy.last?.partyValues.description, "[user: \"ada\"]")
        XCTAssertTrue(try leases.request(set(2), session: session).accepted)
        XCTAssertEqual(policy.last?.partyValues, .map(keys: [], values: []))

        let call = GesHandleResolveCall(handle: lease(1), handleType: leases.type)
        try leases.resolver.resolve(call)
        XCTAssertEqual(call.answer, .state)
        XCTAssertEqual(try leases.resolver.handles(root: nil), [lease(1), lease(2)])
        XCTAssertEqual(try leases.resolver.handles(root: entry(2)), [lease(2)])
        XCTAssertEqual(try leases.resolver.handles(root: entry(3)), [])
        let missing = GesHandleResolveCall(handle: lease(3), handleType: leases.type)
        try leases.resolver.resolve(missing)
        XCTAssertEqual(missing.answer, .missing)
    }

    func testARequestOfThePolicyIsAnErrorThatRefusesTheLease() throws {
        let (leases, _, policy) = try create()
        let session = leases.openSession()
        policy.onDecide = { [unowned leases] in _ = try leases.request(set(2), session: session) }
        XCTAssertEqual(try leases.request(set(1), session: session).reason, .refused)
        XCTAssertEqual(policy.failures.count, 1)
        guard case .invalidOperation? = policy.failures.first as? GesApiError else { return XCTFail("The failure is no invalid operation.") }
        XCTAssertNil(leases.holder(of: entry(1)))
        policy.onDecide = nil
        XCTAssertTrue(try leases.request(set(1), session: session).accepted)
    }

    func testThePolicyMayEndLeasesAndCallOffItsOwnGrant() throws {
        let (leases, clock, policy) = try create()
        let (first, second) = (leases.openSession(), leases.openSession())
        _ = try leases.request(set(1), session: first)

        // It ends the lease in the way itself: one removed and one created change.
        policy.onDecide = { [unowned leases] in XCTAssertTrue(leases.release(entry(1))) }
        XCTAssertTrue(try leases.request(set(1, overwrite: true), session: second).accepted)
        XCTAssertEqual(policy.trace, ["+1", "-1", "+1"])
        XCTAssertEqual(leases.holder(of: entry(1))?.session, second)

        // Whatever ends the right to the lease refuses it, and the old holder keeps its own.
        let callOffs: [(GesLeases) -> Void] = [{ $0.removed([entry(2)]) }, { $0.releaseSession(first) }, { $0.suspend(first) }]
        for callOff in callOffs {
            policy.onDecide = { [unowned leases] in callOff(leases) }
            XCTAssertEqual(try leases.request(set(2), session: first).reason, .refused)
            leases.resume(first)
            XCTAssertNil(leases.holder(of: entry(2)))
        }

        policy.onDecide = { [unowned leases] in leases.close(first) }
        XCTAssertEqual(try leases.request(set(1, overwrite: true), session: first).reason, .refused)
        XCTAssertEqual(leases.holder(of: entry(1))?.session, second)

        // Time that passes in the policy ends the old lease and counts for nobody else.
        let third = leases.openSession()
        policy.onDecide = { try clock.advance(by: 20_000_000) }
        XCTAssertTrue(try leases.request(set(1, overwrite: true), session: third).accepted)
        XCTAssertEqual(leases.nextDeadline, 30_000_000)
        XCTAssertEqual(policy.failures.count, 0)
    }

    func testAListenerThatCallsBackIsHeardByEverybodyInOrder() throws {
        let (leases, _, policy) = try create()
        let session = leases.openSession()
        let later = Recorder()
        let ending = Recorder()
        ending.onChange = { [unowned leases] created in if created { leases.release(entry(1)) } }
        leases.attach(ending)
        leases.attach(later)
        leases.attach(later)

        // The lease began and ended before the answer.
        XCTAssertEqual(try leases.request(set(1), session: session).reason, .refused)
        XCTAssertEqual(later.trace, ["+1", "-1"])
        XCTAssertEqual(ending.trace, ["+1", "-1"])

        // A request of a listener is an error, which the others do not notice.
        ending.onChange = { [unowned leases] _ in _ = try leases.request(set(2), session: session) }
        XCTAssertTrue(try leases.request(set(1), session: session).accepted)
        guard policy.failures.count == 1, case .invalidOperation? = policy.failures.first as? GesApiError else { return XCTFail("The failure is no invalid operation.") }
        XCTAssertEqual(later.trace, ["+1", "-1", "+1"])

        // One that is detached during a change hears nothing more of it.
        ending.onChange = { [unowned leases] _ in leases.detach(later) }
        XCTAssertTrue(leases.release(entry(1)))
        XCTAssertEqual(later.trace.count, 3)
        XCTAssertEqual(ending.trace.count, 4)
    }

    func testAListenerOfTheEndedLeaseMayCallOffTheNextOne() throws {
        let (leases, _, policy) = try create()
        let (first, second) = (leases.openSession(), leases.openSession())
        _ = try leases.request(set(1), session: first)
        let listener = Recorder()
        listener.onChange = { [unowned leases] created in if !created { leases.close(second) } }
        leases.attach(listener)
        XCTAssertEqual(try leases.request(set(1, overwrite: true), session: second).reason, .refused)
        XCTAssertNil(leases.holder(of: entry(1)))
        XCTAssertEqual(policy.trace, ["+1", "-1"])
        XCTAssertEqual(leases.nextDeadline, .max)
    }

    func testAConditionEndsTheLeasesItNamesOrNone() throws {
        let (leases, _, policy) = try create()
        let (first, second) = (leases.openSession(), leases.openSession())
        _ = try leases.request(set(1), session: first)
        _ = try leases.request(set(2), session: second)
        _ = try leases.request(set(3), session: first)
        XCTAssertThrowsError(try leases.release { if $0.entry.id.asInteger == 3 { throw Failure() } else { return true } })
        XCTAssertEqual(try leases.resolver.handles(root: nil)?.count, 3)
        XCTAssertEqual(leases.release { $0.session == first }, 2)
        XCTAssertEqual(leases.holder(of: entry(2))?.session, second)
        XCTAssertEqual(policy.trace.last, "-1-3")
    }

    func testDeadlinesNeverOverflow() throws {
        let (leases, clock, _) = try create()
        try clock.advance(by: .max - 1_000_000)
        let session = leases.openSession()
        XCTAssertTrue(try leases.request(set(1), session: session).accepted)
        XCTAssertEqual(leases.nextDeadline, .max)
        leases.suspend(session)
        try clock.advance(by: 999_999)
        XCTAssertEqual(leases.holder(of: entry(1))?.session, session)
        try clock.advance(by: 1)
        XCTAssertNil(leases.holder(of: entry(1)))
    }

    /// The resolver keeps the leases alive, which hold neither it nor themselves.
    func testTheLeasesAreReleased() throws {
        weak var released: GesLeases?
        var resolver: (any GesHandleResolver)?
        try autoreleasepool {
            let (leases, _, _) = try create()
            _ = try leases.request(set(1), session: leases.openSession())
            released = leases
            resolver = leases.resolver
        }
        XCTAssertEqual(try resolver?.handles(root: nil)?.count, 1)
        resolver = nil
        XCTAssertNil(released)
    }

    func testQuestionsWithoutADueLeaseAllocateNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let (leases, _, _) = try create()
            let session = leases.openSession()
            for id in 0..<8 { _ = try leases.request(set(Int64(id)), session: session) }
            let held = entry(3)
            let request = change(.remove, "Workflow", held)

            func round() -> Bool {
                leases.advance()
                return leases.check(request, session: session).isEmpty && leases.mayChange(held, session: session) && !leases.mayChange(held, session: 0)
            }

            XCTAssertTrue(round())
            XCTAssertTrue(ges_allocation_begin())
            var passed = true
            for _ in 0..<1000 where !round() { passed = false }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            XCTAssertTrue(passed)
            XCTAssertEqual(sample.allocations, 0)
        #endif
    }

    func testRandomRunsFollowTheModel() throws {
        for seed in 1...40 { try Model(UInt64(seed), try Self.type()).run(600) }
    }

    private func create() throws -> (leases: GesLeases, clock: GesVirtualClock, policy: Policy) {
        let clock = GesVirtualClock()
        let policy = Policy()
        let leases = try GesLeases(type: try Self.type(), clock: clock, policy: policy)
        leases.attach(policy)
        return (leases, clock, policy)
    }
}

private struct Failure: Error {}

// The arguments of these helpers are valid.
private func entry(_ id: Int64) -> GesHandle { try! GesHandle(typeName: "Workflow", id: .integer(id)) }

private func lease(_ id: Int64) -> GesHandle { try! GesHandle(typeName: "WorkflowLease", keyedBy: entry(id)) }

private func record(_ holder: String) -> GesValue { .record(typeName: "WorkflowLease", keys: ["holder"], values: [.text(holder)]) }

private func change(_ verb: GesChangeVerb, _ typeName: String, _ entry: GesHandle, _ operand: GesValue = .nothing, overwrite: Bool = false) -> GesChangeRequest {
    let operation = try! GesChangeOperation(verb: verb, typeName: typeName, entry: entry, path: nil, operand: operand)
    return try! GesChangeRequest(author: 1, transaction: 1, operations: [operation], overwrite: overwrite)
}

private func set(_ id: Int64, _ operand: GesValue = .nothing, overwrite: Bool = false) -> GesChangeRequest {
    change(.set, "WorkflowLease", lease(id), operand, overwrite: overwrite)
}

private class Recorder: GesStoreListener {
    var trace: [String] = []
    var onChange: ((Bool) throws -> Void)?

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
        XCTAssertEqual(changed.count, 0)
        XCTAssertNotEqual(created.isEmpty, removed.isEmpty)
        trace.append((created.map { "+\($0.id.asInteger)" } + removed.map { "-\($0.id.asInteger)" }).joined())
        try onChange?(!created.isEmpty)
    }
}

private final class Policy: Recorder, GesLeasePolicy {
    var onDecide: (() throws -> Void)?
    var last: GesLeaseRequest?
    var failures: [any Error] = []

    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision {
        last = request
        try onDecide?()
        return .grant(record("ada"))
    }

    func failed(_ error: any Error) { failures.append(error) }
}

// Random calls against the rules written down directly: a lease is a session, two times and the moment of the last action.
private final class Model: GesLeasePolicy, GesStoreListener {
    private struct Held {
        let session: Int64
        var idle: Int64
        let grace: Int64
        var actedAt: Int64
    }

    // A session of the model, with the moment it was suspended.
    private struct Session { var suspendedAt: Int64? }

    private static let limit = 3
    private static let entries: Int64 = 6
    private let seed: UInt64
    private let clock = GesVirtualClock()
    private var leases: GesLeases!
    private var sessions: [Int64: Session] = [:]
    private var held: [Int64: Held] = [:]

    // What a reader of the store that only hears the changes holds.
    private var reader: Set<Int64> = []
    private var state: UInt64
    private var last: Int64 = 0
    private var granted: Held?
    private var answer = GesTransactionReason.none

    init(_ seed: UInt64, _ type: GesHandleType) throws {
        self.seed = seed
        state = seed
        leases = try GesLeases(type: type, clock: clock, policy: self, maxPerSession: Self.limit)
        leases.attach(self)
    }

    func run(_ steps: Int) throws {
        for number in 0..<steps {
            try step()
            compare("seed \(seed) step \(number)")
        }
        leases = nil
    }

    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision {
        XCTAssertEqual(held[request.entry.id.asInteger]?.session, request.holder?.session)
        XCTAssertNotEqual(request.session, request.holder?.session)
        answer = .refused
        switch next(8) {
        case 0:
            answer = .leased
            return .leased
        case 1: return try .refuse()
        case 2: throw Failure()
        case 3: return .grant(.integer(1))
        default:
            let idle = next(15_000_000) + 1
            let grace = next(8_000_000)
            answer = .none
            granted = Held(session: request.session, idle: min(idle, request.idleMicroseconds), grace: min(grace, 5_000_000), actedAt: clock.elapsedMicroseconds)
            return .grant(record(String(request.session)), idleMicroseconds: idle, graceMicroseconds: grace)
        }
    }

    func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
        XCTAssertEqual(changed.count, 0)
        for entry in removed { XCTAssertNotNil(reader.remove(entry.id.asInteger)) }
        for entry in created { XCTAssertTrue(reader.insert(entry.id.asInteger).inserted) }
    }

    private func step() throws {
        let session = next(last + 2)
        let id = next(Self.entries)
        switch next(16) {
        case 0:
            last += 1
            XCTAssertEqual(leases.openSession(), last)
            sessions[last] = Session()
        case 1:
            leases.suspend(session)
            expire()
            if let found = sessions[session], found.suspendedAt == nil { sessions[session]!.suspendedAt = clock.elapsedMicroseconds }
        case 2, 3:
            leases.resume(session)
            expire()
            if sessions[session] != nil { sessions[session] = Session() }
        case 4:
            if next(4) != 0 { break }
            leases.close(session)
            expire()
            sessions[session] = nil
            drop { $1.session == session }
        case 5:
            expire()
            XCTAssertEqual(held.removeValue(forKey: id) != nil, leases.release(entry(id)))
        case 6:
            expire()
            XCTAssertEqual(drop { $1.session == session }, leases.releaseSession(session))
        case 7:
            let other = (id + 1) % Self.entries
            leases.removed([entry(id), entry(other)])
            expire()
            drop { key, _ in key == id || key == other }
        case 8, 9, 10:
            try clock.advance(by: next(4_000_000))
            if next(2) == 0 { leases.advance() }
        default:
            if sessions[session] != nil { try ask(session, id) }
        }
        expire()
    }

    private func ask(_ session: Int64, _ id: Int64) throws {
        expire()
        let holder = held[id]
        let kind = next(6)
        let idle = next(20) + 1
        let request: GesChangeRequest
        switch kind {
        case 0: request = change(.remove, "WorkflowLease", lease(id))
        case 1, 2: request = set(id, try .tag("acted"), overwrite: next(2) == 0)
        case 3: request = set(id, .integer(idle, unit: .second), overwrite: next(2) == 0)
        default: request = set(id, overwrite: next(2) == 0)
        }
        granted = nil
        answer = .none
        let reason = try leases.request(request, session: session).reason
        var expected = GesTransactionReason.none
        if kind == 0 {
            if holder?.session == session { held[id] = nil }
        } else if (kind == 1 || kind == 2) && holder?.session != session {
            expected = holder == nil ? .indexOutOfBounds : .leased
        } else if sessions[session]!.suspendedAt != nil {
            expected = .refused
        } else if holder?.session == session {
            held[id]!.actedAt = clock.elapsedMicroseconds
        } else if held.values.filter({ $0.session == session }).count >= Self.limit {
            expected = .ownerLimit
        } else {
            expected = answer
            if var begun = granted {
                if kind == 3 { begun.idle = min(begun.idle, idle * 1_000_000) }
                held[id] = begun
            }
        }
        XCTAssertEqual(expected, reason)
    }

    private func compare(_ at: String) {
        for id in 0..<Self.entries {
            let expected = held[id]
            let holder = leases.holder(of: entry(id))
            XCTAssertEqual(expected?.session, holder?.session, at)
            XCTAssertEqual(expected.map { sessions[$0.session]!.suspendedAt != nil } ?? false, holder?.suspended ?? false, at)
            let request = change(.remove, "Workflow", entry(id))
            for session in 0...last {
                let free = expected == nil || expected!.session == session
                XCTAssertEqual(free, leases.mayChange(entry(id), session: session), at)
                XCTAssertEqual(free, leases.check(request, session: session).isEmpty, at)
            }
        }
        XCTAssertEqual(reader, Set(held.keys), at)
        XCTAssertEqual(held.values.map(deadline).min() ?? .max, leases.nextDeadline, at)
        for session in sessions.keys { XCTAssertLessThanOrEqual(held.values.filter { $0.session == session }.count, Self.limit, at) }
    }

    private func expire() { drop { clock.elapsedMicroseconds >= deadline($1) } }

    private func deadline(_ lease: Held) -> Int64 {
        let idle = lease.actedAt + lease.idle
        return sessions[lease.session]!.suspendedAt.map { min(idle, $0 + lease.grace) } ?? idle
    }

    @discardableResult private func drop(_ condition: (Int64, Held) -> Bool) -> Int {
        let ended = held.filter { condition($0.key, $0.value) }.map(\.key)
        for id in ended { held[id] = nil }
        return ended.count
    }

    private func next(_ bound: Int64) -> Int64 {
        state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
        return Int64((state >> 33) % UInt64(bound))
    }
}
