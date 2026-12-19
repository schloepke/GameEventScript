// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

/// <summary>
/// Reads one type of message model from GES messages in generic code, such as a registry of handlers by message name, which
/// takes the reader as an argument because a C# interface cannot require a static method here. Every generated
/// <see cref="IGesMessageModel"/> declares its reader as the static field <c>ModelReader</c>
/// (specs/Schemas.md#generic-code-over-models). A reader holds no state and may be shared.
/// </summary>
/// <typeparam name="TModel">The model type.</typeparam>
public abstract class GesMessageModelReader<TModel>
    where TModel : IGesMessageModel
{
    /// <summary>Creates the reader of a model type.</summary>
    /// <param name="messageName">The declared name of the model's message.</param>
    /// <param name="schemaHash">The hash of the model's message or message set.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="messageName"/> is null.</exception>
    protected GesMessageModelReader(string messageName, ulong schemaHash)
    {
        MessageName = messageName ?? throw new ArgumentNullException(nameof(messageName));
        SchemaHash = schemaHash;
    }

    /// <summary>Gets the declared name of the model's message, as <see cref="GameEventScriptMessage.Name"/> gives it.</summary>
    public string MessageName { get; }

    /// <summary>Gets the hash of the model's message or message set.</summary>
    public ulong SchemaHash { get; }

    /// <summary>
    /// Reads a GES message with every argument in declared order under its label, as <see cref="IGesMessageModel.ToMessage"/>
    /// gives it; absent optional fields inside its Records may be left out or <c>nothing</c>.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is null.</exception>
    /// <exception cref="GesWireException">The message does not convert, with the code and path of the value path; a message of another
    /// name is <c>wire.typeMismatch</c> at the empty path.</exception>
    public abstract TModel Read(GameEventScriptMessage message);
}
