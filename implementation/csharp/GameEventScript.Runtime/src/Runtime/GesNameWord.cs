// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime;

/// <summary>
/// A short name of ASCII letters and digits packed into one integer: 6 bits per character, codes 1 to 62 in ASCII order,
/// left aligned in 60 bits. Two packed names are equal, and ordered, exactly as their words are. A word is an internal
/// speedup in every port: it never reaches bytes, text, an order or a result, and native code never sees it.
/// </summary>
internal static class GesNameWord
{
    /// <summary>The word of a text without one: empty, longer than <see cref="MaxLength"/> or with another character.</summary>
    internal const ulong None = 0;

    /// <summary>The most characters a word holds.</summary>
    internal const int MaxLength = 10;

    private const int FirstShift = 54;
    private const ulong FirstLowercaseCode = 37;
    private const ulong HashFactor = 0x9E3779B97F4A7C15;
    private const ulong HashMark = 1UL << 63;

    // The code of each ASCII character: digits 1 to 10, uppercase letters 11 to 36, lowercase letters 37 to 62, others 0.
    private static ReadOnlySpan<byte> Codes =>
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 0, 0, 0, 0, 0, 0,
        0, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 0, 0, 0, 0, 0,
        0, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 0, 0, 0, 0, 0
    ];

    /// <summary>Packs a name, or returns <see cref="None"/> for a text that has no word.</summary>
    internal static ulong Pack(ReadOnlySpan<char> text)
    {
        if ((uint)(text.Length - 1) >= MaxLength) return None;
        var codes = Codes;
        ulong word = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character >= codes.Length) return None;
            var code = codes[character];
            if (code == 0) return None;
            word = word << 6 | code;
        }

        return word << 6 * (MaxLength - text.Length);
    }

    /// <summary>
    /// Whether a text is a tag name, with its word: the packed name up to <see cref="MaxLength"/> characters, otherwise a hash
    /// with the top bit set, which only two different names can share; <see cref="None"/> for another text.
    /// </summary>
    internal static bool IsTag(ReadOnlySpan<char> text, out ulong word)
    {
        if (text.Length <= MaxLength)
        {
            word = Pack(text);
            if (word >> FirstShift >= FirstLowercaseCode) return true;
            word = None;
            return false;
        }

        word = None;
        var codes = Codes;
        var first = Pack(text[..MaxLength]);
        if (first >> FirstShift < FirstLowercaseCode) return false;
        // The shifts keep the last ten characters, so names of up to 20 characters take part completely.
        var last = first;
        for (var index = MaxLength; index < text.Length; index++)
        {
            var character = text[index];
            if (character >= codes.Length) return false;
            var code = codes[character];
            if (code == 0) return false;
            last = last << 6 | code;
        }

        word = first * HashFactor ^ last | HashMark;
        return true;
    }

    /// <summary>Whether a word is a packed name, so that equal words mean equal texts and words order as the texts do.</summary>
    internal static bool IsPacked(ulong word) => (long)word > 0;
}
