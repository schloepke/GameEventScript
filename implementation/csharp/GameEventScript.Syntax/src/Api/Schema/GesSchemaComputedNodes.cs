// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The operations of a checked computed expression.
internal enum GesComputedOp : byte
{
    Literal,
    Field,
    Item,
    Negate,
    Not,
    Abs,
    Add,
    Subtract,
    Multiply,
    Divide,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Equal,
    NotEqual,
    And,
    Or,
    Choice,
    Min,
    Max,
    Clamp,
    Default,
    HasValue,
    Sum,
    Count,
    Any,
    All,
    Power,
    Sqrt,
    Cbrt,
    Sin,
    Cos,
    Tan,
    Asin,
    Acos,
    Atan,
    Atan2,
    Hypot,
    Exp,
    Ln,
    Floor,
    Ceil,
    Truncate,
    RoundHalfEven,
    RoundHalfUp,
    RoundHalfDown,
    Rad,
    Deg,
    Vector,
    Point,
    Box,
    BoxAround,
    Disc,
    DiscAround,
    Poly,
    PolyOf,
    Part,
    PointCount,

    // The handle of the entry a visibility rule tests, and a party value (Path[0]) of its network.
    Self,
    Party,

    // A meta member of the handle that the child gives, Path[0]: `root`, the root's handle, or `id` or `part`, a Number.
    Meta
}

// The static type of a node: a number with a unit, a percentage, a Boolean, a spatial value with a unit, a record or list
// that only a path, `has value` or an aggregate reads, a closed Tag or a handle, which only `=`, `<>` and `has value` read,
// or a date and time value, which comparisons, choices, `default`, `has value` and its numeric parts read.
internal enum GesComputedType : byte
{
    Number,
    Percentage,
    Boolean,
    Record,
    List,
    Vector,
    Point,
    Box,
    Disc,
    Poly,
    Tag,
    Handle,
    Instant,
    DateTime,
    Date,
    Time,
    YearWeek,
    YearMonth,
    Duration
}

// A checked expression. Units are resolved at binding: each node knows its static type and unit, and an operation knows the
// unit checks that GES makes at run time, as flags, since a percentage that becomes infinite turns into a plain number there.
// Add and Subtract: First = equal units, Second = the left unit takes a percentage. Multiply: First = a product unit exists,
// Second and Third = the left and right unit take a percentage. Divide: First = a quotient unit exists, Second = the left unit
// takes a percentage, Third = the right side has no unit. Comparisons, Min, Max and Clamp: First = equal units. Sin, Cos and
// Tan: First = the angle is in degrees. The other functions check their units at binding alone.
internal sealed class GesComputedNode
{
    internal GesComputedOp Op { get; init; }

    internal GesComputedType Type { get; init; }

    internal GesQuantityUnit Unit { get; init; }

    internal GesComputedNode[] Children { get; init; } = [];

    internal GesComputedLiteral Literal { get; init; }

    // The literal as an exact decimal, which the canonical form writes.
    internal GesSchemaDecimal Decimal { get; init; }

    // The field names from the record, or from the element for Item; for Part, the part's name;
    // for Meta, the member's name.
    internal string[] Path { get; init; } = [];

    // For a path: whether each field on it is optional, and how many of its leading fields `has value` around the read
    // proves present.
    internal bool[] OptionalSteps { get; set; } = [];

    internal int Present { get; set; }

    // Whether the node gives nothing where an optional field it reads is absent; NaN, which is nothing too, is not counted.
    internal bool MayBeAbsent { get; set; }

    internal bool First { get; init; }

    internal bool Second { get; init; }

    internal bool Third { get; init; }

    // The members of the closed tag set a Tag field reads; null for a tag literal and every other node.
    internal string[]? Tags { get; init; }

    // The handle type a node of type Handle gives.
    internal GesResolvedHandle? Handle { get; init; }

    // The parts a node of type Duration may hold: those of its field's form, or all where the forms of a choice differ.
    internal GesSchemaDurationForm Form { get; init; }

    // For a path, the declared type of the stored number, spatial value or list it reaches, or the computed field it ends at.
    internal GesResolvedType? Stored { get; init; }

    internal GesResolvedComputed? Computed { get; init; }

    // The handle read whose identity a meta member gives, through every meta member; the node itself for any other node. A meta
    // member is present exactly where that handle is.
    internal GesComputedNode Identified
    {
        get
        {
            var node = this;
            while (node.Op == GesComputedOp.Meta) node = node.Children[0];
            return node;
        }
    }
}

internal enum GesComputedKind : byte
{
    Nothing,
    Integer,
    Float,
    Percentage,
    False,
    True,
    Vector,
    Point,
    Box,
    Disc,
    Poly,
    Tag,
    Handle,
    Instant,
    DateTime,
    Date,
    Time,
    YearWeek,
    YearMonth,
    Duration
}

