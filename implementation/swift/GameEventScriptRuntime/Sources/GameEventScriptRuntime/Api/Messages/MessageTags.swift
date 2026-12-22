// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Checked delivery tags: normalized, unique and in first-occurrence order (specs/PublicApi.md#message-tags).
///
/// The tags are checked once, when they are created, so a message built or derived with them never checks them again.
/// Immutable and reusable for any number of messages; sharing them copies no tag.
public struct GesMessageTags: RandomAccessCollection, Hashable, Sendable, CustomStringConvertible {
    let tags: [String]
    // The words of the first tags (GesNameWord), kept in place so that they never allocate; further tags compare as texts.
    let words: GesTagWords

    /// The tags without any tag.
    public static let empty = GesMessageTags(normalized: [], words: GesTagWords())

    /// Checks and normalizes tags as `GameEventScriptMessage.withTags(_:)` does: a leading `#` and surrounding ASCII spaces
    /// and tabs are removed, empty tags are skipped, and a repeated tag keeps its first occurrence.
    ///
    /// - Throws: `GesMessageError.invalidTag` when a tag is not a portable lowercase tag name after normalization.
    public init(_ tags: [String]) throws {
        // Tags already normalized and unique, the usual case, share the given array.
        var words = GesTagWords()
        for index in tags.indices {
            let word = GesNameWord.tag(tags[index])
            guard word != GesNameWord.none, !words.contains(word), index < GesTagWords.count else {
                self = try Self.normalizing(tags)
                return
            }
            words.append(word)
        }
        self.init(normalized: tags, words: words)
    }

    /// Takes tag names, which are already checked; a repeated name keeps its first occurrence.
    public init(_ first: GesTagName, _ others: GesTagName...) {
        var builder = Builder(capacity: others.count + 1)
        builder.append(first)
        for name in others { builder.append(name) }
        self = builder.build()
    }

    /// Takes the tags of a message, which are already checked, without checking or copying them.
    public init(of message: GameEventScriptMessage) { self = message.checkedTags }

    init(normalized: [String], words: GesTagWords) {
        tags = normalized
        self.words = words
    }

    /// The position of the first tag.
    public var startIndex: Int { 0 }

    /// The position after the last tag.
    public var endIndex: Int { tags.count }

    /// The normalized tag name, without a leading `#`, at an existing position.
    public subscript(position: Int) -> String { tags[position] }

    /// Formats the tags as tag literals separated by `, `, for example `#radio, #urgent`; empty without tags.
    public var description: String { tags.map { "#" + $0 }.joined(separator: ", ") }

    /// Compares the tag names in order.
    public static func == (left: Self, right: Self) -> Bool { left.words == right.words && left.tags == right.tags }

    /// Hashes the tag names in order.
    public func hash(into hasher: inout Hasher) { hasher.combine(tags) }

    // Whether one of the tags is the name.
    @inline(__always)
    func contains(_ name: GesTagName) -> Bool {
        if words.contains(name.word) { return GesNameWord.isPacked(name.word) || containsText(name, from: 0) }
        return tags.count > GesTagWords.count && containsText(name, from: GesTagWords.count)
    }

    private func containsText(_ name: GesTagName, from start: Int) -> Bool {
        let text = name.text
        for index in start..<tags.count where tags[index] == text { return true }
        return false
    }

    // These tags followed by the further ones of tags, in first-occurrence order.
    func merging(_ other: GesMessageTags) -> GesMessageTags {
        if other.tags.isEmpty { return self }
        if tags.isEmpty { return other }
        var merged = tags
        var words = words
        for index in other.tags.indices {
            let tag = other.tags[index]
            let word = index < GesTagWords.count ? other.words[index] : GesNameWord.tag(tag)
            if words.contains(word) ? GesNameWord.isPacked(word) || merged.contains(tag) : merged.count > GesTagWords.count && merged.contains(tag) { continue }
            if merged.count == tags.count { merged.reserveCapacity(tags.count + other.tags.count - index) }
            if merged.count < GesTagWords.count { words.append(word) }
            merged.append(tag)
        }
        return GesMessageTags(normalized: merged, words: words)
    }

    private static func normalizing(_ tags: [String]) throws -> GesMessageTags {
        var builder = Builder(capacity: tags.count)
        for tag in tags { try builder.append(checking: tag) }
        return builder.build()
    }

    // Collects checked, unique tags.
    struct Builder {
        private var tags: [String] = []
        private var words = GesTagWords()

        init(capacity: Int) { tags.reserveCapacity(capacity) }

        // Checks and normalizes a tag as given; an empty one is skipped.
        mutating func append(checking tag: String) throws(GesMessageError) {
            let word = try GameEventScriptMessage.checkTagName(tag)
            if GesNameWord.isPacked(word) { return append(GesNameWord.text(word), word: word) }
            if word != GesNameWord.none { append(GameEventScriptMessage.normalizedTagName(tag), word: word) }
        }

        mutating func append(_ name: GesTagName) { append(name.text, word: name.word) }

        // Adds a checked tag; a repeated one is skipped.
        mutating func append(_ tag: String, word: UInt64) {
            if words.contains(word) ? GesNameWord.isPacked(word) || tags.contains(tag) : tags.count > GesTagWords.count && tags.contains(tag) { return }
            if tags.count < GesTagWords.count { words.append(word) }
            tags.append(tag)
        }

        func build() -> GesMessageTags { GesMessageTags(normalized: tags, words: words) }
    }
}

// The words of up to four tags in place; unused places hold GesNameWord.none, which is the word of no tag.
struct GesTagWords: Hashable, Sendable {
    static let count = 4

    private var first: UInt64 = 0, second: UInt64 = 0, third: UInt64 = 0, fourth: UInt64 = 0

    @inline(__always)
    func contains(_ word: UInt64) -> Bool { word == first || word == second || word == third || word == fourth }

    // The word of a tag among the first ones.
    subscript(index: Int) -> UInt64 { index == 0 ? first : index == 1 ? second : index == 2 ? third : fourth }

    // Fills the first unused place.
    mutating func append(_ word: UInt64) { if first == 0 { first = word } else if second == 0 { second = word } else if third == 0 { third = word } else { fourth = word } }
}
