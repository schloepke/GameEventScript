// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using DeclarationKind = GameEventScript.Syntax.GesSchemaDeclarationKind;

namespace GameEventScript.Editing;

// What may stand at a place of a schema: types where a type is written, and the tags of a default. The declaration around the place is
// broken while it is written, so that only the tokens before the place count.
internal static class GesSchemaCompletion
{
    private static readonly string[] BuiltIn =
    [
        "Boolean", "Box", "Bytes", "Date", "DateTime", "Disc", "Duration", "Failure", "Flags", "Handler", "HandlerSet", "Instant", "List", "Map", "Nothing", "Number", "Percentage", "Point", "Poly", "Quantity", "Record",
        "Self", "Tag", "Text", "Time", "Type", "Vector", "YearMonth", "YearWeek"
    ];

    internal static GesCompletionList At(GesSchemaIndex index, GesSchemaText source, int offset)
    {
        var text = source.Text;
        var tokens = source.Tokens;
        var at = GesEditTokens.At(tokens, offset);
        if (GesEditTokens.IsInComment(text, tokens, offset) || at < tokens.Count && tokens[at].Start < offset && tokens[at].Kind == GesEditTokenKind.Text) return GesCompletionList.Empty(offset);
        var (start, end) = (offset, offset);
        while (start > 0 && IsNameUnit(text[start - 1])) start--;
        while (end < text.Length && IsNameUnit(text[end])) end++;
        var sign = start > 0 && text[start - 1] is '@' or '#' or '$' ? text[start - 1] : '\0';
        // `name:` with the type directly behind it has no sign; the colon of a type stands behind something else.
        if (start > 0 && text[start - 1] == ':' && (start < 2 || !IsNameUnit(text[start - 2]))) sign = ':';
        if (sign != '\0') start--;
        var before = GesEditTokens.At(tokens, start);
        while (before >= tokens.Count || before >= 0 && tokens[before].End > start) before--;
        if (before < 0) return GesCompletionList.Empty(offset);

        var items = new List<GesCompletion>();
        var previous = text.Substring(tokens[before].Start, tokens[before].End - tokens[before].Start);
        if (sign is '#' or '\0' && previous is "default" or "=") Tags();
        else if (sign == '$')
        {
            // A size is a number of its own.
            if (previous is "max" or "depth" or "exactly") return GesCompletionList.Empty(offset);
            foreach (var name in index.Constants(source)) items.Add(new GesCompletion("$" + name, GesCompletionKind.Constant, "$" + name, 0));
        }
        else if (sign == '\0' && previous is "(" or "," && Listed() is { } listed)
        {
            // The messages that a set does not list yet.
            foreach (var (name, declared) in index.Messages)
                if (declared.Syntax.Kind == DeclarationKind.Message && !GesSchemaText.IsShipped(declared.Source) && !listed.Contains(name)) items.Add(new GesCompletion(name, GesCompletionKind.Message, name, 0) { Detail = Module(declared.Source) });
        }
        else if (previous is "by" or "attached" && sign is '\0' or '@' || previous == "to" && sign == '@')
        {
            // A type with a root is none itself.
            if (previous != "by" || IsWord(before - 1, "keyed"))
                foreach (var (name, declared) in index.Handles)
                    if (!GesSchemaText.IsShipped(declared.Source) && declared.Syntax.Root.Length == 0 && name != source.DeclarationAt(start)?.Name) items.Add(new GesCompletion("@" + name, GesCompletionKind.Handle, "@" + name, 0) { Detail = Module(declared.Source) });
        }
        else if (IsTypePlace(previous, sign))
        {
            // Only `with` takes the fields of an abstract schema.
            var isWith = previous == "with";
            if (sign is '\0' or ':')
            {
                foreach (var (name, declared) in index.Types)
                    if (!GesSchemaText.IsShipped(declared.Source) && (isWith ? declared.Syntax.Kind == DeclarationKind.Schema : declared.Syntax.Kind is not (DeclarationKind.External or DeclarationKind.Network) && !declared.Syntax.Abstract) && name != source.DeclarationAt(start)?.Name) items.Add(new GesCompletion(":" + name, GesCompletionKind.Type, ":" + name, 0) { Detail = Module(declared.Source) });
                foreach (var name in isWith ? [] : BuiltIn)
                {
                    // A failure is an alternative behind others, and only what a schema holds can be the schema itself.
                    if (name == "Failure" && previous != "|" || name == "Self" && previous != "(" || name == "Record" && source.DeclarationAt(start)?.Kind is not (DeclarationKind.Extension or DeclarationKind.External)) continue;
                    var insert = ":" + name + (name is "Flags" or "Quantity" ? "(" : "");
                    items.Add(new GesCompletion(":" + name, GesCompletionKind.Type, insert, 1));
                }
            }

            if (!isWith && sign != ':')
                foreach (var (name, declared) in index.Handles)
                    if (!GesSchemaText.IsShipped(declared.Source)) items.Add(new GesCompletion("@" + name, GesCompletionKind.Handle, "@" + name, 0) { Detail = Module(declared.Source) });
        }

        return GesCompletionList.Of(start, end, items);

        bool IsWord(int token, string word) => token >= 0 && string.CompareOrdinal(text, tokens[token].Start, word, 0, tokens[token].End - tokens[token].Start) == 0 && tokens[token].End - tokens[token].Start == word.Length;

        // The messages of `messages Name as (...)` around the place, without the one at it; null elsewhere.
        HashSet<string>? Listed()
        {
            var open = before;
            while (open >= 0 && (IsWord(open, ",") || tokens[open].Kind == GesEditTokenKind.UpperWord)) open--;
            if (!IsWord(open, "(") || !IsWord(open - 1, "as") || source.DeclarationAt(start) is not { } declaration || !IsWord(GesEditTokens.At(tokens, declaration.Offset), "messages")) return null;
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var token = open + 1; token < tokens.Count && (IsWord(token, ",") || tokens[token].Kind == GesEditTokenKind.UpperWord); token++)
                if (tokens[token].Start != start) names.Add(text.Substring(tokens[token].Start, tokens[token].End - tokens[token].Start));
            return names;
        }

