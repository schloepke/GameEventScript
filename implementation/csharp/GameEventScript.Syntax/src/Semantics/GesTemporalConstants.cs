// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime;
using static GameEventScript.Syntax.GesConstantKind;

namespace GameEventScript.Syntax;

// The constructors and casts of date and time values whose arguments are constants (specs/Semantics/Time.md). They give what the runtime
// gives, which the tests of both ports compare.
internal static class GesTemporalConstants
{
    // The kind of a date or time form name such as `dateTime`.
    internal static GesConstantKind? KindOf(string type) => type switch
    {
        "instant" => Instant,
        "dateTime" => GesConstantKind.DateTime,
        "date" => Date,
        "time" => Time,
        "yearWeek" => YearWeek,
        "yearMonth" => YearMonth,
        "duration" => Duration,
        _ => null
    };

    // The value of a date or time constructor or cast whose arguments are all constants; null when one is not.
    internal static GesConstant? Evaluate(GesExpressionNode expression)
    {
        switch (expression)
        {
            case GesTypeCastExpressionNode cast when KindOf(cast.TypeName) is { } kind:
                return Operand(cast.Value) is { } source ? Cast(source, kind) : null;
            case GesTypeConstructorExpressionNode constructor when KindOf(constructor.TypeName) is { } kind:
            {
                var labels = new string[constructor.Arguments.Count];
                var values = new GesConstant[labels.Length];
                for (var i = 0; i < labels.Length; i++)
                {
                    labels[i] = constructor.Arguments[i].Name;
                    if (Operand(constructor.Arguments[i].Expression) is not { } value) return null;
                    values[i] = value;
                }

                return GesLiteralForms.Positions(constructor.TypeName, labels) is { } positions ? Construct(kind, positions, values) : GesConstant.Nothing;
            }
            default:
                return null;
        }
    }

    private static GesConstant? Operand(GesExpressionNode expression) => GesConstantFolding.Evaluate(expression) ?? Evaluate(expression);

    // `value as :T` for a date or time kind T.
    internal static GesConstant Cast(GesConstant value, GesConstantKind kind)
    {
        if (value.Kind == kind) return value;
        if (value.Kind == Text) return FromText(kind, value.Text);
        return (kind, value.Kind) switch
        {
            (Date, GesConstantKind.DateTime) => GesConstant.OfTemporal(Date, GesCalendar.FloorDivide(value.Integer, GesCalendar.MillisecondsPerDay)),
            (Time, GesConstantKind.DateTime) => GesConstant.OfTemporal(Time, GesCalendar.FloorModulo(value.Integer, GesCalendar.MillisecondsPerDay)),
            (YearWeek, Date) => GesConstant.OfTemporal(YearWeek, GesCalendar.WeekOfDay(value.Integer)),
            (YearMonth, Date) => GesConstant.OfTemporal(YearMonth, GesCalendar.MonthOfDay(value.Integer)),
            (Duration, _) when Milliseconds(value) is { } milliseconds => GesConstant.OfDuration(0, 0, milliseconds),
            _ => GesConstant.Nothing
        };
    }

