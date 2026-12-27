// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Runtime.Values;

/// <summary>
/// An immutable value of any kind that holds only data: no external value anywhere inside, whose fields could change
/// between handlers, apart from <c>:Box</c>, <c>:Poly</c> and <c>:Disc</c>, which never change. Generated models hold the values whose type another field decides in it. Equality, hashing and text
/// follow the value. The default value is <c>nothing</c>.
/// </summary>
public readonly struct GesDataValue : IEquatable<GesDataValue>
{
    private readonly GesValue _value;

    /// <summary>
    /// Creates a data value.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> holds another external value anywhere inside.</exception>
    public GesDataValue(in GesValue value)
    {
        if (!GesDataMap.IsData(value)) throw new ArgumentException("A data value holds no external value.", nameof(value));
        _value = value;
    }

    private GesDataValue(in GesValue value, bool shared)
    {
        _ = shared;
        _value = value;
    }

    /// <summary>
    /// Gets the data value <c>nothing</c>, equal to the default value.
    /// </summary>
    public static GesDataValue Nothing => default;

    /// <summary>
    /// Returns the data value of a value that holds only data; a value holding an external value anywhere inside gives
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="value">The value to read.</param>
    /// <returns>The data value, or <see langword="null"/>.</returns>
    public static GesDataValue? FromValue(in GesValue value) => GesDataMap.IsData(value) ? new GesDataValue(value, true) : null;

    /// <summary>
    /// Returns the value, without copying it.
    /// </summary>
    /// <returns>The value.</returns>
    public GesValue ToValue() => _value;

    /// <summary>
    /// Compares the values as GES compares them.
    /// </summary>
    /// <param name="other">The other data value.</param>
    /// <returns><see langword="true"/> when both values are equal.</returns>
    public bool Equals(GesDataValue other) => _value.Equals(other._value);

    /// <summary>
    /// Compares with another object.
    /// </summary>
    /// <param name="obj">The other object.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal data value.</returns>
    public override bool Equals(object? obj) => obj is GesDataValue other && Equals(other);

    /// <summary>
    /// Hashes the value as GES hashes it.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => _value.GetHashCode();

    /// <summary>
    /// Returns the GES text of the value.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => _value.ToString();

    /// <summary>
    /// Compares two data values for equality.
    /// </summary>
    /// <param name="left">The left value.</param>
    /// <param name="right">The right value.</param>
    /// <returns><see langword="true"/> when both are equal.</returns>
    public static bool operator ==(GesDataValue left, GesDataValue right) => left.Equals(right);

    /// <summary>
    /// Compares two data values for inequality.
    /// </summary>
    /// <param name="left">The left value.</param>
    /// <param name="right">The right value.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesDataValue left, GesDataValue right) => !left.Equals(right);
}
