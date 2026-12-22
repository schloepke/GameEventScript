// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime;

namespace GameEventScript.Api;

/// <summary>
/// Checked delivery tags: normalized, unique and in first-occurrence order (specs/PublicApi.md#message-tags). The tags are
/// checked once, when they are created, so a message built or derived with them never checks them again. Immutable and
/// reusable for any number of messages.
/// </summary>
public sealed class GesMessageTags : IReadOnlyList<string>, IEquatable<GesMessageTags>
{
    // The normalized, unique names with their words. Messages share the whole instance as their tag list.
    private readonly GesTagName[] _tags;

    private GesMessageTags(GesTagName[] tags) => _tags = tags;

    /// <summary>
    /// Gets the shared instance without tags.
    /// </summary>
    public static GesMessageTags Empty { get; } = new(Array.Empty<GesTagName>());

    /// <summary>
    /// Checks and normalizes tags as <see cref="GameEventScriptMessage.WithTags(IEnumerable{string})"/> does: a leading <c>#</c> and
    /// surrounding ASCII whitespace are removed, empty tags are skipped, and a repeated tag keeps its first occurrence.
    /// </summary>
    /// <param name="tags">The tag names or tag literals with a leading <c>#</c>; <see langword="null"/> yields <see cref="Empty"/>.</param>
    /// <returns>The checked tags, or <see cref="Empty"/> when none remain.</returns>
    /// <exception cref="ArgumentException">A tag is not valid Unicode or, after normalization, not a portable lowercase tag name.</exception>
    public static GesMessageTags Create(IEnumerable<string>? tags)
    {
        switch (tags)
        {
            case null: return Empty;
            case GesMessageTags checkedTags: return checkedTags;
            case string[] texts:
            {
                var builder = new Builder(texts.Length);
                foreach (var tag in texts) builder.Add(tag);
                return builder.ToTags();
            }
            case IReadOnlyList<string> texts:
            {
                // By index: the enumerator of an array or list would allocate.
                var count = texts.Count;
                if (count == 0) return Empty;
                var builder = new Builder(count);
                for (var index = 0; index < count; index++) builder.Add(texts[index]);
                return builder.ToTags();
            }
            default:
            {
                var builder = new Builder(tags is ICollection<string> collection ? collection.Count : 4);
                foreach (var tag in tags) builder.Add(tag);
                return builder.ToTags();
            }
        }
    }

    /// <summary>
    /// Checks and normalizes tags as <see cref="Create(IEnumerable{string})"/> does.
    /// </summary>
    /// <param name="tags">The tag names or tag literals with a leading <c>#</c>.</param>
    /// <returns>The checked tags, or <see cref="Empty"/> when none remain.</returns>
    /// <exception cref="ArgumentException">A tag is not valid Unicode or, after normalization, not a portable lowercase tag name.</exception>
    public static GesMessageTags Create(params string[] tags) => Create((IEnumerable<string>?)tags);

    /// <summary>
    /// Takes tag names, which are already checked; a repeated name keeps its first occurrence, and a default value is skipped.
    /// </summary>
    /// <param name="first">The first tag name.</param>
    /// <param name="others">The further tag names in order.</param>
    /// <returns>The tags, or <see cref="Empty"/> when none remain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="others"/> is <see langword="null"/>.</exception>
    public static GesMessageTags Create(GesTagName first, params GesTagName[] others)
    {
        if (others is null) throw new ArgumentNullException(nameof(others));
        var builder = new Builder(others.Length + 1);
        builder.Add(first);
        foreach (var tag in others) builder.Add(tag);
        return builder.ToTags();
    }

    /// <summary>
    /// Takes the tags of a message, which are already checked, without checking or copying them.
    /// </summary>
    /// <param name="message">The message whose tags to take.</param>
    /// <returns>The message's tags in their order, or <see cref="Empty"/> when it has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.</exception>
    public static GesMessageTags Of(GameEventScriptMessage message)
    {
        if (message is null) throw new ArgumentNullException(nameof(message));
        return message.CheckedTags;
    }

    /// <summary>
    /// Gets the number of tags.
    /// </summary>
    public int Count => _tags.Length;

