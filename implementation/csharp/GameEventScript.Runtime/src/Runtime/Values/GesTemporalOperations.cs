// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;

namespace GameEventScript.Runtime.Values;

// The operators, parts, casts and constructors of the date and time values on GES values (specs/Semantics/Time.md). Every
// result that is no value of its type is Nothing; none of them throws.
internal static class GesTemporalOperations
{
    // The parts of a Duration or of a seconds Quantity, which counts as an exact Duration (R9).
    internal static bool ReadDuration(in GesValue value, out long months, out long days, out long milliseconds)
    {
        months = days = milliseconds = 0;
        if (value.Kind == Duration)
        {
            months = value.DurationMonths;
            days = value.DurationDays;
            milliseconds = value.IntegerValue;
            return true;
        }

        if (SecondsToMilliseconds(in value) is not { } exact) return false;
        milliseconds = exact;
        return true;
    }

    // The whole milliseconds of a seconds Quantity: exact for Int64 storage, and for binary64 when the nearest whole
    // millisecond equals it within the two ULPs of `=`; null for any other value or one beyond the Duration bound.
    internal static long? SecondsToMilliseconds(in GesValue value)
    {
        if (value.Unit != UnitSecond) return null;
        if (value.Kind == Integer)
        {
            var seconds = value.IntegerValue;
            return seconds is >= -GesCalendar.MaxDurationMilliseconds / 1000 and <= GesCalendar.MaxDurationMilliseconds / 1000 ? seconds * 1000 : null;
        }

        if (value.Kind != Float || double.IsNaN(value.FloatValue) || double.IsInfinity(value.FloatValue)) return null;
        // The nearest integer m to q·1000 must give m/1000 = q within the two ULPs of `=` (specs/Semantics/Time.md#exact-durations-and-time-quantities).
        var rounded = Math.Round(value.FloatValue * 1000);
        if (Math.Abs(rounded) > GesCalendar.MaxDurationMilliseconds) return null;
        return GesNumber.EqualsWithinUlps(rounded / 1000, value.FloatValue, GesNumber.RuntimeEqualityUlps) ? (long)rounded : null;
    }

    // `a + b` where either side is a date or time value; the caller has handled Text, List and Nothing partners.
    internal static GesValue Add(in GesValue a, in GesValue b) => Add(in a, in b, false);

    // `a - b` where either side is a date or time value.
    internal static GesValue Subtract(in GesValue a, in GesValue b)
    {
        if (a.Kind == b.Kind)
        {
            switch (a.Kind)
            {
                case Date: return GesValue.DurationOrNothing(0, a.IntegerValue - b.IntegerValue, 0);
                case GesBytecodeTypeKind.DateTime:
                    GesTemporalMath.DateTimeDifference(a.IntegerValue, b.IntegerValue, out var days, out var milliseconds);
                    return GesValue.DurationOrNothing(0, days, milliseconds);
                case Instant or Time: return GesValue.DurationOrNothing(0, 0, a.IntegerValue - b.IntegerValue);
                case YearMonth: return GesValue.DurationOrNothing(a.IntegerValue - b.IntegerValue, 0, 0);
                case YearWeek: return GesValue.DurationOrNothing(0, (a.IntegerValue - b.IntegerValue) * 7, 0);
            }
        }

        return Add(in a, in b, true);
    }

    private static GesValue Add(in GesValue a, in GesValue b, bool negate)
    {
        if (!ReadDuration(in b, out var months, out var days, out var milliseconds)) return default;
        if (negate)
        {
            months = -months;
            days = -days;
            milliseconds = -milliseconds;
        }

        switch (a.Kind)
        {
            case Date: return GesValue.TemporalOrNothing(Date, GesTemporalMath.AddToDate(a.IntegerValue, months, days, milliseconds));
            case GesBytecodeTypeKind.DateTime: return GesValue.TemporalOrNothing(GesBytecodeTypeKind.DateTime, GesTemporalMath.AddToDateTime(a.IntegerValue, months, days, milliseconds));
            case Instant: return GesValue.TemporalOrNothing(Instant, GesTemporalMath.AddToInstant(a.IntegerValue, months, days, milliseconds));
            case Time: return GesValue.TemporalOrNothing(Time, GesTemporalMath.AddToTime(a.IntegerValue, months, days, milliseconds));
            case YearWeek: return GesValue.TemporalOrNothing(YearWeek, GesTemporalMath.AddToYearWeek(a.IntegerValue, months, days, milliseconds));
            case YearMonth: return GesValue.TemporalOrNothing(YearMonth, GesTemporalMath.AddToYearMonth(a.IntegerValue, months, days, milliseconds));
        }

        // Duration ± Duration, a seconds Quantity on either side, part by part.
        if (b.Kind != Duration && a.Kind != Duration || !ReadDuration(in a, out var leftMonths, out var leftDays, out var leftMilliseconds)) return default;
        return GesValue.DurationOrNothing(leftMonths + months, leftDays + days, leftMilliseconds + milliseconds);
    }

