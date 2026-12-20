// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Checks `GesSchemaValues.trimText` beyond the shared corpus with a comparison to a simple reference, and the declarations a
/// server reads.
final class TrimTextTests: XCTestCase {
    private static let whiteSpace: [Unicode.Scalar] =
        (Array(0x9...0xd) + [0x20, 0x85, 0xa0, 0x1680] + Array(0x2000...0x200a) + [0x2028, 0x2029, 0x202f, 0x205f, 0x3000]).map { Unicode.Scalar($0 as UInt32)! }

    private func text(_ scalars: some Sequence<Unicode.Scalar>) -> String {
        var view = String.UnicodeScalarView()
        view.append(contentsOf: scalars)
        return String(view)
    }

    func testEveryCodePointIsJudgedLikeTheListOfText() {
        let members = Set(Self.whiteSpace)
        for code in UInt32(0)...0xffff {
            guard let scalar = Unicode.Scalar(code) else { continue }
            let text = String(scalar)
            XCTAssertEqual(Array(GesSchemaValues.trimText(text).unicodeScalars), members.contains(scalar) ? [] : [scalar], String(code, radix: 16))
        }
    }

    // Looking for white space before the end at every place would take minutes for the long runs inside.
    func testRandomTextsAndLongRunsMatchTheReference() {
        var generator = SystemRandomNumberGenerator()
        let others = ["a", "b", "\u{1f}", "\u{200b}", "\u{2060}", "\u{feff}", "\u{301}", "😀"].map { $0.unicodeScalars.first! }
        for _ in 0..<20000 {
            let scalars = (0..<Int.random(in: 0..<12, using: &generator)).map { _ in (Int.random(in: 0..<3, using: &generator) == 0 ? others : Self.whiteSpace).randomElement(using: &generator)! }
            let trimmed = scalars.drop { Self.whiteSpace.contains($0) }.reversed().drop { Self.whiteSpace.contains($0) }.reversed()
            XCTAssertEqual(Array(GesSchemaValues.trimText(text(scalars)).unicodeScalars), Array(trimmed), "\(scalars)")
        }
        let inner = "x" + String(repeating: " ", count: 2_000_000) + "x"
        XCTAssertEqual(GesSchemaValues.trimText(inner), inner)
        XCTAssertEqual(GesSchemaValues.trimText("\n" + inner + "\t"), inner)
    }

    func testDeclarationsTellWhatIsTrimmed() throws {
        let types = "type :Raw as :Text max 8 untrimmed\nwire message Say(a: :Text max 8, b: :Raw, c: :List(:Text max 8 untrimmed) max 2)\n"
        let routes = "  client sends Say reliable\n}\n"
        let set = try GesSchemaSet(parsing: types + "network :Plain as {\n" + routes + "network :Game as {\n  trim text from client\n" + routes)
        XCTAssertFalse(try set.network("Plain").trimsText)
        XCTAssertTrue(try set.network("Game").trimsText)
        let fields = try set.schema("Say").fields
        XCTAssertFalse(fields[0].alternatives[0].isUntrimmed)
        XCTAssertTrue(fields[1].alternatives[0].isUntrimmed)
        XCTAssertFalse(fields[2].alternatives[0].isUntrimmed)
        XCTAssertTrue(fields[2].alternatives[0].element[0].isUntrimmed)
        // The encoding never depends on the word.
        let parameters = GesSchemaParameters()
        let value = try GesValue(literal: "[t: \" a \"]")
        XCTAssertEqual(
            try GesSchemaValues.encode(GesSchemaSet(parsing: "schema :S as { t: :Text max 8 }").schema("S").bind(parameters: parameters), value),
            try GesSchemaValues.encode(GesSchemaSet(parsing: "schema :S as { t: :Text max 8 untrimmed }").schema("S").bind(parameters: parameters), value)
        )
    }
}
