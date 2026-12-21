// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
@_spi(Network) import GameEventScriptRuntime
import XCTest

// What the portable cases of network/trimmed-text.md cannot show: the pass over encoded records against an independent oracle
// on random and broken bytes, operations without a change, and the counters of a connection (specs/Network.md#trimmed-text).
final class NetworkTrimTests: XCTestCase {
    private static let source = """
        handle @Thing with id :Text max 6
        handle @Part keyed by @Thing with part :Text max 6
        type :Code as :Text max 8 untrimmed
        schema :Inner as {
          flag: :Boolean
          name: :Text max 9
          raw: :Text max 9 untrimmed
          note: :Text max 9 optional
          thing: @Thing optional
          part: @Part optional
          code: :Tag max 8 optional
          data: :Bytes max 4
        }
        schema :Tree as { label: :Text max 6, children: :List(:Tree) max 2 depth 3 }
        schema :Pair as { left: :Text max 5, right: :Text max 5 }
        wire schema :Everything as {
          flag: :Boolean
          speed: :Number between -10 and 10 step 0.1
          inner: :Inner
          free: :Number
          tree: :Tree
          choice: :Text max 7 | :Number integer between 0 and 9 | :Pair | :Nothing
          coded: :Code
          words: :List(:Text max 5) max 4
          numbers: :List(:Number integer between 0 and 6) max 5
          both: :List(:Pair | :Text max 4) exactly 2
          map: :Map(@Thing → :Text max 5) max 3
          tail: :Text max 70
          last: :Number integer between 0 and 7
        }
        wire message Say(bit: :Boolean, text: :Text max 12, inner: :Inner optional) tags (#loud, #near)
        wire message Stop()
        wire messages Commands(session: :Number integer between 0 and 7, title: :Text max 10) as (Say, Stop)
        """

    private static let edges = [
        "", " ", "\t", "\n", "\r\n", "\u{0B}", "\u{0C}", "\u{85}", "\u{A0}", "\u{1680}", "\u{2000}", "\u{200A}", "\u{2028}", "\u{2029}", "\u{202F}", "\u{205F}", "\u{3000}", "\u{200B}", "\u{FEFF}",
        "\u{180E}", "é", "à", "Ā", "\u{2020}", "\u{3001}", "😀", "a",
    ]

    private static let white = Set("\t\n\u{0B}\u{0C}\r \u{85}\u{A0}\u{1680}\u{2000}\u{2001}\u{2002}\u{2003}\u{2004}\u{2005}\u{2006}\u{2007}\u{2008}\u{2009}\u{200A}\u{2028}\u{2029}\u{202F}\u{205F}\u{3000}".unicodeScalars)

    func testATrimmedPayloadIsTheEncodingOfTheTrimmedValue() throws {
        for (root, seed) in [("Everything", UInt64(11)), ("Commands", 12)] {
            let schema = try GesSchemaSet(parsing: Self.source).schema(root).bind()
            var random = SeededGenerator(seed)
            var buffer = UnsafeMutableRawBufferPointer(start: nil, count: 0)
            defer { buffer.deallocate() }
            var trimmed = 0
            for round in 0..<3_000 {
                let value = try root == "Commands" ? command(&random) : everything(&random)
                // Whatever follows the record stays.
                let rest = (0..<round % 4).map { _ in UInt8.random(in: 0...255, using: &random) }
                let data = try GesSchemaValues.encode(schema, value) + rest
                let expected = try GesSchemaValues.encode(schema, Self.trim(value)) + rest
                guard let result = data.withUnsafeBytes({ GesSchemaTrim.payload(schema, $0, into: &buffer).map(Array.init) }) else {
                    XCTAssertEqual(expected, data, "\(round)")
                    continue
                }
                XCTAssertEqual(expected, result, "\(round)")
                XCTAssertNotEqual(data, result, "\(round)")
                trimmed += 1
                // Trimming twice equals trimming once.
                XCTAssertNil(result.withUnsafeBytes { GesSchemaTrim.payload(schema, $0, into: &buffer).map(Array.init) })
            }
            XCTAssertGreaterThan(trimmed, 750)
        }
    }

