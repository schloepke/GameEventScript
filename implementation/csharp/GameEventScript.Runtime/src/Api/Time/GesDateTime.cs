// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A date and time of day without a zone, 0001-01-01T00:00 to 9999-12-31T23:59:59.999 (specs/Semantics/Time.md). It reads
/// a date <c>T</c> a time, both extended or both basic, and writes <c>2026-12-16T10:30</c>.
/// </summary>
public readonly struct GesDateTime : IEquatable<GesDateTime>, IComparable<GesDateTime>
{
    /// <summary>
    /// Creates a date-time from a date and a time of day.
    /// </summary>
    /// <param name="date">The date.</param>
    /// <param name="time">The time of day.</param>
    public GesDateTime(GesDate date, GesTime time) => MillisecondCount = date.DayCount * GesCalendar.MillisecondsPerDay + time.MillisecondOfDay;

    // The count, already checked.
    internal GesDateTime(long millisecondCount, bool _) => MillisecondCount = millisecondCount;

    internal static GesDateTime? Checked(long millisecondCount) => GesCalendar.IsMillisecond(millisecondCount) ? new GesDateTime(millisecondCount, true) : null;

    /// <summary>
    /// Gets the milliseconds since 1970-01-01T00:00.
    /// </summary>
    public long MillisecondCount { get; }

    /// <summary>
    /// Compares the counts.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public bool Equals(GesDateTime other) => MillisecondCount == other.MillisecondCount;

    /// <summary>
    /// Compares with a boxed value.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal value.</returns>
    public override bool Equals(object? obj) => obj is GesDateTime other && Equals(other);

    /// <summary>
    /// Computes a hash code from the count.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => MillisecondCount.GetHashCode();

    /// <summary>
    /// Orders by the count.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesDateTime other) => MillisecondCount.CompareTo(other.MillisecondCount);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>2026-12-16T10:30</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteDateTime(MillisecondCount);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public static bool operator ==(GesDateTime left, GesDateTime right) => left.Equals(right);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesDateTime left, GesDateTime right) => !left.Equals(right);

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes first.</returns>
    public static bool operator <(GesDateTime left, GesDateTime right) => left.MillisecondCount < right.MillisecondCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes last.</returns>
    public static bool operator >(GesDateTime left, GesDateTime right) => left.MillisecondCount > right.MillisecondCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come last.</returns>
    public static bool operator <=(GesDateTime left, GesDateTime right) => left.MillisecondCount <= right.MillisecondCount;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come first.</returns>
    public static bool operator >=(GesDateTime left, GesDateTime right) => left.MillisecondCount >= right.MillisecondCount;

    /// <summary>
    /// Reads a date-time in the extended or basic ISO 8601 format.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The date-time, or <see langword="null"/> when the text is none.</returns>
    public static GesDateTime? Parse(string text) => text is not null && GesTemporalText.ReadDateTime(text) is { } value ? new GesDateTime(value, true) : null;

    /// <summary>
    /// Creates a date and time from its milliseconds since 1970-01-01T00:00.
    /// </summary>
    /// <param name="milliseconds">The milliseconds.</param>
    /// <returns>The date and time.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value lies outside years 0001 to 9999.</exception>
    public static GesDateTime FromMillisecondCount(long milliseconds) => Checked(milliseconds) ?? throw new ArgumentOutOfRangeException(nameof(milliseconds));

    /// <summary>
    /// Gets the date.
    /// </summary>
    public GesDate Date => new(GesCalendar.FloorDivide(MillisecondCount, GesCalendar.MillisecondsPerDay), true);

    /// <summary>
    /// Gets the time of day.
    /// </summary>
    public GesTime Time => new(GesCalendar.FloorModulo(MillisecondCount, GesCalendar.MillisecondsPerDay), true);

    /// <summary>
    /// Adds a Duration: months first, clamped to the end of the month, then days, then milliseconds.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The date-time, or <see langword="null"/> when the result leaves the range.</returns>
    public GesDateTime? Add(GesDuration duration)
        => GesTemporalMath.AddToDateTime(MillisecondCount, duration.Months, duration.Days, duration.Milliseconds) is { } value ? new GesDateTime(value, true) : null;

    /// <summary>
    /// Subtracts a Duration.
    /// </summary>
    /// <param name="duration">The Duration.</param>
    /// <returns>The date-time, or <see langword="null"/> when the result leaves the range.</returns>
    public GesDateTime? Subtract(GesDuration duration) => Add(duration.Negate());

    /// <summary>
    /// Gives the days and milliseconds from another date-time to this one, with one sign and less than a day of
    /// milliseconds.
    /// </summary>
    /// <param name="other">The other date-time.</param>
    /// <returns>The Duration.</returns>
    public GesDuration Subtract(GesDateTime other)
    {
        GesTemporalMath.DateTimeDifference(MillisecondCount, other.MillisecondCount, out var days, out var milliseconds);
        return new GesDuration(0, days, milliseconds, true);
    }

    /// <summary>
    /// Gives the instant of this date-time at a UTC offset: the date-time minus the offset.
    /// </summary>
    /// <param name="offsetMinutes">The offset east of UTC in minutes, under 24 hours.</param>
    /// <returns>The instant, or <see langword="null"/> when the offset or the result leaves its range.</returns>
    public GesInstant? AtOffset(int offsetMinutes)
        => offsetMinutes is > -1440 and < 1440 ? GesInstant.Checked(MillisecondCount - offsetMinutes * GesCalendar.MillisecondsPerMinute) : null;
}
