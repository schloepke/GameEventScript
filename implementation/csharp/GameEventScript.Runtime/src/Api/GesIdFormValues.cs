// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The value side of the form: the canonical text of a value and the value of a text. Accepting a text needs no value.
internal sealed partial class GesIdForm
{
    // The canonical text of a value; throws GesIdException when the form does not take it.
    internal string Text(GesValue value)
    {
        var builder = new StringBuilder();
        if (IsSet)
        {
            WriteSet(0, value, builder);
            return builder.ToString();
        }

        if (value.CustomTypeName is { } name && name != RecordName) throw new GesIdException($"a :{name} is no :{RecordName}");
        if (value.ExternalValue is not null || value.MaterializedMap() is not { } given) throw new GesIdException($"it takes a Map or a :{RecordName}");
        CheckNames(given);
        builder.Append('{');
        for (var index = 0; index < _nodes.Length; index = _nodes[index].Next)
        {
            ref readonly var node = ref _nodes[index];
            var held = Held(given, index);
            if (held.IsNothing)
            {
                if (node.Optional) continue;
                throw new GesIdException($"'{node.Path}' is missing");
            }

            if (builder.Length > 1) builder.Append(',');
            builder.Append('"').Append(node.Name).Append("\":");
            if (node.Kind == GesSchemaNodeKind.List) WriteSet(index, held, builder);
            else WriteScalar(in node, held, builder);
        }

        return builder.Append('}').ToString();
    }

    // The value a Map gives a field, or for none and nothing its default: a literal, or the value of the sibling it names.
    private GesValue Held(GesValueMap given, int index)
    {
        ref readonly var node = ref _nodes[index];
        for (var key = 0; key < given.Length; key++)
            if (given.KeyAt(key) == node.Name && !given.ValueAt(key).IsNothing) return given.ValueAt(key);
        if (node.Default is not { } fallback) return default;
        if (fallback.Kind != GesSchemaDefaultKind.Field)
            return GesSchemaValues.Literal(fallback, node.Kind == GesSchemaNodeKind.Integer, node.ValueKind == GesSchemaTypeKind.Percentage, node.Unit);
        return Held(given, Field(fallback.Name));
    }

    private void CheckNames(GesValueMap given)
    {
        for (var key = 0; key < given.Length; key++)
            if (Field(given.KeyAt(key)) < 0) throw new GesIdException($"':{RecordName}' has no field '{given.KeyAt(key)}'");
    }

    // The node of a field; an element of a List is none.
    private int Field(string name)
    {
        for (var index = 0; index < _nodes.Length; index = _nodes[index].Next)
            if (_nodes[index].Name == name) return index;
        return -1;
    }

    private void WriteSet(int index, GesValue value, StringBuilder builder)
    {
        ref readonly var element = ref _nodes[index + 1];
        if (value.ValueKind != GesBytecodeTypeKind.List) throw new GesIdException($"{Place(in _nodes[index])} takes a List");
        var items = value.AsList();
        var count = 0L;
        builder.Append('[');
        if (element.Kind is GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag)
        {
            var names = new SortedSet<string>(GesText.ScalarComparer);
            for (var item = 0; item < items.Length; item++) names.Add(Name(in element, items[item]));
            foreach (var name in names)
            {
                if (count++ > 0) builder.Append(',');
                GesJson.Quote(builder, name);
            }
        }
        else
        {
            var numbers = new SortedSet<ulong>();
            for (var item = 0; item < items.Length; item++) numbers.Add(Index(in element, items[item]));
            foreach (var number in numbers)
            {
                if (count++ > 0) builder.Append(',');
                WriteNumber(in element, number, builder);
            }
        }

        if (count > _nodes[index].MaxCount) throw new GesIdException($"{Place(in _nodes[index])} holds {count} different elements, more than {_nodes[index].MaxCount}");
        builder.Append(']');
    }

    private static void WriteScalar(in GesSchemaNode node, GesValue value, StringBuilder builder)
    {
        if (node.Kind == GesSchemaNodeKind.Boolean)
        {
            if (value.ValueKind != GesBytecodeTypeKind.Boolean) throw new GesIdException($"{Place(in node)} takes a Boolean");
            builder.Append(value.AsBoolean() ? "true" : "false");
        }
        else if (node.Kind is GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag) GesJson.Quote(builder, Name(in node, value));
        else WriteNumber(in node, Index(in node, value), builder);
    }

    // A Text within its maximum, or the name of one of the tags.
    private static string Name(in GesSchemaNode node, GesValue value)
    {
        if (node.Kind == GesSchemaNodeKind.Tag)
            return value.ValueKind != GesBytecodeTypeKind.Tag ? throw new GesIdException($"{Place(in node)} takes a Tag")
                : Array.IndexOf(node.Tags!, value.AsText()) < 0 ? throw new GesIdException($"{Place(in node)} does not take #{value.AsText()}")
                : value.AsText();
        if (value.ValueKind != GesBytecodeTypeKind.Text || GesText.GetInvalidUtf16Offset(value.AsText()) >= 0) throw new GesIdException($"{Place(in node)} takes a Text");
        return Encoding.UTF8.GetByteCount(value.AsText()) > node.MaxCount ? throw new GesIdException($"{Place(in node)} is longer than {node.MaxCount} bytes") : value.AsText();
    }

