// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime;

// The text of one entry in a store document, from its indentation through its line break, with what the store document limits need
// to know of it: its scalars, the upper bound of its items and the nesting of its deepest value outside a short line.
internal readonly struct GesEntryText
{
    internal GesEntryText(string text, bool blocks, long depth)
    {
        Text = text;
        Scalars = GesText.CountScalars(text);
        // No text holds more items than characters, so a bound cut off here still is one.
        ItemBound = (int)Math.Min(int.MaxValue, GesStoreDocumentWriter.ItemBound(text, blocks));
        Depth = (int)Math.Min(int.MaxValue, depth);
    }

    // Null where a store keeps no text.
    internal readonly string? Text;
    internal readonly int Scalars;
    internal readonly int ItemBound;
    internal readonly int Depth;

    internal bool IsSame(in GesEntryText other)
        => string.Equals(Text, other.Text, StringComparison.Ordinal) && Scalars == other.Scalars && ItemBound == other.ItemBound && Depth == other.Depth;
}

// Writes a store document (specs/HostRuntime.md#printing-stores) entry by entry, straight from the fields of the stores: the
// header names every type; one type writes its entries at the root, several types one section each, an empty one none.
// What every entry of a type shares, such as the text of its keys and the types of its fields, is worked out once.
internal sealed class GesStoreDocumentWriter
{
    // A written field: its index in the store, its key with the colon, and its schema types in a type with a state schema.
    private readonly struct Column
    {
        internal Column(int field, string key, GesResolvedType[]? types)
        {
            Field = field;
            Key = key;
            Types = types;
        }

        internal readonly int Field;
        internal readonly string Key;
        internal readonly GesResolvedType[]? Types;
    }

    private readonly StringBuilder _builder = new();
    private readonly GesDocumentFormat _format;
    private readonly bool _sections;
    private readonly int _level;
    private readonly List<Column> _columns = [];
    private GesInternalStore? _store;
    private GesFileScope? _scope;

    // Whether the entries of the current section have begun.
    private bool _opened;

    // A print with kept texts joins the document once from these pieces, which come before what the builder holds; null without
    // one. The sums count in them what the limits do.
    private List<string>? _pieces;
    private int _length;
    private long _scalars;
    private long _itemBound;

    // The nesting of the deepest value that is no part of a short line. A reader counts the entry's Map, at most two levels for each
    // level of a value (`:Record("Name", [...])`) and two more for a leaf in its explicit form: 63 of its 64 levels for a value of
    // 30. Each level takes an opening and a closing character, so an entry on a line of up to 127 never has more than 63 either.
    private long _deepest;
    private const long SurelyReadDepth = 30;
    private readonly bool _isWide;

    // Debug builds read texts up to this length again to check the bounds; longer ones would slow each commit too much.
    private const int CheckedLength = 16_384;

    internal GesStoreDocumentWriter(IReadOnlyList<string> typeNames, GesDocumentFormat format)
    {
        _format = format;
        _sections = typeNames.Count > 1;
        _level = _sections ? 1 : 0;
        _isWide = format.LineWidth > 127;
        for (var index = 0; index < typeNames.Count; index++) _builder.Append(index == 0 ? ":Store(@" : ", @").Append(typeNames[index]);
        if (typeNames.Count > 0) _builder.Append(")\n");
    }

    // What the text of an entry depends on beside its key and fields.
    internal GesDocumentFormat Format => _format;

    internal int Level => _level;

    // Starts the entries of a store. A type with a state schema writes the values its fields read by name bare, and its nested
    // records as Maps. `written` says which fields a document writes; computed ones are never written
    // (specs/Schemas.md#computed-fields).
    internal void Begin(GesInternalStore store, bool[] written, GesResolvedDeclaration? state)
    {
        End();
        _store = store;
        _scope = state?.Scope;
        _columns.Clear();
        for (var field = 0; field < written.Length; field++)
        {
            var name = store.FieldName(field);
            if (!written[field] || GesDocumentFormatter.IsComputed(state, name)) continue;
            var key = new StringBuilder();
            if (GesText.IsFieldName(name)) key.Append(name);
            else GesTextLiteralReader.AppendQuoted(key, name);
            _columns.Add(new Column(field, key.Append(": ").ToString(), state is null ? null : GesDocumentFormatter.FieldTypes(state, name)));
        }
    }

