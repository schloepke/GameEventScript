// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The kinds of a recognized number text.
@_spi(Syntax) public enum GesNumberLiteralKind: UInt8, Sendable {
    case invalid
    // NaN, or a percentage outside the binary64 range: recognized, but the value nothing.
    case nothing
    case integer
    case float
    case percentage
}

/// A recognized number text such as `1_000`, `2.5km` or `90%`: exact Int64 values, binary64 values rounded once from
/// their decimal digits, and percentage ratios. GES grammar, exact Int64 conversion and decimal percentage scaling are
/// GES rules; Swift's decimal conversion is used only after grammar validation for binary64 rounding. Runtime turns it
/// into a value; documents only test it. `scan` is the one recognition step of all GES number text; `convert` and `exact`,
/// the exact decimal of schemas, read the split token.
@_spi(Syntax) public struct GesNumberLiteral: Sendable, Hashable {
    @_spi(Syntax) public let kind: GesNumberLiteralKind
    @_spi(Syntax) public let integerValue: Int64
    /// The binary64 value, or the ratio of a percentage.
    @_spi(Syntax) public let floatValue: Double
    @_spi(Syntax) public let unit: GesQuantityUnit

    static let invalid = Self(kind: .invalid, integerValue: 0, floatValue: 0, unit: .none)
    static let nothingValue = Self(kind: .nothing, integerValue: 0, floatValue: 0, unit: .none)

    @_spi(Syntax) public var isValid: Bool { kind != .invalid }

    @_spi(Syntax) public static func integer(_ value: Int64, unit: GesQuantityUnit) -> Self { Self(kind: .integer, integerValue: value, floatValue: 0, unit: unit) }

    @_spi(Syntax) public static func float(_ value: Double, unit: GesQuantityUnit) -> Self { Self(kind: .float, integerValue: 0, floatValue: value, unit: unit) }

    @_spi(Syntax) public static func percentage(_ ratio: Double) -> Self { Self(kind: .percentage, integerValue: 0, floatValue: ratio, unit: .none) }

    /// Reads one complete number text; invalid distinguishes failed recognition from a recognized NaN/nothing value.
    @_spi(Syntax) public static func read(_ input: String, percentage: Bool = false, allowGrouping: Bool = true, percentageMagnitude: Bool = false) -> GesNumberLiteral {
        var text = input
        return text.withUTF8 { read($0, percentage: percentage, allowGrouping: allowGrouping, percentageMagnitude: percentageMagnitude) }
    }

    /// Reads one complete number text from its UTF-8 bytes.
    @_spi(Syntax) public static func read(_ bytes: UnsafeBufferPointer<UInt8>, percentage: Bool = false, allowGrouping: Bool = true, percentageMagnitude: Bool = false) -> GesNumberLiteral {
        convert(bytes, scan(bytes, allowGrouping: allowGrouping), percentage: percentage, percentageMagnitude: percentageMagnitude)
    }

