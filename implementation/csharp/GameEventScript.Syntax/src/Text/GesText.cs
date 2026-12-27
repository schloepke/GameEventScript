// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Syntax;

/// <summary>
/// Implements the language-level text rules without depending on platform Unicode
/// classification or native string indexing semantics.
/// </summary>
internal static class GesText
{
    internal static IComparer<string> ScalarComparer { get; } = new ScalarOrdinalComparer();

    internal static bool IsAsciiLower(char value) => value is >= 'a' and <= 'z';
    internal static bool IsAsciiUpper(char value) => value is >= 'A' and <= 'Z';
    internal static bool IsAsciiLetter(char value) => IsAsciiLower(value) || IsAsciiUpper(value);
    internal static bool IsAsciiDigit(char value) => value is >= '0' and <= '9';
    internal static bool IsInlineWhitespace(char value) => value is ' ' or '\t';
    internal static bool IsLineBreak(char value) => value is '\r' or '\n';
    internal static bool IsTokenWhitespace(char value) => IsInlineWhitespace(value) || IsLineBreak(value);

    internal static string PrepareSource(string value, string parameterName)
    {
        RequireValidUnicode(value, parameterName);
        return value.Length > 0 && value[0] == '\uFEFF' ? value[1..] : value;
    }

    internal static void RequireValidUnicode(string value, string parameterName)
    {
        var invalidOffset = GetInvalidUtf16Offset(value);
        if (invalidOffset >= 0)
        {
            throw new ArgumentException(
                $"Text must contain only valid Unicode scalar values; invalid UTF-16 at offset {invalidOffset}.",
                parameterName);
        }
    }