// The value of a literal: a whole number, a binary64, the ratio of a percentage, a Boolean or the name of a tag. An evaluation
// starts from it with the kinds and rules of a computed value.
internal readonly struct GesComputedLiteral
{
    private GesComputedLiteral(GesComputedKind kind, long integer, double number, string? tagName = null)
    {
        Kind = kind;
        Integer = integer;
        Number = number;
        TagName = tagName;
    }

    internal GesComputedKind Kind { get; }

    internal long Integer { get; }

    // The binary64 of a Float, or the ratio of a Percentage.
    internal double Number { get; }

    // The name of a Tag; null for every other literal.
    internal string? TagName { get; }

    // The numeric view: an Int64 converted to binary64, or the binary64 or ratio.
    internal double Numeric => Kind == GesComputedKind.Integer ? Integer : Number;

    internal static GesComputedLiteral OfInteger(long value) => new(GesComputedKind.Integer, value, 0);

    // An integral value within Int64 is an integer; a decimal is never NaN.
    internal static GesComputedLiteral OfFloat(double value)
        => GesNumber.CanRepresentAsInteger(value) ? OfInteger((long)value) : new GesComputedLiteral(GesComputedKind.Float, 0, value);

    // The ratio of a percentage, whose zero is positive; an infinite one is a plain number.
    internal static GesComputedLiteral OfPercentage(double ratio)
        => new(double.IsFinite(ratio) ? GesComputedKind.Percentage : GesComputedKind.Float, 0, GesNumber.CanonicalizeZero(ratio));

    internal static GesComputedLiteral OfBoolean(bool value) => new(value ? GesComputedKind.True : GesComputedKind.False, 0, 0);

    internal static GesComputedLiteral OfTag(string name) => new(GesComputedKind.Tag, 0, 0, name);
}

// The canonical spelling of computed fields, which the schema hash covers: a prefix form with literals as exact decimals.
internal static class GesComputedCanonical
{
    internal static void Write(GesComputedNode node, StringBuilder builder)
    {
        builder.Append('(');
        switch (node.Op)
        {
            case GesComputedOp.Literal:
                builder.Append(node.Literal.Kind switch
                {
                    GesComputedKind.Tag => "tag " + node.Literal.TagName,
                    GesComputedKind.True => "true",
                    GesComputedKind.False => "false",
                    _ => node.Type == GesComputedType.Percentage ? "percentage " + node.Decimal.Canonical
                        : node.Unit == GesQuantityUnit.UnitNone ? "number " + node.Decimal.Canonical : "quantity " + node.Unit.ToTypeName() + " " + node.Decimal.Canonical
                });
                break;
            case GesComputedOp.Field or GesComputedOp.Item:
                builder.Append(node.Op == GesComputedOp.Field ? "field" : "item");
                foreach (var name in node.Path) builder.Append(' ').Append(name);
                break;
            case GesComputedOp.Self:
                builder.Append("self");
                break;
            case GesComputedOp.Party:
                builder.Append("party ").Append(node.Path[0]);
                break;
            case GesComputedOp.Part or GesComputedOp.Meta:
                builder.Append(Name(node.Op)).Append(' ').Append(node.Path[0]).Append(' ');
                Write(node.Children[0], builder);
                break;
            default:
                builder.Append(Name(node.Op));
                foreach (var child in node.Children)
                {
                    builder.Append(' ');
                    Write(child, builder);
                }

                break;
        }

        builder.Append(')');
    }

    internal static string Name(GesComputedOp op) => op switch
    {
        GesComputedOp.Negate => "negate",
        GesComputedOp.Not => "not",
        GesComputedOp.Abs => "abs",
        GesComputedOp.Add => "add",
        GesComputedOp.Subtract => "subtract",
        GesComputedOp.Multiply => "multiply",
        GesComputedOp.Divide => "divide",
        GesComputedOp.Less => "less",
        GesComputedOp.LessOrEqual => "lessOrEqual",
        GesComputedOp.Greater => "greater",
        GesComputedOp.GreaterOrEqual => "greaterOrEqual",
        GesComputedOp.Equal => "equal",
        GesComputedOp.NotEqual => "notEqual",
        GesComputedOp.And => "and",
        GesComputedOp.Or => "or",
        GesComputedOp.Choice => "choice",
        GesComputedOp.Min => "min",
        GesComputedOp.Max => "max",
        GesComputedOp.Clamp => "clamp",
        GesComputedOp.Default => "default",
        GesComputedOp.HasValue => "hasValue",
        GesComputedOp.Sum => "sum",
        GesComputedOp.Count => "count",
        GesComputedOp.Any => "any",
        GesComputedOp.All => "all",
        GesComputedOp.Field => "field",
        GesComputedOp.Item => "item",
        GesComputedOp.Power => "power",
        GesComputedOp.Sqrt => "sqrt",
        GesComputedOp.Cbrt => "cbrt",
        GesComputedOp.Sin => "sin",
        GesComputedOp.Cos => "cos",
        GesComputedOp.Tan => "tan",
        GesComputedOp.Asin => "asin",
        GesComputedOp.Acos => "acos",
        GesComputedOp.Atan => "atan",
        GesComputedOp.Atan2 => "atan2",
        GesComputedOp.Hypot => "hypot",
        GesComputedOp.Exp => "exp",
        GesComputedOp.Ln => "ln",
        GesComputedOp.Floor => "floor",
        GesComputedOp.Ceil => "ceil",
        GesComputedOp.Truncate => "truncate",
        GesComputedOp.RoundHalfEven => "roundHalfEven",
        GesComputedOp.RoundHalfUp => "roundHalfUp",
        GesComputedOp.RoundHalfDown => "roundHalfDown",
        GesComputedOp.Rad => "rad",
        GesComputedOp.Deg => "deg",
        GesComputedOp.Vector => "vector",
        GesComputedOp.Point => "point",
        GesComputedOp.Box => "box",
        GesComputedOp.BoxAround => "boxAround",
        GesComputedOp.Disc => "disc",
        GesComputedOp.DiscAround => "discAround",
        GesComputedOp.Poly => "poly",
        GesComputedOp.PolyOf => "polyOf",
        GesComputedOp.Part => "part",
        GesComputedOp.PointCount => "pointCount",
        GesComputedOp.Self => "self",
        GesComputedOp.Party => "party",
        GesComputedOp.Meta => "meta",
        _ => "literal"
    };
}
