// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// Represents an immutable normalized external type name and constructor argument signature.
/// </summary>
public sealed class GesExternalTypeConstructorReference
{
    /// <summary>
    /// Creates a reference, normalizing the type name and copying the argument labels in scalar order.
    /// </summary>
    /// <param name="typeName">The type name, with or without a leading <c>:</c>.</param>
    /// <param name="argumentLabels">The argument labels; <see langword="null"/> means none.</param>
    /// <exception cref="ArgumentException">The type name or a label is invalid.</exception>
    public GesExternalTypeConstructorReference(string typeName, IEnumerable<string?>? argumentLabels)
    {
        TypeName = GesReferenceNames.NormalizeTypeName(typeName);
        ArgumentLabels = GesReadOnlyArray<string>.FromOwnedArray(NormalizeAndSortLabels(argumentLabels));
        SignatureId = CreateSignatureId(TypeName, ArgumentLabels);
    }

    /// <summary>
    /// Gets the normalized type name without the leading <c>:</c>.
    /// </summary>
    public string TypeName { get; }

    /// <summary>
    /// Gets the immutable normalized argument labels copied during construction.
    /// </summary>
    public IReadOnlyList<string> ArgumentLabels { get; }

    /// <summary>
    /// Gets the canonical signature formed by <see cref="CreateSignatureId"/>.
    /// </summary>
    public string SignatureId { get; }

    /// <summary>
    /// Formats the canonical constructor signature <c>TypeName(label,...)</c>: the normalized type name followed by
    /// the normalized labels in scalar order, separated by commas. The function is pure.
    /// </summary>
    /// <param name="typeName">The type name, with or without a leading <c>:</c>.</param>
    /// <param name="argumentLabels">The argument labels in any order; <see langword="null"/> means none.</param>
    /// <returns>The canonical signature, for example <c>Turret(power,range)</c>.</returns>
    /// <exception cref="ArgumentException">The type name or a label is invalid.</exception>
    public static string CreateSignatureId(string typeName, IEnumerable<string?>? argumentLabels)
    {
        var normalizedTypeName = GesReferenceNames.NormalizeTypeName(typeName);
        var labels = NormalizeAndSortLabels(argumentLabels);
        var builder = new StringBuilder();
        builder.Append(normalizedTypeName).Append('(');
        for (var index = 0; index < labels.Length; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append(labels[index]);
        }

        return builder.Append(')').ToString();
    }

    private static string[] NormalizeAndSortLabels(IEnumerable<string?>? argumentLabels)
    {
        if (argumentLabels is null)
        {
            return [];
        }

        string[] values;
        if (argumentLabels is IReadOnlyCollection<string?> collection)
        {
            if (collection.Count == 0)
            {
                return [];
            }

            values = new string[collection.Count];
            var index = 0;
            foreach (var label in collection)
            {
                values[index++] = GesReferenceNames.NormalizeIdentifier(label, nameof(argumentLabels));
            }
        }
        else
        {
            var list = new List<string>();
            foreach (var label in argumentLabels)
            {
                list.Add(GesReferenceNames.NormalizeIdentifier(label, nameof(argumentLabels)));
            }

            if (list.Count == 0)
            {
                return [];
            }

            values = new string[list.Count];
            for (var index = 0; index < list.Count; index++)
            {
                values[index] = list[index];
            }
        }

        Array.Sort(values, GesText.ScalarComparer);
        return values;
    }
}
