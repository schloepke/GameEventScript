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

    // The check of sets of imports is a call of its own on a set that loads: with the sources of a base set, in the order of all sources.
    func testSetsOfImportsAreCheckedOnALoadedSet() throws {
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "b.gess", text: "imports A { :Nothing, inbound Gone }")])
        let further = try GesSchemaSet(extending: set, sources: [GesSchemaSource(name: "a.gess", text: "imports B {\n  A\n  @None\n}")])
        let wrong = further.checkImportSets()
        XCTAssertEqual(["b.gess 1:13-1:21", "b.gess 1:31-1:35", "a.gess 3:3-3:8"], wrong.map(Self.place))
        XCTAssertTrue(wrong.allSatisfy { $0.code == "validate.unknownImport" && $0.phase == .validate && $0.severity == .error })
        XCTAssertEqual(wrong.map(\.message), further.checkImportSets().map(\.message))
        XCTAssertTrue(try GesSchemaSet(parsing: "schema :A as { b: :Boolean }").checkImportSets().isEmpty)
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

    func testTheErrorDescribesTheFirstOfSyntaxAndRuleErrors() {
        let sources = [
            GesSchemaSource(name: "b.gess", text: "schema :B as {\n  x: :Missing\n  y: 3\n}"),
            GesSchemaSource(name: "a.gess", text: "shared constant $a be 1\nschema :B as { z: :Number between 3 and 1 }"),
        ]
        guard let error = Self.failure(sources) else { return XCTFail("The sources are read") }
        XCTAssertEqual(["schema.unknownName", "b.gess", "2", "6"], [error.code, error.sourceName, "\(error.line)", "\(error.column)"])
        XCTAssertNil(error.other)
        XCTAssertEqual(["schema.unknownName", "schema.syntax", "schema.duplicateName", "schema.invalidRange"], error.diagnostics.map(\.code))
        XCTAssertEqual("b.gess", error.diagnostics[2].other?.sourceName)
    }

    /// Nobody knows what a source over its size limit declares, so no name is missing; what the others get wrong themselves is reported.
    func testASourceOverItsSizeLimitHidesEveryName() {
        let validation = GesSchemaSet.validate(sources: [
            GesSchemaSource(name: "a.gess", text: String(repeating: " ", count: 1_048_577)),
            GesSchemaSource(
                name: "b.gess",
                text: "schema :B as {\n  a: :Missing\n  b: @Missing\n  c: :Number between 0 and $missing\n  d: :Number between 3 and 1\n}\nmessages S as (Gone)"
            ),
        ])
        XCTAssertEqual(["schema.tooLarge", "schema.invalidRange"], validation.diagnostics.map(\.code))
    }

    /// Whatever stands in a source, `validate` returns, and there is a set exactly without a finding.
    func testRandomTextsNeverTrap() {
        let words = [
            "schema", ":A", ":B", "as", "{", "}", "(", ")", "[", "]", "with", "x", ":", "y:", ":Number", "between", "0", "and", "$c", "constant", "be", "message", "M", "messages", "@H", "handle", "of", "id", ":Text", "max",
            "8", "projection", "where", "=", "computed by", "+", "default", "network", "owns", "client", "server", "sends", "reliable", "|", ",", "\n", "\n", "optional", "extend", "open", "type", "tags", "#a", "let", "imports",
            "external", "extension", "function", "\"", "//", ":List", "depth", "key", "\0", "\u{fffd}", "é",
        ]
        var state: UInt64 = 20_270_101

        func next(_ bound: Int) -> Int {
            state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((state >> 33) % UInt64(bound))
        }

        for _ in 0..<20_000 {
            var text = ""
            for _ in 0..<next(60) {
                text += next(20) == 0 ? String(Unicode.Scalar(UInt8(next(256)))) : words[next(words.count)]
                if next(4) != 0 { text += " " }
            }
            let validation = GesSchemaSet.validate(sources: [GesSchemaSource(name: "", text: text)])
            XCTAssertEqual(validation.diagnostics.isEmpty, validation.schemas != nil, text)
        }
    }

    #if canImport(Darwin)
        /// A set that fails to load lets go of its declarations, also of those that hold each other.
        func testAFailedLoadLeavesNothingBehind() {
            let texts = [
                "schema :A as { with :A }\nschema :B as { with :C, b: :Missing }\nschema :C as { with :B }",
                "projection :P of :Q as { a }\nprojection :Q of :P as { a }",
                "schema :A as { a: :List(:A) max 3 depth 4, b: :A }\nschema :A as { c: :A }",
                "handle @A of :A attached to @B\nhandle @B of :B attached to @A\nschema :A as { b: @B, c: :Gone }\nschema :B as { a: @A }\nhandle @A of :A with id :Text max 8",
                "type :A as :B | :Number\ntype :B as :A | :Text max 8\nschema :C as { a: :A }",
                "handle @A of :A with id :Text max 8\nschema :A as { a: :Number }\nprojection :P of :A as { a } where b = 1\nwire message M(a: @A)\nnetwork :N as {\n  client sends M reliable\n  server owns @A as :P\n  client subscribes @B\n}",
                "open schema :A as { a :Number }\nextend schema :A with { b: :A optional }\nimports I { I }\nexternal :E as { a: :Gone }\nextension :a.b { function f(x: :Gone) }",
            ]

            func load(_ rounds: Int) -> Bool {
                var failed = true
                for _ in 0..<rounds { for text in texts { failed = failed && GesSchemaSet.validate(sources: [GesSchemaSource(name: "", text: text)]).hasErrors } }
                return failed
            }

            // XCTest keeps what it notes of a thrown error until the pool is empty.
            let warm = load(5)
            var before = malloc_statistics_t()
            malloc_zone_statistics(nil, &before)
            let counted = autoreleasepool { load(100) }
            var after = malloc_statistics_t()
            malloc_zone_statistics(nil, &after)
            XCTAssertTrue(warm && counted)
            XCTAssertLessThan(Int(after.blocks_in_use) - Int(before.blocks_in_use), 100)
        }
    #endif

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

    /// So are declarations that each break a rule, `#` being a number of their own.
    func testAMegabyteOfBrokenRulesIsCheckedInOnePass() {
        let kinds = [
            "schema :A# as { a: :B }\n", "schema :A as { a: :Number }\n", "schema :A# as { a: :Number default b }\n", "schema :A# as { a: :Number computed by b }\n",
            "projection :P# of :P as { a }\n",
        ]
        for line in kinds {
            var text = ""
            let parts = line.split(separator: "#", omittingEmptySubsequences: false)
            for number in 0..<((1_048_576 - 16) / (line.utf8.count + 5)) { text += parts.count == 1 ? line : "\(parts[0])\(number)\(parts[1])" }
            let start = Date()
            XCTAssertGreaterThan(GesSchemaSet.validate(sources: [GesSchemaSource(name: "", text: text)]).diagnostics.count, 10_000)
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
