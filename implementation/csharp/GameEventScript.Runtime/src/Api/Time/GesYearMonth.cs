// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A month of a year, 0001-01 to 9999-12 (specs/Semantics/Time.md). It reads and writes <c>2026-05</c>; ISO 8601 has no
/// basic form of it.
/// </summary>
public readonly struct GesYearMonth : IEquatable<GesYearMonth>, IComparable<GesYearMonth>
{
    /// <summary>
    /// Creates a month from its year and month.
    /// </summary>
    /// <param name="year">The year, 1 to 9999.</param>
    /// <param name="month">The month, 1 to 12.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a part leaves its range.</exception>
    public GesYearMonth(int year, int month)
        => MonthCount = GesCalendar.Month(year, month) ?? throw new ArgumentOutOfRangeException(nameof(month), "The year is 1 to 9999 and the month 1 to 12.");

    // The count, already checked.
    internal GesYearMonth(long monthCount, bool _) => MonthCount = monthCount;

    internal static GesYearMonth? Checked(long monthCount) => GesCalendar.IsMonth(monthCount) ? new GesYearMonth(monthCount, true) : null;

    /// <summary>
    /// Gets the months since 1970-01.
    /// </summary>
    public long MonthCount { get; }

    /// <summary>
    /// Compares the counts.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public bool Equals(GesYearMonth other) => MonthCount == other.MonthCount;

    /// <summary>
    /// Compares with a boxed value.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal value.</returns>
    public override bool Equals(object? obj) => obj is GesYearMonth other && Equals(other);

    /// <summary>
    /// Computes a hash code from the count.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => MonthCount.GetHashCode();

    /// <summary>
    /// Orders by the count.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesYearMonth other) => MonthCount.CompareTo(other.MonthCount);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>2026-05</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteYearMonth(MonthCount);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public static bool operator ==(GesYearMonth left, GesYearMonth right) => left.Equals(right);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesYearMonth left, GesYearMonth right) => !left.Equals(right);

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes first.</returns>
    public static bool operator <(GesYearMonth left, GesYearMonth right) => left.MonthCount < right.MonthCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes last.</returns>
    public static bool operator >(GesYearMonth left, GesYearMonth right) => left.MonthCount > right.MonthCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come last.</returns>
    public static bool operator <=(GesYearMonth left, GesYearMonth right) => left.MonthCount <= right.MonthCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come first.</returns>
    public static bool operator >=(GesYearMonth left, GesYearMonth right) => left.MonthCount >= right.MonthCount;

    /// <summary>
    /// Reads <c>YYYY-MM</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The month, or <see langword="null"/> when the text is none.</returns>
    public static GesYearMonth? Parse(string text) => text is not null && GesTemporalText.ReadYearMonth(text) is { } value ? new GesYearMonth(value, true) : null;

    /// <summary>
    /// Creates a month from its months since 1970-01.
    /// </summary>
    /// <param name="months">The months.</param>
    /// <returns>The month.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the month lies outside years 0001 to 9999.</exception>
    public static GesYearMonth FromMonthCount(long months) => Checked(months) ?? throw new ArgumentOutOfRangeException(nameof(months));

    /// <summary>
    /// Gives the month that holds a date.
    /// </summary>
    /// <param name="date">The date.</param>
    /// <returns>The month.</returns>
    public static GesYearMonth Of(GesDate date) => new(GesCalendar.MonthOfDay(date.DayCount), true);

    /// <summary>
    /// Gets the year.
    /// </summary>
    public int Year => (int)(GesCalendar.FloorDivide(MonthCount, 12) + 1970);

    /// <summary>
    /// Gets the month, 1 to 12.
    /// </summary>
    public int Month => (int)(GesCalendar.FloorModulo(MonthCount, 12) + 1);

    /// <summary>
    /// Gets the number of days of the month.
    /// </summary>
    public int Days => GesCalendar.DaysInMonth(Year, Month);

    /// <summary>
    /// Gets the first day of the month.
    /// </summary>
    public GesDate Start => new(GesCalendar.DaysFromCivil(Year, Month, 1), true);

    /// <summary>
    /// Gets the last day of the month.
    /// </summary>
    public GesDate End => new(GesCalendar.DaysFromCivil(Year, Month, Days), true);

    /// <summary>
    /// Adds a Duration whose only part is months.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The month, or <see langword="null"/> when the Duration has other parts or the result leaves the range.</returns>
    public GesYearMonth? Add(GesDuration duration)
        => GesTemporalMath.AddToYearMonth(MonthCount, duration.Months, duration.Days, duration.Milliseconds) is { } value ? new GesYearMonth(value, true) : null;

    /// <summary>
    /// Subtracts a Duration whose only part is months.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The month, or <see langword="null"/> when the Duration has other parts or the result leaves the range.</returns>
    public GesYearMonth? Subtract(GesDuration duration) => Add(duration.Negate());

    /// <summary>
    /// Gives the months from another month to this one.
    /// </summary>
    /// <param name="other">The other month.</param>
    /// <returns>A Duration of months only.</returns>
    public GesDuration Subtract(GesYearMonth other) => new(MonthCount - other.MonthCount, 0, 0, true);
}
