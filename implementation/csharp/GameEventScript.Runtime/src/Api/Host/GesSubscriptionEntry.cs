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
        string[] requiredTags,
        string[][]? requiredTagAlternatives,
        string[] excludedTags,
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
    internal string[] RequiredTags { get; }
    // Each group needs at least one carried tag; null for native subscriptions and handlers without `|`.
    internal string[][]? RequiredTagAlternatives { get; }
    internal string[] ExcludedTags { get; }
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

    internal static GesSubscriptionEntry ForNative(
        long registrationId,
        GesMessageSignature signature,
        IGesNativeMessageHandler handler,
        IReadOnlyList<string> requiredTags,
        IReadOnlyList<string> excludedTags,
        bool matchArguments,
        int priority,
        long order)
        => new(signature, Copy(requiredTags), null, Copy(excludedTags), matchArguments, priority, order, registrationId, handler, null, 0);

    internal static GesSubscriptionEntry ForScript(GesProgramInstance instance, GesLinkedProgram.Handler handler, int priority, long order)
        => new(handler.Signature, handler.RequiredTags, handler.RequiredTagAlternatives, handler.ExcludedTags, handler.MatchArguments, priority, order, 0, null, instance, handler.EntryAddress, handler.ResolvedArguments);

    internal bool Matches(GameEventScriptMessage message) => Matches(new NormalizedTags(message.Tags));

    // Whether the filters accept tags. Dispatch and GameEventScriptHost.Wants share this rule; the struct type parameter keeps
    // the tag probes free of interface dispatch and allocation.
    internal bool Matches<TTags>(TTags tags)
        where TTags : struct, ITagProbe
    {
        for (var index = 0; index < RequiredTags.Length; index++) if (!tags.Contains(RequiredTags[index])) return false;
        for (var index = 0; index < ExcludedTags.Length; index++) if (tags.Contains(ExcludedTags[index])) return false;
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

    private static bool SameTags(string[] left, string[] right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left.Length != right.Length) return false;
        for (var index = 0; index < left.Length; index++) if (!string.Equals(left[index], right[index], StringComparison.Ordinal)) return false;
        return true;
    }

    private static bool MatchesAlternatives<TTags>(string[][] groups, TTags tags)
        where TTags : struct, ITagProbe
    {
        for (var group = 0; group < groups.Length; group++)
        {
            var alternatives = groups[group];
            var matched = false;
            for (var index = 0; index < alternatives.Length && !matched; index++) matched = tags.Contains(alternatives[index]);
            if (!matched) return false;
        }

        return true;
    }

    private static string[] Copy(IReadOnlyList<string> source)
    {
        if (source.Count == 0) return [];
        var result = new string[source.Count];
        for (var index = 0; index < result.Length; index++) result[index] = source[index];
        return result;
    }

    internal static int Compare(GesSubscriptionEntry left, GesSubscriptionEntry right)
    {
        var priority = right.Priority.CompareTo(left.Priority);
        return priority != 0 ? priority : left.RegistrationOrder.CompareTo(right.RegistrationOrder);
    }

    // Answers whether a set of tags contains a normalized tag name.
    internal interface ITagProbe
    {
        bool Contains(string normalizedTag);
    }

    // Tags that are already normalized: those of a message or of GesMessageTags.
    internal readonly struct NormalizedTags : ITagProbe
    {
        private readonly IReadOnlyList<string> _tags;

        internal NormalizedTags(IReadOnlyList<string> tags) => _tags = tags;

        public bool Contains(string normalizedTag)
        {
            for (var index = 0; index < _tags.Count; index++)
                if (string.Equals(_tags[index], normalizedTag, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    // Tags as given, which GameEventScriptMessage.CheckTagName has accepted: each is compared by its normalized text in place.
    internal readonly struct RawTags : ITagProbe
    {
        private readonly IReadOnlyList<string> _tags;

        internal RawTags(IReadOnlyList<string> tags) => _tags = tags;

        public bool Contains(string normalizedTag)
        {
            for (var index = 0; index < _tags.Count; index++)
            {
                if (_tags[index] is { } tag && GameEventScriptMessage.TagNameSpan(tag).SequenceEqual(normalizedTag.AsSpan())) return true;
            }

            return false;
        }
    }
}
