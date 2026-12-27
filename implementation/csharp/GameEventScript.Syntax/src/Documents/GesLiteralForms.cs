// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Syntax;

// The explicit data forms such as `:Range(from: 1, to: 5)`: their lowercase type names and parameters.
internal static class GesLiteralForms
{
    internal static bool IsType(string name) => name is "nothing" or "number" or "percentage" or "boolean" or "text" or "tag" or "list" or "map" or "dice" or "bytes" or "vector" or "point" or "range" or "series" or "message" or "handler" or "handlerSet" or "record" or "type" or "failure" || IsTemporal(name);
    // The date and time forms (specs/Semantics/Time.md#constructors).
    internal static bool IsTemporal(string name) => name is "instant" or "dateTime" or "date" or "time" or "yearWeek" or "yearMonth" or "duration";
    // The most parameters any form takes, so readers can reject longer label lists before decoding them.
    internal const int MaxParameters = 8;

    // Returns parameter positions in evaluation order, without reordering evaluation of source arguments.
    internal static int[]? Positions(string type, IReadOnlyList<string> labels)
    {
        // `:HandlerSet(...)` takes any number of unlabeled Handlers.
        if (type == "handlerSet")
        {
            var positions = new int[labels.Count];
            for (var i = 0; i < positions.Length; i++)
            {
                if (labels[i] != "_") return null;
                positions[i] = i;
            }

            return positions;
        }

        if (IsTemporal(type)) return TemporalPositions(type, labels);

        var parameters = type switch
        {
            "number" => new[]
            {
                "value",
                "unit"
            },
            "range" => new[]
            {
                "from",
                "to",
                "step"
            },
            "series" => new[]
            {
                "kind",
                "offset"
            },
            "record" => new[]
            {
                "type",
                "fields"
            },
            "message" => new[]
            {
                "value",
                "tags"
            },
            "failure" => new[]
            {
                "tag",
                "details"
            },
            // `utf8` replaces `value` for the UTF-8 conversion between Text and Bytes.
            "text" or "bytes" => new[]
            {
                "value",
                "utf8"
            },
            _ => new[]
            {
                "value"
            }
        };
        if (labels.Count > parameters.Length || labels.Count == 0 && type != "nothing")
            return null;
        var result = new int[labels.Count];
        var used = new bool[parameters.Length];
        for (var i = 0; i < labels.Count; i++)
        {
            var position = labels[i] == "_" ? i : Array.IndexOf(parameters, labels[i]);
            if (position < 0 || used[position])
                return null;
            used[position] = true;
            result[i] = position;
        }

        if (type == "record" && (!used[0] || !used[1]) || type == "range" && (labels.Count > 1 || labels[0] != "_") && (!used[0] || !used[1]))
            return null;
        if (type is "text" or "bytes")
            return used[0] != used[1] ? result : null;
        if (type != "nothing" && !used[0])
            return null;
        return result;
    }

    // The parameters of the date and time forms: positional arguments take this order, and labels are the part names.
    // Position 0 also holds the single unlabeled argument of the cast, `:Date("2026-12-16")`, and the `at` of
    // `(at, offset:)`; parameters without a name take no label.
    private static string[] TemporalParameters(string type) => type switch
    {
        "instant" => ["", "", "offset", "epochMilliseconds"],
        "dateTime" => ["year", "month", "day", "hour", "minute", "second", "millisecond", "offset"],
        "date" => ["year", "month", "day", "offset"],
        "time" => ["hour", "minute", "second", "millisecond", "offset"],
        "yearWeek" => ["weekYear", "week"],
        "yearMonth" => ["year", "month"],
        _ => ["", "years", "months", "weeks", "days", "hours", "minutes", "seconds", "milliseconds"]
    };

    // Positions of the shapes a date or time form takes beyond the single unlabeled cast (specs/Semantics/Time.md#constructors):
    // parts by position or label; `(at, offset:)`; `:DateTime(date, time)`; `:Instant(dt, offset:)`,
    // `:Instant(date, time, offset:)` and `:Instant(epochMilliseconds:)`; any labeled parts of a Duration.
    private static int[]? TemporalPositions(string type, IReadOnlyList<string> labels)
    {
        // A single unlabeled argument is the cast.
        if (labels.Count == 1 && labels[0] == "_") return [0];
        var parameters = TemporalParameters(type);
        if (labels.Count == 0 && type != "duration" || labels.Count > MaxParameters) return null;
        var offset = Array.IndexOf(parameters, "offset");
        var result = new int[labels.Count];
        var used = new bool[parameters.Length];
        for (var i = 0; i < labels.Count; i++)
        {
            var position = labels[i] == "_" ? i : labels[i].Length == 0 ? -1 : Array.IndexOf(parameters, labels[i]);
            if (position < 0 || position >= parameters.Length || used[position] || type == "duration" && labels[i] == "_") return null;
            used[position] = true;
            result[i] = position;
        }

        // `(at, offset:)`: an unlabeled value and the offset, nothing else.
        if (offset >= 0 && used[offset])
        {
            if (type == "instant") return labels.Count >= 2 && labels[0] == "_" && labels[labels.Count - 1] == "offset" && (labels.Count == 2 || labels[1] == "_") ? result : null;
            return labels.Count == 2 && labels[0] == "_" ? result : null;
        }

        switch (type)
        {
            case "instant": return labels.Count == 1 && labels[0] == "epochMilliseconds" ? result : null;
            // Any labeled parts, none included, which is zero.
            case "duration": return result;
            // `:DateTime(date, time)` or at least year to minute.
            case "dateTime": return labels.Count == 2 && labels[0] == "_" && labels[1] == "_" || used[0] && used[1] && used[2] && used[3] && used[4] ? result : null;
            case "date": return used[0] && used[1] && used[2] ? result : null;
            case "time": return used[0] && used[1] ? result : null;
            default: return used[0] && used[1] ? result : null;
        }
    }

    // A built-in form name is the capitalized spelling of its type, such as `Range`.
    internal static bool IsBuiltinName(string name)
    {
        var builtin = FormName(name);
        return IsType(builtin) && name == char.ToUpperInvariant(builtin[0]) + builtin.Substring(1);
    }

    // The type name of the form a built-in name such as `Range` or `HandlerSet` writes.
    internal static string FormName(string name) => name switch
    {
        "HandlerSet" => "handlerSet",
        "DateTime" => "dateTime",
        "YearWeek" => "yearWeek",
        "YearMonth" => "yearMonth",
        _ => name.ToLowerInvariant()
    };

    // A record type name of a document schema: a type name that names no built-in type.
    internal static bool IsRecordTypeName(string name) => GesText.IsTypeName(name) && !IsBuiltinName(name);
}
