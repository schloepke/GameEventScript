// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// A game server's handle states per tick: the states of conformance/fixtures/SchemaGeneration/scanner.gess, which a
/// resolver answers as generated models, the scanner's, the heat's and the part definition's with new content on every tick
/// (a new revision, a new content hash), the part view once and then as unchanged. A message `Tick(scanner, sensor, heat,
/// definition, part)` reaches script handlers that read nothing, one, two or all 19 fields of the scanner state, format it as
/// text, read a field through the unfiltered projection `:ScannerSweep`, read the scanner state through the part view, read
/// a computed field of the heat state or a field of the definition versioned by `hash(#ges)`; 64 handlers of one tick read
/// nothing or one field, so the 63 later ones find the state answered unchanged. Per tick the allocations of the delivery
/// are ratchets; times are printed, not asserted. Phase A measured the eager model answers here, phase C the lazy ones of the
/// generated models (artifacts/design/lazy-handle-states-draft.md). Mirrors the C# tests (GesHandleStateBenchmarkTests).
final class GeneratedHandleStateBenchmarkTests: XCTestCase {
    private static let warmupTicks = 2000
    private static let measuredTicks = 10000
    private static let handlerCount = 64

    // Upper bounds of the allocations per tick by each row. A benchmark that allocates less lowers its bound in the same
    // change. Every state with a new version is a lazy Record over a copy of the model (phase C: lazy model answers), which a
    // read of a few fields does not build; the eager answers of phase A allocated 12 times for one field, 30.4 as text, 25
    // for the projection field, 10 for the computed field and 145 for the hash(#ges) field. The content hash's SHA-256 works on
    // stack memory since the network entry hash (subscription hashing phase B): 4 allocations fewer per hash. Since phase D the
    // content hash streams its JSON bytes into SHA-256 without a value tree or text (137 allocations before).
    private static let bounds: [String: Double] = [
        "nothing": 0,
        "1 field": 4,
        "2 fields": 4,
        "19 fields": 4,
        "as :Text": 26,
        "projection field": 11,
        "part → scanner field": 4,
        "computed field": 3,
        "hash(#ges) field": 7,
        "64 handlers, nothing": 0,
        "64 handlers, 1 field": 4,
    ]

    static let scannerFields = [
        "bearing", "angle", "distance", "revision", "sweep", "found", "time", "rotor", "placed", "travel", "clockwise", "phase", "arc", "window", "blind", "seed", "origin", "located", "pause",
    ]

    private static let parameters = "scanner as @Scanner, sensor as @Sensor, heat as @Heat, definition as @Definition, part as @Part"

    // The rows: the handler's parameters, its body and the number of handlers. Each body binds what it reads, so that every
    // read executes, under a condition that never holds.
    private static let rows: [(name: String, parameters: String, body: String, count: Int)] = [
        ("nothing", parameters, "if 1 < 0 { emit Out(value: 0) }", 1),
        ("1 field", parameters, "let bearing be scanner.bearing\nif bearing = nothing { emit Out(value: 0) }", 1),
        ("2 fields", parameters, "let bearing be scanner.bearing\nlet reach be scanner.distance\nif bearing = nothing and reach = nothing { emit Out(value: 0) }", 1),
        (
            "19 fields",
            parameters,
            scannerFields.map { "let f\($0) be scanner.\($0)\n" }.joined() + "if " + scannerFields.map { "f\($0) = nothing" }.joined(separator: " and ") + " { emit Out(value: 0) }",
            1
        ),
        ("as :Text", parameters, "let text be (scanner as :ScannerState) as :Text\nif text = \"\" { emit Out(value: 0) }", 1),
        (
            "projection field",
            "scanner as @Scanner, sensor as @Sensor(:ScannerSweep), heat as @Heat, definition as @Definition, part as @Part",
            "let bearing be sensor.bearing\nif bearing = nothing { emit Out(value: 0) }",
            1
        ),
        ("part → scanner field", parameters, "let bearing be part.scanner.bearing\nif bearing = nothing { emit Out(value: 0) }", 1),
        ("computed field", parameters, "let margin be heat.margin\nif margin = nothing { emit Out(value: 0) }", 1),
        ("hash(#ges) field", parameters, "let range be definition.range\nif range = nothing { emit Out(value: 0) }", 1),
        ("64 handlers, nothing", parameters, "if 1 < 0 { emit Out(value: 0) }", handlerCount),
        ("64 handlers, 1 field", parameters, "let bearing be scanner.bearing\nif bearing = nothing { emit Out(value: 0) }", handlerCount),
    ]

    private struct Sample {
        var microseconds: Double
        var allocations: Double
        var bytes: Double
    }

