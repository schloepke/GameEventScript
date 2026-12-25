// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Compiler) @_spi(Network) import GameEventScriptRuntime

/// The streaming content hash writer against the content hash by its definition (normalize, product JSON tree, text,
/// SHA-256): every state the definition hashes gives the same hash without the writer giving up, and every state it rejects
/// makes the writer give up, so the public hash reports the same failure. The shared corpus pins the vectors of both ports.
/// Mirrors the C# tests (GesContentHashTests).
final class ContentHashTests: XCTestCase {
    static let set = try! GesSchemaSet(
        parsing: """
            schema :Bound as { low: :Number integer between 0 and 9, high: :Number integer between 0 and 9 }
            schema :Ring as { radius: :Quantity(m), label: :Text max 16 optional }
            abstract schema :Named as { name: :Text max 16 }
            schema :Badge as { with :Named, rank: :Number integer between 0 and 9 default 1 }
            schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
            handle @Target of :Contact with id :Number integer between 0 and 65535
            schema :Probe as {
              zeta: :Text max 64
              alpha: :Number
              armed: :Boolean default false
              level: :Number default 3
              copy: :Number default level
              share: :Percentage optional
              spot: :Point(m) optional
              drift: :Vector(m/s) optional
              inner: :Bound optional
              shape: :Bound | :Ring optional
              badge: :Badge optional
              bounds: :List(:Bound) max 8 optional
              nested: :List(:List(:Bound) max 4) max 4 optional
              rings: :Map(@Target → :Ring) max 8 optional
              targets: :Map(@Target → :Bound) max 4 optional
              cells: :List(:Number integer between 0 and 3) exactly 3 default 2
              target: @Target optional
              free: :Text max 999 optional
              more: :Text max 999 optional
            }
            handle @Probed of :Probe with id :Number integer between 0 and 65535 versioned by hash(#ges)
            projection :ProbeView of :Probe as { alpha, inner, rings, free }
            """
    )
    static let probed = try! set.handleType("Probed")

    private static func bound(_ low: Int64, _ high: Int64) -> GesValue { .record(typeName: "Bound", [("low", .integer(low)), ("high", .integer(high))]) }

    private static func target(_ id: Int64) -> GesHandle { try! GesHandle(typeName: "Target", id: .integer(id)) }

    private static func probe(_ fields: [(key: String, value: GesValue)] = []) -> GesValue {
        .record(typeName: "Probe", [("zeta", .text("z")), ("alpha", .integer(1))] + fields)
    }

