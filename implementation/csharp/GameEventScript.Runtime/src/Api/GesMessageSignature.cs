// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// Represents a message signature used in GameEventScript to uniquely define the structure
/// of a message, including its name and ordered parameter list. This class provides utilities
/// to normalize, validate, and match message signatures accurately.
/// </summary>
[SuppressMessage("ReSharper", "MemberCanBePrivate.Global")]
[SuppressMessage("ReSharper", "UnusedMember.Global")]
public sealed class GesMessageSignature : IEquatable<GesMessageSignature>
{
    /// <summary>
    /// Represents the default name assigned to a parameter when no explicit label or name
    /// is provided. This constant is primarily used to normalize and handle unlabeled parameters
    /// in message signatures within the GameEventScript framework.
    /// </summary>
    public const string UnlabeledParameterName = "_";

    /// <summary>
    /// Represents an empty and default instance of the <see cref="GesMessageSignature"/> class.
    /// This instance serves as a placeholder or null-equivalent for signatures where no specific definition is required.
    /// </summary>
    public static readonly GesMessageSignature Empty = new(string.Empty, []);

    /// <summary>
    /// Creates a new instance of <see cref="GesMessageSignature"/> representing a message signature
    /// with the specified name and parameters.
    /// </summary>
    /// <param name="name">The name of the message. This must be a non-null and non-empty string.</param>
    /// <param name="parameters">An optional collection of parameter names associated with the message. Can be null if the message does not require parameters.</param>
    /// <returns>A new <see cref="GesMessageSignature"/> instance representing the provided message signature.</returns>
    public static GesMessageSignature Create(string name, IEnumerable<string>? parameters) => new(name, parameters);

    /// <summary>
    /// Normalizes the given message name by trimming whitespace and ensuring it is not null or empty.
    /// </summary>
    /// <param name="name">The message name to normalize. Can be null or empty, in which case an empty string is returned.</param>
    /// <returns>A normalized string representation of the message name, or an empty string if the input was null or only contained whitespace.</returns>
    public static string NormalizeMessageName(string? name)
    {
        if (name is null) return string.Empty;
        GesText.RequireValidUnicode(name, nameof(name));
        var normalized = GesText.TrimAsciiWhitespace(name);
        if (normalized.Length == 0) return string.Empty;
        if (!GesText.IsMessageName(normalized) && normalized is not ("initialization" or "undeliverable"))
            throw new ArgumentException("Message names must be segments of ASCII letters or digits that start with an upper-case letter, joined by single underscores.", nameof(name));
        return normalized;
    }

    /// <summary>
    /// Normalizes a parameter name by trimming whitespace and replacing null or empty values with the default unlabeled parameter name.
    /// </summary>
    /// <param name="name">The parameter name to normalize. This can be null, empty, or whitespace.</param>
    /// <returns>
    /// A normalized parameter name. If the input is null, empty, or whitespace, the unlabeled parameter name is returned.
    /// Otherwise, the trimmed version of the input is returned.
    /// </returns>
    public static string NormalizeParameterName(string? name)
    {
        if (name is null) return UnlabeledParameterName;
        GesText.RequireValidUnicode(name, nameof(name));
        var normalized = GesText.TrimAsciiWhitespace(name);
        if (normalized.Length == 0) return UnlabeledParameterName;
        if (normalized != UnlabeledParameterName && !GesText.IsArgumentLabel(normalized))
            throw new ArgumentException("Parameter names must use the portable lowercase ASCII identifier grammar.", nameof(name));
        return normalized;
    }

    /// <summary>
    /// Generates a unique signature identifier for a message based on its normalized name
    /// and associated parameter names.
    /// </summary>
    /// <param name="name">The name of the message. It cannot be null or empty and will be normalized
    /// by trimming whitespace.</param>
    /// <param name="parameterNames">An optional collection of parameter names associated with the message.
    /// If null, an empty list of parameters is considered, and it will also normalize each parameter name.</param>
    /// <returns>A string representing the signature ID, which combines the normalized message name and
    /// a comma-separated list of its parameter names enclosed in parentheses.</returns>
    public static string CreateSignatureId(string name, IEnumerable<string>? parameterNames)
    {
        var normalizedName = NormalizeMessageName(name);
        var builder = new StringBuilder();
        builder.Append(normalizedName).Append('(');
        if (parameterNames is not null)
        {
            var index = 0;
            foreach (var parameterName in parameterNames)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                builder.Append(NormalizeParameterName(parameterName));
                index++;
            }
        }

