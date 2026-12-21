// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;
using Facts = GameEventScript.Generator.GesComputedFacts;

namespace GameEventScript.Generator;

// Date and time values in computed fields (specs/Schemas.md#computed-date-and-time): comparisons of two values of one type and
// their numeric parts, whole numbers with fixed ranges. Static code compares the counts the runtime's types order by and reads
// the parts as binary64; the dynamic form holds the values as the runtime's optional types, which a choice, `default` and
// `has value` pass on, and compares them through the temporal helpers of `GesComputed`.
internal sealed partial class GesComputedEmitter
{
    internal static bool IsTemporal(GesComputedType type) => type is >= GesComputedType.Instant and <= GesComputedType.Duration;

    // Whether any computed field of the types reads a date and time value, which the temporal helpers serve.
    internal static bool UsesTemporal(IEnumerable<GesResolvedComputed[]> types)
    {
        foreach (var computed in types)
            foreach (var field in computed)
                if (Temporal(field.Expression)) return true;
        return false;
    }

    private static bool Temporal(GesComputedNode node)
    {
        if (IsTemporal(node.Type)) return true;
        foreach (var child in node.Children)
            if (Temporal(child)) return true;
        return false;
    }

    // The count a value of the type orders by; an exact Duration, the only one binding lets compare in order, orders by its
    // milliseconds.
    private string OrderCount(GesComputedType type) => Name(type switch
    {
        GesComputedType.Instant => "EpochMilliseconds",
        GesComputedType.DateTime => "MillisecondCount",
        GesComputedType.Date => "DayCount",
        GesComputedType.Time => "MillisecondOfDay",
        GesComputedType.YearWeek => "WeekCount",
        GesComputedType.YearMonth => "MonthCount",
        _ => "Milliseconds"
    });

    private string Name(string pascal) => CamelCase ? GesSchemaPlanner.Camel(pascal) : pascal;

    // A numeric part of a value: a member of the runtime's type, of a DateTime's date or time, and in TypeScript a function of
    // the entry point `time` where the class holds no getter. `value` is the value's text, null-propagated with `?.` where
    // `optional` says so. TypeScript functions are returned by name, with the value they take.
    private (string Text, string? Function, string Operand) Part(GesComputedType type, string part, string value, bool optional)
    {
        var access = optional ? "?." : ".";
        if (type == GesComputedType.DateTime)
        {
            var time = part is "hour" or "minute" or "second" or "millisecond";
            value += access + Name(time ? "Time" : "Date");
            type = time ? GesComputedType.Time : GesComputedType.Date;
            access = ".";
        }

        var getter = type switch
        {
            GesComputedType.Date => part is "year" or "month" or "day",
            GesComputedType.YearWeek => false,
            GesComputedType.YearMonth => part != "days",
            _ => true
        };
        if (_ts && !getter) return ("", "__ges" + GesSchemaPlanner.Pascal(part), value);
        return (value + access + Name(GesSchemaPlanner.Pascal(part)), null, value);
    }

    // The facts of a numeric part: the fixed range of its type, nothing where the value is absent.
    private Facts TemporalPartFacts(GesComputedNode node, Analysis analysis)
    {
        var operand = Analyze(node.Children[0], analysis);
        var (lower, upper) = GesSchemaTemporal.PartRange(node.Children[0].Type, node.Path[0])!.Value;
        var facts = Range(lower, upper);
        facts.MayBeNothing = operand.MayBeNothing;
        return facts;
    }

    // A numeric part as binary64, NaN where the value is absent.
    private Text StaticTemporalPart(GesComputedNode node, string root)
    {
        var present = new List<string>();
        var value = IdentityOperand(node.Children[0], root, guarded: true, present);
        var (text, function, operand) = Part(node.Children[0].Type, node.Path[0], value, optional: false);
        var part = function is not null ? new Text($"{function}({operand})", 10)
            : _ts ? new Text(text, 10) : _swift ? new Text($"Double({text})", 10) : new Text($"(double){text}", 9);
        if (present.Count == 0) return part;
        return new Text($"{string.Join(" && ", present)} ? {part.Value} : {Nan}", 2);
    }

    // A comparison of two date and time values in static code: the conditions under which both are present, and the comparison
    // of the present values, by their counts or as the runtime's types compare equal.
    private (List<string> Present, string Compared, int Precedence) TemporalComparison(GesComputedNode node, string root)
    {
        var present = new List<string>();
        var a = IdentityOperand(node.Children[0], root, guarded: true, present);
        var b = IdentityOperand(node.Children[1], root, guarded: true, present);
        if (node.Op is GesComputedOp.Equal or GesComputedOp.NotEqual)
        {
            var equal = node.Op == GesComputedOp.Equal;
            // C# calls Equals, which a comparison of a field with itself does not warn of as == does.
            if (!_swift) return (present, (equal ? "" : "!") + a + (_ts ? ".equals(" : ".Equals(") + b + ")", equal ? 10 : 9);
            return (present, a + (equal ? " == " : " != ") + b, 5);
        }

        var symbol = node.Op switch
        {
            GesComputedOp.Less => " < ",
            GesComputedOp.LessOrEqual => " <= ",
            GesComputedOp.Greater => " > ",
            _ => " >= "
        };
        var count = OrderCount(node.Children[0].Type);
        return (present, a + "." + count + symbol + b + "." + count, 6);
    }

    // A comparison as asked for: false where an operand is absent in plain form, kept as an optional Bool otherwise.
    private Text StaticTemporalComparison(GesComputedNode node, Want want, string root)
    {
        var (present, compared, precedence) = TemporalComparison(node, root);
        var value = new Text(compared, precedence);
        if (present.Count == 0) return value;
        var when = string.Join(" && ", present);
        if (want == Want.Plain) return new Text(when + " && " + Wrap(value, 5), 4);
        return new Text($"{when} ? {Wrap(value, 3)} : {Null}", 2);
    }

    // A read of a date and time value in the dynamic form: the runtime's optional type, absent where a field on the way is.
    private string TemporalRead(string read, GesComputedType type, GesComputedReach reach)
    {
        if (reach.Nullable || _ts) return read;
        return _swift ? $"({read} as Ges{type}?)" : $"(Ges{type}?){read}";
    }

    // A numeric part in the dynamic form: an integer, nothing where the value is absent.
    private string DynamicTemporalPart(GesComputedNode node, string root)
    {
        var value = Expression(node.Children[0], root);
        var (text, function, operand) = Part(node.Children[0].Type, node.Path[0], "(" + value + ")", optional: true);
        return function is not null ? Call("ReadPart", operand, function) : Call("Read", text);
    }

    // A comparison in the dynamic form, through the temporal helpers.
    private string DynamicTemporalComparison(GesComputedNode node, string root)
    {
        var a = Expression(node.Children[0], root);
        var b = Expression(node.Children[1], root);
        if (node.Op is GesComputedOp.Equal or GesComputedOp.NotEqual) return Call("EqualTemporal", a, b, Flag(node.Op == GesComputedOp.NotEqual));
        return Call("CompareTemporal", a, b, ((int)(node.Op - GesComputedOp.Less)).ToString(CultureInfo.InvariantCulture));
    }
}
