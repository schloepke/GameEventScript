// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// What only the API of document validation shows: its texts, parameters and limits. The findings themselves belong to the corpus
/// (conformance/suites/api/document-errors.md). Mirrors the C# tests (GesDocumentValidationTests); the stack it takes is tested by
/// `CompilerStackDepthTests`.
final class DocumentValidationTests: XCTestCase {
    private static let tree = "schema :Node as {\n  name: :Text max 4\n  children: :List(:Node) max 4 depth 40 optional\n}\n"

    private func set(_ text: String) throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "a.gess", text: text)]) }

    func testASoundDocumentHasNoFindings() throws {
        for validation in [GesDocument.validate("a: 1\n"), try set(Self.tree).validateDocument(":Schema(:Node)\nname: 'a'\n")] {
            XCTAssertFalse(validation.hasErrors)
            XCTAssertTrue(validation.diagnostics.isEmpty)
        }
    }

    func testFindingsHaveTheTextsOfTheThrownErrors() throws {
        let text = "a: word\nb: 2\nc [1]\n"
        let validation = GesDocument.validate(text)
        XCTAssertTrue(validation.hasErrors)
        XCTAssertEqual(validation.diagnostics.count, 2)
        let first = validation.diagnostics[0]
        XCTAssertEqual(first.phase, .document)
        XCTAssertEqual(first.severity, .error)
        XCTAssertEqual(first.message, "Text values must be quoted.")
        XCTAssertEqual(first.sourceLocation, GesSourceLocation(sourceName: "", line: 1, column: 4, endLine: 1, endColumn: 8, moduleName: ""))
        XCTAssertThrowsError(try GesDocument(parsing: text)) { error in
            XCTAssertEqual((error as? GesDocumentError)?.code, first.code)
        }

        let document = ":Schema(:Node)\nname: 'abcde'\n"
        let set = try set(Self.tree)
        let errors = set.validateDocument(document).diagnostics
        XCTAssertEqual(errors.count, 1)
        XCTAssertEqual(errors[0].phase, .schema)
        XCTAssertThrowsError(try set.checkDocument(document)) { error in
            let thrown = error as? GesSchemaError
            XCTAssertEqual(thrown?.code, errors[0].code)
            XCTAssertEqual(thrown?.message, errors[0].message)
        }
    }

    func testTheRestBehindAHundredIsCounted() {
        for (count, rest) in [(100, ""), (101, "There is 1 more error, here."), (250, "There are 150 more errors, the first of them here.")] {
            let found = GesDocument.validate("a: 1\n" + (0..<count).map { "k\($0): word\n" }.joined()).diagnostics
            XCTAssertEqual(found.count, min(count, 101))
            if rest.isEmpty { continue }
            XCTAssertEqual(found[100].code, "document.moreErrors")
            XCTAssertEqual(found[100].message, rest)
            XCTAssertEqual(found[100].sourceLocation?.line, 102)
        }
    }

    func testParametersBindTheBoundsOfAValidation() throws {
        let set = try set("parameter most: :Number\nschema :A as { x: :Number integer between 0 and most, y: :Number between 0 and 1 }")
        let text = ":Schema(:A)\nx: 9\ny: 2\n"
        XCTAssertEqual(set.validateDocument(text).diagnostics.count, 1)
        XCTAssertEqual(set.validateDocument(text, parameters: try GesSchemaParameters().with("most", literal: "5")).diagnostics.count, 2)
        let wrong = set.validateDocument(text, parameters: try GesSchemaParameters().with("most", literal: "5m")).diagnostics
        XCTAssertEqual(wrong.map(\.code), ["schema.unitMismatch"])
        XCTAssertNil(wrong.first?.sourceLocation)
    }

    // Each file has its own hundred, and its rest is told at its end.
    func testAStoreCountsTheErrorsOfEachFile() throws {
        struct Files: GesStoreFiles {
            func read(root: String, path: String) -> String? {
                ":Store(@Node)\n" + (0..<120).map { "\(root)\($0): [name: 'abcde']\n" }.joined() + (root == "b" ? "c: word\n" : "")
            }
        }

        let type = try set("handle @Node of :Node with id :Text max 8\n" + Self.tree).handleType("Node")
        XCTAssertThrowsError(try GesStore.read(type, roots: [GesStoreRoot(name: "a", path: "a.gesd"), GesStoreRoot(name: "b", path: "b.gesd")], files: Files())) { error in
            guard let found = (error as? GesStoreError)?.diagnostics, found.count == 202 else { return XCTFail("\(error)") }
            for (index, root, rest) in [(100, "a", 20), (201, "b", 21)] {
                XCTAssertEqual(found[index].code, "document.moreErrors")
                XCTAssertEqual(found[index].message, "There are \(rest) more errors, the first of them here.")
                XCTAssertEqual(found[index].location.moduleName, root)
                XCTAssertEqual(found[index].location.line, 102)
            }
        }
    }
}