    // Writes an entry: its key, and the Map of the written fields that hold a value other than their default. The value stays
    // a Map literal; its fields may hold blocks.
    internal void Write(GesHandle key, GesValue[] fields)
    {
        Open();
        GesDocumentFormatter.Indent(_builder, _level, _format);
        var start = _builder.Length;
        key.WriteStoreKey(_builder);
        _builder.Append(": ");
        var remaining = _format.LineWidth - (_level * _format.Indentation) - GesDocumentFormatter.ScalarLength(_builder, start);
        start = _builder.Length;
        if (remaining < 0 || !Inline(fields, GesDocumentFormatter.Stop(start, remaining)) || !GesDocumentFormatter.Fits(_builder, start, remaining))
        {
            _builder.Length = start;
            Deepen(fields);
            Block(fields);
        }
        else if (_isWide)
        {
            Deepen(fields);
        }

        _builder.Append('\n');
    }

    // Writes an entry by the text its store kept.
    internal void Write(in GesEntryText text)
    {
        Open();
        Flush();
        Join(in text);
    }

    // Writes an entry and gives its text for the store to keep.
    internal GesEntryText WriteKept(GesHandle key, GesValue[] fields)
    {
        var text = Print(key, fields);
        Join(in text);
        return text;
    }

    // The text of an entry, which the document does not get yet.
    private GesEntryText Print(GesHandle key, GesValue[] fields)
    {
        Open();
        Flush();
        var deepest = _deepest;
        _deepest = 0;
        Write(key, fields);
        var text = new GesEntryText(_builder.ToString(), _format.Blocks, _deepest);
        _builder.Clear();
        _deepest = deepest;
        return text;
    }

#if DEBUG
    // Whether a kept text is what the entry prints now.
    internal bool Prints(GesHandle key, GesValue[] fields, in GesEntryText kept) => Print(key, fields).IsSame(in kept);
#endif

    private void Open()
    {
        if (_sections && !_opened) _builder.Append('@').Append(_store!.Type.Name).Append(" {\n");
        _opened = true;
    }

    private void Flush()
    {
        if (_builder.Length == 0) return;
        Join(new GesEntryText(_builder.ToString(), _format.Blocks, 0));
        _builder.Clear();
    }

    private void Join(in GesEntryText text)
    {
        (_pieces ??= new List<string>(_store!.Count + 4)).Add(text.Text!);
        _length = checked(_length + text.Text!.Length);
        _scalars += text.Scalars;
        _itemBound += text.ItemBound;
        _deepest = Math.Max(_deepest, text.Depth);
    }

    // The printed text, whose size nothing checks.
    internal string Finish()
    {
        End();
        if (_pieces is null) return _builder.ToString();
        Flush();
        return string.Create(_length, _pieces, static (text, pieces) =>
        {
            foreach (var piece in pieces)
            {
                piece.AsSpan().CopyTo(text);
                text = text[piece.Length..];
            }
        });
    }

    // The printed text, which the store reader takes with these limits (specs/HostRuntime.md#store-document-limits): cheap upper
    // bounds say when it surely does, and otherwise the reader itself decides. Throws its limit error.
    internal string Finish(GesDocumentLimits limits)
    {
        var text = Finish();
        if (SurelyReads(text, limits))
        {
            Debug.Assert(text.Length > CheckedLength || Refusal(text, limits) is null, "The bounds let a store document through that the reader refuses.");
            return text;
        }

        if (Refusal(text, limits) is not { } refusal) return text;
        var (line, column) = GesDocumentSyntax.Location(text, refusal.Start);
        throw new GesDocumentException(refusal.Code, line, column, refusal.LimitName, refusal.LimitValue);
    }

    // The limit that keeps the reader from taking the text. Its other errors are no matter of size.
    private static GesDocumentDiagnostic? Refusal(string text, GesDocumentLimits limits)
        => GesDocumentReader.ReadStore(text, limits.Scalars, limits.Items).Diagnostic is { LimitName: not null } diagnostic ? diagnostic : null;