    // Each benchmark read gives the field of the model the resolver answered in that tick, through the state, the projection,
    // the part view, a computed field and a state versioned by its content hash; the part view answered unchanged keeps it.
    func testScriptsReadTheAnsweredStates() throws {
        let fields = Self.scannerFields.map { "f\($0): scanner.\($0)" }.joined(separator: ", ")
        let (host, resolver, out) = try Self.host(
            """
            module main
            on Tick(scanner as @Scanner, sensor as @Sensor, heat as @Heat, definition as @Definition, part as @Part) {
              emit Out(value: [\(fields)])
              emit Out(value: part.scanner.bearing)
              emit Out(value: heat.margin)
              emit Out(value: heat.overheated)
              emit Out(value: definition.cost)
              emit Out(value: (scanner as :ScannerState) as :Text)
            }
            on Tick(scanner as @Scanner, sensor as @Sensor(:ScannerSweep), heat as @Heat, definition as @Definition, part as @Part) {
              emit Out(value: [bearing: sensor.bearing, origin: sensor.origin])
            }
            """
        )
        for tick in 1...3 {
            resolver.advance()
            _ = try host.receive(try Self.message())
            _ = try host.runToCompletion()
            let values = out.messages.map { $0.arguments[0] }
            out.messages.removeAll()
            XCTAssertEqual(values.count, 7)
            guard values.count == 7 else { return }
            let state = resolver.scannerState.toGesValue()
            for name in Self.scannerFields { XCTAssertEqual(values[0]["f" + name], state[name], name) }
            XCTAssertEqual(values[1], .float(resolver.scannerState.bearing, unit: .degree))
            XCTAssertEqual(values[2], .float(resolver.heatState.limit - resolver.heatState.temperature, unit: .kelvin))
            XCTAssertEqual(values[3], .boolean(false))
            XCTAssertEqual(values[4], .integer(Int64(tick)))
            XCTAssertEqual(values[5].textValue, state.toText)
            XCTAssertEqual(values[6]["bearing"], state["bearing"])
            XCTAssertEqual(values[6]["origin"], state["origin"])
        }
    }

