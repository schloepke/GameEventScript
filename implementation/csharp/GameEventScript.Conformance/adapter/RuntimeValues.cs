// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

internal static class RuntimeValues
{
    internal static GameEventScriptMessage DecodeMessage(JsonElement message)
    {
        Fields(message, "name", "args", "tags");
        var name = message.GetProperty("name").GetString();
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("Message name required.");
        var arguments = new List<GesMessageArgument>();
        foreach (var arg in message.GetProperty("args").EnumerateArray())
        {
            Fields(arg, "name", "value");
            arguments.Add(new GesMessageArgument(arg.GetProperty("name").GetString() ?? throw new ArgumentException("Argument name required."), Decode(arg.GetProperty("value"))));
        }
        var tags = message.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString() ?? throw new ArgumentException("Tag required.")).ToArray();
        return GameEventScriptMessage.Create(name, arguments.ToArray(), tags);
    }

    internal static void Fields(JsonElement value, params string[] fields)
    {
        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Count() != fields.Length || value.EnumerateObject().Any(p => !fields.Contains(p.Name)))
            throw new ArgumentException("Invalid runtime transport fields.");
    }

    // The ISO text of a date or time transport value.
    private static string Text(JsonElement value, string type) => value.GetProperty("value").GetString() ?? throw new ArgumentException(type + " text required.");

    internal static GesValue Decode(JsonElement value)
    {
        var type = value.GetProperty("type").GetString();
        if (type is ":Vector" or ":Point")
        {
            if (value.TryGetProperty("unit", out _)) Fields(value, "type", "x", "y", "z", "unit");
            else Fields(value, "type", "x", "y", "z");
            var x = ParseNumber(value.GetProperty("x").GetString()!);
            var y = ParseNumber(value.GetProperty("y").GetString()!);
            var z = ParseNumber(value.GetProperty("z").GetString()!);
            return type == ":Vector" ? GesValue.GesVector(x, y, z, ReadUnit(value)) : GesValue.GesPoint(x, y, z, ReadUnit(value));
        }
        if (type is ":Box" or ":Poly" or ":Disc" && !value.TryGetProperty("entries", out _))
        {
            // A shape of the geometry library: unitless Points and the unit of the whole shape. A Record of that name has entries.
            var fields = type switch { ":Box" => new[] { "type", "lower", "upper" }, ":Poly" => new[] { "type", "points" }, _ => new[] { "type", "center", "radius" } };
            Fields(value, value.TryGetProperty("unit", out _) ? [.. fields, "unit"] : fields);
            var shapeUnit = ReadUnit(value);
            if (type == ":Disc") return new GesDisc(UnitlessPoint(value.GetProperty("center")), ParseNumber(value.GetProperty("radius").GetString()!)).ToValue(shapeUnit);
            if (type == ":Box") return new GesBox(UnitlessPoint(value.GetProperty("lower")), UnitlessPoint(value.GetProperty("upper"))).ToValue(shapeUnit);
            return new GesPoly(value.GetProperty("points").EnumerateArray().Select(UnitlessPoint).ToArray()).ToValue(shapeUnit);
        }
        if (type is ":Range.int64" or ":Range.binary64")
        {
            Fields(value, "type", "from", "to", "step");
            var from = value.GetProperty("from").GetString()!;
            var to = value.GetProperty("to").GetString()!;
            var step = value.GetProperty("step").GetString()!;
            return type == ":Range.int64"
                ? GesValue.GesRange(long.Parse(from, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), long.Parse(to, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                    long.Parse(step, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture))
                : GesValue.GesRange(ParseNumber(from), ParseNumber(to), ParseNumber(step));
        }
        if (type == ":Message")
        {
            Fields(value, "type", "message");
            return GesValue.GesMessage(DecodeMessage(value.GetProperty("message")));
        }
        if (type != ":Map" && type is not null && Regex.IsMatch(type, @"\A:[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*\z") && value.TryGetProperty("entries", out var recordEntries))
        {
            var formed = value.TryGetProperty("form", out _);
            if (!formed) Fields(value, "type", "entries");
            foreach (var entry in recordEntries.EnumerateArray()) Fields(entry, "key", "value");
            var recordKeys = recordEntries.EnumerateArray().Select(item => item.GetProperty("key").GetString() ?? throw new ArgumentException("Record key required.")).ToArray();
            var recordValues = recordEntries.EnumerateArray().Select(item => Decode(item.GetProperty("value"))).ToArray();
            return formed ? RecordForms.Build(value, type[1..], recordKeys, recordValues) : GesValue.GesRecord(type[1..], recordKeys, recordValues);
        }
        if (type == ":Failure")
        {
            var hasDetails = value.TryGetProperty("details", out var details);
            if (hasDetails) Fields(value, "type", "tag", "details");
            else Fields(value, "type", "tag");
            return GesValue.Failure(value.GetProperty("tag").GetString()!, hasDetails ? Decode(details) : default);
        }
        if (type == ":Nothing") Fields(value, "type");
        else if (type is ":Quantity.int64" or ":Quantity.binary64") Fields(value, "type", "value", "unit");
        else Fields(value, "type", type == ":List" ? "items" : type == ":Map" ? "entries" : type == ":Dice" ? "rolls" : "value");
        if (type == ":Map")
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var handles = new HashSet<GesHandle>();
            foreach (var entry in value.GetProperty("entries").EnumerateArray())
            {
                if (entry.TryGetProperty("handle", out var handle))
                {
                    Fields(entry, "handle", "value");
                    if (!handles.Add(GesHandle.Parse(handle.GetString() ?? throw new ArgumentException("Handle key required.")))) throw new ArgumentException("Duplicate map key.");
                    continue;
                }
                Fields(entry, "key", "value");
                if (!keys.Add(entry.GetProperty("key").GetString() ?? throw new ArgumentException("Map key required."))) throw new ArgumentException("Duplicate map key.");
            }
            if (handles.Count > 0)
            {
                var entries = value.GetProperty("entries").EnumerateArray().ToArray();
                return GesValue.GesMapOfKeys(
                    entries.Select(item => item.TryGetProperty("handle", out var key) ? GesValue.GesHandle(GesHandle.Parse(key.GetString()!)) : GesValue.GesText(item.GetProperty("key").GetString()!)).ToArray(),
                    entries.Select(item => Decode(item.GetProperty("value"))).ToArray());
            }
        }
        var unit = type is ":Quantity.int64" or ":Quantity.binary64" ? ReadUnit(value) : GesQuantityUnit.UnitNone;
        return type switch
        {
            ":Nothing" => GesValue.GesNothing(),
            ":Text" => GesValue.GesText(value.GetProperty("value").GetString() ?? throw new ArgumentException("Text value required.")),
            ":Boolean" => value.GetProperty("value").GetString() switch
            {
                "true" => GesValue.GesBoolean(true),
                "false" => GesValue.GesBoolean(false),
                _ => throw new ArgumentException("Invalid Boolean transport.")
            },
            ":Number.int64" or ":Quantity.int64" => GesValue.GesInteger(long.Parse(value.GetProperty("value").GetString()!, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), unit),
            ":Number.binary64" or ":Quantity.binary64" => GesValue.GesFloat(ParseNumber(value.GetProperty("value").GetString()!), unit),
            ":Percentage" => GesValue.GesPercentage(ParseNumber(value.GetProperty("value").GetString()!)),
            ":List" => GesValue.GesList(value.GetProperty("items").EnumerateArray().Select(Decode).ToArray()),
            ":Tag" => GesValue.GesTag(value.GetProperty("value").GetString() ?? throw new ArgumentException("Tag value required.")),
            ":Handle" => GesValue.GesHandle(GesHandle.Parse(value.GetProperty("value").GetString() ?? throw new ArgumentException("Handle text required."))),
            ":HandlerSet" => GesValue.ParseLiteralStrict(value.GetProperty("value").GetString() ?? throw new ArgumentException("Handler set text required.")) is { ValueKind: GesBytecodeTypeKind.HandlerSet } set ? set : throw new ArgumentException("Invalid handler set text."),
            ":Handler" => GesValue.ParseLiteralStrict(value.GetProperty("value").GetString() ?? throw new ArgumentException("Handler text required.")) is { ValueKind: GesBytecodeTypeKind.Handler } handler ? handler : throw new ArgumentException("Invalid handler text."),
            ":Instant" => GesValue.GesInstant(GesInstant.Parse(Text(value, "Instant")) ?? throw new ArgumentException("Invalid Instant text.")),
            ":DateTime" => GesValue.GesDateTime(GesDateTime.Parse(Text(value, "DateTime")) ?? throw new ArgumentException("Invalid DateTime text.")),
            ":Date" => GesValue.GesDate(GesDate.Parse(Text(value, "Date")) ?? throw new ArgumentException("Invalid Date text.")),
            ":Time" => GesValue.GesTime(GesTime.Parse(Text(value, "Time")) ?? throw new ArgumentException("Invalid Time text.")),
            ":YearWeek" => GesValue.GesYearWeek(GesYearWeek.Parse(Text(value, "YearWeek")) ?? throw new ArgumentException("Invalid YearWeek text.")),
            ":YearMonth" => GesValue.GesYearMonth(GesYearMonth.Parse(Text(value, "YearMonth")) ?? throw new ArgumentException("Invalid YearMonth text.")),
            ":Duration" => GesValue.GesDuration(GesDuration.Parse(Text(value, "Duration")) ?? throw new ArgumentException("Invalid Duration text.")),
            ":Type" => GesValue.GesType(GesTypeReference.Parse(value.GetProperty("value").GetString() ?? throw new ArgumentException("Type text required."))),
            ":Bytes" => GesValue.GesBytes(Convert.FromHexString(value.GetProperty("value").GetString() ?? throw new ArgumentException("Bytes value required."))),
            ":Dice" => GesValue.GesDice(value.GetProperty("rolls").EnumerateArray().Select(roll => roll.GetInt32() > 0 ? roll.GetInt32() : throw new ArgumentException("Positive roll required.")).ToArray()),
            ":Map" => GesValue.GesMap(value.GetProperty("entries").EnumerateArray().Select(item => item.GetProperty("key").GetString()!).ToArray(),
                value.GetProperty("entries").EnumerateArray().Select(item => Decode(item.GetProperty("value"))).ToArray()),
            _ => throw new ArgumentException("Unsupported runtime value transport.")
        };
    }

    internal static object EncodeMessage(GameEventScriptMessage message) => new
    {
        name = message.Name,
        tags = message.Tags.ToArray(),
        args = Enumerable.Range(0, message.Arguments.Count).Select(index => new { name = message.Arguments.NameAt(index), value = Encode(message.Arguments.ValueAt(index)) }).ToArray()
    };

    internal static object Encode(GesValue value)
    {

        switch (value.ValueKind)
        {
            case GesBytecodeTypeKind.Nothing when value.FailureTag is { } tag:
                return value.FailureDetails is { IsNothing: false } details ? new { type = ":Failure", tag, details = Encode(details) } : new { type = ":Failure", tag };
            case GesBytecodeTypeKind.Nothing: return new { type = ":Nothing" };
            case GesBytecodeTypeKind.Boolean: return new { type = ":Boolean", value = value.AsBoolean() ? "true" : "false" };
            case GesBytecodeTypeKind.Text: return new { type = ":Text", value = value.AsText() };
            case GesBytecodeTypeKind.Tag: return new { type = ":Tag", value = value.AsText() };
            case GesBytecodeTypeKind.Dice: return new { type = ":Dice", rolls = value.AsDice().ToArray() };
            case GesBytecodeTypeKind.Handle: return new { type = ":Handle", value = value.Handle!.ToString() };
            case GesBytecodeTypeKind.Type: return new { type = ":Type", value = value.TypeReference!.Text };
            case GesBytecodeTypeKind.Instant: return new { type = ":Instant", value = value.AsInstant()!.Value.ToString() };
            case GesBytecodeTypeKind.DateTime: return new { type = ":DateTime", value = value.AsDateTime()!.Value.ToString() };
            case GesBytecodeTypeKind.Date: return new { type = ":Date", value = value.AsDate()!.Value.ToString() };
            case GesBytecodeTypeKind.Time: return new { type = ":Time", value = value.AsTime()!.Value.ToString() };
            case GesBytecodeTypeKind.YearWeek: return new { type = ":YearWeek", value = value.AsYearWeek()!.Value.ToString() };
            case GesBytecodeTypeKind.YearMonth: return new { type = ":YearMonth", value = value.AsYearMonth()!.Value.ToString() };
            case GesBytecodeTypeKind.Duration: return new { type = ":Duration", value = value.AsDuration()!.Value.ToString() };
            case GesBytecodeTypeKind.HandlerSet: return new { type = ":HandlerSet", value = value.ToString() };
            case GesBytecodeTypeKind.Handler: return new { type = ":Handler", value = value.ToString() };
            case GesBytecodeTypeKind.Bytes: return new { type = ":Bytes", value = Convert.ToHexString(value.AsBytes()).ToLowerInvariant() };
            case GesBytecodeTypeKind.Integer: return Numeric(value, "int64", value.AsInteger().ToString(CultureInfo.InvariantCulture));
            case GesBytecodeTypeKind.Float: return Numeric(value, "binary64", value.AsNumber().ToString("R", CultureInfo.InvariantCulture));
            case GesBytecodeTypeKind.Percentage: return new { type = ":Percentage", value = value.AsNumber().ToString("R", CultureInfo.InvariantCulture) };
            case GesBytecodeTypeKind.List: return new { type = ":List", items = Enumerable.Range(0, value.AsList().Length).Select(index => Encode(value.AsList()[index])).ToArray() };
            case GesBytecodeTypeKind.Vector:
            case GesBytecodeTypeKind.Point:
                var spatial = new Dictionary<string, object>
                {
                    ["type"] = value.ValueKind == GesBytecodeTypeKind.Vector ? ":Vector" : ":Point",
                    ["x"] = value.X.ToString("R", CultureInfo.InvariantCulture),
                    ["y"] = value.Y.ToString("R", CultureInfo.InvariantCulture),
                    ["z"] = value.Z.ToString("R", CultureInfo.InvariantCulture)
                };
                if (value.ValueUnit != GesQuantityUnit.UnitNone) spatial["unit"] = ":" + value.ValueUnit.ToTypeName();
                return spatial;
            case GesBytecodeTypeKind.Range:
                if (value.IntegerRange is { } integerRange)
                    return new
                    {
                        type = ":Range.int64",
                        from = integerRange.From.ToString(CultureInfo.InvariantCulture),
                        to = integerRange.To.ToString(CultureInfo.InvariantCulture),
                        step = integerRange.Step.ToString(CultureInfo.InvariantCulture)
                    };
                var range = value.FloatRange!;
                return new
                {
                    type = ":Range.binary64",
                    from = range.From.ToString("R", CultureInfo.InvariantCulture),
                    to = range.To.ToString("R", CultureInfo.InvariantCulture),
                    step = range.Step.ToString("R", CultureInfo.InvariantCulture)
                };
            case GesBytecodeTypeKind.Message: return new { type = ":Message", message = EncodeMessage(value.Message!) };
            case GesBytecodeTypeKind.Custom when Geometry(value) is { } geometry:
                return geometry;
            case GesBytecodeTypeKind.Custom:
            case GesBytecodeTypeKind.Map:
                var map = value.MaterializedMap()!;
                return new
                {
                    type = value.ValueKind == GesBytecodeTypeKind.Map ? ":Map" : ":" + value.CustomTypeName,
                    entries = Enumerable.Range(0, map.Length).Select(index => map.HandleKey(index) is { } handle
                        ? (object)new { handle = handle.ToString(), value = Encode(map.ValueAt(index)) }
                        : new { key = map.KeyAt(index), value = Encode(map.ValueAt(index)) }).ToArray()
                };
            default: throw new ArgumentException("Unsupported observed runtime value kind: " + value.ValueKind);
        }
    }
    private static GesPoint UnitlessPoint(JsonElement point)
    {
        Fields(point, "type", "x", "y", "z");
        if (point.GetProperty("type").GetString() != ":Point") throw new ArgumentException("A geometry point is a unitless :Point.");
        return new GesPoint(ParseNumber(point.GetProperty("x").GetString()!), ParseNumber(point.GetProperty("y").GetString()!), ParseNumber(point.GetProperty("z").GetString()!));
    }

    // A Box, Poly or Disc of the geometry library, whose unit the public API reads only by asking for one.
    private static Dictionary<string, object>? Geometry(GesValue value)
    {
        foreach (var unit in Enum.GetValues<GesQuantityUnit>())
        {
            Dictionary<string, object>? result = null;
            if (GesBox.FromValue(value, unit) is { } box) result = new() { ["type"] = ":Box", ["lower"] = Unitless(box.Min), ["upper"] = Unitless(box.Max) };
            else if (GesPoly.FromValue(value, unit) is { } poly) result = new() { ["type"] = ":Poly", ["points"] = poly.Points.Select(Unitless).ToArray() };
            else if (GesDisc.FromValue(value, unit) is { } disc) result = new() { ["type"] = ":Disc", ["center"] = Unitless(disc.Center), ["radius"] = disc.Radius.ToString("R", CultureInfo.InvariantCulture) };
            if (result is null) continue;
            if (unit != GesQuantityUnit.UnitNone) result["unit"] = ":" + unit.ToTypeName();
            return result;
        }

        return null;
    }

    private static object Unitless(GesPoint point) => new Dictionary<string, object>
    {
        ["type"] = ":Point",
        ["x"] = point.X.ToString("R", CultureInfo.InvariantCulture),
        ["y"] = point.Y.ToString("R", CultureInfo.InvariantCulture),
        ["z"] = point.Z.ToString("R", CultureInfo.InvariantCulture)
    };

    private static GesQuantityUnit ReadUnit(JsonElement value) => !value.TryGetProperty("unit", out var unit)
        ? GesQuantityUnit.UnitNone
        : unit.GetString() is { } name && name.StartsWith(":", StringComparison.Ordinal) && name != ":\u00B0" && GesQuantityUnits.ParseTypeName(name.Substring(1)) is { } parsed
            ? parsed
            : throw new ArgumentException("Invalid numeric unit.");

    internal static double ParseNumber(string text)
    {
        if (text == "NaN") return double.NaN;
        if (text == "Infinity") return double.PositiveInfinity;
        if (text == "-Infinity") return double.NegativeInfinity;
        if (!Regex.IsMatch(text, @"\A[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant)) throw new ArgumentException("Invalid Binary64 text.");
        var result = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (!double.IsFinite(result)) throw new ArgumentException("Binary64 decimal overflow.");
        return result;
    }

    private static object Numeric(GesValue value, string storage, string text)
    {
        var result = new Dictionary<string, object> { ["type"] = (value.ValueUnit == GesQuantityUnit.UnitNone ? ":Number." : ":Quantity.") + storage, ["value"] = text };
        if (value.ValueUnit != GesQuantityUnit.UnitNone) result["unit"] = ":" + value.ValueUnit.ToTypeName();
        return result;
    }

}
