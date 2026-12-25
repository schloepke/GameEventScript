// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable import GameEventScriptRuntime

/// The cost of reading host data in a handler, per path (docs/development/HostDataReadPerformance.md): an external value
/// with getters, a handle an external resolver answers with a Record or a model, a static handle the host holds across handlers
/// and the resolver answers unchanged, an internal store the host writes each frame and a message argument carrying the
/// Record. Each handler reads five numeric fields, one of a nested record and one computed; the data changes every frame,
/// apart from the static handle's. The allocation counts per handler are ratchets; times are printed, not asserted. Mirrors
/// the C# tests.
final class HostDataReadBenchmarkTests: XCTestCase {
    private static let warmupFrames = 300
    private static let measuredFrames = 3000

    private enum Path: String, CaseIterable {
        case external
        case resolver
        case model
        case sparseResolver
        case sparseModel
        case unchanged
        case store
        case argument

        var sparse: Bool { self == .sparseResolver || self == .sparseModel }
    }

    private static let read = "let sum be body.position.x + body.position.y + body.speed + body.heading + body.energy"

    // A part whose state has many optional fields, of which a frame sets two, as Doctrine's views hold optional handles.
    private static let sparseRead = "let sum be body.speed + body.heading + body.slot1"
    private static let slotCount = 20
    private static let partSchemas =
        "schema :Part as {\n  speed: :Number between 0 and 100000 step 0.01\n  heading: :Number between 0 and 360 step 0.01\n"
        + (1...slotCount).map { "  slot\($0): :Number between 0 and 1000 step 0.01 optional\n" }.joined()
        + "}\nhandle @Part of :Part with id :Number integer between 0 and 65535\n"

    nonisolated(unsafe) private static let externalCatalog: GesDeclaredExternalTypeCatalog = {
        try! GesDeclaredExternalTypeCatalog([BodyValue.definition, VecValue.definition])
    }()

    // Upper bounds of the allocations per handler of each path and number of handlers, read minus nothing. A path that
    // allocates less lowers its bound in the same change.
    private static let allocationBudgets: [Path: Double] = [.external: 2, .resolver: 112, .model: 16, .sparseResolver: 40, .sparseModel: 10, .unchanged: 0, .store: 3, .argument: 0]

    // A static object of a type with revisions: across handlers the host holds its state and the resolver answers unchanged.
    private static var rigSchemas: String {
        schemas.replacingOccurrences(of: "handle @Bot of :Body with id :Number integer between 0 and 65535", with: "handle @Rig of :Body with id :Number integer between 0 and 65535 versioned by revision")
    }

