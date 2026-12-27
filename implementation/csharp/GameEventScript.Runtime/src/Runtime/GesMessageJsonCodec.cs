// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Runtime.GesJson;

namespace GameEventScript.Runtime;

internal sealed class GesMessageJsonCodec
{
    private int _items;
    private void Enter(int depth)
    {
        if (depth > 64 || ++_items > 65536)
            throw Error("message.resourceLimit");
    }

    private static GesValue Text(string text) => GesValue.GesText(text);
    private static GesValue Typed(string type, params (string, GesValue)[] fields)
    {
        var result = new (string, GesValue)[fields.Length + 1];
        result[0] = ("type", Text(type));
        System.Array.Copy(fields, 0, result, 1, fields.Length);
        return Object(result);
    }

    internal static GesValue Envelope(GesValue root, string content)
    {
        Fields(root, "version", content);
        var version = Get(root, "version");
        if (version.Kind != Integer || version.IntegerValue != 1)
            throw Error("message.unsupportedVersion");
        return Get(root, content);
    }

    private static GesValue Get(GesValue value, string key) => value.AsMap()?.Get(key) ?? throw Error();
    private static string String(GesValue value) => value.Kind == GesBytecodeTypeKind.Text ? value.TextValue : throw Error();
    private static void Fields(GesValue value, params string[] names)
    {
        if (value.Kind != Map || value.AsMap() is not { } map || map.Length != names.Length)
            throw Error();
        foreach (var name in names)
            if (!map.ContainsKey(name))
                throw Error();
    }

    private static GesValue SignatureLabels(GesMessageSignature signature)
    {
        var labels = new GesValue[signature.Parameters.Count];
        for (var i = 0; i < labels.Length; i++)
            labels[i] = Text(signature.Parameters[i]);
        return Array(labels);
    }

    // The `name` and `labels` of a Handler or of one handler of a handler set.
    private static GesMessageSignature DecodeSignature(GesValue value)
    {
        var labels = List(Get(value, "labels"));
        var names = new string[labels.Length];
        for (var i = 0; i < labels.Length; i++)
        {
            names[i] = String(labels[i]);
            if (names[i] != "_" && !GesText.IsFieldName(names[i]))
                throw Error();
        }

        try
        {
            return GesMessageSignature.Create(MessageName(Get(value, "name")), names);
        }
        catch (ArgumentException)
        {
            throw Error();
        }
    }

    private static GesValue[] List(GesValue value) => value.Kind == GesBytecodeTypeKind.List && value.ObjectValue is GesValue[] items ? items : throw Error();
    // Units use their canonical symbols, for example "m/s"; the empty string is unitless.
    private static GesQuantityUnit Unit(GesValue value) => GesQuantityUnits.ParseSymbol(String(value)) ?? throw Error();
    private static string UnitName(GesQuantityUnit unit) => unit == GesQuantityUnit.UnitNone ? "" : unit.IsNumericUnit() ? unit.ToSuffix() : throw Error();
    private static GesValue Number(GesValue value)
    {
        var text = String(value);
        if (text.Contains("%"))
            throw Error();
        var number = GesTextNumberCast.Read(text, 0, text.Length, percentage: false, allowGrouping: false);
        if (number is not { } result || result.Kind is not (Integer or Float) || result.Unit != 0)
            throw Error();
        return result;
    }

    private static string MessageName(GesValue value)
    {
        var name = String(value);
        if (!GesText.IsMessageName(name))
            throw Error();
        return name;
    }

    private static string NumberText(GesValue value) => value.Kind == Integer ? value.IntegerValue.ToString(CultureInfo.InvariantCulture) : GesNumber.FormatCanonicalFloat(value.FloatValue);
    internal GesValue EncodeMessage(GameEventScriptMessage message, int depth)
    {
        Enter(depth);
        MessageName(Text(message.Name));
        var args = new GesValue[message.Arguments.Count];
        for (var i = 0; i < args.Length; i++)
            args[i] = Object(("name", Text(message.Arguments.NameAt(i))), ("value", Encode(message.Arguments[i], depth + 1)));
        var tags = new GesValue[message.Tags.Count];
        for (var i = 0; i < tags.Length; i++)
            tags[i] = Text(message.Tags[i]);
        return Object(("name", Text(message.Name)), ("args", Array(args)), ("tags", Array(tags)));
    }