    // Splits one number text, without surrounding spaces and tabs, into its parts: sign, digits, point, fraction, exponent,
    // separators and suffix, or the hexadecimal form with its exact value. Both conversions start from this split; an
    // invalid text has the form invalid.
    static func scan(_ bytes: UnsafeBufferPointer<UInt8>, allowGrouping: Bool) -> GesNumberToken {
        var token = GesNumberToken()
        var start = 0
        var end = bytes.count
        while start < end && (bytes[start] == 32 || bytes[start] == 9) { start += 1 }
        while end > start && (bytes[end - 1] == 32 || bytes[end - 1] == 9) { end -= 1 }
        if start == end { return token }
        if isHexadecimal(bytes, start, end) {
            readHexadecimal(bytes, start, end, &token)
            return token
        }
        if bytes[end - 1] == 37 {
            end -= 1
            token.suffixed = true
            token.percent = true
            token.shift = -2
        } else if possibleSuffixEnd(bytes, start, end), let suffix = trailingSuffix(bytes, start, end) {
            token.suffixed = true
            token.unit = suffix.unit
            token.shift = suffix.exponent
            token.factor = suffix.factor
            end -= suffix.utf8.count
        }
        if start == end { return token }
        token.start = start
        token.end = end
        if matches(bytes, start, end, "NaN") {
            token.form = .nan
            return token
        }
        var position = start
        let negative = bytes[position] == 45
        if bytes[position] == 43 || bytes[position] == 45 { position += 1 }
        if position == end { return token }
        token.negative = negative
        if matches(bytes, position, end, "Infinity") {
            token.form = .infinity
            return token
        }
        let digitsStart = position
        var underscores = false

        func readDigits() -> Int {
            var count = 0
            while position < end && digit(bytes[position]) {
                count += 1
                position += 1
                if position + 1 < end && bytes[position] == 95 && digit(bytes[position + 1]) {
                    underscores = true
                    position += 1
                }
            }
            return count
        }

        let integerDigits = readDigits()
        if integerDigits == 0 { return token }
        let grouping = position < end && bytes[position] == 44
        if grouping {
            if !allowGrouping || integerDigits > 3 { return token }
            while position < end && bytes[position] == 44 {
                position += 1
                if readDigits() != 3 { return token }
            }
        }
        var fractionalDigits = 0
        if position < end && bytes[position] == 46 {
            position += 1
            fractionalDigits = readDigits()
            if fractionalDigits == 0 { return token }
        }
        let mantissaEnd = position
        var exponent: Int64 = 0
        if position < end && (bytes[position] == 101 || bytes[position] == 69) {
            position += 1
            let exponentNegative = position < end && bytes[position] == 45
            if position < end && (bytes[position] == 45 || bytes[position] == 43) { position += 1 }
            let exponentStart = position
            if readDigits() == 0 { return token }
            for index in exponentStart..<position where digit(bytes[index]) { exponent = min(maximumExponent, exponent * 10 + Int64(bytes[index] - 48)) }
            if exponentNegative { exponent = -exponent }
        }
        if position != end || grouping && underscores { return token }
        token.form = .decimal
        token.digitsStart = digitsStart
        token.mantissaEnd = mantissaEnd
        token.fractionalDigits = fractionalDigits
        token.exponent = exponent
        token.separators = underscores || grouping
        return token
    }

    // The Int64 or binary64 value of a scanned token: `percentage` reads a ratio, `percentageMagnitude` scales a token
    // without suffix as if it ended with `%`.
    static func convert(_ bytes: UnsafeBufferPointer<UInt8>, _ token: GesNumberToken, percentage: Bool, percentageMagnitude: Bool) -> GesNumberLiteral {
        switch token.form {
        case .invalid: return .invalid
        case .hexadecimal:
            if percentageMagnitude { return .invalid }
            return percentage ? Self.percentage(Double(token.hexadecimalValue)) : integer(token.hexadecimalValue, unit: .none)
        default: break
        }
        let unit = token.unit
        if percentage && unit != .none { return .invalid }
        if token.form == .nan { return .nothingValue }
        if token.form == .infinity { return percentage ? .nothingValue : float(token.negative ? -.infinity : .infinity, unit: unit) }
        let shift = Int64(token.suffixed ? token.shift : percentageMagnitude ? -2 : 0)
        if token.factor != 1 { return readFactored(bytes, token, exponent: token.exponent + shift) }
        var digits = 0
        var first = -1
        var last = -1
        for index in token.digitsStart..<token.mantissaEnd where digit(bytes[index]) {
            if bytes[index] != 48 {
                if first < 0 { first = digits }
                last = digits
            }
            digits += 1
        }
        if first < 0 { return percentage ? Self.percentage(0) : integer(0, unit: unit) }
        let power = token.exponent - Int64(token.fractionalDigits) + Int64(digits - last - 1) + shift
        if !percentage && power >= 0 && Int64(last - first + 1) + power <= 19 {
            var magnitude: UInt64 = 0
            var digitIndex = 0
            for index in token.digitsStart..<token.mantissaEnd where digit(bytes[index]) {
                if digitIndex >= first && digitIndex <= last { magnitude = magnitude * 10 + UInt64(bytes[index] - 48) }
                digitIndex += 1
            }
            for _ in 0..<Int(power) { magnitude *= 10 }
            if magnitude <= (token.negative ? UInt64(1) << 63 : UInt64(Int64.max)) { return integer(Int64(bitPattern: token.negative ? 0 &- magnitude : magnitude), unit: unit) }
        }
        // Scaling adjusts the decimal exponent before the single binary64 rounding.
        let number: Double?
        if !token.separators && shift == 0 {
            number = Double(String(decoding: UnsafeBufferPointer(rebasing: bytes[token.start..<token.end]), as: UTF8.self))
        } else {
            number = withUnsafeTemporaryAllocation(of: UInt8.self, capacity: token.mantissaEnd - token.start + 24) { buffer in
                var count = 0
                for index in token.start..<token.mantissaEnd where bytes[index] != 95 && bytes[index] != 44 {
                    buffer[count] = bytes[index]
                    count += 1
                }
                count = appendExponent(buffer, count, token.exponent + shift)
                return Double(String(decoding: UnsafeBufferPointer(rebasing: buffer[0..<count]), as: UTF8.self))
            }
        }
        guard let number else { return .invalid }
        return percentage ? number.isFinite ? Self.percentage(number) : .nothingValue : float(number, unit: unit)
    }

