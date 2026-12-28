// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;

namespace GameEventScript.Runtime.Vm;

// The host's idempotency keys (specs/HostRuntime.md#idempotency-keys): the first result of each keyed transaction per author
// and key, kept from that result until the window ends. A pending transaction keeps its key without an expiry until it
// settles; a transient result frees the key for a retry. Never printed or loaded; a reset clears them.
internal sealed class GesIdempotencyKeys(IGesClock clock)
{
    internal const long DefaultWindow = 60_000_000;
    internal const int DefaultMaxKeys = 1024;
    internal const int DefaultMaxKeysPerParty = 256;
    internal const int MaxKeyBytes = 128;

    private readonly Dictionary<GesIdempotencyKey, Entry> _entries = [];
    private readonly Dictionary<long, Entry> _byId = [];
    // Settled entries in expiry order: the window is the same for every entry and the clock does not go back.
    private readonly Queue<Entry> _expiry = new();
    private readonly Dictionary<long, int> _perParty = [];

    // How long a settled key lives, in microseconds of the host clock; 0 or less turns keys off.
    internal long Window { get; set; } = DefaultWindow;

    // The host-wide bound; 0 or less is none.
    internal int MaxKeys { get; set; } = DefaultMaxKeys;

    // The bound per party; local blocks, author 0, count against the host-wide bound only. 0 or less is none.
    internal int MaxKeysPerParty { get; set; } = DefaultMaxKeysPerParty;

    internal bool Enabled => Window > 0;

    // The key of a value: a Text of 1 to MaxKeyBytes UTF-8 bytes or an integral unitless Number in Int64; null otherwise.
    internal static GesIdempotencyKey? KeyOf(long author, in GesValue value)
    {
        if (value.Kind == Text)
        {
            var text = value.AsText();
            var bytes = Encoding.UTF8.GetByteCount(text);
            return bytes is >= 1 and <= MaxKeyBytes ? new GesIdempotencyKey(author, text, 0) : null;
        }

        if (value.Unit != UnitNone) return null;
        if (value.Kind == Integer) return new GesIdempotencyKey(author, null, value.IntegerValue);
        if (value.Kind == Float && Math.Floor(value.FloatValue) == value.FloatValue && value.FloatValue >= long.MinValue && value.FloatValue < 9.2233720368547758E18)
            return new GesIdempotencyKey(author, null, (long)value.FloatValue);
        return null;
    }

    // The transaction id the key's first result has, or 0 when the key is free.
    internal long Find(GesIdempotencyKey key)
    {
        Sweep();
        return _entries.TryGetValue(key, out var entry) ? entry.Id : 0;
    }

    // Whether a new key of the author fits the bounds beside `held` keys a function call records when it completes.
    internal bool HasRoom(long author, int held = 0)
    {
        Sweep();
        if (MaxKeys > 0 && _entries.Count + held >= MaxKeys) return false;
        return author == 0 || MaxKeysPerParty <= 0 || !_perParty.TryGetValue(author, out var count) || count < MaxKeysPerParty;
    }

    // Records the first result of a keyed transaction; a pending one waits for Settle, a transient one records nothing.
    internal void Record(GesIdempotencyKey key, long id, GesTransactionReason reason, string? detail, int conflicts, bool pending, GesLoggedIssues? issues = null)
    {
        if (!Enabled || !pending && Transient(reason) || _entries.ContainsKey(key)) return;
        var entry = new Entry(key, id) { Pending = pending };
        _entries.Add(key, entry);
        _byId[id] = entry;
        if (key.Author != 0) _perParty[key.Author] = _perParty.TryGetValue(key.Author, out var count) ? count + 1 : 1;
        if (!pending) Settled(entry, reason, detail, conflicts, issues);
    }

    // Settles the key of a pending transaction with its answer.
    internal void Settle(long id, GesTransactionReason reason, string? detail, int conflicts, GesLoggedIssues? issues = null)
    {
        if (!_byId.TryGetValue(id, out var entry) || !entry.Pending) return;
        if (Transient(reason)) Remove(entry);
        else Settled(entry, reason, detail, conflicts, issues);
    }

