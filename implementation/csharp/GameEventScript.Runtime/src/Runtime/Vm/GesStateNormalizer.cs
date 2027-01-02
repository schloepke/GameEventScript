// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// One normalization of a state, whose meaning GesSchemaValues.NormalizeState describes. It keeps the steps to the value it stands at, so
// that only an error writes a path, and one buffer for the fields of the records around it, so that a Record takes just what it holds.
internal sealed class GesStateNormalizer(IReadOnlyDictionary<string, GesResolvedDeclaration> declarations, bool derive, GesFileScope? raw)
{
    private const string Element = "[]";

    private string[] _path = new string[8];
    private int _depth;

    // The values the records being built hold, and for each of their fields in schema order the place of its value there, or -1; before
    // a field is read, its place in the given Record.
    private GesValue[] _values = new GesValue[16];
    private int _held;
    private int[] _places = new int[32];
    private int _fields;

    internal GesValue Record(GesResolvedDeclaration schema, in GesValue value, GesUnionChoices? chosen)
    {
        if (value.AsMap() is not { } given) throw Error(GesWireException.TypeMismatch);
        var fields = schema.Fields;
        var (first, held) = (_fields, _held);
        _fields += fields.Length;
        if (_fields > _places.Length) Array.Resize(ref _places, Math.Max(_fields, 2 * _places.Length));
        Locate(schema, given, first);
        for (var index = 0; index < fields.Length; index++)
        {
            var field = fields[index];
            var place = _places[first + index];
            _places[first + index] = -1;
            GesValue state = default;
            if (place >= 0) state = given.ValueAt(place);
            else if (field.Default is null || !GesSchemaValues.HeldState(schema, field, given, out state))
            {
                if (field.Marker == GesSchemaFieldMarker.Optional) continue;
                if (raw is not null || !GesSchemaRules.KeepsNothing(field))
                {
                    Enter(field.Name);
                    throw Error(GesWireException.MissingField);
                }
            }

            if (state.Kind == GesBytecodeTypeKind.Nothing && field.Marker == GesSchemaFieldMarker.Optional && !GesSchemaValues.KeepsFailure(field.Alternatives, in state)) continue;
            Enter(field.Name);
            var normalized = Value(field.Alternatives, GesSchemaValues.FillState(field, state), chosen?.FindField(field.Name));
            _depth--;
            if (_held == _values.Length) Array.Resize(ref _values, 2 * _held);
            _places[first + index] = _held;
            _values[_held++] = normalized;
        }

        var count = _held - held;
        (_fields, _held) = (first, held);
        return derive && schema.Computed.Length > 0 ? Derived(schema, first, count) : Built(schema, first, count);
    }

    // Finds the fields in the given Record in one walk, as its Text keys stand in the same canonical order.
    private void Locate(GesResolvedDeclaration schema, GesValueMap given, int first)
    {
        var (key, keys) = (0, given.TextKeyCount);
        foreach (var index in schema.CanonicalFieldOrder)
        {
            var name = schema.Fields[index].Name;
            var isHeld = false;
            while (key < keys && !(isHeld = given.KeyAt(key) == name) && GesText.ScalarComparer.Compare(given.KeyAt(key), name) < 0) key++;
            _places[first + index] = isHeld ? key++ : -1;
        }
    }

    // The fields from the buffer in the canonical order of their names.
    private GesValue Built(GesResolvedDeclaration schema, int first, int count)
    {
        var keys = new string[count];
        var values = new GesValue[count];
        var next = 0;
        foreach (var index in schema.CanonicalFieldOrder)
        {
            if (_places[first + index] is var place && place < 0) continue;
            keys[next] = schema.Fields[index].Name;
            values[next++] = _values[place];
        }

        var record = new GesValue();
        record.SetRecord(schema.Name, new GesValueMap(keys, values));
        return record;
    }

    private GesValue Derived(GesResolvedDeclaration schema, int first, int count)
    {
        var keys = new List<string>(count + schema.Computed.Length);
        var values = new List<GesValue>(count + schema.Computed.Length);
        for (var index = 0; index < schema.Fields.Length; index++)
        {
            if (_places[first + index] is var place && place < 0) continue;
            keys.Add(schema.Fields[index].Name);
            values.Add(_values[place]);
        }

        GesSchemaValues.Derive(schema.Computed, keys, values);
        return GesValue.GesRecord(schema.Name, keys.ToArray(), values.ToArray());
    }

