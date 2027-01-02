// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// What <see cref="GesDocument.Validate(string)"/> or <see cref="GesSchemaDocuments.ValidateDocument(GesSchemaSet, string, GesSchemaParameters?)"/>
/// found in a GES document. It is immutable.
/// </summary>
public sealed class GesDocumentValidation
{
    // The findings of one document that are reported one by one; the one behind them tells how many more there are.
    internal const int MaximumDiagnostics = 100;

    internal const string MoreErrors = "document.moreErrors";

    internal static readonly GesDocumentValidation Valid = new([]);

    private GesDocumentValidation(IReadOnlyList<GesDiagnostic> diagnostics) => Diagnostics = diagnostics;

    /// <summary>
    /// Gets every finding, each an error, in the order of the text: reading errors in the phase <see cref="GesDiagnosticPhase.Document"/> and errors
    /// against a schema in the phase <see cref="GesDiagnosticPhase.Schema"/> (specs/Documents.md#all-errors). One without a place tells why no
    /// schema could be used. Behind 100 errors <c>document.moreErrors</c> tells how many more there are, at the first of them.
    /// </summary>
    public IReadOnlyList<GesDiagnostic> Diagnostics { get; }

    /// <summary>Gets whether the document has an error.</summary>
    public bool HasErrors => Diagnostics.Count > 0;

    internal static string More(int count) => count == 1 ? "There is 1 more error, here." : $"There are {count} more errors, the first of them here.";

    // The findings of a document in the order of its text.
    internal sealed class Collecting(GesDocumentLines lines)
    {
        private readonly List<(int Offset, GesDiagnosticPhase Phase, string Code, string Message, int End)> _found = [];

        internal void Add(IEnumerable<GesDocumentDiagnostic> errors)
        {
            foreach (var error in errors)
                _found.Add((error.Start, GesDiagnosticPhase.Document, error.Code, GesDocumentDiagnostic.Explain(error.Code, error.LimitName, error.LimitValue), error.End));
        }

        // An error of the document as a whole against a schema, such as a header that names none.
        internal void Add(GesSchemaException error) => _found.Add((-1, GesDiagnosticPhase.Schema, error.Code, error.Message, -1));

        internal void Add(GesSchemaDocumentCheck.Found[] errors)
        {
            for (var index = 0; index < errors.Length; index++)
            {
                var error = errors[index];
                // Two parts of one constructed value, whose paths the text does not tell. Those behind the reported ones have no path.
                if (index > 0 && error.Path.Length > 0 && errors[index - 1] is var last && last.Offset == error.Offset && last.Code == error.Code && last.Detail == error.Detail) continue;
                _found.Add((error.Offset, GesDiagnosticPhase.Schema, error.Code, error.Detail, GesDocumentLines.TokenEnd(lines.Text, error.Offset)));
            }
        }

        internal GesDocumentValidation Result()
        {
            var order = new int[_found.Count];
            for (var index = 0; index < order.Length; index++) order[index] = index;
            Array.Sort(order, (left, right) => _found[left].Offset != _found[right].Offset ? _found[left].Offset.CompareTo(_found[right].Offset) : left.CompareTo(right));
            var diagnostics = new List<GesDiagnostic>(Math.Min(order.Length, MaximumDiagnostics + 1));
            for (var index = 0; index < order.Length && index <= MaximumDiagnostics; index++)
            {
                var (offset, phase, code, message, end) = _found[order[index]];
                GesSourceLocation? location = null;
                if (offset >= 0)
                {
                    var (line, column) = lines.Location(offset);
                    var (endLine, endColumn) = lines.Location(Math.Max(offset, end));
                    location = new GesSourceLocation("", line, column, endLine, endColumn, ModuleName: "");
                    if (phase == GesDiagnosticPhase.Schema) message = GesSchemaDocumentCheck.Message(code, line, column, message);
                }

                diagnostics.Add(index < MaximumDiagnostics
                    ? new GesDiagnostic(phase, code, message, SourceLocation: location)
                    : new GesDiagnostic(GesDiagnosticPhase.Document, MoreErrors, More(order.Length - MaximumDiagnostics), SourceLocation: location));
            }

            return new GesDocumentValidation(diagnostics);
        }
    }
}
