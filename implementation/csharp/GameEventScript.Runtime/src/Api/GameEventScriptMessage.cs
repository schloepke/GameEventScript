// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// Represents a message used within the Game Event Script system.
/// This message serves as a fundamental unit for communication, allowing for
/// event-driven execution between components, scripts, and handlers.
/// </summary>
/// <remarks>
/// A GameEventScriptMessage encapsulates a message name and an optional set
/// of named arguments. Additionally, it generates a unique signature ID for
/// efficient message identification and dispatch during runtime.
/// </remarks>
public sealed partial class GameEventScriptMessage : IEquatable<GameEventScriptMessage>
{
    /// <summary>
    /// Creates a new instance of <see cref="GameEventScriptMessage"/> using the specified name and arguments.
    /// This method facilitates the construction of a message containing the provided name and its associated
    /// arguments, allowing events to be parameterized and passed within the Game Event Script system.
    /// </summary>
    /// <param name="name">The name of the message. This is used to identify the message within the system. A system endpoint throws <see cref="ArgumentException"/>, as only the host uses those names.</param>
    /// <param name="arguments">The ordered argument pairs. Their order is part of the message signature.</param>
    /// <returns>Returns a <see cref="GameEventScriptMessage"/> object encapsulating the specified name and arguments.</returns>
    public static GameEventScriptMessage Create(string name, IReadOnlyList<GesMessageArgument>? arguments) => new(name, GesMessageArguments.Create(arguments));

    /// <summary>
    /// Creates a message without arguments.
    /// </summary>
    /// <param name="name">The message name. A system endpoint throws <see cref="ArgumentException"/>, as only the host uses those names.</param>
    /// <returns>A new message instance.</returns>
    public static GameEventScriptMessage Create(string name) => new(name, GesMessageArguments.Empty);

    /// <summary>
    /// Creates a new message with the provided arguments and delivery tags. Tags are metadata and are not part of the message signature.
    /// </summary>
    /// <param name="name">The message name. A system endpoint throws <see cref="ArgumentException"/>, as only the host uses those names.</param>
    /// <param name="arguments">The ordered message arguments.</param>
    /// <param name="tags">Delivery tags associated with the message.</param>
    /// <returns>A new message instance.</returns>
    public static GameEventScriptMessage Create(string name, IReadOnlyList<GesMessageArgument>? arguments, IEnumerable<string>? tags) => new(name, GesMessageArguments.Create(arguments), tags);

    /// <summary>
    /// Gets the name of the message associated with the GameEventScriptMessage instance.
    /// This name serves as a key identifier for the message, which is normalized to ensure
    /// a consistent format and allow for accurate handling and comparison within the
    /// Game Event Script system.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Represents the named arguments associated with a Game Event Script message.
    /// This property holds a collection of key-value pairs where keys are argument names
    /// and values are their corresponding data. It provides access to additional contextual
    /// information required to process the message during event-driven execution.
    /// </summary>
    /// <remarks>
    /// If no arguments are provided, this property defaults to an empty collection.
    /// The arguments are immutable and are used to construct the message's unique
    /// signature for identification and dispatch purposes.
    /// </remarks>
    public GesMessageArguments Arguments { get; }

    /// <summary>
    /// Gets an immutable view of the normalized delivery tags associated with this message. Tags do not affect the message signature.
    /// </summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>
    /// Represents a unique identifier for the signature of a <see cref="GameEventScriptMessage"/>.
    /// The value is derived from the normalized name of the message and its associated arguments,
    /// allowing for precise matching and routing within the game event script system.
    /// </summary>
    public string SignatureId { get; }