    // A text has no more scalars than UTF-16 units and no more items than characters, so a text within both limits by its length
    // alone needs no look at it.
    private bool SurelyReads(string text, GesDocumentLimits limits)
    {
        if (_deepest > SurelyReadDepth) return false;
        if (text.Length > limits.Scalars && (_pieces is null ? GesText.CountScalars(text) : _scalars) > limits.Scalars) return false;
        return text.Length <= limits.Items || (_pieces is null ? ItemBound(text, _format.Blocks) : _itemBound) <= limits.Items;
    }

    // At least the items the reader counts: each follows a comma, an opening bracket or a line break. A block, which starts its own
    // line, counts its head and its first part as well. The same characters within a text only raise the bound.
    internal static long ItemBound(string text, bool blocks)
    {
        // Vectors, because a loop over single characters costs about a sixth of the print.
        var units = MemoryMarshal.Cast<char, ushort>(text.AsSpan());
        var vectors = MemoryMarshal.Cast<ushort, Vector<ushort>>(units);
        long bound = 0;
        long lines = 0;
        for (var start = 0; start < vectors.Length; start += ushort.MaxValue)
        {
            var bounds = Vector<ushort>.Zero;
            var breaks = Vector<ushort>.Zero;
            foreach (var vector in vectors.Slice(start, Math.Min(ushort.MaxValue, vectors.Length - start)))
            {
                // A hit is all ones, so subtracting it counts one. Clearing bit 2 makes `,` a `(`, setting bit 5 makes `[` a `{`.
                bounds -= Vector.Equals(vector & new Vector<ushort>(0xFFFB), new Vector<ushort>('('));
                bounds -= Vector.Equals(vector | new Vector<ushort>(0x20), new Vector<ushort>('{'));
                breaks -= Vector.Equals(vector, new Vector<ushort>('\n'));
            }

            for (var lane = 0; lane < Vector<ushort>.Count; lane++)
            {
                bound += bounds[lane];
                lines += breaks[lane];
            }
        }

        foreach (var unit in units[(vectors.Length * Vector<ushort>.Count)..])
        {
            if (unit == '\n') lines++;
            else if (unit is ',' or '[' or '(' or '{') bound++;
        }

        return bound + (blocks ? 3 * lines : lines);
    }

    private void End()
    {
        if (_sections && _opened) _builder.Append("}\n");
        _opened = false;
    }

    private bool IsWritten(int field, GesValue[] fields) => !fields[field].IsNothing && !(_store!.HasDefaults && fields[field].EqualsValue(in _store.Defaults[field]));

    // Apart from the loops that write the fields, whose compiled code it would slow down.
    private void Deepen(GesValue[] fields)
    {
        foreach (var column in _columns) _deepest = Math.Max(_deepest, fields[column.Field].NestingDepth);
    }

    private bool Inline(GesValue[] fields, int stop)
    {
        var place = GesDocumentFormatter.Places(_format, _scope);
        var first = true;
        foreach (var column in _columns)
        {
            if (!IsWritten(column.Field, fields)) continue;
            _builder.Append(first ? "[" : ", ").Append(column.Key);
            first = false;
            if (!GesDocumentFormatter.AppendInline(_builder, in fields[column.Field], _format, stop, _scope, column.Types, null, place)) return false;
        }

        _builder.Append(first ? "[:]" : "]");
        return _builder.Length <= stop;
    }

    private void Block(GesValue[] fields)
    {
        var place = GesDocumentFormatter.Places(_format, _scope);
        var first = true;
        foreach (var column in _columns)
        {
            if (!IsWritten(column.Field, fields)) continue;
            if (first) _builder.Append("[\n");
            first = false;
            GesDocumentFormatter.Indent(_builder, _level + 1, _format);
            var start = _builder.Length;
            _builder.Append(column.Key);
            var indented = ((_level + 1) * _format.Indentation) + GesDocumentFormatter.ScalarLength(_builder, start);
            GesDocumentFormatter.WriteValue(_builder, fields[column.Field], _level + 1, indented, _format, commas: false, _scope, column.Types, null, place);
            _builder.Append('\n');
        }

        if (first)
        {
            _builder.Append("[:]");
            return;
        }

        GesDocumentFormatter.Indent(_builder, _level, _format);
        _builder.Append(']');
    }
}
