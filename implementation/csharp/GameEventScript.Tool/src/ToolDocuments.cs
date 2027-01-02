// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// Reads GES documents for the document commands and :show, with the Syntax module's explanation of an error.
internal static class ToolDocuments
{
    internal readonly record struct Error(int Line, int Column, string Code, string Message);

    // Reports each finding as `path(line,column): error code: message`, or without a place for the document as a whole.
    internal static void Report(string path, IEnumerable<GesDiagnostic> diagnostics)
    {
        foreach (var error in diagnostics)
        {
            var place = error.SourceLocation is { Line: { } line, Column: { } column } location ? $"{(location.SourceName.Length == 0 ? path : location.SourceName)}({line},{column})" : path;
            Console.Error.WriteLine($"{place}: error {error.Code}: {error.Message}");
        }
    }

    // The document printed in the recommended layout in the entry order of its text, or null with the error of reading it.
    internal static string? FormatText(string text, out Error? error)
    {
        error = null;
        try
        {
            return GesDocument.Format(text, new GesDocumentFormat(), GesDocumentLimits.Stores);
        }
        catch (GesDocumentException exception)
        {
            var message = GesDocumentDiagnostic.Explain(exception.Code, exception.LimitName, exception.Limit ?? 0);
            error = new Error(exception.Line, exception.Column, exception.Code, message);
            return null;
        }
    }

    internal static string Format(string path, Error error) => $"{path}({error.Line},{error.Column}): error {error.Code}: {error.Message}";
}
