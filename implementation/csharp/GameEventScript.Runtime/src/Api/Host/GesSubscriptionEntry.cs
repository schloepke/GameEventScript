// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;
using static GameEventScript.Runtime.Vm.GesVirtualMachine.StateValue;

namespace GameEventScript.Api;

/// <summary>One captured script or native subscription; dispatch order is descending priority, then registration order.</summary>
internal sealed class GesSubscriptionEntry
{
    private GesSubscriptionEntry(
        GesMessageSignature signature,
        GesTagName[] requiredTags,
        GesTagName[][]? requiredTagAlternatives,
        GesTagName[] excludedTags,
        bool matchArguments,
        int priority,
        long registrationOrder,
        long registrationId,
        IGesNativeMessageHandler? nativeHandler,
        GesProgramInstance? instance,
        ushort entryAddress,
        ushort[]? resolvedArguments = null)
    {
        Signature = signature;
        RequiredTags = requiredTags;
        RequiredTagAlternatives = requiredTagAlternatives;
        ExcludedTags = excludedTags;
        MatchArguments = matchArguments;
        DispatchSignatureId = matchArguments ? signature.SignatureId : $"{signature.Name}(*)";
        Priority = priority;
        RegistrationOrder = registrationOrder;
        RegistrationId = registrationId;
        NativeHandler = nativeHandler;
        Instance = instance;
        EntryAddress = entryAddress;
        ResolvedArguments = resolvedArguments;
    }

    internal GesMessageSignature Signature { get; }
    internal GesTagName[] RequiredTags { get; }
    // Each group needs at least one carried tag; null for native subscriptions and handlers without `|`.
    internal GesTagName[][]? RequiredTagAlternatives { get; }
    internal GesTagName[] ExcludedTags { get; }
    internal bool MatchArguments { get; }
    internal int Priority { get; }
    internal long RegistrationOrder { get; }
    internal long RegistrationId { get; }
    internal IGesNativeMessageHandler? NativeHandler { get; }
    internal GesProgramInstance? Instance { get; }
    internal ushort EntryAddress { get; }
    // The ascending positions of the handler's `resolved` arguments, or null.
    internal ushort[]? ResolvedArguments { get; }
    internal GesSubscriptionEntry? NextNativeRegistration { get; set; }
    internal string DispatchSignatureId { get; }

    // What the host finds the entry by: its signature or, for one that takes any arguments, its message name.
    internal string RegistrationKey => MatchArguments ? Signature.SignatureId : Signature.Name;

    internal bool SharesRegistration(GesSubscriptionEntry other) => MatchArguments == other.MatchArguments && string.Equals(RegistrationKey, other.RegistrationKey, StringComparison.Ordinal);

    internal static GesSubscriptionEntry ForNative(
        long registrationId,
        GesMessageSignature signature,
        IGesNativeMessageHandler handler,
        GesMessageTags requiredTags,
        GesMessageTags excludedTags,
        bool matchArguments,
        int priority,
        long order)
        => new(signature, requiredTags.Names.ToArray(), null, excludedTags.Names.ToArray(), matchArguments, priority, order, registrationId, handler, null, 0);

    internal static GesSubscriptionEntry ForScript(GesProgramInstance instance, GesLinkedProgram.Handler handler, int priority, long order)
        => new(handler.Signature, handler.RequiredTags, handler.RequiredTagAlternatives, handler.ExcludedTags, handler.MatchArguments, priority, order, 0, null, instance, handler.EntryAddress, handler.ResolvedArguments);

    internal bool Matches(GameEventScriptMessage message) => Matches(new NormalizedTags(message.CheckedTags));

    // Whether the filters accept tags. Dispatch and GameEventScriptHost.Wants share this rule; the struct type parameter keeps
    // the tag probes free of interface dispatch and allocation.
    internal bool Matches<TTags>(TTags tags)
        where TTags : struct, ITagProbe
    {
        for (var index = 0; index < RequiredTags.Length; index++) if (!tags.Contains(in RequiredTags[index])) return false;
        for (var index = 0; index < ExcludedTags.Length; index++) if (tags.Contains(in ExcludedTags[index])) return false;
        return RequiredTagAlternatives is null || MatchesAlternatives(RequiredTagAlternatives, tags);
    }