    func testTheWriterHashesTheStatesOfTheSchemaAsTheDefinition() throws {
        var states: [GesValue] = [
            Self.probe(),
            Self.probe([("armed", .boolean(true)), ("level", .float(0.1)), ("copy", .nothing)]),
            Self.probe([
                ("share", .percentage(0.375)), ("spot", .point(x: 1e16, y: 1e17, z: 1.5e-5, unit: .meter)),
                ("drift", .vector(x: -0.0, y: Double.leastNonzeroMagnitude, z: 123456789.125, unit: .meterPerSecond)),
            ]),
            Self.probe([
                ("inner", Self.bound(1, 2)),
                ("shape", .record(typeName: "Ring", [("radius", .float(2.5, unit: .meter)), ("label", .text("o\"k\\")), ("extra", .integer(9))])),
            ]),
            Self.probe([("shape", Self.bound(3, 4)), ("badge", .record(typeName: "Badge", [("name", .text("Ann"))]))]),
            Self.probe([("inner", .record(typeName: "Named", [("name", .text("abstract"))])), ("badge", .record(typeName: "Badge", [("name", .text("B")), ("rank", .integer(4))]))]),
            Self.probe([
                ("bounds", .list([Self.bound(1, 2), .map([("low", .integer(5))]), .nothing])),
                ("nested", .list([.list([Self.bound(0, 1)]), .list([])])),
            ]),
            Self.probe([
                (
                    "rings",
                    .map([
                        ("zz", .record(typeName: "Ring", [("radius", .integer(1, unit: .meter))])), ("Äpfel", .map([("radius", .integer(2, unit: .meter))])),
                        ("a", .record(typeName: "Ring", [("radius", .integer(3, unit: .meter)), ("label", .text("\u{1}\u{1f}\u{7f}\u{2028}😀"))])),
                    ])
                )
            ]),
            Self.probe([
                (
                    "rings",
                    try .map(
                        keyValues: [.handle(Self.target(3)), .text("text key"), .handle(Self.target(1))],
                        values: [.record(typeName: "Ring", [("radius", .integer(1, unit: .meter))]), .map([("radius", .float(0.5, unit: .meter))]), .integer(4)]
                    )
                )
            ]),
            Self.probe([("targets", try .map(keyValues: [.handle(Self.target(9)), .handle(Self.target(2))], values: [Self.bound(1, 1), Self.bound(2, 2)]))]),
            Self.probe([("cells", .list([.integer(1)])), ("target", .handle(Self.target(65535)))]),
            Self.probe([("cells", .list([.integer(1), .integer(2), .integer(3), .integer(0)]))]),
            Self.probe([("zeta", .text("𝄞 \t\n\r \" \\ / é ß 漢字"))]),
            .map([("zeta", .text("map")), ("alpha", .float(-1.5e-300)), ("undeclared", .integer(4))]),
            Self.probe([("inner", .record(typeName: "Other", [("low", .integer(1)), ("high", .integer(2))]))]),
            Self.probe([("shape", .record(typeName: "Unknown", [("radius", .integer(1))]))]),
        ]
        var random = Generator(seed: 7)
        for _ in 0..<400 { states.append(Self.probe([("free", Self.value(&random, 0))])) }
        random = Generator(seed: 11)
        for _ in 0..<400 {
            let value = Self.value(&random, 0)
            states.append(Self.probe([("more", value), ("free", .list([value, value]))]))
        }
        let hashed = states.filter { assertSame($0) }.count
        // Wire errors make some of them fail.
        XCTAssertGreaterThan(hashed, states.count * 3 / 4)
        // Values other than Records where only Records fit fail, Records normalize.
        random = Generator(seed: 13)
        var records = 0
        for _ in 0..<300 {
            let value = Self.value(&random, 0)
            if assertSame(Self.probe([("shape", value), ("bounds", .list([value]))])) { records += 1 }
        }
        XCTAssertGreaterThan(records, 10)
    }

    func testTheWriterReadsLazyRecordsAsTheirFullMaps() throws {
        let bound = Self.lazy("Bound", [("low", .integer(1)), ("high", .integer(2))])
        let state = Self.lazy(
            "Probe",
            [
                ("zeta", .text("lazy")), ("alpha", .float(0.25)), ("level", .nothing), ("inner", bound), ("bounds", .list([bound, Self.bound(3, 4)])),
                ("free", Self.lazy("Loose", [("b", .text("x")), ("a", .integer(3)), ("c", .nothing)])), ("target", .handle(Self.target(4))),
                ("spot", .point(x: 1, y: 2, z: 3, unit: .meter)),
            ]
        )
        XCTAssertTrue(assertSame(state))
        let schema = Self.probed.resolved.state!
        let hash = GesContentHashWriter.tryHash(schema, state, Self.probed.declarations)
        let map = state.asMap!
        let eager = GesValue.record(typeName: "Probe", keys: (0..<map.length).map { map.key(at: $0) }, values: (0..<map.length).map { map.value(at: $0) })
        XCTAssertEqual(hash, GesContentHashWriter.tryHash(schema, eager, Self.probed.declarations))
    }

    func testProjectionsHashAsTheDefinition() throws {
        let projection = try Self.set.schema("ProbeView")
        var random = Generator(seed: 3)
        for _ in 0..<100 {
            let state = Self.probe([("free", Self.value(&random, 0)), ("inner", Self.bound(1, 2))])
            let projected = try GesSchemaValues.project(projection, state: state)
            let expected = Self.outcome { try GesSchemaValues.jsonContentHash(projection.declaration, projected, Self.probed.declarations, Self.probed.names) }
            XCTAssertEqual(expected, Self.outcome { try GesSchemaValues.contentHash(Self.probed, projection: projection, state: state)! })
        }
    }

