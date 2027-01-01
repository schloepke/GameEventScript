// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Api;

/// <summary>
/// A schema source or a binding that breaks a rule. Callers branch on <see cref="Code"/>, a stable <c>schema.*</c> code;
/// the message is informative text. Of sources with several errors, <see cref="Diagnostics"/> has all and the other members describe the first.
/// </summary>
public sealed class GesSchemaException : Exception
{
    internal GesSchemaException(string code, string sourceName, int line, int column, string message, GesSourceLocation? other = null, (int Line, int Column)? end = null) : base(message)
    {
        Code = code;
        SourceName = sourceName;
        Line = line;
        Column = column;
        Other = other;
        var place = line > 0 ? new GesSourceLocation(sourceName, line, column, end?.Line, end?.Column, ModuleName: "")
            : sourceName.Length > 0 ? new GesSourceLocation(sourceName, ModuleName: "") : null;
        Diagnostics = GesReadOnlyArray<GesDiagnostic>.FromOwnedArray([new GesDiagnostic(GesDiagnosticPhase.Schema, code, message, SourceLocation: place) { Other = other }]);
    }

    private GesSchemaException() : base("")
    {
        Code = SourceName = "";
        Diagnostics = [];
    }

    // Ends a part that needs a broken one, which is the error; it is never given out.
    internal static GesSchemaException Hidden() => new();

    internal bool IsHidden => Code.Length == 0;

    // The position of the source in its set, which orders the errors of a set that loads.
    internal int SourceIndex { get; init; }

    // For each of Diagnostics the position of its source, when the sources of a set have errors.
    internal int[] DiagnosticSources { get; init; } = [];

    // The errors of sources, at least one, in their order.
    internal GesSchemaException(GesDiagnostic[] diagnostics) : base(diagnostics[0].Message)
    {
        var first = diagnostics[0];
        Code = first.Code;
        SourceName = first.SourceLocation!.SourceName;
        Line = first.SourceLocation.Line ?? 0;
        Column = first.SourceLocation.Column ?? 0;
        Other = first.Other;
        Diagnostics = GesReadOnlyArray<GesDiagnostic>.FromOwnedArray(diagnostics);
    }

    /// <summary>Gets the stable <c>schema.*</c> code.</summary>
    public string Code { get; }

    /// <summary>Gets the name of the source the error is in.</summary>
    public string SourceName { get; }

    /// <summary>Gets the one-based line, or 0 when the error has no position.</summary>
    public int Line { get; }

    /// <summary>Gets the one-based Unicode-scalar column, or 0 when the error has no position.</summary>
    public int Column { get; }

    /// <summary>
    /// Gets the other declaration a conflict involves, such as the first of two shared constants of one name, or
    /// <see langword="null"/>; its <see cref="GesSourceLocation.ModuleName"/> is empty.
    /// </summary>
    public GesSourceLocation? Other { get; }

    /// <summary>
    /// Gets every error, each in the phase <see cref="GesDiagnosticPhase.Schema"/>: source by source in the order given, each by place, then code.
    /// A binding or a document check reports one.
    /// </summary>
    public IReadOnlyList<GesDiagnostic> Diagnostics { get; }
}
