// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

// What a token of a schema or document is. A name with a sign, such as `:Unit`, is one token.
internal enum GesEditTokenKind : byte
{
    Symbol,
    LowerWord,
    UpperWord,
    Type,
    Selector,
    Handle,
    Constant,
    Tag,
    Number,
    Text
}

internal readonly record struct GesEditToken(GesEditTokenKind Kind, int Start, int End);

// The tokens of a schema or document without white space and comments. Both have a grammar without statements, so that completion in a
// broken text needs no more than its tokens and brackets.
internal static class GesEditTokens
{
    // A quoted text of a document may hold line breaks, one of a schema ends with its line.
    internal static List<GesEditToken> Of(string text, bool isDocument = false)
    {
        var tokens = new List<GesEditToken>();
        for (var index = 0; index < text.Length;)
        {
            if (IsComment(text, index))
            {
                index = LineEnd(text, index);
                continue;
            }

            var end = GesSchemaPlaces.TokenEnd(text, index);
            if (end <= index)
            {
                index++;
                continue;
            }

            var c = text[index];
            if (isDocument && c is '"' or '\'')
            {
                var literal = index;
                if (GesTextLiteralReader.Read(text, ref literal) is not null) end = literal;
            }

            // The colon behind a key belongs to the key: `kind:true` has no selector.
            if (c == ':' && end > index + 1 && !GesText.IsAsciiUpper(text[index + 1]) && tokens.Count > 0 && tokens[^1].End == index && tokens[^1].Kind is GesEditTokenKind.LowerWord or GesEditTokenKind.Text)
                end = index + 1;
            // `_ name` is an argument without a label.
            if (c == '_' && end > index + 1)
            {
                tokens.Add(new GesEditToken(GesEditTokenKind.Symbol, index, index + 1));
                index++;
                continue;
            }

            tokens.Add(new GesEditToken(KindOf(text, index, end), index, end));
            index = end;
        }

        return tokens;
    }

    internal static bool IsComment(string text, int index) => text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/';

    internal static int LineEnd(string text, int index)
    {
        while (index < text.Length && !GesText.IsLineBreak(text[index])) index++;
        return index;
    }

    internal static int LineStart(string text, int index)
    {
        while (index > 0 && !GesText.IsLineBreak(text[index - 1])) index--;
        return index;
    }

    // The index of the first token that ends behind the offset.
    internal static int At(List<GesEditToken> tokens, int offset)
    {
        var (low, high) = (0, tokens.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (tokens[middle].End <= offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    // Whether a place stands in a comment: behind its `//` on the same line, which no token before it covers.
    internal static bool IsInComment(string text, List<GesEditToken> tokens, int offset)
    {
        var index = At(tokens, LineStart(text, offset));
        var start = LineStart(text, offset);
        for (; index < tokens.Count && tokens[index].Start < offset; index++)
        {
            if (Has(text, start, tokens[index].Start)) return true;
            start = Math.Max(start, tokens[index].End);
        }

        return Has(text, start, offset);

        static bool Has(string text, int from, int to)
        {
            for (; from + 1 < to; from++)
                if (IsComment(text, from)) return true;
            return false;
        }
    }

    private static GesEditTokenKind KindOf(string text, int start, int end)
    {
        var c = text[start];
        var next = start + 1 < end ? text[start + 1] : '\0';
        return c switch
        {
            '"' or '\'' => GesEditTokenKind.Text,
            ':' when GesText.IsAsciiUpper(next) => GesEditTokenKind.Type,
            ':' when GesText.IsAsciiLower(next) => GesEditTokenKind.Selector,
            '@' when next != '\0' => GesEditTokenKind.Handle,
            '$' when next != '\0' => GesEditTokenKind.Constant,
            '#' when next != '\0' => GesEditTokenKind.Tag,
            _ when GesText.IsAsciiUpper(c) => GesEditTokenKind.UpperWord,
            _ when GesText.IsAsciiLower(c) => GesEditTokenKind.LowerWord,
            _ when GesText.IsAsciiDigit(c) || c == '-' && end > start + 1 && next != '>' => GesEditTokenKind.Number,
            _ => GesEditTokenKind.Symbol
        };
    }

    // The comment lines directly above a declaration, without their slashes, or null. Where others stand before it on its line, it is theirs.
    internal static string? CommentAbove(string text, int offset)
    {
        var lines = new List<string>();
        var start = LineStart(text, offset);
        for (var index = start; index < offset; index++)
            if (!GesText.IsInlineWhitespace(text[index])) return null;
        while (start > 0)
        {
            var end = start - 1;
            if (end > 0 && text[end] == '\n' && text[end - 1] == '\r') end--;
            start = LineStart(text, end);
            var first = start;
            while (first < end && GesText.IsInlineWhitespace(text[first])) first++;
            if (first + 1 >= end || !IsComment(text, first)) break;
            first += 2;
            while (first < end && text[first] == '/') first++;
            if (first < end && text[first] == ' ') first++;
            lines.Add(text.Substring(first, end - first).TrimEnd());
        }

        if (lines.Count == 0) return null;
        lines.Reverse();
        return string.Join("\n", lines);
    }

    // A part of a text from the start of its line on, with its indentation taken away, at most 30 lines of it.
    internal static string Slice(string text, int start, int end)
    {
        const int maximum = 30;
        var line = LineStart(text, start);
        var indentation = 0;
        while (line + indentation < start && GesText.IsInlineWhitespace(text[line + indentation])) indentation++;
        var lines = text.Substring(start, end - start).Replace("\r\n", "\n").Split('\n');
        for (var index = 1; index < lines.Length; index++)
        {
            var skip = 0;
            while (skip < indentation && skip < lines[index].Length && GesText.IsInlineWhitespace(lines[index][skip])) skip++;
            lines[index] = lines[index].Substring(skip).TrimEnd();
        }

        if (lines.Length <= maximum) return string.Join("\n", lines);
        return string.Join("\n", lines, 0, maximum - 1) + "\n// ...";
    }
}
