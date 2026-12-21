// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Network;

// The owner work the connections of one owning side share (specs/Network.md#push-work): an entry table per store and the
// scratch of a shared push round. A server end creates one and hands it to each connection; a lone connection owns its own.
internal sealed class GesNetworkOwnerShare
{
    private GesNetworkOwnerEntries?[] _stores = [];

    // The scratch of the push rounds, reused from round to round.
    internal GesNetworkPushRound Round { get; } = new();

    // The leases whose changes the share's connections push, null without any, and how deep those connections are in an operation
    // that resolves or writes entries: a lease that begins or ends meanwhile is pushed when the outermost one is done.
    internal List<GesNetworkLeaseFeed>? Feeds { get; set; }

    internal int Depth { get; set; }

    internal void Leave()
    {
        if (--Depth > 0 || Feeds is null) return;
        for (var index = 0; index < Feeds.Count; index++) Feeds[index].Flush();
    }

    // The entry table of an owned store.
    internal GesNetworkOwnerEntries Entries(GesNetworkStore store, int frameLimit)
    {
        if (store.Index >= _stores.Length) Array.Resize(ref _stores, store.Index + 1);
        var entries = _stores[store.Index];
        if (entries is null || !ReferenceEquals(entries.Store, store)) _stores[store.Index] = entries = new GesNetworkOwnerEntries(store, frameLimit);
        return entries;
    }
}

// The owner entry table of one store: per entry the checked state of the latest answer, its encoding in the view, entry hash
// and native version, and the entries written from it, once per base the receivers hold. A table entry is reused while the
// resolver answers with the same answer object, so that checking, encoding, hashing and deltas run once per change for all
// connections; an encoding of an older answer lives on only as long as a connection holds it. Each entry counts the
// connections that hold its identity and leaves the table with the last of them; an entry no connection took leaves it when
// an index of its module no longer lists the identity or its resolver answers it missing. Each entry is a slot with a number
// that the connections' held maps use as key (specs/Network.md#push-work); the number of a slot that left the table is used
// again only once no push round runs, so that a round's slots never meet another identity's number.
internal sealed class GesNetworkOwnerEntries
{
    private readonly Dictionary<string, GesNetworkOwnerSlot> _states = new(StringComparer.Ordinal);
    private readonly List<GesNetworkOwnerSlot> _pruned = [];
    private readonly Stack<int> _free = new();
    private readonly List<int> _freed = [];
    private readonly SHA256 _sha256 = SHA256.Create();
    private readonly GesWireBuffer _entry = new();
    private readonly byte[] _scratch;
    private readonly byte[] _deltaScratch;
    private int _next;
    private int _rounds;

    internal GesNetworkOwnerEntries(GesNetworkStore store, int frameLimit)
    {
        Store = store;
        var length = (int)Math.Min(store.BoundView.MaxByteCount, frameLimit);
        _scratch = new byte[length];
        _deltaScratch = new byte[length];
    }

    internal GesNetworkStore Store { get; }

    // The number of identities the table keeps an entry for.
    internal int Count => _states.Count;

    // The slot of an identity, null when the table keeps no entry for it.
    internal GesNetworkOwnerSlot? Find(string id) => _states.TryGetValue(id, out var slot) ? slot : null;

    // The slot of an identity, made without holders when the table keeps no entry for it.
    internal GesNetworkOwnerSlot Take(string id, GesHandle identity)
    {
        if (!_states.TryGetValue(id, out var slot)) _states[id] = slot = new GesNetworkOwnerSlot(id, identity, Number());
        return slot;
    }

    // Counts a connection that now holds the identity of a slot in the table.
    internal static void Hold(GesNetworkOwnerSlot slot) => slot.Holders++;

    // Counts a connection that no longer holds the identity; the last one takes the entry out of the table.
    internal void Release(GesNetworkOwnerSlot slot)
    {
        if (--slot.Holders <= 0) Drop(slot);
    }

    // Holds back the numbers of slots that leave the table while a push round runs; rounds may nest.
    internal void BeginRound() => _rounds++;

    internal void EndRound()
    {
        if (--_rounds > 0) return;
        foreach (var number in _freed) _free.Push(number);
        _freed.Clear();
    }

