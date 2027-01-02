// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// `:show <file>` displays a GES source, GESA or GES document file and marks its errors below the text, without loading it;
// a document whose header names a built-in schema is checked against it. It takes documents as large as a store file may be, whatever
// they are, since nothing here tells a state document from another one.
internal static class RunShow
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly record struct Mark(int Line, int Column, int Length, string Code, string Message);

    internal static void Write(string path, bool color)
    {
        var text = StrictUtf8.GetString(File.ReadAllBytes(path));
        var language = path.EndsWith(".gesd", StringComparison.OrdinalIgnoreCase) ? GesSyntaxLanguage.Gesd
            : path.EndsWith(".gess", StringComparison.OrdinalIgnoreCase) ? GesSyntaxLanguage.Gess
            : path.EndsWith(".gesa", StringComparison.OrdinalIgnoreCase) ? GesSyntaxLanguage.Gesa : GesSyntaxLanguage.Ges;
        var highlighter = RunHighlighting.Whole(language);
        var result = highlighter.Highlight(text);
        // Columns do not count a leading byte order mark.
        var lines = (text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text).Split(["\r\n", "\r", "\n"], StringSplitOptions.None);
        var marks = new List<Mark>();
        foreach (var diagnostic in result.Diagnostics)
        {
            var (line, column) = Location(text, diagnostic.Start);
            marks.Add(new Mark(line, column, Math.Max(1, ScalarCount(text, diagnostic.Start, diagnostic.Length)), diagnostic.Code, diagnostic.Message));
        }
        // A document read without error can still fail to construct an explicit form, or break the built-in schema that its
        // header names (specs/Build.md#built-in-schemas). A store file is no document that could be read alone.
        if (language == GesSyntaxLanguage.Gesd && !ToolStores.IsStore(text, out _))
        {
            var schema = ToolDocumentSchemas.Header(text);
            var set = schema.Kind == GesDocumentSchemaSyntax.Type ? ToolBuiltinSchemas.Find(schema.Name)?.Set : null;
            // Without its schema nobody knows the bare names of a document that names one, so they count only without another error.
            if (set is not null || schema.Kind == GesDocumentSchemaSyntax.None || marks.Count == 0)
            {
                marks.Clear();
                foreach (var error in (set?.ValidateDocument(text, null, GesDocumentLimits.Stores) ?? GesDocument.Validate(text, GesDocumentLimits.Stores)).Diagnostics)
                {
                    var place = error.SourceLocation;
                    var (line, column) = (place?.Line ?? 1, place?.Column ?? 1);
                    marks.Add(new Mark(line, column, place is not null && place.EndLine == line ? Math.Max(1, place.EndColumn!.Value - column) : 1, error.Code, error.Message));
                }
            }
        }

        Console.Error.WriteLine();
        var header = "// File: " + ToolText.Quote(path);
        Console.Error.WriteLine(color ? RunHighlighting.Paint(header, 90) : header);
        var display = Console.IsErrorRedirected ? text : ToolTextDisplay.ExpandTabs(text);
        // An expanded display is highlighted again with the same highlighter, so tabs never change its colors.
        Console.Error.Write(!color ? display
            : GesAnsiRenderer.Render(display, ReferenceEquals(display, text) ? result.Spans : highlighter.Highlight(display).Spans));
        if (text.Length > 0 && !text.EndsWith('\n') && !text.EndsWith('\r')) Console.Error.WriteLine();
        foreach (var mark in marks)
        {
            var report = $"{path}({mark.Line},{mark.Column}): error {mark.Code}: {mark.Message}";
            // Write, not WriteLine, which would color the line of an error once more.
            Console.Error.Write((color ? RunHighlighting.Paint(report, 31) : report) + Environment.NewLine);
            var source = mark.Line <= lines.Length ? lines[mark.Line - 1] : "";
            Console.Error.WriteLine("  " + ToolTextDisplay.ExpandTabs(source));
            // A range that continues on later lines is marked to the end of its first line, in display columns.
            var start = DisplayColumn(source, mark.Column - 1);
            var caret = new string('^', Math.Max(1, DisplayColumn(source, mark.Column - 1 + mark.Length) - start));
            Console.Error.WriteLine("  " + new string(' ', start) + (color ? RunHighlighting.Paint(caret, 31) : caret));
        }
        Console.Error.WriteLine();
    }

    // The 1-based line and column of a UTF-16 offset, in Unicode scalars; CRLF is one line break and a leading byte order
    // mark is not counted, as in document errors.
    private static (int Line, int Column) Location(string text, int offset)
    {
        var line = 1;
        var column = 1;
        for (var index = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0; index < offset && index < text.Length; index++)
        {
            var c = text[index];
            if (c is '\r' or '\n')
            {
                if (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                line++;
                column = 1;
            }
            else if (!char.IsLowSurrogate(c)) column++;
        }
        return (line, column);
    }

    private static int ScalarCount(string text, int start, int length)
    {
        var count = 0;
        for (var index = start; index < start + length && index < text.Length; index++)
            if (!char.IsLowSurrogate(text[index]) && text[index] is not ('\r' or '\n')) count++;
        return count;
    }

    // The first `scalars` Unicode scalars of a line.
    // The display column after the first `scalars` scalars of a line.
    private static int DisplayColumn(string line, int scalars) => ToolTextDisplay.Columns(Prefix(line, scalars));

    private static string Prefix(string line, int scalars)
    {
        var index = 0;
        for (var count = 0; count < scalars && index < line.Length; count++)
            index += char.IsHighSurrogate(line[index]) && index + 1 < line.Length ? 2 : 1;
        return line.Substring(0, index);
    }
}
