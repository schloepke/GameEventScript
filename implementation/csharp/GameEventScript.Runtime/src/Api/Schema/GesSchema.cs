// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>The kinds of declarations that have a hash and can be bound.</summary>
public enum GesSchemaKind : byte
{
    /// <summary>A schema.</summary>
    Schema,

    /// <summary>A message.</summary>
    Message,

    /// <summary>A message set.</summary>
    Messages
}

/// <summary>The kinds of a field's default.</summary>
public enum GesSchemaDefaultKind : byte
{
    /// <summary>A number of a numeric field, in base units; a Percentage holds its ratio.</summary>
    Number,
    /// <summary><c>true</c> or <c>false</c> of a Boolean field.</summary>
    Boolean,
    /// <summary>A tag of a Tag field.</summary>
    Tag,
    /// <summary>A sibling field of the same type, whose value the field takes.</summary>
    Field,
    /// <summary>A record literal of a field whose type is a schema: the fields it names, each other field taking its own
    /// default.</summary>
    Record,
    /// <summary>The empty value of a Map field, written <c>[:]</c>, or of a List field, written <c>[]</c>.</summary>
    Empty,
    /// <summary>A text literal of a Text field, such as <c>"17:00"</c> or <c>""</c>, or of a date and time field, kept as its
    /// canonical text, such as <c>17:00</c> for <c>'1700'</c>.</summary>
    Text
}

/// <summary>The value a field takes when a value or document leaves it out, declared with <c>default</c>; the wire always
/// carries the field.</summary>
public sealed class GesSchemaDefaultInfo
{
    internal GesSchemaDefaultInfo(GesResolvedDefault fallback)
    {
        Kind = fallback.Kind;
        if (fallback.Kind == GesSchemaDefaultKind.Number) Number = new GesSchemaBound(new GesResolvedValue { Value = fallback.Value });
        Boolean = fallback.Boolean;
        Name = fallback.Name;
        var entries = new GesSchemaDefaultEntryInfo[fallback.Entries.Length];
        for (var index = 0; index < entries.Length; index++) entries[index] = new GesSchemaDefaultEntryInfo(fallback.Entries[index]);
        Entries = new GesReadOnlyArray<GesSchemaDefaultEntryInfo>(entries);
    }

    /// <summary>Gets the kind of default.</summary>
    public GesSchemaDefaultKind Kind { get; }

    /// <summary>Gets the exact number in base units of a <see cref="GesSchemaDefaultKind.Number"/> default.</summary>
    public GesSchemaBound? Number { get; }

    /// <summary>Gets the value of a <see cref="GesSchemaDefaultKind.Boolean"/> default.</summary>
    public bool Boolean { get; }

    /// <summary>Gets the tag without <c>#</c> of a <see cref="GesSchemaDefaultKind.Tag"/> default, the sibling field of a
    /// <see cref="GesSchemaDefaultKind.Field"/> default, the text of a <see cref="GesSchemaDefaultKind.Text"/> default, or an
    /// empty string.</summary>
    public string Name { get; }

    /// <summary>Gets the fields a <see cref="GesSchemaDefaultKind.Record"/> default names, in the field order of its schema;
    /// empty for <c>[:]</c> and every other kind.</summary>
    public GesReadOnlyArray<GesSchemaDefaultEntryInfo> Entries { get; }
}

/// <summary>A field that a record literal default names, with its value.</summary>
public sealed class GesSchemaDefaultEntryInfo
{
    internal GesSchemaDefaultEntryInfo(GesResolvedRecordEntry entry)
    {
        Name = entry.Field.Name;
        Value = new GesSchemaDefaultInfo(entry.Value);
    }

    /// <summary>Gets the name of the field in the record's schema.</summary>
    public string Name { get; }

    /// <summary>Gets the value: a <see cref="GesSchemaDefaultKind.Number"/>, <see cref="GesSchemaDefaultKind.Boolean"/>,
    /// <see cref="GesSchemaDefaultKind.Tag"/>, <see cref="GesSchemaDefaultKind.Text"/> or nested
    /// <see cref="GesSchemaDefaultKind.Record"/> default.</summary>
    public GesSchemaDefaultInfo Value { get; }
}

/// <summary>The fields a schema takes from another with <c>with</c>.</summary>
public sealed class GesSchemaTakeInfo
{
    internal GesSchemaTakeInfo(GesSchema schema, bool allOptional, string[] without)
    {
        Schema = schema;
        IsAllOptional = allOptional;
        Without = new GesReadOnlyArray<string>(without);
    }

    /// <summary>Gets the schema whose fields are taken.</summary>
    public GesSchema Schema { get; }