    // The exact value significand × 10^exponent of a finite decimal or hexadecimal token with its suffix scaling, for
    // schemas, whose quantization and hash depend on the decimal as written. A hexadecimal token is an integer with
    // exponent 0. Nil for NaN, Infinity, a written exponent beyond ±maximumExactExponent, and a value whose significant
    // digits do not fit Int64; trailing zeros beyond that range only raise the exponent.
    static func exact(_ bytes: UnsafeBufferPointer<UInt8>, _ token: GesNumberToken) -> (significand: Int64, exponent: Int)? {
        if token.form == .hexadecimal { return (token.hexadecimalValue, 0) }
        guard token.form == .decimal, token.exponent <= maximumExactExponent, token.exponent >= -maximumExactExponent else { return nil }
        let limit: UInt64 = token.negative ? 1 << 63 : UInt64(Int64.max)
        var magnitude: UInt64 = 0
        var scale = token.exponent + Int64(token.shift)
        var fraction = false
        for index in token.digitsStart..<token.mantissaEnd {
            let byte = bytes[index]
            if byte == 46 { fraction = true }
            guard digit(byte) else { continue }
            if magnitude > (limit - UInt64(byte - 48)) / 10 {
                // Trailing zeros beyond the range keep the value; other digits are too exact.
                if byte != 48 { return nil }
                if !fraction { scale += 1 }
            } else {
                magnitude = magnitude * 10 + UInt64(byte - 48)
                if fraction { scale -= 1 }
            }
        }
        if token.factor != 1 {
            if magnitude > limit / UInt64(token.factor) { return nil }
            magnitude *= UInt64(token.factor)
        }
        guard scale >= Int64(Int32.min), scale <= Int64(Int32.max) else { return nil }
        return (Int64(truncatingIfNeeded: token.negative ? 0 &- magnitude : magnitude), Int(scale))
    }

    // A written exponent saturates here; no binary64 or exact value lies that far.
    private static let maximumExponent: Int64 = 1 << 50

    // The largest written exponent magnitude of an exact value, whose exponent stays an Int32.
    private static let maximumExactExponent: Int64 = 1_000_000_000

    private static func digit(_ byte: UInt8) -> Bool { byte >= 48 && byte <= 57 }

    private static func matches(_ bytes: UnsafeBufferPointer<UInt8>, _ start: Int, _ end: Int, _ word: StaticString) -> Bool {
        guard end - start == word.utf8CodeUnitCount else { return false }
        return word.withUTF8Buffer { expected in
            for index in 0..<expected.count where bytes[start + index] != expected[index] { return false }
            return true
        }
    }

    // Writes `e` and a decimal exponent after `count` bytes and returns the new count.
    private static func appendExponent(_ buffer: UnsafeMutableBufferPointer<UInt8>, _ count: Int, _ exponent: Int64) -> Int {
        var count = count
        buffer[count] = 101
        count += 1
        if exponent < 0 {
            buffer[count] = 45
            count += 1
        }
        var magnitude = exponent.magnitude
        let first = count
        repeat {
            buffer[count] = UInt8(48 + magnitude % 10)
            count += 1
            magnitude /= 10
        } while magnitude > 0
        var low = first
        var high = count - 1
        while low < high {
            buffer.swapAt(low, high)
            low += 1
            high -= 1
        }
        return count
    }

    // A sign followed by `0x` starts the hexadecimal form, which is checked before unit suffixes because `B` and other
    // suffix letters are hexadecimal digits.
    private static func isHexadecimal(_ bytes: UnsafeBufferPointer<UInt8>, _ start: Int, _ end: Int) -> Bool {
        var start = start
        if bytes[start] == 43 || bytes[start] == 45 { start += 1 }
        return end - start >= 2 && bytes[start] == 48 && bytes[start + 1] == 120
    }

