// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Api;

namespace GameEventScript.Generator;

// The canonical JSON form of a layout: members in a fixed order, two spaces of indentation, one value per line, integers
// as exact decimals and binary64 values as their bit patterns. Both ports write identical bytes.
internal static class GesSchemaLayoutJson
{
    // The smallest generation layout that holds a handle type with the id, written without white space outside strings: the
    // form a TypeScript handle of an id of several values binds its handle type from.
    internal static string IdLayout(string name, GesLayoutEncoding id)
    {
        var json = new Writer();
        json.BeginObject();
        json.Number("layout", GesSchemaLayout.Version);
        json.BeginArray("types");
        json.EndArray();
        json.BeginArray("handles");
        json.BeginObject();
        json.String("name", name);
        json.Key("id");
        Encoding(json, id);
        json.EndObject();
        json.EndArray();
        json.EndObject();
        var text = json.ToString();
        var compact = new StringBuilder(text.Length);
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                compact.Append(character);
                if (character == '\\') compact.Append(text[++index]);
                else if (character == '"') quoted = false;
            }
            else if (character == '"')
            {
                compact.Append(character);
                quoted = true;
            }
            else if (character is not (' ' or '\n')) compact.Append(character);
        }

        return compact.ToString();
    }

    internal static string Write(GesSchemaLayout layout)
    {
        var json = new Writer { HandleProjections = layout.Networks.Exists(network => network.Stores.Count > 0) };
        json.BeginObject();
        json.Number("layout", GesSchemaLayout.Version);
        json.Strings("roots", layout.RootNames);
        json.BeginArray("parameters");
        foreach (var parameter in layout.Parameters)
        {
            json.BeginObject();
            json.String("name", parameter.Name);
            json.String("type", parameter.Type);
            json.String("unit", parameter.Unit);
            json.String("value", parameter.Value);
            json.EndObject();
        }

        json.EndArray();
        json.BeginArray("types");
        foreach (var type in layout.Types) Type(json, type);
        json.EndArray();
        // Layouts without a handle type keep their form.
        if (layout.Handles.Count > 0)
        {
            json.BeginArray("handles");
            foreach (var handle in layout.Handles)
            {
                json.BeginObject();
                json.String("name", handle.Name);
                json.String("hash", Hex(handle.Hash));
                if (handle.State.Length > 0) json.String("state", handle.State);
                if (handle.HasPart || handle.PartlessRoot.Length > 0) json.String("form", handle.Keyed ? "keyed" : "attached");
                if (handle.HasPart)
                {
                    json.String("root", handle.Root);
                    json.Key("part");
                    Encoding(json, handle.Part!);
                }
                else
                {
                    if (handle.PartlessRoot.Length > 0) json.String("root", handle.PartlessRoot);
                    json.Key("id");
                    Encoding(json, handle.Id!);
                }

                if (!handle.HasPart || handle.Keyed)
                {
                    json.Key("version");
                    json.BeginValueObject();
                    json.String("kind", GesLayoutHandle.VersionName(handle.Version));
                    if (handle.Revision is { } revision)
                    {
                        json.Key("encoding");
                        Encoding(json, revision);
                    }

                    json.EndObject();
                }

                json.EndObject();
            }

            json.EndArray();
        }

        // Layouts without a network keep their form.
        if (layout.Networks.Count > 0)
        {
            json.BeginArray("networks");
            foreach (var network in layout.Networks)
            {
                json.BeginObject();
                json.String("name", network.Name);
                json.String("hash", Hex(network.Hash));
                json.BeginArray("routes");
                foreach (var route in network.Routes)
                {
                    json.BeginObject();
                    json.Number("index", route.Index);
                    json.String("side", route.Side);
                    json.String("verb", route.Verb);
                    json.String("root", route.RootName);
                    json.String("class", route.Class);
                    json.Number("rateMicroseconds", route.RateMicroseconds);
                    json.EndObject();
                }

                json.EndArray();
                if (network.Parties.Length > 0)
                {
                    json.BeginArray("parties");
                    foreach (var party in network.Parties)
                    {
                        json.BeginObject();
                        json.String("name", party.Name);
                        var type = new StringBuilder();
                        GesSchemaCanonical.WritePartyType(party.Type, type);
                        json.String("type", type.ToString());
                        json.EndObject();
                    }

                    json.EndArray();
                }

                if (network.TrimsText) json.Boolean("trimsText", true);
                Lines(json, "owners", network.Owners);
                Lines(json, "attached", network.Attached);
                if (network.Subscriptions.Count > 0)
                {
                    json.BeginArray("subscriptions");
                    foreach (var subscription in network.Subscriptions)
                    {
                        json.BeginObject();
                        json.String("side", subscription.Side);
                        json.String("handle", subscription.Handle);
                        if (subscription.View.Length > 0) json.String("projection", subscription.View);
                        json.EndObject();
                    }

                    json.EndArray();
                }

                if (network.Stores.Count > 0)
                {
                    json.BeginArray("stores");
                    foreach (var store in network.Stores)
                    {
                        json.BeginObject();
                        json.String("handle", store.Handle);
                        json.String("side", store.Side);
                        json.String("view", store.View);
                        if (store.ReadBy.Count > 0) json.Strings("readBy", store.ReadBy);
                        if (store.SendingState) json.Boolean("sendingState", true);
                        if (store.AcceptingChanges) json.Boolean("acceptingChanges", true);
                        if (store.Subscribed) json.Boolean("subscribed", true);
                        if (store.WithoutVersion) json.Boolean("withoutVersion", true);
                        json.EndObject();
                    }

                    json.EndArray();
                }

                json.EndObject();
            }

            json.EndArray();
        }

        json.EndObject();
        return json.ToString();
    }

    // The views or the attached lines of a network under a name; nothing without one.
    private static void Lines(Writer json, string name, List<GesLayoutOwner> lines)
    {
        if (lines.Count == 0) return;
        json.BeginArray(name);
        foreach (var owner in lines)
        {
            json.BeginObject();
            json.String("side", owner.Side);
            json.String("handle", owner.Handle);
            if (owner.Projection.Length > 0) json.String("projection", owner.Projection);
            if (owner.SendingState) json.Boolean("sendingState", true);
            if (owner.AcceptingChanges) json.Boolean("acceptingChanges", true);
            if (owner.Visibility is { } rule)
            {
                json.Key("visible");
                json.BeginValueObject();
                var canonical = new StringBuilder();
                GesComputedCanonical.Write(rule.Expression, canonical);
                json.String("canonical", canonical.ToString());
                json.Key("rule");
                Expression(json, rule.Expression, element: false);
                json.EndObject();
            }

            json.EndObject();
        }

        json.EndArray();
    }

    private static void Type(Writer json, GesLayoutType type)
    {
        json.BeginObject();
        json.String("name", type.Declared);
        json.String("kind", type.Kind switch { GesSchemaKind.Schema => "schema", GesSchemaKind.Message => "message", _ => "messages" });
        json.String("hash", Hex(type.Hash));
        json.String("bindingHash", Hex(type.BindingHash));
        json.Strings("bindingHashDepends", type.BindingHashDepends);
        json.Number("maxByteCount", type.MaxByteCount);
        json.Strings("maxByteCountDepends", type.MaxByteCountDepends);
        if (type.PackedWidth > 0)
        {
            json.Number("packedWidth", type.PackedWidth);
            json.Number("packedBits", type.PackedBits);
        }

        if (type.Open) json.Boolean("open", true);

        if (type.Kind == GesSchemaKind.Messages)
        {
            // A set's parameters, only when it has any, so that the layout of a set without stays that of 0.6.0.
            if (type.Fields.Count > 0)
            {
                json.BeginArray("fields");
                foreach (var field in type.Fields) Field(json, field, member: true);
                json.EndArray();
            }

            json.Strings("members", type.MemberNames);
            json.Number("memberWidth", type.MemberWidth);
        }
        else
        {
            json.BeginArray("fields");
            foreach (var field in type.Fields) Field(json, field, member: true);
            json.EndArray();
            Constants(json, type.Constants);
            Computed(json, type.Computed);
            if (type.Kind == GesSchemaKind.Message) json.Strings("tags", type.Tags);
        }

        json.EndObject();
    }

    // Only a schema with computed fields carries them: each with its type, the canonical form of its expression and its checked
    // expression tree.
    internal static void Computed(Writer json, GesResolvedComputed[] computed)
    {
        if (computed.Length == 0) return;
        json.BeginArray("computed");
        foreach (var field in computed)
        {
            json.BeginObject();
            json.String("name", field.Name);
            json.String("type", field.Kind.ToString());
            json.String("unit", UnitName(field.Unit));
            if (field.Integer)
            {
                json.Boolean("integer", true);
                json.Number("lower", field.Range.Lower);
                json.Number("upper", field.Range.Upper);
            }

            json.Boolean("optional", field.Optional);
            var canonical = new StringBuilder();
            GesComputedCanonical.Write(field.Expression, canonical);
            json.String("canonical", canonical.ToString());
            json.Key("expression");
            Expression(json, field.Expression, element: false);
            json.EndObject();
        }

        json.EndArray();
    }

    // The rule tests of filtered projections over a model type: the projection and its checked rule.
    internal static void Matches(Writer json, GesResolvedComputed[] matches)
    {
        if (matches.Length == 0) return;
        json.BeginArray("matches");
        foreach (var match in matches)
        {
            json.BeginObject();
            json.String("projection", match.Projection);
            json.Key("rule");
            Expression(json, match.Expression, element: false);
            json.EndObject();
        }

        json.EndArray();
    }

    private static void Expression(Writer json, GesComputedNode node, bool element)
    {
        if (element) json.BeginObject();
        else json.BeginValueObject();
        json.String("op", GesComputedCanonical.Name(node.Op));
        json.String("type", node.Type.ToString());
        json.String("unit", UnitName(node.Unit));
        switch (node.Op)
        {
            case GesComputedOp.Literal:
                json.String("value", node.Type == GesComputedType.Boolean ? node.Literal.Kind == GesComputedKind.True ? "true" : "false"
                    : node.Type == GesComputedType.Tag ? (string)node.Literal.Shape! : node.Decimal.Canonical);
                json.Boolean("integer", node.Literal.Kind == GesComputedKind.Integer);
                break;
            case GesComputedOp.Field or GesComputedOp.Item or GesComputedOp.Part or GesComputedOp.Party or GesComputedOp.Meta:
                json.Strings("path", node.Path);
                break;
            case GesComputedOp.Add or GesComputedOp.Subtract or GesComputedOp.Multiply or GesComputedOp.Divide:
                json.Boolean("first", node.First);
                json.Boolean("second", node.Second);
                json.Boolean("third", node.Third);
                break;
        }

        if (node.Children.Length > 0)
        {
            json.BeginArray("children");
            foreach (var child in node.Children) Expression(json, child, element: true);

            json.EndArray();
        }

        json.EndObject();
    }

    private static string UnitName(GesQuantityUnit unit) => unit == GesQuantityUnit.UnitNone ? "none" : unit.ToTypeName();

    // Only a schema with lets carries them.
    internal static void Constants(Writer json, List<GesLayoutConstant> constants)
    {
        if (constants.Count == 0) return;
        json.BeginArray("constants");
        foreach (var constant in constants)
        {
            json.BeginObject();
            json.String("name", constant.Name);
            json.String("type", constant.Type);
            json.String("unit", constant.Unit);
            json.String("value", constant.Value);
            json.Boolean("integer", constant.Integer);
            json.EndObject();
        }

        json.EndArray();
    }

    private static void Field(Writer json, GesLayoutField field, bool member, bool value = false)
    {
        if (value) json.BeginValueObject();
        else json.BeginObject();
        json.String("name", field.Name);
        json.String("path", field.Path);
        if (member)
        {
            json.Boolean("optional", field.Optional);
            json.Boolean("key", field.Key);
            json.Boolean("unlabeled", field.Unlabeled);
            field.Default?.Write(json);
        }

        json.Key("encoding");
        Encoding(json, field.Encoding);
        json.EndObject();
    }

    private static void Encoding(Writer json, GesLayoutEncoding encoding)
    {
        json.BeginValueObject();
        json.String("kind", encoding.Poly ? "poly" : encoding.Kind == GesLayoutKind.Temporal ? TemporalName(encoding.TemporalKind) : Kind(encoding.Kind));
        if (encoding.Named.Length > 0) json.String("named", encoding.Named);
        switch (encoding.Kind)
        {
            case GesLayoutKind.List when encoding.Poly:
                json.String("unit", encoding.Unit);
                json.Number("maxCount", encoding.MaxCount);
                json.Number("width", encoding.Width);
                json.Key("element");
                Field(json, encoding.Element!, member: false, value: true);
                break;
            case GesLayoutKind.Box:
                json.String("unit", encoding.Unit);
                json.BeginArray("corners");
                foreach (var corner in encoding.Corners) Field(json, corner, member: false);
                json.EndArray();
                break;
            case GesLayoutKind.Disc:
                json.String("unit", encoding.Unit);
                json.Key("center");
                Field(json, encoding.Corners[0], member: false, value: true);
                if (encoding.Corners.Count > 1)
                {
                    json.Key("radius");
                    Field(json, encoding.Corners[1], member: false, value: true);
                }

                break;
            case GesLayoutKind.Integer or GesLayoutKind.Quantized or GesLayoutKind.Float:
                json.String("type", encoding.Type);
                json.String("unit", encoding.Unit);
                json.Boolean("range", encoding.Range);
                if (encoding.Kind != GesLayoutKind.Float)
                {
                    json.Boolean("wrapping", encoding.Wrapping);
                    json.Number("lower", encoding.Lower);
                    json.Unsigned("maxIndex", encoding.MaxIndex);
                }

                json.Number("width", encoding.Width);
                if (encoding.Kind == GesLayoutKind.Quantized)
                {
                    json.Number("numerator", encoding.Numerator);
                    json.Number("tenPower", encoding.TenPower);
                }

                if (encoding.Kind == GesLayoutKind.Quantized || (encoding.Kind == GesLayoutKind.Float && encoding.Range))
                {
                    json.String("lowerValue", Bits(encoding.LowerValue));
                    json.String("upperValue", Bits(encoding.UpperValue));
                }

                json.Unsigned("deltaRange", encoding.DeltaRange);
                json.Number("deltaWidth", encoding.DeltaWidth);
                json.Strings("depends", encoding.Depends);
                break;
            case GesLayoutKind.Tag or GesLayoutKind.Flags or GesLayoutKind.Failure when encoding.Corners.Count == 0:
                json.Strings("tags", encoding.Tags);
                if (encoding.TagSet.Length > 0) json.String("tagSet", encoding.TagSet);
                json.Number("width", encoding.Width);
                break;
            case GesLayoutKind.Text:
                json.Boolean("tagName", encoding.TagName);
                json.Number("maxCount", encoding.MaxCount);
                json.Number("width", encoding.Width);
                if (encoding.Untrimmed) json.Boolean("untrimmed", true);
                if (encoding.IdSet is { } set)
                {
                    json.Key("set");
                    Encoding(json, set);
                }
                else if (encoding.IdRecord.Length > 0)
                {
                    json.String("record", encoding.IdRecord);
                    json.BeginArray("fields");
                    foreach (var field in encoding.IdFields) Field(json, field, member: true);
                    json.EndArray();
                }

                break;
            case GesLayoutKind.Bytes:
                json.Number("maxCount", encoding.MaxCount);
                json.Number("width", encoding.Width);
                break;
            case GesLayoutKind.List:
                json.Boolean("dice", encoding.Dice);
                json.Number("maxCount", encoding.MaxCount);
                if (encoding.Fixed) json.Boolean("fixed", true);
                json.Number("width", encoding.Width);
                json.Boolean("keyed", encoding.Keyed);
                json.Number("positionWidth", encoding.PositionWidth);
                if (encoding.Depth > 0) json.Number("depth", encoding.Depth);
                json.Key("element");
                Field(json, encoding.Element!, member: false, value: true);
                break;
            case GesLayoutKind.Point or GesLayoutKind.Vector:
                json.String("unit", encoding.Unit);
                json.BeginArray("axes");
                foreach (var axis in encoding.Axes) Field(json, axis, member: false);
                json.EndArray();
                break;
            case GesLayoutKind.Schema:
                json.String("name", encoding.Schema);
                break;
            case GesLayoutKind.Handle:
                json.String("name", encoding.Handle);
                if (json.HandleProjections && encoding.Projection.Length > 0) json.String("projection", encoding.Projection);
                json.Boolean("versioned", encoding.Versioned);
                break;
            case GesLayoutKind.HandleMap:
                json.String("key", encoding.Handle);
                json.Number("maxCount", encoding.MaxCount);
                json.Number("width", encoding.Width);
                json.Key("value");
                Field(json, encoding.Element!, member: false, value: true);
                break;
            case GesLayoutKind.Temporal when encoding.TemporalKind == GesSchemaTypeKind.Duration:
                json.String("form", DurationFormName(encoding.DurationForm));
                json.BeginArray("parts");
                foreach (var part in encoding.Corners) Field(json, part, member: false);
                json.EndArray();
                break;
            case GesLayoutKind.Temporal:
                json.Number("lower", encoding.Lower);
                json.Number("upper", encoding.Upper);
                json.Number("width", encoding.Width);
                break;
            case GesLayoutKind.Failure:
                json.BeginArray("fields");
                foreach (var part in encoding.Corners) Field(json, part, member: true);
                json.EndArray();
                break;
            case GesLayoutKind.Union:
                json.Number("width", encoding.Width);
                json.BeginArray("alternatives");
                foreach (var alternative in encoding.Alternatives) Field(json, alternative, member: false);
                json.EndArray();
                break;
        }

        json.EndObject();
    }

    // The encoding kind of a date and time type: its name with a lowercase first letter, such as `dateTime`.
    internal static string TemporalName(GesSchemaTypeKind kind)
    {
        var name = kind.ToString();
        return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    internal static string DurationFormName(GesSchemaDurationForm form) => form switch
    {
        GesSchemaDurationForm.Exact => "exact",
        GesSchemaDurationForm.Calendar => "calendar",
        _ => "full"
    };

    private static string Kind(GesLayoutKind kind) => kind switch
    {
        GesLayoutKind.Boolean => "boolean",
        GesLayoutKind.Integer => "integer",
        GesLayoutKind.Quantized => "quantized",
        GesLayoutKind.Float => "float",
        GesLayoutKind.Tag => "tag",
        GesLayoutKind.Flags => "flags",
        GesLayoutKind.Text => "text",
        GesLayoutKind.Bytes => "bytes",
        GesLayoutKind.List => "list",
        GesLayoutKind.Point => "point",
        GesLayoutKind.Vector => "vector",
        GesLayoutKind.Box => "box",
        GesLayoutKind.Disc => "disc",
        GesLayoutKind.Schema => "schema",
        GesLayoutKind.Union => "union",
        GesLayoutKind.Handle => "handle",
        GesLayoutKind.HandleMap => "handleMap",
        GesLayoutKind.Failure => "failure",
        _ => "nothing"
    };

    internal static string Hex(ulong value) => value.ToString("x16", CultureInfo.InvariantCulture);

    private static string Bits(double value) => "0x" + Hex((ulong)BitConverter.DoubleToInt64Bits(value));

    // Writes members in call order: every member or element on its own line, a container closing on its own line.
    internal sealed class Writer
    {
        private readonly StringBuilder _text = new();
        private readonly List<bool> _filled = [];

        // Whether handles name the projection they read through, as they do where a network lists its stores.
        internal bool HandleProjections { get; set; }

        // An object as the whole document or as an array element.
        internal void BeginObject()
        {
            if (_filled.Count > 0) Item();
            Open('{');
        }

        // An object as the value of the member just started with Key.
        internal void BeginValueObject() => Open('{');

        internal void EndObject() => Close('}');

        internal void BeginArray(string key)
        {
            Key(key);
            Open('[');
        }

        internal void EndArray() => Close(']');

        // A member whose value is the object that follows.
        internal void Key(string key)
        {
            Item();
            Quote(key);
            _text.Append(": ");
        }

        internal void String(string key, string value)
        {
            Key(key);
            Quote(value);
        }

        internal void Number(string key, long value)
        {
            Key(key);
            _text.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        internal void Unsigned(string key, ulong value)
        {
            Key(key);
            _text.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        internal void Null(string key)
        {
            Key(key);
            _text.Append("null");
        }

        internal void Boolean(string key, bool value)
        {
            Key(key);
            _text.Append(value ? "true" : "false");
        }

        internal void Strings(string key, IReadOnlyList<string> values)
        {
            Key(key);
            Open('[');
            foreach (var value in values)
            {
                Item();
                Quote(value);
            }

            Close(']');
        }

        public override string ToString() => _text.ToString() + "\n";

        // Starts a member or element on its own line, after a comma unless it is the first.
        private void Item()
        {
            var last = _filled.Count - 1;
            if (_filled[last]) _text.Append(',');
            _filled[last] = true;
            _text.Append('\n').Append(' ', _filled.Count * 2);
        }

        private void Open(char bracket)
        {
            _text.Append(bracket);
            _filled.Add(false);
        }

        private void Close(char bracket)
        {
            var filled = _filled[_filled.Count - 1];
            _filled.RemoveAt(_filled.Count - 1);
            if (filled) _text.Append('\n').Append(' ', _filled.Count * 2);
            _text.Append(bracket);
        }

        private void Quote(string value)
        {
            _text.Append('"');
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"': _text.Append("\\\""); break;
                    case '\\': _text.Append("\\\\"); break;
                    case < ' ': _text.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture)); break;
                    default: _text.Append(character); break;
                }
            }

            _text.Append('"');
        }
    }
}