    private int Number() => _free.Count > 0 ? _free.Pop() : _next++;

    private void Drop(GesNetworkOwnerSlot slot)
    {
        if (slot.Removed) return;
        _states.Remove(slot.Id);
        slot.Removed = true;
        slot.Owned = null;
        if (_rounds > 0) _freed.Add(slot.Number);
        else _free.Push(slot.Number);
    }

    // Drops the entries no connection holds in a module whose resolver's listing, the identities listed, no longer names them:
    // the objects were removed without an answer reporting them missing.
    internal void Prune(string module, HashSet<string> listed)
    {
        foreach (var pair in _states)
            if (pair.Value.Holders == 0 && GesNetworkStoreLink.InModule(pair.Key, module) && !listed.Contains(pair.Key)) _pruned.Add(pair.Value);
        foreach (var slot in _pruned) Drop(slot);
        _pruned.Clear();
    }

    // Checks the answer of a call; an answer of the same answer object, passed version and checks as the table's entry takes
    // that entry's checked state. Answers without a state are checked each time and leave no entry. With several views of the type
    // the call asks for the full state, whose check `full` shares between their tables, and each table keeps its own view of it,
    // also for an object outside a filtered view, so that the view's `where` runs once per answered state.
    internal GesHandleState Check(GesHandleResolveCall call, string id, bool modelChecks, ref GesHandleState? full, out GesNetworkOwnedState? owned)
    {
        owned = null;
        var answer = call.Answer;
        object? source = answer switch
        {
            GesHandleResolveCall.AnswerKind.State => call.Record.ObjectValue,
            GesHandleResolveCall.AnswerKind.Document => call.Text,
            GesHandleResolveCall.AnswerKind.Model => call.Model,
            _ => null,
        };

        _states.TryGetValue(id, out var slot);
        if (source is null)
        {
            if (answer is GesHandleResolveCall.AnswerKind.Missing && slot is not null)
            {
                if (slot.Holders == 0) Drop(slot);
                else slot.Owned = null;
            }

            var unkept = Viewed(call, modelChecks, ref full);
            // A state without an answer object to recognize it by gets an entry of its own, outside the table.
            if (!unkept.State.IsNothing) owned = new GesNetworkOwnedState(call.Handle, answer, this, call.Version, modelChecks, unkept);
            return unkept;
        }

        if (slot?.Owned is { } known && known.Matches(answer, source, call.Version, modelChecks))
        {
            owned = known;
            return known.State;
        }

        var state = Viewed(call, modelChecks, ref full);
        if (state.State.IsNothing && state.Full.IsNothing) return state;
        owned = new GesNetworkOwnedState(call.Handle, answer, source, call.Version, modelChecks, state);
        slot ??= Take(id, call.Handle);
        slot.Owned = owned;
        return state;
    }

    // The checked answer of a call in the store's view.
    private GesHandleState Viewed(GesHandleResolveCall call, bool modelChecks, ref GesHandleState? full)
    {
        var checkedState = full ??= GesHandleStates.Check(Store.Type, call, modelChecks);
        return Store.Projection is { } projection && call.Projection is null ? GesHandleStates.Through(Store.Type, call.Handle, projection, in checkedState) : checkedState;
    }

    // Encodes an entry's state in the store's view and hashes it (specs/Schemas.md#entry-deltas), once per table entry.
    internal GesNetworkEncoding Encode(GesNetworkOwnedState owned)
    {
        if (owned.Encoding is { } known) return known;
        var length = GesSchemaValues.Encode(Store.BoundView, owned.State.State, _scratch);
        var encoded = _scratch.AsSpan(0, length).ToArray();
        return owned.Encoding = new GesNetworkEncoding(GesEntryDelta.EntryHash(_sha256, encoded), encoded);
    }

