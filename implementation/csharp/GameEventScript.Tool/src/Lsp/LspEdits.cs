// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Editing;
using GameEventScript.Tool.Build;

namespace GameEventScript.Tool;

// A change that the editor makes: the text that stands in place of a UTF-16 range.
internal readonly record struct LspEdit(int Start, int End, string Text);

// What the server asks the editor to change: the layout of a document and the header of a file (specs/LanguageServer.md#edits).
internal sealed partial class LspWorkspace
{
    // The changes that format a document, or null for a text with errors, which stays as it is. Lines keep the line end of the text.
    internal static List<LspEdit>? Format(LspDocument document)
    {
        var kind = document.Language switch { "gess" => GesSourceKind.Schema, "gesd" => GesSourceKind.Document, _ => GesSourceKind.Script };
        var text = document.Text;
        if (!LspFiles.IsUnicode(text)) return null;
        var options = document.Path is null ? GesLayoutOptions.Of(kind) : EditorConfig.Of(document.Path, kind);
        return GesSourceFormatter.Format(text, kind, options with { LineEnd = LineEnd(text) }).Text is { } formatted ? Differences(text, formatted) : null;
    }

    // The changes of a formatted document that touch the lines of a range. Each stands between two words, so that any choice of them
    // keeps every word and comment.
    internal static List<LspEdit>? Format(LspDocument document, int start, int end)
    {
        if (Format(document) is not { } edits) return null;
        var lines = document.Lines;
        var (first, last) = (lines.Place(start).Line, lines.Place(end));
        // Whole lines are selected up to the start of the next one.
        var lastLine = last.Character == 0 && last.Line > first ? last.Line - 1 : last.Line;
        var (from, to) = (lines.Offset(first, 0), lines.Offset(lastLine, int.MaxValue));
        return edits.FindAll(edit => edit.Start <= to && edit.End >= from);
    }

    // Compares two texts that differ in white space only.
    private static List<LspEdit> Differences(string before, string after)
    {
        var edits = new List<LspEdit>();
        var (left, right) = (0, 0);
        while (left < before.Length || right < after.Length)
        {
            var (leftEnd, rightEnd) = (left, right);
            while (leftEnd < before.Length && char.IsWhiteSpace(before[leftEnd])) leftEnd++;
            while (rightEnd < after.Length && char.IsWhiteSpace(after[rightEnd])) rightEnd++;
            var old = before.AsSpan(left, leftEnd - left);
            var fresh = after.AsSpan(right, rightEnd - right);
            if (!old.SequenceEqual(fresh))
            {
                var same = old.CommonPrefixLength(fresh);
                // A line break of two signs is never cut apart.
                if (same > 0 && old[same - 1] == '\r') same--;
                var (oldEnd, freshEnd) = (old.Length, fresh.Length);
                while (oldEnd > same && freshEnd > same && old[oldEnd - 1] == fresh[freshEnd - 1]) (oldEnd, freshEnd) = (oldEnd - 1, freshEnd - 1);
                if (oldEnd < old.Length && old[oldEnd] == '\n' && (oldEnd > 0 && old[oldEnd - 1] == '\r' || freshEnd > 0 && fresh[freshEnd - 1] == '\r')) (oldEnd, freshEnd) = (oldEnd + 1, freshEnd + 1);
                edits.Add(new LspEdit(left + same, left + oldEnd, fresh[same..freshEnd].ToString()));
            }
            (left, right) = (leftEnd, rightEnd);
            if (left >= before.Length && right >= after.Length) break;
            if (left >= before.Length || right >= after.Length || before[left] != after[right]) return [new LspEdit(0, before.Length, after)];
            (left, right) = (left + 1, right + 1);
        }
        return edits;
    }

    private static string LineEnd(string text)
    {
        var end = text.AsSpan().IndexOfAny('\r', '\n');
        return end < 0 || text[end] == '\n' ? "\n" : end + 1 < text.Length && text[end + 1] == '\n' ? "\r\n" : "\r";
    }

    // The header lines of a file that `headers` steps ask for, as comments to put at its start, or null. For a new file (`isNew`)
    // steps with `tracked` count as well, because git will track it, and the file has to be empty.
    internal string? Header(string path, string text, bool isNew)
    {
        if (isNew && text.Length > 0) return null;
        var (lineEnd, header) = (LineEnd(text), "");
        foreach (var project in Headers(path, Find(path, static _ => { })))
            foreach (var step in project.HeaderSteps(path, withTracked: isNew))
            {
                // What does not give the step its header is not offered, such as a second header above a wrong one.
                if (!LspProject.LacksHeader(step, header + text)) continue;
                var more = string.Concat(step.Lines.Select(line => (line.Value.TrimStart().StartsWith("//", StringComparison.Ordinal) ? "" : "// ") + line.Value.TrimEnd() + lineEnd));
                if (!LspProject.LacksHeader(step, header + more + text)) header += more;
            }
        if (header.Length == 0) return null;
        // An empty line keeps the header apart from a comment that explains the first declaration.
        return text.Length == 0 || text[0] is '\r' or '\n' ? header : header + lineEnd;
    }
}
