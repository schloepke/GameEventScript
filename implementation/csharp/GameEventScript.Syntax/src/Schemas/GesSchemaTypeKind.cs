// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>The kinds of types a schema field can have.</summary>
public enum GesSchemaTypeKind : byte
{
    /// <summary>A Boolean.</summary>
    Boolean,

    /// <summary>A Number.</summary>
    Number,

    /// <summary>A Percentage.</summary>
    Percentage,

    /// <summary>A Number with a unit.</summary>
    Quantity,

    /// <summary>A Point.</summary>
    Point,

    /// <summary>A Vector.</summary>
    Vector,

    /// <summary>A Tag, of a closed set or any.</summary>
    Tag,

    /// <summary>A Text.</summary>
    Text,

    /// <summary>A List.</summary>
    List,

    /// <summary>A reference to a schema.</summary>
    Reference,

    /// <summary>A Map.</summary>
    Map,

    /// <summary>A Range.</summary>
    Range,

    /// <summary>A built-in Series.</summary>
    Series,

    /// <summary>A Dice value.</summary>
    Dice,

    /// <summary>A Message.</summary>
    Message,

    /// <summary>A Handler.</summary>
    Handler,

    /// <summary>Nothing.</summary>
    Nothing,

    /// <summary>A Bytes value.</summary>
    Bytes,

    /// <summary>Flags of a closed set, as a Map of the set members.</summary>
    Flags,

    /// <summary>An axis-aligned Box between two Points.</summary>
    Box,

    /// <summary>A polygon of Points in the plane z = 0.</summary>
    Poly,

    /// <summary>A filled circle in the plane z = 0: a centre Point and a radius.</summary>
    Disc,

    /// <summary>A handle of a handle type, an identity of an object outside the host.</summary>
    Handle,

    /// <summary>A type value, of any kind or of the kind <see cref="GesSchemaTypeBound"/> names.</summary>
    Type,

    /// <summary>A handler set, the ordered signatures of a message set.</summary>
    HandlerSet,

    /// <summary>A value whose type another field decides: <c>type at f</c> or <c>value of f</c>.</summary>
    Dependent,

    /// <summary>An Instant, a moment in UTC in milliseconds (specs/Semantics/Time.md).</summary>
    Instant,

    /// <summary>A DateTime, a local date and time without a zone.</summary>
    DateTime,

    /// <summary>A Date of the proleptic Gregorian calendar.</summary>
    Date,

    /// <summary>A Time of day in milliseconds.</summary>
    Time,

    /// <summary>A YearWeek, a week of the ISO week-numbering year.</summary>
    YearWeek,

    /// <summary>A YearMonth, a month of a year.</summary>
    YearMonth,

    /// <summary>A Duration of months, days and milliseconds, of the form <see cref="GesSchemaDurationForm"/> names.</summary>
    Duration,

    /// <summary>A failure, a <c>nothing</c> with a reason, as an alternative of a union: any reason, or one of a closed set.</summary>
    Failure,

    /// <summary><c>:Name</c> of an <c>external</c> declaration, a type of the application without an encoding, which only extension and
    /// external declarations name (specs/Schemas.md#external-types).</summary>
    External
}

/// <summary>The parts a <c>:Duration</c> field holds (specs/Schemas.md#date-and-time).</summary>
public enum GesSchemaDurationForm : byte
{
    /// <summary><c>:Duration</c>: months, days and milliseconds.</summary>
    Full,

    /// <summary><c>:Duration exact</c>: milliseconds only; months and days are zero.</summary>
    Exact,

    /// <summary><c>:Duration calendar</c>: months and days only; milliseconds are zero.</summary>
    Calendar
}

/// <summary>The kind of type a <c>:Type</c> field holds.</summary>
public enum GesSchemaTypeBound : byte
{
    /// <summary>Any type: <c>:Type</c>.</summary>
    Any,

    /// <summary>A handle type: <c>:Type handle</c>, or <c>:Type of @Name</c> for one handle type.</summary>
    Handle,

    /// <summary>A schema or projection: <c>:Type schema</c>, or <c>:Type of :Name</c> for one schema and its projections.</summary>
    Schema,

