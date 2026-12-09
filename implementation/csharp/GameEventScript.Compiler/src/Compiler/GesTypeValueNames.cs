// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

// The canonical reference text of `:Type(reference)` from the type name the binder keeps (specs/Language.md#type-values).
internal static class GesTypeValueNames
{
    // `number` → `:Number`, `quantity:m/s` → `:Quantity(m/s)`, `@Drone(:View)` stays, `Unit` → `:Unit`; null for a name no
    // type value holds, such as `:Nothing`, `:Record`, a versioned handle `@Drone~` or a union.
    internal static string? ReferenceText(string typeName)
    {
        if (typeName.Length == 0) return null;
        if (typeName.StartsWith("quantity:", System.StringComparison.Ordinal)) return Parse(":Quantity(" + typeName.Substring("quantity:".Length) + ")");
        if (typeName[0] == '@') return Parse(typeName);
        if (char.IsLower(typeName[0]))
        {
            var pascal = char.ToUpperInvariant(typeName[0]) + typeName.Substring(1);
            return GesTypeReferenceText.IsBuiltInName(pascal) && pascal != "Quantity" && GesText.CanonicalTypeName(pascal) == typeName ? Parse(":" + pascal) : null;
        }

        return GesTypeReferenceText.IsCustomName(typeName) ? Parse(":" + typeName) : null;
    }

    private static string? Parse(string text) => GesTypeReferenceText.Parse(text)?.Text;
}
