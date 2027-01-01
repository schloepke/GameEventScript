// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// Checks ids of several values beyond the shared corpus: that a text is accepted exactly when its value writes it again, for
/// random values and changed texts, the longest text of each form, and that checking a short text allocates nothing.
final class IdFormTests: XCTestCase {
    private static let schemas = """
        schema :State as { n: :Number integer between 0 and 9 }
        schema :Query as {
          tags: :List(:Text max 6) max 4
          kinds: :List(:Tag(#west, #east, #north)) max 3 optional
          sizes: :List(:Number integer between -12 and 120) max 4 optional
          shares: :List(:Percentage between 0% and 100% step 0.5%) max 3 optional
          text: :Text max 8 optional
          price: :Number between -100 and 100 step 0.01 optional
          far: :Quantity(m) between 0m and 5km step 0.1m optional
          on: :Boolean default false
          page: :Number integer between 1 and 10000 default 1
        }
        handle @Page of :State with id :Query versioned by revision
        handle @Texts of :State with id :List(:Text max 6) max 4
        handle @Numbers of :State with id :List(:Number between -1 and 1 step 0.1) max 4
        handle @Note of :State attached to @Page with part :Number integer between 0 and 9
        handle @Seen of :State keyed by @Page
        handle @Number of :State with id :Number integer between 0 and 99
        """

