// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// What <see cref="GesScriptValidator.Validate"/> or <c>GesProgramBuilder.Validate</c> found in the sources. It is immutable and keeps what
/// <c>GesProgramBuilder.Compile</c> needs to compile those of its builder without checking them again.
/// </summary>
public sealed class GesScriptValidation
{
    internal GesScriptValidation(GesScriptValidator validator, GesDiagnostic[] diagnostics, GesImports imports, (string Name, string Text)[] sources, GesSyntaxTreeModule? module)
    {
        Validator = validator;
        Diagnostics = GesReadOnlyArray<GesDiagnostic>.FromOwnedArray(diagnostics);
        Imports = imports;
        Sources = sources;
        Module = module;
    }

    /// <summary>
    /// Every error and warning: those of the open list and the standard imports first, then source by source in the order in which they were added, each
    /// by position (specs/Diagnostics.md#order-of-the-findings).
    /// </summary>
    public IReadOnlyList<GesDiagnostic> Diagnostics { get; }

    /// <summary>Whether an error keeps the sources from compiling; warnings do not.</summary>
    public bool HasErrors => Module is null;

    /// <summary>
    /// What the imports brought, the standard ones and those of all sources together. With errors it holds what the valid imports bring, which an
    /// editor can offer while a source is unfinished.
    /// </summary>
    public GesImports Imports { get; }

    internal GesScriptValidator Validator { get; }

    // The sources as they were added, in their order, whose places are the SourceIds of the findings.
    internal (string Name, string Text)[] Sources { get; }

    // The model of valid sources, null with an error.
    internal GesSyntaxTreeModule? Module { get; }

    // What was read, null unless the validator keeps it.
    internal GesScriptAnalysis? Analysis { get; init; }
}
