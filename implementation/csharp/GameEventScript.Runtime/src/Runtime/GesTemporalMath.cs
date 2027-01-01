// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime;

// The arithmetic of the date and time values on their counts (specs/Semantics/Time.md#arithmetic), shared by the VM and the
// public value types. A result outside its range is null.
internal static class GesTemporalMath
{
    // Whether three Duration parts lie within their bounds and all nonzero parts share one sign.
    internal static bool IsDuration(long months, long days, long milliseconds)
        => months is >= -GesCalendar.MaxDurationMonths and <= GesCalendar.MaxDurationMonths && days is >= -GesCalendar.MaxDurationDays and <= GesCalendar.MaxDurationDays &&
           milliseconds is >= -GesCalendar.MaxDurationMilliseconds and <= GesCalendar.MaxDurationMilliseconds &&
           !((months > 0 || days > 0 || milliseconds > 0) && (months < 0 || days < 0 || milliseconds < 0));

    // A date plus a Duration with only months and days: months first, clamped to the end of the month, then days.
    internal static long? AddToDate(long days, long months, long durationDays, long milliseconds)
    {
        if (milliseconds != 0) return null;
        if ((months == 0 ? days : GesCalendar.AddMonths(days, months)) is not { } moved) return null;
        var result = moved + durationDays;
        return GesCalendar.IsDay(result) ? result : null;
    }

    // A date-time plus a Duration: months (clamped), then days, then milliseconds, which carry into the date.
    internal static long? AddToDateTime(long value, long months, long days, long milliseconds)
    {
        var date = GesCalendar.FloorDivide(value, GesCalendar.MillisecondsPerDay);
        var time = value - date * GesCalendar.MillisecondsPerDay;
        if ((months == 0 ? date : GesCalendar.AddMonths(date, months)) is not { } moved) return null;
        var result = (moved + days) * GesCalendar.MillisecondsPerDay + time + milliseconds;
        return GesCalendar.IsMillisecond(result) ? result : null;
    }

    // An instant plus an exact Duration.
    internal static long? AddToInstant(long value, long months, long days, long milliseconds)
    {
        if (months != 0 || days != 0) return null;
        var result = value + milliseconds;
        return GesCalendar.IsMillisecond(result) ? result : null;
    }

    // A time of day plus an exact Duration, wrapping around midnight.
    internal static long? AddToTime(long value, long months, long days, long milliseconds)
        => months != 0 || days != 0 ? null : GesCalendar.FloorModulo(value + milliseconds, GesCalendar.MillisecondsPerDay);

    // A week plus a Duration whose only part is days, a multiple of 7.
    internal static long? AddToYearWeek(long value, long months, long days, long milliseconds)
    {
        if (months != 0 || milliseconds != 0 || days % 7 != 0) return null;
        var result = value + days / 7;
        return GesCalendar.IsWeek(result) ? result : null;
    }

    // A month plus a Duration whose only part is months.
    internal static long? AddToYearMonth(long value, long months, long days, long milliseconds)
    {
        if (days != 0 || milliseconds != 0) return null;
        var result = value + months;
        return GesCalendar.IsMonth(result) ? result : null;
    }

    // The Duration of a date-time difference: days and milliseconds with one sign, |milliseconds| below one day.
    internal static void DateTimeDifference(long left, long right, out long days, out long milliseconds)
    {
        var difference = left - right;
        days = difference / GesCalendar.MillisecondsPerDay;
        milliseconds = difference - days * GesCalendar.MillisecondsPerDay;
    }

    // Each part times n, or false when a part leaves its bound.
    internal static bool Multiply(long months, long days, long milliseconds, long factor, out long resultMonths, out long resultDays, out long resultMilliseconds)
    {
        resultMonths = resultDays = resultMilliseconds = 0;
        if (!Scale(months, factor, GesCalendar.MaxDurationMonths, out resultMonths) || !Scale(days, factor, GesCalendar.MaxDurationDays, out resultDays) ||
            !Scale(milliseconds, factor, GesCalendar.MaxDurationMilliseconds, out resultMilliseconds))
            return false;
        return IsDuration(resultMonths, resultDays, resultMilliseconds);
    }

    private static bool Scale(long part, long factor, long bound, out long result)
    {
        result = 0;
        if (part == 0 || factor == 0) return true;
        if (factor == long.MinValue || Math.Abs(factor) > bound / Math.Abs(part)) return false;
        result = part * factor;
        return true;
    }

    // R11: two Durations compare only when, taken together, at most one of their parts is nonzero; null otherwise.
    internal static int? CompareDurations(long leftMonths, long leftDays, long leftMilliseconds, long rightMonths, long rightDays, long rightMilliseconds)
    {
        var months = leftMonths != 0 || rightMonths != 0;
        var days = leftDays != 0 || rightDays != 0;
        var milliseconds = leftMilliseconds != 0 || rightMilliseconds != 0;
        if ((months ? 1 : 0) + (days ? 1 : 0) + (milliseconds ? 1 : 0) > 1) return null;
        return months ? leftMonths.CompareTo(rightMonths) : days ? leftDays.CompareTo(rightDays) : leftMilliseconds.CompareTo(rightMilliseconds);
    }

    // The total order of sorting: months, then days, then milliseconds; it agrees with CompareDurations wherever that compares.
    internal static int SortDurations(long leftMonths, long leftDays, long leftMilliseconds, long rightMonths, long rightDays, long rightMilliseconds)
    {
        var comparison = leftMonths.CompareTo(rightMonths);
        if (comparison == 0) comparison = leftDays.CompareTo(rightDays);
        return comparison != 0 ? comparison : leftMilliseconds.CompareTo(rightMilliseconds);
    }
}
