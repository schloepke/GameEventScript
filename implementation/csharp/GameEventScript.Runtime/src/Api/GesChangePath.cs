// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// One step of a change path: a field and, with an index, one element of its List.
internal readonly record struct GesChangePathStep(string Name, int Index);

// The place in an entry's state that a change operation names (specs/HostRuntime.md#change-paths), parsed. The first step is
// held inline, so the path of a field or of one of its elements allocates nothing and its text is built only when it is read.
internal readonly struct GesChangePath
{
    // The most names and indices of a path, counted alone.
    internal const int MaxParts = 16;

    private readonly GesChangePathStep[]? _rest;

    // The path of a field the schema declares, or with a one-based index of one of its elements.
    internal GesChangePath(string name, int index = 0) : this(name, index, null)
    {
    }

    internal GesChangePath(string? name, int index, GesChangePathStep[]? rest)
    {
        Name = name;
        Index = index;
        _rest = rest;
    }

    // The top-level field; null for the whole entry, which is the default path.
    internal string? Name { get; }

    // The one-based element of the top-level field; 0 without one.
    internal int Index { get; }

    // The steps after the first; null without one.
    internal GesChangePathStep[]? Rest => _rest;

    internal bool IsEntry => Name is null;

    // Whether the path goes on below a top-level field or its element.
    internal bool IsNested => _rest is not null;

    // The position of the last step.
    internal int LastStep => _rest?.Length ?? 0;

    // The number of steps with an index.
    internal int Indexes
    {
        get
        {
            var indexes = Index > 0 ? 1 : 0;
            if (_rest is not null)
                foreach (var step in _rest)
                    if (step.Index > 0) indexes++;
            return indexes;
        }
    }

    internal bool EndsInElement => (_rest is null ? Index : _rest[^1].Index) > 0;

    // The position of the step the base is taken of (specs/HostRuntime.md#change-bases): the first with an index, else the last.
    internal int BaseStep
    {
        get
        {
            if (_rest is null || Index > 0) return 0;
            for (var step = 0; step < _rest.Length; step++)
                if (_rest[step].Index > 0) return step + 1;
            return _rest.Length;
        }
    }

    // Whether the path goes on below a List element, whose base then covers the whole element.
    internal bool IsBelowElement => _rest is not null && BaseStep < _rest.Length;

    // The path cut after its first index, whose value the base covers (specs/HostRuntime.md#change-bases).
    internal GesChangePath BasePath => IsBelowElement ? new GesChangePath(Name, Index, BaseStep == 0 ? null : _rest![..BaseStep]) : this;

    // Whether both are the same path.
    internal bool IsSame(in GesChangePath other)
    {
        if (Index != other.Index || LastStep != other.LastStep || !string.Equals(Name, other.Name, StringComparison.Ordinal)) return false;
        for (var step = 0; step < LastStep; step++)
            if (_rest![step].Index != other._rest![step].Index || !string.Equals(_rest[step].Name, other._rest[step].Name, StringComparison.Ordinal)) return false;
        return true;
    }

    // Whether the place is at or above the base path of another one, so that replacing it replaces all that the other's base
    // covers. A place without an index on its last step holds every element of its List.
    internal bool Covers(in GesChangePath other)
    {
        if (IsEntry) return true;
        if (other.IsEntry || LastStep > other.BaseStep) return false;
        for (var step = 0; step <= LastStep; step++)
        {
            var (name, index) = Step(step);
            var (otherName, otherIndex) = other.Step(step);
            if (!string.Equals(name, otherName, StringComparison.Ordinal) || (index != otherIndex && (index > 0 || step < LastStep))) return false;
        }

        return true;
    }

    // The leading parts, names and indices counted alone, that the path shares with a place in the state.
    internal int SharedParts(IReadOnlyList<GesChangePathStep> place)
    {
        var parts = 0;
        for (var step = 0; !IsEntry && step <= LastStep && step < place.Count; step++)
        {
            var (name, index) = Step(step);
            if (!string.Equals(name, place[step].Name, StringComparison.Ordinal)) break;
            parts++;
            if (index != place[step].Index) break;
            if (index > 0) parts++;
        }

        return parts;
    }

    // The path of a template with its indexes, in the order of the path. Without one below the first name the steps are shared.
    internal GesChangePath With(ReadOnlySpan<int> indexes)
    {
        var first = Index > 0 ? 1 : 0;
        var rest = _rest;
        if (indexes.Length > first)
        {
            rest = (GesChangePathStep[])_rest!.Clone();
            for (var step = 0; step < rest.Length; step++)
                if (rest[step].Index > 0) rest[step] = rest[step] with { Index = indexes[first++] };
        }

        return new GesChangePath(Name, Index > 0 ? indexes[0] : 0, rest);
    }

    internal GesChangePathStep Step(int position) => position == 0 ? new GesChangePathStep(Name!, Index) : _rest![position - 1];

    // Reads the one spelling of a path; null for any other text. Stops at the first part too many, whatever the text's length.
    internal static GesChangePath? Parse(string text) => Parse(text, false, out _);

    // Reads the path of a verb in a Program (specs/Bytecode.md#transactions), which spells each index `[]`; the returned path
    // holds 1 at its place. Null for any other text.
    internal static GesChangePath? ParseTemplate(string text, out int indexes) => Parse(text, true, out indexes);

    private static GesChangePath? Parse(string text, bool template, out int indexes)
    {
        indexes = 0;
        string? first = null;
        var firstIndex = 0;
        List<GesChangePathStep>? rest = null;
        var parts = 0;
        for (var at = 0; ; at++)
        {
            var start = at;
            while (at < text.Length && text[at] is not ('.' or '[')) at++;
            if (++parts > MaxParts || !GesText.IsFieldName(text.AsSpan(start, at - start))) return null;
            var name = text.Substring(start, at - start);
            long index = 0;
            if (at < text.Length && text[at] == '[')
            {
                var digits = ++at;
                if (template) (index, indexes) = (1, indexes + 1);
                else while (at < text.Length && text[at] is >= '0' and <= '9' && index <= int.MaxValue) index = index * 10 + (text[at++] - '0');
                if (++parts > MaxParts || index is 0 or > int.MaxValue || (!template && text[digits] == '0') || at == text.Length || text[at++] != ']') return null;
            }

            if (first is null) (first, firstIndex) = (name, (int)index);
            else (rest ??= []).Add(new GesChangePathStep(name, (int)index));
            if (at == text.Length) return new GesChangePath(first, firstIndex, rest?.ToArray());
            if (text[at] != '.') return null;
        }
    }

    // The path's text; null for the whole entry.
    internal string? Text
    {
        get
        {
            if (Name is null || (_rest is null && Index == 0)) return Name;
            var builder = new StringBuilder();
            Append(builder, Step(0));
            for (var step = 1; step <= (_rest?.Length ?? 0); step++) Append(builder.Append('.'), Step(step));
            return builder.ToString();
        }
    }

    private static void Append(StringBuilder builder, GesChangePathStep step)
    {
        builder.Append(step.Name);
        if (step.Index > 0) builder.Append('[').Append(step.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
    }
}
