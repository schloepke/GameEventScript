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
}
