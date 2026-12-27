// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// An immutable portable message with ordered arguments and delivery-tag metadata.
///
/// Not `Sendable`: arguments may hold External values, which are live host objects. Forward a message to another
/// isolation domain as its `json()` snapshot and rebuild it with `init(json:)`.
public struct GameEventScriptMessage: Hashable, CustomStringConvertible {
    let storage: GesMessageStorage

    init(storage: GesMessageStorage) { self.storage = storage }

    /// The normalized message name.
    public var name: String { storage.name }

    /// The immutable arguments in signature order.
    public var arguments: GesMessageArguments { storage.arguments }

    /// Unique normalized delivery tags in first-occurrence order.
    public var tags: [String] { storage.checkedTags.tags }

    var checkedTags: GesMessageTags { storage.checkedTags }

    /// The normalized name and ordered labels, excluding delivery tags.
    public var signatureId: String { storage.signatureId }

    /// Creates a concrete message, normalizing names and tags and validating argument labels. A system endpoint
    /// throws, as only the host uses those names.
    public init(name: String, arguments: [GesMessageArgument] = [], tags: [String] = []) throws {
        let normalizedName = try GesMessageSignature.normalizeMessageName(name)
        guard !normalizedName.isEmpty else { throw GesMessageError.emptyMessageName }
        // Normalization leaves uppercase names and the lowercase system endpoints.
        guard normalizedName.utf8.first! < 97 else { throw GesMessageError.invalidName }
        let orderedArguments = try GesMessageArguments(arguments)
        let signatureId = normalizedName + "(" + orderedArguments.signatureLabels.joined(separator: ",") + ")"
        self.init(normalizedName: normalizedName, arguments: orderedArguments, signatureId: signatureId, tags: try GesMessageTags(tags))
    }

    /// Tests for a normalized delivery tag. A leading `#`, surrounding spaces, and tabs are accepted.
    public func hasTag(_ tag: String) throws -> Bool {
        let word = try Self.checkTagName(tag)
        guard word != GesNameWord.none else { return false }
        if checkedTags.words.contains(word) && GesNameWord.isPacked(word) { return true }
        return tags.contains { Self.tagNameEquals(tag, $0) }
    }

    /// Tests for a delivery tag by its checked name.
    public func hasTag(_ tag: GesTagName) -> Bool { checkedTags.contains(tag) }

    /// Creates a value with additional tags merged in first-occurrence order.
    public func withTags(_ tags: [String]) throws -> GameEventScriptMessage {
        GameEventScriptMessage(normalizedName: name, arguments: arguments, signatureId: signatureId, tags: checkedTags.merging(try GesMessageTags(tags)))
    }

    /// Creates a value with already checked tags merged in first-occurrence order. The tags are not checked again; only
    /// repeated tags are skipped, and a message without tags of its own shares them. Returns this message when every tag is
    /// already present.
    public func withTags(_ tags: GesMessageTags) -> GameEventScriptMessage {
        let merged = checkedTags.merging(tags)
        return merged.count == checkedTags.count ? self : GameEventScriptMessage(normalizedName: name, arguments: arguments, signatureId: signatureId, tags: merged)
    }

    /// Creates a value with one more argument in front of the existing ones and the checked `tags` merged in, as
    /// `withTags(_:)` merges them, for example `Sensed(bot, part, contact)` from `Sensed(part, contact)`.
    ///
    /// Only the new label is checked: it is normalized like the label of a `GesMessageArgument`, and a named label must
    /// differ from every existing label (the positional label `_` may repeat). The value is stored as given; the existing
    /// labels, values and tags are reused without checking them again. The result equals, hashes and serializes exactly
    /// like the message created with the same name, arguments and tags.
    ///
    /// - Throws: `GesMessageError.invalidParameterName` for an invalid label, `GesMessageError.duplicateArgumentName` for
    ///   a named label the message already has.
    public func withLeadingArgument(name label: String?, value: GesValue, tags: GesMessageTags = .empty) throws -> GameEventScriptMessage {
        let normalized = try GesMessageSignature.normalizeParameterName(label)
        let labels = arguments.signatureLabels
        if normalized != GesMessageSignature.unlabeledParameterName && labels.contains(where: { GesText.scalarEqual($0, normalized) }) {
            throw GesMessageError.duplicateArgumentName
        }
        var names: [String] = []
        names.reserveCapacity(labels.count + 1)
        names.append(normalized)
        names.append(contentsOf: labels)
        var values: [GesValue] = []
        values.reserveCapacity(labels.count + 1)
        values.append(value)
        values.append(contentsOf: arguments.values)
        // Name(label,rest) from Name(rest): the new label after the parenthesis, then the old labels and the parenthesis.
        let old = signatureId.utf8
        let rest = old.index(old.startIndex, offsetBy: name.utf8.count + 1)
        var id = ""
        id.reserveCapacity(old.count + normalized.utf8.count + 1)
        id.append(contentsOf: signatureId[..<rest])
        id.append(normalized)
        if !labels.isEmpty { id.append(",") }
        id.append(contentsOf: signatureId[rest...])
        return GameEventScriptMessage(
            normalizedName: name,
            arguments: GesMessageArguments(normalizedNames: names, values: values),
            signatureId: id,
            tags: checkedTags.merging(tags)
        )
    }

