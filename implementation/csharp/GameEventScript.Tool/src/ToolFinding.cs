// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// What a check found, apart from how it is shown: a command prints it as `path(line,column): error code: message`, the language
// server sends it to its editor. Lines and columns are 1-based and count Unicode scalars; a line of 0 is the file as a whole,
// and without a path the finding belongs to no file. `Other` is a second place with its own message.
internal sealed record ToolFinding(string? Path, string Code, string Message, int Line = 0, int Column = 0, int EndLine = 0, int EndColumn = 0, bool IsWarning = false)
{
    internal ToolFinding? Other { get; init; }

    // The earlier declaration that a declaration of a schema conflicts with, which the message names already.
    internal GesSourceLocation? Related { get; init; }

    // The file that a finding without a path concerns, where the check knows it.
    internal string? File { get; init; }

    internal static ToolFinding Of(GesDiagnostic diagnostic, string? path)
        => new(path, diagnostic.Code, diagnostic.Message, diagnostic.SourceLocation?.Line ?? 0, diagnostic.SourceLocation?.Column ?? 0,
            diagnostic.SourceLocation?.EndLine ?? 0, diagnostic.SourceLocation?.EndColumn ?? 0, diagnostic.Severity == GesDiagnosticSeverity.Warning)
        { Related = diagnostic.Other };

    // The finding of a build file or of build.local.gesd, up to the end of the word or text it stands at.
    internal static ToolFinding Of(BuildFile.Diagnostic diagnostic, string path, string text)
    {
        var (line, column) = GesDocumentSyntax.Location(text, diagnostic.Offset);
        var (endLine, endColumn) = GesDocumentSyntax.Location(text, GesDocumentLines.TokenEnd(text, diagnostic.Offset));
        return new ToolFinding(path, diagnostic.Code, diagnostic.Message, line, column, endLine, endColumn);
    }

    // A file that cannot be decoded.
    internal static ToolFinding Of(DecoderFallbackException exception, string path) => new(path, "cli.invalidEncoding", exception.Message);

    // A file that cannot be read, whose message names it.
    internal static ToolFinding Of(Exception exception, string? file) => new(null, "cli.io", exception.Message) { File = file };

    private string Place => Line > 0 ? $"{Path}({Line},{Column})" : Path ?? "";

    public override string ToString() => $"{(Path is null ? "" : Place + ": ")}{(IsWarning ? "warning" : "error")} {Code}: {Message}";

    internal static void Print(IEnumerable<ToolFinding> findings)
    {
        foreach (var finding in findings)
        {
            Console.Error.WriteLine(finding.ToString());
            if (finding.Other is { } other) Console.Error.WriteLine($"{other.Place}: note: {other.Message}");
        }
    }
}
