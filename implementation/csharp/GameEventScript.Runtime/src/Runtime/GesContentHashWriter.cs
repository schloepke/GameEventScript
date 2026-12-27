// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime;

// The content hash of a state (specs/Schemas.md#content-hash) written straight into SHA-256: the bytes of the compact
// product JSON that GesSchemaValues.NormalizeState, GesMessageJsonCodec.Encode and GesJson.Write give, without the
// normalized Record, the JSON value tree or the text. Fields are read by name, a lazy Record's through its source without
// building its map, and written in the canonical key order those steps give: object keys and Record fields by Unicode
// scalars, Map entries as stored. Whatever those steps reject or limit (a wire error, an invalid name, text that is no
// valid Unicode, the codec's and the writer's resource limits, an external value) makes the writer give up, and the caller
// takes the JSON path, which reports it exactly as before; GesContentHashTests compares both paths.
internal ref struct GesContentHashWriter
{
    private const int ChunkBytes = 1024;
    // The limits of GesMessageJsonCodec.Encode and GesJson.Write. The JSON depth limit (256) cannot be reached while the
    // codec's depth limit (64) holds: each codec level adds at most three JSON levels.
    private const int MaxCodecDepth = 64;
    private const int MaxCodecItems = 65536;
    private const int MaxJsonItems = 524288;
    private const long MaxJsonLength = 4194304;

    private readonly IReadOnlyDictionary<string, GesResolvedDeclaration> _declarations;
    private readonly Span<byte> _chunk;
    private int _used;
    private IncrementalHash? _hash;
    // The values the codec encodes and the JSON values the writer writes, each as they count them, and the UTF-16 length
    // of the text.
    private int _codecItems;
    private int _jsonItems;
    private long _length;

    private GesContentHashWriter(Span<byte> chunk, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        _chunk = chunk;
        _declarations = declarations;
        _used = 0;
        _hash = null;
        _codecItems = 0;
        _jsonItems = 0;
        _length = 0;
    }

    // The content hash of a Record or Map of the schema, as GesSchemaValues.JsonContentHash computes it.
    internal static GesHash32 Hash(GesResolvedDeclaration schema, GesValue state, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
        => TryHash(schema, state, declarations) ?? GesSchemaValues.JsonContentHash(schema, state, declarations);

    // The content hash, or null where the writer gives up.
    internal static GesHash32? TryHash(GesResolvedDeclaration schema, GesValue state, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        var writer = new GesContentHashWriter(stackalloc byte[ChunkBytes], declarations);
        try
        {
            writer.State(schema, state, 0);
            if (writer._jsonItems <= MaxJsonItems && writer._length <= MaxJsonLength) return writer.Finish();
        }
        catch (GiveUp)
        {
        }
        finally
        {
            writer._hash?.Dispose();
        }

        return null;
    }

    // Thrown where the JSON path would fail or count differently; never escapes Hash.
    private sealed class GiveUp : Exception
    {
        internal static readonly GiveUp Instance = new();
    }

    private GesHash32 Finish()
    {
        Span<byte> digest = stackalloc byte[GesHash32.Length];
        if (_hash is null)
        {
            using var sha256 = SHA256.Create();
            sha256.TryComputeHash(_chunk.Slice(0, _used), digest, out _);
        }
        else
        {
            Flush();
            _hash.TryGetHashAndReset(digest, out _);
        }

        return GesHash32.FromBytes(digest);
    }

    private void Flush()
    {
        (_hash ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256)).AppendData(_chunk.Slice(0, _used));
        _used = 0;
    }

    private void Put(byte value)
    {
        if (_used == _chunk.Length) Flush();
        _chunk[_used++] = value;
    }

    // ASCII text, which is as long in UTF-16 as in UTF-8.
    private void Ascii(scoped ReadOnlySpan<byte> bytes)
    {
        _length += bytes.Length;
        if (bytes.Length > _chunk.Length - _used) Flush();
        bytes.CopyTo(_chunk.Slice(_used));
        _used += bytes.Length;
    }

    private void Ascii(scoped ReadOnlySpan<char> chars)
    {
        _length += chars.Length;
        if (chars.Length > _chunk.Length - _used) Flush();
        for (var index = 0; index < chars.Length; index++) _chunk[_used++] = (byte)chars[index];
    }

    // A JSON string as GesJson.Quote writes it: `"` and `\` escaped, control characters as \u00xx, the rest as UTF-8.
    private void Quote(string text)
    {
        Put((byte)'"');
        var length = 2L;
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (c < 0x80)
            {
                if (c is '"' or '\\')
                {
                    Put((byte)'\\');
                    Put((byte)c);
                    length += 2;
                }
                else if (c < 32)
                {
                    Ascii("\\u00"u8);
                    Put(Hex(c >> 4));
                    Put(Hex(c & 15));
                    length += 2;
                }
                else
                {
                    Put((byte)c);
                    length++;
                }
            }
            else if (c < 0x800)
            {
                Put((byte)(0xC0 | (c >> 6)));
                Put((byte)(0x80 | (c & 0x3F)));
                length++;
            }
            else if (char.IsSurrogate(c))
            {
                // GesJson.Quote rejects text that is no valid Unicode.
                if (!char.IsHighSurrogate(c) || index + 1 == text.Length || !char.IsLowSurrogate(text[index + 1])) throw GiveUp.Instance;
                var scalar = char.ConvertToUtf32(c, text[++index]);
                Put((byte)(0xF0 | (scalar >> 18)));
                Put((byte)(0x80 | ((scalar >> 12) & 0x3F)));
                Put((byte)(0x80 | ((scalar >> 6) & 0x3F)));
                Put((byte)(0x80 | (scalar & 0x3F)));
                length += 2;
            }
            else
            {
                Put((byte)(0xE0 | (c >> 12)));
                Put((byte)(0x80 | ((c >> 6) & 0x3F)));
                Put((byte)(0x80 | (c & 0x3F)));
                length++;
            }
        }

        Put((byte)'"');
        _length += length;
    }

    private static byte Hex(int digit) => (byte)(digit < 10 ? '0' + digit : 'a' + digit - 10);

    // The digits of an integer, as long.ToString(InvariantCulture) writes them.
    private void IntegerText(long value)
    {
        Span<char> chars = stackalloc char[20];
        value.TryFormat(chars, out var written, default, CultureInfo.InvariantCulture);
        Ascii(chars.Slice(0, written));
    }

    // A binary64 as GesNumber.FormatCanonicalFloat writes it.
    private void FloatText(double value)
    {
        if (double.IsPositiveInfinity(value))
        {
            Ascii("Infinity"u8);
            return;
        }

        if (double.IsNegativeInfinity(value))
        {
            Ascii("-Infinity"u8);
            return;
        }

        if (double.IsNaN(value))
        {
            Ascii("NaN"u8);
            return;
        }

        if (value == 0d)
        {
            Ascii("0"u8);
            return;
        }

        Span<char> chars = stackalloc char[40];
        if (!value.TryFormat(chars, out var written, "R", CultureInfo.InvariantCulture)) throw GiveUp.Instance;
        var text = chars.Slice(0, written);
        var exponent = text.IndexOf('E');
        if (exponent < 0)
        {
            Ascii(text);
            return;
        }

        // The exponent as an int without a plus sign or leading zeros: "E+16" becomes "e16", "E-05" "e-5".
        Ascii(text.Slice(0, exponent));
        Put((byte)'e');
        _length++;
        var digits = exponent + 1;
        if (text[digits] is '+' or '-')
        {
            if (text[digits] == '-')
            {
                Put((byte)'-');
                _length++;
            }

            digits++;
        }

        while (digits < text.Length - 1 && text[digits] == '0') digits++;
        Ascii(text.Slice(digits));
    }

    // A quoted number: the canonical text of an integer or binary64.
    private void QuotedInteger(long value)
    {
        Put((byte)'"');
        _length++;
        IntegerText(value);
        Put((byte)'"');
        _length++;
    }

    private void QuotedFloat(double value)
    {
        Put((byte)'"');
        _length++;
        FloatText(value);
        Put((byte)'"');
        _length++;
    }

    // The unit symbol of a Number, Vector or Point; the empty string is unitless.
    private void Unit(GesQuantityUnit unit)
    {
        if (unit == GesQuantityUnit.UnitNone) Ascii("\"\""u8);
        else if (unit.IsNumericUnit()) Quote(unit.ToSuffix());
        else throw GiveUp.Instance;
    }

    private void Enter(int depth)
    {
        if (depth > MaxCodecDepth || ++_codecItems > MaxCodecItems) throw GiveUp.Instance;
    }

    // A Record or Map normalized against the schema (GesSchemaValues.NormalizeState without derived fields): defaults
    // applied, absent or nothing optional fields, computed fields and undeclared keys left out, written as the Record of the
    // schema's name.
    private void State(GesResolvedDeclaration schema, GesValue value, int depth)
    {
        object fields = value.ObjectValue switch
        {
            GesValueMap map => map,
            GesCustomObject record => (object?)record.Lazy ?? record.Map,
            _ => throw GiveUp.Instance,
        };
        Enter(depth);
        if (!GesText.IsTypeName(schema.Name)) throw GiveUp.Instance;
        _jsonItems += 4;
        Ascii("{\"entries\":["u8);
        var first = true;
        var declared = schema.Fields;
        foreach (var index in schema.CanonicalFieldOrder)
        {
            var field = declared[index];
            if (!Held(schema, field, fields, out var held))
            {
                if (field.Marker == GesSchemaFieldMarker.Optional) continue;
                throw GiveUp.Instance;
            }

            if (held.Kind == Nothing && field.Marker == GesSchemaFieldMarker.Optional && !GesSchemaValues.KeepsFailure(field.Alternatives, in held)) continue;
            if (!first) Ascii(","u8);
            first = false;
            _jsonItems += 2;
            Ascii("{\"key\":"u8);
            Quote(field.Name);
            Ascii(",\"value\":"u8);
            Element(field.Alternatives, GesSchemaValues.FillState(field, held), depth + 1);
            Ascii("}"u8);
        }

        Ascii("],\"name\":"u8);
        Quote(schema.Name);
        Ascii(",\"type\":\"Record\"}"u8);
    }

    // The value of a field, or else of its default, as GesSchemaValues.HeldState reads it. A lazy Record has no field that
    // holds Nothing: an absent field reads as Nothing, as its full map leaves it out.
    private static bool Held(GesResolvedDeclaration schema, GesResolvedField field, object fields, out GesValue value)
    {
        for (var depth = 0; depth <= schema.Fields.Length; depth++)
        {
            if (Given(fields, field.Name, out value)) return true;
            switch (field.Default)
            {
                case null:
                    return false;
                case { Kind: GesSchemaDefaultKind.Field } fallback:
                    var sibling = Array.Find(schema.Fields, candidate => candidate.Name == fallback.Name);
                    if (sibling is null) break;
                    field = sibling;
                    continue;
                case var fallback:
                    value = GesSchemaValues.StateLiteral(field, fallback);
                    return true;
            }

            break;
        }

        value = default;
        return false;
    }

    private static bool Given(object fields, string name, out GesValue value)
    {
        if (fields is GesValueMap map)
        {
            if (map.Get(name) is { } given)
            {
                value = given;
                return true;
            }
        }
        else
        {
            var lazy = (GesLazyRecord)fields;
            var index = lazy.Shape.IndexOf(name);
            if (index >= 0)
            {
                value = lazy.ReadField(index);
                if (!value.IsPlainNothing) return true;
            }
        }

        value = default;
        return false;
    }

    // A field value, List element or Map value normalized as GesSchemaValues.StateElement does: a Record against the
    // schema its name chooses among the alternatives, Lists and Maps element by element, other values as they are.
    private void Element(GesResolvedType[] alternatives, GesValue value, int depth)
    {
        if (value.Kind != Nothing)
        {
            var record = value.ObjectValue is GesValueMap or GesCustomObject;
            // Which alternative takes the Map needs a check, which the JSON path makes.
            if (record && GesSchemaValues.TakesMapInSeveral(alternatives, in value)) throw GiveUp.Instance;
            foreach (var type in alternatives)
            {
                switch (type.Kind)
                {
                    case GesSchemaTypeKind.Reference when type.Reference is { } reference && record:
                    {
                        var declaration = reference;
                        if (value.CustomTypeName is { } name && name != reference.Name && _declarations.TryGetValue(name, out var named)) declaration = named;
                        if (declaration.Kind == GesSchemaKind.Schema && !declaration.Abstract)
                        {
                            State(declaration, value, depth);
                            return;
                        }

                        break;
                    }
                    case GesSchemaTypeKind.List when type.Element is { } element && value.Kind == List && value.ObjectValue is GesValue[] items:
                        Enter(depth);
                        _jsonItems += 3;
                        Ascii("{\"items\":["u8);
                        for (var index = 0; index < items.Length; index++)
                        {
                            if (index > 0) Ascii(","u8);
                            Element(element, items[index], depth + 1);
                        }

                        Ascii("],\"type\":\"List\"}"u8);
                        return;
                    case GesSchemaTypeKind.Map when type.Element is { } mapElement && value.ObjectValue is GesValueMap map && value.CustomTypeName is null:
                        Enter(depth);
                        _jsonItems += 3;
                        Ascii("{\"entries\":["u8);
                        for (var index = 0; index < map.Length; index++)
                        {
                            if (index > 0) Ascii(","u8);
                            Key(map, index, depth);
                            Element(mapElement, map.ValueAt(index), depth + 1);
                            Ascii("}"u8);
                        }

                        Ascii("],\"type\":\"Map\"}"u8);
                        return;
                }
            }

            // A field that only takes Records accepts no other value.
            if (!record && Array.TrueForAll(alternatives, type => type.Kind == GesSchemaTypeKind.Reference)) throw GiveUp.Instance;
        }
        else if (value.IsFailure && GesSchemaRules.FailureType(alternatives) is { } reasons)
        {
            Failure(reasons, value, depth);
            return;
        }

        Value(value, depth);
    }

    // A failure in a field that takes one; a nothing stands in place of every other.
    private void Failure(GesResolvedType reasons, GesValue value, int depth)
    {
        Enter(depth);
        _jsonItems += 3;
        Ascii("{"u8);
        if (value.FailureDetails is { IsNothing: false } details)
        {
            Ascii("\"details\":"u8);
            if (reasons.Details is { } types) Element(types, details, depth + 1);
            else Value(details, depth + 1);
            Ascii(","u8);
        }

        Ascii("\"tag\":"u8);
        Quote(value.FailureTag!);
        Ascii(",\"type\":\"Failure\"}"u8);
    }

    // The start of a Map or Record entry up to its value: a Text key or a handle key.
    private void Key(GesValueMap map, int index, int depth)
    {
        _jsonItems++;
        Ascii("{\"key\":"u8);
        if (map.HandleKey(index) is { } handle)
        {
            Handle(handle, depth + 1);
        }
        else
        {
            _jsonItems++;
            Quote(map.KeyAt(index));
        }

        Ascii(",\"value\":"u8);
    }

    // A value as GesMessageJsonCodec.Encode writes it, with GesJson.Write's sorted object keys.
    private void Value(GesValue value, int depth)
    {
        Enter(depth);
        switch (value.Kind)
        {
            case Nothing:
                _jsonItems += 2;
                Ascii("{\"type\":\"Nothing\"}"u8);
                return;
            case Integer:
            case Float:
                _jsonItems += 4;
                Ascii("{\"type\":\"Number\",\"unit\":"u8);
                Unit(value.Unit);
                Ascii(",\"value\":"u8);
                if (value.Kind == Integer) QuotedInteger(value.IntegerValue);
                else QuotedFloat(value.FloatValue);
                Ascii("}"u8);
                return;
            case Percentage:
                _jsonItems += 3;
                Ascii("{\"type\":\"Percentage\",\"value\":"u8);
                QuotedFloat(value.FloatValue);
                Ascii("}"u8);
                return;
            case GesBytecodeTypeKind.Boolean:
                _jsonItems += 3;
                Ascii(value.IsTrue ? "{\"type\":\"Boolean\",\"value\":true}"u8 : "{\"type\":\"Boolean\",\"value\":false}"u8);
                return;
            case Text:
                _jsonItems += 3;
                Ascii("{\"type\":\"Text\",\"value\":"u8);
                Quote(value.TextValue);
                Ascii("}"u8);
                return;
            case Tag:
                _jsonItems += 3;
                Ascii("{\"type\":\"Tag\",\"value\":"u8);
                Quote(value.TextValue);
                Ascii("}"u8);
                return;
            case List:
            {
                _jsonItems += 3;
                Ascii("{\"items\":["u8);
                var items = value.AsList();
                for (var index = 0; index < items.Length; index++)
                {
                    if (index > 0) Ascii(","u8);
                    Value(items[index], depth + 1);
                }

                Ascii("],\"type\":\"List\"}"u8);
                return;
            }
            case Map:
            case Custom:
                Entries(value, depth);
                return;
            case Vector:
            case Point:
                _jsonItems += 6;
                Ascii(value.Kind == Vector ? "{\"type\":\"Vector\",\"unit\":"u8 : "{\"type\":\"Point\",\"unit\":"u8);
                Unit(value.Unit);
                Ascii(",\"x\":"u8);
                QuotedFloat(value.X);
                Ascii(",\"y\":"u8);
                QuotedFloat(value.Y);
                Ascii(",\"z\":"u8);
                QuotedFloat(value.Z);
                Ascii("}"u8);
                return;
            case Dice:
            {
                if (value.ObjectValue is not int[] rolls) throw GiveUp.Instance;
                _jsonItems += 3 + rolls.Length;
                Ascii("{\"rolls\":["u8);
                for (var index = 0; index < rolls.Length; index++)
                {
                    if (rolls[index] <= 0) throw GiveUp.Instance;
                    if (index > 0) Ascii(","u8);
                    QuotedInteger(rolls[index]);
                }

                Ascii("],\"type\":\"Dice\"}"u8);
                return;
            }
            case Bytes when value.ObjectValue is byte[] bytes:
                _jsonItems += 3;
                Ascii("{\"base64\":"u8);
                Quote(Convert.ToBase64String(bytes));
                Ascii(",\"type\":\"Bytes\"}"u8);
                return;
            case GesBytecodeTypeKind.Range when value.ObjectValue is GesIntegerRange integer:
                _jsonItems += 5;
                Ascii("{\"from\":"u8);
                QuotedInteger(integer.From);
                Ascii(",\"step\":"u8);
                QuotedInteger(integer.Step);
                Ascii(",\"to\":"u8);
                QuotedInteger(integer.To);
                Ascii(",\"type\":\"Range\"}"u8);
                return;
            case GesBytecodeTypeKind.Range when value.ObjectValue is GesFloatRange real:
                _jsonItems += 5;
                Ascii("{\"from\":"u8);
                QuotedFloat(real.From);
                Ascii(",\"step\":"u8);
                QuotedFloat(real.Step);
                Ascii(",\"to\":"u8);
                QuotedFloat(real.To);
                Ascii(",\"type\":\"Range\"}"u8);
                return;
            case Series when value.ObjectValue is GesSeriesValue { SignatureId: "fibonacci" or "factorial" } series:
                _jsonItems += 4;
                Ascii("{\"kind\":"u8);
                Quote(series.SignatureId);
                Ascii(",\"offset\":"u8);
                QuotedInteger(series.Offset);
                Ascii(",\"type\":\"Series\"}"u8);
                return;
            case Handler when value.Handler is { } handler:
                _jsonItems += 2;
                Ascii("{"u8);
                Signature(handler);
                Ascii(",\"type\":\"Handler\"}"u8);
                return;
            case GesBytecodeTypeKind.HandlerSet when value.HandlerSet is { } set:
                _jsonItems += 3;
                Ascii("{\"handlers\":["u8);
                for (var index = 0; index < set.Count; index++)
                {
                    if (index > 0) Ascii(","u8);
                    _jsonItems++;
                    Ascii("{"u8);
                    Signature(set[index]);
                    Ascii("}"u8);
                }

                Ascii("],\"type\":\"HandlerSet\"}"u8);
                return;
            case GesBytecodeTypeKind.Type when value.TypeReference is { } reference:
                _jsonItems += 3;
                Ascii("{\"type\":\"Type\",\"value\":"u8);
                Quote(reference.Text);
                Ascii("}"u8);
                return;
            case Message when value.Message is { } message:
                _jsonItems += 2;
                Ascii("{\"type\":\"Message\",\"value\":"u8);
                MessageObject(message, depth + 1);
                Ascii("}"u8);
                return;
            case GesBytecodeTypeKind.Handle when value.Handle is { } handle:
                Handle(handle, depth);
                return;
            case >= Instant and <= Duration:
                _jsonItems += 3;
                Ascii("{\"type\":"u8);
                Quote(GesValue.TemporalTypeName(value.Kind));
                Ascii(",\"value\":"u8);
                Quote(value.TemporalIso);
                Ascii("}"u8);
                return;
            default:
                throw GiveUp.Instance;
        }
    }

    // The entries of a Map or Record as they are stored, a lazy Record's present fields in canonical order.
    private void Entries(GesValue value, int depth)
    {
        string? name = null;
        if (value.Kind == Custom && (value.CustomTypeName is not { } typeName || !GesText.IsTypeName(name = typeName))) throw GiveUp.Instance;
        _jsonItems += name is null ? 3 : 4;
        Ascii("{\"entries\":["u8);
        switch (value.ObjectValue)
        {
            case GesValueMap map:
                MapEntries(map, depth);
                break;
            case GesCustomObject { Lazy: { } lazy }:
            {
                var shape = lazy.Shape;
                var order = shape.CanonicalOrder;
                var first = true;
                for (var position = 0; position < order.Length; position++)
                {
                    var field = lazy.ReadField(order[position]);
                    if (field.Kind == Nothing) continue;
                    if (!first) Ascii(","u8);
                    first = false;
                    _jsonItems += 2;
                    Ascii("{\"key\":"u8);
                    Quote(shape.CanonicalNames[position]);
                    Ascii(",\"value\":"u8);
                    Value(field, depth + 1);
                    Ascii("}"u8);
                }

                break;
            }
            case GesCustomObject record:
                MapEntries(record.Map, depth);
                break;
            default:
                // An external value, whose getters the JSON path runs.
                throw GiveUp.Instance;
        }

        if (name is null)
        {
            Ascii("],\"type\":\"Map\"}"u8);
            return;
        }

        Ascii("],\"name\":"u8);
        Quote(name);
        Ascii(",\"type\":\"Record\"}"u8);
    }

    private void MapEntries(GesValueMap map, int depth)
    {
        for (var index = 0; index < map.Length; index++)
        {
            if (index > 0) Ascii(","u8);
            Key(map, index, depth);
            Value(map.ValueAt(index), depth + 1);
            Ascii("}"u8);
        }
    }

    // The `labels` and `name` of a Handler or of one handler of a handler set.
    private void Signature(GesMessageSignature signature)
    {
        if (!GesText.IsMessageName(signature.Name)) throw GiveUp.Instance;
        _jsonItems += 2 + signature.Parameters.Count;
        Ascii("\"labels\":["u8);
        for (var index = 0; index < signature.Parameters.Count; index++)
        {
            if (index > 0) Ascii(","u8);
            Quote(signature.Parameters[index]);
        }

        Ascii("],\"name\":"u8);
        Quote(signature.Name);
    }

    private void MessageObject(GameEventScriptMessage message, int depth)
    {
        Enter(depth);
        if (!GesText.IsMessageName(message.Name)) throw GiveUp.Instance;
        _jsonItems += 4 + message.Tags.Count;
        Ascii("{\"args\":["u8);
        for (var index = 0; index < message.Arguments.Count; index++)
        {
            if (index > 0) Ascii(","u8);
            _jsonItems += 2;
            Ascii("{\"name\":"u8);
            Quote(message.Arguments.NameAt(index));
            Ascii(",\"value\":"u8);
            Value(message.Arguments[index], depth + 1);
            Ascii("}"u8);
        }

        Ascii("],\"name\":"u8);
        Quote(message.Name);
        Ascii(",\"tags\":["u8);
        for (var index = 0; index < message.Tags.Count; index++)
        {
            if (index > 0) Ascii(","u8);
            Quote(message.Tags[index]);
        }

        Ascii("]}"u8);
    }

    // A handle object; a handle with a ref has none.
    private void Handle(GesHandle handle, int depth)
    {
        if (!handle.Ref.IsNothing) throw GiveUp.Instance;
        _jsonItems += 3;
        Ascii("{\"id\":"u8);
        Value(handle.Id, depth + 1);
        if (handle.IsKeyed)
        {
            _jsonItems++;
            Ascii(",\"keyed\":true"u8);
        }

        Ascii(",\"name\":"u8);
        Quote(handle.TypeName);
        if (handle.HasPart)
        {
            Ascii(",\"part\":"u8);
            Value(handle.Part, depth + 1);
        }

        Ascii(",\"type\":\"Handle\""u8);
        if (handle.HasVersion)
        {
            Ascii(",\"version\":"u8);
            Value(handle.Version, depth + 1);
        }

        Ascii("}"u8);
    }
}