    private struct Random: RandomNumberGenerator {
        var state: UInt64

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var value = state
            value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
            value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
            return value ^ (value >> 31)
        }
    }

    private func text(_ random: inout Random, _ max: Int) -> GesValue {
        let pieces = ["a", "b", "\"", "\\", "\n", "\u{1f}", "\u{7f}", "é", "\u{ffee}", "😀", " ", "/"]
        var text = ""
        for _ in 0..<Int.random(in: 0...max, using: &random) {
            let piece = pieces.randomElement(using: &random)!
            if text.utf8.count + piece.utf8.count <= max { text += piece }
        }
        return .text(text)
    }

    private func list(_ random: inout Random, _ max: Int, _ element: (inout Random) throws -> GesValue) rethrows -> GesValue {
        var items: [GesValue] = []
        for _ in 0..<Int.random(in: 0...max, using: &random) {
            let repeated = Int.random(in: 0..<3, using: &random) == 0 ? items.randomElement(using: &random) : nil
            items.append(try repeated ?? element(&random))
        }
        return .list(items)
    }

    private func id(_ random: inout Random, _ type: String) throws -> GesValue {
        if type == "Texts" { return list(&random, 4) { text(&$0, 6) } }
        if type == "Numbers" { return list(&random, 4) { .float(Double.random(in: -1...1, using: &$0)) } }
        var fields: [(key: String, value: GesValue)] = [("tags", list(&random, 4) { text(&$0, 6) })]
        if Bool.random(using: &random) { fields.append(("kinds", try list(&random, 3) { try .tag(["west", "east", "north"].randomElement(using: &$0)!) })) }
        if Bool.random(using: &random) { fields.append(("sizes", list(&random, 4) { .integer(Int64.random(in: -12...120, using: &$0)) })) }
        if Bool.random(using: &random) { fields.append(("shares", list(&random, 3) { .percentage(Double.random(in: 0...1, using: &$0)) })) }
        if Bool.random(using: &random) { fields.append(("text", text(&random, 8))) }
        if Bool.random(using: &random) { fields.append(("price", .float(Double.random(in: -100...100, using: &random)))) }
        if Bool.random(using: &random) { fields.append(("far", .float(Double.random(in: 0...5000, using: &random), unit: .meter))) }
        if Bool.random(using: &random) { fields.append(("on", .boolean(Bool.random(using: &random)))) }
        if Bool.random(using: &random) { fields.append(("page", .integer(Int64.random(in: 1...10000, using: &random)))) }
        return .record(typeName: "Query", fields)
    }

    private func changed(_ random: inout Random, _ text: String) -> String {
        var scalars = Array(text.unicodeScalars)
        let position = Int.random(in: 0..<scalars.count, using: &random)
        let inserted = Array("\",[]{}:0159-.e \\ua".unicodeScalars).randomElement(using: &random)!
        switch Int.random(in: 0..<4, using: &random) {
        case 0: scalars.remove(at: position)
        case 1: scalars.insert(inserted, at: position)
        case 2: scalars[position] = inserted
        default: if let one = scalars[position...].firstIndex(of: "1") { scalars.insert("0", at: one) }
        }
        var result = ""
        result.unicodeScalars.append(contentsOf: scalars)
        return result
    }

    func testATextIsAcceptedExactlyWhenItsValueWritesItAgain() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        var random = Random(state: 20_261_220)
        for name in ["Page", "Texts", "Numbers"] {
            let type = try set.handleType(name)
            let form = type.idForm!
            var refused = 0
            for _ in 0..<3000 {
                let handle = try type.handle(id(&random, name))
                let text = handle.id.asText
                XCTAssertTrue(form.accepts(text), text)
                XCTAssertLessThanOrEqual(Int64(text.utf8.count), form.maxLength)
                XCTAssertEqual(handle, try type.handle(type.idValue(handle)))
                XCTAssertEqual(text, form.spelling(text))

                let changed = self.changed(&random, text)
                let spelled = form.spelling(changed).map { Array($0.utf8) == Array(changed.utf8) } ?? false
                XCTAssertEqual(spelled, form.accepts(changed), changed)
                if !form.accepts(changed) { refused += 1 }
            }
            XCTAssertGreaterThan(refused, 1000)
        }
    }

    func testTheLongestTextIsReached() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let control = String(repeating: "\u{1}", count: 5)
        let texts = try set.handleType("Texts")
        let longest = try texts.handle(.list(["\u{2}", "\u{3}", "\u{4}", "\u{5}"].map { .text(control + $0) }))
        XCTAssertEqual(texts.idForm!.maxLength, Int64(longest.id.asText.utf8.count))
        let numbers = try set.handleType("Numbers")
        XCTAssertEqual(try numbers.handle(.list([.float(-0.9), .float(-0.8), .float(-0.7), .float(-0.6)])).id.asText, "[-0.9,-0.8,-0.7,-0.6]")
        XCTAssertEqual(numbers.id!.maxLength, 21)
        XCTAssertTrue(numbers.id!.isText)
        XCTAssertNotEqual(numbers.id, GesHandleKey(isText: true, minimum: 0, maximum: 0, maxLength: 21))
    }

    func testHandlesAreMadeOfTheTypeThatHoldsTheId() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let page = try GesSchemaSet(parsing: Self.schemas).handleType("Page")
        let seen = try set.handleType("Seen")
        let note = try set.handleType("Note")
        let number = try set.handleType("Number")
        let empty = GesValue.map([(key: "tags", value: .list([]))])
        let first = try page.handle(empty)
        XCTAssertEqual(first, try GesHandle(typeName: "Page", id: .text("{\"tags\":[],\"on\":false,\"page\":1}")))
        XCTAssertEqual(try seen.handle(empty), try GesHandle(typeName: "Seen", keyedBy: first))
        XCTAssertEqual(try page.idValue(first), try note.idValue(GesHandle(typeName: "Note", attachedTo: first, part: .integer(3))))
        XCTAssertThrowsError(try note.handle(empty))
        XCTAssertThrowsError(try page.idValue(GesHandle(typeName: "Texts", id: .text("[]"))))
        XCTAssertThrowsError(try page.idValue(GesHandle(typeName: "Page", id: .text("{}"))))
        XCTAssertEqual(try number.handle(.float(7)), try GesHandle(typeName: "Number", id: .integer(7)))
        XCTAssertEqual(try number.idValue(GesHandle(typeName: "Number", id: .integer(7))), .integer(7))
        XCTAssertThrowsError(try page.handle(.map([(key: "tags", value: .list([])), (key: "page", value: .integer(0))]))) { error in
            guard case GesApiError.invalidArgument(let message) = error else { return XCTFail("\(error)") }
            XCTAssertEqual(message, "The id of @Page does not take the value: 'page' lies outside its range.")
        }
        XCTAssertThrowsError(try page.handle(.map([(key: "tags", value: .list([])), (key: "[]", value: .integer(0))])))
    }

    func testAnOffStepNumberIsRoundedOnceAndReadExactly() throws {
        let type = try GesSchemaSet(parsing: Self.schemas).handleType("Numbers")
        let handle = try type.handle(.list([.float(0.1 + 0.2), .float(0.3)]))
        XCTAssertEqual(handle.id.asText, "[0.3]")
        XCTAssertEqual(try type.idValue(handle), .list([.float(0.3)]))
        XCTAssertFalse(type.idForm!.accepts("[0.30000000000000004]"))
        XCTAssertEqual("[0.3]", type.idForm!.spelling("[0.30000000000000004]"))
        let page = try GesSchemaSet(parsing: Self.schemas).handleType("Page").idForm!
        XCTAssertEqual("{\"tags\":[\"a\",\"b\"],\"on\":false,\"page\":1}", page.spelling("{\"page\":null, \"tags\":[\"b\",\"a\"]}"))
    }

    func testCheckingAnIdAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let type = try GesSchemaSet(parsing: Self.schemas).handleType("Page")
            let form = type.idForm!
            var random = Random(state: 7)
            var texts: [String] = []
            for index in 0..<64 {
                let text = try type.handle(id(&random, "Page")).id.asText
                texts.append(index < 32 ? text : changed(&random, text))
            }
            var accepted = 0

            func round() {
                for text in texts where form.accepts(text) { accepted += 1 }
            }

            round()
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<200 { round() }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            AllocationBounds.check(Double(sample.allocations), 0)
            XCTAssertGreaterThanOrEqual(accepted, 32 * 201)
        #endif
    }
}
