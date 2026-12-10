// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The payload of a handler set value: distinct signatures in their given order (specs/Language.md#handler-sets).
struct GesHandlerSetValue: Hashable {
    let signatures: [GesMessageSignature]
    // `:HandlerSet(SetLevel(level), Stop())`, the canonical text that also orders handler sets.
    let text: String

    private init(_ signatures: [GesMessageSignature]) {
        self.signatures = signatures
        text = ":HandlerSet(" + signatures.map { $0.signatureId.split(separator: ",", omittingEmptySubsequences: false).joined(separator: ", ") }.joined(separator: ", ") + ")"
    }

    // The shared payload of the empty handler set; it holds no host values or VM objects.
    nonisolated(unsafe) static let empty = GesValueObject(GesHandlerSetValue([]))

    // The payload of distinct signatures in their order; nil when a signature repeats.
    static func make(_ signatures: [GesMessageSignature]) -> GesValueObject<GesHandlerSetValue>? {
        if signatures.isEmpty { return empty }
        for i in signatures.indices.dropFirst() {
            for j in 0..<i where signatures[i] == signatures[j] { return nil }
        }
        return GesValueObject(GesHandlerSetValue(signatures))
    }

    var count: Int { signatures.count }

    func contains(_ signature: GesMessageSignature) -> Bool { signatures.contains(signature) }

    static func == (left: Self, right: Self) -> Bool { left.signatures == right.signatures }

    func hash(into hasher: inout Hasher) { hasher.combine(signatures) }

    // Orders handler sets by their canonical texts, compared by Unicode scalars.
    static func compare(_ left: Self, _ right: Self) -> Int { GesText.scalarEqual(left.text, right.text) ? 0 : GesText.scalarLess(left.text, right.text) ? -1 : 1 }
}

/// An immutable handler set: distinct message signatures in their order, as a `:HandlerSet` value holds them. Generated
/// models hold `:HandlerSet` fields in it. Equality and hashing compare the signatures in order.
///
/// A handler set is `Sendable`: its signatures are immutable values.
public struct GesHandlerSet: Hashable, @unchecked Sendable, RandomAccessCollection, CustomStringConvertible {
    // The `:HandlerSet` value, whose payload holds the signatures.
    private let value: GesValue

    /// Creates the set without signatures.
    public init() { value = .handlerSet(GesHandlerSetValue.empty) }

    /// Creates a handler set from distinct signatures in the given order; it never traps.
    ///
    /// - Throws: `GesApiError.invalidArgument` when a signature repeats.
    public init(_ signatures: [GesMessageSignature]) throws(GesApiError) { value = try .handlerSet(signatures) }

    /// Reads a `:HandlerSet` value, sharing its signatures; every other kind gives nil.
    public init?(value: GesValue) {
        guard value.handlerSetPayload != nil else { return nil }
        self.value = value
    }

    /// The set without signatures.
    public static var empty: Self { Self() }

    /// The signatures in their order.
    public var signatures: [GesMessageSignature] { value.handlerSetPayload!.signatures }

    /// The position of the first signature, always 0.
    public var startIndex: Int { 0 }

    /// The position after the last signature.
    public var endIndex: Int { signatures.count }

    /// The signature at a zero-based position. Invalid positions are caller errors.
    public subscript(position: Int) -> GesMessageSignature { signatures[position] }

    /// Whether the set holds a signature.
    public func contains(_ signature: GesMessageSignature) -> Bool { value.handlerSetPayload!.contains(signature) }

    /// The `:HandlerSet` value, without copying the signatures.
    public func toValue() -> GesValue { value }

    /// The GES text, such as `:HandlerSet(SetLevel(level), Stop())`.
    public var description: String { value.handlerSetPayload!.text }

    /// Compares the signatures in order.
    public static func == (left: Self, right: Self) -> Bool { left.signatures == right.signatures }

    /// Hashes the signatures in order.
    public func hash(into hasher: inout Hasher) { hasher.combine(signatures) }
}

/// Codable as the HandlerSet value object of the V1 value JSON, as `GesValue` writes it.
extension GesHandlerSet: Codable {
    /// Writes the set as the HandlerSet value object of the V1 value JSON.
    public func encode(to encoder: any Encoder) throws { try value.encode(to: encoder) }

    /// Reads a HandlerSet value object; any other value is `DecodingError.typeMismatch`, and a repeated signature fails as
    /// the value JSON rejects it.
    public init(from decoder: any Decoder) throws {
        guard let set = GesHandlerSet(value: try GesValue(from: decoder)) else {
            throw DecodingError.typeMismatch(GesHandlerSet.self, .init(codingPath: decoder.codingPath, debugDescription: "The JSON value is no handler set."))
        }
        self = set
    }
}