    internal static int GetInvalidUtf16Offset(string value)
    {
        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];
            if (char.IsHighSurrogate(current))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1])) return index;
                index++;
                continue;
            }

            if (char.IsLowSurrogate(current)) return index;
        }

        return -1;
    }

    internal static string TrimAsciiWhitespace(string value)
    {
        var start = 0;
        while (start < value.Length && IsInlineWhitespace(value[start])) start++;
        var end = value.Length;
        while (end > start && IsInlineWhitespace(value[end - 1])) end--;
        return start == 0 && end == value.Length ? value : value[start..end];
    }

    internal static bool IsMessageName(string value)
        => IsUpperName(value);

    internal static bool IsIdentifier(string value)
        => IsVariableName(value);

    internal static bool IsVariableName(string value)
        => IsLowerName(value, allowSubscript: true);

    internal static bool IsCallableName(string value)
        => IsLowerName(value, allowSubscript: false);

    // An extension namespace: one or more callable names joined by dots, such as `navigation.core`.
    internal static bool IsExtensionNamespace(string value)
    {
        foreach (var segment in value.Split('.'))
            if (!IsCallableName(segment)) return false;
        return true;
    }

    internal static bool IsArgumentLabel(string value)
        => IsLowerName(value, allowSubscript: false);

    internal static bool IsFieldName(string value)
        => IsLowerName(value, allowSubscript: false);

    internal static bool IsConstantName(string value)
        => IsLowerName(value, allowSubscript: false);

    internal static bool IsTagName(string value)
        => IsLowerName(value, allowSubscript: false);

    // A copy of IsLowerName without subscripts for spans: routing the string rules through a span form measurably slowed
    // the hot field-name checks of external values.
    internal static bool IsTagName(ReadOnlySpan<char> value)
    {
        if (value.Length == 0 || !IsAsciiLower(value[0])) return false;
        for (var index = 1; index < value.Length; index++)
            if (!IsAsciiLetter(value[index]) && !IsAsciiDigit(value[index])) return false;
        return true;
    }

    // Field and tag names share one grammar.
    internal static bool IsFieldName(ReadOnlySpan<char> value) => IsTagName(value);

    internal static ReadOnlySpan<char> TrimAsciiWhitespace(ReadOnlySpan<char> value)
    {
        var start = 0;
        while (start < value.Length && IsInlineWhitespace(value[start])) start++;
        var end = value.Length;
        while (end > start && IsInlineWhitespace(value[end - 1])) end--;
        return value[start..end];
    }

    internal static bool IsTagValue(string value)
        => IsLowerName(value, allowSubscript: false);

    internal static bool IsTypeName(string value)
        => IsUpperName(value);

    // The canonical name of a source type name without its colon; built-in types are lowercase, such as `number`.
    internal static string CanonicalTypeName(string typeName) => typeName switch
    {
        "Record" => "record",
        "Nothing" => "nothing",
        "Boolean" => "boolean",
        "Number" => "number",
        "Percentage" => "percentage",
        "Vector" => "vector",
        "Point" => "point",
        "Series" => "series",
        "Range" => "range",
        "Message" => "message",
        "Handler" => "handler",
        "Type" => "type",
        "HandlerSet" => "handlerSet",
        "Failure" => "failure",
        "Tag" => "tag",
        "Text" => "text",
        "List" => "list",
        "Map" => "map",
        "Dice" => "dice",
        "Bytes" => "bytes",
        "Instant" => "instant",
        "DateTime" => "dateTime",
        "Date" => "date",
        "Time" => "time",
        "YearWeek" => "yearWeek",
        "YearMonth" => "yearMonth",
        "Duration" => "duration",
        _ => typeName
    };

    // The built-in endpoints a handler may name instead of a message.
    internal static bool IsSystemEndpointName(string value) => value is "initialization" or "undeliverable";

    internal static bool IsModuleName(string value)
    {
        if (value.Length == 0) return false;
        var segmentStart = 0;
        for (var index = 0; index <= value.Length; index++)
        {
            if (index < value.Length && value[index] != '.') continue;
            if (!IsModuleSegment(value, segmentStart, index)) return false;
            segmentStart = index + 1;
        }

        return true;
    }

    internal static bool EqualsAsciiIgnoreCase(string left, string right)
    {
        if (left.Length != right.Length) return false;
        for (var index = 0; index < left.Length; index++)
        {
            var leftValue = left[index];
            var rightValue = right[index];
            if (leftValue == rightValue) continue;
            if (leftValue is >= 'A' and <= 'Z') leftValue = (char)(leftValue + ('a' - 'A'));
            if (rightValue is >= 'A' and <= 'Z') rightValue = (char)(rightValue + ('a' - 'A'));
            if (leftValue != rightValue) return false;
        }

        return true;
    }

    private static bool IsLowerName(string value, bool allowSubscript)
    {
        if (value.Length == 0 || !IsAsciiLower(value[0])) return false;
        var index = 1;
        while (index < value.Length && (IsAsciiLetter(value[index]) || IsAsciiDigit(value[index]))) index++;
        if (index == value.Length) return true;
        if (!allowSubscript || value[index++] != '_' || index == value.Length) return false;
        if (value[index] == '0') return index + 1 == value.Length;
        if (value[index] is < '1' or > '9') return false;
        for (index++; index < value.Length; index++)
            if (!IsAsciiDigit(value[index])) return false;
        return true;
    }

    // Segments that each start uppercase, joined by single underscores.
    private static bool IsUpperName(string value)
    {
        var atSegmentStart = true;
        foreach (var c in value)
        {
            if (atSegmentStart)
            {
                if (!IsAsciiUpper(c)) return false;
                atSegmentStart = false;
            }
            else if (c == '_') atSegmentStart = true;
            else if (!IsAsciiLetter(c) && !IsAsciiDigit(c)) return false;
        }
        return !atSegmentStart;
    }

    // The end of an uppercase name, from the end of its first segment. Any other `_` is not part of the name.
    internal static int UpperNameEnd(string text, int position)
    {
        while (position + 1 < text.Length && text[position] == '_' && IsAsciiUpper(text[position + 1]))
        {
            position += 2;
            while (position < text.Length && (IsAsciiLetter(text[position]) || IsAsciiDigit(text[position]))) position++;
        }
        return position;
    }

    // The end of a handle type's projection `(:Name)` directly at position, or position when none follows.
    internal static int HandleProjectionEnd(string text, int position)
    {
        if (position + 3 >= text.Length || text[position] != '(' || text[position + 1] != ':' || !IsAsciiUpper(text[position + 2])) return position;
        var end = position + 3;
        while (end < text.Length && (IsAsciiLetter(text[end]) || IsAsciiDigit(text[end]))) end++;
        end = UpperNameEnd(text, end);
        return end < text.Length && text[end] == ')' ? end + 1 : position;
    }

    private static bool IsModuleSegment(string value, int start, int end)
    {
        if (start >= end || !IsAsciiLower(value[start])) return false;
        for (var index = start + 1; index < end; index++)
            if (!IsAsciiLower(value[index]) && !IsAsciiDigit(value[index])) return false;
        return true;
    }

    internal static int CountScalars(string value)
    {
        var count = value.Length;
        for (var index = 0; index < value.Length; index++)
        {
            if (!char.IsHighSurrogate(value[index])) continue;
            count--;
            index++;
        }

        return count;
    }

    internal static int ScalarUtf16LengthAt(string value, int utf16Offset)
        => char.IsHighSurrogate(value[utf16Offset]) ? 2 : 1;

    internal static string ScalarAtUtf16Offset(string value, int utf16Offset)
        => value.Substring(utf16Offset, ScalarUtf16LengthAt(value, utf16Offset));

    internal static string? ScalarAt(string value, long zeroBasedScalarIndex)
    {
        if (zeroBasedScalarIndex < 0) return null;
        long scalarIndex = 0;
        for (var utf16Offset = 0; utf16Offset < value.Length;)
        {
            if (scalarIndex == zeroBasedScalarIndex) return ScalarAtUtf16Offset(value, utf16Offset);
            scalarIndex++;
            utf16Offset += ScalarUtf16LengthAt(value, utf16Offset);
        }

        return null;
    }

    internal static int Utf16OffsetForScalarOffset(string value, int start, int end, int scalarOffset)
    {
        var utf16Offset = start;
        for (var index = 0; index < scalarOffset && utf16Offset < end; index++)
            utf16Offset += ScalarUtf16LengthAt(value, utf16Offset);
        return utf16Offset > end ? end : utf16Offset;
    }

    // Orders text by Unicode scalar value (specs/Semantics/Determinism.md#text-order). UTF-16 order agrees with it except
    // where a surrogate (a scalar above U+FFFF) meets U+E000..U+FFFF at the first difference, so the units are compared
    // as they are and only the first differing pair is lifted when both are at least U+D800: surrogates move above
    // U+FFFF, U+E000..U+FFFF below them. A lone surrogate of an invalid lookup key orders by its unit among the
    // surrogates, after every BMP scalar; it equals no valid key.
    internal static int CompareScalarOrdinal(string? left, string? right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left is null) return -1;
        if (right is null) return 1;

        var length = left.Length < right.Length ? left.Length : right.Length;
        var index = 0;
        if (length >= 8)
        {
            // Longer texts compare four units at a time while they match; shorter ones are faster unit by unit.
            var leftWords = System.Runtime.InteropServices.MemoryMarshal.Cast<char, ulong>(left.AsSpan(0, length));
            var rightWords = System.Runtime.InteropServices.MemoryMarshal.Cast<char, ulong>(right.AsSpan(0, length));
            var word = 0;
            while (word < leftWords.Length && leftWords[word] == rightWords[word]) word++;
            index = word << 2;
        }

        while (index < length && left[index] == right[index]) index++;
        if (index == length) return left.Length - right.Length;
        int leftUnit = left[index];
        int rightUnit = right[index];
        if (leftUnit >= 0xD800 && rightUnit >= 0xD800)
        {
            leftUnit = leftUnit >= 0xE000 ? leftUnit - 0x800 : leftUnit + 0x2000;
            rightUnit = rightUnit >= 0xE000 ? rightUnit - 0x800 : rightUnit + 0x2000;
        }

        return leftUnit - rightUnit;
    }

    private sealed class ScalarOrdinalComparer : IComparer<string>
    {
        public int Compare(string? left, string? right) => CompareScalarOrdinal(left, right);
    }
}
