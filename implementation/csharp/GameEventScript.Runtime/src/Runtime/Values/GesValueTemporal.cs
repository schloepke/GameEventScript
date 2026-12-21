// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;
using static GameEventScript.Runtime.Values.GesValue.GesValueFlags;

namespace GameEventScript.Runtime.Values;

// The months and days of a Duration that has them; a Duration of milliseconds only keeps no object.
internal sealed class GesDurationParts(long months, long days)
{
    internal readonly long Months = months;
    internal readonly long Days = days;
}

/// <remarks>The date and time values (specs/Semantics/Time.md) keep their count in the numeric word: milliseconds of an
/// Instant or DateTime, days of a Date, milliseconds of a Time, weeks of a YearWeek, months of a YearMonth and the
/// milliseconds of a Duration, whose months and days stand in a shared object when either is not zero.</remarks>
public partial struct GesValue
{
    /// <summary>
    /// Creates an Instant value.
    /// </summary>
    /// <param name="instant">The instant.</param>
    /// <returns>The Instant value.</returns>
    public static GesValue GesInstant(GameEventScript.Api.GesInstant instant) => Temporal(Instant, instant.EpochMilliseconds);

    /// <summary>
    /// Creates a DateTime value.
    /// </summary>
    /// <param name="dateTime">The date-time.</param>
    /// <returns>The DateTime value.</returns>
    public static GesValue GesDateTime(GameEventScript.Api.GesDateTime dateTime) => Temporal(DateTime, dateTime.MillisecondCount);

    /// <summary>
    /// Creates a Date value.
    /// </summary>
    /// <param name="date">The date.</param>
    /// <returns>The Date value.</returns>
    public static GesValue GesDate(GameEventScript.Api.GesDate date) => Temporal(Date, date.DayCount);

    /// <summary>
    /// Creates a Time value.
    /// </summary>
    /// <param name="time">The time of day.</param>
    /// <returns>The Time value.</returns>
    public static GesValue GesTime(GameEventScript.Api.GesTime time) => Temporal(Time, time.MillisecondOfDay);

    /// <summary>
    /// Creates a YearWeek value.
    /// </summary>
    /// <param name="yearWeek">The week.</param>
    /// <returns>The YearWeek value.</returns>
    public static GesValue GesYearWeek(GameEventScript.Api.GesYearWeek yearWeek) => Temporal(YearWeek, yearWeek.WeekCount);

    /// <summary>
    /// Creates a YearMonth value.
    /// </summary>
    /// <param name="yearMonth">The month.</param>
    /// <returns>The YearMonth value.</returns>
    public static GesValue GesYearMonth(GameEventScript.Api.GesYearMonth yearMonth) => Temporal(YearMonth, yearMonth.MonthCount);

    /// <summary>
    /// Creates a Duration value.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The Duration value.</returns>
    public static GesValue GesDuration(GameEventScript.Api.GesDuration duration) => DurationValue(duration.Months, duration.Days, duration.Milliseconds);

    /// <summary>
    /// Gets the instant of an Instant value.
    /// </summary>
    /// <returns>The instant, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesInstant? AsInstant() => Kind == Instant ? new GameEventScript.Api.GesInstant(IntegerValue, true) : null;

    /// <summary>
    /// Gets the date-time of a DateTime value.
    /// </summary>
    /// <returns>The date-time, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesDateTime? AsDateTime() => Kind == DateTime ? new GameEventScript.Api.GesDateTime(IntegerValue, true) : null;

    /// <summary>
    /// Gets the date of a Date value.
    /// </summary>
    /// <returns>The date, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesDate? AsDate() => Kind == Date ? new GameEventScript.Api.GesDate(IntegerValue, true) : null;

    /// <summary>
    /// Gets the time of day of a Time value.
    /// </summary>
    /// <returns>The time of day, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesTime? AsTime() => Kind == Time ? new GameEventScript.Api.GesTime(IntegerValue, true) : null;

    /// <summary>
    /// Gets the week of a YearWeek value.
    /// </summary>
    /// <returns>The week, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesYearWeek? AsYearWeek() => Kind == YearWeek ? new GameEventScript.Api.GesYearWeek(IntegerValue, true) : null;

    /// <summary>
    /// Gets the month of a YearMonth value.
    /// </summary>
    /// <returns>The month, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesYearMonth? AsYearMonth() => Kind == YearMonth ? new GameEventScript.Api.GesYearMonth(IntegerValue, true) : null;

