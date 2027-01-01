// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The counts of the date and time types in schemas (specs/Schemas.md#date-and-time): each scalar type is an integer with a
// range, the count of specs/Semantics/Time.md; a Duration holds months, days and milliseconds, each signed over its bound.
internal static class GesSchemaTemporal
{
    // The parts of a Duration in wire order, with the largest magnitude of each.
    internal static readonly string[] PartNames = ["months", "days", "milliseconds"];

    internal static readonly long[] PartBounds = [GesCalendar.MaxDurationMonths, GesCalendar.MaxDurationDays, GesCalendar.MaxDurationMilliseconds];

    // The full range of the count of a scalar type, which a field without `between` takes.
    internal static long Lower(GesSchemaTypeKind kind) => kind switch
    {
        GesSchemaTypeKind.Instant or GesSchemaTypeKind.DateTime => GesCalendar.MinMillisecond,
        GesSchemaTypeKind.Date => GesCalendar.MinDay,
        GesSchemaTypeKind.Time => 0,
        GesSchemaTypeKind.YearWeek => GesCalendar.MinWeek,
        GesSchemaTypeKind.YearMonth => GesCalendar.MinMonth,
        _ => -GesCalendar.MaxDurationMilliseconds
    };

    internal static long Upper(GesSchemaTypeKind kind) => kind switch
    {
        GesSchemaTypeKind.Instant or GesSchemaTypeKind.DateTime => GesCalendar.MaxMillisecond,
        GesSchemaTypeKind.Date => GesCalendar.MaxDay,
        GesSchemaTypeKind.Time => GesCalendar.MillisecondsPerDay - 1,
        GesSchemaTypeKind.YearWeek => GesCalendar.MaxWeek,
        GesSchemaTypeKind.YearMonth => GesCalendar.MaxMonth,
        _ => GesCalendar.MaxDurationMilliseconds
    };

    // The count a bound holds; a decimal keeps trailing zeros in its exponent.
    internal static long Count(GesSchemaDecimal value) => Count(value.Significand, value.Exponent);

    internal static long Count(long significand, int exponent)
    {
        for (var power = 0; power < exponent; power++) significand *= 10;
        return significand;
    }

    // Whether a Duration field of the form holds the part.
    internal static bool Holds(GesSchemaDurationForm form, int part) => form switch
    {
        GesSchemaDurationForm.Exact => part == 2,
        GesSchemaDurationForm.Calendar => part < 2,
        _ => true
    };

