// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A point in time, 0001-01-01T00:00Z to 9999-12-31T23:59:59.999Z, in whole milliseconds (specs/Semantics/Time.md). It
/// reads a date-time with <c>Z</c> or a UTC offset and always writes <c>Z</c>.
/// </summary>
public readonly struct GesInstant : IEquatable<GesInstant>, IComparable<GesInstant>
{

    // The count, already checked.
    internal GesInstant(long epochMilliseconds, bool _) => EpochMilliseconds = epochMilliseconds;

    internal static GesInstant? Checked(long epochMilliseconds) => GesCalendar.IsMillisecond(epochMilliseconds) ? new GesInstant(epochMilliseconds, true) : null;

    /// <summary>
    /// Gets the milliseconds since 1970-01-01T00:00Z.
    /// </summary>
    public long EpochMilliseconds { get; }

    /// <summary>
    /// Compares the counts.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public bool Equals(GesInstant other) => EpochMilliseconds == other.EpochMilliseconds;

    /// <summary>
    /// Compares with a boxed value.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal value.</returns>
    public override bool Equals(object? obj) => obj is GesInstant other && Equals(other);

    /// <summary>
    /// Computes a hash code from the count.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => EpochMilliseconds.GetHashCode();

    /// <summary>
    /// Orders by the count.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns>A negative number, zero or a positive number.</returns>
    public int CompareTo(GesInstant other) => EpochMilliseconds.CompareTo(other.EpochMilliseconds);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>2026-12-16T09:00Z</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteInstant(EpochMilliseconds);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when both are the same.</returns>
    public static bool operator ==(GesInstant left, GesInstant right) => left.Equals(right);

    /// <summary>
    /// Compares two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesInstant left, GesInstant right) => !left.Equals(right);

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes first.</returns>
    public static bool operator <(GesInstant left, GesInstant right) => left.EpochMilliseconds < right.EpochMilliseconds;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> comes last.</returns>
    public static bool operator >(GesInstant left, GesInstant right) => left.EpochMilliseconds > right.EpochMilliseconds;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come last.</returns>
    public static bool operator <=(GesInstant left, GesInstant right) => left.EpochMilliseconds <= right.EpochMilliseconds;

    /// <summary>
    /// Orders two values.
    /// </summary>
    /// <param name="left">The first value.</param>
    /// <param name="right">The second value.</param>
    /// <returns><see langword="true"/> when <paramref name="left"/> does not come first.</returns>
    public static bool operator >=(GesInstant left, GesInstant right) => left.EpochMilliseconds >= right.EpochMilliseconds;

    /// <summary>
    /// Reads a date-time followed by <c>Z</c>, an offset <c>+01:00</c> (basic <c>+0100</c>) or <c>+01</c>; offsets are
    /// under 24 hours and <c>-00:00</c> is none.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The instant, or <see langword="null"/> when the text is none or the instant leaves the range.</returns>
    public static GesInstant? Parse(string text) => text is not null && GesTemporalText.ReadInstant(text) is { } value ? new GesInstant(value, true) : null;

    /// <summary>
    /// Creates an instant from its milliseconds since 1970-01-01T00:00Z.
    /// </summary>
    /// <param name="milliseconds">The milliseconds.</param>
    /// <returns>The instant.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the instant leaves years 0001 to 9999.</exception>
    public static GesInstant FromEpochMilliseconds(long milliseconds) => Checked(milliseconds) ?? throw new ArgumentOutOfRangeException(nameof(milliseconds));

    /// <summary>
    /// Gives the local date-time of this instant at a UTC offset: the instant plus the offset.
    /// </summary>
    /// <param name="offsetMinutes">The offset east of UTC in minutes, under 24 hours.</param>
    /// <returns>The date-time, or <see langword="null"/> when the offset or the result leaves its range.</returns>
    public GesDateTime? AtOffset(int offsetMinutes)
        => offsetMinutes is > -1440 and < 1440 ? GesDateTime.Checked(EpochMilliseconds + offsetMinutes * GesCalendar.MillisecondsPerMinute) : null;

    /// <summary>
    /// Adds an exact Duration.
    /// </summary>
    /// <param name="duration">The Duration, without months or days.</param>
    /// <returns>The instant, or <see langword="null"/> when the Duration has months or days or the result leaves the range.</returns>
    public GesInstant? Add(GesDuration duration)
        => GesTemporalMath.AddToInstant(EpochMilliseconds, duration.Months, duration.Days, duration.Milliseconds) is { } value ? new GesInstant(value, true) : null;

    /// <summary>
    /// Subtracts an exact Duration.
    /// </summary>
    /// <param name="duration">The Duration, without months or days.</param>
    /// <returns>The instant, or <see langword="null"/> when the Duration has months or days or the result leaves the range.</returns>
    public GesInstant? Subtract(GesDuration duration) => Add(duration.Negate());

    /// <summary>
    /// Gives the exact Duration from another instant to this one.
    /// </summary>
    /// <param name="other">The other instant.</param>
    /// <returns>The exact Duration.</returns>
    public GesDuration Subtract(GesInstant other) => new(0, 0, EpochMilliseconds - other.EpochMilliseconds, true);
}