    /// <summary>
    /// Gets the Duration of a Duration value.
    /// </summary>
    /// <returns>The Duration, or <see langword="null"/> for every other kind.</returns>
    public readonly GameEventScript.Api.GesDuration? AsDuration() => Kind == Duration ? new GameEventScript.Api.GesDuration(DurationMonths, DurationDays, IntegerValue, true) : null;

    internal static bool IsTemporal(GesBytecodeTypeKind kind) => kind is >= Instant and <= Duration;

    internal readonly bool IsTemporalValue => Kind is >= Instant and <= Duration;

    internal readonly long DurationMonths => ObjectValue is GesDurationParts parts ? parts.Months : 0;

    internal readonly long DurationDays => ObjectValue is GesDurationParts parts ? parts.Days : 0;

    // A date or time value of a checked count.
    internal static GesValue Temporal(GesBytecodeTypeKind kind, long count)
    {
        var value = new GesValue();
        value.SetTemporal(kind, count);
        return value;
    }

    // A Duration of checked parts.
    internal static GesValue DurationValue(long months, long days, long milliseconds)
    {
        var value = new GesValue();
        value.SetDuration(months, days, milliseconds);
        return value;
    }

    // A date or time value of a count that may lie outside its range, else Nothing.
    internal static GesValue TemporalOrNothing(GesBytecodeTypeKind kind, long? count) => count is { } value && IsInRange(kind, value) ? Temporal(kind, value) : default;

    // A Duration of parts that may break the bounds or the sign rule, else Nothing.
    internal static GesValue DurationOrNothing(long months, long days, long milliseconds)
        => GesTemporalMath.IsDuration(months, days, milliseconds) ? DurationValue(months, days, milliseconds) : default;

    internal static bool IsInRange(GesBytecodeTypeKind kind, long count) => kind switch
    {
        Instant or DateTime => GesCalendar.IsMillisecond(count),
        Date => GesCalendar.IsDay(count),
        Time => GesCalendar.IsTimeOfDay(count),
        YearWeek => GesCalendar.IsWeek(count),
        YearMonth => GesCalendar.IsMonth(count),
        _ => false
    };

    internal void SetTemporal(GesBytecodeTypeKind kind, long count)
    {
        Kind = kind;
        Flags = HasValueFlag;
        Unit = UnitNone;
        IntegerValue = count;
        ObjectValue = null;
    }

    internal void SetDuration(long months, long days, long milliseconds)
    {
        Kind = Duration;
        Unit = UnitNone;
        IntegerValue = milliseconds;
        if (months == 0 && days == 0)
        {
            Flags = HasValueFlag;
            ObjectValue = null;
        }
        else
        {
            Flags = HasValueFlag | StorageObjectFlag;
            ObjectValue = new GesDurationParts(months, days);
        }
    }

    // The bare ISO 8601 text of a date or time value, its `iso` part.
    internal readonly string TemporalIso => Kind switch
    {
        Instant => GesTemporalText.WriteInstant(IntegerValue),
        DateTime => GesTemporalText.WriteDateTime(IntegerValue),
        Date => GesTemporalText.WriteDate(IntegerValue),
        Time => GesTemporalText.WriteTime(IntegerValue),
        YearWeek => GesTemporalText.WriteYearWeek(IntegerValue),
        YearMonth => GesTemporalText.WriteYearMonth(IntegerValue),
        _ => GesTemporalText.WriteDuration(DurationMonths, DurationDays, IntegerValue)
    };

    // The source type name of a date or time kind, such as `Date`.
    internal static string TemporalTypeName(GesBytecodeTypeKind kind) => kind switch
    {
        Instant => "Instant",
        DateTime => "DateTime",
        Date => "Date",
        Time => "Time",
        YearWeek => "YearWeek",
        YearMonth => "YearMonth",
        _ => "Duration"
    };

    // The constructor text, such as `:Date("2026-12-16")`.
    private readonly string TemporalText => ":" + TemporalTypeName(Kind) + "(\"" + TemporalIso + "\")";

    private readonly bool TemporalEquals(in GesValue other)
        => IntegerValue == other.IntegerValue && (Kind != Duration || DurationMonths == other.DurationMonths && DurationDays == other.DurationDays);
}