    internal GameEventScriptMessage DecodeMessage(GesValue value, int depth)
    {
        Enter(depth);
        Fields(value, "name", "args", "tags");
        var args = List(Get(value, "args"));
        var arguments = new GesMessageArgument[args.Length];
        for (var i = 0; i < args.Length; i++)
        {
            Fields(args[i], "name", "value");
            var label = String(Get(args[i], "name"));
            if (label != "_" && !GesText.IsFieldName(label))
                throw Error();
            arguments[i] = new(label, Decode(Get(args[i], "value"), depth + 1));
        }

        var tags = List(Get(value, "tags"));
        var names = new string[tags.Length];
        for (var i = 0; i < tags.Length; i++)
        {
            names[i] = String(tags[i]);
            if (!GesTagRules.IsValidTagName(names[i]))
                throw Error();
        }

        try
        {
            return GameEventScriptMessage.Create(MessageName(Get(value, "name")), arguments, names);
        }
        catch (ArgumentException)
        {
            throw Error();
        }
    }

    internal GesValue Encode(GesValue value, int depth)
    {
        Enter(depth);
        switch (value.Kind)
        {
            case Nothing when value.IsFailure:
            {
                var tag = ("tag", Text(value.FailureTag!));
                return value.FailureDetails is { IsNothing: false } details ? Typed("Failure", tag, ("details", Encode(details, depth + 1))) : Typed("Failure", tag);
            }
            case Nothing:
                return Typed("Nothing");
            case Integer:
            case Float:
                return Typed("Number", ("value", Text(NumberText(value))), ("unit", Text(UnitName(value.Unit))));
            case Percentage:
                return Typed("Percentage", ("value", Text(GesNumber.FormatCanonicalFloat(value.FloatValue))));
            case GesBytecodeTypeKind.Boolean:
                return Typed("Boolean", ("value", value));
            case GesBytecodeTypeKind.Text:
                return Typed("Text", ("value", value));
            case Tag:
                return Typed("Tag", ("value", Text(value.TextValue)));
            case GesBytecodeTypeKind.List:
                var source = value.AsList();
                var values = new GesValue[source.Length];
                for (var i = 0; i < values.Length; i++)
                    values[i] = Encode(source[i], depth + 1);
                return Typed("List", ("items", Array(values)));
            case Map:
            case Custom:
                var map = value.MaterializedMap() ?? throw Error();
                var entries = new GesValue[map.Length];
                for (var i = 0; i < entries.Length; i++)
                {
                    var key = map.HandleKey(i) is { } handleKey ? EncodeHandle(handleKey, depth + 1) : Text(map.KeyAt(i));
                    entries[i] = Object(("key", key), ("value", Encode(map.ValueAt(i), depth + 1)));
                }

                if (value.Kind == Map)
                    return Typed("Map", ("entries", Array(entries)));
                if (value.CustomTypeName is not { } name || !GesText.IsTypeName(name))
                    throw Error();
                return Typed("Record", ("name", Text(name)), ("entries", Array(entries)));
            case Vector:
            case Point:
                return Typed(
                    value.Kind == Vector ? "Vector" : "Point",
                    ("x", Text(GesNumber.FormatCanonicalFloat(value.X))),
                    ("y", Text(GesNumber.FormatCanonicalFloat(value.Y))),
                    ("z", Text(GesNumber.FormatCanonicalFloat(value.Z))),
                    ("unit", Text(UnitName(value.Unit)))
                );
            case Dice:
                if (value.ObjectValue is not int[] rolls)
                    throw Error();
                var dice = new GesValue[rolls.Length];
                for (var i = 0; i < rolls.Length; i++)
                {
                    if (rolls[i] <= 0)
                        throw Error();
                    dice[i] = Text(rolls[i].ToString(CultureInfo.InvariantCulture));
                }

                return Typed("Dice", ("rolls", Array(dice)));
            case Bytes when value.ObjectValue is byte[] bytes:
                return Typed("Bytes", ("base64", Text(Convert.ToBase64String(bytes))));
            case GesBytecodeTypeKind.Range:
                if (value.ObjectValue is GesIntegerRange integer)
                    return Typed("Range", ("from", Text(integer.From.ToString(CultureInfo.InvariantCulture))), ("to", Text(integer.To.ToString(CultureInfo.InvariantCulture))), ("step", Text(integer.Step.ToString(CultureInfo.InvariantCulture))));
                if (value.ObjectValue is GesFloatRange real)
                    return Typed(
                        "Range",
                        ("from", Text(GesNumber.FormatCanonicalFloat(real.From))),
                        ("to", Text(GesNumber.FormatCanonicalFloat(real.To))),
                        ("step", Text(GesNumber.FormatCanonicalFloat(real.Step)))
                    );
                throw Error();
            case Series:
                if (value.ObjectValue is not GesSeriesValue series || series.SignatureId is not ("fibonacci" or "factorial"))
                    throw Error("message.unsupportedSeries");
                return Typed("Series", ("kind", Text(series.SignatureId)), ("offset", Text(series.Offset.ToString(CultureInfo.InvariantCulture))));
            case Handler:
            {
                var handler = value.Handler ?? throw Error();
                return Typed("Handler", ("name", Text(MessageName(Text(handler.Name)))), ("labels", SignatureLabels(handler)));
            }
            case GesBytecodeTypeKind.HandlerSet:
            {
                var set = value.HandlerSet ?? throw Error();
                var handlers = new GesValue[set.Count];
                for (var i = 0; i < handlers.Length; i++)
                    handlers[i] = Object([("name", Text(MessageName(Text(set[i].Name)))), ("labels", SignatureLabels(set[i]))]);
                return Typed("HandlerSet", ("handlers", Array(handlers)));
            }
            case GesBytecodeTypeKind.Type:
                return Typed("Type", ("value", Text((value.TypeReference ?? throw Error()).Text)));
            case Message:
                return Typed("Message", ("value", EncodeMessage(value.Message ?? throw Error(), depth + 1)));
            case GesBytecodeTypeKind.Handle:
                return EncodeHandle(value.Handle ?? throw Error(), depth);
            // Date and time values write their canonical ISO 8601 text (specs/MessageFormat.md).
            case >= Instant and <= Duration:
                return Typed(GesValue.TemporalTypeName(value.Kind), ("value", Text(value.TemporalIso)));
            default:
                throw Error();
        }
    }

