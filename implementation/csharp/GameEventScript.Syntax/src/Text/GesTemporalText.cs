// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace GameEventScript.Syntax;

// The ISO 8601 text of the date and time values (specs/Semantics/Time.md#text-forms): every type reads the extended and
// the basic format of its own forms and nothing else, and writes one extended form. Readers return the value's count, or
// null for text that is not one of the type's forms or lies outside the range.
internal static class GesTemporalText
{
    // Days since 1970-01-01 of `2026-12-16`, `2026-W51-3`, `2026-350` or their basic forms.
    internal static long? ReadDate(string text) => ReadDate(text, 0, text.Length, out _);

    // Milliseconds since midnight of `17:30`, `17:30:15`, `17:30:15.250` or their basic forms.
    internal static long? ReadTime(string text) => ReadTime(text, 0, text.Length, out _);

    // Milliseconds since 1970-01-01T00:00 of a date `T` a time, both extended or both basic.
    internal static long? ReadDateTime(string text) => ReadDateTime(text, 0, text.Length, out _);

    // Milliseconds since 1970-01-01T00:00Z of a date-time followed by `Z`, an offset `±hh:mm` (basic `±hhmm`) or `±hh`.
    internal static long? ReadInstant(string text)
    {
        var end = text.Length;
        if (end == 0) return null;
        long offset;
        bool? extended;
        if (text[end - 1] == 'Z')
        {
            offset = 0;
            extended = null;
            end--;
        }
        else
        {
            var sign = text.LastIndexOfAny(['+', '-']);
            var t = text.IndexOf('T');
            if (t < 0 || sign <= t) return null;
            if (ReadOffset(text, sign, end, out extended) is not { } minutes) return null;
            offset = minutes * GesCalendar.MillisecondsPerMinute;
            end = sign;
        }

        if (ReadDateTime(text, 0, end, out var dateTimeExtended) is not { } local) return null;
        if (extended is { } offsetExtended && offsetExtended != dateTimeExtended) return null;
        var instant = local - offset;
        return GesCalendar.IsMillisecond(instant) ? instant : null;
    }

    // Weeks since the week of 1970-01-01 of `2026-W21` or `2026W21`.
    internal static long? ReadYearWeek(string text)
    {
        if (text.Length is not (8 or 7) || Digits(text, 0, 4) is not { } year) return null;
        var position = 4;
        if (text.Length == 8 && text[position++] != '-') return null;
        if (text[position] != 'W' || Digits(text, position + 1, 2) is not { } week) return null;
        return GesCalendar.Week(year, week);
    }

    // Months since 1970-01 of `2026-05`; ISO 8601 has no basic form `YYYYMM`.
    internal static long? ReadYearMonth(string text)
        => text.Length == 7 && text[4] == '-' && Digits(text, 0, 4) is { } year && Digits(text, 5, 2) is { } month ? GesCalendar.Month(year, month) : null;

