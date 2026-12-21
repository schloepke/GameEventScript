// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Syntax;

// Values of number tokens, such as `1_000.5` or `0xff`, for the syntax rules that test a literal's value. Number tokens
// have no sign and no exponent; digit separators carry no value. All of them are read by GesNumberLiteral.
internal static class GesNumberText
{
    // The binary64 value, correctly rounded.
    internal static double Value(string text)
    {
        var number = GesNumberLiteral.Read(text);
        return number.Kind == GesNumberLiteralKind.Integer ? number.IntegerValue : number.FloatValue;
    }

    // Whether a percentage token, such as `5` of `5%`, stays within the binary64 range as a ratio.
    internal static bool IsFinitePercentage(string text) => GesNumberLiteral.Read(text, percentage: true, percentageMagnitude: true).Kind == GesNumberLiteralKind.Percentage;

    // Whether the token is exactly an integer from 1 to Int32.MaxValue, such as `6`, `6.0` or `0x6`.
    internal static bool IsPositiveInt32(string text) => Whole(text, int.MaxValue) > 0;

    // Whether the token is exactly an integer from 0 to 255, such as `0`, `255`, `0xff` or `7.0`.
    internal static bool IsByte(string text) => Whole(text, 255) >= 0;

    // The exact integer value of the token from 0 to `maximum`, or -1.
    private static long Whole(string text, long maximum)
    {
        GesNumberLiteral.Scan(text, 0, text.Length, allowGrouping: false, out var token);
        if (!GesNumberLiteral.TryExact(text, in token, out var value, out var exponent) || value < 0) return -1;
        if (value == 0) return 0;
        for (; exponent < 0; exponent++)
        {
            if (value % 10 != 0) return -1;
            value /= 10;
        }

        for (; exponent > 0; exponent--)
        {
            if (value > maximum / 10) return -1;
            value *= 10;
        }

        return value <= maximum ? value : -1;
    }
}
