// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The names of extensions and external types as their references hold them.
internal static class GesReferenceNames
{
    // The namespaces of GES's own libraries; they and every namespace below them belong to GES.
    public const string HostNamespace = "host";
    public const string GeometryNamespace = "geometry";

    public static bool IsWithin(string extensionName, string name) => extensionName == name || extensionName.StartsWith(name + ".", StringComparison.Ordinal);

    public static bool BelongsToGes(string extensionName) => IsWithin(extensionName, HostNamespace) || IsWithin(extensionName, GeometryNamespace);

    public static string NormalizeTypeName(string? typeName)
    {
        var normalized = NormalizeName(typeName, "typeName");
        if (normalized.StartsWith(":", StringComparison.Ordinal))
        {
            normalized = normalized[1..];
        }

        if (!GesText.IsTypeName(normalized))
        {
            throw new ArgumentException($"External GameEventScript type name ':{normalized}' must be segments of ASCII letters or digits that start with an upper-case letter, joined by single underscores.");
        }

        return normalized;
    }

    public static string NormalizeIdentifier(string? name, string parameterName)
    {
        var normalized = NormalizeName(name, parameterName);
        if (!GesText.IsArgumentLabel(normalized))
        {
            throw new ArgumentException($"External GameEventScript identifier '{normalized}' must start with a lower-case ASCII letter and contain ASCII letters or digits.");
        }

        return normalized;
    }

    public static string NormalizeExtensionName(string? name)
    {
        var normalized = NormalizeName(name, "name");
        if (!GesText.IsExtensionNamespace(normalized))
        {
            throw new ArgumentException($"GameEventScript extension name '{normalized}' must be segments joined by dots that start with a lower-case ASCII letter and contain ASCII letters or digits.", nameof(name));
        }

        return normalized;
    }

    private static string NormalizeName(string? name, string parameterName)
    {
        if (name is null)
        {
            throw new ArgumentException("Name must not be null or whitespace.", parameterName);
        }

        GesText.RequireValidUnicode(name, parameterName);
        var normalized = GesText.TrimAsciiWhitespace(name);
        if (normalized.Length == 0) throw new ArgumentException("Name must not be null or whitespace.", parameterName);
        return normalized;
    }
}
