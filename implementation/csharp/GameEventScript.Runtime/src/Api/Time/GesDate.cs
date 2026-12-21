// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A calendar day without a zone in the proleptic Gregorian calendar, 0001-01-01 to 9999-12-31
/// (specs/Semantics/Time.md). It reads <c>2026-12-16</c>, the week date <c>2026-W51-3</c>, the ordinal date <c>2026-350</c>
/// and their basic forms, and writes <c>2026-12-16</c>.
/// </summary>
public readonly struct GesDate : IEquatable<GesDate>, IComparable<GesDate>
{
    /// <summary>
    /// Creates a date from its year, month and day.
    /// </summary>
    /// <param name="year">The year, 1 to 9999.</param>
    /// <param name="month">The month, 1 to 12.</param>
    /// <param name="day">The day of the month.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the parts name no date.</exception>
    public GesDate(int year, int month, int day)
        => DayCount = GesCalendar.Day(year, month, day) ?? throw new ArgumentOutOfRangeException(nameof(day), "The year, month and day name no date of years 0001 to 9999.");

    // The count, already checked.
    internal GesDate(long dayCount, bool _) => DayCount = dayCount;

    internal static GesDate? Checked(long dayCount) => GesCalendar.IsDay(dayCount) ? new GesDate(dayCount, true) : null;

    /// <summary>
    /// Gets the days since 1970-01-01.
    /// </summary>
    public long DayCount { get; }

    /// <summary>
    /// Compares the counts.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public bool Equals(GesDate other) => DayCount == other.DayCount;

    /// <summary>
    /// Compares with a boxed value.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal value.</returns>
    public override bool Equals(object? obj) => obj is GesDate other && Equals(other);

    /// <summary>
    /// Computes a hash code from the count.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => DayCount.GetHashCode();

    /// <summary>
    /// Orders by the count.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesDate other) => DayCount.CompareTo(other.DayCount);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>2026-12-16</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteDate(DayCount);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public static bool operator ==(GesDate left, GesDate right) => left.Equals(right);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesDate left, GesDate right) => !left.Equals(right);

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes first.</returns>
    public static bool operator <(GesDate left, GesDate right) => left.DayCount < right.DayCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes last.</returns>
    public static bool operator >(GesDate left, GesDate right) => left.DayCount > right.DayCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come last.</returns>
    public static bool operator <=(GesDate left, GesDate right) => left.DayCount <= right.DayCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come first.</returns>
    public static bool operator >=(GesDate left, GesDate right) => left.DayCount >= right.DayCount;

    /// <summary>
    /// Reads a calendar date, week date or ordinal date in the extended or basic ISO 8601 format.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The date, or <see langword="null"/> when the text is no date.</returns>
    public static GesDate? Parse(string text) => text is not null && GesTemporalText.ReadDate(text) is { } days ? new GesDate(days, true) : null;

    /// <summary>
    /// Creates a date from its days since 1970-01-01.
    /// </summary>
    /// <param name="days">The days.</param>
    /// <returns>The date.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the day lies outside years 0001 to 9999.</exception>
    public static GesDate FromDayCount(long days) => Checked(days) ?? throw new ArgumentOutOfRangeException(nameof(days));

    /// <summary>
    /// Gets the days since 0001-01-01, the number <c>System.DateOnly.DayNumber</c> uses.
    /// </summary>
    public int DayNumber => (int)(DayCount - GesCalendar.MinDay);

    /// <summary>
    /// Creates a date from its days since 0001-01-01, the number <c>System.DateOnly.DayNumber</c> uses.
    /// </summary>
    /// <param name="dayNumber">The day number, 0 to 3,652,058.</param>
    /// <returns>The date.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the number lies outside the range.</exception>
    public static GesDate FromDayNumber(int dayNumber) => Checked(dayNumber + GesCalendar.MinDay) ?? throw new ArgumentOutOfRangeException(nameof(dayNumber));

    /// <summary>
    /// Gets the year.
    /// </summary>
    public int Year => Civil(out _, out _);

    /// <summary>
    /// Gets the month, 1 to 12.
    /// </summary>
    public int Month => (int)CivilMonth();

    /// <summary>
    /// Gets the day of the month.
    /// </summary>
    public int Day => (int)CivilDay();

    /// <summary>
    /// Gets the day of the week, 1 for Monday to 7 for Sunday.
    /// </summary>
    public int Weekday => (int)GesCalendar.Weekday(DayCount);

    /// <summary>
    /// Gets the day of the year, 1 to 366.
    /// </summary>
    public int DayOfYear => (int)GesCalendar.DayOfYear(DayCount);

    /// <summary>
    /// Gets the ISO week, 1 to 53, of the ISO week-numbering year <see cref="WeekYear"/>.
    /// </summary>
    public int Week
    {
        get
        {
            GesCalendar.IsoWeek(DayCount, out _, out var week);
            return (int)week;
        }
    }

    /// <summary>
    /// Gets the ISO week-numbering year, which differs from <see cref="Year"/> in the days around the turn of the year.
    /// </summary>
    public int WeekYear
    {
        get
        {
            GesCalendar.IsoWeek(DayCount, out var weekYear, out _);
            return (int)weekYear;
        }
    }

    private int Civil(out long month, out long day)
    {
        GesCalendar.CivilFromDays(DayCount, out var year, out month, out day);
        return (int)year;
    }

    private long CivilMonth()
    {
        Civil(out var month, out _);
        return month;
    }

    private long CivilDay()
    {
        Civil(out _, out var day);
        return day;
    }

    /// <summary>
    /// Adds a Duration of months and days: months first, clamped to the end of the month, then days.
    /// </summary>
    /// <param name="duration">The Duration, without milliseconds.</param>
    /// <returns>The date, or <see langword="null"/> when the Duration has milliseconds or the result leaves the range.</returns>
    public GesDate? Add(GesDuration duration)
        => GesTemporalMath.AddToDate(DayCount, duration.Months, duration.Days, duration.Milliseconds) is { } days ? new GesDate(days, true) : null;

    /// <summary>
    /// Subtracts a Duration of months and days.
    /// </summary>
    /// <param name="duration">The Duration, without milliseconds.</param>
    /// <returns>The date, or <see langword="null"/> when the Duration has milliseconds or the result leaves the range.</returns>
    public GesDate? Subtract(GesDuration duration) => Add(duration.Negate());

    /// <summary>
    /// Gives the days from another date to this one.
    /// </summary>
    /// <param name="other">The earlier date.</param>
    /// <returns>A Duration of days only.</returns>
    public GesDuration Subtract(GesDate other) => new(0, DayCount - other.DayCount, 0, true);

    /// <summary>
    /// Joins the date with a time of day.
    /// </summary>
    /// <param name="time">The time of day.</param>
    /// <returns>The date-time.</returns>
    public GesDateTime At(GesTime time) => new(DayCount * GesCalendar.MillisecondsPerDay + time.MillisecondOfDay, true);
}
