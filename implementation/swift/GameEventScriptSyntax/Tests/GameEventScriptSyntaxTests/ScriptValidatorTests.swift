// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptSyntax
import XCTest

// A validation where no compiler is linked. That it finds what the compiler finds is checked for every case of the corpus by the adapter.
final class ScriptValidatorTests: XCTestCase {
    private static let schema = """
        module game
        message Hit(a: :Number)
        message Out(value: :Number)
        handle @Ship of :Hull with id :Text max 8 versioned by revision
        schema :Hull as { points: :Number }

        """

    private func validator(_ source: String, open: [String]? = nil) throws -> GesScriptValidator {
        GesScriptValidator().withSchemas(try GesSchemaSet(sources: [.init(name: "game.gess", text: Self.schema)]), open: open).addScript(source, sourceName: "main.ges")
    }

    private func codes(_ validator: GesScriptValidator) -> [String] {
        validator.validate().diagnostics.map { "\($0.severity) \($0.code) \($0.sourceLocation?.sourceName ?? "") \($0.sourceLocation?.line ?? 0)" }
    }

    func testAScriptIsCheckedWithItsSchemas() throws {
        let source = "import inbound Hit from game\nimport outbound Out from game\non Hit(a) { emit Out(value: a) }\n"
        let validation = try validator(source).validate()
        XCTAssertFalse(validation.hasErrors)
        XCTAssertTrue(validation.diagnostics.isEmpty)
        XCTAssertEqual((validation.imports.inbound + validation.imports.outbound).map(\.signature.name), ["Hit", "Out"])
        XCTAssertEqual(codes(try validator(source, open: [])), ["error validate.importNotOpen main.ges 1", "error validate.importNotOpen main.ges 2"])
    }

    func testTheSettingsOfTheHostCount() throws {
        let source = "on Hti(a as @Ship) { transaction { set a.points to 1 } }\n"
        XCTAssertEqual(codes(try validator(source).withImports("@Ship")), ["warning validate.unreachableHandler main.ges 1"])
        XCTAssertEqual(
            codes(try validator(source).withImports("@Ship").withMessageStrictness(.error).withHandleAccess(.readOnly, for: ["Ship"])),
            ["error validate.unreachableHandler main.ges 1", "error validate.invalidVerb main.ges 1"]
        )
        XCTAssertEqual(codes(try validator("on Go() {}").withMessageStrictness(.off).withImports(":Missing from game")), ["error validate.unknownImport imports 1"])
    }

    // Constant dates and offsets are judged without the runtime.
    func testConstantDatesAreJudged() {
        for (expression, isValid) in [
            (":Date(2026, 1 + 11, 1)", true), (":Date(2026, 1 + 12, 1)", false), (":Time(:Instant(0, offset: 'Z'), offset: 'Z')", false),
            (":DateTime(:Instant(epochMilliseconds: 0), offset: '+02:00')", true), (":DateTime(:Instant(epochMilliseconds: 0), offset: '+25:00')", false), ("'2026-02-30' as :Date", false),
        ] {
            XCTAssertEqual(!GesScriptValidator().addScript("on Go() { let x be \(expression) }").validate().hasErrors, isValid, expression)
        }
    }

    // The binder and the validator recurse as deep as the source may nest.
    func testSourcesAtTheNestingLimitAreCheckedOnASmallStack() {
        func repeated(_ text: String, _ count: Int) -> String { String(repeating: text, count: count) }

        let chain = "function c0() be true\n" + (1..<5000).map { "function c\($0)() be c\($0 - 1)()\n" }.joined() + "predicate check() be c4999()\non Go() { let value be c4999() }\n"
        let calls = "emit Out(" + repeated("f(", 30) + "a" + repeated(")", 30) + ")\n"
        let pipelines = (0..<31).map { "a[:select x\($0) => " }.joined() + "1" + repeated("]", 31)
        let sources = [
            "function f(_ x) be x\non Start(a) {\n" + repeated("if a > 1 {\n", 31) + calls + repeated("}\n", 31) + "}",
            "on Start() { emit Out(" + repeated(":Vector(x: ", 30) + "1" + repeated(", y: 1)", 30) + ") }",
            "on Start(a) { emit Out(" + pipelines + ") }",
            "on Start(a) {\n" + repeated("if a > 1 {\n", 32) + "emit Out(a)\n" + repeated("}\n", 32) + "}",
            chain,
        ]
        nonisolated(unsafe) var found: [[String]] = []
        let done = DispatchSemaphore(value: 0)
        let thread = Thread {
            found = sources.map { GesScriptValidator().withMessageStrictness(.off).addScript($0).validate().diagnostics.map(\.code) }
            done.signal()
        }
        thread.stackSize = 512 * 1024
        thread.start()
        done.wait()
        XCTAssertEqual(found, [[], [], [], [], []])
    }
}
