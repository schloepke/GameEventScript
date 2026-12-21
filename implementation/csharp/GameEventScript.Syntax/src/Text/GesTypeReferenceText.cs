// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Syntax;

// The namespace a type reference names.
internal enum GesTypeReferenceCategory : byte
{
    BuiltIn,
    Custom,
    Handle,
    // A List type of a type value's element, `:List(:Actor) max 3` (specs/Schemas.md#dependent-fields).
    List
}

// One type reference as a type value writes it: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone`, `@Drone(:View)` or a List
// type such as `:List(:Actor) max 3`.
internal readonly struct GesTypeReferenceParts
{
    // The element of a List type, boxed because a struct cannot hold itself.
    private readonly GesTypeReferenceParts[]? _element;

    internal GesTypeReferenceParts(GesTypeReferenceCategory category, string name, GesQuantityUnit unit, string? projection)
    {
        Category = category;
        Name = name;
        Unit = unit;
        Projection = projection;
    }

    // A List type of `element`, with at most or, `exact`, exactly `max` elements when a bound is written.
    internal GesTypeReferenceParts(GesTypeReferenceParts element, long? max, bool exact)
    {
        Category = GesTypeReferenceCategory.List;
        Name = "List";
        Unit = GesQuantityUnit.UnitNone;
        _element = [element];
        Max = max;
        Exact = exact;
    }

    internal GesTypeReferenceCategory Category { get; }
    // The type name without `:` or `@`, such as `Number`, `Quantity`, `Unit` or `Drone`.
    internal string Name { get; }
    // The unit of `:Quantity(unit)`, never none: `:Quantity(none)` reads as `:Number`.
    internal GesQuantityUnit Unit { get; }
    // The projection of a handle type, such as `View` for `@Drone(:View)`.
    internal string? Projection { get; }
    // The element of a List type, otherwise null.
    internal GesTypeReferenceParts? Element => _element?[0];
    // The bound of a List type, `max n` or with `Exact` `exactly n`; null without one.
    internal long? Max { get; }
    internal bool Exact { get; }

    // The canonical text: built-in units use their canonical symbol, as in `:Quantity(m/s)`; a List type writes its element
    // without spaces inside the parentheses and its bound after one space each, as in `:List(:Actor) max 3`.
    internal string Text => Category switch
    {
        GesTypeReferenceCategory.Handle => Projection is null ? "@" + Name : "@" + Name + "(:" + Projection + ")",
        GesTypeReferenceCategory.List => ":List(" + _element![0].Text + ")" + (Max is { } max ? (Exact ? " exactly " : " max ") + max.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""),
        _ => Name == "Quantity" ? ":Quantity(" + Unit.ToSuffix() + ")" : ":" + Name
    };
}

// Reads the text of a type reference, shared by `parse`, documents and the Runtime's type values.
internal static class GesTypeReferenceText
{
    // List types nest at most as deep as a schema's List types (specs/Schemas.md#source-errors, schema.cycle).
    internal const int MaximumListNesting = 32;
    // A List type's bound is a positive whole number below 10^12, as a schema's maximum.
    private const long MaximumBound = 1_000_000_000_000;

    // The built-in types a type value names; `:Quantity(unit)` takes its unit separately.
    internal static bool IsBuiltInName(string name)
        => name is "Boolean" or "Number" or "Percentage" or "Quantity" or "Vector" or "Point" or "Series" or "Range" or "Message" or "Handler" or "HandlerSet" or "Tag" or
            "Text" or "List" or "Map" or "Dice" or "Bytes" or "Type" or
            "Instant" or "DateTime" or "Date" or "Time" or "YearWeek" or "YearMonth" or "Duration";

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
    // A List type may hold spaces and tabs inside its parentheses and before and after `max` or `exactly`, never a line break.
    internal static GesTypeReferenceParts? Read(string text, ref int position) => Read(text, ref position, 0);

    private static GesTypeReferenceParts? Read(string text, ref int position, int nesting)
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

        if (name == "List" && cursor < text.Length && text[cursor] == '(')
        {
            if (List(text, ref cursor, nesting) is not { } list) return null;
            position = cursor;
            return list;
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

    // A List type from its parenthesis at `cursor`: `(element)`, then optionally `max n` or `exactly n`; moves `cursor` past it.
    private static GesTypeReferenceParts? List(string text, ref int cursor, int nesting)
    {
        if (nesting >= MaximumListNesting) return null;
        var inner = SkipInline(text, cursor + 1);
        if (Read(text, ref inner, nesting + 1) is not { } element) return null;
        inner = SkipInline(text, inner);
        if (inner >= text.Length || text[inner] != ')') return null;
        var end = inner + 1;
        var keyword = SkipInline(text, end);
        var word = keyword;
        while (word < text.Length && GesText.IsAsciiLetter(text[word])) word++;
        var bound = text.Substring(keyword, word - keyword);
        if (keyword == end || bound is not ("max" or "exactly") || word < text.Length && IsNameCharacter(text[word]))
        {
            cursor = end;
            return new GesTypeReferenceParts(element, null, false);
        }

        var digits = SkipInline(text, word);
        if (digits == word) return null;
        var last = digits;
        long max = 0;
        while (last < text.Length && GesText.IsAsciiDigit(text[last]))
        {
            max = max * 10 + (text[last] - '0');
            if (max >= MaximumBound) return null;
            last++;
        }

        // A positive decimal integer without a leading zero that ends the reference.
        if (last == digits || text[digits] == '0' || last < text.Length && (IsNameCharacter(text[last]) || text[last] == '.')) return null;
        cursor = last;
        return new GesTypeReferenceParts(element, max, bound == "exactly");
    }

    private static int SkipInline(string text, int position)
    {
        while (position < text.Length && text[position] is ' ' or '\t') position++;
        return position;
    }

    private static bool IsNameCharacter(char c) => GesText.IsAsciiLetter(c) || GesText.IsAsciiDigit(c) || c == '_';

    private static string? ReadName(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && (GesText.IsAsciiLetter(text[position]) || GesText.IsAsciiDigit(text[position]) || text[position] == '_')) position++;
        return position == start ? null : text.Substring(start, position - start);
    }
}
