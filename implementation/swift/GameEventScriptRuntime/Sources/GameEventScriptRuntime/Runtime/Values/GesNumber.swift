// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

#if canImport(Darwin)
    import Darwin
#elseif canImport(Glibc)
    import Glibc
#elseif canImport(Musl)
    import Musl
#elseif canImport(Android)
    import Android
#elseif canImport(WASILibc)
    import WASILibc
#endif

/// Explicit signed-64 and binary64 conversion rules shared by runtime values.
enum GesNumber {
    /// Returns an exact signed-64 value only when the finite input is integral and in range.
    public static func exactInteger(_ value: Double) -> Int64? {
        guard value.isFinite, value >= -9223372036854775808.0, value < 9223372036854775808.0, value.rounded(.towardZero) == value else { return nil }
        return Int64(value)
    }

    /// Truncates toward zero and saturates instead of trapping on overflow or special values.
    public static func saturatedInteger(_ value: Double) -> Int64 {
        if value.isNaN { return 0 }
        if value >= 9223372036854775808.0 { return .max }
        if value < -9223372036854775808.0 { return .min }
        return Int64(value)
    }

    /// A binary64 power: NaN for NaN, the platform's pow, and for the exponent 0.5, which `sqrt` and `√` lower to, the
    /// correctly rounded square root, so that a root has the same bits on every platform.
    static func power(_ left: Double, _ right: Double) -> Double {
        left.isNaN || right.isNaN ? .nan : right == 0.5 ? squareRoot(left) : pow(left, right)
    }

    /// The square root that pow gives for the exponent 0.5: correctly rounded, and +infinity for -infinity.
    static func squareRoot(_ value: Double) -> Double { value == -.infinity ? .infinity : value.squareRoot() }

    /// Canonicalizes both IEEE zero encodings to positive zero.
    public static func canonicalZero(_ value: Double) -> Double { value == 0 ? 0 : value }

    /// Writes a shortest round-trippable decimal with the portable exponent and special-value spellings.
    public static func format(_ value: Double) -> String {
        if value.isNaN { return "NaN" }
        if value == .infinity { return "Infinity" }
        if value == -.infinity { return "-Infinity" }
        if value == 0 { return "0" }
        let text = String(value)
        if !text.utf8.contains(101) { return text.hasSuffix(".0") ? String(text.dropLast(2)) : text }
        let parts = text.split(separator: "e", omittingEmptySubsequences: false)
        var significand = String(parts[0])
        if significand.hasSuffix(".0") { significand.removeLast(2) }
        let exponent = Int(parts[1])!
        // Product JSON writes plain digits for decimal exponents -4 through 16; Swift switches above 2^53 already.
        if exponent >= 15 && exponent <= 16 { return plain(significand, exponent) }
        return significand + "e" + String(exponent)
    }

    /// The bytes a finite value is written in at most: 17 digits, two signs, a point, `e` and three exponent digits take 24.
    static let longestFloat = 32

    /// Whether bytes are what `format` writes for a finite value, without allocating for a value of up to 15 characters.
    static func writesAs(_ value: Double, _ bytes: UnsafeRawBufferPointer) -> Bool {
        if value == 0 { return bytes.count == 1 && bytes[0] == 48 }
        let text = String(value)
        if text.utf8.contains(101) { return bytes.elementsEqual(format(value).utf8) }
        return bytes.elementsEqual(text.hasSuffix(".0") ? text.utf8.dropLast(2) : text.utf8[...])
    }

    // Moves the decimal point of a one-digit-integer significand `exponent` places to the right.
    private static func plain(_ significand: String, _ exponent: Int) -> String {
        let negative = significand.hasPrefix("-")
        let digits = Array(significand.utf8.filter { $0 != 46 && $0 != 45 })
        let point = exponent + 1
        let integer = digits.count >= point ? Array(digits.prefix(point)) : digits + Array(repeating: 48, count: point - digits.count)
        let fraction = digits.count > point ? "." + String(decoding: digits.dropFirst(point), as: UTF8.self) : ""
        return (negative ? "-" : "") + String(decoding: integer, as: UTF8.self) + fraction
    }

    /// Formats a ratio as Percentage without performing a rounded or overflowing multiplication by 100.
    /// Nonfinite inputs follow value normalization: NaN becomes Nothing and infinities become Numbers.
    public static func formatPercentage(_ ratio: Double) -> String {
        if ratio.isNaN { return "nothing" }
        if !ratio.isFinite { return format(ratio) }
        if ratio == 0 { return "0%" }
        let text = exactInteger(ratio).map(String.init) ?? format(ratio)
        let exponentParts = text.split(separator: "e")
        if exponentParts.count == 2, let exponent = Int(exponentParts[1]) { return String(exponentParts[0]) + "e" + String(exponent + 2) + "%" }
        let negative = text.first == "-"
        let magnitude = negative ? String(text.dropFirst()) : text
        let parts = magnitude.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 2 else { return text + "00%" }
        var digits = Array((String(parts[0]) + String(parts[1])).utf8)
        let point = parts[0].utf8.count + 2
        while digits.count < point { digits.append(48) }
        var integer = Array(digits.prefix(point))
        while integer.count > 1 && integer.first == 48 { integer.removeFirst() }
        var fraction = Array(digits.dropFirst(point))
        while fraction.last == 48 { fraction.removeLast() }
        return (negative ? "-" : "") + String(decoding: integer, as: UTF8.self) + (fraction.isEmpty ? "" : "." + String(decoding: fraction, as: UTF8.self)) + "%"
    }
}