    // The months, days and milliseconds of `[-]P[nY][nM][nW][nD][T[nH][nM][n[.f]S]]` with at least one part; only the
    // seconds take a fraction of 1 to 3 digits. All nonzero parts share the sign, and each lies within its bound.
    internal static bool ReadDuration(string text, out long months, out long days, out long milliseconds)
    {
        months = days = milliseconds = 0;
        var position = 0;
        var negative = position < text.Length && text[position] == '-';
        if (negative) position++;
        if (position >= text.Length || text[position++] != 'P') return false;
        var parts = 0;
        var time = false;
        // The designators in their order: Y M W D, then after T: H M S.
        var order = 0;
        while (position < text.Length)
        {
            if (text[position] == 'T')
            {
                if (time) return false;
                time = true;
                position++;
                if (position >= text.Length) return false;
                continue;
            }

            var start = position;
            while (position < text.Length && IsDigit(text[position])) position++;
            if (position == start || position - start > 18) return false;
            var number = long.Parse(text.Substring(start, position - start), System.Globalization.CultureInfo.InvariantCulture);
            long fraction = 0;
            if (position < text.Length && text[position] is '.' or ',')
            {
                var fractionStart = ++position;
                while (position < text.Length && IsDigit(text[position])) position++;
                var count = position - fractionStart;
                if (count is < 1 or > 3) return false;
                fraction = long.Parse(text.Substring(fractionStart, count), System.Globalization.CultureInfo.InvariantCulture);
                for (var i = count; i < 3; i++) fraction *= 10;
                if (position >= text.Length || text[position] != 'S' || !time) return false;
            }

            if (position >= text.Length) return false;
            var designator = text[position++];
            var rank = time
                ? designator switch { 'H' => 5, 'M' => 6, 'S' => 7, _ => 0 }
                : designator switch { 'Y' => 1, 'M' => 2, 'W' => 3, 'D' => 4, _ => 0 };
            if (rank <= order) return false;
            order = rank;
            parts++;
            // The bounds keep every product far below the Int64 range.
            if (number > 1_000_000_000_000_000) return false;
            switch (rank)
            {
                case 1:
                    if (number > GesCalendar.MaxDurationMonths) return false;
                    months += number * 12;
                    break;
                case 2: months += number; break;
                case 3:
                    if (number > GesCalendar.MaxDurationDays) return false;
                    days += number * 7;
                    break;
                case 4: days += number; break;
                case 5:
                    if (number > GesCalendar.MaxDurationMilliseconds) return false;
                    milliseconds += number * GesCalendar.MillisecondsPerHour;
                    break;
                case 6:
                    if (number > GesCalendar.MaxDurationMilliseconds) return false;
                    milliseconds += number * GesCalendar.MillisecondsPerMinute;
                    break;
                default:
                    if (number > GesCalendar.MaxDurationMilliseconds) return false;
                    milliseconds += number * GesCalendar.MillisecondsPerSecond + fraction;
                    break;
            }

            if (months > GesCalendar.MaxDurationMonths || days > GesCalendar.MaxDurationDays || milliseconds > GesCalendar.MaxDurationMilliseconds) return false;
        }

        // `P` alone and a `T` without a time part are no durations.
        if (parts == 0 || time && order < 5) return false;
        if (negative)
        {
            months = -months;
            days = -days;
            milliseconds = -milliseconds;
        }

        return true;
    }

    // Minutes east of UTC of an offset text `Z`, `±hh:mm`, `±hhmm` or `±hh`; a negative zero and hours above 23 are none.
    internal static long? ReadOffset(string text) => text == "Z" ? 0 : ReadOffset(text, 0, text.Length, out _);

    private static long? ReadOffset(string text, int start, int end, out bool? extended)
    {
        extended = null;
        var length = end - start;
        if (length is not (3 or 5 or 6) || text[start] is not ('+' or '-') || Digits(text, start + 1, 2) is not { } hours || hours > 23) return null;
        long minutes = 0;
        if (length == 6)
        {
            if (text[start + 3] != ':' || Digits(text, start + 4, 2) is not { } extendedMinutes) return null;
            minutes = extendedMinutes;
            extended = true;
        }
        else if (length == 5)
        {
            if (Digits(text, start + 3, 2) is not { } basicMinutes) return null;
            minutes = basicMinutes;
            extended = false;
        }

        if (minutes > 59) return null;
        var total = hours * 60 + minutes;
        if (text[start] == '-')
        {
            if (total == 0) return null;
            total = -total;
        }

        return total;
    }

