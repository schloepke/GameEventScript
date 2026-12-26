// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax
import XCTest

/// The locations of many offsets of one text (GesDocumentLines) are those a walk from its start gives, for every offset: with a
/// byte order mark, every line break, characters of several bytes and lines longer than its interval. Mirrors the C# tests
/// (DocumentLinesTests).
final class DocumentLinesTests: XCTestCase {
    private static let pieces = ["a", "bc", "\n", "\r\n", "\r", "\r\r\n", "é", "€", "😀", "\t", "// long comment", "\u{FEFF}", "\n\n"]

    func testEveryOffsetHasTheLocationOfAWalkFromTheStart() {
        var state: UInt32 = 7

        func next(_ bound: Int) -> Int {
            state ^= state << 13
            state ^= state >> 17
            state ^= state << 5
            return Int(state % UInt32(bound))
        }

        for round in 0..<60 {
            var text = round % 3 == 0 ? "\u{FEFF}" : ""
            // Some texts have hardly a line break, some hardly anything else, and their breaks fall on both sides of the interval.
            let kinds = round % 4 == 1 ? 2 : round % 4 == 2 ? 6 : Self.pieces.count
            text += String(repeating: "x", count: next(300))
            for _ in 0..<next(1500) { text += Self.pieces[next(kinds)] }
            Self.compare(text)
        }

        Self.compare("")
        Self.compare(String(repeating: "\r", count: 255) + "\r\n" + String(repeating: "\n", count: 600))
        Self.compare(String(repeating: "x", count: 255) + "\r\n😀" + String(repeating: "y", count: 250) + "😀\r\n")
        for length in 252...256 { Self.compare(String(repeating: "x", count: length) + "😀" + String(repeating: "y", count: 252) + "😀") }
    }

    private static func compare(_ text: String) {
        let bytes = Array(text.utf8)
        let lines = GesDocumentLines(bytes)
        for offset in -1...bytes.count + 2 {
            let expected = GesDocumentSyntax.location(bytes, offset)
            let actual = lines.location(offset)
            if expected != actual { XCTFail("\(offset): \(actual) instead of \(expected) in \(text)") }
        }
    }

    // The header decides whether a text is a store file, before its length (specs/Documents.md#limits).
    func testATooLongTextIsAStoreFileOnlyWithAStoreHeader() {
        let filler = String(repeating: " ", count: 1_048_577)
        for start in ["a: 1", ":Schema(:Item)\nn: 1", "", "\u{FEFF}a: 1", "// :Store(@Item)\na: 1", ":Stores(@Item)"] {
            let other = GesDocumentReader.readStore(start + filler)
            XCTAssertFalse(other.isStore, start)
            XCTAssertNil(other.diagnostic)
            XCTAssertEqual(GesDocumentReader.read(start + filler).diagnostic, Self.limit)
        }

        for (start, types) in [("\u{FEFF}// c\n:Store(@B, @A)\n1: [:]", ["B", "A"]), (":Store(@A)", ["A"]), (":Store(@A, @A)", ["A"]), (":Store(", []), (":Store(@A) x", ["A"])] {
            let store = GesDocumentReader.readStore(start + filler)
            XCTAssertTrue(store.isStore, start)
            XCTAssertEqual(store.typeNames, types)
            XCTAssertTrue(store.items.isEmpty)
            XCTAssertEqual(store.diagnostic, Self.limit)
        }

        XCTAssertNil(GesDocumentReader.readStore(":Store(@A)" + filler.dropFirst(11)).diagnostic)
    }

    // The header alone, of a text of any length, and the limits of a highlighter: the public one keeps those of every document.
    func testTheHeaderAndTheHighlighterOfALongText() throws {
        let filler = String(repeating: " ", count: 1_048_577)
        let headers: [(String, GesDocumentSchemaSyntax)] = [
            (":Schema(:Item)\nn: 1", .type("Item")), ("\u{FEFF}// c\n:Schema('a.gess')", .file("a.gess")), ("n: 1", .none), (":Schema(:List)", .none), (":Store(@Item)", .none),
        ]
        for (text, schema) in headers {
            XCTAssertEqual(GesDocumentReader.readHeader(text + filler), schema, text)
            XCTAssertEqual(GesDocumentReader.read(text).schema, schema, text)
        }

        XCTAssertNil(GesDocumentReader.readStoreTypes("a: 1" + filler))
        XCTAssertEqual(GesDocumentReader.readStoreTypes("// c\n:Store(@B, @A)\n1: [:]" + filler), ["B", "A"])

        for text in ["n: 1" + filler, ":Store(@Item)\na: [n: 1]" + filler] {
            XCTAssertEqual(try GesSyntaxHighlighter(language: .gesd, maxInputLength: .max).highlight(text).diagnostics.map(\.code), [GesDocumentDiagnostic.limitExceeded])
            let shown = try GesSyntaxHighlighter(language: .gesd, maxInputLength: .max, maxDocumentScalars: text.utf8.count, maxDocumentItems: 10).highlight(text)
            XCTAssertTrue(shown.diagnostics.isEmpty)
        }
    }

    private static let limit = GesDocumentDiagnostic(GesDocumentDiagnostic.limitExceeded, 0, 0, limitName: "MaxLiteralInputScalars", limitValue: 1_048_576)

    // A name that repeats is found in short and in long lists of labels.
    func testRepeatedNamesOfLongListsAreFound() {
        for count in [3, 16, 17, 18, 40] {
            for repeated in [0, count / 2, count - 1] {
                let letters = Array("abcdefghijklmnopqrstuvwxyz")
                let names = (0..<count).map { "n\(letters[$0 / 26])\(letters[$0 % 26])" }

                func list(_ repeats: Bool, _ item: (String) -> String) -> String { (repeats ? names + [names[repeated]] : names).map(item).joined(separator: ", ") }

                let forms: [(Bool) -> String] = [
                    { "a: :Message(Hit(\(list($0) { $0 + ": 1" })))" },
                    { "a: :Handler(Hit(\(list($0) { $0 })))" },
                    { "a: :HandlerSet(Hit(\(list($0) { $0 })))" },
                ]
                for text in forms {
                    XCTAssertNil(GesDocumentReader.read(text(false)).diagnostic, text(false))
                    let error = GesDocumentReader.read(text(true)).diagnostic
                    XCTAssertEqual(error?.code, GesDocumentDiagnostic.duplicateKey, text(true))
                    XCTAssertEqual(error?.start, text(true).utf8.count - (text(true).hasSuffix(": 1))") ? 5 : 2) - 3, text(true))
                }

                let block = { "a: box " + list($0) { $0 + ": 1" } }
                XCTAssertNil(GesDocumentReader.read(block(false), names: true).diagnostic)
                XCTAssertEqual(GesDocumentReader.read(block(true), names: true).diagnostic?.code, GesDocumentDiagnostic.duplicateKey)
                let header = { ":Store(" + list($0) { "@N" + $0 } + ")\n" }
                XCTAssertNil(GesDocumentReader.readStore(header(false)).diagnostic)
                XCTAssertEqual(GesDocumentReader.readStore(header(true)).diagnostic?.code, GesDocumentDiagnostic.invalidSchemaHeader)
            }
        }
    }
}
