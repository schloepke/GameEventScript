// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// Represents an immutable normalized extension name, function name, and ordered argument signature.
/// </summary>
public sealed class GesExtensionReference
{
    /// <summary>
    /// Creates a reference, normalizing the names and copying the argument labels in their given order.
    /// </summary>
    /// <param name="extensionName">The lower-case extension namespace, such as <c>math</c> or the nested <c>navigation.core</c>; <see langword="null"/> becomes the empty string.</param>
    /// <param name="functionName">The lower-case function name, such as <c>distance</c>; <see langword="null"/> becomes the empty string.</param>
    /// <param name="argumentLabels">
    /// The argument labels in call order; a <see langword="null"/> or blank label becomes <c>_</c>, a positional
    /// argument. <see langword="null"/> means no arguments.
    /// </param>
    /// <exception cref="ArgumentException">A name, a segment of the dotted namespace or a label violates the lower-case ASCII identifier grammar.</exception>
    public GesExtensionReference(string? extensionName, string? functionName, IEnumerable<string?>? argumentLabels)
    {
        ExtensionName = extensionName is null ? string.Empty : GesReferenceNames.NormalizeExtensionName(extensionName);
        FunctionName = NormalizeName(functionName);
        ArgumentLabels = GesReadOnlyArray<string>.FromOwnedArray(NormalizeArgumentLabels(argumentLabels));
        SignatureId = CreateSignatureId(ExtensionName, FunctionName, ArgumentLabels);
    }

    /// <summary>
    /// Gets the normalized extension namespace, whose segments are joined by dots.
    /// </summary>
    public string ExtensionName { get; }

    /// <summary>
    /// Gets the normalized function name.
    /// </summary>
    public string FunctionName { get; }

    /// <summary>
    /// Gets the immutable ordered argument labels copied during construction.
    /// </summary>
    public IReadOnlyList<string> ArgumentLabels { get; }

    /// <summary>
    /// Gets the canonical identity <c>extension.function(label,...)</c>, with the labels in call order.
    /// </summary>
    public string SignatureId { get; }

    /// <summary>The reference of a Program's import name, whose last dot separates the function, or null for a name without one.</summary>
    internal static GesExtensionReference? FromImport(string name, IEnumerable<string?> argumentLabels)
    {
        var separator = name.LastIndexOf('.');
        return separator <= 0 || separator == name.Length - 1 ? null : new GesExtensionReference(name[..separator], name[(separator + 1)..], argumentLabels);
    }

    private static string NormalizeName(string? name)
        => name is null ? string.Empty : GesReferenceNames.NormalizeIdentifier(name, nameof(name));

    private static string[] NormalizeArgumentLabels(IEnumerable<string?>? argumentLabels)
    {
        if (argumentLabels is null)
        {
            return [];
        }

        if (argumentLabels is IReadOnlyCollection<string?> collection)
        {
            if (collection.Count == 0)
            {
                return [];
            }

            var values = new string[collection.Count];
            var index = 0;
            foreach (var label in collection)
            {
                values[index++] = GesMessageSignature.NormalizeParameterName(label);
            }

            return values;
        }

        var list = new List<string>();
        foreach (var label in argumentLabels)
        {
            list.Add(GesMessageSignature.NormalizeParameterName(label));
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

    private static string CreateSignatureId(string extensionName, string functionName, IReadOnlyList<string> argumentLabels)
    {
        var builder = new StringBuilder();
        builder.Append(extensionName).Append('.').Append(functionName).Append('(');
        for (var index = 0; index < argumentLabels.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(argumentLabels[index]);
        }

        return builder.Append(')').ToString();
    }
}
