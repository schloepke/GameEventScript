// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The alternative that held for each union of several while a document or value was checked, as a tree of the places in it, so
// that converting the checked value takes the alternatives the check chose. A node is one exact place: a field or named part, a
// List element by its index or a handle Map entry by the canonical text of its key. Only places a check asks for have a node, so
// whatever lies below a place without one chose nothing.
internal sealed class GesUnionChoices
{
    private const int Part = -1;
    private const int MapEntry = -2;

    // The alternative of one union at a place; several unions may stand at one place, as a dependent type selects another one.
    internal sealed class Choice(GesUnionChoices place, GesResolvedType[] alternatives, Choice? next)
    {
        internal GesUnionChoices Place { get; } = place;

        internal GesResolvedType[] Alternatives { get; } = alternatives;

        internal Choice? Next { get; } = next;

        // Null when an alternative around the union failed and took the choice back.
        internal GesResolvedType? Alternative { get; set; }
    }

    private readonly string _name;
    private readonly int _index;
    private Choice? _choices;
    private GesUnionChoices? _parts;
    private GesUnionChoices? _nextPart;
    private GesUnionChoices?[]? _elements;
    private Dictionary<string, GesUnionChoices>? _entries;

    // The place of the checked value itself.
    internal GesUnionChoices()
    {
        _name = "";
        _index = Part;
    }

    private GesUnionChoices(GesUnionChoices outer, string name, int index)
    {
        Outer = outer;
        _name = name;
        _index = index;
    }

    internal GesUnionChoices? Outer { get; }

    internal GesUnionChoices? FindField(string name)
    {
        for (var part = _parts; part is not null; part = part._nextPart)
            if (part._name == name) return part;
        return null;
    }

    internal GesUnionChoices Field(string name)
        => FindField(name) ?? (_parts = new GesUnionChoices(this, name, Part) { _nextPart = _parts });

    internal GesUnionChoices? FindElement(int index) => _elements is not null && index < _elements.Length ? _elements[index] : null;

    internal GesUnionChoices Element(int index)
    {
        if (_elements is null || index >= _elements.Length) Array.Resize(ref _elements, Math.Max(index + 1, 2 * (_elements?.Length ?? 2)));
        return _elements[index] ??= new GesUnionChoices(this, "", index);
    }

    internal GesUnionChoices? FindEntry(GesHandle key) => _entries?.TryGetValue(key.ToString(), out var entry) == true ? entry : null;

    internal GesUnionChoices Entry(string key)
    {
        _entries ??= new Dictionary<string, GesUnionChoices>(StringComparer.Ordinal);
        if (!_entries.TryGetValue(key, out var entry)) _entries[key] = entry = new GesUnionChoices(this, key, MapEntry);
        return entry;
    }

    // The alternative a union chose here, or null.
    internal GesResolvedType? Chosen(GesResolvedType[] alternatives)
    {
        for (var choice = _choices; choice is not null; choice = choice.Next)
            if (ReferenceEquals(choice.Alternatives, alternatives)) return choice.Alternative;
        return null;
    }

    // The choice of a union here, without an alternative until one is set.
    internal Choice ChoiceOf(GesResolvedType[] alternatives)
    {
        for (var choice = _choices; choice is not null; choice = choice.Next)
            if (ReferenceEquals(choice.Alternatives, alternatives)) return choice;
        return _choices = new Choice(this, alternatives, _choices);
    }

    // The place below `to` that this one is below `from`.
    internal GesUnionChoices Moved(GesUnionChoices from, GesUnionChoices to)
    {
        if (ReferenceEquals(this, from)) return to;
        var outer = Outer!.Moved(from, to);
        return _index switch { Part => outer.Field(_name), MapEntry => outer.Entry(_name), _ => outer.Element(_index) };
    }

    // The value path of the place, and of a field in it, as the value path and generated code name it, such as `units[].name`.
    internal string Path(string? field = null)
    {
        var builder = new StringBuilder();
        Write(builder);
        if (field is not null) Write(builder, field);
        return builder.ToString();
    }

    private void Write(StringBuilder builder)
    {
        if (Outer is null) return;
        Outer.Write(builder);
        if (_index == Part) Write(builder, _name);
        else builder.Append("[]");
    }

    private static void Write(StringBuilder builder, string name)
    {
        if (builder.Length > 0) builder.Append('.');
        builder.Append(name);
    }
}