    func testHostDataReadCostPerPath() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var lines: [String] = []
            var failures: [String] = []
            for path in Path.allCases {
                for handlers in [1, 3] {
                    let nothing = try measure(path, handlers: handlers, reads: false)
                    let reads = try measure(path, handlers: handlers, reads: true)
                    let perHandler = Double(handlers * Self.measuredFrames)
                    let microseconds = Double(reads.nanoseconds &- min(reads.nanoseconds, nothing.nanoseconds)) / perHandler / 1000
                    let allocations = Double(Int64(reads.allocations) - Int64(nothing.allocations)) / perHandler
                    let bytes = Double(Int64(reads.bytes) - Int64(nothing.bytes)) / perHandler
                    let base = Double(nothing.nanoseconds) / perHandler / 1000
                    lines.append(
                        "\(path.rawValue) x\(handlers): nothing \(format(base)) µs, reads +\(format(microseconds)) µs, +\(format(allocations)) allocations, +\(format(bytes)) bytes per handler"
                    )
                    if AllocationBounds.measured || Self.allocationBudgets[path]! == 0, allocations > Self.allocationBudgets[path]! {
                        failures.append("\(path.rawValue) x\(handlers): \(format(allocations)) allocations per handler exceed \(Self.allocationBudgets[path]!)")
                    }
                }
            }
            print("Host data reads per handler (Swift):\n" + lines.joined(separator: "\n"))
            XCTAssertEqual(failures, [])
        #endif
    }

    // The steps of one resolve of a Record answer, timed apart: the direct check `GesHandleStates.check` runs on a Record, and
    // for comparison the steps a document answer still takes.
    func testResolveStepBreakdown() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let type = try XCTUnwrap(try GesSchemaSet(parsing: Self.schemas).handleTypes.first { $0.name == "Bot" })
            let declaration = try XCTUnwrap(type.resolved.state)
            let record = Self.body(tick: 7)
            let (failure, chosen) = GesSchemaValueCheck.failing(record.asMap!, declaration, type.names)
            XCTAssertNil(failure)
            let shaped = GesSchemaValues.documentShapes(declaration, record, chosen: chosen)
            let text = try GesDocument(shaped).text()
            let syntax = GesDocumentReader.read(text)
            let rounds = 3000
            var lines: [String] = []

            func step(_ name: String, _ body: () throws -> Void) rethrows {
                for _ in 0..<300 { try body() }
                let start = ges_monotonic_nanoseconds()
                XCTAssertTrue(ges_allocation_begin())
                for _ in 0..<rounds { try body() }
                let sample = ges_allocation_end()
                let elapsed = ges_monotonic_nanoseconds() - start
                lines.append(
                    "\(name): \(format(Double(elapsed) / Double(rounds) / 1000)) µs, \(format(Double(sample.allocations) / Double(rounds))) allocations, \(format(Double(sample.bytes) / Double(rounds))) bytes"
                )
            }

            step("value check") { _ = GesSchemaValueCheck.failing(record.asMap!, declaration, type.names) }
            step("value shapes") { _ = GesSchemaValues.documentShapes(declaration, record, chosen: chosen) }
            try step("normalize, defaults") { _ = try GesSchemaValues.normalizeState(declaration, shaped, type.declarations, chosen: chosen, derive: false) }
            try step("normalize, computed") { _ = try GesSchemaValues.normalizeState(declaration, shaped, type.declarations, chosen: chosen, derive: true) }
            step("document answer: read syntax") { _ = GesDocumentReader.read(text) }
            try step("document answer: read values") { _ = try GesDocumentReading.read(syntax) }
            try step("document answer: check") { _ = try GesSchemaDocumentCheck.choosing(syntax, declaration, nil, names: type.names) }
            print("Resolve steps of one Record answer (Swift):\n" + lines.joined(separator: "\n"))
        #endif
    }

    private static let schemas = """
        schema :Vec as {
          x: :Number between -100000 and 100000 step 0.01
          y: :Number between -100000 and 100000 step 0.01
        }
        schema :Body as {
          position: :Vec
          speed: :Number between 0 and 100000 step 0.01
          heading: :Number between 0 and 360 step 0.01
          mass: :Number between 0 and 1000 step 0.01
          energy: :Number computed by speed * mass
        }
        handle @Bot of :Body with id :Number integer between 0 and 65535
        """

    private static let records = """
        record :Vec as { x: :Number default 0, y: :Number default 0 }
        record :Body as {
          position: :Vec default :Vec(x: 0, y: 0)
          speed: :Number default 0
          heading: :Number default 0
          mass: :Number default 2
          energy: :Number computed by speed * mass
        }
        """

    private func script(_ path: Path, handlers: Int, reads: Bool) -> String {
        var lines = ["module main"]
        let parameter: String
        switch path {
        case .external:
            parameter = "body as :XBody"
        case .resolver, .model:
            parameter = "body as @Bot"
        case .sparseResolver, .sparseModel:
            parameter = "body as @Part"
        case .unchanged:
            parameter = "body as @Rig"
        case .store:
            lines.append(Self.records)
            lines.append("handle @Bot of :Body with id :Number integer between 0 and 65535")
            lines.append(
                "on Write(x as :Number, y as :Number, speed as :Number, heading as :Number) { transaction { set @Bot(1).position to :Vec(x: x, y: y)\nset @Bot(1).speed to speed\nset @Bot(1).heading to heading } }"
            )
            parameter = "body as @Bot"
        case .argument:
            lines.append(Self.records)
            parameter = "body as :Body"
        }
        let read = path.sparse ? Self.sparseRead : Self.read
        lines.append("on Probe(\(parameter)) { \(read)\nemit Out(value: sum) }")
        for _ in 0..<handlers {
            lines.append(reads ? "on Read(\(parameter)) { \(read)\nif sum < 0 { emit Out(value: sum) } }" : "on Read(\(parameter)) { if 1 < 0 { emit Out(value: 0) } }")
        }
        return lines.joined(separator: "\n")
    }

    private struct Sample {
        var nanoseconds: UInt64
        var allocations: UInt64
        var bytes: UInt64
    }

    private func measure(_ path: Path, handlers: Int, reads: Bool) throws -> Sample {
        let builder = GesProgramBuilder()
        let hostBuilder = GameEventScriptHost.makeBuilder()
        let resolver = Resolver()
        let external = BodyValue()
        switch path {
        case .external:
            builder.withExternalTypeCatalog(Self.externalCatalog)
        case .resolver, .model:
            let set = try GesSchemaSet(parsing: Self.schemas)
            let bot = try XCTUnwrap(set.handleTypes.first { $0.name == "Bot" })
            builder.withHandleTypes(set.handleTypes, access: .unknown)
            if path == .model { BodyModel.hash = try XCTUnwrap(bot.resolved.state?.schema?.hash) }
            resolver.model = path == .model
            try hostBuilder.withHandleResolver(resolver, for: bot)
        case .sparseResolver, .sparseModel:
            let set = try GesSchemaSet(parsing: Self.partSchemas)
            let part = try XCTUnwrap(set.handleTypes.first { $0.name == "Part" })
            builder.withHandleTypes(set.handleTypes, access: .unknown)
            if path == .sparseModel { PartModel.hash = try XCTUnwrap(part.resolved.state?.schema?.hash) }
            resolver.part = path == .sparseModel
            resolver.sparse = true
            try hostBuilder.withHandleResolver(resolver, for: part)
        case .unchanged:
            let set = try GesSchemaSet(parsing: Self.rigSchemas)
            let rig = try XCTUnwrap(set.handleTypes.first { $0.name == "Rig" })
            builder.withHandleTypes(set.handleTypes, access: .unknown)
            BodyModel.hash = try XCTUnwrap(rig.resolved.state?.schema?.hash)
            resolver.revision = 1
            try hostBuilder.withHandleResolver(resolver, for: rig)
        case .store, .argument:
            break
        }
        let program = try builder.addScript(script(path, handlers: handlers, reads: reads)).compile()
        let host = try hostBuilder.build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)
        let handle = try GesHandle(typeName: path.sparse ? "Part" : path == .unchanged ? "Rig" : "Bot", id: .integer(1))
        var tick: Int64 = 0

        func argument() throws -> GesMessageArgument {
            switch path {
            case .external: try GesMessageArgument(name: "body", value: .external(external))
            case .resolver, .model, .sparseResolver, .sparseModel, .unchanged, .store: try GesMessageArgument(name: "body", value: .handle(handle))
            case .argument: try GesMessageArgument(name: "body", value: Self.body(tick: tick, energy: true))
            }
        }

        func frame(_ name: String) throws {
            tick += 1
            resolver.tick = tick
            external.tick = tick
            if path == .store {
                let state = Self.state(tick)
                let arguments = try [("x", state.x), ("y", state.y), ("speed", state.speed), ("heading", state.heading)].map { try GesMessageArgument(name: $0.0, value: .float($0.1)) }
                _ = try host.receive(GameEventScriptMessage(name: "Write", arguments: arguments))
            }
            _ = try host.receive(GameEventScriptMessage(name: name, arguments: [try argument()]))
            _ = try host.runToCompletion()
        }

        try frame("Probe")
        let state = Self.state(path == .unchanged ? 1 : tick)
        let expected = path.sparse ? state.speed + state.heading + state.x : state.x + state.y + state.speed + state.heading + state.speed * 2
        XCTAssertEqual(out.values, [expected], "\(path)")
        for _ in 0..<Self.warmupFrames { try frame("Read") }
        let start = ges_monotonic_nanoseconds()
        XCTAssertTrue(ges_allocation_begin())
        for _ in 0..<Self.measuredFrames { try frame("Read") }
        let sample = ges_allocation_end()
        let elapsed = ges_monotonic_nanoseconds() - start
        XCTAssertTrue(sample.valid)
        XCTAssertEqual(out.values.count, 1, "\(path)")
        return Sample(nanoseconds: elapsed, allocations: sample.allocations, bytes: sample.bytes)
    }

    private static func state(_ tick: Int64) -> (x: Double, y: Double, speed: Double, heading: Double) {
        (Double(tick % 1000), Double((tick * 3) % 1000), Double(tick % 100), Double(tick % 360))
    }

    // A resolver answers the stored fields and the host derives the computed one; a message argument is a value the host
    // builds without a constructor, so it carries the computed field itself.
    private static func body(tick: Int64, energy: Bool = false) -> GesValue {
        let state = state(tick)
        var fields: [(String, GesValue)] = [
            ("position", .record(typeName: "Vec", [("x", .float(state.x)), ("y", .float(state.y))])), ("speed", .float(state.speed)), ("heading", .float(state.heading)),
            ("mass", .float(2)),
        ]
        if energy { fields.append(("energy", .float(state.speed * 2))) }
        return .record(typeName: "Body", fields)
    }

    private func format(_ value: Double) -> String {
        let scaled = (value * 100).rounded() / 100
        return "\(scaled)"
    }

    private final class Resolver: GesHandleResolver {
        var tick: Int64 = 0
        var model = false
        var part = false
        var sparse = false
        // The revision of a static object: a call that holds it is answered unchanged.
        var revision: Int64?

        func resolve(_ call: GesHandleResolveCall) throws {
            if let revision {
                if call.heldVersion.kind == .integer, call.heldVersion.integerValue == revision {
                    try call.setUnchanged()
                } else {
                    try call.setState(BodyModel(tick: 1), version: .integer(revision))
                }
            } else if part {
                try call.setState(PartModel(tick: tick))
            } else if sparse {
                try call.setState(HostDataReadBenchmarkTests.partRecord(tick: tick))
            } else if model {
                try call.setState(BodyModel(tick: tick))
            } else {
                try call.setState(HostDataReadBenchmarkTests.body(tick: tick))
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }
    }

    // A model as generated code holds it: its value is the Record of every field, the computed one included.
    private struct BodyModel: GesModel {
        nonisolated(unsafe) static var hash: UInt64 = 0
        static let schemaName = "Body"
        static var schemaHash: UInt64 { hash }
        let tick: Int64

        init(tick: Int64) { self.tick = tick }

        // Nothing reads this model back.
        init(gesValue: GesValue) throws(GesWireError) { throw GesWireError(code: GesWireError.typeMismatch, path: "") }

        func toGesValue() -> GesValue { HostDataReadBenchmarkTests.body(tick: tick, energy: true) }

        func toStoredValue() -> GesValue { HostDataReadBenchmarkTests.body(tick: tick) }
    }

    // The stored fields of a part that are set: speed, heading and the first two slots.
    private static func partRecord(tick: Int64) -> GesValue {
        let state = state(tick)
        return .record(typeName: "Part", [("speed", .float(state.speed)), ("heading", .float(state.heading)), ("slot1", .float(state.x)), ("slot2", .float(state.y))])
    }

    // A model as generated code holds it: one value per field, the absent slots nothing, left out of its Record.
    private struct PartModel: GesModel {
        nonisolated(unsafe) static var hash: UInt64 = 0
        static let schemaName = "Part"
        static var schemaHash: UInt64 { hash }
        static let names = ["speed", "heading"] + (1...HostDataReadBenchmarkTests.slotCount).map { "slot\($0)" }
        static let absentable = Array(2..<(2 + HostDataReadBenchmarkTests.slotCount))
        let tick: Int64

        init(tick: Int64) { self.tick = tick }

        // Nothing reads this model back.
        init(gesValue: GesValue) throws(GesWireError) { throw GesWireError(code: GesWireError.typeMismatch, path: "") }

        func toGesValue() -> GesValue {
            let state = HostDataReadBenchmarkTests.state(tick)
            var values: [GesValue] = [.float(state.speed), .float(state.heading), .float(state.x), .float(state.y)]
            values.reserveCapacity(Self.names.count)
            while values.count < Self.names.count { values.append(.nothing) }
            return Self.present(values)
        }

        func toStoredValue() -> GesValue { toGesValue() }

        // The generated helper: the Record without its absent optional fields.
        private static func present(_ values: [GesValue]) -> GesValue {
            var absent = 0
            for index in absentable where values[index].isNothing { absent += 1 }
            if absent == 0 { return .record(typeName: "Part", keys: names, values: values) }
            var keys: [String] = []
            var kept: [GesValue] = []
            keys.reserveCapacity(values.count - absent)
            kept.reserveCapacity(values.count - absent)
            var next = 0
            for index in values.indices {
                if next < absentable.count, absentable[next] == index {
                    next += 1
                    if values[index].isNothing { continue }
                }
                keys.append(names[index])
                kept.append(values[index])
            }
            return .record(typeName: "Part", keys: keys, values: kept)
        }
    }

    private final class VecValue: GesExternalValue {
        nonisolated(unsafe) static let definition = try! GesExternalTypeDefinition(name: "XVec", fields: [.init(name: "x", kind: .float), .init(name: "y", kind: .float)], constructors: [])
        var x = 0.0
        var y = 0.0

        var definition: GesExternalTypeDefinition { Self.definition }

        func field(_ name: String) throws -> GesValue? {
            switch name {
            case "x": .float(x)
            case "y": .float(y)
            default: nil
            }
        }
    }

    // The getters read the host's current object; the computed field is a getter too.
    private final class BodyValue: GesExternalValue {
        nonisolated(unsafe) static let definition = try! GesExternalTypeDefinition(
            name: "XBody",
            fields: [
                .init(name: "position", typeName: "XVec"), .init(name: "speed", kind: .float), .init(name: "heading", kind: .float), .init(name: "mass", kind: .float),
                .init(name: "energy", kind: .float),
            ],
            constructors: []
        )
        let position = VecValue()
        var tick: Int64 = 0 {
            didSet {
                let state = HostDataReadBenchmarkTests.state(tick)
                position.x = state.x
                position.y = state.y
                speed = state.speed
                heading = state.heading
            }
        }

        var speed = 0.0
        var heading = 0.0
        let mass = 2.0

        var definition: GesExternalTypeDefinition { Self.definition }

        func field(_ name: String) throws -> GesValue? {
            switch name {
            case "position": .external(position)
            case "speed": .float(speed)
            case "heading": .float(heading)
            case "mass": .float(mass)
            case "energy": .float(speed * mass)
            default: nil
            }
        }
    }

    private final class Out: GesNativeMessageHandler {
        var values: [Double] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { values.append(message.arguments.getAsNumber(0)) }
    }
}