    // An exact Int64 from hexadecimal digits with `_` between digits; no unit, percentage or fraction, and a magnitude
    // above Int64.max is invalid also with a minus sign.
    private static func readHexadecimal(_ bytes: UnsafeBufferPointer<UInt8>, _ start: Int, _ end: Int, _ token: inout GesNumberToken) {
        let negative = bytes[start] == 45
        let digitsStart = start + (bytes[start] == 43 || bytes[start] == 45 ? 3 : 2)
        var position = digitsStart
        if position == end { return }
        var magnitude: UInt64 = 0
        while position < end {
            guard let digit = hexDigit(bytes[position]), magnitude <= UInt64(Int64.max) >> 4 else { return }
            magnitude = magnitude << 4 | UInt64(digit)
            if magnitude > UInt64(Int64.max) { return }
            position += 1
            if position + 1 < end && bytes[position] == 95 && hexDigit(bytes[position + 1]) != nil { position += 1 }
        }
        token.form = .hexadecimal
        token.negative = negative
        token.start = start
        token.end = end
        token.digitsStart = digitsStart
        token.mantissaEnd = end
        token.hexadecimalValue = negative ? -Int64(magnitude) : Int64(magnitude)
    }

    /// The value of an ASCII hexadecimal digit byte, or nil for any other byte.
    @_spi(Syntax) public static func hexDigit(_ byte: UInt8) -> Int? {
        switch byte {
        case 48...57: Int(byte - 48)
        case 97...102: Int(byte - 87)
        case 65...70: Int(byte - 55)
        default: nil
        }
    }

    /// The value of an ASCII hexadecimal digit, or nil for any other scalar.
    @_spi(Syntax) public static func hexDigit(_ scalar: UnicodeScalar) -> Int? {
        switch scalar.value {
        case 48...57: Int(scalar.value - 48)
        case 97...102: Int(scalar.value - 87)
        case 65...70: Int(scalar.value - 55)
        default: nil
        }
    }

    /// Whether the text ends with a character that may end a unit spelling. Only these scalars end one, so plain numbers
    /// and other text skip the suffix table; a native test keeps the set in step with the suffix table.
    @_spi(Syntax) public static func possibleSuffixEnd(_ text: String) -> Bool {
        var text = text
        return text.withUTF8 { possibleSuffixEnd($0, 0, $0.count) }
    }

    // The byte form of `possibleSuffixEnd`: the last UTF-8 byte of `°`, `²`, `³`, `Ω` and `Ω` stands for its scalar.
    private static func possibleSuffixEnd(_ bytes: UnsafeBufferPointer<UInt8>, _ start: Int, _ end: Int) -> Bool {
        switch bytes[end - 1] {
        case 115, 109, 104, 122, 103, 116, 97, 112, 120, 118, 66, 67, 78, 74, 87, 86, 65, 75, 70, 84, 72, 76, 41: return true
        case 0xB0, 0xB2, 0xB3: return end - start > 1 && bytes[end - 2] == 0xC2
        case 0xA9: return end - start > 1 && bytes[end - 2] == 0xCE
        case 0xA6: return end - start > 2 && bytes[end - 2] == 0x84 && bytes[end - 3] == 0xE2
        case 50, 51: return end - start > 2 && bytes[end - 2] == 94
        default: return false
        }
    }

    // The end of an unquoted scalar token from `start`: whitespace, a comma or a `)` ends it, and inside a list also `[`
    // and `]`. A `(` right after `/` opens a unit part such as `J/(kg·K)`, whose `)` belongs to the token.
    @_spi(Syntax) public static func tokenEnd(_ bytes: [UInt8], from start: Int, brackets: Bool) -> Int {
        var position = start
        var depth = 0
        while position < bytes.count {
            let byte = bytes[position]
            if byte == 32 || byte == 9 || byte == 13 || byte == 10 || byte == 44 || brackets && (byte == 91 || byte == 93) { break }
            if byte == 40 && position > start && bytes[position - 1] == 47 {
                depth += 1
            } else if byte == 41 {
                if depth == 0 { break }
                depth -= 1
            }
            position += 1
        }
        return position
    }

