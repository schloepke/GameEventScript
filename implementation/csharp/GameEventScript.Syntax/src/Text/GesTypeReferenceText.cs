// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Syntax;

// The namespace a type reference names.
internal enum GesTypeReferenceCategory : byte
{
    BuiltIn,
    Custom,
    Handle
}

// One type reference as a type value writes it: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone` or `@Drone(:View)`.
internal readonly struct GesTypeReferenceParts
{
    internal GesTypeReferenceParts(GesTypeReferenceCategory category, string name, GesQuantityUnit unit, string? projection)
    {
        Category = category;
        Name = name;
        Unit = unit;
        Projection = projection;
    }

    internal GesTypeReferenceCategory Category { get; }
    // The type name without `:` or `@`, such as `Number`, `Quantity`, `Unit` or `Drone`.
    internal string Name { get; }
    // The unit of `:Quantity(unit)`, never none: `:Quantity(none)` reads as `:Number`.
    internal GesQuantityUnit Unit { get; }
    // The projection of a handle type, such as `View` for `@Drone(:View)`.
    internal string? Projection { get; }

    // The canonical text: built-in units use their canonical symbol, as in `:Quantity(m/s)`.
    internal string Text => Category switch
    {
        GesTypeReferenceCategory.Handle => Projection is null ? "@" + Name : "@" + Name + "(:" + Projection + ")",
        _ => Name == "Quantity" ? ":Quantity(" + Unit.ToSuffix() + ")" : ":" + Name
    };
}

// Reads the text of a type reference, shared by `parse`, documents and the Runtime's type values.
internal static class GesTypeReferenceText
{
    // The built-in types a type value names; `:Quantity(unit)` takes its unit separately.
    internal static bool IsBuiltInName(string name)
        => name is "Boolean" or "Number" or "Percentage" or "Quantity" or "Vector" or "Point" or "Series" or "Range" or "Message" or "Handler" or "HandlerSet" or "Tag" or
            "Text" or "List" or "Map" or "Dice" or "Bytes" or "Type";

    // A custom type name: a record, schema or external type, never a built-in or form name such as `Nothing` or `Record`.
    internal static bool IsCustomName(string name) => GesText.IsTypeName(name) && !IsBuiltInName(name) && !GesLiteralForms.IsBuiltinName(name);

    // Reads one complete reference.
    internal static GesTypeReferenceParts? Parse(string text)
    {
        var position = 0;
        var parts = Read(text, ref position);
        return parts is not null && position == text.Length ? parts : null;
    }

    // Reads a reference starting at `position` without surrounding whitespace and moves past it; null when none starts there.
    internal static GesTypeReferenceParts? Read(string text, ref int position)
    {
        if (position >= text.Length) return null;
        var start = position;
        var sigil = text[position];
        if (sigil is not (':' or '@')) return null;
        var cursor = position + 1;
        var name = ReadName(text, ref cursor);
        if (name is null) return null;
        if (sigil == '@')
        {
            if (!GesText.IsTypeName(name)) return null;
            string? projection = null;
            if (cursor < text.Length && text[cursor] == '(')
            {
                var inner = cursor + 1;
                if (inner >= text.Length || text[inner] != ':') return null;
                inner++;
                projection = ReadName(text, ref inner);
                if (projection is null || !IsCustomName(projection) || inner >= text.Length || text[inner] != ')') return null;
                cursor = inner + 1;
            }

            position = cursor;
            return new GesTypeReferenceParts(GesTypeReferenceCategory.Handle, name, GesQuantityUnit.UnitNone, projection);
        }

        if (name == "Quantity")
        {
            if (cursor >= text.Length || text[cursor] != '(') return null;
            var unitStart = cursor + 1;
            var depth = 0;
            var end = unitStart;
            for (; end < text.Length; end++)
            {
                if (text[end] == '(') depth++;
                else if (text[end] == ')')
                {
                    if (depth == 0) break;
                    depth--;
                }
            }

            if (end >= text.Length) return null;
            var unit = GesQuantityUnits.ParseQuantityName(text.Substring(unitStart, end - unitStart));
            if (unit is not { } quantityUnit) return null;
            position = end + 1;
            return quantityUnit == GesQuantityUnit.UnitNone
                ? new GesTypeReferenceParts(GesTypeReferenceCategory.BuiltIn, "Number", GesQuantityUnit.UnitNone, null)
                : new GesTypeReferenceParts(GesTypeReferenceCategory.BuiltIn, "Quantity", quantityUnit, null);
        }

        if (IsBuiltInName(name))
        {
            position = cursor;
            return new GesTypeReferenceParts(GesTypeReferenceCategory.BuiltIn, name, GesQuantityUnit.UnitNone, null);
        }

        if (!IsCustomName(name))
        {
            position = start;
            return null;
        }

        position = cursor;
        return new GesTypeReferenceParts(GesTypeReferenceCategory.Custom, name, GesQuantityUnit.UnitNone, null);
    }

    private static string? ReadName(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && (GesText.IsAsciiLetter(text[position]) || GesText.IsAsciiDigit(text[position]) || text[position] == '_')) position++;
        return position == start ? null : text.Substring(start, position - start);
    }
}