    // The entry record of a state against the encoding a receiver holds, or in full without one; written once per base.
    internal byte[] Written(GesNetworkOwnedState owned, GesNetworkEncoding? held)
    {
        var encoding = Encode(owned);
        if (owned.Find(held) is { } known) return known;
        if (!owned.HasNative)
        {
            // A store that hides its versions writes none (specs/Network.md#reading-handles).
            if (!Store.HidesVersion) owned.Native = GesEntryDelta.NativeVersion(Store.Type, Store.BoundView, Store.View.Declaration, owned.State.Version, encoding.Bytes);
            owned.HasNative = true;
        }

        var item = new GesEntryItem(owned.Identity, encoding.Hash, owned.Native, encoding.Bytes);
        _entry.Clear();
        GesEntryDelta.WriteEntry(_entry, Store.BoundView, in item, held?.Bytes, _deltaScratch);
        var bytes = _entry.Span.ToArray();
        owned.Keep(held, bytes);
        return bytes;
    }
}

// The entry of one identity in an owner entry table: its id and identity, the number the held maps know it by, the state of
// its latest kept answer, if any, and the number of connections that hold it. Removed once it left the table.
internal sealed class GesNetworkOwnerSlot(string id, GesHandle identity, int number)
{
    internal string Id { get; } = id;

    internal GesHandle Identity { get; } = identity;

    internal int Number { get; } = number;

    internal GesNetworkOwnedState? Owned { get; set; }

    internal int Holders { get; set; }

    internal bool Removed { get; set; }
}

// The encoding of an entry's state in the store's view and its entry hash, shared by the owner entry table and every
// connection that holds the state.
internal sealed class GesNetworkEncoding(GesHash32 hash, byte[] bytes)
{
    internal GesHash32 Hash { get; } = hash;

    internal byte[] Bytes { get; } = bytes;
}

// What a connection holds of one entry: the slot of its identity, the encoding it holds and the version the resolver answered
// for it, which the next resolve of the entry passes as the held version. Updated in place.
internal sealed class GesNetworkHeld(GesNetworkOwnerSlot slot, GesNetworkEncoding encoding, GesValue answer)
{
    internal GesNetworkOwnerSlot Slot { get; } = slot;

    internal GesNetworkEncoding Encoding { get; set; } = encoding;

    internal GesValue Answer { get; set; } = answer;
}

// One entry of an owner entry table: the checked state of an answer, and once needed its encoding, entry hash, native version
// and the entry records written against the bases receivers held.
internal sealed class GesNetworkOwnedState(
    GesHandle identity, GesHandleResolveCall.AnswerKind kind, object source, GesValue passed, bool modelChecks, GesHandleState state)
{
    // The bases whose entry records a state keeps besides the first; the receivers of a push usually hold one.
    private const int MoreBases = 3;

    // The first entry record written, and the later ones, made once a second base is written.
    private (bool Held, GesHash32 Base, byte[]? Bytes) _first;
    private (bool Held, GesHash32 Base, byte[] Bytes)[]? _more;
    private int _moreCount;
    private int _nextMore;

    internal GesHandle Identity { get; } = identity;

    internal GesHandleState State { get; } = state;

    // The encoding of the state in the store's view and its entry hash; null until encoded.
    internal GesNetworkEncoding? Encoding { get; set; }

    internal GesValue Native { get; set; }

    internal bool HasNative { get; set; }

    // Whether an answer is the one this entry was checked from.
    internal bool Matches(GesHandleResolveCall.AnswerKind answer, object answerSource, GesValue version, bool checks)
        => answer == kind && ReferenceEquals(answerSource, source) && checks == modelChecks && GesHandleStates.VersionEquals(version, passed);

    internal byte[]? Find(GesNetworkEncoding? @base)
    {
        var held = @base is not null;
        var baseHash = held ? @base!.Hash : default;
        if (_first.Bytes is not null && _first.Held == held && (!held || _first.Base == baseHash)) return _first.Bytes;
        for (var index = 0; index < _moreCount; index++)
        {
            var written = _more![index];
            if (written.Held == held && (!held || written.Base == baseHash)) return written.Bytes;
        }

        return null;
    }

    internal void Keep(GesNetworkEncoding? @base, byte[] bytes)
    {
        var held = @base is not null;
        var baseHash = held ? @base!.Hash : default;
        if (_first.Bytes is null)
        {
            _first = (held, baseHash, bytes);
            return;
        }

        _more ??= new (bool, GesHash32, byte[])[MoreBases];
        _more[_nextMore] = (held, baseHash, bytes);
        _nextMore = (_nextMore + 1) % MoreBases;
        _moreCount = Math.Min(_moreCount + 1, MoreBases);
    }
}
