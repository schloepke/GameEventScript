// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

// The cost of one committed block with top-level verbs, or with verbs at places inside its fields, on a type another host
// owns, whose operations go to a route that answers at once: without bases, and on a type `without overwrite`, whose
// operations carry the bases of the state read. The allocations per block are ratchets; times are printed, not asserted.
// The owner's side measures the same verbs as a change request that the host checks, replays and commits into its own
// storage. Mirrors the C# tests.
final class RoutedVerbBenchmarkTests: XCTestCase {
    private static let blocksPerMessage = 64
    private static let warmupMessages = 500
    private static let measuredMessages = 400
    private static let samples = 7

    private static let state = """
        schema :Ship as {
          speed: :Number integer between 0 and 1000
          heading: :Number integer between 0 and 1000
          name: :Text max 20
          tags: :List(:Number integer between 0 and 1000) max 8
        }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        """

    private static let script = """
        module main
        on Steer(ship as @Ship, speed as :Number) {
            if ship.speed < 0 { emit Out(value: 0) }
            for step in (from 1 to 64) as :Range {
                transaction {
                    set ship.speed to speed
                    add step to ship.heading
                    set ship.tags[2] to step
                    append step to ship.tags
                }
            }
        }
        """

    private static let nestedState = """
        schema :Engine as {
          thrust: :Number integer between 0 and 1000
          heat: :Number integer between 0 and 1000
          marks: :List(:Number integer between 0 and 1000) max 8
        }
        schema :Leg as {
          speed: :Number integer between 0 and 1000
          name: :Text max 20
        }
        schema :Ship as {
          speed: :Number integer between 0 and 1000
          engine: :Engine
          legs: :List(:Leg) max 4
        }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        """

    private static let nestedScript = """
        module main
        on Steer(ship as @Ship, speed as :Number) {
            if ship.speed < 0 { emit Out(value: 0) }
            for step in (from 1 to 64) as :Range {
                transaction {
                    set ship.engine.thrust to speed
                    add step to ship.engine.heat
                    set ship.legs[2].speed to step
                    append step to ship.engine.marks
                }
            }
        }
        """

    private static func topLevelShip() -> GesValue {
        GesValue.record(
            typeName: "Ship",
            [("speed", .integer(5)), ("heading", .integer(90)), ("name", .text("Nautilus")), ("tags", .list([.integer(1), .integer(2)]))]
        )
    }

    private static func nestedShip() -> GesValue {
        GesValue.record(
            typeName: "Ship",
            [
                ("speed", .integer(5)), ("engine", .record(typeName: "Engine", [("thrust", .integer(5)), ("heat", .integer(90)), ("marks", .list([.integer(1)]))])),
                ("legs", .list([leg(1), leg(2)])),
            ]
        )
    }

    private static func leg(_ speed: Int64) -> GesValue { .record(typeName: "Leg", [("speed", .integer(speed)), ("name", .text("Nautilus"))]) }

    func testRoutedTopLevelVerbsCost() throws { try measureTopLevel("", allocationBudget: 2) }

    func testRoutedTopLevelVerbsCostWithBases() throws { try measureTopLevel(" without overwrite", allocationBudget: 6) }

    func testRoutedNestedVerbsCost() throws { try measureNested("", allocationBudget: 3) }

    func testRoutedNestedVerbsCostWithBases() throws { try measureNested(" without overwrite", allocationBudget: 7) }

    private func measureTopLevel(_ clause: String, allocationBudget: Double) throws {
        try measure("top-level", Self.state, Self.script, Self.topLevelShip(), clause, allocationBudget)
    }

    private func measureNested(_ clause: String, allocationBudget: Double) throws {
        try measure("nested", Self.nestedState, Self.nestedScript, Self.nestedShip(), clause, allocationBudget)
    }

    private func measure(_ places: String, _ state: String, _ script: String, _ ship: GesValue, _ clause: String, _ allocationBudget: Double) throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let type = try XCTUnwrap(try GesSchemaSet(parsing: state + clause).handleTypes.first { $0.name == "Ship" })
            let program = try GesProgramBuilder().withHandleTypes([type], access: .acceptsChanges).addScript(script).compile()
            let route = Route()
            let host = try GameEventScriptHost.makeBuilder().withHandleResolver(Resolver(ship), for: type).withChangeRoute(route, for: type).build()
            route.host = host
            _ = try host.load(program)
            _ = try host.startForTest()
            let ship = GesValue.handle(try GesHandle(typeName: "Ship", id: .integer(1)))