    private static long? ReadDate(string text, int start, int end, out bool extended)
    {
        extended = false;
        var length = end - start;
        if (length < 7 || Digits(text, start, 4) is not { } year) return null;
        var p = start + 4;
        switch (length)
        {
            case 10 when text[p] == '-' && text[p + 1] == 'W' && text[p + 4] == '-':
                extended = true;
                return Digits(text, p + 2, 2) is { } extendedWeek && Digits(text, p + 5, 1) is { } extendedWeekday ? GesCalendar.WeekDay(year, extendedWeek, extendedWeekday) : null;
            case 10 when text[p] == '-' && text[p + 3] == '-':
                extended = true;
                return Digits(text, p + 1, 2) is { } month && Digits(text, p + 4, 2) is { } day ? GesCalendar.Day(year, month, day) : null;
            case 8 when text[p] == '-':
                extended = true;
                return Digits(text, p + 1, 3) is { } ordinal ? GesCalendar.OrdinalDay(year, ordinal) : null;
            case 8 when text[p] == 'W':
                return Digits(text, p + 1, 2) is { } basicWeek && Digits(text, p + 3, 1) is { } basicWeekday ? GesCalendar.WeekDay(year, basicWeek, basicWeekday) : null;
            case 8:
                return Digits(text, p, 2) is { } basicMonth && Digits(text, p + 2, 2) is { } basicDay ? GesCalendar.Day(year, basicMonth, basicDay) : null;
            case 7:
                return Digits(text, p, 3) is { } basicOrdinal ? GesCalendar.OrdinalDay(year, basicOrdinal) : null;
            default:
                return null;
        }
    }

    private static long? ReadTime(string text, int start, int end, out bool extended)
    {
        extended = end - start > 2 && text[start + 2] == ':';
        var separator = extended ? 1 : 0;
        if (end - start < 4 + separator || Digits(text, start, 2) is not { } hours || Digits(text, start + 2 + separator, 2) is not { } minutes) return null;
        var position = start + 4 + separator;
        long seconds = 0;
        long fraction = 0;
        if (position < end)
        {
            if (extended && text[position++] != ':') return null;
            if (Digits(text, position, 2) is not { } secondValue || position + 2 > end) return null;
            seconds = secondValue;
            position += 2;
            if (position < end)
            {
                if (text[position] is not ('.' or ',')) return null;
                var count = end - position - 1;
                if (count is < 1 or > 3 || Digits(text, position + 1, count) is not { } fractionValue) return null;
                fraction = fractionValue;
                for (var i = count; i < 3; i++) fraction *= 10;
            }
        }

        if (hours > 23 || minutes > 59 || seconds > 59) return null;
        return hours * GesCalendar.MillisecondsPerHour + minutes * GesCalendar.MillisecondsPerMinute + seconds * GesCalendar.MillisecondsPerSecond + fraction;
    }

    private static long? ReadDateTime(string text, int start, int end, out bool extended)
    {
        extended = false;
        var t = text.IndexOf('T', start, end - start);
        if (t < 0 || ReadDate(text, start, t, out var dateExtended) is not { } days || ReadTime(text, t + 1, end, out var timeExtended) is not { } time) return null;
        if (dateExtended != timeExtended) return null;
        extended = dateExtended;
        return days * GesCalendar.MillisecondsPerDay + time;
    }

    // The value of `count` ASCII digits at `start`, or null when one is missing or no digit.
    private static long? Digits(string text, int start, int count)
    {
        if (start < 0 || start + count > text.Length) return null;
        long value = 0;
        for (var i = start; i < start + count; i++)
        {
            if (!IsDigit(text[i])) return null;
            value = value * 10 + (text[i] - '0');
        }

        return value;
    }

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    // `2026-12-16`.
    internal static string WriteDate(long days)
    {
        var builder = new StringBuilder(10);
        AppendDate(builder, days);
        return builder.ToString();
    }

    // `09:00`, `09:00:15` or `09:00:15.250`: seconds only when not zero, and then 3 fraction digits only when not zero.
    internal static string WriteTime(long milliseconds)
    {
        var builder = new StringBuilder(12);
        AppendTime(builder, milliseconds);
        return builder.ToString();
    }

    // `2026-12-16T10:30`.
    internal static string WriteDateTime(long milliseconds)
    {
        var builder = new StringBuilder(23);
        AppendDateTime(builder, milliseconds);
        return builder.ToString();
    }

    // `2026-12-16T09:00Z`, always with `Z`.
    internal static string WriteInstant(long milliseconds)
    {
        var builder = new StringBuilder(24);
        AppendDateTime(builder, milliseconds);
        return builder.Append('Z').ToString();
    }

