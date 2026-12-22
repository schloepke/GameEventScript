// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// A checked tag name, for native code that uses the same tag again and again (specs/PublicApi.md#tag-names). The text is
/// checked once, when the name is created; <see cref="Runtime.Values.GesValue.GesTag(GesTagName)"/>,
/// <see cref="GesMessageTags.Create(GesTagName, GesTagName[])"/>, <see cref="GameEventScriptHost.Wants(string, GesTagName)"/> and
/// <see cref="GameEventScriptMessage.HasTag(GesTagName)"/> take it without checking or allocating again.
/// </summary>
/// <remarks>
/// Names are equal by their text and ordered by it, as Tag values are. The type is immutable and may be shared between
/// threads; a <see langword="static"/> <see langword="readonly"/> field is its usual place. The default value names no tag: its
/// <see cref="Text"/> is empty, and it is refused or skipped as an empty tag text is.
/// </remarks>
public readonly struct GesTagName : IEquatable<GesTagName>, IComparable<GesTagName>
{
    private readonly string? _text;
    private readonly ulong _word;

    /// <summary>
    /// Checks a tag name.
    /// </summary>
    /// <param name="text">The name without the leading <c>#</c>: an ASCII lowercase letter followed by ASCII letters or digits.</param>
    /// <exception cref="ArgumentException"><paramref name="text"/> is <see langword="null"/>, empty or violates the tag name grammar.</exception>
    public GesTagName(string text)
    {
        if (text is null || !GesNameWord.IsTag(text, out var word))
            throw new ArgumentException("Tag names must use the portable lowercase ASCII name grammar.", nameof(text));
        _text = text;
        _word = word;
    }

    // A text already checked, with its word.
    internal GesTagName(string text, ulong word)
    {
        _text = text;
        _word = word;
    }

    /// <summary>
    /// Gets the name without the leading <c>#</c>; empty for the default value.
    /// </summary>
    public string Text => _text ?? string.Empty;

    // The word of the text (GesNameWord); None for the default value.
    internal ulong Word => _word;

    /// <summary>
    /// Compares the texts ordinally.
    /// </summary>
    /// <param name="other">The name to compare with.</param>
    /// <returns><see langword="true"/> when both have the same text.</returns>
    public bool Equals(GesTagName other)
        => _word == other._word && (GesNameWord.IsPacked(_word) || string.Equals(_text, other._text, StringComparison.Ordinal));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GesTagName other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
        => _word.GetHashCode();

    /// <summary>
    /// Orders names by their text, as Tag values are ordered.
    /// </summary>
    /// <param name="other">The name to compare with.</param>
    /// <returns>A negative number, zero or a positive number when this name comes before, equals or comes after <paramref name="other"/>.</returns>
    public int CompareTo(GesTagName other)
        => GesNameWord.IsPacked(_word) && GesNameWord.IsPacked(other._word) ? _word.CompareTo(other._word) : GesText.CompareScalarOrdinal(Text, other.Text);

    /// <summary>
    /// Compares two names for the same text.
    /// </summary>
    /// <param name="left">The first name.</param>
    /// <param name="right">The second name.</param>
    /// <returns><see langword="true"/> when both have the same text.</returns>
    public static bool operator ==(GesTagName left, GesTagName right) => left.Equals(right);

    /// <summary>
    /// Compares two names for different texts.
    /// </summary>
    /// <param name="left">The first name.</param>
    /// <param name="right">The second name.</param>
    /// <returns><see langword="true"/> when the texts differ.</returns>
    public static bool operator !=(GesTagName left, GesTagName right) => !left.Equals(right);

    /// <summary>
    /// Formats the name as a tag literal, for example <c>#tracked</c>.
    /// </summary>
    /// <returns>The name with a leading <c>#</c>; empty for the default value.</returns>
    public override string ToString() => _text is null ? string.Empty : "#" + _text;
}
