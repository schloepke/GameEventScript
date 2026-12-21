// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

internal enum GesNumberLiteralKind : byte
{
    Invalid,
    // NaN, or a percentage outside the binary64 range: recognized, but the value nothing.
    Nothing,
    Integer,
    Float,
    Percentage
}

internal enum GesNumberForm : byte
{
    Invalid,
    Decimal,
    Hexadecimal,
    NaN,
    Infinity
}

/// <summary>
/// One number text split by <see cref="GesNumberLiteral.Scan"/>: positions index the scanned text, and the suffix is
/// already separated, so both the binary64 conversion and the exact decimal conversion read the digits without scanning
/// the grammar again. Only <see cref="GesNumberLiteral.Scan"/> writes the fields, directly into the caller's variable.
/// </summary>
internal struct GesNumberToken
{
    internal GesNumberForm Form;

    internal bool Negative;

    // Whether `_` or `,` separates digits.
    internal bool Separators;

    // Whether a unit spelling or `%` ends the text.
    internal bool Suffixed;

    internal bool Percent;

    internal GesQuantityUnit Unit;

    // The number from its sign up to its suffix.
    internal int Start;

    internal int End;

    // The integer digits through the fraction, with separators and the point.
    internal int DigitsStart;

    internal int MantissaEnd;

    internal int FractionalDigits;

    // The decimal exponent of the suffix: its prefix, or -2 for `%`.
    internal int Shift;

    // The integer factor of a spelling that is no power of ten, such as 36 for Wh or 1024 for KiB, else 1.
    internal long Factor;

    // The written exponent, saturated far beyond any value.
    internal long Exponent;

    internal long HexadecimalValue;

    internal readonly bool IsValid => Form != GesNumberForm.Invalid;
}

