// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

/// Changed Maps share what they can of the Maps they come from (`GesValueMap.merged(with:_:)` and `selecting`), which must never
/// show: every change gives what a plain construction gives, and no Map changes. Portable behavior belongs to the conformance
/// suite runtime/map-changes.md. Mirrors the C# tests (GesMapChangeTests).
final class MapChangeTests: XCTestCase {
    private static let changes = """
        module changes
        on Change(a, b, keys, key) {
          emit Out(union: a | b, keysAdded: a | keys, common: a & b, listed: a & keys, rest: a - b, unlisted: a - keys, single: a - key)
        }
        """

    // A small deterministic generator, so that every run checks the same maps.
    private struct Seeded: RandomNumberGenerator {
        var state: UInt64

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }
    }

    func testEveryChangeGivesWhatAPlainConstructionGives() throws {
        var random = Seeded(state: 5511)
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(try GesProgramBuilder().addScript(Self.changes).compile())
        let results = OutHandler()
        _ = try host.subscribeMessageName("Out", handler: results)
        _ = try host.startForTest()
        for round in 0..<4000 {
            // Mostly small Maps, and some with more keys than a change keeps places for on the stack.
            let names = Self.names(&random, round % 20 == 0 ? 400 : 12)
            let a = try Self.randomMap(&random, names)
            let b = Int.random(in: 0..<4, using: &random) == 0 ? a.withValues(try a.valueStorage.map { _ in try Self.randomValue(&random) }) : try Self.randomMap(&random, names)
            let keys = (0..<Int.random(in: 0..<5, using: &random)).map { _ in names.randomElement(using: &random)! }
            let key = names.randomElement(using: &random)!
            let (entriesA, entriesB) = (a.entries, b.entries)

            let arguments: [GesMessageArgument] = [
                try .init(name: "a", value: .map(a)), try .init(name: "b", value: .map(b)), try .init(name: "keys", value: .list(keys.map(GesValue.text))), try .init(name: "key", value: .text(key)),
            ]
            XCTAssertTrue(try host.receive(try GameEventScriptMessage(name: "Change", arguments: arguments)))
            XCTAssertNil(try host.runToCompletion().diagnostic)

            XCTAssertEqual(results.last.count, 7)
            let (inA, inB) = (Set(a.keyStorage), Set(b.keyStorage))
            Self.check(entriesA.filter { !inB.contains($0.key) } + entriesB, results.last[0])
            Self.check(entriesA + Set(keys).filter { !inA.contains($0) }.map { GesMapEntry(key: $0, value: .boolean(true)) }, results.last[1])
            Self.check(entriesA.filter { inB.contains($0.key) }, results.last[2])
            Self.check(entriesA.filter { keys.contains($0.key) }, results.last[3])
            Self.check(entriesA.filter { !inB.contains($0.key) }, results.last[4])
            Self.check(entriesA.filter { !keys.contains($0.key) }, results.last[5])
            Self.check(entriesA.filter { $0.key != key }, results.last[6])
            XCTAssertEqual(a.entries, entriesA)
            XCTAssertEqual(b.entries, entriesB)
        }
    }

    func testOneChangedEntryGivesWhatAPlainConstructionGives() throws {
        var random = Seeded(state: 5512)
        for _ in 0..<6000 {
            let names = Self.names(&random, 12)
            let map = try Self.randomMap(&random, names)
            let entries = map.entries
            let key = names.randomElement(using: &random)!
            let value = Int.random(in: 0..<4, using: &random) == 0 ? .nothing : try Self.randomValue(&random)
            let others = entries.filter { $0.key != key }
            let set = others + [GesMapEntry(key: key, value: value)]
            Self.check(value.isNothing ? others : set, .map(map.with(key, value)))
            Self.check(value.isNothing && !map.containsKey(key) ? others : set, .map(map.withField(key, value)))
            XCTAssertEqual(map.entries, entries)
        }
    }

    func testAChangeWithoutANewKeySharesTheKeys() {
        for count in [2, 16, 300] {
            let map = Self.numberedMap(count, 1)
            var place: UInt16 = 0
            guard case .new(let one, kept: true) = map.merged(with: Self.single("k1001", 2), &place) else { return XCTFail("\(count)") }
            XCTAssertTrue(one.sharesKeys(with: map))
            guard case .new(let two, _) = one.merged(with: Self.single("k1000", 3), &place) else { return XCTFail("\(count)") }
            XCTAssertTrue(two.sharesKeys(with: map))
            XCTAssertTrue(map.with("k1001", .integer(2)).sharesKeys(with: map))
            XCTAssertTrue(map.withField("k1001", .nothing).sharesKeys(with: map))
            let several = GesValueMap(canonicalKeys: (0..<count - 1).map(Self.key), values: .init(repeating: .integer(4), count: count - 1))
            guard case .new(let most, _) = map.merged(with: several, &place) else { return XCTFail("\(count)") }
            XCTAssertEqual(most.sharesKeys(with: map), true)

            // A Map that keeps its entries, or takes all of the other one, is that Map.
            guard case .unchanged = map.merged(with: .empty, &place) else { return XCTFail("\(count)") }
            guard case .right = GesValueMap.empty.merged(with: map, &place) else { return XCTFail("\(count)") }
            // More entries than places on the stack are merged into new arrays.
            if count <= 128 { guard case .right = several.merged(with: map, &place) else { return XCTFail("\(count)") } }
            XCTAssertNil(map.without("other"))
            XCTAssertNil(map.selecting(Self.numberedMap(count, 2), keep: true))
            XCTAssertNil(map.selecting(sortedKeys: ["other"], keep: false))

            // A new key takes an array of its own, and so does one that is written to.
            guard case .new(let more, _) = map.merged(with: Self.single("other", 5), &place) else { return XCTFail("\(count)") }
            XCTAssertFalse(more.sharesKeys(with: map))
            var written = one.keyStorage
            written[0] = "written"
            XCTAssertEqual(map.entries, Self.numberedMap(count, 1).entries)
            XCTAssertEqual(one.keyStorage, map.keyStorage)
        }
    }

    // Maps of handle keys share them with those that hold other values.
    func testOtherValuesKeepTheHandleKeys() throws {
        let handle = try GesHandle(parsing: "@Unit:3")
        let map = GesValueMap.fromKeyValues([.handle(handle), .text("a")], [.integer(1), .integer(2)])!
        let other = map.withValues([.integer(3), .integer(4)])
        XCTAssertTrue(other.sharesKeys(with: map))
        XCTAssertEqual(other.get(handle), .integer(4))
        XCTAssertEqual(map.get(handle), .integer(1))
        XCTAssertEqual(other.handleKey(at: 1), handle)
    }

    // What Array(writing:) writes, and what whoever reads the elements one by one would get.
    func testAWriterFillsAnArray() {
        struct Numbers: GesArrayWriter {
            let count: Int

            func write(to storage: UnsafeMutablePointer<GesValue>) { for index in 0..<count { (storage + index).initialize(to: .text("\(index)")) } }
        }

        for count in [0, 1, 5, 200] { XCTAssertEqual([GesValue](writing: Numbers(count: count)), (0..<count).map { .text("\($0)") }) }
    }

    private static func key(_ index: Int) -> String { "k\(1000 + index)" }

    private static func numberedMap(_ count: Int, _ value: Int64) -> GesValueMap { GesValueMap(canonicalKeys: (0..<count).map(key), values: .init(repeating: .integer(value), count: count)) }

    private static func single(_ key: String, _ value: Int64) -> GesValueMap { GesValueMap(canonicalKeys: [key], values: [.integer(value)]) }

    // The value is the Map of the entries, and its depth and handle bit are those of a Map made of them.
    private static func check(_ expected: [GesMapEntry], _ actual: GesValue, line: UInt = #line) {
        let plain = GesValue.map(expected)
        XCTAssertEqual(plain.asMap!.entries, actual.asMap!.entries, line: line)
        XCTAssertEqual(plain, actual, line: line)
        XCTAssertEqual(plain.hashValue, actual.hashValue, line: line)
        XCTAssertEqual(plain.hasValue, actual.hasValue, line: line)
        XCTAssertEqual(plain.containerWord, actual.containerWord, line: line)
        for entry in expected { XCTAssertEqual(actual.asMap!.get(entry.key), entry.value, line: line) }
    }

    // Names that are packed as Tags, share a beginning, are longer than a packed name or are no name at all.
    private static func names(_ random: inout Seeded, _ count: Int) -> [String] {
        (0..<count).map { ["a", "contactabc", "sensorcontacts", "ä ", "k"].randomElement(using: &random)! + "\($0)" }
    }

    private static func randomMap(_ random: inout Seeded, _ names: [String]) throws -> GesValueMap {
        let share = Int.random(in: 1..<11, using: &random)
        let packed = Bool.random(using: &random)
        let keys = GesValueMap.sortedKeys(names.filter { Int.random(in: 0..<10, using: &random) < share && (!packed || GesNameWord.pack($0) != GesNameWord.none) })
        return GesValueMap(canonicalKeys: keys, values: try keys.map { _ in try randomValue(&random) }, shared: packed ? GesMapKeys(words: keys) : nil)
    }

    private static func randomValue(_ random: inout Seeded) throws -> GesValue {
        let number = Int64.random(in: 1..<1000, using: &random)
        switch Int.random(in: 0..<12, using: &random) {
        case 0: return .nothing
        case 1: return .text("text\(number)")
        case 2: return .list([.integer(number)])
        case 3: return .list([.list([.integer(number)])])
        case 4: return .handle(try GesHandle(parsing: "@Unit:\(number)"))
        case 5: return .list([.handle(try GesHandle(parsing: "@Unit:\(number)"))])
        default: return .integer(number)
        }
    }

    private final class OutHandler: GesNativeMessageHandler {
        var last: [GesValue] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { last = message.arguments.map(\.value) }
    }
}