    func testBrokenPayloadsFailAsBefore() throws {
        for (root, seed) in [("Everything", UInt64(21)), ("Commands", 22)] {
            let schema = try GesSchemaSet(parsing: Self.source).schema(root).bind()
            var random = SeededGenerator(seed)
            var buffer = UnsafeMutableRawBufferPointer(start: nil, count: 0)
            defer { buffer.deallocate() }
            var failed = 0
            for round in 0..<8_000 {
                var data = try GesSchemaValues.encode(schema, root == "Commands" ? command(&random) : everything(&random))
                if round % 5 == 0 { data = data.map { _ in UInt8.random(in: 0...255, using: &random) } }
                for _ in 0..<Int.random(in: 0..<4, using: &random) where !data.isEmpty { data[Int.random(in: 0..<data.count, using: &random)] ^= 1 << UInt8.random(in: 0..<8, using: &random) }
                if Int.random(in: 0..<3, using: &random) == 0 { data = Array(data.prefix(Int.random(in: 0...data.count, using: &random))) }
                let result = data.withUnsafeBytes { GesSchemaTrim.payload(schema, $0, into: &buffer).map(Array.init) }
                do {
                    let decoded = try GesSchemaValues.decode(schema, data)
                    XCTAssertEqual(try GesSchemaValues.encode(schema, Self.trim(decoded.value)) + data[decoded.byteCount...], result ?? data, "\(round)")
                } catch let error as GesWireError {
                    failed += 1
                    // Only a Map out of order, an error of its values, may be trimmed before its reader finds it.
                    guard let result else { continue }
                    XCTAssertEqual(error.code, GesWireError.invalidKeyOrder, "\(round)")
                    XCTAssertThrowsError(try GesSchemaValues.decode(schema, result)) {
                        XCTAssertEqual(($0 as? GesWireError)?.code, error.code)
                        XCTAssertEqual(($0 as? GesWireError)?.path, error.path)
                    }
                }
            }
            XCTAssertGreaterThan(failed, 700)
        }
    }

    func testOperandsAreTrimmedAsTheStateDeclaresThem() throws {
        let type = try GesSchemaSet(
            parsing: """
                schema :Step as { name: :Text max 8, raw: :Text max 8 untrimmed }
                schema :Other as { title: :Text max 8 }
                schema :State as {
                  name: :Text max 8, steps: :List(:Step) max 4, any: :Step | :Other | :Text max 8 optional, free: :Map optional, names: :Map(@Thing → :Text max 8) max 4 optional
                }
                handle @Thing of :State with id :Text max 8
                """
        ).handleTypes[0]
        let entry = try GesHandle(typeName: "Thing", id: .text(" a"))

        func record(_ name: String, _ fields: [(key: String, value: GesValue)]) -> GesValue { .record(typeName: name, fields) }

        func step(_ name: String) -> GesValue { record("Step", [("name", .text(name)), ("raw", .text(" r "))]) }

        func check(_ path: String?, _ operand: GesValue, _ expected: GesValue, _ verb: GesChangeVerb = .set) throws {
            let operation = try GesChangeOperation(verb: verb, typeName: "Thing", entry: entry, path: path, operand: operand)
            let trimmed = GesChangeCheck.trimmed(type, operation)
            XCTAssertEqual(trimmed.operand, expected, path ?? "-")
            XCTAssertEqual(trimmed.path, operation.path)
            XCTAssertEqual(trimmed.verb, operation.verb)
            XCTAssertEqual(trimmed.entry?.description, operation.entry?.description)
        }

        func same(_ path: String?, _ operand: GesValue) throws { try check(path, operand, operand) }

        func names(_ name: String) throws -> GesValue { try .map(keyValues: [.handle(entry)], values: [.text(name)]) }

        try same("name", .text("a b"))
        try same("name", .integer(1))
        try same("steps[1].raw", .text(" a "))
        try same("nothing", .text(" a "))
        try same("name.a", .text(" a "))
        try same("free", .map([("a", .text(" a "))]))
        try same("any", record("Third", [("title", .text(" a "))]))
        try same("any", .map([("title", .text(" a ")), ("more", .nothing)]))
        try same(nil, record("Other", [("name", .text(" a "))]))
        try check("name", .text(" a b\n"), .text("a b"))
        try check("steps[1].name", .text(" "), .text(""))
        try check("steps", step(" b"), step("b"), .append)
        try check("steps", .list([step("a"), step("b ")]), .list([step("a"), step("b")]))
        try check("any", .map([("title", .text(" a "))]), .map([("title", .text("a"))]))
        try check("any", step(" b "), step("b"))
        try check("any", .text(" b "), .text("b"))
        try check("names", names("a "), names("a"))
        try check(nil, .map([("names", names(" b")), ("name", .text("c"))]), .map([("names", names("b")), ("name", .text("c"))]))
        try check(nil, record("State", [("name", .text("n ")), ("steps", .list([step("a ")]))]), record("State", [("name", .text("n")), ("steps", .list([step("a")]))]))
    }

