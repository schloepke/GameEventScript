// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GameEventScript.Api;

namespace GameEventScript.Network;

// One published state of a topic: an immutable full record that the kept states of an end and the slots, stages and rings
// of its connections hold, with the deltas made to it. The holds are counted by hand, so that the state returns to the pool.
internal sealed class GesNetworkTopicState
{
    internal byte[] Bytes = [];
    internal int Length;

    // Never used again, so that a delta names its base without holding it.
    internal long Serial;
    internal int Holds;

    // The kept states of the route while they hold this one: only then its deltas are kept, the newest first.
    internal GesNetworkKeptStates? Kept;
    internal GesNetworkStateDelta? Deltas;
    internal int DeltaCount;

    internal ReadOnlySpan<byte> Record
    {
        get
        {
            Debug.Assert(Holds > 0, "The state is in the pool.");
            return Bytes.AsSpan(0, Length);
        }
    }
}

// The delta of a state to one base; its length is -1 when the full record travels instead.
internal sealed class GesNetworkStateDelta
{
    internal byte[] Storage = [];
    internal int Length;
    internal long Base;
    internal int Holds;

    // The next older delta of the same state.
    internal GesNetworkStateDelta? Next;

    internal ReadOnlySpan<byte> Bytes
    {
        get
        {
            Debug.Assert(Holds > 0, "The delta is in the pool.");
            return Storage.AsSpan(0, Length);
        }
    }
}

// The message of one state for one connection: its mode byte and, behind it, a delta or the full record, which it holds.
internal struct GesNetworkStateMessage
{
    internal byte Mode;
    internal GesNetworkStateDelta? Delta;
    internal GesNetworkTopicState? State;

    internal readonly ReadOnlySpan<byte> Body => Delta is null ? State!.Record : Delta.Bytes;

    internal readonly int Length => 1 + (Delta is null ? State!.Length : Delta.Length);
}

// The newest states of one route, the newest last, with a key per state that tells most different records apart.
internal sealed class GesNetworkKeptStates
{
    internal ulong[] Keys = new ulong[4];
    internal GesNetworkTopicState?[] States = new GesNetworkTopicState?[4];
    internal int Count;

    // The bytes of the records and their deltas.
    internal long Bytes;
}

// The published states of the connections of one server end and the deltas between them, each encoded once: schema, state and
// base decide the bytes, so they are the same for every client (specs/Network.md#topics). A state is found again by its
// bytes. A connection without a server end has a share that keeps nothing: every publish makes a state.
internal sealed class GesNetworkStateShare(bool keeps)
{
    // The bounds per route: the newest state stays whatever its size. Fewer clients publish fewer different states, so that
    // an end keeps a few states and bytes per client, but as many states as it has clients within the whole bounds, and only
    // the newest for a single client, which shares with nobody.
    internal const int MaximumStates = 128;
    private const int StatesPerClient = 8;
    internal const long MaximumBytes = 1 << 20;
    private const long BytesPerClient = 128 << 10;

    // As many deltas per state as a ring holds bases.
    internal const int MaximumDeltas = GesNetworkTopic.MaximumStates;

    // The whole comparisons of one publish; those of records below the length do not count, because their key covers them.
    private const int MaximumComparisons = 4;
    private const int ShortRecord = 64;

    private const int MaximumFree = 1024;

    private readonly List<GesNetworkKeptStates?> _routes = [];
    private readonly Stack<GesNetworkTopicState> _freeStates = new();
    private readonly Stack<GesNetworkStateDelta> _freeDeltas = new();
    private readonly GesNetworkStateBuffers _buffers = new();
    private byte[] _scratch = [];
    private long _serial;
    private int _states = MaximumStates;
    private int _clients = MaximumStates;

    // The states and deltas outside the pool and the deltas encoded so far, for tests.
    internal int HeldStates { get; private set; }

    internal int HeldDeltas { get; private set; }

    internal long EncodedDeltas { get; private set; }

    internal GesNetworkKeptStates? Kept(int route) => route < _routes.Count ? _routes[route] : null;

    // The state with the record, held for the caller: a kept one of the route when its bytes are equal, which then counts as
    // the newest, else a new one.
    internal GesNetworkTopicState Take(int route, ReadOnlySpan<byte> record)
    {
        if (!keeps) return Make(record);
        while (_routes.Count <= route) _routes.Add(null);
        var kept = _routes[route] ??= new GesNetworkKeptStates();
        var key = Key(record);
        var state = Find(kept, key, record);
        if (state is null)
        {
            while (kept.Count >= _states) DropOldest(kept);
            state = Make(record);
            state.Holds++;
            state.Kept = kept;
            if (kept.Count == kept.Keys.Length)
            {
                Array.Resize(ref kept.Keys, kept.Count * 2);
                Array.Resize(ref kept.States, kept.Count * 2);
            }

            kept.Keys[kept.Count] = key;
            kept.States[kept.Count++] = state;
            kept.Bytes += record.Length;
            Trim(kept);
            return state;
        }

        state.Holds++;
        return state;
    }