    /// <summary>A named type, <c>type :Name as ...</c>: <c>:Type named</c>, or <c>:Type of :Name</c> for one named type.</summary>
    Named
}

/// <summary>The part of a block that a field fills, as its <c>block</c> marker names it (specs/Schemas.md#block-forms).</summary>
public enum GesSchemaBlockPart : byte
{
    /// <summary>No marker: in a block, the field is written as a labelled value.</summary>
    None,

    /// <summary><c>block word</c>: the closed Tag whose tags, written without <c>#</c>, are the head words of a block.</summary>
    Word,

    /// <summary><c>block value</c>: the field a block's positional value fills.</summary>
    Value,

    /// <summary><c>block body</c>: the List the elements between a block's braces fill.</summary>
    Body
}

/// <summary>How a dependent field relates to its anchor, the field its constraint names.</summary>
public enum GesSchemaAnchorKind : byte
{
    /// <summary>No anchor.</summary>
    None,

    /// <summary><c>:Text … path in f</c>: a path in the type the anchor holds.</summary>
    Path,

    /// <summary><c>:Text … name in f</c>: a name that an entry of the root list <c>f</c> declares.</summary>
    Name,

    /// <summary><c>:Text … argument of f</c>: a label of the handler the anchor holds.</summary>
    Argument,

    /// <summary><c>:Handler in f</c>: a signature of the handler set the anchor holds.</summary>
    Handler,

    /// <summary><c>type at f</c>: a value of the type the anchor selects.</summary>
    TypeAt,

    /// <summary><c>value of f</c>: a value of the type the anchor holds.</summary>
    ValueOf,

    /// <summary><c>:List(T) … covering f</c>: one element for each label of the handler the anchor holds.</summary>
    Covering
}

internal static class GesSchemaTypeNames
{
    // A name no declaration can take: the types below and the language's Record, which is no schema type.
    internal static bool IsBuiltIn(string name) => name == "Record" || Kind(name) is not null;

    // The built-in type of a name; any other name refers to a declaration.
    internal static GesSchemaTypeKind? Kind(string name) => name switch
    {
        "Boolean" => GesSchemaTypeKind.Boolean,
        "Number" => GesSchemaTypeKind.Number,
        "Percentage" => GesSchemaTypeKind.Percentage,
        "Quantity" => GesSchemaTypeKind.Quantity,
        "Point" => GesSchemaTypeKind.Point,
        "Vector" => GesSchemaTypeKind.Vector,
        "Box" => GesSchemaTypeKind.Box,
        "Poly" => GesSchemaTypeKind.Poly,
        "Disc" => GesSchemaTypeKind.Disc,
        "Tag" => GesSchemaTypeKind.Tag,
        "Text" => GesSchemaTypeKind.Text,
        "Bytes" => GesSchemaTypeKind.Bytes,
        "Flags" => GesSchemaTypeKind.Flags,
        "List" => GesSchemaTypeKind.List,
        "Map" => GesSchemaTypeKind.Map,
        "Range" => GesSchemaTypeKind.Range,
        "Series" => GesSchemaTypeKind.Series,
        "Dice" => GesSchemaTypeKind.Dice,
        "Message" => GesSchemaTypeKind.Message,
        "Handler" => GesSchemaTypeKind.Handler,
        "HandlerSet" => GesSchemaTypeKind.HandlerSet,
        "Type" => GesSchemaTypeKind.Type,
        "Nothing" => GesSchemaTypeKind.Nothing,
        "Instant" => GesSchemaTypeKind.Instant,
        "DateTime" => GesSchemaTypeKind.DateTime,
        "Date" => GesSchemaTypeKind.Date,
        "Time" => GesSchemaTypeKind.Time,
        "YearWeek" => GesSchemaTypeKind.YearWeek,
        "YearMonth" => GesSchemaTypeKind.YearMonth,
        "Duration" => GesSchemaTypeKind.Duration,
        "Failure" => GesSchemaTypeKind.Failure,
        _ => null
    };

    // Whether a kind is one of the seven date and time types.
    internal static bool IsTemporal(GesSchemaTypeKind kind) => kind is >= GesSchemaTypeKind.Instant and <= GesSchemaTypeKind.Duration;
}