    // The pending bytes count the trimmed length, when an event is added and when it leaves; an error of one byte for a message
    // would close the connection long before the last round.
    func testALongSessionKeepsItsPendingBytes() throws {
        let source = """
            wire schema :Upload as { name: :Text max 30, body: :Text max 601 }
            wire message Say(text: :Text max 40)
            network :Game as {
              trim text from client
              client sends Say reliable
              client sends :Upload bulk
            }
            """
        let network = try GesSchemaSet(parsing: source).network("Game").bind()
        var options = GesNetworkOptions()
        options.clientSecurity = .unencrypted
        options.serverSecurity = .unencrypted
        options.maxPendingReceiveBytes = 2048
        let client = try GesNetworkConnection.makeClient(network: network, now: 0, options: options)
        let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: options)
        let loop = try GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 0, jitterMicroseconds: 0)
        try loop.advance(0)
        XCTAssertEqual(server.nextEvent().kind, .connecting)
        try server.accept()
        try loop.advance(0)
        let say = try GesSchemaValues.encode(network.roots[0], .message(try GameEventScriptMessage(name: "Say", arguments: [GesMessageArgument(name: "text", value: .text(" Hold the bridge\n"))])))
        let body = GesValue.text("  " + String(repeating: "x", count: 500) + "  ")
        let upload = try GesSchemaValues.encode(network.roots[1], .record(typeName: "Upload", [("name", .text("Iron Wolf")), ("body", body)]))
        var received = 0
        for round in 1...1_500 {
            XCTAssertEqual(client.send(route: 0, payload: say), .queued)
            XCTAssertEqual(client.send(route: 1, payload: upload), .queued)
            try loop.advance(Int64(round) * 16_667)
            while true {
                let event = server.nextEvent()
                if event.kind == .none { break }
                received += event.payload.count
            }
            while client.nextEvent().kind != .none {}
        }
        XCTAssertEqual(server.state, .connected)
        XCTAssertEqual(received, 1_500 * (say.count - 2 + upload.count - 4))
    }

    private struct SeededGenerator: RandomNumberGenerator {
        private var state: UInt64

        init(_ seed: UInt64) { state = seed }

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var value = state
            value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
            value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
            return value ^ (value >> 31)
        }
    }

    private func word(_ random: inout SeededGenerator, _ bytes: Int) -> String {
        let middle = ["", "x y", "ü"][Int.random(in: 0..<3, using: &random)]
        var text = (Self.edges.randomElement(using: &random)! + middle + Self.edges.randomElement(using: &random)!).unicodeScalars
        while String(text).utf8.count > bytes { text.removeFirst() }
        return String(text)
    }

    private func text(_ random: inout SeededGenerator, _ bytes: Int) -> GesValue { .text(word(&random, bytes)) }

    private func thing(_ random: inout SeededGenerator) throws -> GesHandle { try GesHandle(typeName: "Thing", id: text(&random, 6)) }

    private func inner(_ random: inout SeededGenerator) throws -> GesValue {
        var data = (0..<Int.random(in: 0..<5, using: &random)).map { _ in UInt8.random(in: 0...255, using: &random) }
        if !data.isEmpty { data[0] = 0x20 }
        var fields: [(key: String, value: GesValue)] = [
            ("flag", .boolean(Bool.random(using: &random))), ("name", text(&random, 9)), ("raw", text(&random, 9)), ("data", .bytes(data)),
        ]
        if Bool.random(using: &random) { fields.append(("note", text(&random, 9))) }
        if Bool.random(using: &random) { fields.append(("thing", .handle(try thing(&random)))) }
        if Bool.random(using: &random) { fields.append(("part", .handle(try GesHandle(typeName: "Part", keyedBy: thing(&random), part: text(&random, 6))))) }
        if Bool.random(using: &random) { fields.append(("code", try .tag("red"))) }
        return .record(typeName: "Inner", fields)
    }

    private func tree(_ random: inout SeededGenerator, _ depth: Int) -> GesValue {
        var children: [GesValue] = []
        for _ in 0..<(depth == 2 ? 0 : Int.random(in: 0..<3, using: &random)) { children.append(tree(&random, depth + 1)) }
        return .record(typeName: "Tree", [("label", text(&random, 6)), ("children", .list(children))])
    }

    private func pair(_ random: inout SeededGenerator) -> GesValue { .record(typeName: "Pair", [("left", text(&random, 5)), ("right", text(&random, 5))]) }

    private func either(_ random: inout SeededGenerator) -> GesValue { Bool.random(using: &random) ? pair(&random) : text(&random, 4) }

    private func everything(_ random: inout SeededGenerator) throws -> GesValue {
        let keys = try [" a", "a", "b "].prefix(Int.random(in: 0..<4, using: &random)).map { GesValue.handle(try GesHandle(typeName: "Thing", id: .text($0))) }
        var names: [GesValue] = []
        for _ in keys { names.append(text(&random, 5)) }
        var words: [GesValue] = []
        for _ in 0..<Int.random(in: 0..<5, using: &random) { words.append(text(&random, 5)) }
        let numbers = (0..<Int.random(in: 0..<6, using: &random)).map { _ in GesValue.integer(Int64.random(in: 0..<7, using: &random)) }
        let choice: GesValue
        switch Int.random(in: 0..<4, using: &random) {
        case 0: choice = text(&random, 7)
        case 1: choice = .integer(Int64.random(in: 0..<10, using: &random))
        case 2: choice = pair(&random)
        default: choice = .nothing
        }
        let gap = String(repeating: " ", count: Int.random(in: 0..<20, using: &random))
        let tail = word(&random, 30) + gap + word(&random, 10)
        var fields: [(key: String, value: GesValue)] = [("flag", .boolean(Bool.random(using: &random)))]
        fields.append(("speed", .float(Double(Int.random(in: -100...100, using: &random)) / 10)))
        fields.append(("inner", try inner(&random)))
        fields.append(("free", .float(Double.random(in: 0..<1, using: &random))))
        fields.append(("tree", tree(&random, 0)))
        fields.append(("choice", choice))
        fields.append(("coded", text(&random, 8)))
        fields.append(("words", .list(words)))
        fields.append(("numbers", .list(numbers)))
        fields.append(("both", .list([either(&random), either(&random)])))
        fields.append(("map", try .map(keyValues: keys, values: names)))
        fields.append(("tail", .text(tail)))
        fields.append(("last", .integer(Int64.random(in: 0..<8, using: &random))))
        return .record(typeName: "Everything", fields)
    }

    private func command(_ random: inout SeededGenerator) throws -> GesValue {
        let message: GameEventScriptMessage
        if Int.random(in: 0..<5, using: &random) == 0 {
            message = try GameEventScriptMessage(name: "Stop")
        } else {
            let arguments = [
                try GesMessageArgument(name: "bit", value: .boolean(Bool.random(using: &random))),
                try GesMessageArgument(name: "text", value: text(&random, 12)),
                try GesMessageArgument(name: "inner", value: Bool.random(using: &random) ? inner(&random) : .nothing),
            ]
            message = try GameEventScriptMessage(name: "Say", arguments: arguments, tags: Bool.random(using: &random) ? ["loud"] : [])
        }
        let envelope = [
            try GesMessageArgument(name: "session", value: .integer(Int64.random(in: 0..<8, using: &random))),
            try GesMessageArgument(name: "title", value: text(&random, 10)),
            try GesMessageArgument(name: "message", value: .message(message)),
        ]
        return .message(try GameEventScriptMessage(name: "Commands", arguments: envelope))
    }

    // The oracle: every Text of a value trimmed but those of the untrimmed fields, in a way of its own.
    private static func trim(_ value: GesValue) throws -> GesValue {
        if value.valueKind == .text {
            let end = value.asText.unicodeScalars.reversed().drop { white.contains($0) }
            return .text(String(String.UnicodeScalarView(end.reversed().drop { white.contains($0) })))
        }
        if value.valueKind == .list { return .list(try value.asList.map(trim)) }
        if let message = value.messageValue {
            let arguments = try message.arguments.map { try GesMessageArgument(name: $0.name, value: trim($0.value)) }
            return .message(try GameEventScriptMessage(name: message.name, arguments: arguments, tags: Array(message.tags)))
        }
        guard let map = value.asMap else { return value }
        if let name = value.customTypeName {
            return .record(typeName: name, try (0..<map.length).map { (map.key(at: $0), ["raw", "coded"].contains(map.key(at: $0)) ? map.value(at: $0) : try trim(map.value(at: $0))) })
        }
        return try .map(keyValues: (0..<map.length).map { GesValue.handle(map.handleKey(at: $0)!) }, values: (0..<map.length).map { try trim(map.value(at: $0)) })
    }
}
