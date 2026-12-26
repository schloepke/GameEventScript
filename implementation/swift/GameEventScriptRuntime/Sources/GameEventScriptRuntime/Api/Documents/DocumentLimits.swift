// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// How large each document text of a store may be: a store file, a file it imports and a state document
/// (specs/HostRuntime.md#store-document-limits). How deep values nest is fixed and no option.
public struct GesDocumentLimits: Hashable, Sendable {
    // The limits of a host's stores. No other code spells these numbers.
    private static let storeInputScalars = 16_777_216
    private static let storeItems = 1_048_576

    /// The limits of every document, which are those of the literal parsing API; also those of `GesDocumentLimits()`.
    public static let `default` = GesDocumentLimits()

    /// The larger limits a host loads and prints its stores with unless it is given others.
    public static let stores = GesDocumentLimits(maxInputScalars: storeInputScalars, maxItems: storeItems)

    /// The most Unicode scalars of one text; 0 or less means no limit. Reading a longer text is `document.limitExceeded` with
    /// the limit name `MaxLiteralInputScalars`.
    public var maxInputScalars: Int

    /// The most entries and items of one text, all types and nested values together; 0 or less means no limit. One more is
    /// `document.limitExceeded` with the limit name `MaxLiteralItems`. Items take far more memory than characters while a text
    /// is read, so this limit bounds the memory a foreign text can ask for.
    public var maxItems: Int

    /// Creates limits; an omitted one is that of ``default``.
    ///
    /// - Parameters:
    ///   - maxInputScalars: The most Unicode scalars of one text; 0 or less means no limit.
    ///   - maxItems: The most entries and items of one text; 0 or less means no limit.
    public init(maxInputScalars: Int? = nil, maxItems: Int? = nil) {
        self.maxInputScalars = maxInputScalars ?? GesDocumentReader.maximumInputScalars
        self.maxItems = maxItems ?? GesDocumentReader.maximumItems
    }

    /// Measures how much of these limits a document text uses, for example one a host has just printed, so that an application
    /// can warn before a print is refused (specs/HostRuntime.md#store-document-limits).
    ///
    /// The numbers are exact, those every read of the text compares with its limits. Counting the items reads the whole text once,
    /// without building its values, and takes the time and memory of that; a text beyond the limits is measured as well. Nothing is
    /// kept. A text never has more items than characters, so one much shorter than both limits needs no measurement.
    ///
    /// - Parameter text: A store document or any other document; an empty text uses nothing.
    /// - Returns: The characters and items of the text and these limits.
    /// - Throws: ``GesDocumentError`` when the text is no document that can be read, or nests too deep, so its items cannot be
    ///   counted. A text that ``GameEventScriptHost/printStores(_:format:)`` or ``GesStorageCommit/printStores(_:format:)``
    ///   returned never fails.
    public func measure(_ text: String) throws(GesDocumentError) -> GesDocumentUsage {
        let (items, error) = GesDocumentReader.countItems(text)
        if let error {
            let diagnostic = error.diagnostic
            throw GesDocumentError(code: diagnostic.code, line: error.line, column: error.column, limitName: diagnostic.limitName, limit: diagnostic.limitValue)
        }
        return GesDocumentUsage(inputScalars: text.unicodeScalars.count, items: items, limits: self)
    }

    // The limits as the reader takes them.
    var scalars: Int { maxInputScalars > 0 ? maxInputScalars : .max }

    var items: Int { maxItems > 0 ? maxItems : .max }
}
