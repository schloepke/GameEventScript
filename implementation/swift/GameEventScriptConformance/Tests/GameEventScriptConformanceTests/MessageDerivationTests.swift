// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptRuntime
import XCTest

/// The Swift details of checked tags and derived messages that the shared corpus (api/message-derivation.md) cannot
/// observe: shared storage, lazy Record arguments that stay lazy, and the allocations the derivation saves over the checked
/// initializers. Mirrors the C# tests (GesMessageDerivationTests).
final class MessageDerivationTests: XCTestCase {
    private static let contactShape = try! GesRecordShape(typeName: "Contact", fieldNames: ["label", "range"], fieldKinds: [.cached, .plain])

    // label: "rock", range: 8; counts the reads of each field.
    private final class CountingSource: GesRecordSource {
        var reads = [0, 0]

        var shape: GesRecordShape { MessageDerivationTests.contactShape }

        var presentFieldCount: Int { 2 }

        func field(_ index: Int) -> GesValue {
            reads[index] += 1
            return index == 0 ? .text("rock") : .integer(8)
        }
    }

    private func message(_ name: String, _ arguments: [(String?, GesValue)], tags: [String] = []) throws -> GameEventScriptMessage {
        try GameEventScriptMessage(name: name, arguments: arguments.map { try GesMessageArgument(name: $0.0, value: $0.1) }, tags: tags)
    }

    private func assertSame(_ expected: GameEventScriptMessage, _ actual: GameEventScriptMessage, file: StaticString = #filePath, line: UInt = #line) throws {
        XCTAssertEqual(expected, actual, file: file, line: line)
        XCTAssertEqual(expected.hashValue, actual.hashValue, file: file, line: line)
        XCTAssertEqual(expected.signatureId, actual.signatureId, file: file, line: line)
        XCTAssertEqual(expected.description, actual.description, file: file, line: line)
        XCTAssertEqual(try expected.json(), try actual.json(), file: file, line: line)
        XCTAssertEqual(expected, try GameEventScriptMessage(json: actual.json()), file: file, line: line)
        XCTAssertEqual(expected.tags, actual.tags, file: file, line: line)
        XCTAssertEqual(expected.arguments.signatureLabels, actual.arguments.signatureLabels, file: file, line: line)
    }

    func testTagsAreCheckedOnceAndShared() throws {
        let tags = try GesMessageTags([" #radio", "urgent", "#radio", ""])
        XCTAssertEqual(Array(tags), ["radio", "urgent"])
        XCTAssertEqual(tags.description, "#radio, #urgent")
        XCTAssertEqual(try GesMessageTags(["radio", "urgent"]), tags)
        XCTAssertEqual(try GesMessageTags(["radio", "urgent"]).hashValue, tags.hashValue)
        XCTAssertNotEqual(try GesMessageTags(["urgent", "radio"]), tags)
        XCTAssertEqual(try GesMessageTags(["", " # "]), .empty)
        XCTAssertThrowsError(try GesMessageTags(["Radio"])) { XCTAssertEqual($0 as? GesMessageError, .invalidTag) }
        XCTAssertThrowsError(try GesMessageTags(["#réady"])) { XCTAssertEqual($0 as? GesMessageError, .invalidTag) }

        let tagged = try message("Ping", [], tags: ["b", "a"])
        XCTAssertEqual(Array(GesMessageTags(of: tagged)), ["b", "a"])
        XCTAssertEqual(GesMessageTags(of: try message("Ping", [])), .empty)
        XCTAssertEqual(tagged.withTags(try GesMessageTags(["a"])), tagged)
        XCTAssertEqual(try tagged.withTags(["radio", "a", "urgent"]), tagged.withTags(try GesMessageTags(["radio", "a", "urgent"])))
        XCTAssertEqual(tagged.withTags(tags).tags, ["b", "a", "radio", "urgent"])
        XCTAssertEqual(try message("Ping", []).withTags(tags).tags, ["radio", "urgent"])
    }