    // A handle object; a ref is never written. A handle of a type with a root carries its root's id and its part, if any; a keyed
    // handle with a part is marked, since it writes its own version after the part.
    private GesValue EncodeHandle(GameEventScript.Api.GesHandle handle, int depth)
    {
        if (!handle.Ref.IsNothing)
            throw Error();
        var fields = new List<(string, GesValue)> { ("name", Text(handle.TypeName)), ("id", Encode(handle.Id, depth + 1)) };
        if (handle.HasPart)
            fields.Add(("part", Encode(handle.Part, depth + 1)));
        if (handle.IsKeyed)
            fields.Add(("keyed", GesValue.GesBoolean(true)));
        if (handle.HasVersion)
            fields.Add(("version", Encode(handle.Version, depth + 1)));
        return Typed("Handle", fields.ToArray());
    }

    private GameEventScript.Api.GesHandle DecodeHandle(GesValue value, int depth)
    {
        var hasPart = value.AsMap()?.ContainsKey("part") == true;
        var hasVersion = value.AsMap()?.ContainsKey("version") == true;
        var keyed = hasPart && value.AsMap()?.ContainsKey("keyed") == true;
        var names = new List<string> { "type", "name", "id" };
        if (hasPart)
            names.Add("part");
        if (keyed)
            names.Add("keyed");
        if (hasVersion)
            names.Add("version");
        Fields(value, names.ToArray());
        var name = String(Get(value, "name"));
        if (!GesText.IsTypeName(name))
            throw Error();
        var id = HandleKey(Decode(Get(value, "id"), depth + 1));
        var version = hasVersion ? Decode(Get(value, "version"), depth + 1) : default;
        try
        {
            var handle = GameEventScript.Api.GesHandle.Create(name, id, version);
            if (!hasPart)
                return handle;
            var part = HandleKey(Decode(Get(value, "part"), depth + 1));
            if (!keyed)
                return GameEventScript.Api.GesHandle.CreateAttached(name, handle, part);
            if (Get(value, "keyed") is not { Kind: GesBytecodeTypeKind.Boolean } flag || !flag.AsBoolean())
                throw Error();
            return GameEventScript.Api.GesHandle.CreateKeyed(name, handle, part, version);
        }
        catch (ArgumentException)
        {
            throw Error();
        }
    }