        return builder.Append(')').ToString();
    }

    // The signature ID of a normalized name and normalized labels, as one allocation.
    internal static string JoinSignatureId(string name, IReadOnlyList<string> labels)
    {
        var count = labels.Count;
        var length = name.Length + 2 + (count > 1 ? count - 1 : 0);
        for (var index = 0; index < count; index++) length += labels[index].Length;
        return string.Create(length, (name, labels), static (span, state) =>
        {
            state.name.AsSpan().CopyTo(span);
            var position = state.name.Length;
            span[position++] = '(';
            for (var index = 0; index < state.labels.Count; index++)
            {
                if (index > 0) span[position++] = ',';
                var label = state.labels[index];
                label.AsSpan().CopyTo(span[position..]);
                position += label.Length;
            }

            span[position] = ')';
        });
    }

    /// <summary>
    /// Gets the normalized name of the message signature.
    /// The name uniquely identifies the signature within a GameEventScript context.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets an immutable view of the normalized parameter names that define the structure of the message.
    /// Each parameter name in this collection is standardized for use in the message signature
    /// and helps uniquely identify the signature when paired with the message name.
    /// </summary>
    public IReadOnlyList<string> Parameters { get; }

    /// <summary>
    /// Represents the unique identifier of the message signature within the <see cref="GesMessageSignature"/> class.
    /// This identifier is generated based on the name and the parameters of the signature, ensuring distinctness for
    /// different combinations of message definitions.
    /// </summary>
    public string SignatureId { get; }

    /// <summary>
    /// Determines whether the specified <see cref="GameEventScriptMessage"/> matches the current
    /// <see cref="GesMessageSignature"/> based on the message name and, when enabled, the argument signature.
    /// </summary>
    /// <param name="message">The <see cref="GameEventScriptMessage"/> to check against the current signature.
    /// The message must contain a name and a signature ID for comparison.</param>
    /// <returns>True if the name and signature ID of the provided message match those of the current signature; otherwise, false.</returns>
    public bool Matches(GameEventScriptMessage message) => string.Equals(Name, message.Name, StringComparison.Ordinal) && string.Equals(SignatureId, message.SignatureId, StringComparison.Ordinal);

    /// <inheritdoc />
    public bool Equals(GesMessageSignature? other)
        => other is not null && string.Equals(SignatureId, other.SignatureId, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is GesMessageSignature other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
        => StringComparer.Ordinal.GetHashCode(SignatureId);

    /// <summary>
    /// Creates a message by binding the provided values to this signature's parameters in declaration order.
    /// Copies the values so later changes to the supplied array cannot modify the message.
    /// </summary>
    /// <param name="arguments">The ordered argument values to bind to the signature parameters.</param>
    /// <returns>A message with this signature's name and parameter names.</returns>
    public GameEventScriptMessage WithArguments(params GesValue[] arguments)
    {
        if (_isSystemEndpoint) throw new ArgumentException($"A message cannot name the system endpoint '{Name}', which only the host uses.", nameof(arguments));
        var message = CreateMessage(arguments);
        return message ?? throw new ArgumentException($"Message signature '{SignatureId}' expects {Parameters.Count} argument(s) but received {arguments.Length}.", nameof(arguments));
    }

    /// <summary>
    /// Creates a message by binding ordered values to this signature's parameter names.
    /// Copies the values so later changes to the supplied collection cannot modify the message.
    /// </summary>
    /// <param name="arguments">The ordered argument values to bind to the signature parameters.</param>
    /// <returns>The created message when the argument count matches; otherwise <c>null</c>, also for a system endpoint.</returns>
    public GameEventScriptMessage? CreateMessage(IReadOnlyList<GesValue> arguments) => CreateMessage(arguments, null);

    /// <summary>
    /// Creates a message with already checked delivery tags by binding ordered values to this signature's parameter names. Neither
    /// the name, the labels nor the tags are checked again, so a signature and tags held for the life of a program, as generated
    /// message types hold them, make each message cost only the copy of its values. The result equals, hashes and serializes
    /// exactly like the message created with the same name, arguments and tags. Copies the values so later changes to the supplied
    /// collection cannot modify the message.
    /// </summary>
    /// <param name="arguments">The ordered argument values to bind to the signature parameters; each is stored as given.</param>
    /// <param name="tags">The checked delivery tags, or <see langword="null"/> for none.</param>
    /// <returns>The created message when the argument count matches; otherwise <c>null</c>, also for <see cref="Empty"/> and a system
    /// endpoint.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arguments"/> is <see langword="null"/>.</exception>
    public GameEventScriptMessage? CreateMessage(IReadOnlyList<GesValue> arguments, GesMessageTags? tags)
    {
        if (arguments is null) throw new ArgumentNullException(nameof(arguments));
        if (Name.Length == 0 || _isSystemEndpoint) return null;
        if (arguments.Count != Parameters.Count) return null;
        if (arguments.Count == 0)
        {
            return GameEventScriptMessage.CreatePrecomputedWithCheckedTags(Name, GesMessageArguments.Empty, SignatureId, tags);
        }

        var values = new GesValue[arguments.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = arguments[index];
        }

        return GameEventScriptMessage.CreatePrecomputedWithCheckedTags(Name, GesMessageArguments.CreatePrecomputed(Parameters, values), SignatureId, tags);
    }

    internal GameEventScriptMessage? CreateMessageFromOwnedValues(GesValue[] arguments)
    {
        if (Name.Length == 0 || _isSystemEndpoint) return null;
        if (arguments.Length != Parameters.Count) return null;
        if (arguments.Length == 0)
        {
            return GameEventScriptMessage.CreatePrecomputed(Name, GesMessageArguments.Empty, SignatureId);
        }

        return GameEventScriptMessage.CreatePrecomputed(Name, GesMessageArguments.CreatePrecomputed(Parameters, arguments), SignatureId);
    }

    // Computed once, as binding a handler value creates messages at run time.
    private readonly bool _isSystemEndpoint;

    private GesMessageSignature(string name, IEnumerable<string>? parameters)
    {
        Name = NormalizeMessageName(name);
        _isSystemEndpoint = GesSystemEndpoints.IsSystemEndpointName(Name);
        Parameters = GesReadOnlyArray<string>.FromOwnedArray(NormalizeParameterNames(parameters));
        SignatureId = JoinSignatureId(Name, Parameters);
    }

    private static string[] NormalizeParameterNames(IEnumerable<string>? parameters)
    {
        if (parameters is null)
        {
            return [];
        }

        if (parameters is IReadOnlyCollection<string> collection)
        {
            if (collection.Count == 0)
            {
                return [];
            }

            var values = new string[collection.Count];
            var index = 0;
            foreach (var parameter in collection)
            {
                var normalized = NormalizeParameterName(parameter);
                RequireUniqueNamedParameter(values, index, normalized, nameof(parameters));
                values[index++] = normalized;
            }

            return values;
        }

        var list = new List<string>();
        foreach (var parameter in parameters)
        {
            var normalized = NormalizeParameterName(parameter);
            RequireUniqueNamedParameter(list, normalized, nameof(parameters));
            list.Add(normalized);
        }

        if (list.Count == 0)
        {
            return [];
        }

        var result = new string[list.Count];
        for (var index = 0; index < list.Count; index++)
        {
            result[index] = list[index];
        }

        return result;
    }

    private static void RequireUniqueNamedParameter(IReadOnlyList<string> parameters, int count, string normalized, string parameterName)
    {
        if (string.Equals(normalized, UnlabeledParameterName, StringComparison.Ordinal)) return;
        for (var index = 0; index < count; index++)
        {
            if (string.Equals(parameters[index], normalized, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Message parameter name '{normalized}' occurs more than once after normalization.", parameterName);
            }
        }
    }

    private static void RequireUniqueNamedParameter(IReadOnlyList<string> parameters, string normalized, string parameterName)
        => RequireUniqueNamedParameter(parameters, parameters.Count, normalized, parameterName);
}
