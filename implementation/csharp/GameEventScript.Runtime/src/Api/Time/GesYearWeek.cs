// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// An ISO week of an ISO week-numbering year, 0001-W01 to 9999-W52 (specs/Semantics/Time.md). It reads <c>2026-W21</c> and
/// <c>2026W21</c> and writes <c>2026-W21</c>.
/// </summary>
public readonly struct GesYearWeek : IEquatable<GesYearWeek>, IComparable<GesYearWeek>
{
    /// <summary>
    /// Creates a week from its week-numbering year and week.
    /// </summary>
    /// <param name="weekYear">The ISO week-numbering year, 1 to 9999.</param>
    /// <param name="week">The week, 1 to 52 or 53 in a year that has it.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the week does not exist.</exception>
    public GesYearWeek(int weekYear, int week)
        => WeekCount = GesCalendar.Week(weekYear, week) ?? throw new ArgumentOutOfRangeException(nameof(week), "The week does not exist in years 0001 to 9999.");

    // The count, already checked.
    internal GesYearWeek(long weekCount, bool _) => WeekCount = weekCount;

    internal static GesYearWeek? Checked(long weekCount) => GesCalendar.IsWeek(weekCount) ? new GesYearWeek(weekCount, true) : null;

    /// <summary>
    /// Gets the weeks since the week of 1970-01-01, which starts on Monday 1969-12-29.
    /// </summary>
    public long WeekCount { get; }

    /// <summary>
    /// Compares the counts.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public bool Equals(GesYearWeek other) => WeekCount == other.WeekCount;

    /// <summary>
    /// Compares with a boxed value.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal value.</returns>
    public override bool Equals(object? obj) => obj is GesYearWeek other && Equals(other);

    /// <summary>
    /// Computes a hash code from the count.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => WeekCount.GetHashCode();

    /// <summary>
    /// Orders by the count.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesYearWeek other) => WeekCount.CompareTo(other.WeekCount);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>2026-W21</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteYearWeek(WeekCount);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public static bool operator ==(GesYearWeek left, GesYearWeek right) => left.Equals(right);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesYearWeek left, GesYearWeek right) => !left.Equals(right);

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes first.</returns>
    public static bool operator <(GesYearWeek left, GesYearWeek right) => left.WeekCount < right.WeekCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes last.</returns>
    public static bool operator >(GesYearWeek left, GesYearWeek right) => left.WeekCount > right.WeekCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come last.</returns>
    public static bool operator <=(GesYearWeek left, GesYearWeek right) => left.WeekCount <= right.WeekCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come first.</returns>
    public static bool operator >=(GesYearWeek left, GesYearWeek right) => left.WeekCount >= right.WeekCount;

    /// <summary>
    /// Reads <c>YYYY-Www</c> or <c>YYYYWww</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The week, or <see langword="null"/> when the text is none or the week does not exist.</returns>
    public static GesYearWeek? Parse(string text) => text is not null && GesTemporalText.ReadYearWeek(text) is { } value ? new GesYearWeek(value, true) : null;

    /// <summary>
    /// Creates an ISO week from its weeks since the week of 1970-01-01, 1970-W01.
    /// </summary>
    /// <param name="weeks">The weeks.</param>
    /// <returns>The week.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the week lies outside years 0001 to 9999.</exception>
    public static GesYearWeek FromWeekCount(long weeks) => Checked(weeks) ?? throw new ArgumentOutOfRangeException(nameof(weeks));

    /// <summary>
    /// Gives the week that holds a date.
    /// </summary>
    /// <param name="date">The date.</param>
    /// <returns>The week.</returns>
    public static GesYearWeek Of(GesDate date) => new(GesCalendar.WeekOfDay(date.DayCount), true);

    /// <summary>
    /// Gets the Monday that starts the week.
    /// </summary>
    public GesDate Start => new(GesCalendar.MondayOfWeek(WeekCount), true);

    /// <summary>
    /// Gets the Sunday that ends the week.
    /// </summary>
    public GesDate End => new(GesCalendar.MondayOfWeek(WeekCount) + 6, true);

    /// <summary>
    /// Gets the ISO week-numbering year.
    /// </summary>
    public int WeekYear => Start.WeekYear;

    /// <summary>
    /// Gets the week, 1 to 53.
    /// </summary>
    public int Week => Start.Week;

    /// <summary>
    /// Adds a Duration whose only part is days, a multiple of 7.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The week, or <see langword="null"/> when the Duration has other parts or the result leaves the range.</returns>
    public GesYearWeek? Add(GesDuration duration)
        => GesTemporalMath.AddToYearWeek(WeekCount, duration.Months, duration.Days, duration.Milliseconds) is { } value ? new GesYearWeek(value, true) : null;

    /// <summary>
    /// Subtracts a Duration whose only part is days, a multiple of 7.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The week, or <see langword="null"/> when the Duration has other parts or the result leaves the range.</returns>
    public GesYearWeek? Subtract(GesDuration duration) => Add(duration.Negate());

    /// <summary>
    /// Gives the days from another week to this one, a multiple of 7.
    /// </summary>
    /// <param name="other">The other week.</param>
    /// <returns>A Duration of days only.</returns>
    public GesDuration Subtract(GesYearWeek other) => new(0, (WeekCount - other.WeekCount) * 7, 0, true);
}
