// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// The texts a host keeps of the entries its commit writer prints (specs/HostRuntime.md#commit-writer): every print gives what a
/// host without them prints, whatever changed in between. Debug builds also print each kept text again. Mirrors the C# tests
/// (GesKeptTextTests).
final class KeptTextTests: XCTestCase {
    private static let schemas = """
        schema :Node as { kind: :Tag(#row, #text) block word, text: :Text max 16 optional block value, children: :List(:Node) max 4 depth 6 optional block body }
        schema :Flow as {
          name: :Text max 200 default 'new'
          points: :Number integer between -1000 and 1000 default 0
          ratio: :Number default 0
          mass: :Quantity(kg) optional
          body: :Node optional
          free: :List default []
          size: :Number computed by points + 1
        }
        schema :Page as { label: :Text max 16 default 'page', rank: :Number integer between 0 and 9 default 0 }
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Page of :Page attached to @Flow with part :Number integer between 0 and 99
        handle @Plain of :Page with id :Text max 8
        """

    private static let script = """
        module main
        record :Tally as { count: :Number default 0 }
        handle @Tally of :Tally with id :Number integer between 0 and 9
        on Block(flow as @Flow, plain as @Plain, n as :Number) {
          transaction {
            add n to flow.points
            set plain.rank to n
            add 1 to @Tally(1).count
          }
        }
        export function blocks(_ flow as @Flow, plain as @Plain, n as :Number) {
          transaction {
            add n to flow.points
            set plain.rank to n
          }
          transaction {
            set flow.name to 'called'
            add n to flow.points
            add 1 to @Tally(1).count
          }
          if n = 4 { fail #no }
          return flow.points
        }
        on Many(flow as @Flow, count as :Number) {
          for step in (from 1 to count) as :Range { transaction { set flow.points to step } }
        }
        """

    private static let formats: [GesDocumentFormat] = [
        .init(), .init(lineWidth: 30), .init(indentation: 0), .init(prefixedUnits: false), .init(blocks: true), .init(lineWidth: 1000, blocks: true),
    ]

    private var transaction: Int64 = 0

