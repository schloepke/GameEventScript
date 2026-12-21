// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A time of day without a zone, 00:00 to 23:59:59.999, in whole milliseconds (specs/Semantics/Time.md). It reads
/// <c>17:30</c>, <c>17:30:15</c>, <c>17:30:15.250</c> and their basic forms and writes seconds and milliseconds only when
/// they are not zero.
/// </summary>
public readonly struct GesTime : IEquatable<GesTime>, IComparable<GesTime>
{
    /// <summary>
    /// Creates a time of day from its parts.
    /// </summary>
    /// <param name="hour">The hour, 0 to 23.</param>
    /// <param name="minute">The minute, 0 to 59.</param>
    /// <param name="second">The second, 0 to 59.</param>
    /// <param name="millisecond">The millisecond, 0 to 999.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a part leaves its range.</exception>
    public GesTime(int hour, int minute, int second = 0, int millisecond = 0)
    {
        if (hour is < 0 or > 23 || minute is < 0 or > 59 || second is < 0 or > 59 || millisecond is < 0 or > 999) throw new ArgumentOutOfRangeException(nameof(hour), "A time of day has hours 0 to 23, minutes and seconds 0 to 59 and milliseconds 0 to 999.");
        MillisecondOfDay = hour * GesCalendar.MillisecondsPerHour + minute * GesCalendar.MillisecondsPerMinute + second * GesCalendar.MillisecondsPerSecond + millisecond;
    }

    // The count, already checked.
    internal GesTime(long millisecondOfDay, bool _) => MillisecondOfDay = millisecondOfDay;

    internal static GesTime? Checked(long millisecondOfDay) => GesCalendar.IsTimeOfDay(millisecondOfDay) ? new GesTime(millisecondOfDay, true) : null;

    /// <summary>
    /// Gets the milliseconds since midnight, 0 to 86,399,999.
    /// </summary>
    public long MillisecondOfDay { get; }

    /// <summary>
    /// Compares the counts.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public bool Equals(GesTime other) => MillisecondOfDay == other.MillisecondOfDay;

    /// <summary>
    /// Compares with a boxed value.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal value.</returns>
    public override bool Equals(object? obj) => obj is GesTime other && Equals(other);

    /// <summary>
    /// Computes a hash code from the count.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => MillisecondOfDay.GetHashCode();

    /// <summary>
    /// Orders by the count.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesTime other) => MillisecondOfDay.CompareTo(other.MillisecondOfDay);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>09:00</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteTime(MillisecondOfDay);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public static bool operator ==(GesTime left, GesTime right) => left.Equals(right);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesTime left, GesTime right) => !left.Equals(right);

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes first.</returns>
    public static bool operator <(GesTime left, GesTime right) => left.MillisecondOfDay < right.MillisecondOfDay;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes last.</returns>
    public static bool operator >(GesTime left, GesTime right) => left.MillisecondOfDay > right.MillisecondOfDay;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come last.</returns>
    public static bool operator <=(GesTime left, GesTime right) => left.MillisecondOfDay <= right.MillisecondOfDay;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come first.</returns>
    public static bool operator >=(GesTime left, GesTime right) => left.MillisecondOfDay >= right.MillisecondOfDay;

    /// <summary>
    /// Reads a time of day in the extended or basic ISO 8601 format, with a fraction of 1 to 3 digits after <c>.</c> or
    /// <c>,</c>; <c>24:00</c> and leap seconds are none.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The time of day, or <see langword="null"/> when the text is none.</returns>
    public static GesTime? Parse(string text) => text is not null && GesTemporalText.ReadTime(text) is { } time ? new GesTime(time, true) : null;

    /// <summary>
    /// Creates a time of day from its milliseconds since midnight.
    /// </summary>
    /// <param name="millisecondOfDay">The milliseconds, 0 to 86,399,999.</param>
    /// <returns>The time.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the milliseconds lie outside the day.</exception>
    public static GesTime FromMillisecondOfDay(long millisecondOfDay) => Checked(millisecondOfDay) ?? throw new ArgumentOutOfRangeException(nameof(millisecondOfDay));

    /// <summary>
    /// Gets the hour, 0 to 23.
    /// </summary>
    public int Hour => (int)(MillisecondOfDay / GesCalendar.MillisecondsPerHour);

    /// <summary>
    /// Gets the minute, 0 to 59.
    /// </summary>
    public int Minute => (int)(MillisecondOfDay / GesCalendar.MillisecondsPerMinute % 60);

    /// <summary>
    /// Gets the second, 0 to 59.
    /// </summary>
    public int Second => (int)(MillisecondOfDay / GesCalendar.MillisecondsPerSecond % 60);

    /// <summary>
    /// Gets the millisecond, 0 to 999.
    /// </summary>
    public int Millisecond => (int)(MillisecondOfDay % GesCalendar.MillisecondsPerSecond);

    /// <summary>
    /// Converts to the time span since midnight.
    /// </summary>
    /// <returns>The time span.</returns>
    public TimeSpan ToTimeSpan() => TimeSpan.FromTicks(MillisecondOfDay * TimeSpan.TicksPerMillisecond);

    /// <summary>
    /// Adds an exact Duration, wrapping around midnight.
    /// </summary>
    /// <param name="duration">The Duration, without months or days.</param>
    /// <returns>The time of day, or <see langword="null"/> when the Duration has months or days.</returns>
    public GesTime? Add(GesDuration duration)
        => GesTemporalMath.AddToTime(MillisecondOfDay, duration.Months, duration.Days, duration.Milliseconds) is { } time ? new GesTime(time, true) : null;

    /// <summary>
    /// Subtracts an exact Duration, wrapping around midnight.
    /// </summary>
    /// <param name="duration">The Duration, without months or days.</param>
    /// <returns>The time of day, or <see langword="null"/> when the Duration has months or days.</returns>
    public GesTime? Subtract(GesDuration duration) => Add(duration.Negate());

    /// <summary>
    /// Gives the exact Duration from another time of day to this one on the same day, without wrapping.
    /// </summary>
    /// <param name="other">The other time of day.</param>
    /// <returns>The exact Duration.</returns>
    public GesDuration Subtract(GesTime other) => new(0, 0, MillisecondOfDay - other.MillisecondOfDay, true);
}
