// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

// The forms of an input Record the runner may name (specs/Conformance/MarkdownFormat.md#portable-message-and-value-shape): `lazy` builds a
// lazy Record over an adapter-owned source of the entries, with `absent` naming declared fields without a value; `external`
// wraps the eager Record as an external value whose definition has its type name and fields.
internal static class RecordForms
{
    internal static GesValue Build(JsonElement input, string typeName, string[] keys, GesValue[] values)
    {
        var form = input.GetProperty("form").GetString();
        if (form == "external")
        {
            if (input.TryGetProperty("absent", out _)) throw new ArgumentException("Only a lazy Record has absent fields.");
            return GesValue.GesExternal(new ValueApiObservations.ExternalRecord(GesValue.GesRecord(typeName, keys, values)));
        }

        if (form != "lazy") throw new ArgumentException("Unknown record form.");
        var absent = input.TryGetProperty("absent", out var names) ? names.EnumerateArray().Select(name => name.GetString()!).ToArray() : [];
        return GesValue.GesRecord(new TransportSource(typeName, keys, values, absent));
    }

    // A lazy Record of the fields of an eager one, in its canonical order.
    internal static GesValue Lazy(GesValue record)
    {
        var map = record.AsMap()!;
        var keys = new string[map.Length];
        var values = new GesValue[map.Length];
        for (var index = 0; index < map.Length; index++)
        {
            keys[index] = map.KeyAt(index);
            values[index] = map.ValueAt(index);
        }

        return GesValue.GesRecord(new TransportSource(record.CustomTypeName!, keys, values, []));
    }

    // The entries in their given order, then the absent fields; each field's kind follows its value, as a generated source's
    // would follow its schema type.
    private sealed class TransportSource : IGesRecordSource
    {
        private readonly GesValue[] _values;

        internal TransportSource(string typeName, string[] keys, GesValue[] values, string[] absent)
        {
            _values = values;
            PresentFieldCount = values.Count(value => value.ValueKind != GesBytecodeTypeKind.Nothing);
            var kinds = values.Select(Kind).Concat(absent.Select(_ => GesRecordFieldKind.Cached)).ToArray();
            Shape = new GesRecordShape(typeName, [.. keys, .. absent], kinds);
        }

        public GesRecordShape Shape { get; }

        public int PresentFieldCount { get; }

        public GesValue Field(int index) => index < _values.Length ? _values[index] : GesValue.GesNothing();

        private static GesRecordFieldKind Kind(GesValue value) => value.ValueKind switch
        {
            GesBytecodeTypeKind.List or GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom or GesBytecodeTypeKind.Message => GesRecordFieldKind.Nested,
            GesBytecodeTypeKind.Handle => GesRecordFieldKind.Handle,
            GesBytecodeTypeKind.Nothing or GesBytecodeTypeKind.Boolean or GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float or GesBytecodeTypeKind.Percentage => GesRecordFieldKind.Plain,
            _ => GesRecordFieldKind.Cached,
        };
    }
}
