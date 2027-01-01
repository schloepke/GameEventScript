// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptSyntax
import XCTest

final class HighlightingTests: XCTestCase {
    func testSharedMarkdownCasesMatchKindsAndDiagnostics() throws {
        var root = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        while !FileManager.default.fileExists(atPath: root.appendingPathComponent("conformance/highlighting/SyntaxHighlighting.md").path) {
            guard root.path != "/" else { return XCTFail("Repository root missing") }
            root.deleteLastPathComponent()
        }
        let markdown = try String(contentsOf: root.appendingPathComponent("conformance/highlighting/SyntaxHighlighting.md"), encoding: .utf8) as NSString
        let regex = try NSRegularExpression(pattern: "```highlight\\s*\\n(.*?)\\n```", options: [.dotMatchesLineSeparators])
        let cases = regex.matches(in: markdown as String, range: NSRange(location: 0, length: markdown.length))
        XCTAssertGreaterThanOrEqual(cases.count, 50)
        for match in cases {
            let data = try JSONSerialization.jsonObject(with: Data(markdown.substring(with: match.range(at: 1)).utf8)) as! [String: Any]
            let name = data["name"] as! String
            let source = data["source"] as! String
            let length = (source as NSString).length
            let highlighter = try GesSyntaxHighlighter(language: GesSyntaxLanguage(rawValue: data["language"] as! String)!)
            let setup = data["validation"] as? [String: Any]
            let result =
                try setup.map {
                    try highlighter.language == .gess
                        ? highlighter.highlight(validateSchemas(source, $0), sourceName: "source.gess") : highlighter.highlight(validate(source, $0), sourceName: "source.ges")
                } ?? highlighter.highlight(source)
            XCTAssertTrue(result.isComplete, name)
            guard result.isComplete else { continue }
            let units = expand(result.spans, length: length)
            for expected in data["expect"] as! [[String: Any]] {
                guard let range = select(source, expected, name) else { continue }
                for unit in units[range] { XCTAssertEqual(unit.kind.rawValue, expected["kind"] as? String, name + ": " + (expected["text"] as! String)) }
            }

            if let expected = data["diagnostics"] as? [[String: Any]] {
                XCTAssertEqual(result.diagnostics.count, expected.count, name)
                for (diagnostic, expected) in zip(result.diagnostics, expected) {
                    guard let range = select(source, expected, name) else { continue }
                    XCTAssertEqual(diagnostic.code, expected["code"] as? String, name)
                    XCTAssertEqual(diagnostic.start, range.lowerBound, name)
                    XCTAssertEqual(diagnostic.length, range.count, name)
                    XCTAssertEqual(diagnostic.severity, expected["severity"] as? String == "warning" ? .warning : .error, name)
                }
            }

            for span in result.spans { XCTAssertEqual(span.diagnostics, result.diagnostics.filter { overlaps($0, span, length) }, name) }
            let ansi = try GesAnsiRenderer.render(source, spans: result.spans)
            XCTAssertEqual(ansi.replacingOccurrences(of: "\u{1b}\\[[0-9;]*m", with: "", options: .regularExpression), source, name)
        }
    }

    private func validateSchemas(_ source: String, _ setup: [String: Any]) -> GesSchemaValidation {
        let others = (setup["sources"] as? [String: String] ?? [:]).map { GesSchemaSource(name: $0.key, text: $0.value) }
        return GesSchemaSet.validate(sources: [GesSchemaSource(name: "source.gess", text: source)] + others)
    }

    private func validate(_ source: String, _ setup: [String: Any]) throws -> GesScriptValidation {
        let validator = GesScriptValidator()
        if let schemas = setup["schemas"] as? [String] {
            validator.withSchemas(try GesSchemaSet(sources: schemas.enumerated().map { .init(name: "schema\($0.offset + 1)", text: $0.element) }), open: setup["open"] as? [String])
        }
        validator.withImports(setup["imports"] as? [String] ?? [])
        if let strictness = setup["messages"] as? String { validator.withMessageStrictness(["off": .off, "warn": .warn, "error": .error][strictness]!) }
        validator.addScript(source, sourceName: "source.ges")
        for (name, text) in setup["sources"] as? [String: String] ?? [:] { validator.addScript(text, sourceName: name) }
        return validator.validate()
    }

    func testAValidationShowsOnlyASourceItHas() throws {
        let validation = GesScriptValidator().addScript("on Go() { emit Out(x) }").addScript("on A() {}", sourceName: "a.ges").addScript("on B() { emit Out(y) }", sourceName: "a.ges").validate()
        let highlighter = try GesSyntaxHighlighter()
        XCTAssertEqual(try highlighter.highlight(validation, sourceName: "UnknownSource").diagnostics.filter { $0.severity == .error }.map(\.code), ["validate.unresolvedVariable"])
        XCTAssertFalse(try highlighter.highlight(validation, sourceName: "a.ges").diagnostics.contains { $0.severity == .error })
        XCTAssertThrowsError(try highlighter.highlight(validation, sourceName: "b.ges"))
        XCTAssertThrowsError(try GesSyntaxHighlighter(language: .gesa).highlight(validation, sourceName: "a.ges"))
        XCTAssertFalse(try GesSyntaxHighlighter(maxInputLength: 4).highlight(validation, sourceName: "a.ges").isComplete)
    }

