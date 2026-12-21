// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Values of number tokens, such as `1_000.5` or `0xff`, for the syntax rules that test a literal's value. Number tokens
// have no sign and no exponent; digit separators carry no value. All of them are read by GesNumberLiteral.
enum GesNumberText {
    // Whether a percentage token, such as `5%`, stays within the binary64 range as a ratio.
    static func isFinitePercentage(_ text: String) -> Bool { GesNumberLiteral.read(text, percentage: true, percentageMagnitude: true).kind == .percentage }

    // Whether the token is exactly an integer from 0 to 255, such as `0`, `255`, `0xff` or `7.0`.
    static func isByte(_ text: String) -> Bool { whole(text, maximum: 255) != nil }

    // The integer of a token that is exactly an integer from 1 to Int32.max, such as `6`, `6.0` or `0x6`.
    static func positiveInt32(_ text: String) -> Int? {
        guard let value = whole(text, maximum: Int64(Int32.max)), value > 0 else { return nil }
        return Int(value)
    }

    // The exact integer value of the token from 0 to `maximum`.
    private static func whole(_ text: String, maximum: Int64) -> Int64? {
        var text = text
        guard let (significand, written) = text.withUTF8({ GesNumberLiteral.exact($0, GesNumberLiteral.scan($0, allowGrouping: false)) }), significand >= 0 else { return nil }
        if significand == 0 { return 0 }
        var value = significand
        var exponent = written
        while exponent < 0 {
            if value % 10 != 0 { return nil }
            value /= 10
            exponent += 1
        }
        while exponent > 0 {
            if value > maximum / 10 { return nil }
            value *= 10
            exponent -= 1
        }
        return value <= maximum ? value : nil
    }
}