    // The count of a text in any form the type reads (specs/Semantics/Time.md#text-forms), or null; a Duration reads as an
    // exact Duration's milliseconds and is null when it has months or days.
    internal static long? Read(GesSchemaTypeKind kind, string text)
    {
        switch (kind)
        {
            case GesSchemaTypeKind.Instant: return GesTemporalText.ReadInstant(text);
            case GesSchemaTypeKind.DateTime: return GesTemporalText.ReadDateTime(text);
            case GesSchemaTypeKind.Date: return GesTemporalText.ReadDate(text);
            case GesSchemaTypeKind.Time: return GesTemporalText.ReadTime(text);
            case GesSchemaTypeKind.YearWeek: return GesTemporalText.ReadYearWeek(text);
            case GesSchemaTypeKind.YearMonth: return GesTemporalText.ReadYearMonth(text);
            default:
                return GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds) && months == 0 && days == 0 ? milliseconds : null;
        }
    }

    // The canonical text of a count; a Duration's count is an exact Duration's milliseconds.
    internal static string Write(GesSchemaTypeKind kind, long count) => kind switch
    {
        GesSchemaTypeKind.Instant => GesTemporalText.WriteInstant(count),
        GesSchemaTypeKind.DateTime => GesTemporalText.WriteDateTime(count),
        GesSchemaTypeKind.Date => GesTemporalText.WriteDate(count),
        GesSchemaTypeKind.Time => GesTemporalText.WriteTime(count),
        GesSchemaTypeKind.YearWeek => GesTemporalText.WriteYearWeek(count),
        GesSchemaTypeKind.YearMonth => GesTemporalText.WriteYearMonth(count),
        _ => GesTemporalText.WriteDuration(0, 0, count)
    };

    // The canonical text of a default of a field of the type, or null when the text is in none of the type's forms. A Duration
    // default of every form reads its three parts.
    internal static string? Canonical(GesSchemaTypeKind kind, string text)
    {
        if (kind != GesSchemaTypeKind.Duration) return Read(kind, text) is { } count ? Write(kind, count) : null;
        return GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds) ? GesTemporalText.WriteDuration(months, days, milliseconds) : null;
    }

    // Whether a Duration's parts break the field: a part its form does not hold is not zero, or the milliseconds lie outside the
    // range of an exact Duration with `between`.
    internal static bool Breaks(GesSchemaDurationForm form, long? lower, long? upper, long months, long days, long milliseconds)
    {
        if (!Holds(form, 0) && months != 0 || !Holds(form, 1) && days != 0 || !Holds(form, 2) && milliseconds != 0) return true;
        return lower is { } from && milliseconds < from || upper is { } to && milliseconds > to;
    }

    // Whether nonzero parts have different signs, which no Duration has.
    internal static bool MixedSigns(long months, long days, long milliseconds)
    {
        var positive = months > 0 || days > 0 || milliseconds > 0;
        var negative = months < 0 || days < 0 || milliseconds < 0;
        return positive && negative;
    }

    // The numeric parts a computed field reads of a value of the type (specs/Schemas.md#computed-date-and-time), each with
    // the fixed range of its whole numbers.
    internal static (string Name, long Lower, long Upper)[] Parts(GesComputedType type) => type switch
    {
        GesComputedType.Instant => [("epochMilliseconds", GesCalendar.MinMillisecond, GesCalendar.MaxMillisecond)],
        GesComputedType.DateTime => [.. DateParts, .. TimeParts],
        GesComputedType.Date => DateParts,
        GesComputedType.Time => TimeParts,
        GesComputedType.YearWeek => [("weekYear", 1, 9999), ("week", 1, 53)],
        GesComputedType.YearMonth => [("year", 1, 9999), ("month", 1, 12), ("days", 28, 31)],
        GesComputedType.Duration =>
        [
            ("months", -GesCalendar.MaxDurationMonths, GesCalendar.MaxDurationMonths), ("days", -GesCalendar.MaxDurationDays, GesCalendar.MaxDurationDays),
            ("milliseconds", -GesCalendar.MaxDurationMilliseconds, GesCalendar.MaxDurationMilliseconds)
        ],
        _ => []
    };

    private static readonly (string, long, long)[] DateParts = [("year", 1, 9999), ("month", 1, 12), ("day", 1, 31), ("weekday", 1, 7), ("dayOfYear", 1, 366), ("week", 1, 53), ("weekYear", 1, 9999)];

    private static readonly (string, long, long)[] TimeParts = [("hour", 0, 23), ("minute", 0, 59), ("second", 0, 59), ("millisecond", 0, 999)];

    // The range of a numeric part of the type, or null for a name that is none.
    internal static (long Lower, long Upper)? PartRange(GesComputedType type, string name)
    {
        foreach (var (part, lower, upper) in Parts(type))
            if (part == name) return (lower, upper);
        return null;
    }

    // A numeric part of a value of the kind as the virtual machine reads it (GesTemporalOperations.Member), or null for another
    // name: a Duration has its months, days and milliseconds, a DateTime the parts of its date and of its time.
    internal static long? Part(GesComputedKind kind, long count, long months, long days, string name)
    {
        switch (kind)
        {
            case GesComputedKind.Instant:
                return name == "epochMilliseconds" ? count : null;
            case GesComputedKind.DateTime:
            {
                var day = GesCalendar.FloorDivide(count, GesCalendar.MillisecondsPerDay);
                return DatePart(day, name) ?? TimePart(count - day * GesCalendar.MillisecondsPerDay, name);
            }
            case GesComputedKind.Date:
                return DatePart(count, name);
            case GesComputedKind.Time:
                return TimePart(count, name);
            case GesComputedKind.YearWeek:
            {
                GesCalendar.IsoWeek(GesCalendar.MondayOfWeek(count), out var weekYear, out var week);
                return name == "weekYear" ? weekYear : name == "week" ? week : null;
            }
            case GesComputedKind.YearMonth:
            {
                GesCalendar.YearMonthOf(count, out var year, out var month);
                return name switch { "year" => year, "month" => month, "days" => GesCalendar.DaysInMonth(year, month), _ => null };
            }
            case GesComputedKind.Duration:
                return name switch { "months" => months, "days" => days, "milliseconds" => count, _ => null };
            default:
                return null;
        }
    }

    private static long? DatePart(long days, string name)
    {
        switch (name)
        {
            case "year" or "month" or "day":
                GesCalendar.CivilFromDays(days, out var year, out var month, out var day);
                return name == "year" ? year : name == "month" ? month : day;
            case "weekday": return GesCalendar.Weekday(days);
            case "dayOfYear": return GesCalendar.DayOfYear(days);
            case "week" or "weekYear":
                GesCalendar.IsoWeek(days, out var weekYear, out var week);
                return name == "week" ? week : weekYear;
            default: return null;
        }
    }

    private static long? TimePart(long milliseconds, string name) => name switch
    {
        "hour" => milliseconds / GesCalendar.MillisecondsPerHour,
        "minute" => milliseconds / GesCalendar.MillisecondsPerMinute % 60,
        "second" => milliseconds / GesCalendar.MillisecondsPerSecond % 60,
        "millisecond" => milliseconds % GesCalendar.MillisecondsPerSecond,
        _ => null
    };

    internal static bool IsTemporal(GesComputedType type) => type is >= GesComputedType.Instant and <= GesComputedType.Duration;

    // The kind of the values of a temporal type.
    internal static GesComputedKind Kind(GesComputedType type) => GesComputedKind.Instant + (type - GesComputedType.Instant);
}