    // The value of a field that stands alone.
    internal GesValue Field(GesResolvedField field, in GesValue value)
    {
        Enter(field.Name);
        return Value(field.Alternatives, value, null);
    }

    // Nested Records normalize against their schema, chosen by the Record's name among the alternatives; Lists and Map
    // values normalize element by element. A value takes the alternative a check chose for it, and an unchecked Map the first
    // that holds it.
    internal GesValue Value(GesResolvedType[] alternatives, GesValue value, GesUnionChoices? chosen)
    {
        if (value.Kind == GesBytecodeTypeKind.Nothing)
        {
            if (!value.IsFailure) return value;
            if (GesSchemaRules.FailureType(alternatives) is not { } reasons) return default;
            if (value.FailureDetails is not { IsNothing: false } described) return value;
            if (reasons.Details is null) return GesValue.Failure(value.FailureTag!, described.WithoutFailures());
            Enter("details");
            var details = Value(reasons.Details, described, chosen?.FindField("details"));
            _depth--;
            return GesValue.Failure(value.FailureTag!, details);
        }

        var taken = chosen?.Chosen(alternatives);
        if (raw is not null && GesSchemaValues.TakesMapInSeveral(alternatives, value)) taken = GesSchemaValues.FirstHolding(alternatives, value, raw);
        if (taken is not null)
        {
            if (Converted(taken, in value, chosen) is { } converted) return converted;
        }
        else
        {
            foreach (var type in alternatives)
                if (Converted(type, in value, chosen) is { } converted) return converted;
        }

        // A field that only takes Records accepts no other value; other values are hashed as they are.
        if (value.AsMap() is null && OnlyRecords(alternatives)) throw Error(GesWireException.TypeMismatch);
        return value.WithoutFailures();
    }

    // The value as one type normalizes it, or null where the type holds no values of its own or does not take this one.
    private GesValue? Converted(GesResolvedType type, in GesValue value, GesUnionChoices? chosen)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Reference when type.Reference is { } reference && value.AsMap() is not null:
            {
                var declaration = reference;
                if (value.CustomTypeName is { } name && name != reference.Name && declarations.TryGetValue(name, out var named)) declaration = named;
                return declaration.Kind == GesSchemaKind.Schema && !declaration.Abstract ? Record(declaration, in value, chosen) : null;
            }
            case GesSchemaTypeKind.List when type.Element is { } element && value.Kind == GesBytecodeTypeKind.List && value.ObjectValue is GesValue[] items:
            {
                var normalized = new GesValue[items.Length];
                Enter(Element);
                for (var index = 0; index < items.Length; index++) normalized[index] = Value(element, items[index], chosen?.FindElement(index));
                _depth--;
                var list = new GesValue();
                list.SetList(normalized);
                return list;
            }
            case GesSchemaTypeKind.Map when type.Element is { } element && value.AsMap() is { } map && value.CustomTypeName is null:
            {
                var values = new GesValue[map.Length];
                Enter(Element);
                for (var index = 0; index < values.Length; index++)
                {
                    var entry = chosen is null ? null : map.HandleKey(index) is { } handle ? chosen.FindEntry(handle) : chosen.FindElement(index);
                    values[index] = Value(element, map.ValueAt(index), entry?.FindField("value"));
                }

                _depth--;
                return GesValue.GesMap(map.WithValues(values));
            }
            default:
                return null;
        }
    }

    private static bool OnlyRecords(GesResolvedType[] alternatives)
    {
        foreach (var type in alternatives)
            if (type.Kind != GesSchemaTypeKind.Reference) return false;
        return true;
    }

    private void Enter(string step)
    {
        if (_depth == _path.Length) Array.Resize(ref _path, 2 * _depth);
        _path[_depth++] = step;
    }

    private GesWireException Error(string code)
    {
        var path = new StringBuilder();
        for (var index = 0; index < _depth; index++)
        {
            if (path.Length > 0 && !ReferenceEquals(_path[index], Element)) path.Append('.');
            path.Append(_path[index]);
        }

        return new GesWireException(code, path.ToString());
    }
}