    // The index of a number in its range, rounded to the step as a field of the type is.
    private static ulong Index(in GesSchemaNode node, GesValue value)
    {
        var percent = value.ValueKind == GesBytecodeTypeKind.Percentage;
        if (!(value.ValueKind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float || percent) || percent != (node.ValueKind == GesSchemaTypeKind.Percentage) || value.ValueUnit != node.Unit)
            throw new GesIdException($"{Place(in node)} takes a {(node.ValueKind == GesSchemaTypeKind.Quantity ? "Quantity in " + node.Unit.ToSuffix() : node.ValueKind == GesSchemaTypeKind.Percentage ? "Percentage" : "Number without a unit")}");
        var number = value.AsNumeric;
        if (node.Kind == GesSchemaNodeKind.Integer)
        {
            if (value.ValueKind != GesBytecodeTypeKind.Integer && (number != Math.Floor(number) || number is >= 9223372036854775808d or < -9223372036854775808d))
                throw new GesIdException($"{Place(in node)} takes a whole number");
            var whole = value.ValueKind == GesBytecodeTypeKind.Integer ? value.AsInteger() : (long)number;
            return InRange(in node, whole) ? unchecked((ulong)whole - (ulong)node.Lower) : throw new GesIdException($"{Place(in node)} lies outside its range");
        }

        return InRange(in node, number) ? GesSchemaNumbers.Index(in node, number) : throw new GesIdException($"{Place(in node)} lies outside its range");
    }

    private static void WriteNumber(in GesSchemaNode node, ulong index, StringBuilder builder)
    {
        if (node.Kind == GesSchemaNodeKind.Integer) builder.Append(unchecked((long)(index + (ulong)node.Lower)).ToString(CultureInfo.InvariantCulture));
        else builder.Append(GesNumber.FormatCanonicalFloat(GesSchemaNumbers.Value(in node, index)));
    }

    private static string Place(in GesSchemaNode node) => node.Path.Length == 0 ? "it" : node.Path == "[]" ? "an element" : $"'{node.Path}'";

    // The value an accepted text spells, as a field of the type would decode it: a List, or a Record whose absent fields are
    // nothing.
    internal GesValue Value(string text) => IsSet ? Typed(0, GesJson.Read(text, true)) : Record(GesJson.Read(text, true));

    // The canonical spelling of a text that is JSON of a value the form takes in another spelling; null for any other text.
    internal string? Spelling(string text)
    {
        if (text.Length > LargestLength) return null;
        try { return Text(Value(text)); }
        catch (GesMessageFormatException) { return null; }
        catch (GesIdException) { return null; }
    }

    private GesValue Record(GesValue json)
    {
        if (json.ValueKind != GesBytecodeTypeKind.Map) throw new GesIdException("it takes an object");
        var given = json.AsMap()!;
        var keys = new List<string>();
        var values = new List<GesValue>();
        CheckNames(given);
        for (var index = 0; index < _nodes.Length; index = _nodes[index].Next)
        {
            var value = default(GesValue);
            for (var key = 0; key < given.Length; key++)
                if (given.KeyAt(key) == _nodes[index].Name) value = Typed(index, given.ValueAt(key));
            keys.Add(_nodes[index].Name);
            values.Add(value);
        }

        return GesValue.GesRecord(RecordName, keys.ToArray(), values.ToArray());
    }

    // A JSON value as the kind and unit its node has; one of another JSON type stays and is refused by the writer.
    private GesValue Typed(int index, GesValue json)
    {
        ref readonly var node = ref _nodes[index];
        switch (json.ValueKind)
        {
            case GesBytecodeTypeKind.List when node.Kind == GesSchemaNodeKind.List:
                var items = json.AsList();
                var elements = new GesValue[items.Length];
                for (var item = 0; item < elements.Length; item++) elements[item] = Typed(index + 1, items[item]);
                return GesValue.GesList(elements);
            case GesBytecodeTypeKind.Text when node.Kind == GesSchemaNodeKind.Tag:
                return GesText.IsTagValue(json.AsText()) ? GesValue.GesTag(json.AsText()) : json;
            case GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float when node.ValueKind == GesSchemaTypeKind.Percentage:
                return GesValue.GesPercentage(json.AsNumeric);
            case GesBytecodeTypeKind.Integer when node.Kind == GesSchemaNodeKind.Integer:
                return GesValue.GesInteger(json.AsInteger(), node.Unit);
            case GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float when node.Kind is GesSchemaNodeKind.Integer or GesSchemaNodeKind.Quantized:
                return GesValue.GesFloat(json.AsNumeric, node.Unit);
            default:
                return json;
        }
    }
}

/// <summary>A value that an id form does not take; the message says why, as the end of a sentence.</summary>
internal sealed class GesIdException(string message) : Exception(message);
