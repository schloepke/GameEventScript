// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Generator;

/// <summary>
/// A model generation whose model types another model generation of the same module or assembly uses
/// (<see cref="GesSchemaGenerateOptions.UseModels"/>, specs/Schemas.md#shared-models).
/// </summary>
public sealed class GesSchemaUsedModels
{
    /// <summary>Creates the description of a used model generation.</summary>
    /// <param name="namespace">The namespace that generation declares its types in; empty for the global namespace.</param>
    /// <param name="roots">The model roots that generation was given, at least one.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="namespace"/> or <paramref name="roots"/> is null.</exception>
    public GesSchemaUsedModels(string @namespace, IReadOnlyList<string> roots)
    {
        Namespace = @namespace ?? throw new ArgumentNullException(nameof(@namespace));
        Roots = roots ?? throw new ArgumentNullException(nameof(roots));
    }

    /// <summary>Gets the namespace that the used generation declares its types in; empty for the global namespace.</summary>
    public string Namespace { get; }

    /// <summary>Gets the model roots of the used generation, as that generation was given them.</summary>
    public IReadOnlyList<string> Roots { get; }
}
