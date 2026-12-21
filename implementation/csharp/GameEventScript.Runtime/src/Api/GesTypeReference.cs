// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// The namespace a <see cref="GesTypeReference"/> names.
/// </summary>
public enum GesTypeReferenceKind : byte
{
    /// <summary>
    /// A built-in type such as <c>:Number</c>, <c>:Quantity(m)</c> or <c>:List</c>.
    /// </summary>
    BuiltIn,
    /// <summary>
    /// A record, schema or external type such as <c>:Unit</c>.
    /// </summary>
    Custom,
    /// <summary>
    /// A handle type such as <c>@Drone</c> or the projected handle type <c>@Drone(:DroneView)</c>.
    /// </summary>
    Handle,
    /// <summary>
    /// A List type of an element type with an optional bound, such as <c>:List(:Actor) max 3</c>; a plain <c>:List</c> is
    /// <see cref="BuiltIn"/>.
    /// </summary>
    List
}

/// <summary>
/// An immutable reference to a type, the content of a <c>:Type</c> value. Its text is the type reference as source
/// writes it: <c>:Number</c>, <c>:Quantity(m)</c>, <c>:Unit</c>, <c>@Drone</c> or <c>@Drone(:DroneView)</c>, or a List type that
/// documents and <c>parse</c> read, such as <c>:List(:Actor) max 3</c>. Two references are equal when their canonical texts are
/// equal.
/// </summary>
public sealed class GesTypeReference : IEquatable<GesTypeReference>
{
    private static readonly Dictionary<string, GesTypeReference> BuiltIns = CreateBuiltIns();
    // One shared reference per UnitId; the six-bit unit field bounds the ids.
    private static readonly GesTypeReference?[] Quantities = new GesTypeReference?[64];

    private GesTypeReference(GesTypeReferenceKind kind, string name, GesQuantityUnit unit, string? projection, string text)
    {
        Kind = kind;
        Name = name;
        Unit = unit;
        Projection = projection;
        Text = text;
    }

    private GesTypeReference(GesTypeReference element, long? max, bool exact, string text)
        : this(GesTypeReferenceKind.List, "List", GesQuantityUnit.UnitNone, null, text)
    {
        Element = element;
        Max = max;
        IsExact = exact;
    }

    /// <summary>
    /// Gets the namespace the reference names.
    /// </summary>
    public GesTypeReferenceKind Kind { get; }

    /// <summary>
    /// Gets the type name without its <c>:</c> or <c>@</c>, such as <c>Number</c>, <c>Quantity</c>, <c>Unit</c> or <c>Drone</c>.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the unit of a <c>:Quantity(unit)</c> reference; <see cref="GesQuantityUnit.UnitNone"/> for every other reference,
    /// since <c>:Quantity(none)</c> is <c>:Number</c>.
    /// </summary>
    public GesQuantityUnit Unit { get; }

    /// <summary>
    /// Gets the projection of a projected handle type, such as <c>DroneView</c> for <c>@Drone(:DroneView)</c>, otherwise
    /// <see langword="null"/>.
    /// </summary>
    public string? Projection { get; }

    /// <summary>
    /// Gets the element type of a <see cref="GesTypeReferenceKind.List"/> reference, such as <c>:Actor</c> for
    /// <c>:List(:Actor) max 3</c>, otherwise <see langword="null"/>.
    /// </summary>
    public GesTypeReference? Element { get; }

    /// <summary>
    /// Gets the bound of a <see cref="GesTypeReferenceKind.List"/> reference, the <c>n</c> of <c>max n</c> or <c>exactly n</c>;
    /// <see langword="null"/> without one and for every other reference.
    /// </summary>
    public long? Max { get; }

    /// <summary>
    /// Gets whether a <see cref="GesTypeReferenceKind.List"/> reference is fixed, written <c>exactly n</c>: it holds exactly
    /// <see cref="Max"/> elements.
    /// </summary>
    public bool IsExact { get; }

    /// <summary>
    /// Gets the canonical text, which <see cref="Parse"/> reads back: a quantity writes its canonical unit symbol.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Reads a type reference from its text. Built-in names are case-sensitive; a quantity accepts every unit spelling of
    /// <c>:Quantity(unit)</c>, and <c>:Quantity(none)</c> reads as <c>:Number</c>. Only a List type contains whitespace: spaces
    /// or tabs inside its parentheses and around <c>max</c> or <c>exactly</c>, whose bound is a positive decimal integer below
    /// 10^12 without a leading zero; List types nest at most 32 deep.
    /// </summary>
    /// <param name="text">The reference text, such as <c>:Quantity(m/s)</c>, <c>@Drone(:DroneView)</c> or <c>:List(:Actor) max 3</c>.</param>
    /// <returns>The reference.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="text"/> is <see langword="null"/> or no type reference.</exception>
    public static GesTypeReference Parse(string text)
    {
        if (text is not null && GesTypeReferenceText.Parse(text) is { } parts) return FromParts(parts);
        throw new ArgumentException("A type reference is ':Name', ':Quantity(unit)', '@Name', '@Name(:Projection)' with a built-in, record, schema or handle type name, or ':List(reference)' with an optional 'max n' or 'exactly n'.", nameof(text));
    }

    /// <inheritdoc />
    public bool Equals(GesTypeReference? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GesTypeReference other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Text);

    /// <summary>
    /// Returns the canonical text.
    /// </summary>
    /// <returns>The same text as <see cref="Text"/>.</returns>
    public override string ToString() => Text;

    // The shared instance of a built-in type without a unit, such as `Number`.
    internal static GesTypeReference BuiltIn(string name) => BuiltIns[name];

    // The shared instance of `:Quantity(unit)`, or `:Number` without a unit.
    internal static GesTypeReference Quantity(GesQuantityUnit unit)
    {
        if (unit == GesQuantityUnit.UnitNone) return BuiltIns["Number"];
        var index = (int)unit;
        return Quantities[index] ??= new GesTypeReference(GesTypeReferenceKind.BuiltIn, "Quantity", unit, null, ":Quantity(" + unit.ToSuffix() + ")");
    }

    internal static GesTypeReference Custom(string name) => new(GesTypeReferenceKind.Custom, name, GesQuantityUnit.UnitNone, null, ":" + name);

    internal static GesTypeReference HandleType(string name, string? projection)
        => new(GesTypeReferenceKind.Handle, name, GesQuantityUnit.UnitNone, projection, projection is null ? "@" + name : "@" + name + "(:" + projection + ")");

    internal static GesTypeReference FromParts(GesTypeReferenceParts parts) => parts.Category switch
    {
        GesTypeReferenceCategory.BuiltIn => parts.Name == "Quantity" ? Quantity(parts.Unit) : BuiltIn(parts.Name),
        GesTypeReferenceCategory.Custom => Custom(parts.Name),
        GesTypeReferenceCategory.List => new GesTypeReference(FromParts(parts.Element!.Value), parts.Max, parts.Exact, parts.Text),
        _ => HandleType(parts.Name, parts.Projection)
    };

    private static Dictionary<string, GesTypeReference> CreateBuiltIns()
    {
        var result = new Dictionary<string, GesTypeReference>(StringComparer.Ordinal);
        foreach (var name in new[] { "Boolean", "Number", "Percentage", "Vector", "Point", "Series", "Range", "Message", "Handler", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Type", "Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth", "Duration" })
            result.Add(name, new GesTypeReference(GesTypeReferenceKind.BuiltIn, name, GesQuantityUnit.UnitNone, null, ":" + name));
        return result;
    }
}
