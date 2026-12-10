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