    // The longest unit suffix spelling ending the text; it belongs to the number only when it directly follows a digit
    // or the special values, so `NaN` keeps its trailing N. Compares bytes, so matching allocates nothing.
    private static func trailingSuffix(_ bytes: UnsafeBufferPointer<UInt8>, _ start: Int, _ end: Int) -> GesQuantityUnit.Suffix? {
        for suffix in GesQuantityUnit.suffixes {
            let spelling = suffix.utf8
            let suffixStart = end - spelling.count
            guard suffixStart > start else { continue }
            var matched = true
            for index in 0..<spelling.count where bytes[suffixStart + index] != spelling[index] {
                matched = false
                break
            }
            guard matched else { continue }
            if digit(bytes[suffixStart - 1]) { return suffix }
            let unsigned = bytes[start] == 43 || bytes[start] == 45 ? start + 1 : start
            return matches(bytes, unsigned, suffixStart, "Infinity") || matches(bytes, start, suffixStart, "NaN") ? suffix : nil
        }
        return nil
    }

    // Spellings such as Wh, KiB or rpm multiply the mantissa digits exactly by an integer factor that is no power of ten
    // before rounding. They carry a unit, so the caller has already rejected percentage decoding.
    private static func readFactored(_ bytes: UnsafeBufferPointer<UInt8>, _ token: GesNumberToken, exponent: Int64) -> GesNumberLiteral {
        let capacity = token.mantissaEnd - token.digitsStart + 52
        return withUnsafeTemporaryAllocation(of: UInt8.self, capacity: capacity) { buffer -> GesNumberLiteral in
            // Digits start at 20, leaving room for a sign and the carry of a factor of at most 2^40 in front.
            var count = 20
            for index in token.digitsStart..<token.mantissaEnd where digit(bytes[index]) {
                buffer[count] = bytes[index]
                count += 1
            }
            var carry: Int64 = 0
            for index in stride(from: count - 1, through: 20, by: -1) {
                let product = Int64(buffer[index] - 48) * token.factor + carry
                buffer[index] = UInt8(48 + product % 10)
                carry = product / 10
            }
            var begin = 20
            while carry > 0 {
                begin -= 1
                buffer[begin] = UInt8(48 + carry % 10)
                carry /= 10
            }
            let digits = count - begin
            var first = -1
            var last = -1
            for offset in 0..<digits where buffer[begin + offset] != 48 {
                if first < 0 { first = offset }
                last = offset
            }
            if first < 0 { return integer(0, unit: token.unit) }
            let power = exponent - Int64(token.fractionalDigits) + Int64(digits - last - 1)
            if power >= 0 && Int64(last - first + 1) + power <= 19 {
                var magnitude: UInt64 = 0
                for offset in first...last { magnitude = magnitude * 10 + UInt64(buffer[begin + offset] - 48) }
                for _ in 0..<Int(power) { magnitude *= 10 }
                if magnitude <= (token.negative ? UInt64(1) << 63 : UInt64(Int64.max)) { return integer(Int64(bitPattern: token.negative ? 0 &- magnitude : magnitude), unit: token.unit) }
            }
            if token.negative {
                begin -= 1
                buffer[begin] = 45
            }
            count = appendExponent(buffer, count, exponent - Int64(token.fractionalDigits))
            guard let number = Double(String(decoding: UnsafeBufferPointer(rebasing: buffer[begin..<count]), as: UTF8.self)) else { return .invalid }
            return float(number, unit: token.unit)
        }
    }
}

/// The forms of a number text.
enum GesNumberForm: UInt8 {
    case invalid
    case decimal
    case hexadecimal
    case nan
    case infinity
}

/// One number text split by `GesNumberLiteral.scan`: positions index the scanned bytes, and the suffix is already
/// separated, so both the binary64 conversion and the exact decimal conversion read the digits without scanning the
/// grammar again.
struct GesNumberToken {
    var form = GesNumberForm.invalid
    var negative = false
    /// Whether `_` or `,` separates digits.
    var separators = false
    /// Whether a unit spelling or `%` ends the text.
    var suffixed = false
    var percent = false
    var unit = GesQuantityUnit.none
    /// The number from its sign up to its suffix.
    var start = 0
    var end = 0
    /// The integer digits through the fraction, with separators and the point.
    var digitsStart = 0
    var mantissaEnd = 0
    var fractionalDigits = 0
    /// The decimal exponent of the suffix: its prefix, or -2 for `%`.
    var shift = 0
    /// The integer factor of a spelling that is no power of ten, such as 36 for Wh or 1024 for KiB, else 1.
    var factor: Int64 = 1
    /// The written exponent, saturated far beyond any value.
    var exponent: Int64 = 0
    var hexadecimalValue: Int64 = 0

    var isValid: Bool { form != .invalid }
}
