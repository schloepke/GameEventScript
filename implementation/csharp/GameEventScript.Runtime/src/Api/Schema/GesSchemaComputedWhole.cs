// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

// A closed range of whole numbers within Int64.
internal readonly struct GesWholeRange(long lower, long upper)
{
    internal static readonly GesWholeRange Int64 = new(long.MinValue, long.MaxValue);

    internal long Lower { get; } = lower;

    internal long Upper { get; } = upper;

    internal GesWholeRange Union(GesWholeRange other) => new(Math.Min(Lower, other.Lower), Math.Max(Upper, other.Upper));
}

// The proof behind a computed field written `integer` (specs/Schemas.md#computed-integers): every operation gives a whole
// number within Int64 from the declared ranges of what it reads, so the virtual machine never leaves its exact Int64 values.
internal sealed partial class GesFileScope
{
    // The largest element count of a list without a literal max.
    private const long MaximumCount = int.MaxValue;

    internal void CheckWhole(GesResolvedComputed field) => field.Range = Whole(field.Syntax.Computed!, field.Expression);

    private GesWholeRange Whole(GesSchemaExpressionSyntax syntax, GesComputedNode node)
    {
        GesWholeRange Child(int index) => Whole(syntax.Children[index], node.Children[index]);
        switch (node.Op)
        {
            case GesComputedOp.Literal when node.Literal.Kind == GesComputedKind.Integer:
                return new GesWholeRange(node.Literal.Integer, node.Literal.Integer);
            case GesComputedOp.Field or GesComputedOp.Item when node.Computed is { } computed:
                if (!computed.Integer) throw NotWhole(syntax, $"the computed field '{computed.Name}' is no integer");
                return computed.Range;
            case GesComputedOp.Field or GesComputedOp.Item when node.Type == GesComputedType.Number:
                if (!node.Stored!.Constraints.Integer) throw NotWhole(syntax, node.Path.Length > 0 ? $"'{node.Path[^1]}' is no integer" : "the element is no integer");
                return Declared(node.Stored);
            case GesComputedOp.Negate:
                return Within(syntax, Negated(Child(0)));
            case GesComputedOp.Abs when node.Children[0].Type == GesComputedType.Number:
            {
                var value = Child(0);
                if (value.Lower >= 0) return value;
                var negated = Within(syntax, Negated(value));
                return new GesWholeRange(value.Upper < 0 ? negated.Lower : 0, Math.Max(value.Upper, negated.Upper));
            }
            case GesComputedOp.Add or GesComputedOp.Subtract when node.Children[1].Type == GesComputedType.Number:
            {
                var left = Child(0);
                var right = Child(1);
                var subtract = node.Op == GesComputedOp.Subtract;
                var lower = subtract ? GesNumber.SubtractExact(left.Lower, right.Upper) : GesNumber.AddExact(left.Lower, right.Lower);
                var upper = subtract ? GesNumber.SubtractExact(left.Upper, right.Lower) : GesNumber.AddExact(left.Upper, right.Upper);
                return Within(syntax, (lower, upper));
            }
            case GesComputedOp.Multiply when node.Children[0].Type == GesComputedType.Number && node.Children[1].Type == GesComputedType.Number:
                return Product(syntax, Child(0), Child(1));
            case GesComputedOp.Choice:
            {
                var range = Child(node.Children.Length - 1);
                for (var index = 0; index + 1 < node.Children.Length; index += 2) range = range.Union(Child(index));
                return range;
            }
            case GesComputedOp.Default:
                return Child(0).Union(Child(1));
            case GesComputedOp.Min or GesComputedOp.Max:
            {
                var range = Child(0);
                for (var index = 1; index < node.Children.Length; index++)
                {
                    var next = Child(index);
                    range = node.Op == GesComputedOp.Min
                        ? new GesWholeRange(Math.Min(range.Lower, next.Lower), Math.Min(range.Upper, next.Upper))
                        : new GesWholeRange(Math.Max(range.Lower, next.Lower), Math.Max(range.Upper, next.Upper));
                }

                return range;
            }
            case GesComputedOp.Clamp:
            {
                // The smaller bound is the lower one, so the result grows with the value and with both bounds.
                var value = Child(0);
                var first = Child(1);
                var second = Child(2);
                return new GesWholeRange(
                    Math.Max(Math.Min(first.Lower, second.Lower), Math.Min(value.Lower, Math.Max(first.Lower, second.Lower))),
                    Math.Max(Math.Min(first.Upper, second.Upper), Math.Min(value.Upper, Math.Max(first.Upper, second.Upper))));
            }
            case GesComputedOp.Part when GesComputedTemporal.IsTemporal(node.Children[0].Type):
            {
                // A numeric part of a date or time value has the fixed range of its type.
                var (lower, upper) = GesSchemaTemporal.PartRange(node.Children[0].Type, node.Path[0])!.Value;
                return new GesWholeRange(lower, upper);
            }
            case GesComputedOp.Count:
                return new GesWholeRange(0, node.Children[0].Stored!.Max ?? MaximumCount);
            case GesComputedOp.PointCount:
                return new GesWholeRange(0, node.Children[0].Stored?.Max ?? MaximumCount);
            case GesComputedOp.Sum when node.Type == GesComputedType.Number:
            {
                // Every partial sum holds between no and all elements.
                GesWholeRange element;
                if (node.Children.Length > 1) element = Child(1);
                else
                {
                    var type = node.Children[0].Stored!.Element![0];
                    if (!type.Constraints.Integer) throw NotWhole(syntax, "the elements are no integers");
                    element = Declared(type);
                }

                return Product(syntax, new GesWholeRange(0, node.Children[0].Stored!.Max ?? MaximumCount), element);
            }
            default:
                throw NotWhole(syntax, "an integer takes whole literals, integer fields, counts, sums, parts of dates and times, + - *, abs, min, max, clamp, default and choices of them");
        }
    }

