// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Compiler;

namespace GameEventScript.Api;

/// <summary>
/// What <see cref="GesProgramBuilder.Validate"/> found in the sources of a builder. It is immutable and keeps what
/// <see cref="GesProgramBuilder.Compile(GesScriptValidation, GesCompileOptions?)"/> needs to compile them without checking them again.
/// </summary>
public sealed class GesScriptValidation
{
    internal GesScriptValidation(GesProgramBuilder builder, GesDiagnostic[] diagnostics, GesImports imports, GesSyntaxTreeModule? module)
    {
        Builder = builder;
        Diagnostics = GesReadOnlyArray<GesDiagnostic>.FromOwnedArray(diagnostics);
        Imports = imports;
        Module = module;
    }

    /// <summary>
    /// Every error and warning: those of the open list and the standard imports first, then source by source in the order of the builder, each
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

    internal GesProgramBuilder Builder { get; }

    // The model of valid sources, null with an error.
    internal GesSyntaxTreeModule? Module { get; }
}
