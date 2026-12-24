// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime;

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

    internal GesStoreDocumentWriter(IReadOnlyList<string> typeNames, GesDocumentFormat format)
    {
        _format = format;
        _sections = typeNames.Count > 1;
        _level = _sections ? 1 : 0;
        for (var index = 0; index < typeNames.Count; index++) _builder.Append(index == 0 ? ":Store(@" : ", @").Append(typeNames[index]);
        if (typeNames.Count > 0) _builder.Append(")\n");
    }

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
        if (_sections && !_opened) _builder.Append('@').Append(_store!.Type.Name).Append(" {\n");
        _opened = true;
        GesDocumentFormatter.Indent(_builder, _level, _format);
        var start = _builder.Length;
        key.WriteStoreKey(_builder);
        _builder.Append(": ");
        var remaining = _format.LineWidth - (_level * _format.Indentation) - GesDocumentFormatter.ScalarLength(_builder, start);
        start = _builder.Length;
        if (remaining < 0 || !Inline(fields, GesDocumentFormatter.Stop(start, remaining)) || !GesDocumentFormatter.Fits(_builder, start, remaining))
        {
            _builder.Length = start;
            Block(fields);
        }

        _builder.Append('\n');
    }

    internal string Finish()
    {
        End();
        return _builder.ToString();
    }

    private void End()
    {
        if (_sections && _opened) _builder.Append("}\n");
        _opened = false;
    }

    private bool IsWritten(int field, GesValue[] fields) => !fields[field].IsNothing && !(_store!.HasDefaults && fields[field].EqualsValue(in _store.Defaults[field]));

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