    func testAValidationOfSchemasShowsOnlyASourceItHas() throws {
        let set = try GesSchemaSet(sources: [.init(name: "base.gess", text: "schema :A as { b: :Boolean }")])
        let sources = [
            GesSchemaSource(name: "x.gess", text: "schema :B as { a: :A, c: :C }"), GesSchemaSource(name: "x.gess", text: "schema :D as { e: :E, f: :F }"), GesSchemaSource(name: "y.gess", text: ""),
        ]
        let validation = GesSchemaSet.validate(extending: set, sources: sources)
        let highlighter = try GesSyntaxHighlighter(language: .gess)
        XCTAssertEqual(validation.diagnostics.count, 3)
        // The first source with the name, with its own errors alone.
        let shown = try highlighter.highlight(validation, sourceName: "x.gess").diagnostics
        XCTAssertEqual(shown.map(\.start), [(sources[0].text as NSString).range(of: ":C").location])
        XCTAssertEqual(shown.map(\.length), [2])
        XCTAssertTrue(try highlighter.highlight(validation, sourceName: "y.gess").spans.isEmpty)
        XCTAssertTrue(try highlighter.highlight(validation, sourceName: "base.gess").diagnostics.isEmpty)
        XCTAssertThrowsError(try highlighter.highlight(validation, sourceName: "z.gess"))
        XCTAssertThrowsError(try GesSyntaxHighlighter().highlight(validation, sourceName: "x.gess"))
        XCTAssertFalse(try GesSyntaxHighlighter(language: .gess, maxInputLength: 4).highlight(validation, sourceName: "x.gess").isComplete)
        XCTAssertTrue(try highlighter.highlight(GesSchemaSet.validate(extending: set, sources: []), sourceName: "base.gess").diagnostics.isEmpty)
    }

    // Each error is placed from the one before, whatever of them share a line or a place.
    func testAValidationOfSchemasPlacesEveryError() throws {
        let line = (0..<5000).map { "schema :A\($0) as { b: :B } " }.joined()
        let shown = try GesSyntaxHighlighter(language: .gess, maxInputLength: 1 << 20).highlight(GesSchemaSet.validate(sources: [.init(name: "x.gess", text: line)]), sourceName: "x.gess").diagnostics
        XCTAssertEqual(shown.count, 5000)
        let bytes = Array(line.utf8)
        XCTAssertTrue(shown.allSatisfy { $0.length == 2 && bytes[$0.start..<$0.start + 3].elementsEqual(":B ".utf8) })
    }

    func testAByteOrderMarkMovesNoFindingOfAValidation() throws {
        let source = "\u{feff}on Go() { emit Out(x) }"
        let result = try GesSyntaxHighlighter().highlight(GesScriptValidator().addScript(source).validate(), sourceName: "UnknownSource")
        XCTAssertEqual(result.diagnostics.filter { $0.severity == .error }.map(\.start), [(source as NSString).range(of: "x").location])
    }

    func testDiagnosticsWithoutLengthBelongToTheSpanAtTheirPosition() throws {
        let result = try GesSyntaxHighlighter().highlight("on Start() {")
        XCTAssertFalse(result.diagnostics.isEmpty)
        XCTAssertTrue(result.diagnostics.allSatisfy { $0.start == 12 && $0.length == 0 })
        XCTAssertEqual(result.spans.last?.diagnostics, result.diagnostics)
        XCTAssertTrue(result.spans.dropLast().allSatisfy { $0.diagnostics.isEmpty })
    }

    func testBoundsAndInvalidApiInputsAreExplicit() throws {
        let small = try GesSyntaxHighlighter(maxInputLength: 4)
        XCTAssertFalse(small.highlight("12345").isComplete)
        XCTAssertTrue(small.highlight("12345").spans.isEmpty)
        XCTAssertTrue(small.highlight("12345").diagnostics.isEmpty)
        XCTAssertTrue(small.highlight("").isComplete)
        XCTAssertTrue(small.highlight("").spans.isEmpty)
        XCTAssertThrowsError(try GesSyntaxHighlighter(maxInputLength: 0))
        let spans = small.highlight("1234").spans
        XCTAssertThrowsError(try GesAnsiRenderer.render("1", spans: spans))
        XCTAssertThrowsError(try GesAnsiRenderer.render("1234", spans: spans) { _ in 123 })
        XCTAssertEqual(try GesAnsiRenderer.render("1234", spans: spans) { _ in 31 }, "\u{1b}[31m1234\u{1b}[0m")
    }

    // The UTF-16 range a case selects by text, occurrence and the optional `after` and `length`.
    private func select(_ source: String, _ expected: [String: Any], _ name: String) -> Range<Int>? {
        let text = source as NSString
        let snippet = expected["text"] as! String
        var start = 0
        var range = NSRange(location: NSNotFound, length: 0)
        for _ in 0...(expected["occurrence"] as? Int ?? 0) {
            range = text.range(of: snippet, options: [.literal], range: NSRange(location: start, length: text.length - start))
            if range.location == NSNotFound { break }
            start = range.location + 1
        }
        XCTAssertNotEqual(range.location, NSNotFound, name + ": " + snippet)
        guard range.location != NSNotFound else { return nil }
        let lower = expected["after"] as? Bool == true ? NSMaxRange(range) : range.location
        return lower..<(lower + (expected["length"] as? Int ?? range.length))
    }

    private func overlaps(_ diagnostic: GesHighlightDiagnostic, _ span: GesHighlightSpan, _ length: Int) -> Bool {
        let start = min(diagnostic.start, max(length - 1, 0))
        let end = max(diagnostic.start + diagnostic.length, start + 1)
        return start < span.start + span.length && span.start < end
    }

    private func expand(_ spans: [GesHighlightSpan], length: Int) -> [GesHighlightSpan] {
        var units: [GesHighlightSpan] = []
        for span in spans {
            XCTAssertEqual(span.start, units.count)
            XCTAssertGreaterThan(span.length, 0)
            units += Array(repeating: span, count: span.length)
        }
        XCTAssertEqual(units.count, length)
        return units
    }
}