    func testTheWriterGivesUpWhereTheDefinitionFails() throws {
        let failing: [GesValue] = [
            .record(typeName: "Probe", [("alpha", .integer(1))]),
            Self.probe([("inner", .integer(3))]),
            Self.probe([("free", .record(typeName: "lowercase", [("a", .integer(1))]))]),
            .text("no record"),
        ]
        let schema = Self.probed.resolved.state!
        for state in failing {
            let expected = Self.outcome { try GesSchemaValues.jsonContentHash(schema, state, Self.probed.declarations, Self.probed.names) }
            XCTAssertTrue(expected.hasPrefix("error "), expected)
            XCTAssertNil(GesContentHashWriter.tryHash(schema, state, Self.probed.declarations))
            XCTAssertEqual(expected, Self.outcome { try GesSchemaValues.contentHash(Self.probed, state: state) })
        }
    }

    func testTheWriterKeepsTheResourceLimitsOfTheDefinition() throws {
        // JSON values: Dice rolls add one each without a codec value.
        var outcomes = Set<Bool>()
        let rolls = 524_288 - (try Self.jsonItems(Self.probe([("free", .dice([]))])))
        for count in (rolls - 1)...(rolls + 1) { outcomes.insert(assertSame(Self.probe([("free", .dice(Array(repeating: 1, count: count)))]))) }
        XCTAssertEqual(outcomes, [true, false])
        // Codec values: the Probe, its six other values and the free List hold 11 before the elements.
        outcomes = []
        for count in 65524...65527 { outcomes.insert(assertSame(Self.probe([("free", .list(Array(repeating: .integer(1), count: count)))]))) }
        XCTAssertEqual(outcomes, [true, false])
        // The text may be 4 MiB UTF-16 code units long, escapes and surrogate pairs included.
        let room = 4_194_304 - (try Self.jsonLength(Self.probe([("free", .text(""))]))) - 1
        for (unit, width) in [("a", 1), ("\\", 2), ("😀", 2), ("\u{1}", 6)] {
            outcomes = []
            for count in (room / width - 1)...(room / width + 2) {
                outcomes.insert(assertSame(Self.probe([("free", .text(String(repeating: unit, count: count)))])))
            }
            XCTAssertEqual(outcomes, [true, false], unit)
        }
        // Nesting up to and beyond the codec's depth of 64.
        var deep = GesValue.integer(1)
        for _ in 0..<70 {
            deep = .list([deep])
            assertSame(Self.probe([("free", deep)]))
        }
    }

    func testAModelAnswersPassedContentHashIsTrustedUnlessTheHostChecksModels() throws {
        let state = Self.probe([("inner", Self.bound(1, 2))])
        let hash = GesValue.bytes(try GesSchemaValues.contentHash(Self.probed, state: state).bytes)
        let other = GesValue.bytes(Array(repeating: 0, count: 32))
        let model = ProbeModel(gesValue: state)
        let handle = try GesHandle(typeName: "Probed", id: .integer(5))
        let view = try Self.set.schema("ProbeView")
        for checks in [false, true] {
            // The passed hash of the state is the version either way.
            var call = GesHandleResolveCall(handle: handle, handleType: Self.probed)
            try call.setState(model, version: hash)
            XCTAssertEqual(hash, try GesHandleStates.check(Self.probed, call, modelChecks: checks).version)
            // Another one is trusted without model checks and fails with them.
            call = GesHandleResolveCall(handle: handle, handleType: Self.probed)
            try call.setState(model, version: other)
            if !checks {
                XCTAssertEqual(other, try GesHandleStates.check(Self.probed, call, modelChecks: checks).version)
            } else {
                XCTAssertThrowsError(try GesHandleStates.check(Self.probed, call, modelChecks: checks)) { error in
                    XCTAssertEqual((error as? GesRuntimeError)?.diagnostic.code, GesDiagnosticCodes.runtimeHandleVersionMismatch)
                }
            }
            // A projected view of a trusted state is still hashed.
            call = GesHandleResolveCall(handle: try handle.withProjection("ProbeView"), handleType: Self.probed, projection: view)
            try call.setState(model, version: checks ? hash : other)
            let viewed = try GesHandleStates.check(Self.probed, call, modelChecks: checks)
            XCTAssertEqual(GesValue.bytes(try GesSchemaValues.contentHash(Self.probed, projection: view, state: state)!.bytes), viewed.version)
        }
    }

