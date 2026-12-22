// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// A checked tag name, for native code that uses the same tag again and again (specs/PublicApi.md#tag-names).
///
/// The text is checked once, when the name is created. `GesValue.tag(_:)`, `GesMessageTags.init(_:_:)`,
/// `GameEventScriptHost.wants(_:tag:)` and `GameEventScriptMessage.hasTag(_:)` then take it without checking it again and
/// without throwing. A `static let` is its usual place.
///
/// Names are equal by their text and ordered by it, as Tag values are. A name is one tag of any schema or script; the enum
/// that generated code declares for a closed Tag, which adopts `GesTag`, is the choice among that Tag's cases, and
/// `try GesTagName(tag.rawValue)` gives the name of one of them.
public struct GesTagName: Hashable, Comparable, CustomStringConvertible, @unchecked Sendable {
    // The word of the text (GesNameWord).
    let word: UInt64
    // The immutable text of a long name, shared with the values made from it, so the name is safe to send; nil for a short
    // one, whose word holds the text.
    let payload: GesValueObject<GesTextPayload>?

    /// Checks a tag name without a leading `#`: an ASCII lowercase letter followed by ASCII letters or digits.
    ///
    /// - Throws: `GesMessageError.invalidTag` when `text` is empty or violates the tag name grammar.
    public init(_ text: String) throws(GesMessageError) {
        let word = GesNameWord.tag(text)
        guard word != GesNameWord.none else { throw .invalidTag }
        self.init(text, word: word)
    }

    // A text already checked, with its word.
    init(_ text: String, word: UInt64) {
        self.word = word
        payload = GesNameWord.isPacked(word) ? nil : GesValueObject(GesTextPayload(text: text, count: text.utf8.count))
    }

    // The word and the long text of a Tag value.
    init(word: UInt64, payload: GesValueObject<GesTextPayload>?) {
        self.word = word
        self.payload = payload
    }

    /// The name without a leading `#`.
    public var text: String { payload.map { $0.value.text } ?? GesNameWord.text(word) }

    /// The name as a tag literal, for example `#tracked`.
    public var description: String { "#" + text }

    /// Compares the texts.
    public static func == (left: Self, right: Self) -> Bool { left.word == right.word && (GesNameWord.isPacked(left.word) || left.text == right.text) }

    /// Hashes the text consistently with equality.
    public func hash(into hasher: inout Hasher) { hasher.combine(word) }

    /// Orders names by their text, as Tag values are ordered.
    public static func < (left: Self, right: Self) -> Bool {
        if GesNameWord.isPacked(left.word) && GesNameWord.isPacked(right.word) { return left.word < right.word }
        return GesText.scalarLess(left.text, right.text)
    }
}