    // `Date + Time` and `Time + Date` give a DateTime; null when the operands are not this pair.
    internal static GesValue? Join(in GesValue a, in GesValue b)
    {
        if (a.Kind == Date && b.Kind == Time) return GesValue.TemporalOrNothing(GesBytecodeTypeKind.DateTime, a.IntegerValue * GesCalendar.MillisecondsPerDay + b.IntegerValue);
        if (a.Kind == Time && b.Kind == Date) return GesValue.TemporalOrNothing(GesBytecodeTypeKind.DateTime, b.IntegerValue * GesCalendar.MillisecondsPerDay + a.IntegerValue);
        return null;
    }

    // `Duration × n` and `n × Duration` with a unitless whole number n.
    internal static GesValue Multiply(in GesValue a, in GesValue b)
    {
        ref readonly var duration = ref a.Kind == Duration ? ref a : ref b;
        ref readonly var factor = ref a.Kind == Duration ? ref b : ref a;
        if (duration.Kind != Duration || factor.Unit != UnitNone || WholeNumber(in factor) is not { } n) return default;
        return GesTemporalMath.Multiply(duration.DurationMonths, duration.DurationDays, duration.IntegerValue, n, out var months, out var days, out var milliseconds)
            ? GesValue.DurationValue(months, days, milliseconds)
            : default;
    }

    private static long? WholeNumber(in GesValue value)
    {
        if (value.Kind == Integer) return value.IntegerValue;
        if (value.Kind != Float || double.IsNaN(value.FloatValue) || Math.Floor(value.FloatValue) != value.FloatValue || Math.Abs(value.FloatValue) > 9007199254740992d) return null;
        return (long)value.FloatValue;
    }

    // `-d` of a Duration.
    internal static GesValue Negate(in GesValue value)
        => value.Kind == Duration ? GesValue.DurationValue(-value.DurationMonths, -value.DurationDays, -value.IntegerValue) : default;

    // `abs d` of a Duration.
    internal static GesValue Abs(in GesValue value)
    {
        if (value.Kind != Duration) return default;
        return value.IntegerValue < 0 || value.DurationMonths < 0 || value.DurationDays < 0 ? Negate(in value) : value;
    }

    // R11: the order of two values of one date or time type; null when they do not compare.
    internal static int? Compare(in GesValue a, in GesValue b)
    {
        if (a.Kind != b.Kind || !a.IsTemporalValue) return null;
        if (a.Kind != Duration) return a.IntegerValue.CompareTo(b.IntegerValue);
        return GesTemporalMath.CompareDurations(a.DurationMonths, a.DurationDays, a.IntegerValue, b.DurationMonths, b.DurationDays, b.IntegerValue);
    }

    // R12: the total order of sorting among date and time values: by kind, then by count, Durations by their parts.
    internal static int SortCompare(in GesValue a, in GesValue b)
    {
        if (a.Kind != b.Kind) return ((byte)a.Kind).CompareTo((byte)b.Kind);
        if (a.Kind != Duration) return a.IntegerValue.CompareTo(b.IntegerValue);
        return GesTemporalMath.SortDurations(a.DurationMonths, a.DurationDays, a.IntegerValue, b.DurationMonths, b.DurationDays, b.IntegerValue);
    }