    func testEveryPrintIsThatOfAHostThatKeepsNothing() throws {
        for seed: UInt32 in [0x5EED, 0xC0DE, 0x7A11] {
            var random = Generator(state: seed)
            let keeping = try Side(keepsTexts: true)
            let plain = try Side(keepsTexts: false)
            var tight = 0
            var refused = 0
            var compensated = 0
            var reused = 0
            var reusedAsBytes = 0
            var utf8 = false
            var documents = [":Store(@Flow, @Page, @Plain)\n"]
            for round in 0..<500 {
                // Mostly one format, as a host that saves has, and several prints of one commit now and then.
                var prints: [Print] = []
                for _ in 0..<[0, 2, 3, 1, 1, 1, 1, 1][random.next(8)] {
                    // The call changes now and then, within one commit too.
                    if random.next(6) == 0 { utf8.toggle() }
                    let types: [String]? = [["Flow"], ["Plain", "Page"], ["Page"], nil, nil, nil][random.next(6)]
                    prints.append(Print(types: types, format: Self.formats[random.next(3) == 0 ? random.next(Self.formats.count) : 0], utf8: utf8))
                }
                let failure = random.next(8) == 0 ? 1 + random.next(2) : 0
                let rows = random.next(4) == 0 ? 0 : 64
                // Limits around what the host prints now decide by the counts of the kept texts.
                var limits = GesDocumentLimits.stores
                if random.next(3) == 0 && !prints.isEmpty {
                    let text = plain.print(prints[0].types, prints[0].format, limits)
                    let usage = try limits.measure(text.hasPrefix(":Store") ? text : documents[0])
                    plain.heard.removeAll()
                    limits =
                        random.next(2) == 0
                        ? GesDocumentLimits(maxInputScalars: max(1, usage.inputScalars + random.next(7) - 3), maxItems: 0)
                        : GesDocumentLimits(maxInputScalars: 0, maxItems: max(1, usage.items + random.next(5) - 2))
                    tight += 1
                }

                let kind = random.next(16)
                var operations: [GesChangeOperation] = []
                for _ in 0..<(1 + random.next(4)) { operations.append(try Self.randomOperation(&random)) }
                let flow = try Self.flow(random.next(6))
                let entry = try Self.plain(random.next(5))
                let message = try GameEventScriptMessage(name: "Block", arguments: [.init(name: "flow", value: .handle(flow)), .init(name: "plain", value: .handle(entry)), .init(name: "n", value: .integer(random.number(9)))])
                let back = max(1, round - random.next(4))
                let document = documents[random.next(documents.count)]
                for side in [keeping, plain] {
                    let host = side.host
                    host.storeDocumentLimits = limits
                    host.storage.searchedRows = rows
                    side.prints = prints
                    side.failure = failure
                    if kind == 0 {
                        XCTAssertTrue(try host.receive(message))
                    } else if kind == 1 {
                        side.note { "\(try side.blocks.call(message.arguments[0], message.arguments[1], message.arguments[2]).status)" }
                    } else if kind == 2 {
                        host.compensateChangeRequest(try GesCompensationRequest(author: 1, transaction: Int64(back), typeName: "Flow"), sink: side)
                    } else if kind == 3 && random.peek(3) == 0 {
                        host.storeDocumentLimits = .stores
                        side.limits = limits
                        side.note { "\(try host.loadStores(document).reason)" }
                        side.limits = nil
                    } else if kind == 4 && random.peek(6) == 0 {
                        try host.reset(keepStorage: random.peek(5) != 0)
                        XCTAssertEqual(try host.start().state, .ready)
                    } else {
                        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: Int64(round + 1), operations: operations), sink: side)
                    }

                    side.note { "\(try host.runToCompletion().state)" }
                    host.storeDocumentLimits = limits
                    for print in prints { side.print(print.types, print.format, limits) }
                    side.print(nil, Self.formats[0], .stores)
                    side.print(["Page", "Flow"], Self.formats[4], limits)
                    side.failure = 0
                }

                XCTAssertEqual(plain.heard.map { Array($0.utf8) }, keeping.heard.map { Array($0.utf8) }, "round \(round) \(kind)")
                if plain.heard != keeping.heard { return }
                refused += plain.heard.filter { $0 == "documentLimit" }.count
                if kind == 2 && plain.heard.contains("none") { compensated += 1 }
                if utf8 { reusedAsBytes += Self.kept(keeping.host, "Flow").count } else { reused += Self.kept(keeping.host, "Flow").count }
                XCTAssertNil(Self.texts(plain.host, "Flow"))
                if random.next(20) == 0 {
                    let printed = plain.print(["Flow", "Page", "Plain"], Self.formats[random.next(Self.formats.count)], .stores)
                    if printed.hasPrefix(":Store") { documents.append(printed) }
                }
                _ = random.next(2)
                keeping.heard.removeAll()
                plain.heard.removeAll()
            }

