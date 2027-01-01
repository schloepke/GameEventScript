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
internal static class GesIdFormValues
{
    // The canonical text of a value; throws GesIdException when the form does not take it.
    internal static string Text(this GesIdForm form, GesValue value)
    {
        var builder = new StringBuilder();
        if (form.IsSet)
        {
            WriteSet(form, 0, value, builder);
            return builder.ToString();
        }

        if (value.CustomTypeName is { } name && name != form.RecordName) throw new GesIdException($"a :{name} is no :{form.RecordName}");
        if (value.ExternalValue is not null || value.MaterializedMap() is not { } given) throw new GesIdException($"it takes a Map or a :{form.RecordName}");
        CheckNames(form, given);
        builder.Append('{');
        for (var index = 0; index < form.Nodes.Length; index = form.Nodes[index].Next)
        {
            ref readonly var node = ref form.Nodes[index];
            var held = Held(form, given, index);
            if (held.IsNothing)
            {
                if (node.Optional) continue;
                throw new GesIdException($"'{node.Path}' is missing");
            }

            if (builder.Length > 1) builder.Append(',');
            builder.Append('"').Append(node.Name).Append("\":");
            if (node.Kind == GesSchemaNodeKind.List) WriteSet(form, index, held, builder);
            else WriteScalar(in node, held, builder);
        }

        return builder.Append('}').ToString();
    }

    // The value a Map gives a field, or for none and nothing its default: a literal, or the value of the sibling it names.
    private static GesValue Held(GesIdForm form, GesValueMap given, int index)
    {
        ref readonly var node = ref form.Nodes[index];
        for (var key = 0; key < given.Length; key++)
            if (given.KeyAt(key) == node.Name && !given.ValueAt(key).IsNothing) return given.ValueAt(key);
        if (node.Default is not { } fallback) return default;
        if (fallback.Kind != GesSchemaDefaultKind.Field)
            return GesSchemaValues.Literal(fallback, node.Kind == GesSchemaNodeKind.Integer, node.ValueKind == GesSchemaTypeKind.Percentage, node.Unit);
        return Held(form, given, Field(form, fallback.Name));
    }

    private static void CheckNames(GesIdForm form, GesValueMap given)
    {
        for (var key = 0; key < given.Length; key++)
            if (Field(form, given.KeyAt(key)) < 0) throw new GesIdException($"':{form.RecordName}' has no field '{given.KeyAt(key)}'");
    }

    // The node of a field; an element of a List is none.
    private static int Field(GesIdForm form, string name)
    {
        for (var index = 0; index < form.Nodes.Length; index = form.Nodes[index].Next)
            if (form.Nodes[index].Name == name) return index;
        return -1;
    }

    private static void WriteSet(GesIdForm form, int index, GesValue value, StringBuilder builder)
    {
        ref readonly var element = ref form.Nodes[index + 1];
        if (value.ValueKind != GesBytecodeTypeKind.List) throw new GesIdException($"{Place(in form.Nodes[index])} takes a List");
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

        if (count > form.Nodes[index].MaxCount) throw new GesIdException($"{Place(in form.Nodes[index])} holds {count} different elements, more than {form.Nodes[index].MaxCount}");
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
            return GesIdForm.InRange(in node, whole) ? unchecked((ulong)whole - (ulong)node.Lower) : throw new GesIdException($"{Place(in node)} lies outside its range");
        }

        return GesIdForm.InRange(in node, number) ? GesIdForm.Index(in node, number) : throw new GesIdException($"{Place(in node)} lies outside its range");
    }

    private static void WriteNumber(in GesSchemaNode node, ulong index, StringBuilder builder)
    {
        if (node.Kind == GesSchemaNodeKind.Integer) builder.Append(unchecked((long)(index + (ulong)node.Lower)).ToString(CultureInfo.InvariantCulture));
        else builder.Append(GesNumber.FormatCanonicalFloat(GesIdForm.Value(in node, index)));
    }

    private static string Place(in GesSchemaNode node) => node.Path.Length == 0 ? "it" : node.Path == "[]" ? "an element" : $"'{node.Path}'";

    // The value an accepted text spells, as a field of the type would decode it: a List, or a Record whose absent fields are
    // nothing.
    internal static GesValue Value(this GesIdForm form, string text) => form.IsSet ? Typed(form, 0, GesJson.Read(text, true)) : Record(form, GesJson.Read(text, true));

    // The canonical spelling of a text that is JSON of a value the form takes in another spelling; null for any other text.
    internal static string? Spelling(this GesIdForm form, string text)
    {
        if (text.Length > GesIdForm.LargestLength) return null;
        try { return form.Text(form.Value(text)); }
        catch (GesMessageFormatException) { return null; }
        catch (GesIdException) { return null; }
    }

    private static GesValue Record(GesIdForm form, GesValue json)
    {
        if (json.ValueKind != GesBytecodeTypeKind.Map) throw new GesIdException("it takes an object");
        var given = json.AsMap()!;
        var keys = new List<string>();
        var values = new List<GesValue>();
        CheckNames(form, given);
        for (var index = 0; index < form.Nodes.Length; index = form.Nodes[index].Next)
        {
            var value = default(GesValue);
            for (var key = 0; key < given.Length; key++)
                if (given.KeyAt(key) == form.Nodes[index].Name) value = Typed(form, index, given.ValueAt(key));
            keys.Add(form.Nodes[index].Name);
            values.Add(value);
        }

        return GesValue.GesRecord(form.RecordName, keys.ToArray(), values.ToArray());
    }

    // A JSON value as the kind and unit its node has; one of another JSON type stays and is refused by the writer.
    private static GesValue Typed(GesIdForm form, int index, GesValue json)
    {
        ref readonly var node = ref form.Nodes[index];
        switch (json.ValueKind)
        {
            case GesBytecodeTypeKind.List when node.Kind == GesSchemaNodeKind.List:
                var items = json.AsList();
                var elements = new GesValue[items.Length];
                for (var item = 0; item < elements.Length; item++) elements[item] = Typed(form, index + 1, items[item]);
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