    func testALeadingArgumentGivesTheOrdinaryMessage() throws {
        let contact = GesValue.record(typeName: "Contact", [("label", .text("rock")), ("range", .float(8.25, unit: .meter))])
        let original = try message("Sensed", [("part", .text("nose")), ("contact", contact)], tags: ["radar"])
        let derived = try original.withLeadingArgument(name: " bot ", value: .integer(7), tags: GesMessageTags(["#part", "radar"]))
        try assertSame(try message("Sensed", [("bot", .integer(7)), ("part", .text("nose")), ("contact", contact)], tags: ["radar", "part"]), derived)
        XCTAssertEqual(derived.signatureId, "Sensed(bot,part,contact)")

        // Without tags the message keeps its own; positional labels may repeat, also in front of a message without arguments.
        try assertSame(
            try message("Sensed", [(nil, .integer(1)), ("part", .text("nose")), ("contact", contact)], tags: ["radar"]),
            try original.withLeadingArgument(name: nil, value: .integer(1))
        )
        try assertSame(try message("Pair", [(nil, .integer(1)), (nil, .integer(2))]), try message("Pair", [("_", .integer(2))]).withLeadingArgument(name: "", value: .integer(1)))
        try assertSame(try message("Ping", [("first", .boolean(true))]), try message("Ping", []).withLeadingArgument(name: "first", value: .boolean(true)))

        XCTAssertThrowsError(try original.withLeadingArgument(name: "part", value: .integer(1))) { XCTAssertEqual($0 as? GesMessageError, .duplicateArgumentName) }
        XCTAssertThrowsError(try original.withLeadingArgument(name: " contact\t", value: .integer(1))) { XCTAssertEqual($0 as? GesMessageError, .duplicateArgumentName) }
        XCTAssertThrowsError(try original.withLeadingArgument(name: "Bot", value: .integer(1))) { XCTAssertEqual($0 as? GesMessageError, .invalidParameterName) }
        try assertSame(try message("Sensed", [("part", .text("nose")), ("contact", contact)], tags: ["radar"]), original)
    }

    func testASignatureWithCheckedTagsGivesTheOrdinaryMessage() throws {
        let signature = try GesMessageSignature(name: "Sensed", parameters: ["part", "contact"])
        let tags = try GesMessageTags(["radar"])
        let created = try XCTUnwrap(signature.makeMessage([.text("nose"), .integer(3)], tags: tags))
        try assertSame(try message("Sensed", [("part", .text("nose")), ("contact", .integer(3))], tags: ["radar"]), created)
        try assertSame(try message("Ready", [], tags: ["radar"]), try XCTUnwrap(GesMessageSignature(name: "Ready").makeMessage([], tags: tags)))
        XCTAssertNil(signature.makeMessage([.integer(1)], tags: tags))
        XCTAssertNil(GesMessageSignature.empty.makeMessage([], tags: tags))
        XCTAssertNil(try GesMessageSignature(name: "undeliverable").makeMessage([], tags: tags))
    }

    func testLazyRecordArgumentsStayLazy() throws {
        let source = CountingSource()
        let contact = try GesValue.record(source)
        let signature = try GesMessageSignature(name: "Sensed", parameters: ["part", "contact"])
        let tags = try GesMessageTags(["radar"])
        let created = try XCTUnwrap(signature.makeMessage([.text("nose"), contact], tags: tags))
        let derived = try created.withLeadingArgument(name: "bot", value: .integer(7), tags: GesMessageTags(["part"])).withTags(tags)
        XCTAssertEqual(source.reads, [0, 0])
        XCTAssertTrue(derived.arguments[2].recordSource === source)

        let eager = GesValue.record(typeName: "Contact", [("label", .text("rock")), ("range", .integer(8))])
        try assertSame(try message("Sensed", [("bot", .integer(7)), ("part", .text("nose")), ("contact", eager)], tags: ["radar", "part"]), derived)
    }

    // Per message, the allocations of a derivation and of a message from a held signature stay at their bounds and below the
    // checked initializers that build the same message.
    func testDerivedMessagesAllocateLessThanCheckedOnes() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let rounds = 10000
            let contact = try GesValue.record(CountingSource())
            let part = GesValue.text("nose")
            let bot = GesValue.integer(7)
            let signature = try GesMessageSignature(name: "Sensed", parameters: ["part", "contact"])
            let partTags = try GesMessageTags(["part"])
            let values = [part, contact]
            let sensed = try XCTUnwrap(signature.makeMessage(values, tags: .empty))

            func perMessage(_ build: () throws -> GameEventScriptMessage) throws -> Double {
                for _ in 0..<1000 { _ = try build() }
                XCTAssertTrue(ges_allocation_begin())
                for _ in 0..<rounds { _ = try build() }
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                return Double(sample.allocations) / Double(rounds)
            }

            let leading = try perMessage { try sensed.withLeadingArgument(name: "bot", value: bot, tags: partTags) }
            let checkedLeading = try perMessage {
                try GameEventScriptMessage(
                    name: "Sensed",
                    arguments: [GesMessageArgument(name: "bot", value: bot), GesMessageArgument(name: "part", value: part), GesMessageArgument(name: "contact", value: contact)],
                    tags: ["part"]
                )
            }
            let held = try perMessage { signature.makeMessage([part, contact], tags: .empty)! }
            let checkedHeld = try perMessage {
                try GameEventScriptMessage(name: "Sensed", arguments: [GesMessageArgument(name: "part", value: part), GesMessageArgument(name: "contact", value: contact)])
            }
            print("withLeadingArgument \(leading) allocations (checked init \(checkedLeading)); makeMessage \(held) allocations (checked init \(checkedHeld))")
            XCTAssertLessThanOrEqual(leading, 4)
            XCTAssertLessThanOrEqual(held, 2)
            XCTAssertLessThan(leading, checkedLeading)
            XCTAssertLessThan(held, checkedHeld)
        #endif
    }
}
