// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

// A text with the name its places are given with. The offsets of everything inside this module count without a leading byte order mark,
// those that go in and out of it (`GesEditor`) with it.
internal abstract class GesEditText(string name, string text)
{
    private GesTextLines? _lines;

    internal string Name { get; } = name;

    // Without a byte order mark.
    internal string Text { get; } = GesDocumentLines.Start(text) == 0 ? text : text.Substring(1);

    internal int Shift { get; } = GesDocumentLines.Start(text);

    internal GesTextLines Lines => _lines ??= new GesTextLines(Text);
}

// A part of a text.
internal readonly record struct GesEditPlace(GesEditText Source, int Start, int End);

// A name at a place. Equal keys mean the same declaration; keys hold only within one index.
internal readonly record struct GesEditName(int Start, int End, string Key, bool IsDeclaration = false);

// What a name stands for: where it is declared, its declaration in source form and its type, if it has one that the source does not show.
internal sealed record GesEditSymbol(string Key, string Name, GesEditPlace? Place)
{
    // The declaration that a hover shows; its comment stands above it.
    internal GesEditPlace? Declaration { get; init; }

    // The source form where no declaration says it, such as the whole list of a message.
    internal string? Text { get; init; }

    internal string? Type { get; init; }

    // What it belongs to, such as `:Unit` of a field.
    internal string? Owner { get; init; }

    // Every place of a name that is declared several times, such as a module or the handlers of a message.
    internal IReadOnlyList<GesEditPlace>? Places { get; init; }
}

// What completion offers a name as.
internal enum GesCompletionKind : byte
{
    Keyword,
    Variable,
    Constant,
    Function,
    Predicate,
    Message,
    Label,
    Field,
    Type,
    Handle,
    Tag,
    Module,
    Extension,
    Set
}

// One name to insert. Rank orders the kinds of a list: what is expected comes first. Snippet has `${1:name}` places for the next values.
internal sealed record GesCompletion(string Label, GesCompletionKind Kind, string Insert, int Rank)
{
    internal string? Snippet { get; init; }

    internal string? Detail { get; init; }
}

// What may stand at a place, and the part of the text it replaces.
internal sealed record GesCompletionList(int Start, int End, IReadOnlyList<GesCompletion> Items)
{
    internal static GesCompletionList Empty(int place) => new(place, place, []);

    // What is expected first, and names of one rank by their letters without the sign.
    internal static GesCompletionList Of(int start, int end, List<GesCompletion> items)
    {
        items.Sort((left, right) =>
        {
            if (left.Rank != right.Rank) return left.Rank.CompareTo(right.Rank);
            var order = string.CompareOrdinal(Plain(left.Label), Plain(right.Label));
            return order != 0 ? order : string.CompareOrdinal(left.Label, right.Label);
        });
        // A name that an error declares twice is offered once.
        var labels = new HashSet<string>(StringComparer.Ordinal);
        items.RemoveAll(item => !labels.Add(item.Label));
        return new GesCompletionList(start, end, items);

        static string Plain(string label) => label.TrimStart(':', '@', '#', '$').ToLowerInvariant();
    }
}

internal sealed record GesHover(int Start, int End, string Text, string? Type, string? Owner, string? Comment)
{
    // `ges`, `gess` or `gesd`: what the text is written in.
    internal string Language { get; init; } = "ges";
}