    /// A hand-written model of a state, as generated models are.
    private struct ProbeModel: GesModel {
        static var schemaName: String { "Probe" }
        static var schemaHash: UInt64 { try! ContentHashTests.set.schema("Probe").hash }
        let state: GesValue

        init(gesValue: GesValue) { state = gesValue }

        func toGesValue() -> GesValue { state }

        func toStoredValue() -> GesValue { state }
    }

    /// Asserts that the writer hashes a state as the definition does, or gives up where it fails; returns whether it hashed.
    @discardableResult
    private func assertSame(_ state: GesValue, file: StaticString = #filePath, line: UInt = #line) -> Bool {
        let schema = Self.probed.resolved.state!
        let expected = Self.outcome { try GesSchemaValues.jsonContentHash(schema, state, Self.probed.declarations, Self.probed.names) }
        let written = GesContentHashWriter.tryHash(schema, state, Self.probed.declarations)
        if expected.hasPrefix("error ") {
            XCTAssertNil(written, expected, file: file, line: line)
        } else {
            XCTAssertEqual(expected, written?.description, file: file, line: line)
        }
        XCTAssertEqual(expected, Self.outcome { try GesSchemaValues.contentHash(Self.probed, state: state) }, file: file, line: line)
        return written != nil
    }

    private static func outcome(_ hash: () throws -> GesHash32) -> String {
        do { return try hash().description } catch { return "error \(error)" }
    }

    /// The JSON values and the text length of a state's content hash input by its definition.
    private static func json(_ state: GesValue) throws -> GesValue {
        try GesMessageJsonCodec().encode(try GesSchemaValues.normalizeState(probed.resolved.state!, state, probed.declarations), 0)
    }

    private static func jsonItems(_ state: GesValue) throws -> Int { count(try json(state)) }

    private static func count(_ json: GesValue) -> Int {
        var count = 1
        if json.kind == .list { for item in json.asList { count += Self.count(item) } }
        if json.kind == .map { for index in 0..<json.asMap!.length { count += Self.count(json.asMap!.value(at: index)) } }
        return count
    }

    private static func jsonLength(_ state: GesValue) throws -> Int { try GesJson.write(try json(state)).utf16.count }

    /// SplitMix64: values of every kind from a fixed seed.
    private struct Generator {
        var state: UInt64

        init(seed: UInt64) { state = seed }

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }

        mutating func below(_ bound: Int) -> Int { Int(next() % UInt64(bound)) }

