// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptSyntax
import XCTest

/// What only the API of schema validation shows: `validate` gives what the initializer throws, and the error describes the first finding. The
/// findings themselves belong to the corpus (conformance/suites/api/schema-all-errors.md). Mirrors the C# tests (GesSchemaValidationTests).
final class SchemaValidationTests: XCTestCase {
    func testSoundSourcesGiveTheirSet() throws {
        let validation = GesSchemaSet.validate(sources: [GesSchemaSource(name: "a.gess", text: "schema :A as { x: :Boolean }")])
        XCTAssertFalse(validation.hasErrors)
        XCTAssertTrue(validation.diagnostics.isEmpty)
        let set = try XCTUnwrap(validation.schemas)
        XCTAssertEqual("A", set.schemas[0].name)

        let further = GesSchemaSet.validate(extending: set, sources: [GesSchemaSource(name: "b.gess", text: "schema :B as { a: :A }")])
        XCTAssertEqual(2, further.schemas?.schemas.count)
    }

    func testTheErrorListsEveryErrorAndDescribesTheFirst() {
        let sources = [GesSchemaSource(name: "b.gess", text: "schema :B as {\n  x\n  y: 3\n}"), GesSchemaSource(name: "a.gess", text: "messages S as (1)")]
        let validation = GesSchemaSet.validate(sources: sources)
        XCTAssertTrue(validation.hasErrors)
        XCTAssertNil(validation.schemas)
        XCTAssertEqual(["b.gess 2:4-2:4", "b.gess 3:6-3:7", "a.gess 1:16-1:17"], validation.diagnostics.map(Self.place))
        for diagnostic in validation.diagnostics {
            XCTAssertEqual(.schema, diagnostic.phase)
            XCTAssertEqual(.error, diagnostic.severity)
            XCTAssertEqual("schema.syntax", diagnostic.code)
        }

        guard let error = Self.failure(sources) else { return XCTFail("The sources are read") }
        XCTAssertEqual(validation.diagnostics.map { "\(Self.place($0)) \($0.message)" }, error.diagnostics.map { "\(Self.place($0)) \($0.message)" })
        XCTAssertEqual(["schema.syntax", "b.gess", "2", "4", "Expected ':'."], [error.code, error.sourceName, "\(error.line)", "\(error.column)", error.message])
        // Two errors are equal only with all their findings.
        XCTAssertEqual(error, Self.failure(sources))
        XCTAssertNotEqual(error, Self.failure([sources[0]]))
    }

    func testARuleErrorStandsAloneWithItsOtherPlace() throws {
        let base = try GesSchemaSet(parsing: "shared constant $a be 1")
        let validation = GesSchemaSet.validate(extending: base, sources: [GesSchemaSource(name: "b.gess", text: "constant $a be 2")])
        XCTAssertEqual(1, validation.diagnostics.count)
        let diagnostic = validation.diagnostics[0]
        XCTAssertEqual("schema.duplicateName", diagnostic.code)
        XCTAssertEqual("b.gess 1:1-1:12", Self.place(diagnostic))
        XCTAssertEqual(1, diagnostic.other?.line)
        XCTAssertEqual("", diagnostic.other?.moduleName)
    }

    func testAnErrorOfABindingIsItsOneDiagnostic() throws {
        let schemas = try GesSchemaSet(parsing: "parameter most: :Number\nwire schema :A as { x: :Number integer between 0 and most }")
        XCTAssertThrowsError(try schemas.schemas[0].bind()) { thrown in
            guard let error = thrown as? GesSchemaError else { return XCTFail("\(thrown)") }
            XCTAssertEqual([error.code], error.diagnostics.map(\.code))
            XCTAssertEqual([error.message], error.diagnostics.map(\.message))
            XCTAssertEqual(error.line > 0, error.diagnostics[0].sourceLocation != nil)
        }
    }

    /// Every cut and every lost character of a source: reading ends, the findings stand in order, and there is a set exactly without one.
    func testEveryBrokenSourceGivesFindingsInOrder() {
        let text =
            "module a.b\nschema :A as {\n  a: :Text max 3 // '}'\n  let b be 3\n  with :B without (c)\n}\nwire message M(a: :A, _ b: @H) tags (#x)\nmessages S(a: :T) as (M, N)\n"
            + "projection :P of :A as { a\n  b } where a = \"}\"\nnetwork :N as { server owns @H { as @H, attached @I }\n  party p: :Boolean }\nexternal :E as { constructor (a, b: :Text) }\n"
            + "extension :c.d { function f(a: :Text) -> :Nothing }\nimports I { a.b, inbound (M, N) from c\n  :T }\nhandle @H of :A with id :Text max 3\nconstant $c be 1\nextend schema :A with { q: :Text optional }"
        let bytes = Array(text.utf8)
        for index in bytes.indices {
            var variants = [Array(bytes[..<index]), bytes]
            variants[1].remove(at: index)
            for inserted in "}(\n\"".utf8 {
                var changed = bytes
                changed.insert(inserted, at: index)
                variants.append(changed)
            }
            for variant in variants {
                let broken = String(decoding: variant, as: UTF8.self)
                let validation = GesSchemaSet.validate(sources: [GesSchemaSource(name: "", text: broken)])
                XCTAssertEqual(validation.diagnostics.isEmpty, validation.schemas != nil, broken)
                var last = (0, 0)
                for diagnostic in validation.diagnostics {
                    let place = (diagnostic.sourceLocation?.line ?? 0, diagnostic.sourceLocation?.column ?? 0)
                    let end = (diagnostic.sourceLocation?.endLine ?? 0, diagnostic.sourceLocation?.endColumn ?? 0)
                    XCTAssertTrue(place >= last && place.0 > 0 && end >= place, broken)
                    last = place
                }
            }
        }
    }

    /// A megabyte of broken entries is read in one pass. The bound is far above the time it takes, so that only quadratic work fails.
    func testAMegabyteOfBrokenLinesIsReadInOnePass() {
        let kinds = [
            ("schema :A as {\n", "a b: 3\n"), ("schema :A as {\n", "a: (\n"), ("imports A {\n", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa b\n"), ("", "type :A as :Quantity(\n"),
            ("", "schema :A as {\n"), ("", "x\n"),
        ]
        for (head, line) in kinds {
            let text = head + String(repeating: line, count: (1_048_576 - head.utf8.count) / line.utf8.count)
            let start = Date()
            XCTAssertTrue(GesSchemaSet.validate(sources: [GesSchemaSource(name: "", text: text)]).hasErrors)
            XCTAssertLessThan(Date().timeIntervalSince(start), 60, line)
        }
    }

    private static func failure(_ sources: [GesSchemaSource]) -> GesSchemaError? {
        do {
            _ = try GesSchemaSet(sources: sources)
            return nil
        } catch { return error as? GesSchemaError }
    }

    private static func place(_ diagnostic: GesDiagnostic) -> String {
        guard let location = diagnostic.sourceLocation else { return "" }
        return "\(location.sourceName) \(location.line ?? 0):\(location.column ?? 0)-\(location.endLine ?? 0):\(location.endColumn ?? 0)"
    }
}
