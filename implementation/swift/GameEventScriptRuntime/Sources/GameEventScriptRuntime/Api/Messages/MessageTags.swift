// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Checked delivery tags: normalized, unique and in first-occurrence order (specs/PublicApi.md#message-tags).
///
/// The tags are checked once, when they are created, so a message built or derived with them never checks them again.
/// Immutable and reusable for any number of messages; sharing them copies no tag.
public struct GesMessageTags: RandomAccessCollection, Hashable, Sendable, CustomStringConvertible {
    let tags: [String]

    /// The tags without any tag.
    public static let empty = GesMessageTags(normalized: [])

    /// Checks and normalizes tags as `GameEventScriptMessage.withTags(_:)` does: a leading `#` and surrounding ASCII spaces
    /// and tabs are removed, empty tags are skipped, and a repeated tag keeps its first occurrence.
    ///
    /// - Throws: `GesMessageError.invalidTag` when a tag is not a portable lowercase tag name after normalization.
    public init(_ tags: [String]) throws { self.tags = try GameEventScriptMessage.normalizeTags(tags) }

    /// Takes the tags of a message, which are already checked, without checking or copying them.
    public init(of message: GameEventScriptMessage) { tags = message.tags }

    init(normalized: [String]) { tags = normalized }

    /// The position of the first tag.
    public var startIndex: Int { 0 }

    /// The position after the last tag.
    public var endIndex: Int { tags.count }

    /// The normalized tag name, without a leading `#`, at an existing position.
    public subscript(position: Int) -> String { tags[position] }

    /// Formats the tags as tag literals separated by `, `, for example `#radio, #urgent`; empty without tags.
    public var description: String { tags.map { "#" + $0 }.joined(separator: ", ") }
}