/// <summary>
/// A recognized number text such as <c>1_000</c>, <c>2.5km</c> or <c>90%</c>: exact Int64 values, binary64 values
/// rounded once from their decimal digits, and percentage ratios. Runtime turns it into a value; documents only test it.
/// <see cref="Scan"/> is the one recognition step of all GES number text; <see cref="Convert"/> and <see cref="TryExact"/>,
/// the exact decimal of schemas, read the split token.
/// </summary>
internal readonly struct GesNumberLiteral
{
    // Grammar, exact Int64 decoding and decimal Percentage scaling are GES rules.
    // The runtime converter is used only for the final invariant decimal-to-binary64 rounding.
    private const NumberStyles DecimalStyles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
    private static readonly GesNumberLiteral Nothing = new(GesNumberLiteralKind.Nothing, 0, 0, GesQuantityUnit.UnitNone);

    // A written exponent saturates here; no binary64 or exact value lies that far.
    private const long MaximumExponent = 1L << 50;

    // The largest written exponent magnitude of an exact value, whose exponent stays an Int32.
    private const long MaximumExactExponent = 1_000_000_000;

    private GesNumberLiteral(GesNumberLiteralKind kind, long integer, double number, GesQuantityUnit unit)
    {
        Kind = kind;
        IntegerValue = integer;
        FloatValue = number;
        Unit = unit;
    }

    internal GesNumberLiteralKind Kind { get; }

    internal long IntegerValue { get; }

    // The binary64 value, or the ratio of a percentage.
    internal double FloatValue { get; }

    internal GesQuantityUnit Unit { get; }

    internal bool IsValid => Kind != GesNumberLiteralKind.Invalid;

    internal static GesNumberLiteral Integer(long value, GesQuantityUnit unit) => new(GesNumberLiteralKind.Integer, value, 0, unit);

    internal static GesNumberLiteral Float(double value, GesQuantityUnit unit) => new(GesNumberLiteralKind.Float, 0, value, unit);

    internal static GesNumberLiteral Percentage(double ratio) => new(GesNumberLiteralKind.Percentage, 0, ratio, GesQuantityUnit.UnitNone);

    // Invalid distinguishes failed recognition from a successfully recognized NaN/nothing value.
    internal static GesNumberLiteral Read(string text, bool percentage = false, bool allowGrouping = true, bool percentageMagnitude = false)
        => Read(text, 0, text.Length, percentage, allowGrouping, percentageMagnitude);

    // Kept out of callers such as the `parse` scalar reader, whose frames would otherwise grow by the token: measured 3.5 ns
    // faster per hexadecimal `parse`, 1 to 3 ns per decimal one.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static GesNumberLiteral Read(string text, int start, int length, bool percentage = false, bool allowGrouping = true, bool percentageMagnitude = false)
    {
        Scan(text, start, length, allowGrouping, out var token);
        return Convert(text, in token, percentage, percentageMagnitude);
    }

    // Splits one number text, without surrounding spaces and tabs, into its parts: sign, digits, point, fraction, exponent,
    // separators and suffix, or the hexadecimal form with its exact value. Both conversions start from this split; an
    // invalid text leaves the form Invalid.
    internal static void Scan(string text, int start, int length, bool allowGrouping, out GesNumberToken token)
    {
        token = default;
        var end = start + length;
        while (start < end && text[start] is ' ' or '\t') start++;
        while (end > start && text[end - 1] is ' ' or '\t') end--;
        if (start == end) return;
        if (IsHexadecimal(text, start, end))
        {
            ReadHexadecimal(text, start, end, ref token);
            return;
        }

        token.Factor = 1;
        if (text[end - 1] == '%')
        {
            end--;
            token.Suffixed = token.Percent = true;
            token.Shift = -2;
        }
        else if (MayEndWithSuffix(text, start, end) &&
                 GesQuantityUnits.TryMatchTrailingSuffix(text, start, end, out var suffix) && IsSuffixAttached(text, start, end - suffix.Text.Length))
        {
            token.Suffixed = true;
            token.Unit = suffix.Unit;
            token.Shift = suffix.Exponent;
            token.Factor = suffix.Factor;
            end -= suffix.Text.Length;
        }
        if (start == end) return;
        token.Start = start;
        token.End = end;
        if (text.AsSpan(start, end - start).SequenceEqual("NaN".AsSpan()))
        {
            token.Form = GesNumberForm.NaN;
            return;
        }

        var position = start;
        var negative = text[position] == '-';
        if (text[position] is '+' or '-') position++;
        if (position == end) return;
        token.Negative = negative;
        if (text.AsSpan(position, end - position).SequenceEqual("Infinity".AsSpan()))
        {
            token.Form = GesNumberForm.Infinity;
            return;
        }

        var digitsStart = position;
        var underscores = false;
        var integerDigits = ReadDigits(text, ref position, end, ref underscores);
        if (integerDigits == 0) return;
        var grouping = position < end && text[position] == ',';
        if (grouping)
        {
            if (!allowGrouping || integerDigits > 3) return;
            while (position < end && text[position] == ',')
            {
                position++;
                if (ReadDigits(text, ref position, end, ref underscores) != 3) return;
            }
        }
        var fractionalDigits = 0;
        if (position < end && text[position] == '.')
        {
            position++;
            fractionalDigits = ReadDigits(text, ref position, end, ref underscores);
            if (fractionalDigits == 0) return;
        }
        var mantissaEnd = position;
        long exponent = 0;
        if (position < end && text[position] is 'e' or 'E')
        {
            position++;
            var exponentNegative = position < end && text[position] == '-';
            if (position < end && text[position] is '+' or '-') position++;
            var exponentStart = position;
            if (ReadDigits(text, ref position, end, ref underscores) == 0) return;
            for (var i = exponentStart; i < position; i++)
                if (IsDigit(text[i])) exponent = Math.Min(MaximumExponent, exponent * 10 + text[i] - '0');
            if (exponentNegative) exponent = -exponent;
        }
        if (position != end || grouping && underscores) return;
        token.Form = GesNumberForm.Decimal;
        token.DigitsStart = digitsStart;
        token.MantissaEnd = mantissaEnd;
        token.FractionalDigits = fractionalDigits;
        token.Exponent = exponent;
        token.Separators = underscores || grouping;
    }

    // The Int64 or binary64 value of a scanned token: `percentage` reads a ratio, `percentageMagnitude` scales a token
    // without suffix as if it ended with `%`.
    internal static GesNumberLiteral Convert(string text, in GesNumberToken token, bool percentage, bool percentageMagnitude)
    {
        switch (token.Form)
        {
            case GesNumberForm.Invalid:
                return default;
            case GesNumberForm.Hexadecimal:
                if (percentageMagnitude) return default;
                return percentage ? Percentage(token.HexadecimalValue) : Integer(token.HexadecimalValue, GesQuantityUnit.UnitNone);
        }

        var unit = token.Unit;
        if (percentage && unit != GesQuantityUnit.UnitNone) return default;
        if (token.Form == GesNumberForm.NaN) return Nothing;
        if (token.Form == GesNumberForm.Infinity) return percentage ? Nothing : Float(token.Negative ? double.NegativeInfinity : double.PositiveInfinity, unit);

        var shift = token.Suffixed ? token.Shift : percentageMagnitude ? -2 : 0;
        var digitsStart = token.DigitsStart;
        var mantissaEnd = token.MantissaEnd;
        var negative = token.Negative;
        var exponent = token.Exponent;
        var fractionalDigits = token.FractionalDigits;
        if (token.Factor != 1) return ReadFactored(text, digitsStart, mantissaEnd, negative, fractionalDigits, exponent + shift, token.Factor, unit);

        var digits = 0;
        var first = -1;
        var last = -1;
        for (var i = digitsStart; i < mantissaEnd; i++)
        {
            if (!IsDigit(text[i])) continue;
            if (text[i] != '0')
            {
                if (first < 0) first = digits;
                last = digits;
            }
            digits++;
        }
        if (first < 0) return percentage ? Percentage(0) : Integer(0, unit);

        var power = exponent - fractionalDigits + digits - last - 1 + shift;
        if (!percentage && power >= 0 && last - first + 1 + power <= 19)
        {
            ulong magnitude = 0;
            var digitIndex = 0;
            for (var i = digitsStart; i < mantissaEnd; i++)
            {
                if (!IsDigit(text[i])) continue;
                if (digitIndex >= first && digitIndex <= last) magnitude = magnitude * 10 + (uint)(text[i] - '0');
                digitIndex++;
            }
            for (var i = 0L; i < power; i++) magnitude *= 10;
            var limit = negative ? 9223372036854775808UL : 9223372036854775807UL;
            if (magnitude <= limit)
            {
                var value = negative ? unchecked(-(long)magnitude) : (long)magnitude;
                return Integer(value, unit);
            }
        }

        double number;
        if (!token.Separators && shift == 0)
        {
            if (!double.TryParse(text.AsSpan(token.Start, token.End - token.Start), DecimalStyles, CultureInfo.InvariantCulture, out number)) return default;
        }
        else
        {
            // Percentage and prefix scaling adjust the decimal exponent before the single binary64 rounding.
            var capacity = mantissaEnd - token.Start + 24;
            Span<char> buffer = capacity <= 256 ? stackalloc char[256] : new char[capacity];
            var count = 0;
            for (var i = token.Start; i < mantissaEnd; i++)
                if (text[i] is not ('_' or ',')) buffer[count++] = text[i];
            buffer[count++] = 'e';
            (exponent + shift).TryFormat(buffer.Slice(count), out var written, provider: CultureInfo.InvariantCulture);
            count += written;
            if (!double.TryParse(buffer.Slice(0, count), DecimalStyles, CultureInfo.InvariantCulture, out number)) return default;
        }
        return percentage
            ? double.IsFinite(number) ? Percentage(number) : Nothing
            : Float(number, unit);
    }

    // The exact value significand × 10^exponent of a finite decimal or hexadecimal token with its suffix scaling, for
    // schemas, whose quantization and hash depend on the decimal as written. A hexadecimal token is an integer with
    // exponent 0. False for NaN, Infinity, a written exponent beyond ±MaximumExactExponent, and a value whose significant
    // digits do not fit Int64; trailing zeros beyond that range only raise the exponent.
    internal static bool TryExact(string text, in GesNumberToken token, out long significand, out int exponent)
    {
        significand = 0;
        exponent = 0;
        if (token.Form == GesNumberForm.Hexadecimal)
        {
            significand = token.HexadecimalValue;
            return true;
        }
        if (token.Form != GesNumberForm.Decimal || token.Exponent is > MaximumExactExponent or < -MaximumExactExponent) return false;

        var negative = token.Negative;
        var limit = negative ? 1UL << 63 : long.MaxValue;
        ulong magnitude = 0;
        var scale = token.Exponent + token.Shift;
        var fraction = false;
        for (var i = token.DigitsStart; i < token.MantissaEnd; i++)
        {
            var c = text[i];
            if (c == '.') fraction = true;
            if (!IsDigit(c)) continue;
            if (magnitude > (limit - (ulong)(c - '0')) / 10)
            {
                // Trailing zeros beyond the range keep the value; other digits are too exact.
                if (c != '0') return false;
                if (!fraction) scale++;
            }
            else
            {
                magnitude = (magnitude * 10) + (ulong)(c - '0');
                if (fraction) scale--;
            }
        }

        if (token.Factor != 1)
        {
            if (magnitude > limit / (ulong)token.Factor) return false;
            magnitude *= (ulong)token.Factor;
        }

        if (scale is > int.MaxValue or < int.MinValue) return false;
        significand = negative ? unchecked((long)(0UL - magnitude)) : (long)magnitude;
        exponent = (int)scale;
        return true;
    }

    // A sign followed by `0x` starts the hexadecimal form, which is checked before unit suffixes because `B` and other
    // suffix letters are hexadecimal digits.
    private static bool IsHexadecimal(string text, int start, int end)
    {
        if (text[start] is '+' or '-') start++;
        return end - start >= 2 && text[start] == '0' && text[start + 1] == 'x';
    }

    // An exact Int64 from hexadecimal digits with `_` between digits; no unit, percentage or fraction, and a magnitude
    // above Int64.MaxValue is invalid also with a minus sign.
    private static void ReadHexadecimal(string text, int start, int end, ref GesNumberToken token)
    {
        var tokenStart = start;
        var negative = text[start] == '-';
        if (text[start] is '+' or '-') start++;
        var position = start + 2;
        if (position == end) return;
        ulong magnitude = 0;
        while (position < end)
        {
            var digit = HexDigit(text[position]);
            if (digit < 0 || magnitude > long.MaxValue >> 4) return;
            magnitude = magnitude << 4 | (uint)digit;
            if (magnitude > long.MaxValue) return;
            position++;
            if (position < end && text[position] == '_' && position + 1 < end && HexDigit(text[position + 1]) >= 0) position++;
        }
        token.Form = GesNumberForm.Hexadecimal;
        token.Negative = negative;
        token.Start = tokenStart;
        token.End = end;
        token.DigitsStart = start + 2;
        token.MantissaEnd = end;
        token.Factor = 1;
        token.HexadecimalValue = negative ? -(long)magnitude : (long)magnitude;
    }

    internal static int HexDigit(char value) => value switch
    {
        >= '0' and <= '9' => value - '0',
        >= 'a' and <= 'f' => value - 'a' + 10,
        >= 'A' and <= 'F' => value - 'A' + 10,
        _ => -1
    };

    // Spellings such as Wh, KiB or rpm multiply the mantissa digits exactly by an integer factor that is no power of ten
    // before rounding. They carry a unit, so the caller has already rejected percentage decoding.
    private static GesNumberLiteral ReadFactored(string text, int digitsStart, int mantissaEnd, bool negative, int fractionalDigits, long exponent, long factor, GesQuantityUnit unit)
    {
        var mantissaDigits = 0;
        for (var i = digitsStart; i < mantissaEnd; i++)
            if (IsDigit(text[i])) mantissaDigits++;
        // A factor below 2^63 adds at most 19 digits.
        Span<char> digitBuffer = mantissaDigits + 19 <= 128 ? stackalloc char[128] : new char[mantissaDigits + 19];
        var digits = 0;
        for (var i = digitsStart; i < mantissaEnd; i++)
            if (IsDigit(text[i])) digitBuffer[digits++] = text[i];
        digits = MultiplyDecimal(digitBuffer, digits, factor);

        var first = -1;
        var last = -1;
        for (var i = 0; i < digits; i++)
        {
            if (digitBuffer[i] == '0') continue;
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0) return Integer(0, unit);

        var power = exponent - fractionalDigits + digits - last - 1;
        if (power >= 0 && last - first + 1 + power <= 19)
        {
            ulong magnitude = 0;
            for (var i = first; i <= last; i++) magnitude = magnitude * 10 + (uint)(digitBuffer[i] - '0');
            for (var i = 0L; i < power; i++) magnitude *= 10;
            var limit = negative ? 9223372036854775808UL : 9223372036854775807UL;
            if (magnitude <= limit)
            {
                var value = negative ? unchecked(-(long)magnitude) : (long)magnitude;
                return Integer(value, unit);
            }
        }

        Span<char> buffer = digits + 32 <= 256 ? stackalloc char[256] : new char[digits + 32];
        var count = 0;
        if (negative) buffer[count++] = '-';
        digitBuffer.Slice(0, digits).CopyTo(buffer.Slice(count));
        count += digits;
        buffer[count++] = 'e';
        (exponent - fractionalDigits).TryFormat(buffer.Slice(count), out var written, provider: CultureInfo.InvariantCulture);
        count += written;
        return double.TryParse(buffer.Slice(0, count), DecimalStyles, CultureInfo.InvariantCulture, out var number) ? Float(number, unit) : default;
    }

    // Only these characters end a unit spelling, so plain numbers and other text skip the suffix table. A native test
    // keeps the set in step with GesQuantityUnits.Suffixes.
    internal static bool MayEndWithSuffix(string text, int start, int end)
    {
        var last = text[end - 1];
        return last is 's' or 'm' or 'h' or 'z' or 'g' or 't' or 'a' or 'p' or 'x' or 'v' or 'B' or 'C' or 'N' or 'J' or 'W' or 'V' or 'A' or 'K' or 'F'
                or 'T' or 'H' or 'L' or ')' or '\u00B0' or '\u00B2' or '\u00B3' or '\u03A9' or '\u2126'
            || last is '2' or '3' && end - start > 2 && text[end - 2] == '^';
    }

    // The end of an unquoted scalar token from `position`: whitespace, a comma or a `)` ends it, and inside a list also `[`
    // and `]`. A `(` right after `/` opens a unit part such as `J/(kg·K)`, whose `)` belongs to the token.
    internal static int TokenEnd(string text, int position, bool brackets)
    {
        var start = position;
        var depth = 0;
        for (; position < text.Length; position++)
        {
            var c = text[position];
            if (c is ' ' or '\t' or '\r' or '\n' or ',' || brackets && c is '[' or ']') break;
            if (c == '(' && position > start && text[position - 1] == '/') depth++;
            else if (c == ')' && depth-- == 0) break;
        }

        return position;
    }

    // A unit suffix belongs to the number only when it directly follows a digit or the special values.
    private static bool IsSuffixAttached(string text, int start, int suffixStart)
    {
        if (IsDigit(text[suffixStart - 1])) return true;
        var position = start;
        if (text[position] is '+' or '-') position++;
        var length = suffixStart - position;
        return length == 8 && string.CompareOrdinal(text, position, "Infinity", 0, 8) == 0
            || suffixStart - start == 3 && string.CompareOrdinal(text, start, "NaN", 0, 3) == 0;
    }

    // Multiplies the decimal digits in place by a positive factor of at most 2^40 and returns the new digit count.
    private static int MultiplyDecimal(Span<char> digits, int count, long factor)
    {
        var carry = 0L;
        for (var i = count - 1; i >= 0; i--)
        {
            var product = (digits[i] - '0') * factor + carry;
            digits[i] = (char)('0' + product % 10);
            carry = product / 10;
        }
        if (carry == 0) return count;
        var extra = 0;
        for (var rest = carry; rest > 0; rest /= 10) extra++;
        for (var i = count - 1; i >= 0; i--) digits[i + extra] = digits[i];
        for (var i = extra - 1; i >= 0; i--)
        {
            digits[i] = (char)('0' + carry % 10);
            carry /= 10;
        }
        return count + extra;
    }

    private static int ReadDigits(string text, ref int position, int end, ref bool underscores)
    {
        var count = 0;
        while (position < end && IsDigit(text[position]))
        {
            count++;
            position++;
            if (position < end && text[position] == '_' && position + 1 < end && IsDigit(text[position + 1]))
            {
                underscores = true;
                position++;
            }
        }
        return count;
    }

    private static bool IsDigit(char value) => value is >= '0' and <= '9';
}
