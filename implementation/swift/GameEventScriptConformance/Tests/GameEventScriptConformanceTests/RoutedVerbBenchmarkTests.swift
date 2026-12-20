// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

// The cost of one committed block with top-level verbs on a type another host owns, whose operations go to a route that
// answers at once: without bases, and on a type `without overwrite`, whose operations carry the bases of the state read. The
// allocations per block are ratchets; times are printed, not asserted. Mirrors the C# tests.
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

    func testRoutedTopLevelVerbsCost() throws { try measure("", allocationBudget: 2) }

    func testRoutedTopLevelVerbsCostWithBases() throws { try measure(" without overwrite", allocationBudget: 6) }

    private func measure(_ clause: String, allocationBudget: Double) throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let type = try XCTUnwrap(try GesSchemaSet(parsing: Self.state + clause).handleTypes.first { $0.name == "Ship" })
            let program = try GesProgramBuilder().withHandleTypes([type], access: .acceptsChanges).addScript(Self.script).compile()
            let route = Route()
            let host = try GameEventScriptHost.makeBuilder().withHandleResolver(Resolver(), for: type).withChangeRoute(route, for: type).build()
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
                "Routed block\(clause) (Swift): median \(format(median)) µs, fastest \(format(fastest)) µs, \(format(allocations)) allocations, \(format(Double(sample.bytes) / blocks)) bytes per block of 4 verbs"
            )
            XCTAssertLessThanOrEqual(allocations, allocationBudget)
        #endif
    }

    private func format(_ value: Double) -> String { "\((value * 1000).rounded() / 1000)" }

    private final class Resolver: GesHandleResolver {
        private let value = GesValue.record(
            typeName: "Ship",
            [("speed", .integer(5)), ("heading", .integer(90)), ("name", .text("Nautilus")), ("tags", .list([.integer(1), .integer(2)]))]
        )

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
