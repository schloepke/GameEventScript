// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

internal enum GesSourceKind : byte
{
    Script,
    Schema,
    Document
}

// An error for which a source is not formatted, at a UTF-16 range of its text.
internal sealed record GesFormatError(string Code, string Message, int Start, int End);

// A formatted source, or the errors for which it was left as it is.
internal sealed record GesFormatResult(string? Text, IReadOnlyList<GesFormatError> Errors);

// The one formatter of scripts, schemas and documents (specs/Layout.md). It changes only white space and line breaks, which it checks itself
// before it returns a text.
internal static class GesSourceFormatter
{
    internal const string ChangedSource = "format.changedSource";

    internal static GesFormatResult Format(string text, GesSourceKind kind, GesLayoutOptions? options = null)
    {
        options ??= GesLayoutOptions.Of(kind);
        var source = GesLayoutSource.Read(text, kind);
        if (source.Errors.Count > 0) return new GesFormatResult(null, source.Errors);
        var before = source.Tokens.ToArray();
        // The decisions to break a long line that the language does not allow at their place.
        var refused = new HashSet<int>();
        while (true)
        {
            source.Tokens.Clear();
            source.Tokens.AddRange(before);
            var layout = new GesLayout(text, source.Tokens, options, refused);
            var formatted = layout.Write();
            if (formatted == text) return new GesFormatResult(text, []);
            var result = GesLayoutSource.Read(formatted, kind);
            var changed = ChangedAt(source, before, result);
            if (changed < 0) return new GesFormatResult(formatted, []);
            if (layout.DecisionAt(result.Errors.Count > 0 ? layout.TokenAt(result.Errors[0].Start) : changed) is { } decision && refused.Add(decision)) continue;
            return new GesFormatResult(null, [new GesFormatError(ChangedSource,
                "The formatter would change the meaning of the source here, so the source stays as it is. This is a defect of the formatter.", before[changed].Start, before[changed].End)]);
        }
    }

    // Where the first comment of a source without errors stands.
    internal static int? FirstComment(string text, GesSourceKind kind)
    {
        foreach (var token in GesLayoutSource.Read(text, kind).Tokens)
            if (token.Kind == GesLayoutKind.Comment) return token.Start;
        return null;
    }

    // The first token that is another one in the formatted text, or starts another part in it; -1 without one.
    private static int ChangedAt(GesLayoutSource source, GesLayoutToken[] tokens, GesLayoutSource formatted)
    {
        for (var index = 0; index < tokens.Length; index++)
        {
            var token = tokens[index];
            if (index >= formatted.Tokens.Count) return index;
            var other = formatted.Tokens[index];
            if (token.Kind != other.Kind || (token.Flags & GesLayoutFlags.Head) != (other.Flags & GesLayoutFlags.Head) ||
                !source.Text.AsSpan(token.Start, token.End - token.Start).SequenceEqual(formatted.Text.AsSpan(other.Start, other.End - other.Start))) return index;
        }

        if (formatted.Errors.Count > 0 || formatted.Tokens.Count > tokens.Length) return 0;
        for (var index = 0; index < source.Shape.Count; index++)
            if (index >= formatted.Shape.Count || source.Shape[index] != formatted.Shape[index]) return Math.Min(source.Shape[index].Start, tokens.Length - 1);
        return formatted.Shape.Count > source.Shape.Count ? 0 : -1;
    }
}