    // Whether the entry has no tag filter and so accepts any tags.
    internal bool AcceptsAllTags => RequiredTags.Length == 0 && ExcludedTags.Length == 0 && RequiredTagAlternatives is null;

    // Whether both entries filter tags identically.
    internal bool HasSameTagFilter(GesSubscriptionEntry other)
    {
        if (!SameTags(RequiredTags, other.RequiredTags) || !SameTags(ExcludedTags, other.ExcludedTags)) return false;
        var left = RequiredTagAlternatives;
        var right = other.RequiredTagAlternatives;
        if (left is null || right is null) return left is null && right is null;
        if (left.Length != right.Length) return false;
        for (var index = 0; index < left.Length; index++) if (!SameTags(left[index], right[index])) return false;
        return true;
    }

    private static bool SameTags(GesTagName[] left, GesTagName[] right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Length != right.Length) return false;
        for (var index = 0; index < left.Length; index++) if (!left[index].Equals(right[index])) return false;
        return true;
    }

    private static bool MatchesAlternatives<TTags>(GesTagName[][] groups, TTags tags)
        where TTags : struct, ITagProbe
    {
        for (var group = 0; group < groups.Length; group++)
        {
            var alternatives = groups[group];
            var matched = false;
            for (var index = 0; index < alternatives.Length && !matched; index++) matched = tags.Contains(in alternatives[index]);
            if (!matched) return false;
        }

        return true;
    }

    internal static int Compare(GesSubscriptionEntry left, GesSubscriptionEntry right)
    {
        var priority = right.Priority.CompareTo(left.Priority);
        return priority != 0 ? priority : left.RegistrationOrder.CompareTo(right.RegistrationOrder);
    }

    // Answers whether a set of tags contains a tag name.
    internal interface ITagProbe
    {
        bool Contains(in GesTagName name);
    }

    // Tags that are already checked: those of a message or of GesMessageTags.
    internal readonly struct NormalizedTags : ITagProbe
    {
        private readonly GesMessageTags _tags;

        internal NormalizedTags(GesMessageTags tags) => _tags = tags;

        public bool Contains(in GesTagName name) => _tags.Contains(in name);
    }

    // One checked tag; the default name matches no filter.
    internal readonly struct SingleTag : ITagProbe
    {
        private readonly GesTagName _tag;

        internal SingleTag(GesTagName tag) => _tag = tag;

        public bool Contains(in GesTagName name) => _tag.Equals(name);
    }

    // Tags as given, all checked when the probe is made. The words of the first ones are kept; every other comparison takes
    // the normalized text in place.
    internal readonly struct RawTags : ITagProbe
    {
        private const int WordCount = 4;

        private readonly IReadOnlyList<string> _tags;
        private readonly ulong _word0, _word1, _word2, _word3;

        internal RawTags(IReadOnlyList<string> tags)
        {
            _tags = tags;
            _word0 = _word1 = _word2 = _word3 = GesNameWord.None;
            for (var index = 0; index < tags.Count; index++)
            {
                if (tags[index] is not { } tag) continue;
                GameEventScriptMessage.CheckTagName(tag, out var word, nameof(tags));
                switch (index)
                {
                    case 0: _word0 = word; break;
                    case 1: _word1 = word; break;
                    case 2: _word2 = word; break;
                    case 3: _word3 = word; break;
                }
            }
        }

        public bool Contains(in GesTagName name)
        {
            var word = name.Word;
            var first = WordCount;
            if (word == _word0 || word == _word1 || word == _word2 || word == _word3)
            {
                if (GesNameWord.IsPacked(word)) return true;
                first = 0;
            }

            for (var index = first; index < _tags.Count; index++)
            {
                if (_tags[index] is { } tag && GameEventScriptMessage.TagNameSpan(tag).SequenceEqual(name.Text.AsSpan())) return true;
            }

            return false;
        }
    }
}