    // The declared range of a stored integer: all of Int64 without one and where a bound is a parameter.
    private static GesWholeRange Declared(GesResolvedType type)
        => type.Constraints is { Lower: { IsParameter: false } lower, Upper: { IsParameter: false } upper } && Exact(lower.Value) is { } from && Exact(upper.Value) is { } to
            ? new GesWholeRange(from, to)
            : GesWholeRange.Int64;

    // The bounds of a negated range, absent where they leave Int64.
    private static (long? Lower, long? Upper) Negated(GesWholeRange range) => (GesNumber.SubtractExact(0, range.Upper), GesNumber.SubtractExact(0, range.Lower));

    private GesWholeRange Product(GesSchemaExpressionSyntax syntax, GesWholeRange left, GesWholeRange right)
    {
        var range = Within(syntax, (GesNumber.MultiplyExact(left.Lower, right.Lower), GesNumber.MultiplyExact(left.Upper, right.Upper)), ordered: false);
        return range.Union(Within(syntax, (GesNumber.MultiplyExact(left.Lower, right.Upper), GesNumber.MultiplyExact(left.Upper, right.Lower)), ordered: false));
    }

    private GesWholeRange Within(GesSchemaExpressionSyntax syntax, (long? Lower, long? Upper) range, bool ordered = true)
    {
        if (range is not ({ } lower, { } upper)) throw Error(Code.InvalidExpression, syntax.Offset, "The result may leave Int64, which an integer does not; declare a range for what it reads.");
        return ordered ? new GesWholeRange(lower, upper) : new GesWholeRange(Math.Min(lower, upper), Math.Max(lower, upper));
    }

    private GesSchemaException NotWhole(GesSchemaExpressionSyntax syntax, string reason)
        => Error(Code.InvalidExpression, syntax.Offset, $"The expression is not whole: {reason}.");
}