    /// <summary>Gets whether <c>all optional</c> makes every taken field optional and drops its default.</summary>
    public bool IsAllOptional { get; }

    /// <summary>Gets the fields that <c>without</c> leaves out, in written order.</summary>
    public GesReadOnlyArray<string> Without { get; }

    /// <summary>Gets whether the fields are taken unchanged, so that generated models take the schema's protocol or
    /// interface.</summary>
    public bool IsUnchanged => !IsAllOptional && Without.Count == 0;
}

/// <summary>A bound, step or delta range: a parameter or an exact decimal.</summary>
public readonly struct GesSchemaBound
{
    private readonly string? _parameter;

    internal GesSchemaBound(GesResolvedValue value)
    {
        _parameter = value.Parameter;
        Significand = value.Value.Significand;
        Exponent = value.Value.Exponent;
    }

    /// <summary>Gets the parameter's name, or an empty text for an exact decimal.</summary>
    public string Parameter => _parameter ?? "";

    /// <summary>Gets whether the value comes from a parameter at binding.</summary>
    public bool IsParameter => Parameter.Length > 0;

    /// <summary>Gets the significand of the exact decimal, without trailing zeros.</summary>
    public long Significand { get; }

    /// <summary>Gets the decimal exponent of the exact decimal.</summary>
    public int Exponent { get; }

    /// <summary>Converts the exact decimal to the closest Binary64.</summary>
    /// <returns>The value, or null for a parameter.</returns>
    public double? ToDouble() => IsParameter ? null : double.Parse(Significand.ToString(CultureInfo.InvariantCulture) + "e" + Exponent.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}

/// <summary>The limits of a numeric axis of a Point, Vector, Box, Poly or Disc, or of the radius of a Disc.</summary>
public sealed class GesSchemaAxisInfo
{
    internal GesSchemaAxisInfo(GesResolvedAxis axis)
    {
        Name = axis.Axis;
        var constraints = axis.Constraints;
        IsInteger = constraints.Integer;
        IsWrapping = constraints.Wrapping;
        Lower = GesSchemaType.BoundOf(constraints.Lower);
        Upper = GesSchemaType.BoundOf(constraints.Upper);
        Step = GesSchemaType.BoundOf(constraints.Step);
        Delta = GesSchemaType.BoundOf(constraints.Delta);
    }

    /// <summary>Gets the axis: <c>x</c>, <c>y</c> or <c>z</c>, or <c>radius</c> for the radius of a Disc.</summary>
    public string Name { get; }

    /// <summary>Gets whether the axis holds whole numbers.</summary>
    public bool IsInteger { get; }

    /// <summary>Gets whether the range wraps around.</summary>
    public bool IsWrapping { get; }

    /// <summary>Gets the lower bound, if there is a range.</summary>
    public GesSchemaBound? Lower { get; }

    /// <summary>Gets the upper bound, if there is a range.</summary>
    public GesSchemaBound? Upper { get; }

    /// <summary>Gets the step, if the axis is quantized.</summary>
    public GesSchemaBound? Step { get; }

    /// <summary>Gets the range of a delta, if there is one.</summary>
    public GesSchemaBound? Delta { get; }
}

/// <summary>The type of a field, or one alternative of a union.</summary>
public sealed class GesSchemaType
{
    internal GesSchemaType(GesResolvedType type)
    {
        Kind = type.Kind;
        Unit = type.Unit;
        HasFreeUnit = type.FreeUnit;
        ExternalType = type.Kind == GesSchemaTypeKind.External ? type.ReferenceName : "";
        var constraints = type.Constraints;
        IsInteger = constraints.Integer;
        IsWrapping = constraints.Wrapping;
        Lower = BoundOf(constraints.Lower);
        Upper = BoundOf(constraints.Upper);
        Step = BoundOf(constraints.Step);
        Delta = BoundOf(constraints.Delta);
        DurationForm = type.DurationForm;
        Tags = new GesReadOnlyArray<string>(type.Tags);
        TagSet = type.TagSet;
        Union = type.Union;
        Named = type.Named;
        Label = type.Label;
        Max = type.Max;
        IsUntrimmed = type.Untrimmed;
        IsExact = type.Exact;
        Element = GesSchema.Types(type.Element ?? []);
        Depth = type.Depth;
        var axes = new List<GesSchemaAxisInfo>();
        foreach (var axis in type.Axes ?? []) axes.Add(new GesSchemaAxisInfo(axis));
        Axes = new GesReadOnlyArray<GesSchemaAxisInfo>(axes);
        Schema = type.Reference?.Public;
        HandleType = type.Handle?.Public;
        IsVersioned = type.Versioned;
        Projection = type.Projection?.Public;
        Within = type.Within?.Public;
        Bound = type.Bound;
        if (type.BoundHandle is { } boundHandle) HandleType = boundHandle.Public;
        if (type.BoundSchema is { } boundSchema) Schema = boundSchema.Public;
        BoundType = type.BoundNamed;
        AnchorKind = type.Anchor;
        Anchor = type.AnchorName;
        AnchorList = type.EntryList?.List ?? "";
        Roots = new GesReadOnlyArray<string>(type.Roots);
        IsRelative = type.Relative;
        RelativeTo = type.RelativeTo;
        RelativeToEnclosing = type.Enclosing;
        EnclosingTagClause = TagClause(type);
        ConditionClause = Conditions(type);
    }

    // The clauses after an anchor's name as a reader writes them, such as `.slots by kind (#fill: slot) or first unless optional
    // when kind (#view)`, or an empty string.
    private static string Conditions(GesResolvedType type)
    {
        var builder = new System.Text.StringBuilder();
        if (type.EntryList is { } list)
        {
            builder.Append('.').Append(list.List);
            list.WriteBy(builder, type.OrFirst, ": ", ", ");
        }
        else if (type.OrFirst) builder.Append(" or first");

        if (type.When.Length > 0)
            builder.Append(" when ").Append(type.When).Append(" (").Append(string.Join(", ", Array.ConvertAll(type.WhenTags, tag => "#" + tag.Tag))).Append(')');
        return builder.ToString();
    }

    // The enclosing tag clause as a reader writes it, ` or t (#a: :A, #b: :List(:B) max 4)`, or an empty string.
    private static string TagClause(GesResolvedType type)
    {
        if (type.EnclosingTag.Length == 0) return "";
        var builder = new System.Text.StringBuilder(" or ").Append(type.EnclosingTag).Append(" (");
        for (var index = 0; index < type.TagStarts.Length; index++)
        {
            var start = type.TagStarts[index];
            if (index > 0) builder.Append(", ");
            builder.Append('#').Append(start.Tag).Append(": ");
            if (start.Type.Named.Length > 0) builder.Append(':').Append(start.Type.Named);
            else if (start.Type.Kind == GesSchemaTypeKind.Reference) builder.Append(':').Append(start.Start.Name);
            else
            {
                builder.Append(":List(:").Append(start.Start.Name).Append(')');
                if (start.Type.Max is { } max) builder.Append(start.Type.Exact ? " exactly " : " max ").Append(max);
            }
        }

        return builder.Append(')').ToString();
    }

    internal static GesSchemaBound? BoundOf(GesResolvedValue? value) => value is null ? null : new GesSchemaBound(value);

    /// <summary>Gets the kind of type.</summary>
    public GesSchemaTypeKind Kind { get; }

    /// <summary>Gets the unit of a Quantity, Point, Vector, Box, Poly or Disc.</summary>
    public GesQuantityUnit Unit { get; }

    /// <summary>Gets whether the word <c>unit</c> stands in place of the unit: one unit or none, the same at every place of the extension
    /// function or constructor (specs/Schemas.md#the-unit-word). <see cref="Unit"/> is none then.</summary>
    public bool HasFreeUnit { get; }

    /// <summary>Gets the name of the external type a <see cref="GesSchemaTypeKind.External"/> names, one of
    /// <see cref="GesSchemaSet.ExternalTypes"/>, or an empty string.</summary>
    public string ExternalType { get; }

    /// <summary>Gets whether a number holds whole numbers.</summary>
    public bool IsInteger { get; }

    /// <summary>Gets whether the range wraps around.</summary>
    public bool IsWrapping { get; }

    /// <summary>Gets the lower bound, if there is a range; for a date and time type the count of its text, such as days since
    /// 1970-01-01 for a Date or the milliseconds of an exact Duration (specs/Schemas.md#date-and-time).</summary>
    public GesSchemaBound? Lower { get; }

    /// <summary>Gets the upper bound, if there is a range; for a date and time type the count of its text.</summary>
    public GesSchemaBound? Upper { get; }

    /// <summary>Gets the parts a <see cref="GesSchemaTypeKind.Duration"/> holds; <see cref="GesSchemaDurationForm.Full"/> for
    /// every other type.</summary>
    public GesSchemaDurationForm DurationForm { get; }

    /// <summary>Gets the step, if the number is quantized.</summary>
    public GesSchemaBound? Step { get; }

    /// <summary>Gets the range of a delta, if there is one.</summary>
    public GesSchemaBound? Delta { get; }

    /// <summary>Gets the closed set of a Tag or of the reasons of a Failure, empty when any tag is allowed, or the members of Flags in declared order.</summary>
    public GesReadOnlyArray<string> Tags { get; }

    /// <summary>Gets the name of the declared tag set a Tag takes its members from, or an empty string; the name belongs to no
    /// hash and does not change the encoding.</summary>
    public string TagSet { get; }

    /// <summary>Gets the name of the declared union, <c>type :Name as ...</c> with several alternatives, when the field, List
    /// element or Map value this alternative belongs to is that union written by name, or an empty string; every alternative
    /// of it carries the name. A named union flattened into another union, and a named type of one alternative, leave it
    /// empty; the name belongs to no hash and does not change the encoding.</summary>
    public string Union { get; }

    /// <summary>Gets the name of the named type of one alternative, <c>type :Name as ...</c>, that the field, List element, Map
    /// value or union alternative was written as, or an empty string; where one named type names another, the name written at
    /// the use wins. A type written in place leaves it empty, and so does a named union of several alternatives, which
    /// <see cref="Union"/> names; the name belongs to no hash and does not change the encoding.</summary>
    public string Named { get; }

    /// <summary>Gets the label of a union alternative, as in <c>bind: :Loadout_UnitBind</c>, or an empty string; generated code
    /// names the alternative after it, and it belongs to no hash.</summary>
    public string Label { get; }

    // The type name of a union alternative in its path, such as `facing:Tag`. Several Quantity alternatives differ by unit,
    // so each then names its unit as the canonical form does: `size:Quantity(displayPoint)` (specs/Schemas.md#rules).
    internal static string AlternativeTypeName(GesSchemaTypeKind kind, string referenceName, GesQuantityUnit unit, bool byUnit) => kind switch
    {
        GesSchemaTypeKind.Reference => referenceName,
        GesSchemaTypeKind.Handle => "@" + referenceName,
        GesSchemaTypeKind.Quantity when byUnit => "Quantity(" + unit.ToTypeName() + ")",
        _ => kind.ToString()
    };

    // The label that names a union alternative in generated code: its own, or for a Quantity beside another its unit's
    // type name, such as `displayPoint`; empty when the alternative is named after its type.
    internal static string AlternativeLabel(string label, GesSchemaTypeKind kind, GesQuantityUnit unit, bool byUnit)
        => label.Length == 0 && byUnit && kind == GesSchemaTypeKind.Quantity ? unit.ToTypeName() : label;

    /// <summary>Gets the maximum of a Text in UTF-8 bytes, of a List in elements or of a Poly in points, if there is one.</summary>
    public long? Max { get; }

    /// <summary>Gets whether a Text is written <c>untrimmed</c>: white space at its ends counts, so a network that trims its
    /// client's Texts leaves it as it is (specs/Schemas.md#untrimmed-text).</summary>
    public bool IsUntrimmed { get; }

    /// <summary>Gets whether a List is fixed, written <c>exactly n</c>: it always holds <see cref="Max"/> elements, which the
    /// wire writes without a count.</summary>
    public bool IsExact { get; }

    /// <summary>Gets the alternatives of a List's element; empty when any element is allowed.</summary>
    public GesReadOnlyArray<GesSchemaType> Element { get; }

    /// <summary>Gets the <c>depth</c> of a List whose element is the schema that declares it: how many records of that schema
    /// nest in each other at most; 0 for every other type.</summary>
    public int Depth { get; }

    /// <summary>Gets the axes of an axis block in x, y, z, radius order; empty without a block, when every axis is stored in
    /// full: x, y and z, x and y of a Poly, or x, y and the radius of a Disc.</summary>
    public GesReadOnlyArray<GesSchemaAxisInfo> Axes { get; }

    /// <summary>Gets the schema a <see cref="GesSchemaTypeKind.Reference"/> refers to, or that a <see cref="GesSchemaTypeKind.Type"/>
    /// written <c>:Type of :Name</c> names, or that a <see cref="GesSchemaTypeKind.Failure"/> written <c>with :Name</c> has as its
    /// details.</summary>
    public GesSchema? Schema { get; }

    /// <summary>Gets the handle type of a <see cref="GesSchemaTypeKind.Handle"/>, the key type of a handle Map, or the handle type
    /// a <see cref="GesSchemaTypeKind.Type"/> written <c>:Type of @Name</c> names; null for every other type.</summary>
    public GesHandleType? HandleType { get; }

    /// <summary>Gets the kind of type a <see cref="GesSchemaTypeKind.Type"/> holds; <see cref="GesSchemaTypeBound.Any"/> for every
    /// other type (specs/Schemas.md#dependent-fields).</summary>
    public GesSchemaTypeBound Bound { get; }

    /// <summary>Gets the named type a <see cref="GesSchemaTypeKind.Type"/> written <c>:Type of :Name</c> names, <c>type :Name as
    /// ...</c>, or an empty string; a schema it names is <see cref="Schema"/>.</summary>
    public string BoundType { get; }

    /// <summary>Gets how a dependent field relates to its anchor: a <see cref="GesSchemaTypeKind.Text"/> path, name or argument,
    /// a <see cref="GesSchemaTypeKind.Handler"/> in a set, a <see cref="GesSchemaTypeKind.Dependent"/> value or a covering
    /// <see cref="GesSchemaTypeKind.List"/>; <see cref="GesSchemaAnchorKind.None"/> without one.</summary>
    public GesSchemaAnchorKind AnchorKind { get; }

    /// <summary>Gets the field the constraint names, looked up in the own record and then outward, or an empty string.</summary>
    public string Anchor { get; }

    /// <summary>Gets the List <c>l</c> of a name written <c>name in h.l</c> or a List written <c>covering h.l by ...</c>: a keyed
    /// List in the state of the entry that the handle field <see cref="Anchor"/> names (specs/Schemas.md#names-in-another-entry), or
    /// an empty string for an anchor of the own entry.</summary>
    public string AnchorList { get; }

    /// <summary>Gets the root lists of a path written <c>with roots r, s</c>, in written order; empty for every other type.</summary>
    public GesReadOnlyArray<string> Roots { get; }

    /// <summary>Gets whether a path is written <c>relative</c>, with or without <c>to</c>.</summary>
    public bool IsRelative { get; }

    /// <summary>Gets the sibling of a path written <c>relative to g</c>, or an empty string.</summary>
    public string RelativeTo { get; }

    /// <summary>Gets the enclosing field of a path written <c>relative to enclosing g</c>, or an empty string; a path
    /// written plain <c>relative</c> continues the enclosing field of its own name.</summary>
    public string RelativeToEnclosing { get; }

    // The clause `or t (#a: :A, ...)` after `relative to enclosing g` as a reader writes it, or an empty string; generated
    // model comments describe the field with it.
    internal string EnclosingTagClause { get; }

    // The List `.l` in another entry and the clauses `by`, `or first`, `unless b` and `when t (#a, ...)` after an anchor as a reader
    // writes them, or an empty string; for the same comments.
    internal string ConditionClause { get; }

    /// <summary>Gets whether a handle is written <c>@Name~</c> and carries its version.</summary>
    public bool IsVersioned { get; }

    /// <summary>Gets the projection a handle written <c>@Name(:P)</c> reads through; null for every other type
    /// (specs/Schemas.md#projections).</summary>
    public GesSchema? Projection { get; }

    /// <summary>Gets the filtered projection of a handle written <c>@Name in :P</c>, whose rule the entry a document names
    /// passes when a store is read; the handle itself keeps its full view. Null for every other type
    /// (specs/Schemas.md#restricted-handles).</summary>
    public GesSchema? Within { get; }
}

/// <summary>A field of a schema or an argument of a message.</summary>
public sealed class GesSchemaFieldInfo
{
    internal GesSchemaFieldInfo(GesResolvedField field)
    {
        Name = field.Name;
        IsUnlabeled = field.Unlabeled;
        IsOptional = field.Marker == GesSchemaFieldMarker.Optional;
        IsKey = field.Marker == GesSchemaFieldMarker.Key;
        Block = field.Block;
        Alternatives = GesSchema.Types(field.Alternatives);
        Default = field.Default is { } fallback ? new GesSchemaDefaultInfo(fallback) : null;
        AddedBy = field.AddedBy;
    }

    /// <summary>Gets the field name, or the argument label of a message argument.</summary>
    public string Name { get; }

    /// <summary>Gets whether a message argument has no label.</summary>
    public bool IsUnlabeled { get; }

    /// <summary>Gets whether the field may be absent.</summary>
    public bool IsOptional { get; }

    /// <summary>Gets whether the field is the key of its schema.</summary>
    public bool IsKey { get; }

    /// <summary>Gets the part of a block the field fills, as its <c>block</c> marker names it, or
    /// <see cref="GesSchemaBlockPart.None"/>. Markers only choose how a document may spell the record: they are not part of
    /// the canonical form or any hash, and a projection's fields carry none.</summary>
    public GesSchemaBlockPart Block { get; }

    /// <summary>Gets the types of the field: one, or the alternatives of a union in source order.</summary>
    public GesReadOnlyArray<GesSchemaType> Alternatives { get; }

    /// <summary>Gets the value the field takes when a value or document leaves it out, or null when it has none.</summary>
    public GesSchemaDefaultInfo? Default { get; }

    /// <summary>Gets the source, line and column of the <c>extend schema</c> block that adds the field, or null for a field its schema
    /// declares or takes with <c>with</c> (specs/Schemas.md#added-fields).</summary>
    public GesSourceLocation? AddedBy { get; }
}

/// <summary>
/// A field written <c>computed by</c>: a value derived from the other fields that is never encoded or read from a document.
/// </summary>
public sealed class GesSchemaComputedFieldInfo
{
    internal GesSchemaComputedFieldInfo(GesResolvedComputed field)
    {
        Name = field.Name;
        Kind = field.Kind;
        Unit = field.Unit;
        IsInteger = field.Integer;
        IsOptional = field.Optional;
        var builder = new System.Text.StringBuilder();
        GesComputedCanonical.Write(field.Expression, builder);
        Expression = builder.ToString();
    }

    /// <summary>Gets the field name.</summary>
    public string Name { get; }

    /// <summary>Gets the type: <see cref="GesSchemaTypeKind.Number"/>, <see cref="GesSchemaTypeKind.Quantity"/>,
    /// <see cref="GesSchemaTypeKind.Percentage"/>, <see cref="GesSchemaTypeKind.Boolean"/>, or a spatial
    /// <see cref="GesSchemaTypeKind.Vector"/>, <see cref="GesSchemaTypeKind.Point"/>, <see cref="GesSchemaTypeKind.Box"/>,
    /// <see cref="GesSchemaTypeKind.Disc"/> or <see cref="GesSchemaTypeKind.Poly"/>.</summary>
    public GesSchemaTypeKind Kind { get; }

    /// <summary>Gets the unit of a Quantity or a spatial value.</summary>
    public GesQuantityUnit Unit { get; }

    /// <summary>Gets whether the field is written <c>integer</c>: its value is whole and lies within Int64, as binding proved.</summary>
    public bool IsInteger { get; }

    /// <summary>Gets whether the value may be absent, which generated code then gives an optional type.</summary>
    public bool IsOptional { get; }

    /// <summary>Gets the checked expression in the prefix form of the canonical form, with literals as exact decimals.</summary>
    public string Expression { get; }
}

/// <summary>A parameter that a declaration reaches and every binding must supply.</summary>
public sealed class GesSchemaParameterInfo
{
    internal GesSchemaParameterInfo(string name, GesSchemaTypeKind kind, GesQuantityUnit unit)
    {
        Name = name;
        Kind = kind;
        Unit = unit;
    }

    /// <summary>Gets the parameter name, which <see cref="GesSchemaParameters"/> supplies a value for at binding.</summary>
    public string Name { get; }

    /// <summary>Gets the kind: Number, Percentage or Quantity.</summary>
    public GesSchemaTypeKind Kind { get; }

    /// <summary>Gets the unit of a Quantity.</summary>
    public GesQuantityUnit Unit { get; }
}

/// <summary>A constant of a schema, declared as <c>let name be value</c>: never encoded, part of the hash, and generated as a
/// static member of the schema's types.</summary>
public sealed class GesSchemaConstantInfo
{
    internal GesSchemaConstantInfo(GesResolvedLet let)
    {
        Name = let.Name;
        Kind = let.Kind;
        Unit = let.Unit;
        IsInteger = let.Integer;
        Value = new GesSchemaBound(new GesResolvedValue { Value = let.Value });
    }

    /// <summary>Gets the constant name.</summary>
    public string Name { get; }

    /// <summary>Gets the kind its literal gives it: Number, Percentage or Quantity.</summary>
    public GesSchemaTypeKind Kind { get; }

    /// <summary>Gets the unit of a Quantity.</summary>
    public GesQuantityUnit Unit { get; }

    /// <summary>Gets whether the value is a whole Number within Int64; any other value is a Binary64 in base units.</summary>
    public bool IsInteger { get; }

    /// <summary>Gets the exact value in base units; a Percentage holds its ratio.</summary>
    public GesSchemaBound Value { get; }
}

/// <summary>
/// The immutable description of one schema, message or message set of a <see cref="GesSchemaSet"/>. It can be shared
/// between threads and bound any number of times.
/// </summary>
public sealed class GesSchema
{
    private readonly GesResolvedDeclaration _declaration;

    internal GesSchema(GesResolvedDeclaration declaration)
    {
        _declaration = declaration;
        Name = declaration.Name;
        Module = declaration.Scope.Module;
        Kind = declaration.Kind;
        Tags = new GesReadOnlyArray<string>(declaration.Tags);
        WireGroup = declaration.Syntax.WireGroup;
        ModelGroup = declaration.Syntax.ModelGroup;
        IsAbstract = declaration.Abstract;
        IsOpen = declaration.Syntax.Open;
        PackedWidth = declaration.Packed ? declaration.PackedWidth : 0;
        PackedBits = declaration.PackedBits;
    }

    /// <summary>Gets the declared name without the leading <c>:</c>, such as <c>Ship</c>; <see cref="GesSchemaSet.Schema"/>
    /// finds the declaration by it.</summary>
    public string Name { get; }

    /// <summary>Gets the module of the source that declares it, such as <c>engine.damage</c>; empty when that source names none. It is not
    /// part of the canonical form or any hash (specs/Schemas.md#schema-modules).</summary>
    public string Module { get; }

    /// <summary>Gets the kind of declaration.</summary>
    public GesSchemaKind Kind { get; }

    /// <summary>
    /// Gets the group in which the declaration is a wire root, <c>default</c> for <c>wire</c> without a group, or null when
    /// it is no wire root. Roles are generation metadata: they are not part of the canonical form or any hash.
    /// </summary>
    public string? WireGroup { get; }

    /// <summary>Gets the group in which the schema is a model root, <c>default</c> for <c>model</c> without a group, or
    /// null when it is no model root. Roles are not part of the canonical form or any hash.</summary>
    public string? ModelGroup { get; }

    /// <summary>Gets whether the schema is abstract: it only lends its fields with <c>with</c> and is never bound, checked
    /// against a document or generated as a type.</summary>
    public bool IsAbstract { get; }

    /// <summary>Gets whether the schema is written <c>open schema</c>, so <c>extend schema</c> blocks may add fields to it. The word is
    /// not part of the canonical form or any hash.</summary>
    public bool IsOpen { get; }

    /// <summary>Gets the width of a packed schema's word, 8, 16, 32 or 64 bits, or 0 for a schema that is not packed.</summary>
    public int PackedWidth { get; }

    /// <summary>Gets how many bits of its word a packed schema's fields take, those of its record on the wire; 0 for a schema
    /// that is not packed.</summary>
    public int PackedBits { get; }

    /// <summary>Gets the source of a projection, the schema or projection it selects its fields from; null for any other
    /// declaration (specs/Schemas.md#projections).</summary>
    public GesSchema? Source => _declaration.Source?.Public;

    /// <summary>Gets the schemas whose fields this schema takes with <c>with</c>, in declared order. Their fields are part of
    /// <see cref="Fields"/>, as if written in place.</summary>
    public GesReadOnlyArray<GesSchemaTakeInfo> Takes { get; private set; }

    /// <summary>Gets the schema hash: FNV-1a 64 over the canonical form. Added fields leave it as it is;
    /// <see cref="ExtensionHash"/> covers them.</summary>
    public ulong Hash { get; private set; }

    /// <summary>Gets the hash of the fields that <c>extend schema</c> blocks add to this declaration and to everything it reaches, or 0
    /// when there are none. It does not depend on the order of sources, blocks or added fields; together with <see cref="Hash"/> it tells
    /// whether two sets describe the same values (specs/Schemas.md#extension-hash).</summary>
    public ulong ExtensionHash { get; private set; }

    /// <summary>Gets the canonical form, which the hash runs over, without added fields. It is computed on each call.</summary>
    public string CanonicalForm => GesSchemaCanonical.Form(_declaration);

    /// <summary>Gets the parameters it reaches, in ascending name order.</summary>
    public GesReadOnlyArray<GesSchemaParameterInfo> Parameters { get; private set; }

    /// <summary>Gets the fields of a schema, the arguments of a message or the parameters of a message set, in declared
    /// order. The fields that <c>extend schema</c> blocks add follow in source order; <see cref="GesSchemaFieldInfo.AddedBy"/> tells them
    /// apart.</summary>
    public GesReadOnlyArray<GesSchemaFieldInfo> Fields { get; private set; }

    /// <summary>Gets the fields of a schema written <c>computed by</c>, own and taken, in the order their expressions may read
    /// each other.</summary>
    public GesReadOnlyArray<GesSchemaComputedFieldInfo> ComputedFields { get; private set; }

    /// <summary>Gets the constants a schema declares with <c>let</c>, in declared order.</summary>
    public GesReadOnlyArray<GesSchemaConstantInfo> Constants { get; private set; }

    /// <summary>Gets the tags of a message, in declared order.</summary>
    public GesReadOnlyArray<string> Tags { get; }

    /// <summary>Gets the members of a message set, in declared order.</summary>
    public GesReadOnlyArray<GesSchema> Members { get; private set; }

    /// <summary>Binds the declaration for encoding and decoding. It can be bound any number of times.</summary>
    /// <param name="parameters">The values of the parameters it reaches, if it has any.</param>
    /// <returns>The immutable bound schema.</returns>
    /// <exception cref="GesSchemaException">The declaration is abstract or cannot be encoded, a reached parameter has no value
    /// or a value of another kind, or a value breaks a rule.</exception>
    public GesBoundSchema Bind(GesSchemaParameters? parameters = null) => GesSchemaBinder.Bind(_declaration, parameters ?? new GesSchemaParameters());

    /// <summary>Binds the declaration as a type that a root reaches, as the generation layout and generated code bind each
    /// type on its own. It binds as <see cref="Bind"/> does, except that the anchors and root lists its dependent fields look
    /// up in the records that enclose it are not checked: a root that reaches it checks them. The bytes, hashes and values are
    /// those of <see cref="Bind"/>, since a dependent field encodes as its base type.</summary>
    /// <param name="parameters">The values of the parameters it reaches, if it has any.</param>
    /// <returns>The immutable bound schema.</returns>
    /// <exception cref="GesSchemaException">As <see cref="Bind"/>, except for an anchor or root list that only an enclosing
    /// record holds.</exception>
    public GesBoundSchema BindReached(GesSchemaParameters? parameters = null) => GesSchemaBinder.Bind(_declaration, parameters ?? new GesSchemaParameters(), asRoot: false);

    // Whether a dependent field of the declaration looks up an anchor or root list that only an enclosing record can hold,
    // so that the declaration cannot be a root (specs/Schemas.md#dependent-fields).
    internal bool NeedsEnclosingRecord => GesSchemaAnchors.NeedsEnclosingRecord(_declaration);

    /// <summary>Checks a GES document against this schema, whatever its header says.</summary>
    /// <param name="text">The document text.</param>
    /// <param name="parameters">Parameter values; a bound whose parameter has no value is not checked.</param>
    /// <exception cref="GesSchemaException">The document is unreadable or breaks the schema; the code is a <c>document.*</c>
    /// code with its position, or a <c>schema.*</c> code when this is no schema or a parameter value has another kind.</exception>
    public void CheckDocument(string text, GesSchemaParameters? parameters = null)
        => GesSchemaSet.Check(text, GesSchemaSet.ReadDocument(text, GesDocumentLimits.Default), _declaration, parameters);

    internal GesResolvedDeclaration Declaration => _declaration;

    // Declarations can refer to each other, so the sets are filled once every declaration has its object.
    internal void Complete()
    {
        var parameters = new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer);
        var reached = new List<GesResolvedDeclaration>();
        GesSchemaCanonical.Reach(_declaration, reached, parameters);
        var infos = new List<GesSchemaParameterInfo>();
        foreach (var parameter in parameters) infos.Add(new GesSchemaParameterInfo(parameter.Key, parameter.Value.Kind, parameter.Value.Unit));
        Parameters = new GesReadOnlyArray<GesSchemaParameterInfo>(infos);
        Hash = GesSchemaCanonical.Hash(CanonicalForm);
        ExtensionHash = GesSchemaCanonical.ExtensionHash(_declaration, reached);
        var fields = new List<GesSchemaFieldInfo>();
        foreach (var field in _declaration.Fields) fields.Add(new GesSchemaFieldInfo(field));
        Fields = new GesReadOnlyArray<GesSchemaFieldInfo>(fields);
        var computed = new List<GesSchemaComputedFieldInfo>();
        foreach (var field in _declaration.Computed) computed.Add(new GesSchemaComputedFieldInfo(field));
        ComputedFields = new GesReadOnlyArray<GesSchemaComputedFieldInfo>(computed);
        var constants = new List<GesSchemaConstantInfo>();
        foreach (var let in _declaration.Lets) constants.Add(new GesSchemaConstantInfo(let));
        Constants = new GesReadOnlyArray<GesSchemaConstantInfo>(constants);
        var takes = new List<GesSchemaTakeInfo>();
        foreach (var (taken, with) in _declaration.Takes) takes.Add(new GesSchemaTakeInfo(taken.Public, with.AllOptional, with.Without));
        Takes = new GesReadOnlyArray<GesSchemaTakeInfo>(takes);
        var members = new List<GesSchema>();
        foreach (var member in _declaration.Members) members.Add(member.Public);
        Members = new GesReadOnlyArray<GesSchema>(members);
    }

    internal static GesReadOnlyArray<GesSchemaType> Types(GesResolvedType[] types)
    {
        var result = new List<GesSchemaType>();
        foreach (var type in types) result.Add(new GesSchemaType(type));
        return new GesReadOnlyArray<GesSchemaType>(result);
    }
}