    // The message with a plain Nothing in place of every failure its arguments hold.
    var withoutFailures: GameEventScriptMessage {
        let values = arguments.values.map(\.withoutFailures)
        return GameEventScriptMessage(normalizedName: name, arguments: GesMessageArguments(normalizedNames: arguments.signatureLabels, values: values), signatureId: signatureId, tags: checkedTags)
    }

    /// Formats the message name, arguments, and optional delivery tags.
    public var description: String {
        let message = arguments.isEmpty ? name : name + "(" + arguments.description + ")"
        return tags.isEmpty ? message : message + " with " + tags.map { "#" + $0 }.joined(separator: ", ")
    }

    /// Compares signature, argument values, and ordered delivery tags.
    public static func == (lhs: Self, rhs: Self) -> Bool { GesText.scalarEqual(lhs.signatureId, rhs.signatureId) && lhs.arguments == rhs.arguments && lhs.checkedTags == rhs.checkedTags }

    /// Hashes the message using the same signature, argument, and tag equality semantics.
    public func hash(into hasher: inout Hasher) {
        GesText.hashScalars(signatureId, into: &hasher)
        hasher.combine(arguments)
        for tag in tags { GesText.hashScalars(tag, into: &hasher) }
    }

    @inline(__always)
    init(normalizedName: String, arguments: GesMessageArguments, signatureId: String, tags: GesMessageTags) {
        storage = GesMessageStorage(name: normalizedName, arguments: arguments, tags: tags, signatureId: signatureId)
    }

    // Checks a tag as given, without allocating, and returns the word of its normalized text, none for a tag that normalization
    // skips.
    static func checkTagName(_ tag: String) throws(GesMessageError) -> UInt64 {
        var word = GesNameWord.tag(tag)
        if word != GesNameWord.none { return word }
        let bytes = tag.utf8
        let bounds = tagNameBounds(bytes)
        if bounds.isEmpty { return GesNameWord.none }
        let start = bytes.distance(from: bytes.startIndex, to: bounds.lowerBound)
        let count = bytes.distance(from: bounds.lowerBound, to: bounds.upperBound)
        word = bytes.withContiguousStorageIfAvailable { GesNameWord.tag(UnsafeBufferPointer(rebasing: $0[start..<start + count])) } ?? GesNameWord.tag(String(tag[bounds]))
        guard word != GesNameWord.none else { throw .invalidTag }
        return word
    }

    // The normalized text of a tag checkTagName accepted.
    static func normalizedTagName(_ tag: String) -> String {
        let bounds = tagNameBounds(tag.utf8)
        return bounds == tag.startIndex..<tag.endIndex ? tag : String(tag[bounds])
    }

    // Whether a tag checkTagName accepted normalizes to a normalized tag name, compared in place.
    static func tagNameEquals(_ tag: String, _ normalized: String) -> Bool {
        let bytes = tag.utf8
        return bytes[tagNameBounds(bytes)].elementsEqual(normalized.utf8)
    }

    // The normalized text of a tag: without surrounding ASCII spaces and tabs and a leading `#`.
    private static func tagNameBounds(_ bytes: String.UTF8View) -> Range<String.Index> {
        var start = bytes.startIndex
        var end = bytes.endIndex
        while start < end && (bytes[start] == 32 || bytes[start] == 9) { bytes.formIndex(after: &start) }
        while start < end {
            let previous = bytes.index(before: end)
            if bytes[previous] != 32 && bytes[previous] != 9 { break }
            end = previous
        }
        if start < end && bytes[start] == 35 { bytes.formIndex(after: &start) }
        return start..<end
    }
}

// Shared immutable payload; wrapping a message/signature in a register never allocates.
final class GesMessageStorage: GesValue.Payload {
    let name: String
    let arguments: GesMessageArguments
    let checkedTags: GesMessageTags
    let signatureId: String
    // The numeric word of a Message value: one level deeper than its deepest argument
    // (specs/HostRuntime.md#value-nesting), with the marks of handles and failures in the arguments.
    let containerWord: Int64

    @inline(__always)
    init(name: String, arguments: GesMessageArguments, tags: GesMessageTags, signatureId: String) {
        self.name = name
        self.arguments = arguments
        checkedTags = tags
        self.signatureId = signatureId
        containerWord = GesValue.containerDepth(arguments.values)
    }
}
