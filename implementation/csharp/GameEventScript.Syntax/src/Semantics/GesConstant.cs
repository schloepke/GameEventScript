// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime;

namespace GameEventScript.Syntax;

internal enum GesConstantKind : byte
{
    Nothing,
    Boolean,
    Integer,
    Float,
    Percentage,
    Text,
    Tag,
    List,
    Map,
    Instant,
    DateTime,
    Date,
    Time,
    YearWeek,
    YearMonth,
    Duration
}

// The value of a constant expression, which the source alone gives. Numbers are normalized as values of the runtime are: an integral number
// that fits is an exact integer, NaN is nothing and an infinite percentage a number.
internal readonly struct GesConstant
{
    private readonly long _bits;
    private readonly object? _data;

    private GesConstant(GesConstantKind kind, long bits, GesQuantityUnit unit = GesQuantityUnit.UnitNone, object? data = null)
    {
        Kind = kind;
        Unit = unit;
        _bits = bits;
        _data = data;
    }

    internal GesConstantKind Kind { get; }

    internal GesQuantityUnit Unit { get; }

    internal static GesConstant Nothing => default;

    internal static GesConstant OfBoolean(bool value) => new(GesConstantKind.Boolean, value ? 1 : 0);

    internal static GesConstant OfInteger(long value, GesQuantityUnit unit = GesQuantityUnit.UnitNone) => new(GesConstantKind.Integer, value, unit);

    internal static GesConstant OfFloat(double value, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
        => double.IsNaN(value) ? Nothing : GesNumber.CanRepresentAsInteger(value) ? OfInteger((long)value, unit) : new(GesConstantKind.Float, BitConverter.DoubleToInt64Bits(value), unit);

    internal static GesConstant OfPercentage(double ratio)
        => double.IsNaN(ratio) ? Nothing : new(double.IsInfinity(ratio) ? GesConstantKind.Float : GesConstantKind.Percentage, BitConverter.DoubleToInt64Bits(GesNumber.CanonicalizeZero(ratio)));

    internal static GesConstant OfText(string value) => new(GesConstantKind.Text, 0, data: value);

    internal static GesConstant OfTag(string name) => new(GesConstantKind.Tag, 0, data: name);

    internal static GesConstant OfList(GesConstant[] items) => new(GesConstantKind.List, 0, data: items);

    // A Map in the order of its keys, with the last value of a repeated one.
    internal static GesConstant OfMap(string[] keys, GesConstant[] values)
    {
        var order = new int[keys.Length];
        for (var index = 0; index < order.Length; index++) order[index] = index;
        Array.Sort(order, (left, right) => GesText.ScalarComparer.Compare(keys[left], keys[right]) is var result and not 0 ? result : left.CompareTo(right));
        var count = 0;
        for (var index = 0; index < order.Length; index++)
            if (index + 1 == order.Length || keys[order[index]] != keys[order[index + 1]]) order[count++] = order[index];
        var sortedKeys = new string[count];
        var sortedValues = new GesConstant[count];
        for (var index = 0; index < count; index++) (sortedKeys[index], sortedValues[index]) = (keys[order[index]], values[order[index]]);
        return new GesConstant(GesConstantKind.Map, 0, data: (sortedKeys, sortedValues));
    }

    // The count of a date or time kind other than a Duration, as GesCalendar counts it; nothing without one.
    internal static GesConstant OfTemporal(GesConstantKind kind, long? count) => count is { } value ? new GesConstant(kind, value) : Nothing;

    internal static GesConstant OfDuration(long months, long days, long milliseconds) => new(GesConstantKind.Duration, milliseconds, data: (months, days));

    internal bool IsNothing => Kind == GesConstantKind.Nothing;

    // What `has value` says: everything but nothing and an empty text, List or Map.
    internal bool HasValue => Kind switch
    {
        GesConstantKind.Nothing => false,
        GesConstantKind.Text => Text.Length > 0,
        GesConstantKind.List or GesConstantKind.Map => Items.Length > 0,
        _ => true
    };

    internal bool IsTrue => Kind switch
    {
        GesConstantKind.Boolean or GesConstantKind.Integer => _bits != 0,
        GesConstantKind.Float or GesConstantKind.Percentage => Number != 0d,
        GesConstantKind.Text => Text == "1" || GesText.EqualsAsciiIgnoreCase(Text, "true"),
        _ => false
    };

    // The exact integer, the count of a date or time value or the milliseconds of a Duration.
    internal long Integer => _bits;

    // The number, the ratio of a percentage or 1 and 0 of a Boolean; NaN of every other kind.
    internal double Number => Kind switch
    {
        GesConstantKind.Integer or GesConstantKind.Boolean => _bits,
        GesConstantKind.Float or GesConstantKind.Percentage => BitConverter.Int64BitsToDouble(_bits),
        _ => double.NaN
    };

    internal string Text => _data as string ?? string.Empty;

    // The elements of a List or the values of a Map.
    internal GesConstant[] Items => _data as GesConstant[] ?? (_data is (string[], GesConstant[] values) ? values : []);

    internal string[] Keys => _data is (string[] keys, GesConstant[]) ? keys : [];

    // The parts of a Duration beside its milliseconds.
    internal (long Months, long Days) Calendar => _data is (long months, long days) ? (months, days) : default;
}