            XCTAssertGreaterThan(tight, 20)
            XCTAssertGreaterThan(refused, 5)
            XCTAssertGreaterThan(compensated, 3)
            XCTAssertGreaterThan(reused, 300)
            XCTAssertGreaterThan(reusedAsBytes, 300)
        }
    }

    private static func randomOperation(_ random: inout Generator) throws -> GesChangeOperation {
        let flow = try flow(random.next(6))
        let plain = try plain(random.next(5))
        let root = random.next(6)
        let page = try page(root, random.next(4))
        switch random.next(14) {
        case 0, 1:
            let name = text(&random)
            return try operation(.set, flow, nil, .record(typeName: "Flow", [("name", name), ("points", .integer(random.number(3)))]))
        case 2: return try operation(.remove, flow)
        case 3: return try operation(.set, flow, "ratio", .float([-0.0, 0.0, 1.5, 1.0, 1e300][random.next(5)]))
        case 4: return try operation(.set, flow, "mass", .float(Double(random.next(3) * 500), unit: .kilogram))
        case 5: return try operation(.set, flow, "body", try node(&random, 4))
        case 6:
            let first = text(&random)
            let map = GesValue.map([("a [", .integer(random.number(3)))])
            return try operation(.set, flow, "free", .list([first, map, nested(random.next(40))]))
        case 7: return try operation(.set, flow, "name", text(&random))
        case 8: return try operation(.add, flow, "points", .integer(random.number(3)))
        case 9: return try operation(.set, page, nil, label("l\(random.next(2))"))
        case 10: return try operation(.remove, page)
        case 11:
            if random.next(6) == 0 { return try GesChangeOperation(verb: .removeAll, typeName: "Flow", entry: nil, path: nil, operand: .nothing) }
            return try operation(.remove, plain)
        default: return try operation(.set, plain, nil, label("x\(random.next(3))"))
        }
    }

    // Texts of every length around the ends of a line, with what the bounds count and characters of several bytes.
    private static func text(_ random: inout Generator) -> GesValue {
        var text = ""
        for _ in 0..<(random.next(4) == 0 ? random.next(60) : random.next(6)) {
            text += ["\n", ",", "[", "\u{1F600}", "é", "\"", "a", "a", "a"][random.next(9)]
        }
        return .text(text)
    }

    private static func node(_ random: inout Generator, _ depth: Int) throws -> GesValue {
        if random.next(2) == 0 || depth == 0 { return .record(typeName: "Node", [("kind", try .tag("text")), ("text", .text("t\(random.next(3))"))]) }
        var children: [GesValue] = []
        for _ in 0..<random.next(3) { children.append(try node(&random, depth - 1)) }
        return .record(typeName: "Node", [("kind", try .tag("row")), ("children", .list(children))])
    }

    // Records in each other, whose depth decides from 31 on whether a document may hold them.
    private static func nested(_ depth: Int) -> GesValue {
        var value = GesValue.integer(1)
        for _ in 0..<depth { value = .record(typeName: "R", [("a", value)]) }
        return value
    }

    // The bytes are the UTF-8 form of the text, whatever is printed and whichever call came before.
    func testTheBytesAreThoseOfTheText() throws {
        for keepsTexts in [true, false] {
            let side = try Side(keepsTexts: keepsTexts)
            var compared = 0
            side.onWrite = { commit in
                for format in Self.formats {
                    for types: [String]? in [nil, ["Flow"], ["Plain", "Page"], ["Page"], ["Page", "Flow", "Plain"], []] {
                        let expected = Array(try commit.printStores(types, format: format).utf8)
                        let printed = try commit.printStoresUtf8(types, format: format)
                        XCTAssertTrue(expected == printed)
                        XCTAssertEqual(printed.first, types == [] ? nil : UInt8(ascii: ":"))
                        XCTAssertTrue(try commit.printStoresUtf8(types, format: format) == expected)
                        compared += 1
                    }
                }
            }

            func submit(_ operations: [GesChangeOperation]) throws {
                try self.submit(side, operations)
                XCTAssertEqual(side.heard.last, "none")
            }

            func name(_ id: Int, _ text: String) throws -> GesChangeOperation { try Self.operation(.set, Self.flow(id), "name", .text(text)) }

            // One, two, three and four bytes, a combining mark, the replacement character.
            try submit([name(1, "a\u{7F}é\u{7FF}中\u{FFFD}\u{FFFF}\u{10000}\u{1F600}\u{10FFFF}e\u{301}\n\"[")])
            try submit((3..<303).map { try name($0, String(repeating: "é", count: $0 % 100)) })
            try submit([Self.operation(.set, Self.page(1, 1), nil, Self.label("é")), Self.operation(.set, Self.plain(1), nil, Self.label("\u{1F600}"))])

            // A String repairs invalid UTF-8 when it is made, so a print never sees any.
            try submit([name(1, String(decoding: [97, 0xED, 0xA0, 0xBD, 98] as [UInt8], as: UTF8.self))])
            XCTAssertTrue(try side.host.printStores(["Flow"]).contains("a\u{FFFD}\u{FFFD}\u{FFFD}b"))

            // Long texts come last, because each print writes them again.
            let long = [String(repeating: "\u{1F600}", count: 20_000), "a" + String(repeating: "\u{1F600}", count: 9_000), String(repeating: "中", count: 9_000)]
            try submit([Self.operation(.set, Self.flow(2), "free", .list(long.map { .text($0) }))])
            XCTAssertEqual(compared, 5 * 36)
        }
    }

    // Both calls keep and take the same texts.
    func testBothCallsShareTheKeptTexts() throws {
        let side = try Side(keepsTexts: true)
        let flows = try XCTUnwrap(side.host.storage.store("Flow"))
        for utf8 in [true, false, true] {
            side.prints = [Print(types: ["Flow"], format: Self.formats[0], utf8: utf8)]
            for id in 1...3 { try submit(side, [Self.operation(.add, Self.flow(id), "points", .integer(1))]) }
            XCTAssertTrue(flows.keepsTexts(Self.formats[0], 0))
            XCTAssertEqual(Self.kept(side.host, "Flow"), ["1", "2", "3"])
            XCTAssertEqual(try side.host.printStores(["Flow"]), side.heard[side.heard.count - 2])
            try side.compare()
        }
    }

    // The limits count characters and items, so a document of more bytes than either still prints; one below what it has it is
    // refused.
    func testTheLimitsCountCharactersAndNotBytes() throws {
        for (utf8, keepsTexts) in [(true, true), (true, false), (false, true), (false, false)] {
            let side = try Side(keepsTexts: keepsTexts)
            side.prints = [Print(types: ["Flow"], format: Self.formats[0], utf8: utf8)]
            let host = side.host

            func points(_ points: Int) throws -> GesChangeOperation { try Self.operation(.set, Self.flow(1), "points", .integer(Int64(points))) }

            func stored() throws -> Int64? { try host.storedState(Self.flow(1))?.state.asMap?.get("points")?.asInteger }

            try submit(side, [points(1), Self.operation(.set, Self.flow(2), "name", .text("é中\u{1F600},\u{1F600}[é"))])
            let text = try host.printStores(["Flow"])
            let usage = try GesDocumentLimits.stores.measure(text)
            XCTAssertGreaterThan(text.utf8.count, usage.inputScalars)
            var count = 1
            for items in [false, true] {
                for below in [0, 1, 0] {
                    host.storeDocumentLimits = items ? GesDocumentLimits(maxInputScalars: 0, maxItems: usage.items - below) : GesDocumentLimits(maxInputScalars: usage.inputScalars - below, maxItems: 0)
                    let before = try stored()
                    count += 1
                    try submit(side, [points(count)])
                    XCTAssertEqual(side.heard.last, below == 0 ? "none" : "documentLimit")
                    XCTAssertEqual(try stored(), below == 0 ? Int64(count) : before)
                    if below == 0 { XCTAssertEqual(side.heard[side.heard.count - 2], text.replacing("points: 1", with: "points: \(count)")) }
                }
            }
        }
    }

    // What lets go of a text and what does not, one path after the other.
    func testAnEntryKeepsItsTextUntilItChanges() throws {
        let side = try Side(keepsTexts: true)
        let host = side.host

        func submit(_ operations: GesChangeOperation...) throws { try self.submit(side, operations) }

        func points(_ id: Int, _ points: Int64) throws -> GesChangeOperation { try Self.operation(.set, Self.flow(id), "points", .integer(points)) }

        func create(_ id: Int) throws -> GesChangeOperation { try Self.operation(.set, Self.flow(id), nil, .record(typeName: "Flow", [("points", .integer(Int64(id)))])) }

        func remove(_ id: Int) throws -> GesChangeOperation { try Self.operation(.remove, Self.flow(id)) }

        // Only the print of a commit keeps texts, of the host's own storage and all of it.
        try submit(create(1), create(2), create(3), create(4), Self.operation(.set, Self.page(2, 1), nil, Self.label("two")))
        _ = try host.printStores()
        XCTAssertNil(Self.texts(host, "Flow"))
        let whole = [Print(types: nil, format: Self.formats[0])]
        side.prints = whole
        try submit(points(1, 10))
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "2", "3", "4"])
        XCTAssertEqual(Self.kept(host, "Page"), ["2"])
        XCTAssertNil(Self.texts(host, "Tally"))
        XCTAssertNil(Self.texts(host, "Conflict"))

        // Without a print a change lets go of its own text only; the host's print fills no gap.
        side.prints = []
        try submit(points(2, 20))
        _ = try host.printStores()
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "3", "4"])
        // The same values again are no change.
        try submit(points(3, 3), points(4, 4))
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "3", "4"])

        // A new entry takes a slot between the others, a removed one frees its own, and its part goes with it.
        try submit(remove(2))
        try submit(create(2))
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "3", "4"])
        XCTAssertEqual(Self.kept(host, "Page"), [])

        // A refused transaction leaves the texts as they were, also when its writer printed before it failed.
        side.prints = whole
        side.failure = 1
        try submit(points(1, 11), create(5), remove(3))
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "2", "3", "4"], "The print also writes the entries the transaction does not touch.")
        side.failure = 2
        XCTAssertThrowsError(try submit(points(1, 12))) { XCTAssertTrue($0 is GesFatalRuntimeError) }
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "2", "3", "4"])
        side.failure = 0
        try side.compare()

        // Many rows at once move the entries in one pass.
        host.storage.searchedRows = 0
        side.prints = []
        try submit(remove(1), create(0), create(6), remove(3))
        XCTAssertEqual(Self.kept(host, "Flow"), ["2", "4"])
        side.prints = whole
        try submit(points(2, 21), remove(0), create(9))
        XCTAssertEqual(Self.kept(host, "Flow"), ["2", "4", "6", "9"])
        try side.compare()

        // Another format or level starts again, within one commit too; the last one stays.
        side.prints = [Print(types: nil, format: Self.formats[1]), Print(types: ["Flow"], format: Self.formats[1])]
        try submit(points(2, 22))
        XCTAssertTrue(try XCTUnwrap(Self.texts(host, "Flow")).keepsTexts(Self.formats[1], 0))
        XCTAssertFalse(try XCTUnwrap(Self.texts(host, "Flow")).keepsTexts(Self.formats[1], 1))
        XCTAssertTrue(try XCTUnwrap(Self.texts(host, "Page")).keepsTexts(GesDocumentFormat(lineWidth: 30), 1))
        XCTAssertEqual(Self.kept(host, "Flow"), ["2", "4", "6", "9"])
        try side.compare()

        // A load replaces entries, a reset keeps or empties the storage.
        side.prints = []
        XCTAssertTrue(try host.loadStores(":Store(@Flow)\n1: [:]\n2: [points: 5]\n").isCommitted)
        XCTAssertEqual(Self.kept(host, "Flow"), [])
        side.prints = [Print(types: ["Flow"], format: Self.formats[0])]
        try submit(points(1, 1))
        try host.reset(keepStorage: true)
        XCTAssertEqual(Self.kept(host, "Flow"), ["1", "2"])
        try host.reset()
        XCTAssertNil(Self.texts(host, "Flow"))
        try side.compare()
    }

    // A change of a row after its text was printed lets go of it, and a store tells equal values from the very ones.
    func testALaterVerbAndAnEqualValueLetGoOfTheText() throws {
        let side = try Side(keepsTexts: true)
        let storage = side.host.storage
        let flows = try XCTUnwrap(storage.store("Flow"))
        let old = GesEntryText(text: "old", scalars: 3, itemBound: 0, depth: 0)
        let one = try Self.flow(1)
        storage.begin()
        let row = storage.upsert(flows, one)
        flows.keepTexts(Self.formats[0], 0)
        let verbs: [() -> Void] = [
            { storage.setField(row, 0, .nothing) }, { _ = storage.readRecord(row, .record(typeName: "Flow", [])) }, { storage.remove(flows, one) }, { _ = storage.upsert(flows, one) },
            { storage.removeAll(flows, nil) },
        ]
        for verb in verbs {
            storage.setRowText(row, old)
            verb()
            XCTAssertNil(storage.rowText(row).text)
        }

        storage.discard()
        let slot = flows.insert(~flows.find(one), one)
        var fields = flows.defaults
        let name = flows.fieldIndex("name")
        let first = GesValue.text("ab")
        let second = GesValue.text("ab")
        fields[name] = first
        flows.write(slot, fields[...], 0, true)
        for (value, stays) in [(first, true), (second, false), (second, true)] {
            // The caller says that nothing changed, as it does for equal values, which nothing promises to print alike.
            flows.setText(slot, old)
            XCTAssertEqual(value, fields[name])
            fields[name] = value
            flows.write(slot, fields[...], 0, false)
            XCTAssertEqual(flows.text(slot).text != nil, stays)
        }

        // A changed entry never keeps it, whatever its values are.
        flows.setText(slot, old)
        flows.write(slot, fields[...], 0, true)
        XCTAssertNil(flows.text(slot).text)
    }

    // The fields of an external value in free data may change without a transaction, but a document never shows them.
    func testAnExternalValueKeepsItsText() throws {
        let side = try Side(keepsTexts: true)
        let prints = [Print(types: ["Flow"], format: Self.formats[0])]
        side.prints = prints
        let probe = try Probe()

        func free(_ id: Int, _ value: GesValue) throws -> GesChangeOperation { try Self.operation(.set, Self.flow(id), "free", .list([value])) }

        let message = try GameEventScriptMessage(name: "M", arguments: [.init(name: "a", value: .external(probe))])
        try submit(side, [free(1, .external(probe)), free(2, .integer(1)), free(3, .message(message))])
        XCTAssertEqual(side.heard.last, "none")
        let before = try side.host.printStores(["Flow"])
        XCTAssertEqual(before, side.heard[side.heard.count - 2])
        probe.value = 7
        XCTAssertEqual(before, try side.host.printStores(["Flow"]))
        side.host.storage.store("Flow")!.keepTexts(Self.formats[0], 0)
        XCTAssertEqual(before, try side.host.printStores(["Flow"]))
    }

    // A commit whose writer prints nothing allocates nothing for the texts, whether the stores hold any or not.
    func testACommitThatPrintsNothingAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #elseif DEBUG
            throw XCTSkip("Unoptimized code allocates temporaries in each commit.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var limits = GesRuntimeLimits()
            limits.maxExecutionSteps = 0
            limits.maxLoopIterations = 0
            for printed in [false, true] {
                let side = try Side(keepsTexts: true, limits)
                side.records = false
                if printed { side.prints = [Print(types: nil, format: Self.formats[0])] }
                try submit(side, [Self.operation(.set, Self.flow(1), "points", .integer(1))])
                side.prints = []
                XCTAssertEqual(Self.kept(side.host, "Flow"), printed ? ["1"] : [])

                func measure(_ count: Int64) throws -> Double {
                    let message = try GameEventScriptMessage(name: "Many", arguments: [.init(name: "flow", value: .handle(Self.flow(1))), .init(name: "count", value: .integer(count))])

                    func run() throws {
                        _ = try side.host.receive(message)
                        guard try side.host.runToCompletion().state == .completed else { return XCTFail("The commits did not complete.") }
                    }

                    for _ in 0..<5 { try run() }
                    XCTAssertTrue(ges_allocation_begin())
                    try run()
                    let sample = ges_allocation_end()
                    XCTAssertTrue(sample.valid)
                    return Double(sample.allocations)
                }

                let few = try measure(4)
                AllocationBounds.check(try measure(400), few, "A commit without a print must not allocate for the texts.")
            }
        #endif
    }

    #if DEBUG
        // Debug builds print each kept text again: a text left from before a change is found in every print that takes it, and one
        // with a wrong count as well.
        func testAnOldTextIsFound() throws { for utf8 in [false, true] { try findOldText(utf8) } }

        private func findOldText(_ utf8: Bool) throws {
            let side = try Side(keepsTexts: true)
            side.prints = [Print(types: ["Flow"], format: Self.formats[0], utf8: utf8)]
            let host = side.host

            func points(_ id: Int, _ points: Int64) throws { try submit(side, [Self.operation(.set, Self.flow(id), "points", .integer(points))]) }

            var found: [GesHandle] = []
            host.storage.staleText = { found.append($0) }
            try points(1, 1)
            try points(2, 2)
            let flows = try XCTUnwrap(host.storage.store("Flow"))
            let old = flows.text(0)
            try points(1, 5)
            _ = try host.printStores(["Flow"])
            XCTAssertEqual(found, [])

            let current = flows.text(0)
            flows.setText(0, old)
            _ = try host.printStores(["Flow"])
            XCTAssertEqual(found, [try Self.flow(1)])
            try points(2, 3)
            XCTAssertEqual(found.count, 2)
            // The same text with counts of other values.
            flows.setText(0, GesEntryText(text: current.text, scalars: current.scalars, itemBound: current.itemBound + 1, depth: current.depth))
            _ = try host.printStores(["Flow"])
            XCTAssertEqual(found.count, 3)
            flows.setText(0, current)
            _ = try host.printStores(["Flow"])
            XCTAssertEqual(found.count, 3)
        }
    #endif

    private func submit(_ side: Side, _ operations: [GesChangeOperation]) throws {
        transaction += 1
        side.host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: operations), sink: side)
        _ = try side.host.runToCompletion()
    }

    private static func texts(_ host: GameEventScriptHost, _ type: String) -> GesInternalStore? {
        guard let store = host.storage.store(type) else { return nil }
        return formats.contains { store.keepsTexts($0, 0) || store.keepsTexts($0, 1) } ? store : nil
    }

    // The ids of the entries with a kept text.
    private static func kept(_ host: GameEventScriptHost, _ type: String) -> [String] {
        guard let store = texts(host, type) else { return [] }
        return (0..<store.count).filter { store.text($0).text != nil }.map { "\(store.key($0).id.asInteger)" }
    }

    private static func flow(_ id: Int) throws -> GesHandle { try GesHandle(typeName: "Flow", id: .integer(Int64(id))) }

    private static func page(_ root: Int, _ part: Int) throws -> GesHandle { try GesHandle(typeName: "Page", attachedTo: flow(root), part: .integer(Int64(part))) }

    private static func plain(_ id: Int) throws -> GesHandle { try GesHandle(typeName: "Plain", id: .text("p\(id)")) }

    private static func label(_ text: String) -> GesValue { .record(typeName: "Page", [("label", .text(text))]) }

    private static func operation(_ verb: GesChangeVerb, _ entry: GesHandle, _ path: String? = nil, _ operand: GesValue = .nothing) throws -> GesChangeOperation {
        try GesChangeOperation(verb: verb, typeName: entry.typeName, entry: entry, path: path, operand: operand)
    }

    private struct Print {
        let types: [String]?
        let format: GesDocumentFormat
        var utf8 = false
    }

    private struct DiskError: Error {}

    // A host with its writer, which notes everything it answers and prints.
    private final class Side: GesChangeAnswerSink, GesCompensationSink {
        // The host keeps its writer, so the writer does not keep the host.
        private let writer = Writer()
        let host: GameEventScriptHost
        let blocks: GesPreparedFunction
        var heard: [String] {
            get { writer.heard }
            set { writer.heard = newValue }
        }
        var prints: [Print] {
            get { writer.prints }
            set { writer.prints = newValue }
        }
        // Whether the writer fails after its prints: 1 ordinarily, 2 fatally.
        var failure: Int {
            get { writer.failure }
            set { writer.failure = newValue }
        }
        // The limits of the prints of a load, which reads its document with others.
        var limits: GesDocumentLimits? {
            get { writer.limits }
            set { writer.limits = newValue }
        }
        var records = true
        var onWrite: ((GesStorageCommit) throws -> Void)? {
            get { writer.onWrite }
            set { writer.onWrite = newValue }
        }

        init(keepsTexts: Bool, _ limits: GesRuntimeLimits? = nil) throws {
            let set = try GesSchemaSet(parsing: KeptTextTests.schemas)
            let types = set.handleTypes
            let builder = GameEventScriptHost.makeBuilder()
            for type in types { try builder.withHandleStorage(type) }
            builder.withCompensationWindow(1_000_000_000)
            if let limits { builder.withRuntimeLimits(limits) }
            if keepsTexts { try builder.withCommitWriter(writer) } else { try builder.withCommitWriter(writer, keepsTexts: false) }
            writer.keepsTexts = keepsTexts
            host = try builder.build()
            blocks = try host.load(GesProgramBuilder().importHandles(set, access: .writable).addScript(KeptTextTests.script).compile()).prepareFunction("blocks", labels: ["_", "plain", "n"])
            XCTAssertEqual(try host.start().state, .ready)
        }

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { if records { heard.append("\(answer.reason)") } }

        func compensationAnswered(_ request: GesCompensationRequest, reason: GesTransactionReason) { heard.append("\(reason)") }

        @discardableResult
        func print(_ types: [String]?, _ format: GesDocumentFormat, _ limits: GesDocumentLimits) -> String {
            host.storeDocumentLimits = limits
            return note { try host.printStores(types, format: format) }
        }

        @discardableResult
        func note(_ action: () throws -> String) -> String {
            let text: String
            do { text = try action() } catch { text = Writer.text(error) }
            heard.append(text)
            return text
        }

        // The host prints what one that loads its document prints.
        func compare() throws {
            for format in KeptTextTests.formats {
                let other = try Side(keepsTexts: false)
                XCTAssertTrue(try other.host.loadStores(host.printStores(["Flow", "Page", "Plain"])).isCommitted)
                for types in [["Flow", "Page", "Plain"], ["Flow"], ["Page"]] {
                    XCTAssertEqual(try other.host.printStores(types, format: format), try host.printStores(types, format: format))
                }
            }
        }
    }

    private final class Writer: GesCommitWriter {
        var heard: [String] = []
        var prints: [Print] = []
        var failure = 0
        var limits: GesDocumentLimits?
        var keepsTexts = false
        var onWrite: ((GesStorageCommit) throws -> Void)?

        func write(_ commit: GesStorageCommit) throws {
            if let limits { commit.host.storeDocumentLimits = limits }
            for (index, print) in prints.enumerated() {
                do {
                    heard.append(try text(commit, print))
                } catch let error as GesDocumentError where index + 1 < prints.count {
                    heard.append(Self.text(error))
                }
            }
            try onWrite?(commit)
            if failure == 1 { throw DiskError() }
            if failure == 2 { throw try GesExtensionFaultError(code: "disk.unknown", message: "The files are in an unknown state.") }
        }

        // The writer that keeps nothing prints with both calls, which give the same document or the same error.
        private func text(_ commit: GesStorageCommit, _ print: Print) throws -> String {
            if !keepsTexts {
                let text = Self.answer { Array(try commit.printStores(print.types, format: print.format).utf8) }
                let bytes = Self.answer { try commit.printStoresUtf8(print.types, format: print.format) }
                XCTAssertTrue(text == bytes)
            }
            return print.utf8 ? String(decoding: try commit.printStoresUtf8(print.types, format: print.format), as: UTF8.self) : try commit.printStores(print.types, format: print.format)
        }

        private static func answer(_ print: () throws -> [UInt8]) -> [UInt8] { do { return try print() } catch { return Array(text(error).utf8) } }

        static func text(_ error: any Error) -> String {
            if let error = error as? GesDocumentError { return "\(error.code) \(error.line) \(error.column) \(error.limitName ?? "") \(error.limit ?? 0)" }
            return "\(type(of: error))"
        }
    }

    private final class Probe: GesExternalValue {
        var value = 1.0
        let definition: GesExternalTypeDefinition

        init() throws { definition = try GesExternalTypeDefinition(name: "Probe", fields: [.init(name: "value", kind: .float)], constructors: []) }

        func field(_ name: String) throws -> GesValue? { .float(value) }
    }

    private struct Generator {
        var state: UInt32

        mutating func next(_ bound: Int) -> Int {
            state ^= state << 13
            state ^= state >> 17
            state ^= state << 5
            return Int(state % UInt32(bound))
        }

        mutating func number(_ bound: Int) -> Int64 { Int64(next(bound)) }

        // A choice both hosts of a round share.
        func peek(_ bound: Int) -> Int { Int(state / 7 % UInt32(bound)) }
    }
}