    private static GesNetworkTopicState? Find(GesNetworkKeptStates kept, ulong key, ReadOnlySpan<byte> record)
    {
        var comparisons = 0;
        for (var index = kept.Count - 1; index >= 0; index--)
        {
            if (kept.Keys[index] != key) continue;
            var state = kept.States[index]!;
            if (state.Length != record.Length) continue;
            if (record.Length >= ShortRecord && ++comparisons > MaximumComparisons) return null;
            if (!state.Record.SequenceEqual(record)) continue;
            var newer = kept.Count - 1 - index;
            if (newer == 0) return state;
            Array.Copy(kept.Keys, index + 1, kept.Keys, index, newer);
            Array.Copy(kept.States, index + 1, kept.States, index, newer);
            kept.Keys[kept.Count - 1] = key;
            kept.States[kept.Count - 1] = state;
            return state;
        }

        return null;
    }

    // Eight words spread over the record from its first to its last byte; up to 64 bytes they cover all of it.
    private static ulong Key(ReadOnlySpan<byte> record)
    {
        var hash = (ulong)record.Length;
        if (record.Length < 8)
        {
            foreach (var value in record) hash = Mix(hash, value);
            return hash;
        }

        var last = (long)record.Length - 8;
        for (var index = 0; index < 8; index++) hash = Mix(hash, MemoryMarshal.Read<ulong>(record.Slice((int)(index * last / 7))));
        return hash;
    }

    private static ulong Mix(ulong hash, ulong word)
    {
        hash = (hash ^ word) * 0x9E3779B97F4A7C15;
        return hash ^ (hash >> 29);
    }

    private void Trim(GesNetworkKeptStates kept)
    {
        while (kept.Count > 1 && (kept.Bytes > MaximumBytes || (kept.Bytes > _clients * BytesPerClient && kept.Count > _clients))) DropOldest(kept);
    }

    private void DropOldest(GesNetworkKeptStates kept)
    {
        var state = kept.States[0]!;
        kept.Count--;
        Array.Copy(kept.Keys, 1, kept.Keys, 0, kept.Count);
        Array.Copy(kept.States, 1, kept.States, 0, kept.Count);
        kept.States[kept.Count] = null;
        Forget(kept, state);
    }

    // Lets a kept state go with its deltas; whoever still sends it encodes for itself.
    private void Forget(GesNetworkKeptStates kept, GesNetworkTopicState state)
    {
        kept.Bytes -= state.Length;
        for (var delta = state.Deltas; delta is not null;)
        {
            var next = delta.Next;
            delta.Next = null;
            kept.Bytes -= Math.Max(0, delta.Length);
            Release(delta);
            delta = next;
        }

        state.Deltas = null;
        state.DeltaCount = 0;
        state.Kept = null;
        Release(state);
    }

    // Fits the bounds to the clients of the end. When some left, the states beyond the bounds and the free buffers go, which
    // the clients that stay would not fill again; without a client everything goes.
    internal void Fit(int clients, bool left)
    {
        _clients = clients;
        _states = clients <= 1 ? 1 : Math.Min(MaximumStates, clients * StatesPerClient);
        if (!left) return;
        if (clients == 0)
        {
            Clear();
            return;
        }

        foreach (var kept in _routes)
        {
            if (kept is null) continue;
            while (kept.Count > _states) DropOldest(kept);
            Trim(kept);
        }

        _buffers.Clear();
    }

    // Lets every kept state and the pool go.
    internal void Clear()
    {
        foreach (var kept in _routes)
        {
            if (kept is null) continue;
            for (var index = 0; index < kept.Count; index++)
            {
                Forget(kept, kept.States[index]!);
                kept.States[index] = null;
            }

            kept.Count = 0;
        }

        _freeStates.Clear();
        _freeDeltas.Clear();
        _buffers.Clear();
    }

    private GesNetworkTopicState Make(ReadOnlySpan<byte> record)
    {
        var state = _freeStates.Count > 0 ? _freeStates.Pop() : new GesNetworkTopicState();
        state.Bytes = _buffers.Take(record.Length);
        record.CopyTo(state.Bytes);
        state.Length = record.Length;
        state.Serial = ++_serial;
        state.Holds = 1;
        HeldStates++;
        return state;
    }

    // Holds the state in the field instead of the one it held.
    internal void Put(ref GesNetworkTopicState? target, GesNetworkTopicState state)
    {
        var old = target;
        Hold(state);
        target = state;
        if (old is not null) Release(old);
    }

    // Empties a field.
    internal void Drop(ref GesNetworkTopicState? target)
    {
        if (target is not { } old) return;
        target = null;
        Release(old);
    }

    internal static void Hold(GesNetworkTopicState state)
    {
        Debug.Assert(state.Holds > 0, "The state is in the pool.");
        state.Holds++;
    }

    internal void Release(GesNetworkTopicState state)
    {
        Debug.Assert(state.Holds > 0, "The state is in the pool.");
        if (--state.Holds > 0) return;
        HeldStates--;
        _buffers.Return(state.Bytes);
        state.Bytes = [];
        if (_freeStates.Count < MaximumFree) _freeStates.Push(state);
    }