        // The tags that the type of a field has, which stands between its colon and the place.
        void Tags()
        {
            var first = before;
            while (first >= 0 && !(tokens[first].Kind == GesEditTokenKind.Symbol && text[tokens[first].Start] == ':')) first--;
            for (var token = first + 1; first >= 0 && token < before; token++)
            {
                var word = text.Substring(tokens[token].Start, tokens[token].End - tokens[token].Start);
                if (tokens[token].Kind == GesEditTokenKind.Tag) Add(word.Substring(1), null);
                else if (tokens[token].Kind == GesEditTokenKind.Type)
                    foreach (var shape in index.ShapesOf([new GesSchemaTypeSyntax { Kind = Api.GesSchemaTypeKind.Reference, Name = word.Substring(1) }], source))
                        foreach (var tag in shape.Tags ?? []) Add(tag.Name, word);
            }
        }

        void Add(string tag, string? owner)
        {
            if (!items.Exists(item => item.Label == "#" + tag)) items.Add(new GesCompletion("#" + tag, GesCompletionKind.Tag, "#" + tag, 0) { Detail = owner });
        }
    }

    // A type follows a colon, and words and signs that only types stand behind.
    private static bool IsTypePlace(string previous, char sign) => previous is ":" or "|" or "->" or "→" or "of" or "with" || sign is ':' or '@' && previous is "(" or "," or "as" or "owns" or "subscribes" or "for" or "{";

    private static string? Module(GesSchemaText source) => source.Syntax.Module.Length == 0 ? null : source.Syntax.Module;

    private static bool IsNameUnit(char c) => GesText.IsAsciiLower(c) || GesText.IsAsciiUpper(c) || GesText.IsAsciiDigit(c) || c == '_';
}
