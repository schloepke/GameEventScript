// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Syntax;

namespace GameEventScript.Tool;

// Reads GES documents for the document commands and :show, with the Syntax module's explanation of an error.
internal static class ToolDocuments
{
    // The findings of a document, whose own places have no source name.
    internal static IEnumerable<ToolFinding> Findings(string path, IEnumerable<GesDiagnostic> diagnostics)
        => diagnostics.Select(error => ToolFinding.Of(error, error.SourceLocation is { Line: not null, Column: not null, SourceName.Length: > 0 } location ? location.SourceName : path));
}