    // The kept result of a settled keyed transaction while its key lives, for `@Transaction` reads the log has dropped.
    internal bool Kept(long id, out GesTransactionReason reason, out string? detail, out int conflicts, out GesLoggedIssues? issues)
    {
        Sweep();
        if (_byId.TryGetValue(id, out var entry) && !entry.Pending)
        {
            reason = entry.Reason;
            detail = entry.Detail;
            conflicts = entry.Conflicts;
            issues = entry.Issues;
            return true;
        }

        reason = GesTransactionReason.None;
        detail = null;
        conflicts = 0;
        issues = null;
        return false;
    }

    // The ids of the settled keyed transactions, for `@Transaction[:keys]`.
    internal IEnumerable<long> KeptIds
    {
        get
        {
            Sweep();
            foreach (var entry in _byId.Values)
                if (!entry.Pending) yield return entry.Id;
        }
    }

    // Drops the expired keys; reads and the log fallback see only live ones after a sweep.
    private void Sweep()
    {
        if (_expiry.Count == 0) return;
        var now = clock.ElapsedMicroseconds;
        while (_expiry.Count > 0 && (_expiry.Peek().Removed || _expiry.Peek().Expires <= now))
        {
            var entry = _expiry.Dequeue();
            if (!entry.Removed) Remove(entry);
        }
    }

    internal void Clear()
    {
        _entries.Clear();
        _byId.Clear();
        _expiry.Clear();
        _perParty.Clear();
    }

    // The reasons that leave a key free for a retry: the owner decided nothing, or the obstacle, a missing root, a lease or a
    // failure of a source or commit writer that kept nothing, may go
    // (specs/HostRuntime.md#idempotency-keys).
    internal static bool Transient(GesTransactionReason reason)
        => reason is GesTransactionReason.Unreachable or GesTransactionReason.PendingLimit or GesTransactionReason.OwnerLimit or GesTransactionReason.MissingRoot
            or GesTransactionReason.Leased or GesTransactionReason.SourceFailed or GesTransactionReason.DocumentLimit;

    private void Settled(Entry entry, GesTransactionReason reason, string? detail, int conflicts, GesLoggedIssues? issues)
    {
        var now = clock.ElapsedMicroseconds;
        entry.Pending = false;
        entry.Reason = reason;
        entry.Detail = detail;
        entry.Issues = reason == GesTransactionReason.None ? null : issues;
        entry.Conflicts = reason == GesTransactionReason.Conflict ? conflicts : 0;
        entry.Expires = now > long.MaxValue - Window ? long.MaxValue : now + Window;
        _expiry.Enqueue(entry);
    }

    private void Remove(Entry entry)
    {
        entry.Removed = true;
        _entries.Remove(entry.Key);
        _byId.Remove(entry.Id);
        var author = entry.Key.Author;
        if (author != 0 && _perParty.TryGetValue(author, out var count))
        {
            if (count <= 1) _perParty.Remove(author);
            else _perParty[author] = count - 1;
        }
    }

    private sealed class Entry(GesIdempotencyKey key, long id)
    {
        internal GesIdempotencyKey Key { get; } = key;
        internal long Id { get; } = id;
        internal bool Pending;
        internal bool Removed;
        internal long Expires;
        internal GesTransactionReason Reason;
        internal string? Detail;
        internal int Conflicts;
        internal GesLoggedIssues? Issues;
    }
}

// One idempotency key of an author: the party number, 0 for the host's own blocks, and a Text or an Int64.
internal readonly record struct GesIdempotencyKey(long Author, string? Text, long Number)
{
    // The key as a GES value: the Text or an Int64 Number.
    internal GesValue Value => Text is { } text ? GesValue.GesText(text) : GesValue.GesInteger(Number);
}
