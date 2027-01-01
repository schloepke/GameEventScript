// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Api;

/// <summary>What <see cref="GesSchemaSet.Validate(GesSchemaSource[])"/> found in schema sources. It is immutable.</summary>
public sealed class GesSchemaValidation
{
    internal GesSchemaValidation(GesSchemaSet schemas)
    {
        Schemas = schemas;
        Sources = schemas.Sources;
        Diagnostics = [];
        DiagnosticSources = [];
    }

    internal GesSchemaValidation(GesSchemaException exception, IReadOnlyList<GesSchemaSource> sources)
    {
        Sources = sources;
        Diagnostics = exception.Diagnostics;
        DiagnosticSources = exception.DiagnosticSources;
    }

    // The sources as given, those of a set they extend first.
    internal IReadOnlyList<GesSchemaSource> Sources { get; }

    // For each of Diagnostics the position of its source in Sources.
    internal int[] DiagnosticSources { get; }

    /// <summary>
    /// Gets every finding, each an error in the phase <see cref="GesDiagnosticPhase.Schema"/>: source by source in the order given, each by place,
    /// then code (specs/Schemas.md#source-errors).
    /// </summary>
    public IReadOnlyList<GesDiagnostic> Diagnostics { get; }

    /// <summary>Gets whether an error keeps the sources from being a set.</summary>
    public bool HasErrors => Schemas is null;

    /// <summary>Gets the set, or <see langword="null"/> exactly with an error.</summary>
    public GesSchemaSet? Schemas { get; }
}