    // `2026-W21`.
    internal static string WriteYearWeek(long weeks)
    {
        GesCalendar.IsoWeek(GesCalendar.MondayOfWeek(weeks), out var weekYear, out var week);
        var builder = new StringBuilder(8);
        Append(builder, weekYear, 4).Append("-W");
        return Append(builder, week, 2).ToString();
    }

    // `2026-05`.
    internal static string WriteYearMonth(long months)
    {
        GesCalendar.YearMonthOf(months, out var year, out var month);
        var builder = new StringBuilder(7);
        Append(builder, year, 4).Append('-');
        return Append(builder, month, 2).ToString();
    }

    // `[-]P[nY][nM][nD][T[nH][nM][n[.fff]S]]`: months from 12 split into years, days never become weeks, hours never fold
    // into days, the fraction drops trailing zeros, and zero is `PT0S`.
    internal static string WriteDuration(long months, long days, long milliseconds)
    {
        if (months == 0 && days == 0 && milliseconds == 0) return "PT0S";
        var builder = new StringBuilder(24);
        if (months < 0 || days < 0 || milliseconds < 0)
        {
            builder.Append('-');
            months = -months;
            days = -days;
            milliseconds = -milliseconds;
        }

        builder.Append('P');
        if (months >= 12) Append(builder, months / 12, 1).Append('Y');
        if (months % 12 != 0) Append(builder, months % 12, 1).Append('M');
        if (days != 0) Append(builder, days, 1).Append('D');
        if (milliseconds == 0) return builder.ToString();
        builder.Append('T');
        var hours = milliseconds / GesCalendar.MillisecondsPerHour;
        var minutes = milliseconds / GesCalendar.MillisecondsPerMinute % 60;
        var seconds = milliseconds / GesCalendar.MillisecondsPerSecond % 60;
        var fraction = milliseconds % GesCalendar.MillisecondsPerSecond;
        if (hours != 0) Append(builder, hours, 1).Append('H');
        if (minutes != 0) Append(builder, minutes, 1).Append('M');
        if (seconds != 0 || fraction != 0)
        {
            Append(builder, seconds, 1);
            if (fraction != 0)
            {
                builder.Append('.').Append((char)('0' + fraction / 100));
                if (fraction % 100 != 0) builder.Append((char)('0' + fraction / 10 % 10));
                if (fraction % 10 != 0) builder.Append((char)('0' + fraction % 10));
            }

            builder.Append('S');
        }

        return builder.ToString();
    }

    private static void AppendDate(StringBuilder builder, long days)
    {
        GesCalendar.CivilFromDays(days, out var year, out var month, out var day);
        Append(builder, year, 4).Append('-');
        Append(builder, month, 2).Append('-');
        Append(builder, day, 2);
    }

    private static void AppendTime(StringBuilder builder, long milliseconds)
    {
        Append(builder, milliseconds / GesCalendar.MillisecondsPerHour, 2).Append(':');
        Append(builder, milliseconds / GesCalendar.MillisecondsPerMinute % 60, 2);
        var seconds = milliseconds / GesCalendar.MillisecondsPerSecond % 60;
        var fraction = milliseconds % GesCalendar.MillisecondsPerSecond;
        if (seconds == 0 && fraction == 0) return;
        builder.Append(':');
        Append(builder, seconds, 2);
        if (fraction != 0) Append(builder.Append('.'), fraction, 3);
    }

    private static void AppendDateTime(StringBuilder builder, long milliseconds)
    {
        var days = GesCalendar.FloorDivide(milliseconds, GesCalendar.MillisecondsPerDay);
        AppendDate(builder, days);
        builder.Append('T');
        AppendTime(builder, milliseconds - days * GesCalendar.MillisecondsPerDay);
    }

    private static StringBuilder Append(StringBuilder builder, long value, int width)
    {
        var digits = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return builder.Append('0', width > digits.Length ? width - digits.Length : 0).Append(digits);
    }
}
