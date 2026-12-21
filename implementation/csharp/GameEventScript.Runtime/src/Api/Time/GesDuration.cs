// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// An amount of time of months, days and milliseconds, kept apart (specs/Semantics/Time.md#durations): years fold into
/// months, weeks into days, and hours, minutes and seconds into milliseconds, so <c>P1D</c> is not <c>PT24H</c>. All nonzero
/// parts share one sign. Equality compares the parts.
/// </summary>
public readonly struct GesDuration : IEquatable<GesDuration>
{
    /// <summary>
    /// Creates a Duration from its parts.
    /// </summary>
    /// <param name="months">The months, at most 119,987 in magnitude.</param>
    /// <param name="days">The days, at most 3,652,058 in magnitude.</param>
    /// <param name="milliseconds">The milliseconds, at most 315,537,897,599,999 in magnitude.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a part exceeds its bound or the nonzero parts differ in
    /// sign.</exception>
    public GesDuration(long months, long days, long milliseconds)
    {
        if (!GesTemporalMath.IsDuration(months, days, milliseconds))
            throw new ArgumentOutOfRangeException(nameof(months), "A Duration's parts lie within their bounds and share one sign.");
        Months = months;
        Days = days;
        Milliseconds = milliseconds;
    }

    // The parts, already checked.
    internal GesDuration(long months, long days, long milliseconds, bool _)
    {
        Months = months;
        Days = days;
        Milliseconds = milliseconds;
    }

    internal static GesDuration? Checked(long months, long days, long milliseconds)
        => GesTemporalMath.IsDuration(months, days, milliseconds) ? new GesDuration(months, days, milliseconds, true) : null;

    /// <summary>
    /// Gets the months, years included.
    /// </summary>
    public long Months { get; }

    /// <summary>
    /// Gets the days, weeks included.
    /// </summary>
    public long Days { get; }

    /// <summary>
    /// Gets the milliseconds, hours, minutes and seconds included.
    /// </summary>
    public long Milliseconds { get; }

    /// <summary>
    /// Gets whether the months and days are both zero, so the Duration has a fixed length.
    /// </summary>
    public bool IsExact => Months == 0 && Days == 0;

    /// <summary>
    /// Gets whether the milliseconds are zero, so the Duration counts only months and days.
    /// </summary>
    public bool IsCalendar => Milliseconds == 0;

    /// <summary>
    /// Reads the ISO 8601 text <c>[-]P[nY][nM][nW][nD][T[nH][nM][n[.f]S]]</c> with at least one part; only the seconds take
    /// a fraction of one to three digits after <c>.</c> or <c>,</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The Duration, or <see langword="null"/> when the text is no Duration or a part leaves its bound.</returns>
    public static GesDuration? Parse(string text)
        => text is not null && GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds) ? Checked(months, days, milliseconds) : null;

    /// <summary>
    /// Creates an exact Duration of a time span's whole milliseconds.
    /// </summary>
    /// <param name="span">The time span; its ticks must be whole milliseconds.</param>
    /// <returns>The exact Duration.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the span has a fraction of a millisecond or exceeds the
    /// bound.</exception>
    public static GesDuration FromTimeSpan(TimeSpan span)
    {
        if (span.Ticks % TimeSpan.TicksPerMillisecond != 0) throw new ArgumentOutOfRangeException(nameof(span), "A Duration counts whole milliseconds.");
        return new GesDuration(0, 0, span.Ticks / TimeSpan.TicksPerMillisecond);
    }

    /// <summary>
    /// Converts an exact Duration to a time span.
    /// </summary>
    /// <returns>The time span of the milliseconds.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the Duration has months or days, which have no fixed
    /// length.</exception>
    public TimeSpan ToTimeSpan()
        => IsExact ? TimeSpan.FromTicks(Milliseconds * TimeSpan.TicksPerMillisecond) : throw new InvalidOperationException("Only an exact Duration has a fixed length.");

    /// <summary>
    /// Adds two Durations part by part.
    /// </summary>
    /// <param name="other">The Duration to add.</param>
    /// <returns>The sum, or <see langword="null"/> when its parts differ in sign or leave their bounds.</returns>
    public GesDuration? Add(GesDuration other) => Checked(Months + other.Months, Days + other.Days, Milliseconds + other.Milliseconds);

    /// <summary>
    /// Subtracts a Duration part by part.
    /// </summary>
    /// <param name="other">The Duration to subtract.</param>
    /// <returns>The difference, or <see langword="null"/> when its parts differ in sign or leave their bounds.</returns>
    public GesDuration? Subtract(GesDuration other) => Checked(Months - other.Months, Days - other.Days, Milliseconds - other.Milliseconds);

    /// <summary>
    /// Multiplies each part by a whole number.
    /// </summary>
    /// <param name="factor">The factor.</param>
    /// <returns>The product, or <see langword="null"/> when a part leaves its bound.</returns>
    public GesDuration? Multiply(long factor)
        => GesTemporalMath.Multiply(Months, Days, Milliseconds, factor, out var months, out var days, out var milliseconds) ? new GesDuration(months, days, milliseconds, true) : null;

    /// <summary>
    /// Negates every part.
    /// </summary>
    /// <returns>The negated Duration.</returns>
    public GesDuration Negate() => new(-Months, -Days, -Milliseconds, true);

    /// <summary>
    /// Compares two Durations when, taken together, at most one of their parts is nonzero, so <c>P1M</c> and <c>P2M</c>
    /// compare while <c>P1M</c> and <c>P30D</c> do not.
    /// </summary>
    /// <param name="other">The Duration to compare with.</param>
    /// <returns>A negative number, zero or a positive number, or <see langword="null"/> when the two do not compare.</returns>
    public int? Compare(GesDuration other) => GesTemporalMath.CompareDurations(Months, Days, Milliseconds, other.Months, other.Days, other.Milliseconds);

    /// <summary>
    /// Compares the three parts.
    /// </summary>
    /// <param name="other">The Duration to compare with.</param>
    /// <returns><see langword="true"/> when all parts are equal.</returns>
    public bool Equals(GesDuration other) => Months == other.Months && Days == other.Days && Milliseconds == other.Milliseconds;

    /// <summary>
    /// Compares with a boxed Duration.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal Duration.</returns>
    public override bool Equals(object? obj) => obj is GesDuration other && Equals(other);

    /// <summary>
    /// Computes a hash code from the parts.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => HashCode.Combine(Months, Days, Milliseconds);

    /// <summary>
    /// Writes the canonical ISO 8601 text, such as <c>P1Y2M3DT4H5M6.5S</c>: months from 12 split into years, days never
    /// become weeks, hours never fold into days, and zero is <c>PT0S</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => GesTemporalText.WriteDuration(Months, Days, Milliseconds);

    /// <summary>
    /// Compares two Durations part by part.
    /// </summary>
    /// <param name="left">The first Duration.</param>
    /// <param name="right">The second Duration.</param>
    /// <returns><see langword="true"/> when all parts are equal.</returns>
    public static bool operator ==(GesDuration left, GesDuration right) => left.Equals(right);

    /// <summary>
    /// Compares two Durations part by part.
    /// </summary>
    /// <param name="left">The first Duration.</param>
    /// <param name="right">The second Duration.</param>
    /// <returns><see langword="true"/> when a part differs.</returns>
    public static bool operator !=(GesDuration left, GesDuration right) => !left.Equals(right);
}
