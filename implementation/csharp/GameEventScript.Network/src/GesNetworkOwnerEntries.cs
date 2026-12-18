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
// an index of its module no longer lists the identity or its resolver answers it missing.
internal sealed class GesNetworkOwnerEntries
{
    private readonly Dictionary<string, Slot> _states = new(StringComparer.Ordinal);
    private readonly List<string> _pruned = [];
    private readonly SHA256 _sha256 = SHA256.Create();
    private readonly GesWireBuffer _entry = new();
    private readonly byte[] _scratch;
    private readonly byte[] _deltaScratch;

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

    // Counts a connection that now holds the identity.
    internal void Hold(string id)
    {
        if (!_states.TryGetValue(id, out var slot)) _states[id] = slot = new Slot();
        slot.Holders++;
    }

    // Counts a connection that no longer holds the identity; the last one takes the entry out of the table.
    internal void Release(string id)
    {
        if (_states.TryGetValue(id, out var slot) && --slot.Holders <= 0) _states.Remove(id);
    }

    // Drops the entries no connection holds in a module whose resolver's listing, the identities listed, no longer names them:
    // the objects were removed without an answer reporting them missing.
    internal void Prune(string module, HashSet<string> listed)
    {
        foreach (var pair in _states)
            if (pair.Value.Holders == 0 && GesNetworkStoreLink.InModule(pair.Key, module) && !listed.Contains(pair.Key)) _pruned.Add(pair.Key);
        foreach (var id in _pruned) _states.Remove(id);
        _pruned.Clear();
    }

    // Checks the answer of a call; an answer of the same answer object, passed version and checks as the table's entry takes
    // that entry's checked state. Answers without a state are checked each time and leave no entry.
    internal GesHandleState Check(GesHandleResolveCall call, string id, bool modelChecks, out GesNetworkOwnedState? owned)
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
                if (slot.Holders == 0) _states.Remove(id);
                else slot.Owned = null;
            }

            var unkept = GesHandleStates.Check(Store.Type, call, modelChecks);
            // A state without an answer object to recognize it by gets an entry of its own, outside the table.
            if (!unkept.State.IsNothing) owned = new GesNetworkOwnedState(call.Handle, answer, this, call.Version, modelChecks, unkept);
            return unkept;
        }

        if (slot?.Owned is { } known && known.Matches(answer, source, call.Version, modelChecks))
        {
            owned = known;
            return known.State;
        }

        var state = GesHandleStates.Check(Store.Type, call, modelChecks);
        if (state.State.IsNothing) return state;
        owned = new GesNetworkOwnedState(call.Handle, answer, source, call.Version, modelChecks, state);
        if (slot is null) _states[id] = slot = new Slot();
        slot.Owned = owned;
        return state;
    }

    // Encodes an entry's state in the store's view and hashes it (specs/Schemas.md#entry-deltas), once per table entry.
    internal GesNetworkOwnedState Encode(GesNetworkOwnedState owned)
    {
        if (owned.Encoded is not null) return owned;
        var length = GesSchemaValues.Encode(Store.BoundView, owned.State.State, _scratch);
        var encoded = _scratch.AsSpan(0, length).ToArray();
        owned.Hash = GesEntryDelta.EntryHash(_sha256, encoded);
        owned.Encoded = encoded;
        return owned;
    }

    // The entry record of a state against the encoding a receiver holds, or in full without one; written once per base.
    internal byte[] Written(GesNetworkOwnedState owned, bool held, GesHash32 baseHash, byte[]? baseEncoded)
    {
        Encode(owned);
        if (owned.Find(held, baseHash) is { } known) return known;
        if (!owned.HasNative)
        {
            owned.Native = GesEntryDelta.NativeVersion(Store.Type, Store.BoundView, Store.View.Declaration, owned.State.Version, owned.Encoded!);
            owned.HasNative = true;
        }

        var item = new GesEntryItem(owned.Identity, owned.Hash, owned.Native, owned.Encoded);
        _entry.Clear();
        GesEntryDelta.WriteEntry(_entry, Store.BoundView, in item, held ? baseEncoded : null, _deltaScratch);
        var bytes = _entry.Span.ToArray();
        owned.Keep(held, baseHash, bytes);
        return bytes;
    }

    // The entry of one identity: the state of its latest kept answer, if any, and the number of connections that hold it.
    private sealed class Slot
    {
        internal GesNetworkOwnedState? Owned { get; set; }

        internal int Holders { get; set; }
    }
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

    internal byte[]? Encoded { get; set; }

    internal GesHash32 Hash { get; set; }

    internal GesValue Native { get; set; }

    internal bool HasNative { get; set; }

    // Whether an answer is the one this entry was checked from.
    internal bool Matches(GesHandleResolveCall.AnswerKind answer, object answerSource, GesValue version, bool checks)
        => answer == kind && ReferenceEquals(answerSource, source) && checks == modelChecks && GesHandleStates.VersionEquals(version, passed);

    internal byte[]? Find(bool held, GesHash32 baseHash)
    {
        if (_first.Bytes is not null && _first.Held == held && (!held || _first.Base == baseHash)) return _first.Bytes;
        for (var index = 0; index < _moreCount; index++)
        {
            var written = _more![index];
            if (written.Held == held && (!held || written.Base == baseHash)) return written.Bytes;
        }

        return null;
    }

    internal void Keep(bool held, GesHash32 baseHash, byte[] bytes)
    {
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