            func run(_ messages: Int) throws {
                for message in 0..<messages {
                    _ = try host.receive(GameEventScriptMessage(name: "Steer", arguments: [.init(name: "ship", value: ship), .init(name: "speed", value: .integer(Int64(message % 100)))]))
                    _ = try host.runToCompletion()
                }
            }

            try run(Self.warmupMessages)
            XCTAssertEqual(route.blocks, Self.warmupMessages * Self.blocksPerMessage)
            XCTAssertEqual(route.bases, clause.isEmpty ? 0 : 2 * Self.warmupMessages * Self.blocksPerMessage)
            var times: [UInt64] = []
            for _ in 0..<Self.samples {
                let start = ges_monotonic_nanoseconds()
                try run(Self.measuredMessages)
                times.append(ges_monotonic_nanoseconds() - start)
            }
            XCTAssertTrue(ges_allocation_begin())
            try run(Self.measuredMessages)
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            times.sort()
            let blocks = Double(Self.measuredMessages * Self.blocksPerMessage)
            let median = Double(times[Self.samples / 2]) / blocks / 1000
            let fastest = Double(times[0]) / blocks / 1000
            let allocations = Double(sample.allocations) / blocks
            print(
                "Routed block\(clause) (Swift): median \(format(median)) µs, fastest \(format(fastest)) µs, \(format(allocations)) allocations, \(format(Double(sample.bytes) / blocks)) bytes per block of 4 \(places) verbs"
            )
            XCTAssertLessThanOrEqual(allocations, allocationBudget)
        #endif
    }

    func testOwnedTopLevelOperationsCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let type = try XCTUnwrap(try GesSchemaSet(parsing: Self.state + " without overwrite").handleTypes.first { $0.name == "Ship" })
            let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
            _ = try host.startForTest()
            let sink = Sink()
            let entry = try GesHandle(typeName: "Ship", id: .integer(1))

            func tags(_ second: Int64) -> GesValue { .list([.integer(7), .integer(second)]) }

            func base(_ path: String, _ number: Int64) throws -> GesChangeBase? {
                try GesChangeBase(of: type, state: .map([("speed", .integer(number)), ("tags", tags(number))]), path: path)
            }

            func request(_ from: Int64, _ to: Int64, _ turn: GesChangeVerb) throws -> GesChangeRequest {
                try GesChangeRequest(
                    author: 1,
                    transaction: 2,
                    operations: [
                        GesChangeOperation(verb: .set, typeName: "Ship", entry: entry, path: "speed", operand: .integer(to), base: base("speed", from)),
                        GesChangeOperation(verb: turn, typeName: "Ship", entry: entry, path: "heading", operand: .integer(1)),
                        GesChangeOperation(verb: .set, typeName: "Ship", entry: entry, path: "tags[2]", operand: .integer(to), base: base("tags[2]", from)),
                    ]
                )
            }

            func submit(_ request: GesChangeRequest) throws {
                try host.submitChangeRequest(request, sink: sink)
                _ = try host.runToCompletion()
            }

            let start = GesValue.record(typeName: "Ship", [("speed", .integer(1)), ("heading", .integer(90)), ("name", .text("Nautilus")), ("tags", tags(1))])
            try submit(GesChangeRequest(author: 1, transaction: 1, operations: [GesChangeOperation(verb: .set, typeName: "Ship", entry: entry, path: nil, operand: start, base: .absent)]))
            // Two requests that undo each other, so that every one of them writes the entry with bases that match.
            let requests = [try request(1, 2, .add), try request(2, 1, .subtract)]

            func run(_ count: Int) throws { for index in 0..<count { try submit(requests[index % 2]) } }

            let measured = Self.measuredMessages * Self.blocksPerMessage
            try run(Self.warmupMessages)
            XCTAssertEqual(sink.applied, 1 + Self.warmupMessages)
            var times: [UInt64] = []
            for _ in 0..<Self.samples {
                let start = ges_monotonic_nanoseconds()
                try run(measured)
                times.append(ges_monotonic_nanoseconds() - start)
            }
            XCTAssertTrue(ges_allocation_begin())
            try run(measured)
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            times.sort()
            let median = Double(times[Self.samples / 2]) / Double(measured) / 1000
            let fastest = Double(times[0]) / Double(measured) / 1000
            let allocations = Double(sample.allocations) / Double(measured)
            print(
                "Owned request (Swift): median \(format(median)) µs, fastest \(format(fastest)) µs, \(format(allocations)) allocations, \(format(Double(sample.bytes) / Double(measured))) bytes per request of 3 operations"
            )
            AllocationBounds.check(allocations, 80)
        #endif
    }

    private static let workflowState = """
        schema :Step as {
          title: :Text max 40
          owner: :Text max 20
          done: :Boolean
          estimate: :Number integer between 0 and 1000
          notes: :List(:Text max 40) max 4
        }
        schema :Workflow as {
          name: :Text max 40
          revision: :Number integer between 0 and 100000
          steps: :List(:Step) max 16
        }
        handle @Workflow of :Workflow with id :Number integer between 0 and 65535
        """

    // A change request of one operation to an entry of ten steps, as a workflow editor sends it: the host checks it, normalizes
    // the entry and commits it into its own storage. Two requests that undo each other keep the entry's size.
    func testOwnedWorkflowRequestCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let type = try XCTUnwrap(try GesSchemaSet(parsing: Self.workflowState).handleTypes.first { $0.name == "Workflow" })
            let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
            _ = try host.startForTest()
            let sink = Sink()
            let entry = try GesHandle(typeName: "Workflow", id: .integer(1))
            let steps: [GesValue] = (0..<10).map { index in
                .record(
                    typeName: "Step",
                    [
                        ("title", .text("Step \(index + 1) of the release")), ("owner", .text("Ada")), ("done", .boolean(false)), ("estimate", .integer(Int64(10 * index))),
                        ("notes", .list([.text("check"), .text("sign")])),
                    ]
                )
            }
            let start = GesValue.record(typeName: "Workflow", [("name", .text("Release 0.7")), ("revision", .integer(1)), ("steps", .list(steps))])
            try host.submitChangeRequest(
                GesChangeRequest(author: 1, transaction: 1, operations: [GesChangeOperation(verb: .set, typeName: "Workflow", entry: entry, path: nil, operand: start)]),
                sink: sink
            )
            _ = try host.runToCompletion()
            let requests = [
                try GesChangeRequest(author: 1, transaction: 2, operations: [GesChangeOperation(verb: .set, typeName: "Workflow", entry: entry, path: "steps[5].done", operand: .boolean(true))]),
                try GesChangeRequest(author: 1, transaction: 3, operations: [GesChangeOperation(verb: .set, typeName: "Workflow", entry: entry, path: "steps[5].done", operand: .boolean(false))]),
            ]

            func run(_ count: Int) throws {
                for index in 0..<count {
                    try host.submitChangeRequest(requests[index % 2], sink: sink)
                    _ = try host.runToCompletion()
                }
            }

            let measured = 20_000
            try run(measured)
            XCTAssertEqual(sink.applied, 1 + measured)
            var times: [UInt64] = []
            for _ in 0..<Self.samples {
                let start = ges_monotonic_nanoseconds()
                try run(measured)
                times.append(ges_monotonic_nanoseconds() - start)
            }
            XCTAssertTrue(ges_allocation_begin())
            try run(measured)
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            times.sort()
            let median = Double(times[Self.samples / 2]) / Double(measured) / 1000
            let fastest = Double(times[0]) / Double(measured) / 1000
            let allocations = Double(sample.allocations) / Double(measured)
            print(
                "Owned workflow request (Swift): median \(format(median)) µs, fastest \(format(fastest)) µs, \(format(allocations)) allocations, \(format(Double(sample.bytes) / Double(measured))) bytes per request of 1 operation on 10 steps"
            )
            AllocationBounds.check(allocations, 450)
        #endif
    }

    private final class Sink: GesChangeAnswerSink {
        var applied = 0

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { if answer.reason == .none { applied += 1 } }
    }

    private func format(_ value: Double) -> String { "\((value * 1000).rounded() / 1000)" }

    private final class Resolver: GesHandleResolver {
        private let value: GesValue

        init(_ value: GesValue) { self.value = value }

        var authority: GesHandleAuthority { .cache }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(value) }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }

    // Answers each block at once, so that no transaction stays pending.
    private final class Route: GesChangeRoute {
        weak var host: GameEventScriptHost?
        var blocks = 0
        var bases = 0

        func send(_ transactionId: Int64, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool) throws {
            blocks += 1
            for operation in operations where operation.base != nil { bases += 1 }
            _ = try host!.receiveChangeAnswer(transactionId, reason: .none)
        }

        func compensate(_ transactionId: Int64, typeName: String) throws { XCTFail("No change is compensated.") }

        func subscribe(_ target: GesSubscriptionTarget) throws -> Bool { true }

        func unsubscribe(_ target: GesSubscriptionTarget) throws {}

        func subscribesStore(_ typeName: String, projection: String) throws -> Bool { false }
    }
}
