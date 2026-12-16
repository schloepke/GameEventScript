// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace GameEventScript.Api;

/// <summary>
/// Checked delivery tags: normalized, unique and in first-occurrence order (specs/PublicApi.md#message-tags). The tags are
/// checked once, when they are created, so a message built or derived with them never checks them again. Immutable and
/// reusable for any number of messages.
/// </summary>
public sealed class GesMessageTags : IReadOnlyList<string>, IEquatable<GesMessageTags>
{
    // Normalized, unique and immutable: a frozen array, or the tag view of a message.
    private readonly IReadOnlyList<string> _tags;

    private GesMessageTags(IReadOnlyList<string> tags) => _tags = tags;

    /// <summary>
    /// Gets the shared instance without tags.
    /// </summary>
    public static GesMessageTags Empty { get; } = new(Array.Empty<string>());

    /// <summary>
    /// Checks and normalizes tags as <see cref="GameEventScriptMessage.WithTags(IEnumerable{string})"/> does: a leading <c>#</c> and
    /// surrounding ASCII whitespace are removed, empty tags are skipped, and a repeated tag keeps its first occurrence.
    /// </summary>
    /// <param name="tags">The tag names or tag literals with a leading <c>#</c>; <see langword="null"/> yields <see cref="Empty"/>.</param>
    /// <returns>The checked tags, or <see cref="Empty"/> when none remain.</returns>
    /// <exception cref="ArgumentException">A tag is not valid Unicode or, after normalization, not a portable lowercase tag name.</exception>
    public static GesMessageTags Create(IEnumerable<string>? tags)
    {
        var normalized = GameEventScriptMessage.NormalizeTags(tags);
        return normalized.Count == 0 ? Empty : new GesMessageTags(normalized);
    }

    /// <summary>
    /// Checks and normalizes tags as <see cref="Create(IEnumerable{string})"/> does.
    /// </summary>
    /// <param name="tags">The tag names or tag literals with a leading <c>#</c>.</param>
    /// <returns>The checked tags, or <see cref="Empty"/> when none remain.</returns>
    /// <exception cref="ArgumentException">A tag is not valid Unicode or, after normalization, not a portable lowercase tag name.</exception>
    public static GesMessageTags Create(params string[] tags) => Create((IEnumerable<string>?)tags);

    /// <summary>
    /// Takes the tags of a message, which are already checked, without checking or copying them.
    /// </summary>
    /// <param name="message">The message whose tags to take.</param>
    /// <returns>The message's tags in their order, or <see cref="Empty"/> when it has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public static GesMessageTags Of(GameEventScriptMessage message)
    {
        if (message is null) throw new ArgumentNullException(nameof(message));
        return message.Tags.Count == 0 ? Empty : new GesMessageTags(message.Tags);
    }

    /// <summary>
    /// Gets the number of tags.
    /// </summary>
    public int Count => _tags.Count;

    /// <summary>
    /// Gets the normalized tag name, without a leading <c>#</c>, at <paramref name="index"/>.
    /// </summary>
    /// <param name="index">The zero-based index; it must be nonnegative and less than <see cref="Count"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the tags.</exception>
    public string this[int index] => (uint)index < (uint)_tags.Count ? _tags[index] : throw new ArgumentOutOfRangeException(nameof(index));

    // The immutable list a message shares instead of copying it.
    internal IReadOnlyList<string> List => _tags;

    /// <summary>
    /// Returns an enumerator over the tag names in order.
    /// </summary>
    /// <returns>An enumerator that does not copy the tags.</returns>
    public IEnumerator<string> GetEnumerator() => _tags.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Compares the tag names in order, ordinally, as message equality compares tags.
    /// </summary>
    /// <param name="other">The tags to compare with.</param>
    /// <returns><see langword="true"/> when both hold the same tags in the same order.</returns>
    public bool Equals(GesMessageTags? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other) || ReferenceEquals(_tags, other._tags)) return true;
        if (_tags.Count != other._tags.Count) return false;
        for (var index = 0; index < _tags.Count; index++)
        {
            if (!string.Equals(_tags[index], other._tags[index], StringComparison.Ordinal)) return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GesMessageTags other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        for (var index = 0; index < _tags.Count; index++)
        {
            hash.Add(_tags[index], StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// Formats the tags as tag literals separated by <c>, </c>, for example <c>#radio, #urgent</c>.
    /// </summary>
    /// <returns>The formatted tags, or an empty string when there are none.</returns>
    public override string ToString()
    {
        var builder = new StringBuilder();
        for (var index = 0; index < _tags.Count; index++)
        {
            if (index > 0) builder.Append(", ");
            builder.Append('#').Append(_tags[index]);
        }

        return builder.ToString();
    }
}