    func testHandleStateCost() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var samples: [String: Sample] = [:]
            // The first pass warms caches and code of every row; the second one counts, as in the C# tests.
            for _ in 0..<2 {
                for row in Self.rows { samples[row.name] = try measure(row.parameters, row.body, row.count) }
            }
            let lines = Self.rows.map { row in
                let sample = samples[row.name]!
                let reference = samples[row.count == 1 ? "nothing" : "64 handlers, nothing"]!
                let label = row.name.padding(toLength: 21, withPad: " ", startingAt: 0)
                var line = "\(label): \(format(sample.microseconds, 3)) µs, \(format(sample.allocations, 1)) allocations, \(format(sample.bytes, 1)) bytes per tick"
                if !row.name.hasSuffix("nothing") {
                    let microseconds = sample.microseconds - reference.microseconds
                    let allocations = sample.allocations - reference.allocations
                    let bytes = sample.bytes - reference.bytes
                    line += "; reads \(format(microseconds, 3)) µs, \(format(allocations, 1)) allocations, \(format(bytes, 1)) bytes"
                    if row.count > 1 {
                        let count = Double(row.count)
                        line += " (\(format(microseconds / count, 3)) µs, \(format(allocations / count, 2)) allocations per handler)"
                    }
                }
                return line
            }
            print("Handle states per tick (Swift):\n" + lines.joined(separator: "\n"))
            for row in Self.rows { XCTAssertLessThanOrEqual(samples[row.name]!.allocations, Self.bounds[row.name]!, row.name) }
        #endif
    }

    private func format(_ value: Double, _ digits: Int) -> String {
        let scale = Double([1, 10, 100, 1000][digits])
        return "\((value * scale).rounded() / scale)"
    }

    private func measure(_ parameters: String, _ body: String, _ count: Int) throws -> Sample {
        let handlers = String(repeating: "on Tick(\(parameters)) {\n\(body)\n}\n", count: count)
        let (host, resolver, out) = try Self.host("module main\n" + handlers)
        var total = (nanoseconds: UInt64(0), allocations: UInt64(0), bytes: UInt64(0))

        func tick(counted: Bool) throws {
            resolver.advance()
            let message = try Self.message()
            let start = ges_monotonic_nanoseconds()
            XCTAssertTrue(ges_allocation_begin())
            _ = try host.receive(message)
            _ = try host.runToCompletion()
            let sample = ges_allocation_end()
            let end = ges_monotonic_nanoseconds()
            XCTAssertTrue(sample.valid)
            guard counted else { return }
            total.nanoseconds += end - start
            total.allocations += sample.allocations
            total.bytes += sample.bytes
        }

        for _ in 0..<Self.warmupTicks { try tick(counted: false) }
        for _ in 0..<Self.measuredTicks { try tick(counted: true) }
        XCTAssertTrue(out.messages.isEmpty)
        let ticks = Double(Self.measuredTicks)
        return Sample(microseconds: Double(total.nanoseconds) / ticks / 1000, allocations: Double(total.allocations) / ticks, bytes: Double(total.bytes) / ticks)
    }

    static func set() throws -> GesSchemaSet {
        let fixture = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../conformance/fixtures/SchemaGeneration/scanner.gess").standardizedFileURL
        return try GesSchemaSet(parsing: String(contentsOf: fixture, encoding: .utf8))
    }

    // A ready host that loads the script with the fixture's handle types, every type with a state resolved by one resolver.
    static func host(_ script: String) throws -> (GameEventScriptHost, Resolver, Out) {
        let set = try set()
        let resolver = try Resolver()
        let builder = GameEventScriptHost.makeBuilder()
        for type in set.handleTypes where type.hasState { try builder.withHandleResolver(resolver, for: type) }
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown).addScript(script).compile()
        let host = try builder.build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)
        return (host, resolver, out)
    }

    // The tick's message: the scanner part's handles, without versions, as a game server sends them. The scanner state is
    // also read as a type with an id, which projections need; no model names that type or the part view's own type, so the
    // generated code has no handle structs of them.
    static func message() throws -> GameEventScriptMessage {
        let entity = try ScannerModel.EntityHandle(id: 1)
        return try GameEventScriptMessage(
            name: "Tick",
            arguments: [
                try GesMessageArgument(name: "scanner", value: .handle(try ScannerModel.ScannerHandle(root: entity, part: 3).toHandle())),
                try GesMessageArgument(name: "sensor", value: .handle(try GesHandle(typeName: "Sensor", id: .integer(3)))),
                try GesMessageArgument(name: "heat", value: .handle(try ScannerModel.HeatHandle(root: entity, part: 3).toHandle())),
                try GesMessageArgument(name: "definition", value: .handle(try ScannerModel.DefinitionHandle(id: "scanner-mk2").toHandle())),
                try GesMessageArgument(name: "part", value: .handle(try GesHandle(typeName: "Part", keyedBy: entity.toHandle(), part: .integer(3)))),
            ],
            tags: []
        )
    }

    /// Answers the scanner, heat and definition models with the tick's content, the scanner and heat with the tick as their
    /// revision, unchanged when the asker holds it; the part view with revision 1, then unchanged. A game system keeps one
    /// model per state and changes its fields every tick.
    final class Resolver: GesHandleResolver {
        private(set) var tick: Int64 = 0
        private var revision: GesValue = .integer(0)
        private(set) var scannerState = ScannerModel.ScannerState(placed: true, arc: 6, seed: 17, origin: GesPoint(x: 0, y: 0), located: true)
        private(set) var heatState = ScannerModel.HeatState(temperature: 300, limit: 400, ambient: 290, flow: 12)
        private(set) var partDefinition = ScannerModel.PartDefinition(name: "scanner-mk2", mass: 18.5, range: 1200, cost: 0, slots: 2)
        let partView: ScannerModel.PartView

        init() throws {
            let entity = try ScannerModel.EntityHandle(id: 1)
            partView = ScannerModel.PartView(
                key: "radar",
                name: "front radar",
                kind: "radar",
                mount: "nose",
                groups: ["sensors", "front"],
                primary: true,
                facing: 0,
                heat: try ScannerModel.HeatHandle(root: entity, part: 3),
                scanner: try ScannerModel.ScannerHandle(root: entity, part: 3),
                wear: try ScannerModel.WearHandle(root: entity, part: 3),
                drain: try ScannerModel.DrainHandle(root: entity, part: 3),
                controller: try ScannerModel.ControllerHandle(root: entity, part: 3),
                readings: try ScannerModel.ReadingsHandle(root: entity, part: 3),
                contacts: try ScannerModel.ContactsHandle(root: entity, part: 3),
                definition: try ScannerModel.DefinitionHandle(id: "scanner-mk2")
            )
        }

        /// The next tick: new content for the scanner, the heat and the definition.
        func advance() {
            tick += 1
            revision = .integer(tick)
            scannerState.bearing = Double(tick * 6 % 360)
            scannerState.distance = Double(tick % 1000)
            scannerState.revision = Int(tick)
            scannerState.sweep = Int(tick / 60)
            scannerState.time = Double(tick) * 0.02
            scannerState.rotor = Double(tick * 6 % 360)
            scannerState.travel = Double(tick * 6 % 360)
            scannerState.phase = Double(tick * 3 % 360)
            scannerState.seed = Int(tick * 7919 % 65536)
            scannerState.origin = GesPoint(x: Double(tick % 100), y: 40)
            heatState.temperature = Double(300 + tick % 50)
            partDefinition.cost = Int(tick)
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            let held = call.heldVersion
            let type = call.handle.typeName
            if type == "Scanner" || type == "Sensor" || type == "Heat", held.integerValue == tick {
                try call.setUnchanged()
                return
            }
            switch type {
            case "Scanner", "Sensor":
                try call.setState(scannerState, version: revision)
            case "Heat":
                try call.setState(heatState, version: revision)
            case "Definition":
                try call.setState(partDefinition)
            case "Part" where held.integerValue == 1:
                try call.setUnchanged()
            default:
                try call.setState(partView, version: .integer(1))
            }
        }
    }

    final class Out: GesNativeMessageHandler {
        var messages: [GameEventScriptMessage] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { messages.append(message) }
    }
}
