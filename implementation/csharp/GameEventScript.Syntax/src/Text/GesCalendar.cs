// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Syntax;

// The proleptic Gregorian calendar of the date and time values (specs/Semantics/Time.md): years 0001 to 9999, counts since
// 1970-01-01 and the ISO week date. Every count fits in ±2^53.
internal static class GesCalendar
{
    internal const long MillisecondsPerSecond = 1_000;
    internal const long MillisecondsPerMinute = 60_000;
    internal const long MillisecondsPerHour = 3_600_000;
    internal const long MillisecondsPerDay = 86_400_000;

    // Days since 1970-01-01 of 0001-01-01 and 9999-12-31.
    internal const long MinDay = -719_162;
    internal const long MaxDay = 2_932_896;
    // Milliseconds since 1970-01-01T00:00 of 0001-01-01T00:00 and 9999-12-31T23:59:59.999.
    internal const long MinMillisecond = MinDay * MillisecondsPerDay;
    internal const long MaxMillisecond = (MaxDay + 1) * MillisecondsPerDay - 1;
    // Weeks since the week of 1970-01-01 (Monday 1969-12-29) of 0001-W01 and 9999-W52.
    internal const long MinWeek = -102_737;
    internal const long MaxWeek = 418_985;
    // Months since 1970-01 of 0001-01 and 9999-12.
    internal const long MinMonth = -23_628;
    internal const long MaxMonth = 96_359;
    // The bounds of a Duration's parts: the span of the value range, so the difference of any two values fits.
    internal const long MaxDurationMonths = 119_987;
    internal const long MaxDurationDays = 3_652_058;
    internal const long MaxDurationMilliseconds = 315_537_897_599_999;

    internal static bool IsDay(long days) => days is >= MinDay and <= MaxDay;

    internal static bool IsMillisecond(long milliseconds) => milliseconds is >= MinMillisecond and <= MaxMillisecond;

    internal static bool IsTimeOfDay(long milliseconds) => milliseconds is >= 0 and < MillisecondsPerDay;

    internal static bool IsWeek(long weeks) => weeks is >= MinWeek and <= MaxWeek;

    internal static bool IsMonth(long months) => months is >= MinMonth and <= MaxMonth;

    internal static bool IsLeapYear(long year) => year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);

    internal static int DaysInMonth(long year, long month)
        => month == 2 ? IsLeapYear(year) ? 29 : 28 : month is 4 or 6 or 9 or 11 ? 30 : 31;

    internal static long FloorDivide(long value, long divisor)
    {
        var quotient = value / divisor;
        return value % divisor != 0 && (value < 0) != (divisor < 0) ? quotient - 1 : quotient;
    }

    internal static long FloorModulo(long value, long divisor) => value - FloorDivide(value, divisor) * divisor;

    // Days since 1970-01-01 of a valid year, month and day (Howard Hinnant's days_from_civil).
    internal static long DaysFromCivil(long year, long month, long day)
    {
        year -= month <= 2 ? 1 : 0;
        var era = FloorDivide(year, 400);
        var yearOfEra = year - era * 400;
        var dayOfYear = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
        var dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
        return era * 146_097 + dayOfEra - 719_468;
    }

    // The year, month and day of days since 1970-01-01 (Howard Hinnant's civil_from_days).
    internal static void CivilFromDays(long days, out long year, out long month, out long day)
    {
        days += 719_468;
        var era = FloorDivide(days, 146_097);
        var dayOfEra = days - era * 146_097;
        var yearOfEra = (dayOfEra - dayOfEra / 1_460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365;
        var dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
        var shifted = (5 * dayOfYear + 2) / 153;
        day = dayOfYear - (153 * shifted + 2) / 5 + 1;
        month = shifted < 10 ? shifted + 3 : shifted - 9;
        year = yearOfEra + era * 400 + (month <= 2 ? 1 : 0);
    }

    // Days since 1970-01-01 of a calendar date, or null when it is no date of years 0001 to 9999.
    internal static long? Day(long year, long month, long day)
        => year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DaysInMonth(year, month) ? DaysFromCivil(year, month, day) : null;

    // 1 for Monday to 7 for Sunday; 1970-01-01 was a Thursday.
    internal static long Weekday(long days) => FloorModulo(days + 3, 7) + 1;

    internal static long DayOfYear(long days)
    {
        CivilFromDays(days, out var year, out _, out _);
        return days - DaysFromCivil(year, 1, 1) + 1;
    }

    // The ISO week-numbering year and week of a day: the week belongs to the year of its Thursday.
    internal static void IsoWeek(long days, out long weekYear, out long week)
    {
        var thursday = days - Weekday(days) + 4;
        CivilFromDays(thursday, out weekYear, out _, out _);
        week = (thursday - DaysFromCivil(weekYear, 1, 1)) / 7 + 1;
    }

    // The Monday of week 1 of an ISO week-numbering year: the week that holds January 4.
    internal static long FirstMonday(long weekYear)
    {
        var january4 = DaysFromCivil(weekYear, 1, 4);
        return january4 - Weekday(january4) + 1;
    }

    internal static long WeeksInYear(long weekYear) => (FirstMonday(weekYear + 1) - FirstMonday(weekYear)) / 7;

    // Days since 1970-01-01 of an ISO week date, or null when it is none of years 0001 to 9999.
    internal static long? WeekDay(long weekYear, long week, long weekday)
    {
        if (weekYear is < 1 or > 9999 || week < 1 || week > WeeksInYear(weekYear) || weekday is < 1 or > 7) return null;
        var days = FirstMonday(weekYear) + (week - 1) * 7 + weekday - 1;
        return IsDay(days) ? days : null;
    }

    // Days since 1970-01-01 of an ordinal date, or null when it is none.
    internal static long? OrdinalDay(long year, long dayOfYear)
        => year is >= 1 and <= 9999 && dayOfYear >= 1 && dayOfYear <= (IsLeapYear(year) ? 366 : 365) ? DaysFromCivil(year, 1, 1) + dayOfYear - 1 : null;

    // Weeks since the week of 1970-01-01 of the week that holds a day; the Monday 1969-12-29 is day −3.
    internal static long WeekOfDay(long days) => FloorDivide(days + 3, 7);

    // The Monday of a week count.
    internal static long MondayOfWeek(long weeks) => weeks * 7 - 3;

    // The week count of an ISO week, or null when the week does not exist.
    internal static long? Week(long weekYear, long week)
        => WeekDay(weekYear, week, 1) is { } monday ? WeekOfDay(monday) : null;

    // The month count of a year and month, or null for none of years 0001 to 9999.
    internal static long? Month(long year, long month)
        => year is >= 1 and <= 9999 && month is >= 1 and <= 12 ? (year - 1970) * 12 + month - 1 : null;

    internal static void YearMonthOf(long months, out long year, out long month)
    {
        year = FloorDivide(months, 12) + 1970;
        month = FloorModulo(months, 12) + 1;
    }

    // The month count of a day.
    internal static long MonthOfDay(long days)
    {
        CivilFromDays(days, out var year, out var month, out _);
        return (year - 1970) * 12 + month - 1;
    }

    // A day moved by whole months, clamped to the end of the target month, or null when the result leaves the range.
    internal static long? AddMonths(long days, long months)
    {
        CivilFromDays(days, out var year, out var month, out var day);
        var target = (year - 1970) * 12 + month - 1 + months;
        if (!IsMonth(target)) return null;
        YearMonthOf(target, out var targetYear, out var targetMonth);
        var last = DaysInMonth(targetYear, targetMonth);
        return DaysFromCivil(targetYear, targetMonth, day < last ? day : last);
    }
}
