// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptEditing
import Testing

// The layout itself belongs to the corpus (conformance/suites/formatting).
struct SourceFormatterTests {
    @Test func formatsEveryKindWithItsDefaults() {
        for (kind, source, expected) in [
            (GesSourceKind.script, "on A {\nemit B( )\n}", "on A {\n    emit B()\n}\n"), (.schema, "schema :S as {\na : :Number\n}", "schema :S as {\n  a: :Number\n}\n"), (.document, "a:[\n1\n]", "a: [\n  1\n]\n"),
        ] {
            let result = GesSourceFormatter.format(source, kind: kind)
            #expect(result.text == expected)
            #expect(result.errors.isEmpty)
        }
    }

    @Test func aBrokenSourceKeepsItsPlaces() {
        let text = "\u{FEFF}on A {\r\n  // é😀\r\n  emit B( }\r\n"
        let result = GesSourceFormatter.format(text, kind: .script)
        #expect(result.text == nil)
        #expect(result.errors.map(\.code) == ["parse.syntax"])
        let place = GesTextLines(text).place(of: result.errors[0].start)
        #expect(place.line == 3 && place.column == 11)
    }

    @Test func findsTheFirstComment() {
        #expect(GesSourceFormatter.firstComment("a: '// no'\nb: 1 // é\n", kind: .document) == 16)
        #expect(GesSourceFormatter.firstComment("a: 1\n", kind: .document) == nil)
    }
}
