// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime;

/// <summary>
/// Language-neutral binary64 and signed-64 helpers shared by compiler, runtime,
/// and conformance tooling. None of these methods relies on the CLR overflow
/// context or on the platform's default number formatting.
/// </summary>
internal static class GesNumber
{
    internal const int RuntimeEqualityUlps = 2;
    internal const double Int64UpperExclusive = 9223372036854775808d;
    internal const double Int64LowerInclusive = -9223372036854775808d;

    internal static GesValue Cast(in GesValue value)
    {
        if (value.Kind == GesBytecodeTypeKind.Integer) return value;
        if (value.Kind == GesBytecodeTypeKind.Text)
        {
            return GesTextNumberCast.Read(value.TextValue) ?? GesValue.GesNothing();
        }

        if (value.Kind == GesBytecodeTypeKind.Series && value.ObjectValue is GesSeriesValue series)
        {
            var first = series.GetTerm(0);
            return Cast(in first);
        }

        return GesValue.GesFloat(value.AsNumeric, value.Kind == GesBytecodeTypeKind.Float ? value.Unit : GesQuantityUnit.UnitNone);
    }

    internal static GesValue Power(in GesValue value, in GesValue exponent)
    {
        if (value.IsNothing || exponent.IsNothing) return GesValue.GesNothing();
        if (exponent.HasUnit) return GesValue.GesFloat(double.NaN);

        var right = exponent.AsNumeric;
        if (double.IsNaN(right)) return GesValue.GesFloat(double.NaN);

        // Quantity powers follow the unit derivations, for example `m` squared is `m²`; others are invalid.
        var unit = GesQuantityUnit.UnitNone;
        if (value.HasUnit)
        {
            if (GesQuantityUnits.Power(value.Unit, right) is not { } powered) return GesValue.GesFloat(double.NaN);
            unit = powered;
        }

        return GesValue.GesFloat(Power(value.AsNumeric, right), unit);
    }

    // A binary64 power: NaN for NaN, the platform's pow, and for the exponent 0.5, which `sqrt` and `√` lower to, the correctly
    // rounded square root, so that a root has the same bits on every platform.
    internal static double Power(double left, double right)
        => double.IsNaN(left) || double.IsNaN(right) ? double.NaN : right == 0.5d ? SquareRoot(left) : Math.Pow(left, right);

    // The square root that pow gives for the exponent 0.5: correctly rounded, and +infinity for -infinity.
    internal static double SquareRoot(double value) => double.IsNegativeInfinity(value) ? double.PositiveInfinity : Math.Sqrt(value);

    internal static bool CanRepresentAsInteger(double value)
        => double.IsFinite(value) &&
           value >= Int64LowerInclusive &&
           value < Int64UpperExclusive &&
           value == Math.Truncate(value);

    internal static long ToIntegerSaturated(double value)
    {
        if (double.IsNaN(value)) return 0;
        if (value >= Int64UpperExclusive) return long.MaxValue;
        if (value < Int64LowerInclusive) return long.MinValue;
        return (long)Math.Truncate(value);
    }

    internal static long? AddExact(long left, long right)
    {
        var result = unchecked(left + right);
        return ((left ^ result) & (right ^ result)) < 0 ? null : result;
    }

    internal static long? SubtractExact(long left, long right)
    {
        var result = unchecked(left - right);
        return ((left ^ right) & (left ^ result)) < 0 ? null : result;
    }

    internal static long? MultiplyExact(long left, long right)
    {
        if (left == 0 || right == 0) return 0;
        if (left == -1) return right == long.MinValue ? null : -right;
        if (right == -1) return left == long.MinValue ? null : -left;

        var result = unchecked(left * right);
        return result / right == left ? result : null;
    }

    internal static long? FloorDivideExact(long left, long right)
    {
        if (right == 0 || left == long.MinValue && right == -1) return null;
        var quotient = left / right;
        var remainder = left % right;
        return remainder != 0 && (left < 0) != (right < 0) ? quotient - 1 : quotient;
    }

    internal static long Remainder(long left, long right)
        => left == long.MinValue && right == -1 ? 0 : left % right;

    internal static long Modulo(long left, long right)
    {
        var remainder = Remainder(left, right);
        return remainder != 0 && (remainder < 0) != (right < 0)
            ? remainder + right
            : remainder;
    }

    internal static double RoundHalfTowardZero(double value)
    {
        var absolute = Math.Abs(value);
        var floor = Math.Floor(absolute);
        var roundedAbsolute = absolute - floor > 0.5d ? floor + 1d : floor;
        return value < 0d ? -roundedAbsolute : roundedAbsolute;
    }

    internal static double CanonicalizeZero(double value) => value == 0d ? 0d : value;

    internal static bool EqualsWithinUlps(double left, double right, ulong maxUlps)
    {
        if (double.IsNaN(left) || double.IsNaN(right)) return false;
        if (double.IsInfinity(left) || double.IsInfinity(right)) return left == right;
        if (left == right) return true; // Includes +0 and -0.

        var leftBits = OrderedBits(left);
        var rightBits = OrderedBits(right);
        var distance = leftBits >= rightBits ? leftBits - rightBits : rightBits - leftBits;
        return distance <= maxUlps;
    }

    internal static string FormatCanonicalFloat(double value)
    {
        if (double.IsPositiveInfinity(value)) return "Infinity";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        if (double.IsNaN(value)) return "NaN";
        if (value == 0d) return "0";

        Span<char> text = stackalloc char[LongestFloat];
        return new string(text.Slice(0, FormatCanonicalFloat(value, text)));
    }

    // The characters a destination for a finite value holds: 17 digits, two signs, a point, `e` and three exponent digits
    // take 24.
    internal const int LongestFloat = 32;

    // Writes a finite value without allocating and returns the number of characters.
    internal static int FormatCanonicalFloat(double value, Span<char> destination)
    {
        // Both zeroes write without a sign.
        (value == 0d ? 0d : value).TryFormat(destination, out var count, "R", CultureInfo.InvariantCulture);
        var exponentIndex = destination.Slice(0, count).IndexOf('E');
        if (exponentIndex < 0) return count;

        var exponent = int.Parse(destination.Slice(exponentIndex + 1, count - exponentIndex - 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        destination[exponentIndex] = 'e';
        exponent.TryFormat(destination.Slice(exponentIndex + 1), out var digits, default, CultureInfo.InvariantCulture);
        return exponentIndex + 1 + digits;
    }

    private static ulong OrderedBits(double value)
    {
        var bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
        return (bits & 0x8000000000000000UL) != 0
            ? ~bits
            : bits | 0x8000000000000000UL;
    }
}
