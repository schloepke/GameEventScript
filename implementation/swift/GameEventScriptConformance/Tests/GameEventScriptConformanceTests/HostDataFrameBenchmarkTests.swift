// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// The reads of a game server's bot per frame (docs/development/HostDataReadPerformance.md#8-step-16-host-data-reads): a
/// small state record a resolver answers as a model with a new version on every read, and a frame of one handler that reads
/// an entity view and eight part views the host holds across handlers (answered unchanged) and eight such state records.
/// The allocations per handler are ratchets; times are printed, not asserted. Mirrors the C# tests.
final class HostDataFrameBenchmarkTests: XCTestCase {
    private static let warmupFrames = 300
    private static let measuredFrames = 3000
    private static let parts = 8
    private static let slots = 24

    // Upper bounds of the allocations per handler, reads minus nothing. A benchmark that allocates less lowers its bound in
    // the same change.
    private static let smallModelAllocations = 10.0
    private static let frameAllocations = 82.0

    // A state record that changes every frame: a point, a vector and four quantities.
    private static let bodySchema = """
        schema :BodyState as {
          position: :Point(m) { x between -10000m and 10000m step 1cm, y between -10000m and 10000m step 1cm }
          velocity: :Vector(m/s) { x between -500m/s and 500m/s step 0.01m/s, y between -500m/s and 500m/s step 0.01m/s }
          speed: :Quantity(m/s) between 0m/s and 500m/s step 0.01m/s
          heading: :Quantity(°) between 0° and 360° step 0.01°
          reach: :Quantity(m) between 0m and 10000m step 1cm
          heat: :Quantity(K) between 0K and 2000K step 0.1K
        }
        handle @State of :BodyState with id :Number integer between 0 and 65535 versioned by revision
        """

    // The views that rarely change: an entity with a Map of its parts and parts with many optional handles.
    private static let viewSchemas = """
        handle @Gear with id :Number integer between 0 and 65535
        schema :EntityView as {
          name: :Text max 32
          kind: :Text max 16
          team: :Number integer between 0 and 15
          hull: :Number between 0 and 10000 step 0.1
          armor: :Number between 0 and 10000 step 0.1
          rank: :Number integer between 0 and 100
          leader: :Boolean
          callsign: :Text max 16
          tags: :List(:Text max 16) max 8
          parts: :Map(@Part → :Text max 8) max 16
        }
        schema :PartView as {
          name: :Text max 32
          label: :Text max 32
          tags: :List(:Text max 16) max 8
          rating: :Number integer between 0 and 100
          state: @State

        """ + slotFields + viewHandles

    private static let slotFields = (1...slots).map { "  slot\($0): @Gear optional\n" }.joined()

    private static let viewHandles = """
        }
        handle @Entity of :EntityView with id :Number integer between 0 and 65535 versioned by revision
        handle @Part of :PartView with id :Number integer between 0 and 65535 versioned by revision
        """

    private static let smallRead = "let sum be (body.position.x + body.reach) / 1m + (body.velocity.x + body.speed) / 1m/s + body.heading / 1° + body.heat / 1K"

    private static var frameRead: String {
        var lines = ["let parts be entity.parts[:keys]"]
        var terms = ["entity.hull"]
        for part in 1...parts {
            lines.append("let part\(part) be parts[\(part)]")
            lines.append("let state\(part) be part\(part).state")
            terms.append("part\(part).rating + (state\(part).position.x + state\(part).reach) / 1m")
        }
        lines.append("let sum be " + terms.joined(separator: " + "))
        return lines.joined(separator: "\n")
    }

    func testSmallModelAnswerCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let set = try GesSchemaSet(parsing: Self.bodySchema)
            let type = try XCTUnwrap(set.handleTypes.first { $0.name == "State" })
            BodyModel.hash = try XCTUnwrap(type.resolved.state?.schema?.hash)
            var lines: [String] = []

            // toGesValue() alone, as the host calls it once per answer.
            let model = BodyModel(tick: 7)
            let value = try loop { _ = model.toGesValue() }
            lines.append("toGesValue: \(format(value.microseconds)) µs, \(format(value.allocations)) allocations, \(format(value.bytes)) bytes")

            // The host's resolve of one answer: the call, the version check and the cache entry, without the VM.
            let resolver = Resolver()
            let binding = GesHandleBinding(type: type, resolver: resolver)
            let call = GesHandleResolveCall()
            let cache = GesHandleCache(limit: GesHandleCache.defaultLimit)
            let handle = try GesHandle(typeName: "State", id: .integer(1))
            let resolve = try loop {
                resolver.tick += 1
                let held = cache.find(binding, handle, 0)
                let state = try GesHandleStates.resolve(binding, call, handle, nil, 0, modelChecks: false, held: held)
                cache.store(binding, handle, 0, state, held)
            }
            lines.append("resolve: \(format(resolve.microseconds)) µs, \(format(resolve.allocations)) allocations, \(format(resolve.bytes)) bytes")