    private static GesConstant FromText(GesConstantKind kind, string text) => kind switch
    {
        Instant => GesConstant.OfTemporal(kind, GesTemporalText.ReadInstant(text)),
        GesConstantKind.DateTime => GesConstant.OfTemporal(kind, GesTemporalText.ReadDateTime(text)),
        Date => GesConstant.OfTemporal(kind, GesTemporalText.ReadDate(text)),
        Time => GesConstant.OfTemporal(kind, GesTemporalText.ReadTime(text)),
        YearWeek => GesConstant.OfTemporal(kind, GesTemporalText.ReadYearWeek(text)),
        YearMonth => GesConstant.OfTemporal(kind, GesTemporalText.ReadYearMonth(text)),
        _ => GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds) ? GesConstant.OfDuration(months, days, milliseconds) : GesConstant.Nothing
    };

    // The whole milliseconds of a seconds Quantity (specs/Semantics/Time.md#exact-durations-and-time-quantities), or null.
    private static long? Milliseconds(GesConstant value)
    {
        if (value.Unit != GesQuantityUnit.UnitSecond) return null;
        if (value.Kind == Integer) return value.Integer is >= -GesCalendar.MaxDurationMilliseconds / 1000 and <= GesCalendar.MaxDurationMilliseconds / 1000 ? value.Integer * 1000 : null;
        if (value.Kind != Float || double.IsInfinity(value.Number)) return null;
        // The nearest integer m to q·1000 must give m/1000 = q within the two ULPs of `=`.
        var rounded = Math.Round(value.Number * 1000);
        if (Math.Abs(rounded) > GesCalendar.MaxDurationMilliseconds) return null;
        return GesNumber.EqualsWithinUlps(rounded / 1000, value.Number, GesNumber.RuntimeEqualityUlps) ? (long)rounded : null;
    }

    // The minutes of an offset: ISO Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours; null for any other value.
    internal static long? Offset(GesConstant value)
    {
        if (value.Kind == Text) return GesTemporalText.ReadOffset(value.Text);
        var milliseconds = value.Kind != Duration ? Milliseconds(value) : value.Calendar == (0, 0) ? value.Integer : null;
        return milliseconds is > -GesCalendar.MillisecondsPerDay and < GesCalendar.MillisecondsPerDay && milliseconds % GesCalendar.MillisecondsPerMinute == 0 ? milliseconds / GesCalendar.MillisecondsPerMinute : null;
    }

    // A unitless whole number within [minimum, maximum], else null. A whole number outside the exact integers is in no range.
    private static long? Part(GesConstant value, long minimum, long maximum)
        => value.Kind == Integer && value.Unit == GesQuantityUnit.UnitNone && value.Integer >= minimum && value.Integer <= maximum ? value.Integer : null;

    // `positions` are those of GesLiteralForms; a single unlabeled argument is the cast.
    private static GesConstant Construct(GesConstantKind kind, int[] positions, GesConstant[] arguments)
    {
        if (positions.Length == 1 && positions[0] == 0) return Cast(arguments[0], kind);
        var values = new GesConstant?[9];
        for (var i = 0; i < arguments.Length; i++) values[positions[i]] = arguments[i];
        switch (kind)
        {
            case Date:
                return values[3] is { } dateOffset ? LocalPart(Date, values[0], dateOffset) : GesConstant.OfTemporal(Date, DayOf(values));
            case Time:
                return values[4] is { } timeOffset ? LocalPart(Time, values[0], timeOffset) : GesConstant.OfTemporal(Time, TimeOfDay(values, 0));
            case GesConstantKind.DateTime:
                if (values[7] is { } offset) return LocalPart(GesConstantKind.DateTime, values[0], offset);
                if (arguments.Length == 2 && values[1] is { } time && values[0] is { } date) return Join(date, time);
                return GesConstant.OfTemporal(GesConstantKind.DateTime, DayOf(values) * GesCalendar.MillisecondsPerDay + TimeOfDay(values, 3));
            case Instant:
            {
                if (values[3] is { } epoch) return GesConstant.OfTemporal(Instant, Part(epoch, GesCalendar.MinMillisecond, GesCalendar.MaxMillisecond));
                var local = values[1] is { } timeOfDay ? Join(values[0].GetValueOrDefault(), timeOfDay) : values[0].GetValueOrDefault();
                if (local.Kind != GesConstantKind.DateTime || Offset(values[2].GetValueOrDefault()) is not { } minutes) return GesConstant.Nothing;
                var instant = local.Integer - minutes * GesCalendar.MillisecondsPerMinute;
                return GesCalendar.IsMillisecond(instant) ? GesConstant.OfTemporal(Instant, instant) : GesConstant.Nothing;
            }
            case YearWeek:
                return Part(values[0].GetValueOrDefault(), 1, 9999) is { } weekYear && Part(values[1].GetValueOrDefault(), 1, 53) is { } week ? GesConstant.OfTemporal(YearWeek, GesCalendar.Week(weekYear, week)) : GesConstant.Nothing;
            case YearMonth:
                return Part(values[0].GetValueOrDefault(), 1, 9999) is { } year && Part(values[1].GetValueOrDefault(), 1, 12) is { } month ? GesConstant.OfTemporal(YearMonth, GesCalendar.Month(year, month)) : GesConstant.Nothing;
            default:
                return DurationOf(values);
        }
    }

    // Years, months, weeks, days, hours, minutes, seconds and milliseconds, each a whole number, all of one sign.
    private static GesConstant DurationOf(GesConstant?[] values)
    {
        long months = 0, days = 0, milliseconds = 0;
        long[] factors = [12, 1, 7, 1, GesCalendar.MillisecondsPerHour, GesCalendar.MillisecondsPerMinute, GesCalendar.MillisecondsPerSecond, 1];
        for (var i = 0; i < factors.Length; i++)
        {
            if (values[i + 1] is not { } value) continue;
            var limit = i < 2 ? GesCalendar.MaxDurationMonths : i < 4 ? GesCalendar.MaxDurationDays : GesCalendar.MaxDurationMilliseconds;
            if (Part(value, -limit / factors[i], limit / factors[i]) is not { } part) return GesConstant.Nothing;
            ref var total = ref (i < 2 ? ref months : ref (i < 4 ? ref days : ref milliseconds));
            total += part * factors[i];
            if (Math.Abs(total) > limit) return GesConstant.Nothing;
        }

        return Math.Min(months, Math.Min(days, milliseconds)) < 0 && Math.Max(months, Math.Max(days, milliseconds)) > 0 ? GesConstant.Nothing : GesConstant.OfDuration(months, days, milliseconds);
    }

    private static GesConstant Join(GesConstant date, GesConstant time)
        => date.Kind == Date && time.Kind == Time ? GesConstant.OfTemporal(GesConstantKind.DateTime, date.Integer * GesCalendar.MillisecondsPerDay + time.Integer) : GesConstant.Nothing;

    private static long? DayOf(GesConstant?[] values)
        => Part(values[0].GetValueOrDefault(), 1, 9999) is { } year && Part(values[1].GetValueOrDefault(), 1, 12) is { } month && Part(values[2].GetValueOrDefault(), 1, 31) is { } day ? GesCalendar.Day(year, month, day) : null;

    // The milliseconds of a time of day from hour and minute at `start` and optional second and millisecond behind them.
    private static long? TimeOfDay(GesConstant?[] values, int start)
        => Part(values[start].GetValueOrDefault(), 0, 23) * GesCalendar.MillisecondsPerHour + Part(values[start + 1].GetValueOrDefault(), 0, 59) * GesCalendar.MillisecondsPerMinute +
           (values[start + 2] is { } second ? Part(second, 0, 59) * GesCalendar.MillisecondsPerSecond : 0) + (values[start + 3] is { } millisecond ? Part(millisecond, 0, 999) : 0);

    // `:DateTime(at, offset:)`, `:Date(at, offset:)` and `:Time(at, offset:)` of an Instant.
    private static GesConstant LocalPart(GesConstantKind kind, GesConstant? at, GesConstant offset)
    {
        if (at is not { Kind: Instant } instant || Offset(offset) is not { } minutes) return GesConstant.Nothing;
        var local = instant.Integer + minutes * GesCalendar.MillisecondsPerMinute;
        return !GesCalendar.IsMillisecond(local) ? GesConstant.Nothing : kind == GesConstantKind.DateTime ? GesConstant.OfTemporal(kind, local) : Cast(GesConstant.OfTemporal(GesConstantKind.DateTime, local), kind);
    }
}