    /// <summary>
    /// Gets the normalized tag name, without a leading <c>#</c>, at <paramref name="index"/>.
    /// </summary>
    /// <param name="index">The zero-based index; it must be nonnegative and less than <see cref="Count"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside the tags.</exception>
    public string this[int index] => (uint)index < (uint)_tags.Length ? _tags[index].Text : throw new ArgumentOutOfRangeException(nameof(index));

    // The names with their words.
    internal ReadOnlySpan<GesTagName> Names => _tags;

    /// <summary>
    /// Returns an enumerator over the tag names in order.
    /// </summary>
    /// <returns>An enumerator that does not copy the tags.</returns>
    public IEnumerator<string> GetEnumerator()
    {
        for (var index = 0; index < _tags.Length; index++) yield return _tags[index].Text;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Compares the tag names in order, ordinally, as message equality compares tags.
    /// </summary>
    /// <param name="other">The tags to compare with.</param>
    /// <returns><see langword="true"/> when both hold the same tags in the same order.</returns>
    public bool Equals(GesMessageTags? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_tags.Length != other._tags.Length) return false;
        for (var index = 0; index < _tags.Length; index++) if (!_tags[index].Equals(other._tags[index])) return false;
        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GesMessageTags other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var tag in _tags) hash.Add(tag.GetHashCode());

        return hash.ToHashCode();
    }

    /// <summary>
    /// Formats the tags as tag literals separated by <c>, </c>, for example <c>#radio, #urgent</c>.
    /// </summary>
    /// <returns>The formatted tags, or an empty string when there are none.</returns>
    public override string ToString()
    {
        var builder = new StringBuilder();
        for (var index = 0; index < _tags.Length; index++)
        {
            if (index > 0) builder.Append(", ");
            builder.Append('#').Append(_tags[index].Text);
        }

        return builder.ToString();
    }

    // Whether one of the tags is the name; the default name is none.
    internal bool Contains(in GesTagName tag) => Contains(_tags, in tag);

    private static bool Contains(ReadOnlySpan<GesTagName> tags, in GesTagName tag)
    {
        var word = tag.Word;
        for (var index = 0; index < tags.Length; index++)
        {
            if (tags[index].Word == word && (GesNameWord.IsPacked(word) || string.Equals(tags[index].Text, tag.Text, StringComparison.Ordinal))) return true;
        }

        return false;
    }

    // These tags followed by the further ones of tags, in first-occurrence order; one of the two instances itself when the
    // other adds nothing.
    internal GesMessageTags Merge(GesMessageTags tags)
    {
        if (_tags.Length == 0) return tags;
        var added = 0;
        foreach (ref readonly var tag in tags.Names) if (!Contains(in tag)) added++;
        if (added == 0) return this;
        var merged = new GesTagName[_tags.Length + added];
        Array.Copy(_tags, merged, _tags.Length);
        var count = _tags.Length;
        foreach (ref readonly var tag in tags.Names) if (!Contains(in tag)) merged[count++] = tag;
        return new GesMessageTags(merged);
    }

    // Collects checked, unique tags; ToTags hands its array over.
    internal struct Builder
    {
        private GesTagName[] _names;
        private int _count;

        internal Builder(int capacity)
        {
            _names = capacity <= 0 ? [] : new GesTagName[capacity];
            _count = 0;
        }

        // Checks and normalizes a tag as given; an empty or repeated one is skipped.
        internal void Add(string? tag)
        {
            if (tag is null) return;
            if (!GesNameWord.IsTag(tag, out var word))
            {
                var name = GameEventScriptMessage.CheckTagName(tag, out word);
                if (name.Length == 0) return;
                tag = name.ToString();
            }

            Add(new GesTagName(tag, word));
        }

        // Adds a checked tag; the default name or a repeated one is skipped.
        internal void Add(GesTagName tag)
        {
            if (tag.Text.Length == 0 || Contains(_names.AsSpan(0, _count), in tag)) return;
            if (_count == _names.Length) Array.Resize(ref _names, _count == 0 ? 4 : _count << 1);
            _names[_count++] = tag;
        }

        internal GesMessageTags ToTags()
        {
            if (_count == 0) return Empty;
            if (_count != _names.Length) Array.Resize(ref _names, _count);
            return new GesMessageTags(_names);
        }
    }
}