            // The read in a handler, minus the same handler without it.
            let nothing = try measure(try Self.small(reads: false))
            let reads = try measure(try Self.small(reads: true))
            let allocations = Double(Int64(reads.allocations) - Int64(nothing.allocations)) / Double(Self.measuredFrames)
            let bytes = Double(Int64(reads.bytes) - Int64(nothing.bytes)) / Double(Self.measuredFrames)
            lines.append("handler read: \(format(Self.microseconds(reads.nanoseconds &- min(reads.nanoseconds, nothing.nanoseconds)))) µs, \(format(allocations)) allocations, \(format(bytes)) bytes")
            print("Small model answer (Swift):\n" + lines.joined(separator: "\n"))
            XCTAssertLessThanOrEqual(allocations, Self.smallModelAllocations)
        #endif
    }

    func testFrameCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let nothing = try measure(try Self.frame(reads: false))
            let reads = try measure(try Self.frame(reads: true))
            let allocations = Double(Int64(reads.allocations) - Int64(nothing.allocations)) / Double(Self.measuredFrames)
            let bytes = Double(Int64(reads.bytes) - Int64(nothing.bytes)) / Double(Self.measuredFrames)
            print(
                "Frame of 1 entity view, \(Self.parts) part views, \(Self.parts) state records (Swift): nothing \(format(Self.microseconds(nothing.nanoseconds))) µs, "
                    + "reads +\(format(Self.microseconds(reads.nanoseconds &- min(reads.nanoseconds, nothing.nanoseconds)))) µs, +\(format(allocations)) allocations, +\(format(bytes)) bytes per handler"
            )
            XCTAssertLessThanOrEqual(allocations, Self.frameAllocations)
        #endif
    }

    private static func microseconds(_ nanoseconds: UInt64) -> Double { Double(nanoseconds) / Double(measuredFrames) / 1000 }

    private func format(_ value: Double) -> String { "\((value * 100).rounded() / 100)" }

    private func loop(_ body: () throws -> Void) throws -> (microseconds: Double, allocations: Double, bytes: Double) {
        for _ in 0..<Self.warmupFrames { try body() }
        let start = ges_monotonic_nanoseconds()
        XCTAssertTrue(ges_allocation_begin())
        for _ in 0..<Self.measuredFrames { try body() }
        let sample = ges_allocation_end()
        let elapsed = ges_monotonic_nanoseconds() - start
        let rounds = Double(Self.measuredFrames)
        return (Self.microseconds(elapsed), Double(sample.allocations) / rounds, Double(sample.bytes) / rounds)
    }

    private struct Setup {
        var schemas: String
        var script: String
        var parameter: String
        var argument: GesValue
        var expected: Double
    }

    private static func small(reads: Bool) throws -> Setup {
        let script =
            "module main\n" + "on Probe(body as @State) { \(smallRead)\nemit Out(value: sum) }\n"
            + (reads ? "on Read(body as @State) { \(smallRead)\nif sum < 0 { emit Out(value: sum) } }" : "on Read(body as @State) { if 1 < 0 { emit Out(value: 0) } }")
        let values = BodyModel.values(2)
        let expected = values.x + values.reach + values.velocityX + values.speed + values.heading + values.heat
        return Setup(schemas: bodySchema, script: script, parameter: "body", argument: .handle(try GesHandle(typeName: "State", id: .integer(1))), expected: expected)
    }

    private static func frame(reads: Bool) throws -> Setup {
        let script =
            "module main\n" + "on Probe(entity as @Entity) { \(frameRead)\nemit Out(value: sum) }\n"
            + (reads ? "on Read(entity as @Entity) { \(frameRead)\nif sum < 0 { emit Out(value: sum) } }" : "on Read(entity as @Entity) { if 1 < 0 { emit Out(value: 0) } }")
        var expected = 500.0
        for part in 1...parts {
            let values = BodyModel.values(Int64(1 + part))
            expected += Double(part) + values.x + values.reach
        }
        return Setup(
            schemas: bodySchema + "\n" + viewSchemas,
            script: script,
            parameter: "entity",
            argument: .handle(try GesHandle(typeName: "Entity", id: .integer(1))),
            expected: expected
        )
    }

    private struct Sample {
        var nanoseconds: UInt64
        var allocations: UInt64
        var bytes: UInt64
    }

    private func measure(_ setup: Setup) throws -> Sample {
        let set = try GesSchemaSet(parsing: setup.schemas)
        BodyModel.hash = try XCTUnwrap(set.handleTypes.first { $0.name == "State" }?.resolved.state?.schema?.hash)
        let builder = GameEventScriptHost.makeBuilder()
        let resolver = Resolver()
        for type in set.handleTypes { try builder.withHandleResolver(resolver, for: type) }
        let program = try GesProgramBuilder().importHandles(set).addScript(setup.script).compile()
        let host = try builder.build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)

        func frame(_ name: String) throws {
            resolver.tick += 1
            _ = try host.receive(GameEventScriptMessage(name: name, arguments: [try GesMessageArgument(name: setup.parameter, value: setup.argument)]))
            _ = try host.runToCompletion()
        }

        try frame("Probe")
        XCTAssertEqual(out.values.count, 1)
        XCTAssertEqual(out.values.first ?? 0, setup.expected, accuracy: 1e-9)
        for _ in 0..<Self.warmupFrames { try frame("Read") }
        let start = ges_monotonic_nanoseconds()
        XCTAssertTrue(ges_allocation_begin())
        for _ in 0..<Self.measuredFrames { try frame("Read") }
        let sample = ges_allocation_end()
        let elapsed = ges_monotonic_nanoseconds() - start
        XCTAssertTrue(sample.valid)
        XCTAssertEqual(out.values.count, 1)
        return Sample(nanoseconds: elapsed, allocations: sample.allocations, bytes: sample.bytes)
    }

    // Answers a state record as a model with the frame as its version, and the views once with revision 1, then unchanged.
    private final class Resolver: GesHandleResolver {
        var tick: Int64 = 0

        func resolve(_ call: GesHandleResolveCall) throws {
            let handle = call.handle
            if handle.typeName == "State" {
                // A state record's id is its part's, so the frame's first read shows which part it belongs to.
                try call.setState(BodyModel(tick: tick + handle.id.integerValue!), version: .integer(tick))
                return
            }
            if call.heldVersion.kind == .integer, call.heldVersion.integerValue == 1 {
                try call.setUnchanged()
                return
            }
            try call.setState(handle.typeName == "Entity" ? try Self.entity() : try Self.partView(handle.id.integerValue!), version: .integer(1))
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }

        private static func entity() throws -> GesValue {
            let parts = try (1...HostDataFrameBenchmarkTests.parts).map { GesValue.handle(try GesHandle(typeName: "Part", id: .integer(Int64($0)))) }
            let slots = (1...HostDataFrameBenchmarkTests.parts).map { GesValue.text("p\($0)") }
            return .record(
                typeName: "EntityView",
                [
                    ("name", .text("Warden")), ("kind", .text("walker")), ("team", .integer(2)), ("hull", .float(500)), ("armor", .float(120)), ("rank", .integer(3)),
                    ("leader", .boolean(false)), ("callsign", .text("W-1")), ("tags", .list([.text("heavy"), .text("scout")])),
                    ("parts", try .map(keyValues: parts, values: slots)),
                ]
            )
        }

        private static func partView(_ id: Int64) throws -> GesValue {
            var fields: [(key: String, value: GesValue)] = [
                ("name", .text("part\(id)")), ("label", .text("Part \(id)")), ("tags", .list([.text("active")])), ("rating", .integer(id)),
                ("state", .handle(try GesHandle(typeName: "State", id: .integer(id)))),
            ]
            for slot in 1...5 { fields.append(("slot\(slot)", .handle(try GesHandle(typeName: "Gear", id: .integer(id * 10 + Int64(slot)))))) }
            return .record(typeName: "PartView", fields)
        }
    }

    // A model as generated code holds it: its value is the Record of its six fields, built from native values.
    private struct BodyModel: GesModel {
        nonisolated(unsafe) static var hash: UInt64 = 0
        static let schemaName = "BodyState"
        static var schemaHash: UInt64 { hash }
        static let fields = ["heading", "heat", "position", "reach", "speed", "velocity"]
        let tick: Int64

        init(tick: Int64) { self.tick = tick }

        // Nothing reads this model back.
        init(gesValue: GesValue) throws(GesWireError) { throw GesWireError(code: GesWireError.typeMismatch, path: "") }

        static func values(_ tick: Int64) -> (x: Double, y: Double, velocityX: Double, speed: Double, heading: Double, reach: Double, heat: Double) {
            (Double(tick % 1000), Double((tick * 3) % 1000), Double(tick % 50), Double(tick % 100), Double(tick % 360), Double(tick % 500), Double(300 + tick % 200))
        }

        func toGesValue() -> GesValue {
            let values = Self.values(tick)
            return .record(
                typeName: "BodyState",
                keys: Self.fields,
                values: [
                    .float(values.heading, unit: .degree), .float(values.heat, unit: .kelvin), .point(x: values.x, y: values.y, unit: .meter), .float(values.reach, unit: .meter),
                    .float(values.speed, unit: .meterPerSecond), .vector(x: values.velocityX, unit: .meterPerSecond),
                ]
            )
        }

        func toStoredValue() -> GesValue { toGesValue() }
    }

    private final class Out: GesNativeMessageHandler {
        var values: [Double] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { values.append(message.arguments.getAsNumber(0)) }
    }
}
