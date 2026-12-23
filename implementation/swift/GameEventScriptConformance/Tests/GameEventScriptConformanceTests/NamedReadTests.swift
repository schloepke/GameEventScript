// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Dispatch
import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

/// What an instruction remembers of its last read by name (`GesValueMap.indexOfKey(_:_:)`), the words of a map literal's keys
/// (`GesMapKeys`) and the table of the handlers by name (`GesHandlerTable`), which must never show: every read finds what a
/// plain search finds, whatever was read before, on whichever thread. Portable behavior belongs to the conformance suite
/// runtime/named-reads.md. Mirrors the C# tests (GesNamedReadTests).
final class NamedReadTests: XCTestCase {
    // Names that share their first ten characters, that no tag can have, and one that names a meta member.
    private static let names = ["a", "aa", "b", "contactabc", "contactabcd", "contactabce", "speed", "zz", "Upper", "ä", "", "@id"]

    private static let reads = """
        module reads
        on Read(rows, keys) {
          emit Out(
            speed: rows[:select row => row.speed],
            long: rows[:select row => row["contactabcd"]],
            meta: rows[:select row => row["@id"]],
            each: rows[:select row => keys[:select key => row[key]]]
          )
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

    func testEveryPlaceFindsWhatAPlainSearchFinds() throws {
        var random = Seeded(state: 4211)
        var places = [UInt16](repeating: 0, count: Self.names.count)
        var shared: UInt16 = 0
        for _ in 0..<20_000 {
            let map = Self.randomMap(&random)
            for _ in 0..<3 {
                let index = Int.random(in: 0..<Self.names.count, using: &random)
                let name = Self.names[index]
                let expected = map.keyStorage.firstIndex(of: name) ?? -1
                XCTAssertEqual(map.indexOfKey(name, &shared), expected, name)
                XCTAssertEqual(map.containsKey(name), expected >= 0, name)
                let word = GesNameWord.tag(name)
                XCTAssertEqual(map.indexOfConstantKey(name, &places[index], tag: { word }), name == "@id" ? -1 : expected, name)
                guard GesNameWord.isPacked(word) else { continue }
                XCTAssertEqual(map.get(packed: word), expected < 0 ? nil : map.valueStorage[expected], name)
                XCTAssertEqual(map.containsKey(packed: word), expected >= 0, name)
            }
        }
    }

    // The place has no room for every position of a very large Map; a key beyond it is found by searching.
    func testAVeryLargeMapIsSearched() {
        let keys = (0..<70_000).map { "longerkey" + String(1_000_000 + $0) }
        let map = GesValueMap(keys: keys, values: keys.indices.map { .integer(Int64($0)) })
        var place: UInt16 = 0
        for index in [0, 0, 0, 32765, 32765, 32766, 32766, 32767, 32767, 32768, 32768, 65535, 65535, 65536, 65536, 69999, 1, 1] {
            XCTAssertEqual(map.indexOfKey(keys[index], &place), index)
        }
    }

    // A handle key stands behind the Text keys with its text form, which is no Text key.
    func testAHandleKeyIsNoTextKey() throws {
        let text = "@Unit:3"
        let texts = GesValueMap(keys: [text], values: [.integer(1)])
        let handles = GesValueMap.fromKeyValues([.handle(try GesHandle(parsing: text))], [.integer(2)])!
        var place: UInt16 = 0
        var constant: UInt16 = 0
        for _ in 0..<3 {
            XCTAssertEqual(texts.indexOfKey(text, &place), 0)
            XCTAssertEqual(texts.indexOfKey(text, &place), 0)
            XCTAssertEqual(handles.indexOfKey(text, &place), -1)
            XCTAssertEqual(texts.indexOfConstantKey(text, &constant, tag: { GesNameWord.none }), -1)
            XCTAssertEqual(handles.indexOfConstantKey(text, &constant, tag: { GesNameWord.none }), -1)
        }
    }

    // Random Maps and Records read by one handler, in a host that is reset and gets the same Program again.
    func testAHandlerReadsRandomRows() throws {
        var random = Seeded(state: 4212)
        let program = try GesProgramBuilder().addScript(Self.reads).compile()
        let (host, results) = try Self.started(program)
        for round in 0..<600 {
            if round == 200 {
                try host.reset()
                _ = try host.startForTest()
            }
            if round == 400 { XCTAssertTrue(try host.load(program).detach()) }
            try Self.check(host, results, &random)
        }
    }

    // Hosts on several threads run one Program; what an instruction remembers belongs to each host.
    func testHostsOnSeveralThreadsShareAProgram() throws {
        let shared = SharedProgram(program: try GesProgramBuilder().addScript(Self.reads).compile())
        DispatchQueue.concurrentPerform(iterations: 4) { seed in
            do {
                let (host, results) = try Self.started(shared.program)
                var random = Seeded(state: UInt64(seed))
                for _ in 0..<300 { try Self.check(host, results, &random) }
            } catch { XCTFail("\(error)") }
        }
    }

    func testAReadMapIsNotKept() throws {
        let (host, results) = try Self.started(try GesProgramBuilder().addScript(Self.reads).compile())
        // A handle in the map lives as long as the map does.
        weak var held: GesHandle?
        try autoreleasepoolIfAvailable {
            let handle = try GesHandle(parsing: "@Unit:3")
            held = handle
            let row = GesValue.map([("speed", .integer(3)), ("unit", .handle(handle))])
            XCTAssertTrue(try host.receive(try Self.message([row, row, row], [.text("speed")])))
            _ = try host.runToCompletion()
            XCTAssertEqual(results.last.first, .list([.integer(3), .integer(3), .integer(3)]))
            results.last = []
        }
        XCTAssertNil(held)
        withExtendedLifetime(host) {}
    }

    // Registering and removing names in any order finds the handlers a Dictionary would, also after the table grew.
    func testTheHandlerTableFindsEveryName() throws {
        var random = Seeded(state: 4213)
        var table = GesHandlerTable()
        var expected: [String: ObjectIdentifier] = [:]
        let entry = GesSubscriptionEntry(signature: try GesMessageSignature(name: "Any"), requiredTags: [], excludedTags: [], matchArguments: false, priority: 0, order: 0, id: 1, native: nil, instance: nil, address: 0)
        let names = (0..<400).map { "Name" + String(repeating: "x", count: $0 % 19) + String($0) }
        for _ in 0..<4000 {
            let name = names.randomElement(using: &random)!
            if Bool.random(using: &random) {
                let handlers = table.findOrAdd(name)
                handlers.set(nil, [entry])
                XCTAssertTrue(expected[name] == nil || expected[name] == ObjectIdentifier(handlers))
                expected[name] = ObjectIdentifier(handlers)
            } else {
                table.find(name)?.set(nil, [])
                expected[name] = nil
            }
            let asked = names.randomElement(using: &random)!
            let found = table.find(asked).flatMap { $0.isEmpty ? nil : ObjectIdentifier($0) }
            XCTAssertEqual(found, expected[asked])
        }
    }

    // Lends an immutable program to several threads.
    private struct SharedProgram: @unchecked Sendable { let program: GameEventScriptProgram }

    private func autoreleasepoolIfAvailable(_ body: () throws -> Void) rethrows {
        #if canImport(ObjectiveC)
            try autoreleasepool(invoking: body)
        #else
            try body()
        #endif
    }

    private static func check(_ host: GameEventScriptHost, _ results: OutHandler, _ random: inout Seeded) throws {
        let rows = (0..<Int.random(in: 1..<8, using: &random)).map { _ in randomMap(&random) }
        let keys = (0..<Int.random(in: 1..<6, using: &random)).map { _ in names.randomElement(using: &random)! }
        let values = rows.map { Bool.random(using: &random) ? GesValue.map($0) : .record(typeName: "Row", keys: $0.keyStorage, values: $0.valueStorage) }
        let named = try keys.map { GesNameWord.tag($0) != GesNameWord.none && Bool.random(using: &random) ? try GesValue.tag($0) : .text($0) }
        XCTAssertTrue(try host.receive(try message(values, named)))
        _ = try host.runToCompletion()

        XCTAssertEqual(results.last.count, 4)
        XCTAssertEqual(results.last[0], .list(rows.map { read($0, "speed") }))
        XCTAssertEqual(results.last[1], .list(rows.map { read($0, "contactabcd") }))
        XCTAssertEqual(results.last[2], .list(rows.map { _ in .nothing }))
        XCTAssertEqual(results.last[3], .list(rows.map { row in .list(keys.map { read(row, $0) }) }))
    }

    private static func read(_ row: GesValueMap, _ key: String) -> GesValue {
        key == "@id" ? .nothing : row.keyStorage.firstIndex(of: key).map { row.valueStorage[$0] } ?? .nothing
    }

    // A map of some of the names, whose keys have words half of the time when all of them are short.
    private static func randomMap(_ random: inout Seeded) -> GesValueMap {
        let short = names.filter { GesNameWord.pack($0) != GesNameWord.none }
        let keys = (Bool.random(using: &random) ? names : short).filter { _ in Bool.random(using: &random) }
        let map = GesValueMap(keys: keys, values: keys.map { _ in .integer(Int64.random(in: 0..<1000, using: &random)) })
        return Bool.random(using: &random) ? map : GesValueMap(canonicalKeys: map.keyStorage, values: map.valueStorage, shared: GesMapKeys(words: map.keyStorage))
    }

    private static func message(_ rows: [GesValue], _ keys: [GesValue]) throws -> GameEventScriptMessage {
        try GameEventScriptMessage(name: "Read", arguments: [GesMessageArgument(name: "rows", value: .list(rows)), GesMessageArgument(name: "keys", value: .list(keys))])
    }

    private static func started(_ program: GameEventScriptProgram) throws -> (GameEventScriptHost, OutHandler) {
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(program)
        let results = OutHandler()
        _ = try host.subscribeMessageName("Out", handler: results)
        _ = try host.startForTest()
        return (host, results)
    }

    private final class OutHandler: GesNativeMessageHandler {
        var last: [GesValue] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { last = message.arguments.map(\.value) }
    }
}
