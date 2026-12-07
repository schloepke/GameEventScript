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
    public var tags: [String] { storage.tags }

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
        self.init(normalizedName: normalizedName, arguments: orderedArguments, signatureId: signatureId, normalizedTags: try Self.normalizeTags(tags))
    }

    /// Tests for a normalized delivery tag. A leading `#`, surrounding spaces, and tabs are accepted.
    public func hasTag(_ tag: String) throws -> Bool {
        let normalized = try Self.normalizeTagName(tag)
        return !normalized.isEmpty && tags.contains { GesText.scalarEqual($0, normalized) }
    }

    /// Creates a value with additional tags merged in first-occurrence order.
    public func withTags(_ tags: [String]) throws -> GameEventScriptMessage {
        var merged = self.tags
        for tag in try Self.normalizeTags(tags) where !merged.contains(tag) { merged.append(tag) }
        return GameEventScriptMessage(normalizedName: name, arguments: arguments, signatureId: signatureId, normalizedTags: merged)
    }

    /// Formats the message name, arguments, and optional delivery tags.
    public var description: String {
        let message = arguments.isEmpty ? name : name + "(" + arguments.description + ")"
        return tags.isEmpty ? message : message + " with " + tags.map { "#" + $0 }.joined(separator: ", ")
    }

    /// Compares signature, argument values, and ordered delivery tags.
    public static func == (lhs: Self, rhs: Self) -> Bool { GesText.scalarEqual(lhs.signatureId, rhs.signatureId) && lhs.arguments == rhs.arguments && lhs.tags == rhs.tags }

    /// Hashes the message using the same signature, argument, and tag equality semantics.
    public func hash(into hasher: inout Hasher) {
        GesText.hashScalars(signatureId, into: &hasher)
        hasher.combine(arguments)
        for tag in tags { GesText.hashScalars(tag, into: &hasher) }
    }

    init(normalizedName: String, arguments: GesMessageArguments, signatureId: String, normalizedTags: [String]) {
        storage = GesMessageStorage(name: normalizedName, arguments: arguments, tags: normalizedTags, signatureId: signatureId)
    }

    private static func normalizeTagName(_ tag: String) throws -> String {
        var normalized = GesMessageNames.trim(tag)
        if normalized.hasPrefix("#") { normalized.removeFirst() }
        guard !normalized.isEmpty else { return "" }
        guard GesText.isLowerName(normalized) else { throw GesMessageError.invalidTag }
        return normalized
    }

    private static func normalizeTags(_ tags: [String]) throws -> [String] {
        var normalized: [String] = []
        normalized.reserveCapacity(tags.count)
        for tag in tags {
            let name = try normalizeTagName(tag)
            if !name.isEmpty && !normalized.contains(name) { normalized.append(name) }
        }
        return normalized
    }
}

// Shared immutable payload; wrapping a message/signature in a register never allocates.
final class GesMessageStorage: GesValue.Payload {
    let name: String
    let arguments: GesMessageArguments
    let tags: [String]
    let signatureId: String
    // The numeric word of a Message value: one level deeper than its deepest argument
    // (specs/HostRuntime.md#value-nesting), with GesValue.holdsHandleBit when an argument holds a handle.
    let containerWord: Int64

    init(name: String, arguments: GesMessageArguments, tags: [String], signatureId: String) {
        self.name = name
        self.arguments = arguments
        self.tags = tags
        self.signatureId = signatureId
        containerWord = GesValue.containerDepth(arguments.values)
    }
}
