// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;
using static GameEventScript.Runtime.Values.GesValue.GesValueFlags;

namespace GameEventScript.Runtime.Values;

internal readonly record struct GesNumericWithUnit(double Value, GesQuantityUnit Unit);

/// <summary>
/// An immutable GES value: Nothing, also with the reason of a failure, a number with optional quantity unit, Boolean, Text, Tag, Vector, Point, Dice,
/// Bytes, List, Map, Record, external value, Range, Series, Message, Handler, handler set, handle or type value. Equality is strict and structural.
/// </summary>
[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
[SuppressMessage("ReSharper", "ConvertToAutoPropertyWithPrivateSetter")]
[StructLayout(LayoutKind.Explicit, Size = 32)]
public partial struct GesValue : IEquatable<GesValue>
{
    [Flags]
    internal enum GesValueFlags : byte
    {
        None = 0,

        IsTrueFlag = 1 << 0,
        IsFalseFlag = 1 << 1,
        HasValueFlag = 1 << 2,
        IsNumericFlag = 1 << 3,

        StorageObjectFlag = 1 << 4
    }

    [FieldOffset(0)] internal long IntegerValue;
    [FieldOffset(0)] internal double FloatValue;
    [FieldOffset(8)] internal object? ObjectValue;

    [FieldOffset(16)] internal GesBytecodeTypeKind Kind;
    [FieldOffset(17)] internal GesQuantityUnit Unit;
    [FieldOffset(18)] internal GesValueFlags Flags;

    /// <summary>
    /// Returns Nothing, the canonical absence value; equal to <see langword="default"/>.
    /// </summary>
    /// <returns>Nothing.</returns>
    public static GesValue GesNothing() => new();

    /// <summary>
    /// Creates a Boolean value.
    /// </summary>
    /// <param name="boolean">The truth value to store.</param>
    /// <returns>The Boolean value.</returns>
    public static GesValue GesBoolean(bool boolean)
    {
        var value = new GesValue();
        value.SetBoolean(boolean);
        return value;
    }

    /// <summary>
    /// Creates a number with exact Int64 storage and an optional quantity unit.
    /// </summary>
    /// <param name="integer">The exact integer to store.</param>
    /// <param name="unit">The quantity unit, stored as given; <see cref="GesQuantityUnit.UnitNone"/> for a plain number.</param>
    /// <returns>The number value.</returns>
    public static GesValue GesInteger(long integer, GesQuantityUnit unit = UnitNone)
    {
        var value = new GesValue();
        value.SetInteger(integer, unit);
        return value;
    }

    /// <summary>
    /// Creates a number with an optional quantity unit. A finite integral value within the Int64 range is stored as an
    /// exact integer (so <c>-0.0</c> becomes <c>0</c>), other values including infinities as binary64, and NaN yields
    /// Nothing without a unit.
    /// </summary>
    /// <param name="number">The binary64 number.</param>
    /// <param name="unit">The quantity unit, stored as given; <see cref="GesQuantityUnit.UnitNone"/> for a plain number.</param>
    /// <returns>The number value, or Nothing for NaN.</returns>
    public static GesValue GesFloat(double number, GesQuantityUnit unit = UnitNone)
    {
        var value = new GesValue();
        value.SetFloat(number, unit);
        return value;
    }

    /// <summary>
    /// Creates a Percentage from its ratio, for example <c>0.5</c> for 50%. A finite ratio is stored as Percentage with
    /// signed zero normalized; an infinite ratio becomes a unitless binary64 infinity, and NaN yields Nothing.
    /// </summary>
    /// <param name="ratio">The ratio, where <c>1</c> is 100%.</param>
    /// <returns>The Percentage, a binary64 infinity, or Nothing.</returns>
    public static GesValue GesPercentage(double ratio)
    {
        var value = new GesValue();
        value.SetPercentage(ratio);
        return value;
    }

    /// <summary>
    /// Creates a Text value that keeps <paramref name="text"/> verbatim; <see langword="null"/> becomes empty text.
    /// Equality and ordering use Unicode scalars, not canonical equivalence.
    /// </summary>
    /// <param name="text">The text to store.</param>
    /// <returns>The Text value.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="text"/> contains an unpaired UTF-16 surrogate.</exception>
    public static GesValue GesText(string text)
    {
        text ??= string.Empty;
        GameEventScript.Syntax.GesText.RequireValidUnicode(text, nameof(text));
        var value = new GesValue();
        value.SetText(text);
        return value;
    }

    /// <summary>
    /// Creates a Tag from its name without the leading <c>#</c>.
    /// </summary>
    /// <param name="tag">The tag name: an ASCII lowercase letter followed by ASCII letters or digits.</param>
    /// <returns>The Tag value.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tag"/> is <see langword="null"/>, empty or violates the
    /// tag name grammar.</exception>
    public static GesValue GesTag(string tag)
    {
        if (tag is null || !GesNameWord.IsTag(tag, out var word))
            throw new ArgumentException("Tag values must use the portable ASCII name grammar.", nameof(tag));
        var value = new GesValue();
        value.SetTag(tag, word);
        return value;
    }

    /// <summary>
    /// Creates a Tag from a checked name, without checking it again.
    /// </summary>
    /// <param name="tag">The tag name.</param>
    /// <returns>The Tag value, equal to the one of the name's text.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tag"/> is the default value, which names no tag.</exception>
    public static GesValue GesTag(GesTagName tag)
    {
        if (tag.Text.Length == 0) throw new ArgumentException("The default tag name names no tag.", nameof(tag));
        var value = new GesValue();
        value.SetTag(tag.Text, tag.Word);
        return value;
    }

    /// <summary>
    /// Creates a Vector with binary64 coordinates and an optional quantity unit. Signed zeros are normalized and
    /// infinities are kept; any NaN coordinate yields Nothing.
    /// </summary>
    /// <param name="x">The x coordinate.</param>
    /// <param name="y">The y coordinate.</param>
    /// <param name="z">The z coordinate.</param>
    /// <param name="unit">The quantity unit shared by all coordinates.</param>
    /// <returns>The Vector, or Nothing.</returns>
    public static GesValue GesVector(double x, double y = 0d, double z = 0d, GesQuantityUnit unit = UnitNone)
    {
        var value = new GesValue();
        value.SetVector(x, y, z, unit);
        return value;
    }

    /// <summary>
    /// Creates a Point with binary64 coordinates and an optional quantity unit. Signed zeros are normalized and
    /// infinities are kept; any NaN coordinate yields Nothing.
    /// </summary>
    /// <param name="x">The x coordinate.</param>
    /// <param name="y">The y coordinate.</param>
    /// <param name="z">The z coordinate.</param>
    /// <param name="unit">The quantity unit shared by all coordinates.</param>
    /// <returns>The Point, or Nothing.</returns>
    public static GesValue GesPoint(double x, double y = 0d, double z = 0d, GesQuantityUnit unit = UnitNone)
    {
        var value = new GesValue();
        value.SetPoint(x, y, z, unit);
        return value;
    }

    /// <summary>
    /// Creates a List from a copy of <paramref name="items"/>, so later changes to the array do not affect the value.
    /// </summary>
    /// <param name="items">The elements in order.</param>
    /// <returns>The List value.</returns>
    public static GesValue GesList(GesValue[] items)
    {
        GesValue[] copy = items.Length == 0 ? [] : new GesValue[items.Length];
        if (items.Length > 0)
        {
            Array.Copy(items, copy, items.Length);
        }

        var value = new GesValue();
        value.SetList(copy);
        return value;
    }

    /// <summary>
    /// Wraps a host-provided external value and captures its type definition. Field values are not read or kept; each
    /// read runs the getters. Values from separate calls are not equal, even for the same host object.
    /// </summary>
    /// <param name="value">The host object.</param>
    /// <returns>The external value, whose kind is <see cref="GesBytecodeTypeKind.Custom"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> provides no type definition.</exception>
    public static GesValue GesExternal(IGesExternalValue value)
    {
        var result = new GesValue();
        result.SetExternal(value);
        return result;
    }

    /// <summary>
    /// Creates a Map from parallel keys and values in canonical key order, keeping the last value of a duplicate key.
    /// Extra keys or values beyond the shorter array are ignored.
    /// </summary>
    /// <param name="keys">The keys, paired by position with <paramref name="values"/>.</param>
    /// <param name="values">The values, paired by position with <paramref name="keys"/>.</param>
    /// <returns>The Map value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an array or a key is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when a key is not valid Unicode.</exception>
    public static GesValue GesMap(string[] keys, GesValue[] values)
    {
        var value = new GesValue();
        value.SetMap(UniqueEntries(keys ?? throw new ArgumentNullException(nameof(keys)), values ?? throw new ArgumentNullException(nameof(values)), nameof(keys)));
        return value;
    }

    /// <summary>
    /// Creates a Map from parallel Text and handle keys and values in canonical key order, keeping the last value of a
    /// duplicate key. Text keys come first in Unicode scalar order, then handle keys in handle order.
    /// </summary>
    /// <param name="keys">The keys, each a Text or a handle, paired by position with <paramref name="values"/>.</param>
    /// <param name="values">The values, paired by position with <paramref name="keys"/>.</param>
    /// <returns>The Map value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an array is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the arrays differ in length, or a key is neither a Text nor a
    /// handle or is not valid Unicode.</exception>
    public static GesValue GesMapOfKeys(GesValue[] keys, GesValue[] values)
    {
        if (keys is null) throw new ArgumentNullException(nameof(keys));
        if (values is null) throw new ArgumentNullException(nameof(values));
        if (keys.Length != values.Length) throw new ArgumentException("Keys and values differ in length.", nameof(values));
        var map = GesValueMap.FromKeyValues(keys, values) ?? throw new ArgumentException("A Map key is a Text or a handle.", nameof(keys));
        var value = new GesValue();
        value.SetMap(map);
        return value;
    }

    // A Map that holds the entries of map without copying them; the stored fields of a Record become plain entries.
    internal static GesValue GesMap(GesValueMap map)
    {
        var value = new GesValue();
        value.SetMap(map);
        return value;
    }

    /// <summary>
    /// Creates a Map from ordered entries in canonical key order, keeping the last value of a duplicate key.
    /// </summary>
    /// <param name="entries">The ordered key-value entries.</param>
    /// <returns>The Map value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the array or a key is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when a key is not valid Unicode.</exception>
    public static GesValue GesMap(params (string, GesValue)[] entries)
    {
        SplitEntries(entries ?? throw new ArgumentNullException(nameof(entries)), out var keys, out var values);
        var value = new GesValue();
        value.SetMap(UniqueEntries(keys, values, nameof(entries)));
        return value;
    }

    /// <summary>
    /// Creates a Record from parallel field names and values in canonical key order, keeping the last value of a
    /// duplicate name. Extra names or values beyond the shorter array are ignored.
    /// </summary>
    /// <param name="typeName">The Record type name; <see langword="null"/> becomes empty.</param>
    /// <param name="keys">The field names, paired by position with <paramref name="values"/>.</param>
    /// <param name="values">The field values, paired by position with <paramref name="keys"/>.</param>
    /// <returns>The Record value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an array or a name is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when a name is not valid Unicode.</exception>
    public static GesValue GesRecord(string typeName, string[] keys, GesValue[] values)
    {
        var value = new GesValue();
        value.SetRecord(typeName ?? string.Empty, UniqueEntries(keys ?? throw new ArgumentNullException(nameof(keys)), values ?? throw new ArgumentNullException(nameof(values)), nameof(keys)));
        return value;
    }

    /// <summary>
    /// Creates a Record from ordered fields in canonical key order, keeping the last value of a duplicate name.
    /// </summary>
    /// <param name="typeName">The Record type name; <see langword="null"/> becomes empty.</param>
    /// <param name="fields">The ordered field name and value entries.</param>
    /// <returns>The Record value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the array or a name is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when a name is not valid Unicode.</exception>
    public static GesValue GesRecord(string typeName, params (string, GesValue)[] fields)
    {
        SplitEntries(fields ?? throw new ArgumentNullException(nameof(fields)), out var keys, out var values);
        var value = new GesValue();
        value.SetRecord(typeName ?? string.Empty, UniqueEntries(keys, values, nameof(fields)));
        return value;
    }

    /// <summary>
    /// Creates a lazy Record from an immutable source (specs/PublicApi.md#lazy-records): a Record of the source's type
    /// and present fields that scripts and APIs cannot tell from an eager one. Its fields are read on demand: a field read
    /// reads one field, and a use of the whole Record, such as equality, hashing, text, JSON, iteration, <see cref="AsMap"/>
    /// or storing, builds the full map once. Creation reads only the <see cref="GesRecordFieldKind.Handle"/> and
    /// <see cref="GesRecordFieldKind.Nested"/> fields.
    /// </summary>
    /// <param name="source">The immutable snapshot of the fields; see <see cref="IGesRecordSource"/> for its contract.</param>
    /// <returns>The Record value, whose <see cref="RecordSource"/> is <paramref name="source"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or its shape is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The present field count lies outside 0 and the shape's field count.</exception>
    public static GesValue GesRecord(IGesRecordSource source)
    {
        _ = source ?? throw new ArgumentNullException(nameof(source));
        var shape = source.Shape ?? throw new ArgumentNullException(nameof(source), "A record source needs a shape.");
        var count = source.PresentFieldCount;
        if (count < 0 || count > shape.FieldCount) throw new ArgumentException("The present field count lies outside the shape.", nameof(source));
        return LazyRecord(new GesLazyRecord(source, shape, count));
    }

    // A lazy Record whose map the root of `parent` pays for, as a projection of `parent` does (specs/HostRuntime.md#lazy-records).
    internal static GesValue GesRecord(IGesRecordSource source, GesLazyRecord parent)
    {
        var lazy = new GesLazyRecord(source, source.Shape, source.PresentFieldCount);
        lazy.ChargeTo(parent);
        return LazyRecord(lazy);
    }

    private static GesValue LazyRecord(GesLazyRecord lazy)
    {
        var count = lazy.Count;
        var value = new GesValue
        {
            Kind = Custom,
            Flags = count > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag,
            Unit = UnitNone,
            IntegerValue = lazy.Word(),
            ObjectValue = new GesCustomObject(lazy),
        };
        return value;
    }

    private static void SplitEntries((string, GesValue)[] entries, out string[] keys, out GesValue[] values)
    {
        keys = new string[entries.Length];
        values = new GesValue[entries.Length];
        for (var index = 0; index < entries.Length; index++)
            (keys[index], values[index]) = entries[index];
    }

    // Takes keys already in strictly ascending order as they are, which one comparison per key detects; otherwise sorts once
    // and keeps the highest input position of each run of equal keys, because Array.Sort is not stable.
    private static GesValueMap UniqueEntries(string[] keys, GesValue[] values, string parameterName)
    {
        var count = keys.Length < values.Length ? keys.Length : values.Length;
        var sortedKeys = new string[count];
        var ordered = true;
        for (var index = 0; index < count; index++)
        {
            var key = keys[index] ?? throw new ArgumentNullException(parameterName);
            GameEventScript.Syntax.GesText.RequireValidUnicode(key, parameterName);
            sortedKeys[index] = key;
            if (ordered && index > 0 && GameEventScript.Syntax.GesText.ScalarComparer.Compare(sortedKeys[index - 1], key) >= 0) ordered = false;
        }

        if (ordered)
        {
            var orderedValues = new GesValue[count];
            Array.Copy(values, orderedValues, count);
            return new GesValueMap(sortedKeys, orderedValues);
        }

        var positions = new int[count];
        for (var index = 0; index < count; index++) positions[index] = index;
        Array.Sort(sortedKeys, positions, GameEventScript.Syntax.GesText.ScalarComparer);
        var sortedValues = new GesValue[count];
        var uniqueCount = 0;
        var lastPosition = -1;
        for (var index = 0; index < count; index++)
        {
            var position = positions[index];
            if (uniqueCount > 0 && string.Equals(sortedKeys[uniqueCount - 1], sortedKeys[index], StringComparison.Ordinal))
            {
                if (position < lastPosition) continue;
            }
            else
            {
                sortedKeys[uniqueCount++] = sortedKeys[index];
            }

            lastPosition = position;
            sortedValues[uniqueCount - 1] = values[position];
        }

        if (uniqueCount < count)
        {
            Array.Resize(ref sortedKeys, uniqueCount);
            Array.Resize(ref sortedValues, uniqueCount);
        }

        return new GesValueMap(sortedKeys, sortedValues);
    }

    /// <summary>
    /// Creates a Dice value from a copy of <paramref name="rolls"/>, sorted in descending order, without drawing random
    /// numbers. The rolls are not validated; the value's number is their sum.
    /// </summary>
    /// <param name="rolls">The individual rolls.</param>
    /// <returns>The Dice value.</returns>
    public static GesValue GesDice(int[] rolls)
    {
        int[] copy = rolls.Length == 0 ? [] : new int[rolls.Length];
        if (rolls.Length > 0)
        {
            Array.Copy(rolls, copy, rolls.Length);
        }

        var value = new GesValue();
        value.SetDice(copy);
        return value;
    }

    /// <summary>
    /// Creates a Bytes value from a copy of the given bytes.
    /// </summary>
    /// <param name="bytes">The bytes to copy.</param>
    /// <returns>The Bytes value.</returns>
    public static GesValue GesBytes(ReadOnlySpan<byte> bytes)
    {
        var value = new GesValue();
        value.SetBytes(bytes.Length == 0 ? [] : bytes.ToArray());
        return value;
    }

    /// <summary>
    /// Creates a lazy exact Int64 range from <paramref name="from"/> to <paramref name="to"/>, both inclusive. A zero
    /// step, or a step whose sign points away from <paramref name="to"/>, yields the canonical empty integer range.
    /// </summary>
    /// <param name="from">The first term.</param>
    /// <param name="to">The inclusive bound.</param>
    /// <param name="step">The signed distance between terms.</param>
    /// <returns>The Range value.</returns>
    public static GesValue GesRange(long from, long to, long step = 1)
    {
        var value = new GesValue();
        value.SetIntegerRange(from, to, step);
        return value;
    }

    /// <summary>
    /// Creates a lazy range. Finite endpoints and step that are exactly representable as Int64 normalize to an exact integer range; other finite inputs use binary64 terms. Non-finite inputs produce Nothing.
    /// </summary>
    /// <param name="from">The first term.</param>
    /// <param name="to">The inclusive bound.</param>
    /// <param name="step">The signed distance between terms; zero or the wrong sign gives the canonical empty integer range.</param>
    /// <returns>The Range value, or Nothing.</returns>
    public static GesValue GesRange(double from, double to, double step = 1d)
    {
        var value = new GesValue();
        value.SetFloatRange(from, to, step);
        return value;
    }

    /// <summary>
    /// Wraps an immutable Message as a value without copying it.
    /// </summary>
    /// <param name="message">The Message to wrap.</param>
    /// <returns>The Message value.</returns>
    public static GesValue GesMessage(GameEventScriptMessage message)
    {
        var value = new GesValue();
        value.SetMessage(message);
        return value;
    }

    /// <summary>
    /// Wraps an immutable handle as a value without copying it.
    /// </summary>
    /// <param name="handle">The handle to wrap.</param>
    /// <returns>The handle value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="handle"/> is <see langword="null"/>.</exception>
    public static GesValue GesHandle(GameEventScript.Api.GesHandle handle)
    {
        if (handle is null) throw new ArgumentNullException(nameof(handle));
        var value = new GesValue();
        value.SetHandle(handle);
        return value;
    }

    /// <summary>
    /// Wraps a message signature as a Handler value.
    /// </summary>
    /// <param name="signature">The handler's message signature.</param>
    /// <returns>The Handler value.</returns>
    public static GesValue GesHandler(GesMessageSignature signature)
    {
        var value = new GesValue();
        value.SetHandler(signature);
        return value;
    }

    /// <summary>
    /// Wraps a type reference as a type value.
    /// </summary>
    /// <param name="reference">The type reference.</param>
    /// <returns>The type value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reference"/> is <see langword="null"/>.</exception>
    public static GesValue GesType(GesTypeReference reference)
    {
        if (reference is null) throw new ArgumentNullException(nameof(reference));
        var value = new GesValue();
        value.SetTypeReference(reference);
        return value;
    }

    /// <summary>
    /// Creates a handler set value of distinct signatures in the given order.
    /// </summary>
    /// <param name="signatures">The signatures; their order is part of the value.</param>
    /// <returns>The handler set value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="signatures"/> or one of its items is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when a signature repeats.</exception>
    public static GesValue GesHandlerSet(IReadOnlyList<GesMessageSignature> signatures)
    {
        if (signatures is null) throw new ArgumentNullException(nameof(signatures));
        var copy = new GesMessageSignature[signatures.Count];
        for (var i = 0; i < copy.Length; i++) copy[i] = signatures[i] ?? throw new ArgumentNullException(nameof(signatures));
        var set = GesHandlerSetValue.FromOwned(copy) ?? throw new ArgumentException("A handler set holds each signature once.", nameof(signatures));
        var value = new GesValue();
        value.SetHandlerSet(set);
        return value;
    }

    internal static GesValue GesHandlerSet(GesHandlerSetValue set)
    {
        var value = new GesValue();
        value.SetHandlerSet(set);
        return value;
    }

    internal static GesValue GesSeries(GesSeriesValue series)
    {
        var value = new GesValue();
        value.SetSeries(series);
        return value;
    }

    internal readonly bool IsTrue => (Flags & IsTrueFlag) != 0;
    internal readonly bool IsFalse => (Flags & IsFalseFlag) != 0;
    internal readonly bool IsNotTrue => (Flags & IsTrueFlag) == 0;
    internal readonly bool IsTruthDeterminate => (Flags & (IsTrueFlag | IsFalseFlag)) != 0;
    internal readonly bool IsTruthIndeterminate => (Flags & (IsTrueFlag | IsFalseFlag)) == 0;

    /// <summary>
    /// Gets whether the value takes part in numeric conversion: a Boolean, number, Percentage or Dice value.
    /// </summary>
    public readonly bool IsNumeric => (Flags & IsNumericFlag) != 0;
    /// <summary>
    /// Gets whether the value has content: <see langword="false"/> for Nothing and for empty Text, Dice, Bytes, List,
    /// Map, Record or Range; <see langword="true"/> otherwise, including <c>false</c>, zero and every external value.
    /// </summary>
    public readonly bool HasValue => (Flags & HasValueFlag) != 0;

    /// <summary>
    /// Gets whether the value is Nothing; a number or Percentage payload holding NaN also counts, although the
    /// factories never store one.
    /// </summary>
    public readonly bool IsNothing => Kind is Nothing || (Kind is Float or Percentage && double.IsNaN(FloatValue));
    internal readonly bool IsNotNothing => Kind is not Nothing && Kind is not Float and not Percentage || Kind is Float or Percentage && !double.IsNaN(FloatValue);

    internal readonly bool IsUnit(GesQuantityUnit requiredUnit) => Unit == requiredUnit;
    /// <summary>
    /// Gets whether a quantity unit is attached, that is, <see cref="ValueUnit"/> is one of the defined units other
    /// than <see cref="GesQuantityUnit.UnitNone"/>.
    /// </summary>
    public readonly bool HasUnit => Unit.IsNumericUnit();
    internal readonly bool IsStorageObject => (Flags & StorageObjectFlag) != 0;

    internal readonly GesBytecodeTypeKind NumericKind => Kind is GesBytecodeTypeKind.Boolean or Dice ? Integer : Kind;

    internal readonly string TextValue => ObjectValue as string ?? (ObjectValue as GesTextPayload)?.Text ?? string.Empty;

    /// <summary>
    /// Gets the value's kind, the same type kinds as bytecode casts and checks. Integer and binary64 ranges are both
    /// <see cref="GesBytecodeTypeKind.Range"/>; Records and external values are <see cref="GesBytecodeTypeKind.Custom"/>.
    /// </summary>
    public readonly GesBytecodeTypeKind ValueKind => Kind;

    /// <summary>
    /// Gets the quantity unit of a number, Vector or Point, otherwise <see cref="GesQuantityUnit.UnitNone"/>.
    /// </summary>
    public readonly GesQuantityUnit ValueUnit => Unit;

    /// <summary>
    /// Converts the numeric projection to Int64: an exact integer as stored, a Dice value as its sum, a Boolean as
    /// <c>1</c> or <c>0</c>, and binary64 or Percentage storage truncated toward zero and saturated at the Int64 bounds.
    /// Every other kind gives <c>0</c>.
    /// </summary>
    /// <returns>The integer; the unit is not applied.</returns>
    public readonly long AsInteger() => Kind switch
    {
        GesBytecodeTypeKind.Integer or Dice => IntegerValue,
        Float or Percentage => ToIntegerSaturated(FloatValue),
        GesBytecodeTypeKind.Boolean => IsTrue ? 1 : 0,
        _ => ToIntegerSaturated(AsNumeric)
    };

    /// <summary>
    /// Returns the numeric projection: a number as stored, a Percentage as its ratio, a Dice value as its sum and a
    /// Boolean as <c>1</c> or <c>0</c>. Every other kind, including Text, gives NaN; text parsing belongs to the language
    /// cast.
    /// </summary>
    /// <returns>The binary64 number; the unit is not applied.</returns>
    public readonly double AsNumber() => Kind switch
    {
        GesBytecodeTypeKind.Integer or Dice => IntegerValue,
        Float or Percentage => FloatValue,
        GesBytecodeTypeKind.Boolean => IsTrue ? 1d : 0d,
        _ => AsNumeric
    };

    /// <summary>
    /// Applies the portable Boolean conversion: a Boolean as stored; a number or Percentage when nonzero; a Vector or
    /// Point when a coordinate is nonzero; Text when it is <c>1</c> or ASCII case-insensitive <c>true</c>. Every other
    /// kind gives <see langword="false"/>, including Dice and non-empty collections.
    /// </summary>
    /// <returns>The truth value.</returns>
    public readonly bool AsBoolean() => Kind switch
    {
        GesBytecodeTypeKind.Boolean => IsTrue,
        GesBytecodeTypeKind.Integer => IntegerValue != 0,
        Float or Percentage => FloatValue != 0d,
        Vector or Point when ObjectValue is GesSpatialValue vector => vector.X != 0d || vector.Y != 0d || vector.Z != 0d,
        _ => IsTrue
    };

    /// <summary>
    /// Returns the stored text of a Text value or the name of a Tag without <c>#</c>; every other kind gives the same
    /// language text as <see cref="ToString"/>.
    /// </summary>
    /// <returns>The text.</returns>
    public readonly string AsText() => Kind is GesBytecodeTypeKind.Text or Tag ? TextValue : ToText;

    /// <summary>
    /// Gets the x coordinate of a Vector or Point, or zero for every other kind.
    /// </summary>
    public readonly double X => ObjectValue is GesSpatialValue vector ? vector.X : 0d;

    /// <summary>
    /// Gets the y coordinate of a Vector or Point, or zero for every other kind.
    /// </summary>
    public readonly double Y => ObjectValue is GesSpatialValue vector ? vector.Y : 0d;

    /// <summary>
    /// Gets the z coordinate of a Vector or Point, or zero for every other kind.
    /// </summary>
    public readonly double Z => ObjectValue is GesSpatialValue vector ? vector.Z : 0d;

    /// <summary>
    /// Gets the Unicode scalar or collection count, saturated at Int32.MaxValue; an external value counts its declared
    /// fields without running a getter, also those a materialized map leaves out; scalar values have length zero.
    /// </summary>
    public readonly int Length => (int)Math.Min(CollectionCount, int.MaxValue);

    internal readonly long CollectionCount => ObjectValue switch
    {
        GesTextPayload text => text.Count,
        string text when Kind is not Nothing => text.Length,
        int[] dice => dice.Length,
        byte[] bytes => bytes.Length,
        GesValue[] list => list.Length,
        GesValueMap map => map.Length,
        GesCustomObject record => record.Length,
        GesExternalStorage external => external.Definition.Fields.Count,
        GesIntegerRange range => range.Count,
        GesFloatRange range => range.Count,
        _ => 0,
    };

    /// <summary>
    /// Gets the wrapped Message of a Message value, otherwise <see langword="null"/>.
    /// </summary>
    public readonly GameEventScriptMessage? Message => ObjectValue as GameEventScriptMessage;

    /// <summary>
    /// Gets the wrapped handle of a handle value, otherwise <see langword="null"/>.
    /// </summary>
    public readonly GameEventScript.Api.GesHandle? Handle => ObjectValue as GameEventScript.Api.GesHandle;

    /// <summary>
    /// Gets the message signature of a Handler value, otherwise <see langword="null"/>.
    /// </summary>
    public readonly GesMessageSignature? Handler => ObjectValue as GesMessageSignature;

    /// <summary>
    /// Gets the type reference of a type value, otherwise <see langword="null"/>.
    /// </summary>
    public readonly GesTypeReference? TypeReference => ObjectValue as GesTypeReference;

    /// <summary>
    /// Gets the signatures of a handler set value in their order, otherwise <see langword="null"/>.
    /// </summary>
    public readonly IReadOnlyList<GesMessageSignature>? HandlerSet => ObjectValue as GesHandlerSetValue;

    /// <summary>
    /// Gets the type name of a Record or the definition name of an external value, otherwise <see langword="null"/>.
    /// </summary>
    public readonly string? CustomTypeName => ObjectValue switch
    {
        GesExternalStorage externalValue => externalValue.CustomTypeName,
        GesCustomObject customObject => customObject.TypeName,
        _ => null
    };

    /// <summary>
    /// Returns a read-only view of a List's elements without copying them; every other kind, including Map and Range,
    /// gives an empty slice.
    /// </summary>
    /// <returns>The elements, or <see cref="GesValueSlice.Empty"/>.</returns>
    public readonly GesValueSlice AsList()
        => ObjectValue is GesValue[] source ? new GesValueSlice(source) : GesValueSlice.Empty;

    /// <summary>
    /// Returns the stored entries of a Map or the stored fields of a Record, otherwise <see langword="null"/>; a lazy
    /// Record builds its full map on the first call and keeps it. External field getters are not invoked;
    /// <see cref="MaterializedMap"/> reads them.
    /// </summary>
    /// <returns>The stored entries or fields.</returns>
    public readonly GesValueMap? AsMap() => ObjectValue switch
    {
        GesValueMap map => map,
        GesCustomObject customObject => customObject.Map,
        _ => null
    };

    /// <summary>
    /// Returns the stored entries or fields, or reads every declared field of an external value. Each call runs the
    /// getters again and keeps nothing, so an external value can change between handlers.
    /// </summary>
    /// <returns>The entries or fields, or <see langword="null"/> for every other value.</returns>
    /// <exception cref="GesFatalRuntimeException">Thrown when an external field getter fails.</exception>
    public readonly GesValueMap? MaterializedMap() => (ObjectValue as GesExternalStorage)?.ToMap() ?? AsMap();

    /// <summary>
    /// Reads one declared field of an external value by running only its getter, and applies the declared type.
    /// </summary>
    /// <param name="name">The field name.</param>
    /// <returns>The field, or <see langword="null"/> for an undeclared name, an absent field or a value that is not external.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesFatalRuntimeException">Thrown when the external field getter fails.</exception>
    public readonly GesValue? ReadField(string name)
    {
        _ = name ?? throw new ArgumentNullException(nameof(name));
        return (ObjectValue as GesExternalStorage)?.ReadField(name);
    }

    /// <summary>
    /// Gets the host object of an external value, otherwise <see langword="null"/>; the fastest way to its data.
    /// </summary>
    public readonly IGesExternalValue? ExternalValue => (ObjectValue as GesExternalStorage)?.Value;

    /// <summary>
    /// Gets the source of a lazy Record, otherwise <see langword="null"/>, also after the Record built its full map; the
    /// fastest way back to the data a source holds (specs/PublicApi.md#lazy-records).
    /// </summary>
    public readonly IGesRecordSource? RecordSource => (ObjectValue as GesCustomObject)?.Lazy?.Source;

    /// <summary>
    /// Reads a member by name: the field of a Record, the entry of a Map, or the coordinate <c>x</c>, <c>y</c> or
    /// <c>z</c> of a Vector or Point. A missing name and every other value, including an external value, give
    /// Nothing; external field getters are not invoked, a lazy Record reads only that field, and a stored Nothing reads
    /// like a missing name.
    /// </summary>
    /// <param name="name">The member name.</param>
    /// <returns>The member value, or Nothing.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is <see langword="null"/>.</exception>
    public readonly GesValue this[string name]
    {
        get
        {
            _ = name ?? throw new ArgumentNullException(nameof(name));
            return ObjectValue switch
            {
                GesValueMap map => map.Get(name) ?? default,
                GesCustomObject customObject => customObject.Get(name) ?? default,
                GesSpatialValue spatial when spatial.GetComponent(name) is { } component => GesFloat(component, Unit),
                _ => default
            };
        }
    }

    /// <summary>
    /// Gets the bytes of a Bytes value without copying them.
    /// </summary>
    /// <returns>The stored bytes, or an empty span for other kinds.</returns>
    public readonly ReadOnlySpan<byte> AsBytes() => ObjectValue is byte[] bytes && Kind == Bytes ? bytes : default;

    /// <summary>
    /// Returns a copy of a Dice value's rolls in descending order; every other kind gives an empty array.
    /// </summary>
    /// <returns>A new array the caller owns.</returns>
    public readonly int[] AsDice()
    {
        if (ObjectValue is not int[] rolls)
        {
            return [];
        }

        var result = new int[rolls.Length];
        Array.Copy(rolls, result, rolls.Length);
        return result;
    }

    /// <summary>
    /// Gets the descriptor of an exact Int64 Range, otherwise <see langword="null"/>. Empty ranges, including empty
    /// binary64 inputs, use the canonical empty integer range.
    /// </summary>
    public readonly GesIntegerRange? IntegerRange => ObjectValue as GesIntegerRange;

    /// <summary>
    /// Gets the descriptor of a binary64 Range, otherwise <see langword="null"/>.
    /// </summary>
    public readonly GesFloatRange? FloatRange => ObjectValue as GesFloatRange;

    /// <summary>
    /// Compares strictly and structurally: kinds and units must match, numbers compare by stored integer or binary64
    /// payload, text and keys by ordinal code units, and collections element by element. External values, iterators
    /// and builders compare by identity.
    /// </summary>
    /// <param name="other">The value to compare with.</param>
    /// <returns><see langword="true"/> when both values are equal.</returns>
    public readonly bool Equals(GesValue other) => EqualsValue(in other);

    /// <summary>
    /// Compares with a boxed <see cref="GesValue"/> using <see cref="Equals(GesValue)"/>.
    /// </summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal <see cref="GesValue"/>.</returns>
    public override readonly bool Equals(object? obj) => obj is GesValue other && Equals(other);

    /// <summary>
    /// Computes a hash code from kind, unit and payload, consistent with <see cref="Equals(GesValue)"/>.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override readonly int GetHashCode() => GetValueHashCode();

    /// <summary>
    /// Returns the language text representation: Text unquoted, a Tag with <c>#</c>, numbers with their unit, and
    /// nested Text in collections quoted.
    /// </summary>
    /// <returns>The text representation.</returns>
    public override readonly string ToString() => ToText;

    internal void SetNothing()
    {
        Kind = Nothing;
        Unit = UnitNone;
        Flags = None;
        IntegerValue = 0;
        ObjectValue = null;
    }

    internal void SetBoolean(bool value)
    {
        Kind = GesBytecodeTypeKind.Boolean;
        Flags = IsNumericFlag | HasValueFlag | (value ? IsTrueFlag : IsFalseFlag);
        Unit = UnitNone;
        IntegerValue = value ? 1 : 0;
        ObjectValue = null;
    }

    internal void SetInteger(long value, GesQuantityUnit unit = UnitNone)
    {
        Kind = Integer;
        Flags = IsNumericFlag | HasValueFlag | (value != 0 ? IsTrueFlag : IsFalseFlag);
        Unit = unit;
        IntegerValue = value;
        ObjectValue = null;
    }

    internal void SetFloat(double value, GesQuantityUnit unit = UnitNone)
    {
        if (double.IsNaN(value))
        {
            SetNothing();
            return;
        }

        SetNumber(value, unit);
    }

    // SetFloat of a value that is no NaN.
    internal void SetNumber(double value, GesQuantityUnit unit)
    {
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (Runtime.GesNumber.CanRepresentAsInteger(value))
        {
            var intValue = (long)value;
            Kind = Integer;
            Flags = IsNumericFlag | HasValueFlag | (intValue != 0 ? IsTrueFlag : IsFalseFlag);
            IntegerValue = intValue;
        }
        else
        {
            Kind = Float;
            Flags = IsNumericFlag | HasValueFlag | (value != 0 ? IsTrueFlag : IsFalseFlag);
            FloatValue = value;
        }

        Unit = unit;
        ObjectValue = null;
    }

    internal void SetPercentage(double ratio)
    {
        if (double.IsNaN(ratio))
        {
            SetNothing();
            return;
        }
        ratio = Runtime.GesNumber.CanonicalizeZero(ratio);
        if (double.IsFinite(ratio))
        {
            Kind = Percentage;
            Flags = IsNumericFlag | HasValueFlag | (ratio != 0 ? IsTrueFlag : IsFalseFlag);
        }
        else
        {
            Kind = Float;
            Flags = IsNumericFlag | IsTrueFlag | HasValueFlag;
        }

        Unit = UnitNone;
        FloatValue = ratio;
        ObjectValue = null;
    }

    internal void SetText(string text)
        => SetText(text, GameEventScript.Syntax.GesText.CountScalars(text));

    internal void SetText(string text, int scalarCount)
    {
        Kind = Text;
        Flags = StorageObjectFlag |
                (text.Length == 0 ? None : HasValueFlag) |
                (GameEventScript.Syntax.GesText.EqualsAsciiIgnoreCase(text, "true") || text == "1" ? IsTrueFlag : IsFalseFlag);
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = scalarCount == text.Length ? text : new GesTextPayload(text, scalarCount);
    }

    // The text is a checked tag name, or a string constant of a Program, whose tag names are not validated: without a word
    // such a text is compared itself.
    internal void SetTag(string tag)
    {
        GesNameWord.IsTag(tag, out var word);
        SetTag(tag, word);
    }

    // A Tag keeps its text and, in the numeric word it uses for nothing else, the word of that text (GesNameWord).
    internal void SetTag(string tag, ulong word)
    {
        Kind = Tag;
        Flags = StorageObjectFlag |
                HasValueFlag |
                IsFalseFlag;
        Unit = UnitNone;
        IntegerValue = (long)word;
        ObjectValue = tag;
    }

    // The name of a Tag value.
    internal readonly GesTagName TagName => new(TextValue, (ulong)IntegerValue);

    // Loads a string constant of the linked Program.
    internal void SetConstant(in GesValue value) => this = value;

    // Whether two Tag values have the same text: the word of a short one decides, and different words mean different Tags. It
    // stands apart from EqualsText, so that the JIT's profile of Tags does not make the comparison of Texts a rare case.
    internal readonly bool EqualsTag(in GesValue other)
        => IntegerValue == other.IntegerValue && (IntegerValue > 0 || EqualsText(in other));

    // Whether two Text values, or two Tag values without a packed word, have the same text.
    internal readonly bool EqualsText(in GesValue other)
    {
        // Exact type tests need no runtime call, unlike `is` before the JIT has a profile.
        var left = ObjectValue;
        var right = other.ObjectValue;
        return left is not null && right is not null && left.GetType() == typeof(string) && right.GetType() == typeof(string)
            ? string.Equals((string)left, (string)right)
            : string.Equals(TextValue, other.TextValue);
    }

    // The order of two Text values, or of two Tag values, which is that of their texts; packed words have the same.
    internal readonly int CompareText(in GesValue other)
    {
        if (IntegerValue > 0 && other.IntegerValue > 0) return IntegerValue.CompareTo(other.IntegerValue);
        var left = ObjectValue;
        var right = other.ObjectValue;
        return left is not null && right is not null && left.GetType() == typeof(string) && right.GetType() == typeof(string)
            ? GameEventScript.Syntax.GesText.CompareScalarOrdinal((string)left, (string)right)
            : GameEventScript.Syntax.GesText.CompareScalarOrdinal(TextValue, other.TextValue);
    }

    internal void SetVector(double x, double y, double z, GesQuantityUnit unit = UnitNone)
    {
        if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z))
        {
            SetNothing();
            return;
        }

        x = Runtime.GesNumber.CanonicalizeZero(x);
        y = Runtime.GesNumber.CanonicalizeZero(y);
        z = Runtime.GesNumber.CanonicalizeZero(z);
        Kind = Vector;
        Flags = StorageObjectFlag | HasValueFlag | (x is 0 or double.NaN && y is 0 or double.NaN && z is 0 or double.NaN ? IsFalseFlag : IsTrueFlag);
        Unit = unit;
        IntegerValue = 0;
        ObjectValue = new GesSpatialValue(x, y, z);
    }

    internal void SetVector(GesSpatialValue vector, GesQuantityUnit unit = UnitNone)
        => SetVector(vector.X, vector.Y, vector.Z, unit);

    internal void SetPoint(double x, double y, double z, GesQuantityUnit unit = UnitNone)
    {
        if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(z))
        {
            SetNothing();
            return;
        }

        x = Runtime.GesNumber.CanonicalizeZero(x);
        y = Runtime.GesNumber.CanonicalizeZero(y);
        z = Runtime.GesNumber.CanonicalizeZero(z);
        Kind = Point;
        Flags = StorageObjectFlag | HasValueFlag | (x is 0 or double.NaN && y is 0 or double.NaN && z is 0 or double.NaN ? IsFalseFlag : IsTrueFlag);
        Unit = unit;
        IntegerValue = 0;
        ObjectValue = new GesSpatialValue(x, y, z);
    }

    internal void SetPoint(GesSpatialValue point, GesQuantityUnit unit = UnitNone)
        => SetPoint(point.X, point.Y, point.Z, unit);

    internal void SetDice(int[] values)
    {
        Kind = Dice;
        Flags = values.Length > 0 ? HasValueFlag | StorageObjectFlag | IsNumericFlag : StorageObjectFlag | IsNumericFlag;
        Unit = UnitNone;
        IntegerValue = SumDices(values);
        Array.Sort(values);
        Array.Reverse(values);
        ObjectValue = values;
    }

    // The array is owned by the value and never changed afterwards.
    internal void SetBytes(byte[] bytes)
    {
        Kind = Bytes;
        Flags = bytes.Length > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = bytes;
    }

    // Lists, Maps, Records and Messages keep their nesting depth in the numeric word, which they use for nothing else, so
    // the depth of a new container follows from its items without walking them (specs/HostRuntime.md#value-nesting).
    // HoldsHandleBit of that word marks a container with a handle anywhere inside, so the check for handle refs skips all
    // others without walking them, and HoldsFailureBit one with a failure anywhere inside.
    internal const long HoldsHandleBit = 1L << 62;
    internal const long HoldsFailureBit = 1L << 61;
    internal const long ContainerMarks = HoldsHandleBit | HoldsFailureBit;
    // That word of a container whose items are neither containers, handles nor failures.
    internal const long FlatContainer = 1;

    // Whether another value nests at least as deep and holds a handle or a failure when this one does, so that a container in
    // which the other one replaces this one has the word that follows from both containers' words.
    internal readonly bool NestsWithin(in GesValue other)
        => Kind is not (List or Map or Custom or GesBytecodeTypeKind.Message or GesBytecodeTypeKind.Handle or Nothing)
            || NestingDepth <= other.NestingDepth && (MarkBits & ~other.MarkBits) == 0;

    internal readonly long NestingDepth => Kind is List or Map or Custom or GesBytecodeTypeKind.Message ? IntegerValue & ~ContainerMarks
        : ObjectValue is GesFailure failure ? failure.ContainerWord & ~ContainerMarks : 0;

    // Whether the value is a handle or a container with a handle inside.
    internal readonly bool MayHoldHandle => (MarkBits & HoldsHandleBit) != 0;

    private readonly long MarkBits => Kind switch
    {
        GesBytecodeTypeKind.Handle => HoldsHandleBit,
        List or Map or Custom or GesBytecodeTypeKind.Message => IntegerValue & ContainerMarks,
        Nothing when IntegerValue != 0 => FailureWord & ContainerMarks,
        _ => 0,
    };

    // The word a failure would have as a container: a failure with details is one level above them.
    internal readonly long FailureWord => ObjectValue is GesFailure failure ? failure.ContainerWord : HoldsFailureBit;

    internal static long ContainerDepth(GesValue[] items, bool handleKeys = false)
    {
        // One kind test per item: a container contributes its word's depth and marks, a handle only its mark, and a Nothing with
        // a reason those of its details.
        long deepest = 0;
        var marks = handleKeys ? HoldsHandleBit : 0;
        for (var i = 0; i < items.Length; i++)
        {
            long word;
            switch (items[i].Kind)
            {
                case List or Map or Custom or GesBytecodeTypeKind.Message:
                    word = items[i].IntegerValue;
                    break;
                case GesBytecodeTypeKind.Handle:
                    marks |= HoldsHandleBit;
                    continue;
                case Nothing when items[i].IntegerValue != 0:
                    word = items[i].FailureWord;
                    break;
                default:
                    continue;
            }

            marks |= word;
            word &= ~ContainerMarks;
            if (word > deepest) deepest = word;
        }

        return (deepest + 1) | (marks & ContainerMarks);
    }

    internal void SetList(GesValue[] list)
    {
        Kind = List;
        Flags = list.Length > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = ContainerDepth(list);
        ObjectValue = list;
    }

    internal void SetMap(GesValueMap valueMap)
    {
        Kind = Map;
        Flags = valueMap.Length > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = ContainerDepth(valueMap.ValueList, valueMap.HasHandleKeys);
        ObjectValue = valueMap;
    }

    // A map whose word, the depth and handle bit of ContainerDepth, is known without walking its values.
    internal void SetMap(GesValueMap valueMap, long word)
    {
        Kind = Map;
        Flags = valueMap.Length > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = word;
        ObjectValue = valueMap;
    }

    internal void SetRecord(string typeName, GesValueMap record)
    {
        Kind = Custom;
        Flags = record.Length > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = ContainerDepth(record.ValueList, record.HasHandleKeys);
        ObjectValue = new GesCustomObject(typeName, record);
    }

    internal void SetExternal(IGesExternalValue value)
    {
        var externalValue = new GesExternalStorage(value);
        Kind = Custom;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = externalValue;
    }

    internal void SetIntegerRange(long from, long to, long step)
    {
        Kind = GesBytecodeTypeKind.Range;
        Unit = UnitNone;
        if (step == 0 || (step > 0 && from > to) || (step < 0 && from < to))
        {
            ObjectValue = _emptyValueRangeInteger;
            IntegerValue = 0;
        }
        else
        {
            ObjectValue = new GesIntegerRange(from, to, step);
            IntegerValue = 0;
        }

        Flags = CollectionCount > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
    }

    internal void SetFloatRange(double from, double to, double step)
    {
        if (!(double.IsFinite(from) && double.IsFinite(to) && double.IsFinite(step)))
        {
            SetNothing();
            return;
        }

        if (Runtime.GesNumber.CanRepresentAsInteger(from) && Runtime.GesNumber.CanRepresentAsInteger(to) && Runtime.GesNumber.CanRepresentAsInteger(step))
        {
            SetIntegerRange((long)from, (long)to, (long)step);
            return;
        }
        from = Runtime.GesNumber.CanonicalizeZero(from);
        to = Runtime.GesNumber.CanonicalizeZero(to);
        step = Runtime.GesNumber.CanonicalizeZero(step);
        Kind = GesBytecodeTypeKind.Range;
        Unit = UnitNone;
        if (step == 0 || (step > 0 && from > to) || (step < 0 && from < to))
        {
            ObjectValue = _emptyValueRangeInteger;
            IntegerValue = 0;
        }
        else
        {
            ObjectValue = new GesFloatRange(from, to, step);
            IntegerValue = 0;
        }

        Flags = CollectionCount > 0 ? StorageObjectFlag | HasValueFlag : StorageObjectFlag;
    }

    private static GesIntegerRange _emptyValueRangeInteger = new(0, 0, 0);

    internal void SetHandler(GesMessageSignature handler)
    {
        Kind = GesBytecodeTypeKind.Handler;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = handler;
    }

    internal void SetTypeReference(GesTypeReference reference)
    {
        Kind = GesBytecodeTypeKind.Type;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = reference;
    }

    internal void SetHandlerSet(GesHandlerSetValue set)
    {
        Kind = GesBytecodeTypeKind.HandlerSet;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = set;
    }

    internal void SetHandle(GameEventScript.Api.GesHandle handle)
    {
        Kind = GesBytecodeTypeKind.Handle;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = handle;
    }

    internal void SetMessage(GameEventScriptMessage message)
    {
        Kind = GesBytecodeTypeKind.Message;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = message.Arguments.ContainerWord;
        ObjectValue = message;
    }

    internal void SetSeries(GesSeriesValue series)
    {
        Kind = Series;
        Flags = StorageObjectFlag | HasValueFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = series;
    }

    internal void SetIterator(IGesIterator value)
    {
        Kind = Iterator;
        Flags = StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = value;
    }

    internal void SetListBuilder(object listBuilder)
    {
        Kind = ListBuilder;
        Flags = StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = listBuilder;
    }

    internal void SetMapBuilder(object mapBuilder)
    {
        Kind = MapBuilder;
        Flags = StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = mapBuilder;
    }

    internal void SetDistinctBuilder(object distinctBuilder)
    {
        Kind = DistinctBuilder;
        Flags = StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = distinctBuilder;
    }

    internal void SetGroupBuilder(object groupBuilder)
    {
        Kind = GroupBuilder;
        Flags = StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = groupBuilder;
    }

    internal void SetOrderBuilder(object orderBuilder)
    {
        Kind = OrderBuilder;
        Flags = StorageObjectFlag;
        Unit = UnitNone;
        IntegerValue = 0;
        ObjectValue = orderBuilder;
    }

    // The number of a numeric, Boolean or Dice value and NaN for others; AsNumber() is its public form.
    internal readonly double AsNumeric => Kind switch
    {
        Integer => IntegerValue,
        Float or Percentage => FloatValue,
        GesBytecodeTypeKind.Boolean => IsTrue ? 1d : 0d,
        Dice => IntegerValue,
        _ => double.NaN,
    };
    private static long SumDices(int[] values)
    {
        long sum = 0;
        foreach (var value in values) sum += value;
        return sum;
    }

    private static long ToIntegerSaturated(double number) => Runtime.GesNumber.ToIntegerSaturated(number);
    internal GesNumericWithUnit AsNumericWithUnit()
        => new(AsNumeric, Unit);

    // The frequent kinds stand apart from the other ones, whose method has to clear a larger frame first.
    // Whether both hold the very same data, in the same objects; equal values may be no identical ones.
    internal readonly bool IsIdentical(in GesValue other)
        => IntegerValue == other.IntegerValue && ReferenceEquals(ObjectValue, other.ObjectValue) && Kind == other.Kind && Unit == other.Unit;

    internal readonly bool EqualsValue(in GesValue other)
    {
        if (Unit != other.Unit || Kind != other.Kind) return false;
        if (Kind == Text) return EqualsText(in other);
        if (Kind == Tag) return EqualsTag(in other);
        return Kind == Integer ? IntegerValue == other.IntegerValue : EqualsOther(in other);
    }

    private readonly bool EqualsOther(in GesValue other)
    {
        switch (Kind)
        {
            // The reason of a failure never counts (specs/Language.md#failures).
            case Nothing:
                return true;
            case Float or Percentage:
                return FloatValue.Equals(other.FloatValue);
            case GesBytecodeTypeKind.Boolean:
                return IsTrue == other.IsTrue;
            case Vector or Point when ObjectValue is GesSpatialValue left && other.ObjectValue is GesSpatialValue right:
                return left.X.Equals(right.X) && left.Y.Equals(right.Y) && left.Z.Equals(right.Z);
            case Bytes when ObjectValue is byte[] left && other.ObjectValue is byte[] right:
                return left.AsSpan().SequenceEqual(right);
            case Dice when ObjectValue is int[] left && other.ObjectValue is int[] right:
                if (left.Length != right.Length) return false;
                for (var i = 0; i < left.Length; i++)
                {
                    if (left[i] != right[i]) return false;
                }

                return true;
            case List when ObjectValue is GesValue[] left && other.ObjectValue is GesValue[] right:
                if (left.Length != right.Length) return false;
                for (var i = 0; i < left.Length; i++)
                {
                    if (!left[i].EqualsValue(in right[i])) return false;
                }

                return true;
            case Map when ObjectValue is GesValueMap left && other.ObjectValue is GesValueMap right:
                if (left.Length != right.Length) return false;
                for (var i = 0; i < left.Length; i++)
                {
                    if (!left.KeyEquals(i, right, i)) return false;
                    var leftValue = left.ValueAt(i);
                    var rightValue = right.ValueAt(i);
                    if (!leftValue.EqualsValue(in rightValue)) return false;
                }

                return true;
            case Custom when ObjectValue is GesCustomObject leftCustom && other.ObjectValue is GesCustomObject rightCustom:
                if (!string.Equals(leftCustom.TypeName, rightCustom.TypeName, StringComparison.Ordinal)) return false;
                var customLeftMap = leftCustom.Map;
                var customRightMap = rightCustom.Map;
                if (customLeftMap.Length != customRightMap.Length) return false;
                var handleKeys = customLeftMap.HasHandleKeys || customRightMap.HasHandleKeys;
                for (var i = 0; i < customLeftMap.Length; i++)
                {
                    if (!(handleKeys ? customLeftMap.KeyEquals(i, customRightMap, i) : string.Equals(customLeftMap.KeyAt(i), customRightMap.KeyAt(i), StringComparison.Ordinal))) return false;
                    var leftValue = customLeftMap.ValueAt(i);
                    var rightValue = customRightMap.ValueAt(i);
                    if (!leftValue.EqualsValue(in rightValue)) return false;
                }

                return true;
            case GesBytecodeTypeKind.Range when ObjectValue is GesIntegerRange left && other.ObjectValue is GesIntegerRange right:
                return left.From == right.From && left.To == right.To && left.Step == right.Step;
            case GesBytecodeTypeKind.Range when ObjectValue is GesFloatRange left && other.ObjectValue is GesFloatRange right:
                return left.From.Equals(right.From) && left.To.Equals(right.To) && left.Step.Equals(right.Step);
            case GesBytecodeTypeKind.Handler when ObjectValue is GesMessageSignature left && other.ObjectValue is GesMessageSignature right:
                return left.Equals(right);
            case GesBytecodeTypeKind.Type when ObjectValue is GesTypeReference left && other.ObjectValue is GesTypeReference right:
                return left.Equals(right);
            case GesBytecodeTypeKind.HandlerSet when ObjectValue is GesHandlerSetValue left && other.ObjectValue is GesHandlerSetValue right:
                return left.Equals(right);
            case GesBytecodeTypeKind.Message when ObjectValue is GameEventScriptMessage left && other.ObjectValue is GameEventScriptMessage right:
                return left.Equals(right);
            case GesBytecodeTypeKind.Handle when ObjectValue is GameEventScript.Api.GesHandle left && other.ObjectValue is GameEventScript.Api.GesHandle right:
                return left.Equals(right);
            case Series when ObjectValue is GesSeriesValue left && other.ObjectValue is GesSeriesValue right:
                return string.Equals(left.SignatureId, right.SignatureId, StringComparison.Ordinal) && left.Offset == right.Offset;
            case >= GesBytecodeTypeKind.Instant and <= GesBytecodeTypeKind.Duration:
                return TemporalEquals(in other);
            case Custom when ObjectValue is GesExternalStorage left && other.ObjectValue is GesExternalStorage right:
                return left.EqualsStorage(right);
            default:
                return ReferenceEquals(ObjectValue, other.ObjectValue);
        }
    }

    // Texts and Tags stand apart from the other kinds, whose method keeps the state of a longer hash.
    internal readonly int GetValueHashCode()
        => Kind is Text or Tag
            ? HashCode.Combine(Kind, IntegerValue == 0 ? TextValue.GetHashCode() : IntegerValue.GetHashCode())
            : GetOtherHashCode();

    private readonly int GetOtherHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(Unit);
        switch (Kind)
        {
            case Nothing:
                break;
            case Integer:
                hash.Add(IntegerValue);
                break;
            case Float or Percentage:
                hash.Add(FloatValue);
                break;
            case GesBytecodeTypeKind.Boolean:
                hash.Add(IsTrue);
                break;
            case Vector or Point when ObjectValue is GesSpatialValue vector:
                hash.Add(vector.X);
                hash.Add(vector.Y);
                hash.Add(vector.Z);
                break;
            case Bytes when ObjectValue is byte[] bytes:
                for (var i = 0; i < bytes.Length; i++) hash.Add(bytes[i]);
                break;
            case Dice when ObjectValue is int[] dice:
                for (var i = 0; i < dice.Length; i++) hash.Add(dice[i]);
                break;
            case List when ObjectValue is GesValue[] list:
                for (var i = 0; i < list.Length; i++) hash.Add(list[i].GetValueHashCode());
                break;
            case Map when ObjectValue is GesValueMap map:
                for (var i = 0; i < map.Length; i++)
                {
                    map.AddKeyHash(ref hash, i);
                    var value = map.ValueAt(i);
                    hash.Add(value.GetValueHashCode());
                }

                break;
            case Custom when ObjectValue is GesCustomObject custom:
                hash.Add(custom.TypeName, StringComparer.Ordinal);
                var customMap = custom.Map;
                for (var i = 0; i < customMap.Length; i++)
                {
                    customMap.AddKeyHash(ref hash, i);
                    var value = customMap.ValueAt(i);
                    hash.Add(value.GetValueHashCode());
                }

                break;
            case GesBytecodeTypeKind.Range when ObjectValue is GesIntegerRange range:
                hash.Add(range.From);
                hash.Add(range.To);
                hash.Add(range.Step);
                break;
            case GesBytecodeTypeKind.Range when ObjectValue is GesFloatRange range:
                hash.Add(range.From);
                hash.Add(range.To);
                hash.Add(range.Step);
                break;
            case GesBytecodeTypeKind.Handler when ObjectValue is GesMessageSignature signature:
                hash.Add(signature);
                break;
            case GesBytecodeTypeKind.Type when ObjectValue is GesTypeReference reference:
                hash.Add(reference);
                break;
            case GesBytecodeTypeKind.HandlerSet when ObjectValue is GesHandlerSetValue set:
                hash.Add(set);
                break;
            case GesBytecodeTypeKind.Message when ObjectValue is GameEventScriptMessage message:
                hash.Add(message);
                break;
            case GesBytecodeTypeKind.Handle when ObjectValue is GameEventScript.Api.GesHandle handle:
                hash.Add(handle);
                break;
            case Series when ObjectValue is GesSeriesValue series:
                hash.Add(series.SignatureId, StringComparer.Ordinal);
                hash.Add(series.Offset);
                break;
            case >= GesBytecodeTypeKind.Instant and <= GesBytecodeTypeKind.Duration:
                hash.Add(IntegerValue);
                hash.Add(DurationMonths);
                hash.Add(DurationDays);
                break;
            case Custom when ObjectValue is GesExternalStorage external:
                hash.Add(external.ContentHash);
                break;
            default:
                hash.Add(ObjectValue);
                break;
        }

        return hash.ToHashCode();
    }

    internal IGesIterator? CreateIterator()
    {
        switch (Kind)
        {
            case GesBytecodeTypeKind.Range when ObjectValue is GesIntegerRange range:
                return new GesIntegerRangeIterator(range.From, range.To, range.Step);
            case GesBytecodeTypeKind.Range when ObjectValue is GesFloatRange range:
                return new GesFloatRangeIterator(range.From, range.To, range.Step);
            case List when ObjectValue is GesValue[] list:
                return new GesListIterator(list);
            case Dice when ObjectValue is int[] dices:
                return new GesIntIterator(dices);
            case Bytes when ObjectValue is byte[] bytes:
                return new GesBytesIterator(bytes);
            case GesBytecodeTypeKind.HandlerSet when ObjectValue is GesHandlerSetValue set:
                return new GesHandlerSetIterator(set);
            case Map when ObjectValue is GesValueMap map:
                return new GesListIterator(map.ValueList);
            case Custom when ObjectValue is GesCustomObject custom:
                return new GesListIterator(custom.Map.ValueList);
            case Vector or Point when ObjectValue is GesSpatialValue vp:
                return new GesTripletIterator(vp);
            case Text or Tag:
                return new GesStringIterator(TextValue);
            case Series:
            default:
                return null;
        }
    }

    internal readonly string ToText => Kind switch
    {
        Nothing => "nothing",
        Integer => FormatNumber(IntegerValue, Unit),
        Float => FormatNumber(FloatValue, Unit),
        Percentage => GesTextNumberCast.FormatPercentage(FloatValue),
        GesBytecodeTypeKind.Boolean => IsTrue ? "true" : "false",
        Text => TextValue,
        Tag => "#" + TextValue,
        Vector when ObjectValue is GesSpatialValue vector => FormatTriplet(":Vector", vector, Unit),
        Point when ObjectValue is GesSpatialValue point => FormatTriplet(":Point", point, Unit),
        Dice when ObjectValue is int[] dice => FormatDice(dice),
        Bytes when ObjectValue is byte[] bytes => GesBytesText.Format(bytes),
        List when ObjectValue is GesValue[] list => FormatList(list),
        Map when ObjectValue is GesValueMap map => FormatMap(map),
        Custom when ObjectValue is GesCustomObject custom => FormatRecord(custom.TypeName, custom.Map),
        GesBytecodeTypeKind.Range when ObjectValue is GesIntegerRange range => FormatRange(range.From, range.To, range.Step),
        GesBytecodeTypeKind.Range when ObjectValue is GesFloatRange range => FormatRange(range.From, range.To, range.Step),
        Series when ObjectValue is GesSeriesValue series => $":Series({series.SignatureId}, offset: {series.Offset.ToString(CultureInfo.InvariantCulture)})",
        GesBytecodeTypeKind.Handler when ObjectValue is GesMessageSignature signature => $":Handler({signature.SignatureId.Replace(",", ", ")})",
        GesBytecodeTypeKind.Type when ObjectValue is GesTypeReference reference => $":Type({reference.Text})",
        GesBytecodeTypeKind.HandlerSet when ObjectValue is GesHandlerSetValue set => set.Text,
        GesBytecodeTypeKind.Message when ObjectValue is GameEventScriptMessage message => FormatMessage(message),
        GesBytecodeTypeKind.Handle when ObjectValue is GameEventScript.Api.GesHandle handle => handle.ToString(),
        >= GesBytecodeTypeKind.Instant and <= GesBytecodeTypeKind.Duration => TemporalText,
        _ => Kind.ToString()
    };

    private static string FormatNumber(long value, GesQuantityUnit unit) => GesTextNumberCast.Format(value, unit);
    private static string FormatNumber(double value, GesQuantityUnit unit) => GesTextNumberCast.Format(value, unit);
    private static string FormatTriplet(string typeName, GesSpatialValue triplet, GesQuantityUnit unit)
        => $"{typeName}(x: {FormatNumber(triplet.X, unit)}, y: {FormatNumber(triplet.Y, unit)}, z: {FormatNumber(triplet.Z, unit)})";
    private static string FormatDice(int[] dice)
    {
        if (dice.Length == 0) return ":Dice[]";

        var builder = new StringBuilder(":Dice[");
        for (var i = 0; i < dice.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.Append(dice[i].ToString(CultureInfo.InvariantCulture));
        }

        builder.Append(']');
        return builder.ToString();
    }
    private static void AppendNestedText(StringBuilder builder, in GesValue value)
    {
        if (value.Kind == Text) GesTextLiteralReader.AppendQuoted(builder, value.TextValue);
        else builder.Append(value.ToText);
    }
    private static string FormatList(GesValue[] list)
    {
        var builder = new StringBuilder("[");
        for (var i = 0; i < list.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            AppendNestedText(builder, in list[i]);
        }

        builder.Append(']');
        return builder.ToString();
    }
    private static string FormatMap(GesValueMap valueMap)
    {
        var builder = new StringBuilder(valueMap.Length == 0 ? "[:" : "[");
        var first = true;
        for (var i = 0; i < valueMap.Length; i++)
        {
            if (!first) builder.Append(", ");
            first = false;
            var key = valueMap.KeyAt(i);
            if (valueMap.HandleKey(i) is not null || GameEventScript.Syntax.GesText.IsFieldName(key)) builder.Append(key);
            else GesTextLiteralReader.AppendQuoted(builder, key);
            builder.Append(": ");
            GesValue tempQualifier = valueMap.ValueAt(i);
            AppendNestedText(builder, in tempQualifier);
        }

        builder.Append(']');
        return builder.ToString();
    }
    private static string FormatRecord(string name, GesValueMap fields)
    {
        var builder = new StringBuilder(":Record(");
        GesTextLiteralReader.AppendQuoted(builder, name);
        return builder.Append(", ").Append(FormatMap(fields)).Append(')').ToString();
    }
    private static string FormatMessage(GameEventScriptMessage message)
    {
        var builder = new StringBuilder(":Message(").Append(message.Name).Append('(');
        for (var i = 0; i < message.Arguments.Count; i++)
        {
            if (i > 0) builder.Append(", ");
            var name = message.Arguments.NameAt(i);
            if (name != "_") builder.Append(name).Append(": ");
            AppendNestedText(builder, message.Arguments[i]);
        }
        builder.Append(')');
        for (var i = 0; i < message.Tags.Count; i++) builder.Append(i == 0 ? " with #" : ", #").Append(message.Tags[i]);
        return builder.Append(')').ToString();
    }
    private static string FormatRange(long from, long to, long step)
        => $":Range(from: {from.ToString(CultureInfo.InvariantCulture)}, to: {to.ToString(CultureInfo.InvariantCulture)}, step: {step.ToString(CultureInfo.InvariantCulture)})";
    private static string FormatRange(double from, double to, double step)
        => $":Range(from: {FormatRangeComponent(from)}, to: {FormatRangeComponent(to)}, step: {FormatRangeComponent(step)})";
    private static string FormatRangeComponent(double value)
        => Runtime.GesNumber.FormatCanonicalFloat(value);
}
