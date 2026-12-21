// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Generator;

// The date and time values of generated code (specs/Schemas.md#date-and-time): every language holds them as the runtime's
// GesInstant to GesDuration. A scalar type encodes its count as an integer with a range, so the emitters write and read it
// through an integer view of its encoding; a Duration holds its parts as Corners, each an integer with its range.
internal static class GesTemporalPlan
{
    internal static bool IsScalar(GesPlanValue value) => value.Encoding.Kind == GesLayoutKind.Temporal && value.Encoding.TemporalKind != GesSchemaTypeKind.Duration;

    internal static bool IsDuration(GesPlanValue value) => value.Encoding.Kind == GesLayoutKind.Temporal && value.Encoding.TemporalKind == GesSchemaTypeKind.Duration;

    // The type of a value in every language, which shares the runtime's names.
    internal static string TypeName(GesSchemaTypeKind kind) => "Ges" + kind;

    // The count of a scalar type as an integer with its range, at the value's node.
    internal static GesPlanValue Count(GesPlanValue value) => new()
    {
        Base = value.Base,
        Label = value.Label,
        Node = value.Node,
        Encoding = new GesLayoutEncoding
        {
            Kind = GesLayoutKind.Integer,
            Type = "Number",
            Unit = "none",
            Range = true,
            Lower = value.Encoding.Lower,
            MaxIndex = value.Encoding.MaxIndex,
            Width = value.Encoding.Width
        }
    };

    // The member that holds the count of a scalar type, in Pascal case for C# and camel case for Swift and TypeScript.
    internal static string CountMember(GesSchemaTypeKind kind, bool camel)
    {
        var name = kind switch
        {
            GesSchemaTypeKind.Instant => "EpochMilliseconds",
            GesSchemaTypeKind.DateTime => "MillisecondCount",
            GesSchemaTypeKind.Date => "DayCount",
            GesSchemaTypeKind.Time => "MillisecondOfDay",
            GesSchemaTypeKind.YearWeek => "WeekCount",
            _ => "MonthCount"
        };
        return camel ? GesSchemaPlanner.Camel(name) : name;
    }

    // The value of a checked count: C# `GesDate.FromDayCount(count)`, Swift `try! GesDate(dayCount: count)`, whose range the
    // caller has checked, and TypeScript `new GesDate(count)`.
    internal static string CSharpValue(GesSchemaTypeKind kind, string count) => $"{TypeName(kind)}.From{CountMember(kind, false)}({count})";

    internal static string SwiftValue(GesSchemaTypeKind kind, string count) => $"try! {TypeName(kind)}({CountMember(kind, true)}: {count})";

    internal static string TypeScriptValue(GesSchemaTypeKind kind, string count) => $"new {TypeName(kind)}({count})";

    // The name of a type in camel case, as Swift's GesValue cases and accessors and TypeScript's members spell it: `dateTime`.
    internal static string Camel(GesSchemaTypeKind kind) => GesSchemaPlanner.Camel(kind.ToString());

    // The parts that a Duration of the form does not hold, which must be zero, as their members.
    internal static string[] Excluded(GesPlanValue value)
    {
        return value.Encoding.DurationForm switch
        {
            GesSchemaDurationForm.Exact => ["Months", "Days"],
            GesSchemaDurationForm.Calendar => ["Milliseconds"],
            _ => []
        };
    }

    // The condition that the parts of a Duration in locals `<part><node>` have different signs, or null when it holds a single
    // part, whose sign is always its own, or for corners of other values.
    internal static string? MixedSigns(GesPlanValue value, string node)
    {
        if (value.Encoding.Kind != GesLayoutKind.Temporal || value.Corners.Count < 2) return null;
        var positive = string.Join(" || ", value.Corners.ConvertAll(part => part.Label + node + " > 0"));
        var negative = string.Join(" || ", value.Corners.ConvertAll(part => part.Label + node + " < 0"));
        return $"({positive}) && ({negative})";
    }

    // The arguments of a Duration's parts in locals `<part><node>`, zero for the parts the form does not hold.
    internal static string Parts(GesPlanValue value, string node, bool labels = false)
    {
        string Part(string name) => (labels ? name + ": " : "") + (value.Corners.Exists(part => part.Label == name) ? name + node : "0");
        return $"{Part("months")}, {Part("days")}, {Part("milliseconds")}";
    }
}
