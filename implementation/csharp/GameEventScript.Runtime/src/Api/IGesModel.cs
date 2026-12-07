// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// A generated model of one schema (specs/PublicApi.md#schema-code-generation), which a resolver may answer as it is
/// (<see cref="GesHandleResolveCall.SetState(IGesModel)"/>). Generated models with values implement it; the host trusts
/// that their values fit the schema they name.
/// </summary>
public interface IGesModel
{
    /// <summary>Gets the name of the model's schema, without the colon.</summary>
    string SchemaName { get; }

    /// <summary>Gets the hash of the model's schema, which must equal the hash of the schema the host knows by that name.</summary>
    ulong SchemaHash { get; }

    /// <summary>
    /// Converts the model into a plain GES Record of its fields, with the computed fields at every depth and without absent
    /// optional fields, as the host keeps a state.
    /// </summary>
    /// <returns>The Record.</returns>
    GesValue ToGesValue();

    /// <summary>
    /// Converts the model into a plain GES Record of only its stored fields, at every depth, without absent optional fields.
    /// </summary>
    /// <returns>The Record, without computed fields.</returns>
    GesValue ToStoredValue();
}
