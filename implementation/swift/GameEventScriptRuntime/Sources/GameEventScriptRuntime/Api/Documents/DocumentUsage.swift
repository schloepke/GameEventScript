// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// How much of its limits a document text uses, as ``GesDocumentLimits/measure(_:)`` counted it
/// (specs/HostRuntime.md#store-document-limits).
public struct GesDocumentUsage: Hashable, Sendable {
    /// The exact number of Unicode scalars of the text, which ``GesDocumentLimits/maxInputScalars`` limits.
    public let inputScalars: Int

    /// The exact number of entries and items of the text, which ``GesDocumentLimits/maxItems`` limits.
    public let items: Int

    /// The limits the text was measured with.
    public let limits: GesDocumentLimits

    /// How much of the limit that is closer the text uses, in percent and rounded up: at most 100 exactly when the text is within
    /// both limits, and 0 for an empty text or without limits.
    public var percent: Int { max(Self.share(inputScalars, limits.maxInputScalars), Self.share(items, limits.maxItems)) }

    private static func share(_ count: Int, _ limit: Int) -> Int {
        if limit <= 0 { return 0 }
        // Int64, because an Int has 32 bits on some platforms; rounded up without a sum that a large limit overflows.
        let (whole, rest) = (Int64(count) * 100).quotientAndRemainder(dividingBy: Int64(limit))
        return Int(min(whole + (rest > 0 ? 1 : 0), Int64(Int32.max)))
    }
}
