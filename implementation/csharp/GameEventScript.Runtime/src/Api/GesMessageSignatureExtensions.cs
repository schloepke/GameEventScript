// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>Creates messages from a <see cref="GesMessageSignature"/> and compares them with it.</summary>
public static class GesMessageSignatureExtensions
{
    /// <summary>
    /// Determines whether the specified <see cref="GameEventScriptMessage"/> has the name and argument labels
    /// of a signature.
    /// </summary>
    /// <param name="signature">The signature.</param>
    /// <param name="message">The message to compare with it.</param>
    /// <returns>True if the name and signature ID of the message are those of the signature; otherwise, false.</returns>
    public static bool Matches(this GesMessageSignature signature, GameEventScriptMessage message)
        => string.Equals(signature.Name, message.Name, StringComparison.Ordinal) && string.Equals(signature.SignatureId, message.SignatureId, StringComparison.Ordinal);

    /// <summary>
    /// Creates a message by binding the provided values to the signature's parameters in declaration order.
    /// Copies the values so later changes to the supplied array cannot modify the message.
    /// </summary>
    /// <param name="signature">The signature of the message.</param>
    /// <param name="arguments">The ordered argument values to bind to the signature parameters.</param>
    /// <returns>A message with the signature's name and parameter names.</returns>
    public static GameEventScriptMessage WithArguments(this GesMessageSignature signature, params GesValue[] arguments)
    {
        if (signature.IsSystemEndpoint) throw new ArgumentException($"A message cannot name the system endpoint '{signature.Name}', which only the host uses.", nameof(arguments));
        var message = signature.CreateMessage(arguments);
        return message ?? throw new ArgumentException($"Message signature '{signature.SignatureId}' expects {signature.Parameters.Count} argument(s) but received {arguments.Length}.", nameof(arguments));
    }

    /// <summary>
    /// Creates a message by binding ordered values to the signature's parameter names.
    /// Copies the values so later changes to the supplied collection cannot modify the message.
    /// </summary>
    /// <param name="signature">The signature of the message.</param>
    /// <param name="arguments">The ordered argument values to bind to the signature parameters.</param>
    /// <returns>The created message when the argument count matches; otherwise <c>null</c>, also for a system endpoint.</returns>
    public static GameEventScriptMessage? CreateMessage(this GesMessageSignature signature, IReadOnlyList<GesValue> arguments) => signature.CreateMessage(arguments, null);

    /// <summary>
    /// Creates a message with already checked delivery tags by binding ordered values to the signature's parameter names. Neither
    /// the name, the labels nor the tags are checked again, so a signature and tags held for the life of a program, as generated
    /// message types hold them, make each message cost only the copy of its values. The result equals, hashes and serializes
    /// exactly like the message created with the same name, arguments and tags. Copies the values so later changes to the supplied
    /// collection cannot modify the message.
    /// </summary>
    /// <param name="signature">The signature of the message.</param>
    /// <param name="arguments">The ordered argument values to bind to the signature parameters; each is stored as given.</param>
    /// <param name="tags">The checked delivery tags, or <see langword="null"/> for none.</param>
    /// <returns>The created message when the argument count matches; otherwise <c>null</c>, also for <see cref="GesMessageSignature.Empty"/> and a system
    /// endpoint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arguments"/> is <see langword="null"/>.</exception>
    public static GameEventScriptMessage? CreateMessage(this GesMessageSignature signature, IReadOnlyList<GesValue> arguments, GesMessageTags? tags)
    {
        if (arguments is null) throw new ArgumentNullException(nameof(arguments));
        if (signature.Name.Length == 0 || signature.IsSystemEndpoint) return null;
        if (arguments.Count != signature.Parameters.Count) return null;
        if (arguments.Count == 0)
        {
            return GameEventScriptMessage.CreatePrecomputedWithCheckedTags(signature.Name, GesMessageArguments.Empty, signature.SignatureId, tags);
        }

        var values = new GesValue[arguments.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = arguments[index];
        }

        return GameEventScriptMessage.CreatePrecomputedWithCheckedTags(signature.Name, GesMessageArguments.CreatePrecomputed(signature.Parameters, values), signature.SignatureId, tags);
    }

    internal static GameEventScriptMessage? CreateMessageFromOwnedValues(this GesMessageSignature signature, GesValue[] arguments)
    {
        if (signature.Name.Length == 0 || signature.IsSystemEndpoint) return null;
        if (arguments.Length != signature.Parameters.Count) return null;
        if (arguments.Length == 0)
        {
            return GameEventScriptMessage.CreatePrecomputed(signature.Name, GesMessageArguments.Empty, signature.SignatureId);
        }

        return GameEventScriptMessage.CreatePrecomputed(signature.Name, GesMessageArguments.CreatePrecomputed(signature.Parameters, arguments), signature.SignatureId);
    }
}