    // R5: a named part of a date or time value; Nothing for an unknown name.
    internal static GesValue Member(in GesValue value, string name)
    {
        if (name == "iso") return GesValue.GesText(value.TemporalIso);
        switch (value.Kind)
        {
            case Instant:
                return name == "epochMilliseconds" ? GesValue.GesInteger(value.IntegerValue) : default;
            case GesBytecodeTypeKind.DateTime:
            {
                var days = GesCalendar.FloorDivide(value.IntegerValue, GesCalendar.MillisecondsPerDay);
                var time = value.IntegerValue - days * GesCalendar.MillisecondsPerDay;
                if (name == "date") return GesValue.Temporal(Date, days);
                if (name == "time") return GesValue.Temporal(Time, time);
                return DatePart(days, name) is { } datePart ? GesValue.GesInteger(datePart) : TimePart(time, name) is { } timePart ? GesValue.GesInteger(timePart) : default;
            }
            case Date:
                return DatePart(value.IntegerValue, name) is { } part ? GesValue.GesInteger(part) : default;
            case Time:
                return TimePart(value.IntegerValue, name) is { } timeOfDay ? GesValue.GesInteger(timeOfDay) : default;
            case YearWeek:
            {
                var monday = GesCalendar.MondayOfWeek(value.IntegerValue);
                GesCalendar.IsoWeek(monday, out var weekYear, out var week);
                return name switch
                {
                    "weekYear" => GesValue.GesInteger(weekYear),
                    "week" => GesValue.GesInteger(week),
                    "start" => GesValue.Temporal(Date, monday),
                    "end" => GesValue.Temporal(Date, monday + 6),
                    _ => default
                };
            }
            case YearMonth:
            {
                GesCalendar.YearMonthOf(value.IntegerValue, out var year, out var month);
                var length = GesCalendar.DaysInMonth(year, month);
                return name switch
                {
                    "year" => GesValue.GesInteger(year),
                    "month" => GesValue.GesInteger(month),
                    "days" => GesValue.GesInteger(length),
                    "start" => GesValue.Temporal(Date, GesCalendar.DaysFromCivil(year, month, 1)),
                    "end" => GesValue.Temporal(Date, GesCalendar.DaysFromCivil(year, month, length)),
                    _ => default
                };
            }
            case Duration:
                return name switch
                {
                    "months" => GesValue.GesInteger(value.DurationMonths),
                    "days" => GesValue.GesInteger(value.DurationDays),
                    "milliseconds" => GesValue.GesInteger(value.IntegerValue),
                    _ => default
                };
            default:
                return default;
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

    // R8: `value as :T` for a date or time kind T.
    internal static GesValue Cast(in GesValue value, GesBytecodeTypeKind kind)
    {
        if (value.Kind == kind) return value;
        if (value.Kind == Text) return FromText(kind, value.TextValue);
        switch (kind)
        {
            case Date when value.Kind == GesBytecodeTypeKind.DateTime:
                return GesValue.Temporal(Date, GesCalendar.FloorDivide(value.IntegerValue, GesCalendar.MillisecondsPerDay));
            case Time when value.Kind == GesBytecodeTypeKind.DateTime:
                return GesValue.Temporal(Time, GesCalendar.FloorModulo(value.IntegerValue, GesCalendar.MillisecondsPerDay));
            case YearWeek when value.Kind == Date:
                return GesValue.Temporal(YearWeek, GesCalendar.WeekOfDay(value.IntegerValue));
            case YearMonth when value.Kind == Date:
                return GesValue.Temporal(YearMonth, GesCalendar.MonthOfDay(value.IntegerValue));
            case Duration when SecondsToMilliseconds(in value) is { } milliseconds:
                return GesValue.DurationValue(0, 0, milliseconds);
            default:
                return default;
        }
    }

    // A value of a date or time kind from its ISO 8601 text, else Nothing.
    internal static GesValue FromText(GesBytecodeTypeKind kind, string text)
    {
        switch (kind)
        {
            case Instant: return GesValue.TemporalOrNothing(Instant, GesTemporalText.ReadInstant(text));
            case GesBytecodeTypeKind.DateTime: return GesValue.TemporalOrNothing(GesBytecodeTypeKind.DateTime, GesTemporalText.ReadDateTime(text));
            case Date: return GesValue.TemporalOrNothing(Date, GesTemporalText.ReadDate(text));
            case Time: return GesValue.TemporalOrNothing(Time, GesTemporalText.ReadTime(text));
            case YearWeek: return GesValue.TemporalOrNothing(YearWeek, GesTemporalText.ReadYearWeek(text));
            case YearMonth: return GesValue.TemporalOrNothing(YearMonth, GesTemporalText.ReadYearMonth(text));
            case Duration:
                return GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds) ? GesValue.DurationOrNothing(months, days, milliseconds) : default;
            default: return default;
        }
    }

    // `:Quantity(s)` of an exact Duration: whole seconds as Int64, else binary64; a calendar Duration gives Nothing.
    internal static GesValue ToSeconds(in GesValue value)
    {
        if (value.Kind != Duration || value.DurationMonths != 0 || value.DurationDays != 0) return default;
        return value.IntegerValue % 1000 == 0 ? GesValue.GesInteger(value.IntegerValue / 1000, UnitSecond) : GesValue.GesFloat(value.IntegerValue / 1000d, UnitSecond);
    }

    // R6: the minutes of an offset: ISO Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours.
    internal static long? Offset(in GesValue value)
    {
        long milliseconds;
        if (value.Kind == Text) return GesTemporalText.ReadOffset(value.TextValue);
        if (value.Kind == Duration)
        {
            if (value.DurationMonths != 0 || value.DurationDays != 0) return null;
            milliseconds = value.IntegerValue;
        }
        else if (SecondsToMilliseconds(in value) is { } seconds) milliseconds = seconds;
        else return null;
        if (milliseconds % GesCalendar.MillisecondsPerMinute != 0 || Math.Abs(milliseconds) >= GesCalendar.MillisecondsPerDay) return null;
        return milliseconds / GesCalendar.MillisecondsPerMinute;
    }

    // A unitless whole number within [minimum, maximum], else null.
    private static long? Part(in GesValue value, long minimum, long maximum)
        => value.Unit == UnitNone && WholeNumber(in value) is { } number && number >= minimum && number <= maximum ? number : null;

    // The constructors of specs/Semantics/Time.md#constructors: `values` holds the arguments at the parameter positions of
    // GesLiteralForms, `present` which positions are given. A single unlabeled argument is the cast.
    internal static GesValue Construct(GesBytecodeTypeKind kind, GesValue[] values, bool[] present)
    {
        var count = 0;
        for (var i = 0; i < present.Length; i++)
            if (present[i])
                count++;
        if (count == 1 && present[0]) return Cast(in values[0], kind);
        switch (kind)
        {
            case Date:
                if (present[3]) return LocalPart(in values[0], in values[3], Date);
                return Part(in values[0], 1, 9999) is { } year && Part(in values[1], 1, 12) is { } month && Part(in values[2], 1, 31) is { } day
                    ? GesValue.TemporalOrNothing(Date, GesCalendar.Day(year, month, day))
                    : default;
            case Time:
                if (present[4]) return LocalPart(in values[0], in values[4], Time);
                return TimeOfDay(values, present, 0) is { } time ? GesValue.Temporal(Time, time) : default;
            case GesBytecodeTypeKind.DateTime:
                if (present[7]) return LocalPart(in values[0], in values[7], GesBytecodeTypeKind.DateTime);
                if (count == 2 && present[0] && present[1] && !present[2])
                    return values[0].Kind == Date && values[1].Kind == Time ? Join(in values[0], in values[1]) ?? default : default;
                return Part(in values[0], 1, 9999) is { } dateYear && Part(in values[1], 1, 12) is { } dateMonth && Part(in values[2], 1, 31) is { } dateDay &&
                       GesCalendar.Day(dateYear, dateMonth, dateDay) is { } days && TimeOfDay(values, present, 3) is { } timeOfDay
                    ? GesValue.TemporalOrNothing(GesBytecodeTypeKind.DateTime, days * GesCalendar.MillisecondsPerDay + timeOfDay)
                    : default;
            case Instant:
                if (present[3]) return Part(in values[3], GesCalendar.MinMillisecond, GesCalendar.MaxMillisecond) is { } epoch ? GesValue.Temporal(Instant, epoch) : default;
                if (Offset(in values[2]) is not { } minutes) return default;
                GesValue local;
                if (present[1])
                {
                    if (Join(in values[0], in values[1]) is not { } joined || values[0].Kind != Date) return default;
                    local = joined;
                }
                else local = values[0];
                if (local.Kind != GesBytecodeTypeKind.DateTime) return default;
                return GesValue.TemporalOrNothing(Instant, local.IntegerValue - minutes * GesCalendar.MillisecondsPerMinute);
            case YearWeek:
                return Part(in values[0], 1, 9999) is { } weekYear && Part(in values[1], 1, 53) is { } week ? GesValue.TemporalOrNothing(YearWeek, GesCalendar.Week(weekYear, week)) : default;
            case YearMonth:
                return Part(in values[0], 1, 9999) is { } monthYear && Part(in values[1], 1, 12) is { } monthOfYear ? GesValue.TemporalOrNothing(YearMonth, GesCalendar.Month(monthYear, monthOfYear)) : default;
            case Duration:
            {
                // years, months, weeks, days, hours, minutes, seconds, milliseconds; each part a whole number of one sign.
                long totalMonths = 0, totalDays = 0, totalMilliseconds = 0;
                long[] factors = [12, 1, 7, 1, GesCalendar.MillisecondsPerHour, GesCalendar.MillisecondsPerMinute, GesCalendar.MillisecondsPerSecond, 1];
                for (var i = 0; i < 8; i++)
                {
                    if (!present[i + 1]) continue;
                    if (Part(in values[i + 1], -GesCalendar.MaxDurationMilliseconds, GesCalendar.MaxDurationMilliseconds) is not { } part) return default;
                    var limit = i < 2 ? GesCalendar.MaxDurationMonths : i < 4 ? GesCalendar.MaxDurationDays : GesCalendar.MaxDurationMilliseconds;
                    if (Math.Abs(part) > limit / factors[i]) return default;
                    if (i < 2) totalMonths += part * factors[i];
                    else if (i < 4) totalDays += part * factors[i];
                    else totalMilliseconds += part * factors[i];
                    if (Math.Abs(totalMonths) > limit && i < 2 || Math.Abs(totalDays) > limit && i is >= 2 and < 4 || Math.Abs(totalMilliseconds) > limit && i >= 4) return default;
                }

                return GesValue.DurationOrNothing(totalMonths, totalDays, totalMilliseconds);
            }
            default:
                return default;
        }
    }

    // The milliseconds of a time of day from hour and minute at `start` and optional second and millisecond after them.
    private static long? TimeOfDay(GesValue[] values, bool[] present, int start)
    {
        if (Part(in values[start], 0, 23) is not { } hour || Part(in values[start + 1], 0, 59) is not { } minute) return null;
        var second = present[start + 2] ? Part(in values[start + 2], 0, 59) : 0;
        var millisecond = present[start + 3] ? Part(in values[start + 3], 0, 999) : 0;
        if (second is null || millisecond is null) return null;
        return hour * GesCalendar.MillisecondsPerHour + minute * GesCalendar.MillisecondsPerMinute + second * GesCalendar.MillisecondsPerSecond + millisecond;
    }

    // R7: `:DateTime(at, offset:)`, `:Date(at, offset:)` and `:Time(at, offset:)` of an Instant.
    private static GesValue LocalPart(in GesValue at, in GesValue offset, GesBytecodeTypeKind kind)
    {
        if (at.Kind != Instant || Offset(in offset) is not { } minutes) return default;
        var local = at.IntegerValue + minutes * GesCalendar.MillisecondsPerMinute;
        if (!GesCalendar.IsMillisecond(local)) return default;
        return kind switch
        {
            Date => GesValue.Temporal(Date, GesCalendar.FloorDivide(local, GesCalendar.MillisecondsPerDay)),
            Time => GesValue.Temporal(Time, GesCalendar.FloorModulo(local, GesCalendar.MillisecondsPerDay)),
            _ => GesValue.Temporal(GesBytecodeTypeKind.DateTime, local)
        };
    }
}
