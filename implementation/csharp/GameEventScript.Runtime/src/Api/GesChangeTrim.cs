// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// Trims the Texts in the operand of a change request by the types of the state's schema (specs/Network.md#trimmed-text).
internal static class GesChangeTrim
{
    // A value with its Texts trimmed as its declared types say, matched to one of them as encoding matches it. A value, a List or
    // a record in which nothing changes is returned as it is, and so is one that fits no type, an unknown field and a handle.
    internal static GesValue Value(GesResolvedType[] alternatives, GesValue value)
    {
        switch (value.ValueKind)
        {
            case GesBytecodeTypeKind.Text:
                foreach (var type in alternatives)
                {
                    if (type.Kind != GesSchemaTypeKind.Text) continue;
                    var text = value.AsText();
                    var trimmed = type.Untrimmed ? text : GesSchemaValues.TrimText(text);
                    return ReferenceEquals(trimmed, text) ? value : GesValue.GesText(trimmed);
                }

                return value;
            case GesBytecodeTypeKind.List:
                var items = value.AsList();
                GesValue[]? changed = null;
                for (var index = 0; index < items.Length; index++)
                {
                    var item = Element(alternatives, items[index]);
                    if (ReferenceEquals(item.ObjectValue, items[index].ObjectValue)) continue;
                    if (changed is null)
                    {
                        changed = new GesValue[items.Length];
                        for (var copied = 0; copied < changed.Length; copied++) changed[copied] = items[copied];
                    }

                    changed[index] = item;
                }

                return changed is null ? value : GesValue.GesList(changed);
        }

        if (value.FailureTag is { } reason)
        {
            // A failure keeps its tag; the Texts of its details follow the schema that its alternative names for them.
            var details = value.FailureDetails;
            if (details.IsNothing || GesSchemaRules.FailureType(alternatives)?.Details is not { } types) return value;
            var kept = Value(types, details);
            return ReferenceEquals(kept.ObjectValue, details.ObjectValue) ? value : GesValue.Failure(reason, kept);
        }

        if (value.ExternalValue is not null || value.AsMap() is not { } fields) return value;
        if (value.CustomTypeName is null && fields.TextKeyCount == 0)
        {
            foreach (var type in alternatives)
                if (type is { Kind: GesSchemaTypeKind.Map, Handle: not null, Element: { } element }) return Entries(element, value, fields);
            return value;
        }

        GesResolvedDeclaration? record = null;
        foreach (var type in alternatives)
        {
            if (type.Kind != GesSchemaTypeKind.Reference) continue;
            // Only one schema fits a Record; of several a Map takes the first that declares each of its keys.
            if (value.CustomTypeName is { } name ? name != type.ReferenceName : alternatives.Length > 1 && !DeclaresAll(type.Reference!, fields)) continue;
            record = type.Reference;
            break;
        }

        return record is null ? value : Record(record, value);
    }

    // A value as an element of the List among the types of its field.
    internal static GesValue Element(GesResolvedType[] alternatives, GesValue value)
    {
        foreach (var type in alternatives)
            if (type is { Kind: GesSchemaTypeKind.List, Element: { } element }) return Value(element, value);
        return value;
    }

    // A Record of the schema or a Map of its fields with its Texts trimmed.
    internal static GesValue Record(GesResolvedDeclaration schema, GesValue value)
    {
        if (value.ExternalValue is not null || value.AsMap() is not { } fields || (value.CustomTypeName is { } name && name != schema.Name)) return value;
        GesValue[]? changed = null;
        foreach (var field in schema.Fields)
        {
            var index = fields.IndexOfKey(field.Name);
            if (index >= 0) Change(ref changed, fields, index, Value(field.Alternatives, fields.ValueAt(index)));
        }

        return Changed(value, fields, changed);
    }

    private static GesValue Entries(GesResolvedType[] element, GesValue value, GesValueMap map)
    {
        GesValue[]? changed = null;
        for (var index = 0; index < map.Length; index++) Change(ref changed, map, index, Value(element, map.ValueAt(index)));
        return Changed(value, map, changed);
    }

    private static void Change(ref GesValue[]? changed, GesValueMap map, int index, GesValue value)
    {
        if (ReferenceEquals(value.ObjectValue, map.ValueAt(index).ObjectValue)) return;
        if (changed is null)
        {
            changed = new GesValue[map.Length];
            for (var copied = 0; copied < changed.Length; copied++) changed[copied] = map.ValueAt(copied);
        }

        changed[index] = value;
    }

    private static GesValue Changed(GesValue value, GesValueMap map, GesValue[]? changed)
    {
        if (changed is null) return value;
        var result = new GesValue();
        if (value.CustomTypeName is { } name) result.SetRecord(name, map.WithValues(changed));
        else result.SetMap(map.WithValues(changed));
        return result;
    }

    private static bool DeclaresAll(GesResolvedDeclaration schema, GesValueMap fields)
    {
        for (var index = 0; index < fields.Length; index++)
            if (fields.HandleKey(index) is not null || !Array.Exists(schema.Fields, field => field.Name == fields.KeyAt(index))) return false;
        return true;
    }
}
