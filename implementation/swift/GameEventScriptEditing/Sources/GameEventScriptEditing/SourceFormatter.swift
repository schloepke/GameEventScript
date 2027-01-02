// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The kind of a source that the formatter lays out.
public enum GesSourceKind: Sendable {
    /// A script, `.ges`.
    case script
    /// A schema, `.gess`.
    case schema
    /// A document, `.gesd`.
    case document
}

/// An error for which a source is not formatted, at a UTF-8 range of its text.
public struct GesFormatError: Sendable {
    /// The stable code, that of the syntax error or `format.changedSource`.
    public let code: String
    /// The text for people; its wording is not stable.
    public let message: String
    /// The UTF-8 offset where the error starts.
    public let start: Int
    /// The UTF-8 offset behind the error.
    public let end: Int
}

/// A formatted source, or the errors for which it was left as it is.
public struct GesFormatResult: Sendable {
    /// The formatted text, nil with errors.
    public let text: String?
    /// The errors, empty with a text.
    public let errors: [GesFormatError]
}

/// The one formatter of scripts, schemas and documents (specs/Layout.md). It changes only white space and line breaks, which it checks
/// itself before it returns a text.
public enum GesSourceFormatter {
    /// The code of a defect of the formatter, which then leaves the source as it is.
    public static let changedSource = "format.changedSource"

    /// Formats a source with the settings, or with the defaults of its kind.
    public static func format(_ text: String, kind: GesSourceKind, options: GesLayoutOptions? = nil) -> GesFormatResult {
        let options = options ?? .defaults(of: kind)
        let source = GesLayoutSource.read(text, kind)
        if !source.errors.isEmpty { return GesFormatResult(text: nil, errors: source.errors) }
        let before = source.tokens
        // The decisions to break a long line that the language does not allow at their place.
        var refused: Set<Int> = []
        while true {
            let layout = GesLayout(source.bytes, before, options, refused)
            let bytes = layout.write()
            if bytes == source.bytes { return GesFormatResult(text: text, errors: []) }
            let formatted = String(decoding: bytes, as: UTF8.self)
            let result = GesLayoutSource.read(formatted, kind)
            guard let changed = changedAt(source, before, result) else { return GesFormatResult(text: formatted, errors: []) }
            if let decision = layout.decision(at: result.errors.first.map { layout.token(at: $0.start) } ?? changed), refused.insert(decision).inserted { continue }
            let message = "The formatter would change the meaning of the source here, so the source stays as it is. This is a defect of the formatter."
            return GesFormatResult(text: nil, errors: [GesFormatError(code: changedSource, message: message, start: before[changed].start, end: before[changed].end)])
        }
    }

    /// The UTF-8 offset of the first comment of a source without errors, or nil.
    public static func firstComment(_ text: String, kind: GesSourceKind) -> Int? {
        GesLayoutSource.read(text, kind).tokens.first { $0.kind == .comment }?.start
    }

    // The first token that is another one in the formatted text, or starts another part in it; nil without one.
    private static func changedAt(_ source: GesLayoutSource, _ tokens: [GesLayoutToken], _ formatted: GesLayoutSource) -> Int? {
        for (index, token) in tokens.enumerated() {
            if index >= formatted.tokens.count { return index }
            let other = formatted.tokens[index]
            if token.kind != other.kind || token.flags.contains(.head) != other.flags.contains(.head) || token.end - token.start != other.end - other.start
                || source.bytes[token.start..<token.end] != formatted.bytes[other.start..<other.end]
            {
                return index
            }
        }
        if !formatted.errors.isEmpty || formatted.tokens.count > tokens.count { return 0 }
        for (index, part) in source.shape.enumerated() where index >= formatted.shape.count || part != formatted.shape[index] { return min(part.start, tokens.count - 1) }
        return formatted.shape.count > source.shape.count ? 0 : nil
    }
}

/// The places of a text as findings name them: lines and Unicode scalars from 1, without a leading byte order mark.
public struct GesTextLines {
    private let bytes: [UInt8]

    /// Takes the text whose places are asked for.
    public init(_ text: String) { bytes = Array(text.utf8) }

    init(_ bytes: [UInt8]) { self.bytes = bytes }

    /// The one-based line and column of a UTF-8 offset.
    public func place(of offset: Int) -> (line: Int, column: Int) { GesDocumentSyntax.location(bytes, offset) }

    // The offset of a place; that of a column behind the end of its line is this end.
    func offset(line: Int?, column: Int?) -> Int {
        guard let line, line > 0 else { return 0 }
        var index = GesTextBytes.start(bytes)
        for _ in 1..<line {
            index = GesTextBytes.lineEnd(bytes, index)
            if index == bytes.count { return index }
            index += bytes[index] == 13 && index + 1 < bytes.count && bytes[index + 1] == 10 ? 2 : 1
        }
        for _ in 1..<max(column ?? 1, 1) {
            if index == bytes.count || GesTextBytes.isLineBreak(bytes[index]) { break }
            index = GesTextBytes.scalarEnd(bytes, index)
        }
        return index
    }
}

// The bytes of a text as the lexers see them.
enum GesTextBytes {
    // Behind a leading byte order mark.
    static func start(_ bytes: [UInt8]) -> Int { bytes.starts(with: [0xEF, 0xBB, 0xBF]) ? 3 : 0 }

    static func isInlineSpace(_ byte: UInt8) -> Bool { byte == 32 || byte == 9 }

    static func isLineBreak(_ byte: UInt8) -> Bool { byte == 10 || byte == 13 }

    static func isSpace(_ byte: UInt8) -> Bool { isInlineSpace(byte) || isLineBreak(byte) }

    static func isComment(_ bytes: [UInt8], _ index: Int) -> Bool { bytes[index] == 47 && index + 1 < bytes.count && bytes[index + 1] == 47 }

    static func lineEnd(_ bytes: [UInt8], _ index: Int) -> Int {
        var index = index
        while index < bytes.count && !isLineBreak(bytes[index]) { index += 1 }
        return index
    }

    static func lineStart(_ bytes: [UInt8], _ index: Int) -> Int {
        var index = index
        while index > 0 && !isLineBreak(bytes[index - 1]) { index -= 1 }
        return index
    }

    static func scalarEnd(_ bytes: [UInt8], _ index: Int) -> Int {
        var end = index + 1
        while end < bytes.count && bytes[end] & 0xC0 == 0x80 { end += 1 }
        return end
    }
}