    /// <summary>
    /// Returns a string representation of the current GameEventScriptMessage instance.
    /// This representation includes the message name and, if present, its associated arguments.
    /// </summary>
    /// <returns>A string that represents the current GameEventScriptMessage instance.</returns>
    public override string ToString()
    {
        var message = Arguments.Count == 0 ? Name : $"{Name}({Arguments})";
        if (Tags.Count == 0)
        {
            return message;
        }

        var builder = new StringBuilder(message);
        builder.Append(" with ");
        for (var index = 0; index < Tags.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append('#').Append(Tags[index]);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Determines whether the message has the specified normalized delivery tag.
    /// </summary>
    /// <param name="tag">The normalized tag name or a tag literal using a leading '#'.</param>
    /// <returns><c>true</c> when the tag is present; otherwise <c>false</c>.</returns>
    public bool HasTag(string tag)
    {
        var normalized = NormalizeTagName(tag);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        for (var index = 0; index < Tags.Count; index++)
        {
            if (string.Equals(Tags[index], normalized, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool Equals(GameEventScriptMessage? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (!string.Equals(SignatureId, other.SignatureId, StringComparison.Ordinal)) return false;
        if (Tags.Count != other.Tags.Count) return false;
        for (var index = 0; index < Tags.Count; index++)
        {
            if (!string.Equals(Tags[index], other.Tags[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (Arguments.Count != other.Arguments.Count) return false;

        for (var index = 0; index < Arguments.Count; index++)
        {
            ref readonly var left = ref Arguments.VmValueAt(index);
            ref readonly var right = ref other.Arguments.VmValueAt(index);
            if (!left.EqualsValue(in right))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
        => obj is GameEventScriptMessage other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SignatureId, StringComparer.Ordinal);
        for (var index = 0; index < Arguments.Count; index++)
        {
            hash.Add(Arguments.VmValueAt(index).GetValueHashCode());
        }

        for (var index = 0; index < Tags.Count; index++)
        {
            hash.Add(Tags[index], StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// Creates a copy of this message with the provided delivery tags merged into the existing tag set.
    /// </summary>
    /// <param name="tags">The normalized tag names or tag literals using a leading '#'.</param>
    /// <returns>A message copy with the merged tags.</returns>
    public GameEventScriptMessage WithTags(IEnumerable<string>? tags) => new(Name, Arguments, SignatureId, MergeTags(Tags, tags));

    /// <summary>
    /// Creates a copy of this message with the provided delivery tags merged into the existing tag set.
    /// </summary>
    /// <param name="tags">The normalized tag names or tag literals using a leading '#'.</param>
    /// <returns>A message copy with the merged tags.</returns>
    public GameEventScriptMessage WithTags(params string[] tags) => WithTags((IEnumerable<string>?)tags);

    /// <summary>
    /// Creates a message with already checked delivery tags merged into the existing tags in first-occurrence order. The tags are
    /// not checked again; only repeated tags are skipped.
    /// </summary>
    /// <param name="tags">The checked tags to add.</param>
    /// <returns>A message with the merged tags; this message itself when every tag is already present.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tags"/> is <see langword="null"/>.</exception>
    public GameEventScriptMessage WithTags(GesMessageTags tags)
    {
        if (tags is null) throw new ArgumentNullException(nameof(tags));
        var merged = MergeCheckedTags(Tags, tags);
        return ReferenceEquals(merged, Tags) ? this : new GameEventScriptMessage(Name, Arguments, SignatureId, merged);
    }

    /// <summary>
    /// Creates a message with one more argument in front of the existing ones and, optionally, checked delivery tags merged in, as
    /// <see cref="WithTags(GesMessageTags)"/> merges them. Only the new label is checked: it is normalized like the label of a
    /// <see cref="GesMessageArgument"/>, and a named label must differ from every existing label (the positional label <c>_</c> may
    /// repeat). The value is stored as given; the existing labels, values and tags are reused without checking them again. The
    /// result equals, hashes and serializes exactly like the message created with the same name, arguments and tags.
    /// </summary>
    /// <param name="name">The label of the new first argument, or <see langword="null"/> for a positional argument.</param>
    /// <param name="value">The value of the new first argument.</param>
    /// <param name="tags">Checked tags to merge in, or <see langword="null"/> to keep the tags.</param>
    /// <returns>The derived message, for example <c>Sensed(bot, part, contact)</c> from <c>Sensed(part, contact)</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not valid Unicode, not a portable lowercase argument label, or a
    /// named label the message already has.</exception>
    public GameEventScriptMessage WithLeadingArgument(string? name, in GesValue value, GesMessageTags? tags = null)
    {
        var label = GesMessageSignature.NormalizeParameterName(name);
        var labels = Arguments.SignatureLabels;
        var count = labels.Count;
        if (!string.Equals(label, GesMessageSignature.UnlabeledParameterName, StringComparison.Ordinal))
        {
            for (var index = 0; index < count; index++)
            {
                if (string.Equals(labels[index], label, StringComparison.Ordinal))
                {
                    throw new ArgumentException($"Message argument name '{label}' occurs more than once after normalization.", nameof(name));
                }
            }
        }

        var names = new string[count + 1];
        names[0] = label;
        for (var index = 0; index < count; index++)
        {
            names[index + 1] = labels[index];
        }

        var values = new GesValue[count + 1];
        values[0] = value;
        Arguments.CopyValuesTo(values, 1);
        var arguments = GesMessageArguments.CreatePrecomputed(GesReadOnlyArray<string>.FromOwnedArray(names), values);
        var merged = tags is null ? Tags : MergeCheckedTags(Tags, tags);
        return new GameEventScriptMessage(Name, arguments, LeadingSignatureId(SignatureId, Name.Length, label, count), merged);
    }

    // Name(label,rest) from Name(rest): the new label after the parenthesis, then the old labels and the closing parenthesis.
    private static string LeadingSignatureId(string signatureId, int nameLength, string label, int count)
    {
        var separator = count == 0 ? 0 : 1;
        return string.Create(signatureId.Length + label.Length + separator, (signatureId, nameLength, label, separator), static (span, state) =>
        {
            var (id, length, text, comma) = state;
            id.AsSpan(0, length + 1).CopyTo(span);
            text.AsSpan().CopyTo(span.Slice(length + 1));
            var rest = length + 1 + text.Length;
            if (comma == 1) span[rest] = ',';
            id.AsSpan(length + 1).CopyTo(span.Slice(rest + comma));
        });
    }

    internal GameEventScriptMessage WithNormalizedTags(IReadOnlyList<string>? tags) => new(Name, Arguments, SignatureId, MergeNormalizedTags(Tags, tags));

    // Checked tags are shared, not copied, when the message has none of its own.
    internal static IReadOnlyList<string> MergeCheckedTags(IReadOnlyList<string> existingTags, GesMessageTags tags)
    {
        if (tags.Count == 0) return existingTags;
        return existingTags.Count == 0 ? tags.List : MergeNormalizedTags(existingTags, tags.List);
    }

    private GameEventScriptMessage(string name, GesMessageArguments? arguments = null, IEnumerable<string>? tags = null)
    {
        Name = GesMessageSignature.NormalizeMessageName(name);
        if (Name.Length == 0)
        {
            throw new ArgumentException("Message name must not be null, empty, or whitespace.", nameof(name));
        }
        // Normalization leaves uppercase names and the lowercase system endpoints.
        if (!GesText.IsAsciiUpper(Name[0]))
        {
            throw new ArgumentException("A message cannot name the system endpoint '" + Name + "', which only the host uses.", nameof(name));
        }

        Arguments = arguments ?? GesMessageArguments.Empty;
        SignatureId = GesMessageSignature.CreateSignatureId(Name, Arguments.SignatureLabels);
        Tags = NormalizeTags(tags);
    }

    private GameEventScriptMessage(string normalizedName, GesMessageArguments arguments, string signatureId, IReadOnlyList<string>? tags = null)
    {
        if (string.IsNullOrWhiteSpace(normalizedName))
        {
            throw new ArgumentException("Message name must not be null, empty, or whitespace.", nameof(normalizedName));
        }

        Name = normalizedName;
        Arguments = arguments;
        SignatureId = signatureId;
        Tags = tags ?? [];
    }

    internal static GameEventScriptMessage CreatePrecomputed(string normalizedName, GesMessageArguments arguments, string signatureId, IEnumerable<string>? tags = null)
        => new(normalizedName, arguments, signatureId, NormalizeTags(tags));

    internal static GameEventScriptMessage CreatePrecomputedWithCheckedTags(string normalizedName, GesMessageArguments arguments, string signatureId, GesMessageTags? tags)
        => new(normalizedName, arguments, signatureId, tags is null || tags.Count == 0 ? null : tags.List);

    internal static GameEventScriptMessage CreatePrecomputedWithNormalizedTags(string normalizedName, GesMessageArguments arguments, string signatureId, string[]? tags = null)
        => new(normalizedName, arguments, signatureId, FreezeTags(tags ?? []));

    internal static string NormalizeTagName(string? tag)
    {
        var normalized = CheckTagName(tag);
        if (normalized.Length == 0) return string.Empty;
        return normalized.Length == tag!.Length ? tag : normalized.ToString();
    }

    // Checks a tag as NormalizeTagName does and returns its normalized text inside the tag, without allocating; empty for
    // a tag that normalization skips.
    internal static ReadOnlySpan<char> CheckTagName(string? tag, string parameterName = "tag")
    {
        if (tag is null) return default;
        GesText.RequireValidUnicode(tag, parameterName);
        var normalized = TagNameSpan(tag);
        if (normalized.Length > 0 && !GesText.IsTagName(normalized))
            throw new ArgumentException("Tag names must use the portable lowercase ASCII name grammar.", parameterName);
        return normalized;
    }

    // The normalized text of a tag CheckTagName accepted: without surrounding ASCII whitespace and a leading '#'.
    internal static ReadOnlySpan<char> TagNameSpan(string tag)
    {
        var normalized = GesText.TrimAsciiWhitespace(tag.AsSpan());
        return normalized.Length > 0 && normalized[0] == '#' ? normalized[1..] : normalized;
    }

    internal static IReadOnlyList<string> NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null) return [];

        var buffer = new GesTagBuffer(GetKnownCount(tags));
        foreach (var tag in tags)
        {
            buffer.Add(tag);
        }

        return FreezeTags(buffer.ToArrayOrEmpty());
    }

    private static IReadOnlyList<string> MergeTags(IReadOnlyList<string> existingTags, IEnumerable<string>? newTags)
    {
        if (newTags is null)
        {
            return existingTags;
        }

        var buffer = new GesTagBuffer(existingTags.Count + GetKnownCount(newTags));
        for (var index = 0; index < existingTags.Count; index++)
        {
            buffer.Add(existingTags[index]);
        }

        var existingCount = buffer.Count;
        foreach (var tag in newTags)
        {
            buffer.Add(tag);
        }

        if (buffer.Count == existingCount)
        {
            return existingTags;
        }

        return FreezeTags(buffer.ToArrayOrEmpty());
    }

    private static IReadOnlyList<string> MergeNormalizedTags(IReadOnlyList<string> existingTags, IReadOnlyList<string>? newTags)
    {
        if (newTags is null || newTags.Count == 0)
        {
            return existingTags;
        }

        string[]? result = null;
        var count = existingTags.Count;
        for (var tagIndex = 0; tagIndex < newTags.Count; tagIndex++)
        {
            var tag = newTags[tagIndex];
            if (string.IsNullOrEmpty(tag))
            {
                continue;
            }

            var exists = false;
            for (var index = 0; index < count; index++)
            {
                var existingTag = result is null ? existingTags[index] : result[index];
                if (!string.Equals(existingTag, tag, StringComparison.Ordinal))
                {
                    continue;
                }

                exists = true;
                break;
            }

            if (exists)
            {
                continue;
            }

            if (result is null)
            {
                result = new string[existingTags.Count + newTags.Count - tagIndex];
                for (var index = 0; index < existingTags.Count; index++)
                {
                    result[index] = existingTags[index];
                }
            }

            if (count == result.Length)
            {
                var next = new string[result.Length << 1];
                Array.Copy(result, next, result.Length);
                result = next;
            }

            result[count++] = tag;
        }

        if (result is null)
        {
            return existingTags;
        }

        if (count == result.Length)
        {
            return FreezeTags(result);
        }

        var compact = new string[count];
        Array.Copy(result, compact, count);
        return FreezeTags(compact);
    }

    private static IReadOnlyList<string> FreezeTags(string[] tags) => tags.Length == 0 ? [] : GesReadOnlyArray<string>.FromOwnedArray(tags);

    private static int GetKnownCount(IEnumerable<string> values)
    {
        if (values is ICollection<string> collection)
        {
            return collection.Count;
        }

        return values is IReadOnlyCollection<string> readOnlyCollection ? readOnlyCollection.Count : 4;
    }
}
