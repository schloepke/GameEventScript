// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>
/// A generated model of one GES message (specs/Schemas.md#generic-code-over-models): every generated message model and the
/// model of every message set with parameters, whose message is the envelope named after the set. Generic code reads one
/// through the <see cref="GesMessageModelReader{TModel}"/> that the model declares as <c>ModelReader</c>.
/// </summary>
public interface IGesMessageModel
{
    /// <summary>Gets the declared name of the model's message, as <see cref="GameEventScriptMessage.Name"/> gives it.</summary>
    string MessageName { get; }

    /// <summary>Gets the hash of the model's message or message set, which wire code of it carries too.</summary>
    ulong SchemaHash { get; }

    /// <summary>Converts the model into its GES message, which the model's reader reads back to an equal model.</summary>
    /// <returns>The message, named <see cref="MessageName"/>.</returns>
    GameEventScriptMessage ToMessage();
}