        mutating func unit() -> Double { Double(next() >> 11) / Double(1 << 53) }
    }

    private static let doubles: [Double] = [
        0.1, -0.0, Double.leastNonzeroMagnitude, Double.greatestFiniteMagnitude, -Double.greatestFiniteMagnitude, 1e15, 1e16, 1e17, 1e21, 1e-4, 1e-5,
        1e-7, 123_456_789_012_345_680, 0.30000000000000004, .nan, .infinity, -.infinity, 5e-324, 2.5, -7.75e-310,
    ]
    private static let longs: [Int64] = [0, 1, -1, .max, .min, 9_007_199_254_740_993, 42]
    private static let texts = ["", "a", "\"", "\\", "\u{0}", "\u{1f}", "\u{7f}", "é", "€", "😀", "𝄞x", "\u{2028}\u{2029}", "tab\tnew\nline", "Ünïcödé", "a\"b\\c/d"]

    private static func someUnit(_ random: inout Generator) -> GesQuantityUnit {
        let units: [GesQuantityUnit] = [.none, .none, .meter, .second, .degree, .meterPerSecond, .kilogram, .newton, .joule, .degreePerSecond]
        return units[random.below(units.count)]
    }

    /// Values of every kind product JSON writes, with edge cases of numbers, text and key order.
    private static func value(_ random: inout Generator, _ depth: Int) -> GesValue {
        switch random.below(depth > 3 ? 12 : 21) {
        case 0: return .nothing
        case 1: return .integer(longs[random.below(longs.count)], unit: someUnit(&random))
        case 2: return .float(random.below(3) == 0 ? Double(bitPattern: random.next()) : doubles[random.below(doubles.count)], unit: someUnit(&random))
        case 3: return .percentage(doubles[random.below(doubles.count)])
        case 4: return .boolean(random.below(2) == 0)
        case 5: return .text(texts[random.below(texts.count)] + texts[random.below(texts.count)])
        case 6: return try! .tag(random.below(2) == 0 ? "aimed" : "x1")
        case 7:
            return random.below(2) == 0
                ? .point(x: doubles[random.below(doubles.count)], y: random.unit(), z: -random.unit(), unit: someUnit(&random))
                : .vector(x: random.unit() * 1e20, y: doubles[random.below(doubles.count)], z: 0, unit: someUnit(&random))
        case 8: return .dice((0..<random.below(4)).map { _ in Int32(1 + random.below(20)) }.sorted(by: >))
        case 9: return .bytes((0..<random.below(7)).map { _ in UInt8(random.below(256)) })
        case 10: return random.below(2) == 0 ? .integerRange(from: longs[random.below(longs.count)], to: Int64(random.below(100)), step: Int64(1 + random.below(5))) : .floatRange(from: 0.5, to: 2.25, step: 0.25)
        case 11:
            switch random.below(3) {
            case 0: return .handle(target(Int64(random.below(10))))
            case 1: return .handle(try! GesHandle(typeName: "Unit", id: .text("u\"1"), version: .bytes(Array(repeating: 0, count: 32))))
            default: return .handle(try! GesHandle(typeName: "Log", keyedBy: GesHandle(typeName: "Drone", id: .integer(3)), part: .integer(Int64(random.below(4))), version: .integer(7)))
            }
        case 12: return .list((0..<random.below(4)).map { _ in value(&random, depth + 1) })
        case 13:
            var keys: [String] = []
            for _ in 0..<random.below(5) {
                let key = texts[random.below(texts.count)] + String(random.below(3))
                if !keys.contains(where: { GesText.scalarEqual($0, key) }) { keys.append(key) }
            }
            return .map(keys: keys, values: keys.map { _ in value(&random, depth + 1) })
        case 14:
            var keys: [GesValue] = []
            for _ in 0..<random.below(4) {
                let key = GesValue.handle(target(Int64(random.below(5))))
                if !keys.contains(key) { keys.append(key) }
            }
            keys.append(.text("k"))
            return try! .map(keyValues: keys, values: keys.map { _ in value(&random, depth + 1) })
        case 15:
            return .record(
                typeName: random.below(2) == 0 ? "Bound" : "Loose_Type",
                [("low", value(&random, depth + 1)), ("b", value(&random, depth + 1)), ("Ä", .integer(1))]
            )
        case 16: return lazy(random.below(2) == 0 ? "Bound" : "Ring", [("low", value(&random, depth + 1)), ("radius", value(&random, depth + 1)), ("high", .nothing)])
        case 17: return .series(GesSeriesValue(signatureID: random.below(2) == 0 ? "fibonacci" : "factorial", offset: Int64(random.below(5))))
        case 18:
            return random.below(2) == 0
                ? .handler(try! GesMessageSignature(name: "Seen", parameters: ["target", "_"]))
                : try! .handlerSet([GesMessageSignature(name: "Seen", parameters: ["a"]), GesMessageSignature(name: "Gone")])
        case 19: return .type(try! GesTypeReference(parsing: random.below(2) == 0 ? ":Number" : ":List(:Quantity(m))"))
        default:
            return .message(try! GameEventScriptMessage(name: "Seen", arguments: [.init(name: "target", value: value(&random, depth + 1)), .init(name: "_", value: .integer(2))], tags: ["urgent", "x"]))
        }
    }

    private static func lazy(_ name: String, _ fields: [(name: String, value: GesValue)]) -> GesValue { try! .record(Source(name, fields)) }

    /// A lazy Record over fixed values; absent fields give Nothing.
    private final class Source: GesRecordSource {
        let shape: GesRecordShape
        let presentFieldCount: Int
        private let values: [GesValue]

        init(_ name: String, _ fields: [(name: String, value: GesValue)]) {
            shape = try! GesRecordShape(
                typeName: name,
                fieldNames: fields.map(\.name),
                fieldKinds: fields.map {
                    switch $0.value.kind {
                    case .list, .map, .record, .message: .nested
                    case .handle: .handle
                    default: .cached
                    }
                }
            )
            presentFieldCount = fields.filter { !$0.value.isNothing }.count
            values = fields.map(\.value)
        }

        func field(_ index: Int) -> GesValue { values[index] }
    }
}
