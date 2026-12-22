// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The registrations by message name for Wants, rebuilt by the first Wants after HandlerRevision changed.
    private readonly Dictionary<string, GesWantEntry> _wants = new(StringComparer.Ordinal);
    private GesWantEntry? _undeliverableWants;
    private long _handlerRevision;
    private long _wantsRevision = -1;

    /// <summary>
    /// Gets a number that changes whenever the answers of <see cref="Wants(string, GesMessageTags)"/> may change: on every
    /// successful <see cref="Load(GameEventScriptProgram, int)"/>, successful detach (also the detaches of a failed <see cref="Start"/> and of a failed later
    /// initialization), native subscribe, successful unsubscribe, a <see cref="Start"/> that makes the host ready, and
    /// <see cref="Reset(bool)"/>.
    /// </summary>
    /// <remarks>
    /// The value starts at 0; by how much it changes is not specified. Receiving, emitting, publishing, pumping, dispatch,
    /// timers, watchers and store subscriptions never change it, so an embedding may cache <c>Wants</c> answers per name and
    /// tags until it changes. See specs/HostRuntime.md#message-semantics.
    /// </remarks>
    public long HandlerRevision => _handlerRevision;

    /// <summary>
    /// Answers whether a current registration could take a message of <paramref name="name"/> with <paramref name="tags"/>,
    /// by the name and tag rules of dispatch, without building or receiving the message.
    /// </summary>
    /// <param name="name">The message name; surrounding ASCII whitespace is removed as message construction does.</param>
    /// <param name="tags">The checked delivery tags of the message.</param>
    /// <returns>
    /// <see langword="true"/> when the host is ready and a handler or native subscription of that name, exact or by name,
    /// or an <c>undeliverable</c> registration accepts the tags by its <c>matching</c>, <c>|</c> and <c>without</c> filters;
    /// <see langword="false"/> otherwise, also for an empty name and the system endpoints <c>initialization</c> and
    /// <c>undeliverable</c>.
    /// </returns>
    /// <remarks>
    /// Arguments, argument labels, queue capacity, refs and <c>resolved</c> arguments are not considered, so a
    /// <see langword="true"/> answer promises nothing; after a <see langword="false"/> answer, <see cref="Receive(GameEventScriptMessage)"/> refuses
    /// every message of that name and those tags until <see cref="HandlerRevision"/> changes. Deliveries already captured for
    /// a detached instance do not count. A normalized name with checked tags allocates nothing; the first call after
    /// <see cref="HandlerRevision"/> changed rebuilds an index. See specs/HostRuntime.md#message-semantics.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="tags"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not valid Unicode or not a message name, as message construction rejects it.</exception>
    public bool Wants(string name, GesMessageTags tags)
    {
        var normalized = CheckWantedName(name);
        _ = tags ?? throw new ArgumentNullException(nameof(tags));
        return WantsCore(normalized, new GesSubscriptionEntry.NormalizedTags(tags));
    }

    /// <summary>
    /// Answers <see cref="Wants(string, GesMessageTags)"/> for tags as given, with or without a leading <c>#</c>, checked as
    /// <see cref="GesMessageTags.Create(IEnumerable{string})"/> checks them but without allocating.
    /// </summary>
    /// <param name="name">The message name; surrounding ASCII whitespace is removed as message construction does.</param>
    /// <param name="tags">The tag names or tag literals; <see langword="null"/>, empty and <see langword="null"/> entries mean no tags. To ask without tags, omit the argument (<c>Wants(name)</c>): a <see langword="null"/> literal matches both overloads and does not compile.</param>
    /// <returns>The answer of <see cref="Wants(string, GesMessageTags)"/> for the normalized tags.</returns>
    /// <remarks>Every tag is checked before the answer, also when the host is not ready.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a message name, or a tag is not valid Unicode or, after normalization, not a portable lowercase tag name.</exception>
    public bool Wants(string name, IReadOnlyList<string>? tags = null)
    {
        var normalized = CheckWantedName(name);
        if (tags is null || tags.Count == 0) return WantsCore(normalized, new GesSubscriptionEntry.NormalizedTags(GesMessageTags.Empty));
        return WantsCore(normalized, new GesSubscriptionEntry.RawTags(tags));
    }

    /// <summary>
    /// Answers <see cref="Wants(string, GesMessageTags)"/> for one checked tag, without allocating.
    /// </summary>
    /// <param name="name">The message name; surrounding ASCII whitespace is removed as message construction does.</param>
    /// <param name="tag">The only delivery tag of the message; the default value means no tag.</param>
    /// <returns>The answer of <see cref="Wants(string, GesMessageTags)"/> for that tag.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not valid Unicode or not a message name, as message construction rejects it.</exception>
    public bool Wants(string name, GesTagName tag) => WantsCore(CheckWantedName(name), new GesSubscriptionEntry.SingleTag(tag));

    private static string CheckWantedName(string name)
    {
        _ = name ?? throw new ArgumentNullException(nameof(name));
        return GesMessageSignature.NormalizeMessageName(name);
    }

    private bool WantsCore<TTags>(string name, TTags tags)
        where TTags : struct, GesSubscriptionEntry.ITagProbe
    {
        if (!IsReady || name.Length == 0 || GesSystemEndpoints.IsSystemEndpointName(name)) return false;
        if (_wantsRevision != _handlerRevision) RebuildWants();
        if (_undeliverableWants is { AcceptsAll: true }) return true;
        if (_wants.TryGetValue(name, out var entry) && entry.Accepts(tags)) return true;
        return _undeliverableWants is { } undeliverable && undeliverable.Accepts(tags);
    }

    private void RebuildWants()
    {
        _wants.Clear();
        foreach (var pair in _exact) AddWants(pair.Value);
        foreach (var pair in _byName) AddWants(pair.Value);
        _undeliverableWants = _wants.TryGetValue(GesSystemEndpoints.UndeliverableName, out var undeliverable) ? undeliverable : null;
        _wantsRevision = _handlerRevision;
    }

    private void AddWants(GesSubscriptionEntry[] entries)
    {
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            var name = entry.Signature.Name;
            if (!_wants.TryGetValue(name, out var want)) _wants.Add(name, want = new GesWantEntry());
            want.Add(entry);
        }
    }

    // Records a change of the registrations or of readiness, which invalidates the Wants index and cached answers. The index
    // is dropped at once, so the registrations it keeps for their tag filters are not kept reachable beyond their removal.
    private void ChangeHandlers()
    {
        _handlerRevision++;
        if (_wants.Count == 0) return;
        _wants.Clear();
        _undeliverableWants = null;
    }

    // The registrations of one message name: whether one of them takes any tags, else the distinct tag filters.
    private sealed class GesWantEntry
    {
        private readonly List<GesSubscriptionEntry> _filtered = [];

        internal bool AcceptsAll { get; private set; }

        internal void Add(GesSubscriptionEntry entry)
        {
            if (AcceptsAll) return;
            if (entry.AcceptsAllTags)
            {
                AcceptsAll = true;
                _filtered.Clear();
                return;
            }

            for (var index = 0; index < _filtered.Count; index++) if (_filtered[index].HasSameTagFilter(entry)) return;
            _filtered.Add(entry);
        }

        internal bool Accepts<TTags>(TTags tags)
            where TTags : struct, GesSubscriptionEntry.ITagProbe
        {
            if (AcceptsAll) return true;
            for (var index = 0; index < _filtered.Count; index++) if (_filtered[index].Matches(tags)) return true;
            return false;
        }
    }
}
