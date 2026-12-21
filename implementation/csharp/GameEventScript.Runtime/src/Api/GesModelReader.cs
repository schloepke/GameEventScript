// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// Reads one type of schema model from GES values in generic code, which takes the reader as an argument because a C# interface
/// cannot require a static method here. Every generated model with values declares its reader as the static field
/// <c>ModelReader</c> (specs/Schemas.md#generic-code-over-models). A reader holds no state and may be shared.
/// </summary>
/// <typeparam name="TModel">The model type.</typeparam>
public abstract class GesModelReader<TModel>
    where TModel : IGesModel
{
    /// <summary>Creates the reader of a model type.</summary>
    /// <param name="schemaName">The name of the model's schema, without the colon.</param>
    /// <param name="schemaHash">The hash of the model's schema.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="schemaName"/> is null.</exception>
    protected GesModelReader(string schemaName, ulong schemaHash)
    {
        SchemaName = schemaName ?? throw new ArgumentNullException(nameof(schemaName));
        SchemaHash = schemaHash;
    }

    /// <summary>Gets the name of the model's schema, without the colon.</summary>
    public string SchemaName { get; }

    /// <summary>Gets the hash of the model's schema.</summary>
    public ulong SchemaHash { get; }

    /// <summary>
    /// Reads a Record of the model's schema, or a Map of only its fields. What <see cref="IGesModel.ToGesValue"/> and
    /// <see cref="IGesModel.ToStoredValue"/> give both read back to an equal model, since a model stores no computed fields.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The model.</returns>
    /// <exception cref="GesWireException">The value does not convert, with the code and path of the value path.</exception>
    public abstract TModel Read(GesValue value);
}