    private void Release(GesNetworkStateDelta delta)
    {
        Debug.Assert(delta.Holds > 0, "The delta is in the pool.");
        if (--delta.Holds > 0) return;
        HeldDeltas--;
        _buffers.Return(delta.Storage);
        delta.Storage = [];
        if (_freeDeltas.Count < MaximumFree) _freeDeltas.Push(delta);
    }

    // Lets the delta or state of a message go and empties it.
    internal void Release(ref GesNetworkStateMessage message)
    {
        var (delta, state) = (message.Delta, message.State);
        message = default;
        if (delta is not null) Release(delta);
        if (state is not null) Release(state);
    }

    // The message of a state: the delta to the base when it is shorter than the full record, else the full record.
    internal GesNetworkStateMessage Encode(GesBoundSchema schema, GesNetworkTopicState state, GesNetworkTopicState? source, int distance, byte flag)
    {
        if (source is not null)
        {
            var delta = Delta(schema, state, source);
            if (delta.Length >= 0) return new GesNetworkStateMessage { Mode = (byte)(distance | flag), Delta = delta };
            Release(delta);
        }

        Hold(state);
        return new GesNetworkStateMessage { Mode = flag, State = state };
    }

    // The delta of a state to a base, held for the caller.
    private GesNetworkStateDelta Delta(GesBoundSchema schema, GesNetworkTopicState state, GesNetworkTopicState source)
    {
        for (var known = state.Deltas; known is not null; known = known.Next)
        {
            if (known.Base != source.Serial) continue;
            known.Holds++;
            return known;
        }

        var maximum = (int)schema.MaxByteCount;
        if (_scratch.Length < maximum) _scratch = new byte[maximum];
        var delta = _freeDeltas.Count > 0 ? _freeDeltas.Pop() : new GesNetworkStateDelta();
        delta.Base = source.Serial;
        delta.Length = -1;
        delta.Holds = 1;
        HeldDeltas++;
        EncodedDeltas++;
        try
        {
            var length = GesSchemaDelta.Encode(schema, state.Record, source.Record, _scratch.AsSpan(0, maximum));
            if (length < state.Length)
            {
                delta.Storage = _buffers.Take(length);
                _scratch.AsSpan(0, length).CopyTo(delta.Storage);
                delta.Length = length;
            }
        }
        catch (GesWireException)
        {
            // A record without a delta, such as one with another key or an invalid one, travels in full.
        }

        if (state.Kept is not { } kept) return delta;
        if (state.DeltaCount == MaximumDeltas) DropOldestDelta(kept, state);
        delta.Holds++;
        delta.Next = state.Deltas;
        state.Deltas = delta;
        state.DeltaCount++;
        kept.Bytes += Math.Max(0, delta.Length);
        Trim(kept);
        return delta;
    }

    private void DropOldestDelta(GesNetworkKeptStates kept, GesNetworkTopicState state)
    {
        var before = state.Deltas!;
        while (before.Next!.Next is not null) before = before.Next;
        var oldest = before.Next;
        before.Next = null;
        state.DeltaCount--;
        kept.Bytes -= Math.Max(0, oldest.Length);
        Release(oldest);
    }
}

// The free buffers of records and deltas in size classes, four per power of two from 256 bytes on, so that a returned buffer
// fits the next record of about its length and no small record keeps a large buffer.
internal sealed class GesNetworkStateBuffers
{
    // Beyond it a returned buffer is left to the collector.
    private const long MaximumBytes = 4 << 20;

    private const int Smallest = 256;

    private readonly List<Stack<byte[]>> _classes = [];
    private long _bytes;

    // A buffer of at least the length, less than twice as long above the smallest size.
    internal byte[] Take(int length)
    {
        if (length == 0) return [];
        var wanted = SizeClass(length);
        for (var index = wanted; index < wanted + 3 && index < _classes.Count; index++)
        {
            if (_classes[index].Count == 0) continue;
            var buffer = _classes[index].Pop();
            _bytes -= buffer.Length;
            return buffer;
        }

        return new byte[Size(wanted)];
    }

    internal void Return(byte[] buffer)
    {
        if (buffer.Length == 0 || _bytes + buffer.Length > MaximumBytes) return;
        Poison(buffer);
        var index = SizeClass(buffer.Length);
        while (_classes.Count <= index) _classes.Add(new Stack<byte[]>());
        _classes[index].Push(buffer);
        _bytes += buffer.Length;
    }

    internal void Clear()
    {
        _classes.Clear();
        _bytes = 0;
    }

    private static int SizeClass(int length)
    {
        if (length <= Smallest) return 0;
        var shift = 6;
        while ((length - 1) >> shift > 7) shift++;
        return (shift - 6) * 4 + ((length - 1) >> shift) - 3;
    }

    private static int Size(int index) => index == 0 ? Smallest : ((index - 1) % 4 + 5) << ((index - 1) / 4 + 6);

    // A Debug build overwrites a returned buffer, so that a use after its return shows in the bytes.
    [Conditional("DEBUG")]
    private static void Poison(byte[] buffer) => buffer.AsSpan().Fill(0xDD);
}