    // An id or part: a unitless Number with integer storage or a Text.
    private static GesValue HandleKey(GesValue key)
        => key.Kind == GesBytecodeTypeKind.Text || (key.Kind == Integer && key.Unit == GesQuantityUnit.UnitNone) ? key : throw Error();

    internal GesValue Decode(GesValue value, int depth)
    {
        Enter(depth);
        var type = String(Get(value, "type"));
        switch (type)
        {
            case "Nothing":
                Fields(value, "type");
                return default;
            case "Failure":
            {
                var withDetails = value.AsMap()?.ContainsKey("details") == true;
                if (withDetails) Fields(value, "type", "tag", "details");
                else Fields(value, "type", "tag");
                var reason = String(Get(value, "tag"));
                var failureDetails = withDetails ? Decode(Get(value, "details"), depth + 1) : default;
                if (!GesTagRules.IsValidTagName(reason) || withDetails && !failureDetails.IsFailureDetails)
                    throw Error();
                return GesValue.Failure(reason, failureDetails);
            }
            case "Number":
                Fields(value, "type", "value", "unit");
                var number = Number(Get(value, "value"));
                var unit = Unit(Get(value, "unit"));
                return number.Kind == Integer ? GesValue.GesInteger(number.IntegerValue, unit) : GesValue.GesFloat(number.FloatValue, unit);
            case "Percentage":
                Fields(value, "type", "value");
                var ratio = Number(Get(value, "value")).AsNumeric;
                if (double.IsInfinity(ratio))
                    throw Error();
                return GesValue.GesPercentage(ratio);
            case "Text":
                Fields(value, "type", "value");
                return Text(String(Get(value, "value")));
            case "Tag":
                Fields(value, "type", "value");
                var tag = String(Get(value, "value"));
                if (!GesTagRules.IsValidTagName(tag))
                    throw Error();
                return GesValue.GesTag(tag);
            case "Boolean":
                Fields(value, "type", "value");
                var boolean = Get(value, "value");
                if (boolean.Kind != GesBytecodeTypeKind.Boolean)
                    throw Error();
                return boolean;
            case "List":
                Fields(value, "type", "items");
                var items = List(Get(value, "items"));
                var values = new GesValue[items.Length];
                for (var i = 0; i < items.Length; i++)
                    values[i] = Decode(items[i], depth + 1);
                return Array(values);
            case "Map":
            case "Record":
                if (type == "Map")
                    Fields(value, "type", "entries");
                else
                    Fields(value, "type", "entries", "name");
                var entries = List(Get(value, "entries"));
                var keys = new string[entries.Length];
                var fields = new GesValue[entries.Length];
                var seen = new HashSet<string>(StringComparer.Ordinal);
                GesValue[]? handleKeys = null;
                HashSet<GameEventScript.Api.GesHandle>? seenHandles = null;
                for (var i = 0; i < entries.Length; i++)
                {
                    Fields(entries[i], "key", "value");
                    var entryKey = Get(entries[i], "key");
                    if (type == "Map" && entryKey.Kind == Map)
                    {
                        // A handle key has no version (specs/MessageFormat.md#value-objects).
                        var handle = DecodeHandle(entryKey, depth + 1);
                        if (handle.HasVersion || !(seenHandles ??= []).Add(handle))
                            throw Error();
                        (handleKeys ??= new GesValue[entries.Length])[i] = GesValue.GesHandle(handle);
                    }
                    else
                    {
                        keys[i] = String(entryKey);
                        if (!seen.Add(keys[i]))
                            throw Error();
                    }

                    fields[i] = Decode(Get(entries[i], "value"), depth + 1);
                }

                if (handleKeys is not null)
                {
                    for (var i = 0; i < keys.Length; i++)
                        if (handleKeys[i].IsNothing)
                            handleKeys[i] = Text(keys[i]);
                    return GesValue.GesMapOfKeys(handleKeys, fields);
                }

                var map = new GesValueMap(keys, fields, keys.Length);
                var result = new GesValue();
                if (type == "Map")
                    result.SetMap(map);
                else
                {
                    var name = String(Get(value, "name"));
                    if (!GesText.IsTypeName(name))
                        throw Error();
                    result.SetRecord(name, map);
                }

                return result;
            case "Vector":
            case "Point":
                Fields(value, "type", "x", "y", "z", "unit");
                var x = Number(Get(value, "x")).AsNumeric;
                var y = Number(Get(value, "y")).AsNumeric;
                var z = Number(Get(value, "z")).AsNumeric;
                var u = Unit(Get(value, "unit"));
                return type == "Vector" ? GesValue.GesVector(x, y, z, u) : GesValue.GesPoint(x, y, z, u);
            case "Bytes":
            {
                Fields(value, "type", "base64");
                var text = String(Get(value, "base64"));
                byte[] decoded;
                try
                {
                    decoded = Convert.FromBase64String(text);
                }
                catch (FormatException)
                {
                    throw Error();
                }

                // Only the canonical padded spelling without whitespace is accepted.
                if (!string.Equals(Convert.ToBase64String(decoded), text, StringComparison.Ordinal))
                    throw Error();
                var bytesValue = new GesValue();
                bytesValue.SetBytes(decoded);
                return bytesValue;
            }
            case "Dice":
                Fields(value, "type", "rolls");
                var rolls = List(Get(value, "rolls"));
                var dice = new int[rolls.Length];
                for (var i = 0; i < rolls.Length; i++)
                {
                    var roll = Number(rolls[i]);
                    if (roll.Kind != Integer || roll.IntegerValue <= 0 || roll.IntegerValue > int.MaxValue)
                        throw Error();
                    dice[i] = (int)roll.IntegerValue;
                }

                return GesValue.GesDice(dice);
            case "Range":
                Fields(value, "type", "from", "to", "step");
                var from = Number(Get(value, "from"));
                var to = Number(Get(value, "to"));
                var step = Number(Get(value, "step"));
                if (double.IsInfinity(from.AsNumeric) || double.IsInfinity(to.AsNumeric) || double.IsInfinity(step.AsNumeric))
                    throw Error();
                return from.Kind == Integer && to.Kind == Integer && step.Kind == Integer ? GesValue.GesRange(from.IntegerValue, to.IntegerValue, step.IntegerValue) : GesValue.GesRange(from.AsNumeric, to.AsNumeric, step.AsNumeric);
            case "Series":
                Fields(value, "type", "kind", "offset");
                var kind = String(Get(value, "kind"));
                var offset = Number(Get(value, "offset"));
                if (offset.Kind != Integer || offset.IntegerValue < 0)
                    throw Error();
                var series = kind switch
                {
                    "fibonacci" => GesSeriesValue.Fibonacci(),
                    "factorial" => GesSeriesValue.Factorial(),
                    _ => throw Error("message.unsupportedSeries")
                };
                return GesValue.GesSeries(series.Drop(offset.IntegerValue));
            case "Handler":
                Fields(value, "type", "name", "labels");
                return GesValue.GesHandler(DecodeSignature(value));
            case "HandlerSet":
            {
                Fields(value, "type", "handlers");
                var handlers = List(Get(value, "handlers"));
                var signatures = new GesMessageSignature[handlers.Length];
                for (var i = 0; i < signatures.Length; i++)
                {
                    Fields(handlers[i], "name", "labels");
                    signatures[i] = DecodeSignature(handlers[i]);
                }

                // A repeated signature is no handler set.
                return GesHandlerSetValue.FromOwned(signatures) is { } set ? GesValue.GesHandlerSet(set) : throw Error();
            }

            case "Type":
            {
                Fields(value, "type", "value");
                var text = String(Get(value, "value"));
                // Only the canonical text reads, as for every other value object.
                if (GesTypeReferenceText.Parse(text) is not { } parts || !string.Equals(parts.Text, text, StringComparison.Ordinal))
                    throw Error();
                return GesValue.GesType(GesTypeReference.FromParts(parts));
            }
            case "Message":
                Fields(value, "type", "value");
                return GesValue.GesMessage(DecodeMessage(Get(value, "value"), depth + 1));
            case "Handle":
                return GesValue.GesHandle(DecodeHandle(value, depth));
            case "Instant" or "DateTime" or "Date" or "Time" or "YearWeek" or "YearMonth" or "Duration":
            {
                Fields(value, "type", "value");
                var text = String(Get(value, "value"));
                // Only the canonical text reads, as for every other value object.
                var temporal = GesTemporalOperations.FromText(GesExternalTypeNames.GetKindAndUnit(type).Kind!.Value, text);
                if (temporal.IsNothing || !string.Equals(temporal.TemporalIso, text, StringComparison.Ordinal))
                    throw Error();
                return temporal;
            }
            default:
                throw Error();
        }
    }
}
