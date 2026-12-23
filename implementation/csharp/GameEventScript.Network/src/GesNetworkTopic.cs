// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;

namespace GameEventScript.Network;

// The states of one topic in one direction: their numbers and the ring of recent full records. Both sides apply the
// same ring rule, so the receiver's ring holds every state from a base on that the sender's ring holds. The receiver's ring
// copies the records; the sender's refers to the published states, which the connections of a server end share.
internal sealed class GesNetworkTopic
{
    internal const int MaximumStates = 32;

    private readonly int _maxRecord;
    private readonly int[] _offsets = new int[MaximumStates];
    private readonly int[] _lengths = new int[MaximumStates];
    private readonly ushort[] _numbers = new ushort[MaximumStates];
    // The index of the packet that carried the state's last fragment; -1 while it is not completely sent. Stream and
    // message transports confirm a state through it.
    private readonly long[] _packets = new long[MaximumStates];
    // Whether the receiver confirmed the state; datagram transports confirm through it.
    private readonly bool[] _confirmed = new bool[MaximumStates];
    private readonly GesNetworkTopicState?[] _states;
    private byte[] _bytes = [];
    private int _end;
    private int _first;
    private int _count;
    private long _held;

    internal GesNetworkTopic(GesBoundSchema schema, bool subscribed, GesNetworkStateShare? share)
    {
        Schema = schema;
        Subscribed = subscribed;
        Share = share;
        _maxRecord = (int)schema.MaxByteCount;
        _states = share is null ? [] : new GesNetworkTopicState?[MaximumStates];
        Scratch = share is null ? new byte[_maxRecord] : [];
    }

    internal GesBoundSchema Schema { get; }

    // The states of a topic this side publishes; null for a topic it receives.
    internal GesNetworkStateShare? Share { get; set; }

    // Whether the server's host subscribed the client to this topic; a client's own topics always are.
    internal bool Subscribed;

    // The number of the next reliable state.
    internal ushort Next;

    // The count of states added and of states whose last fragment is sent.
    private long _added;
    private long _completed;

    // The record being decoded from a received delta.
    internal byte[] Scratch { get; }

    // The message of the latest state being sent; on a datagram transport it stays for the fragments to resend.
    internal GesNetworkStateMessage Message;

    // The message of a new state with its number: the delta to the newest confirmed state when it is shorter than the full
    // record, else the full record. The caller releases it.
    internal GesNetworkStateMessage Encode(GesNetworkTopicState state, long acknowledged, ushort number, byte flag)
    {
        var slot = Newest(acknowledged);
        var distance = slot < 0 ? 0 : (ushort)(number - _numbers[slot]);
        return Share!.Encode(Schema, state, distance == 0 ? null : _states[slot], distance, flag);
    }

    // Adds a received state with its number and full record.
    internal void Add(ReadOnlySpan<byte> record, long limit, ushort number)
    {
        Evict(record.Length, limit);
        if (_count == 0) _end = 0;
        if (_bytes.Length - _end < record.Length) MakeRoom(record.Length, limit);
        record.CopyTo(_bytes.AsSpan(_end));
        _offsets[Append(record.Length, number)] = _end;
        _end += record.Length;
    }

    // Adds a published state with its number; the ring holds it.
    internal void Add(GesNetworkTopicState state, long limit, ushort number)
    {
        Evict(state.Length, limit);
        GesNetworkStateShare.Hold(state);
        _states[Append(state.Length, number)] = state;
    }

    // Older states leave while the ring would exceed its limits with one of the length.
    private void Evict(int length, long limit)
    {
        while (_count > 0 && (_count + 1 > MaximumStates || _held + length > limit))
        {
            _held -= _lengths[_first];
            Share?.Drop(ref _states[_first]);
            _first = (_first + 1) % MaximumStates;
            _count--;
        }
    }

    private int Append(int length, ushort number)
    {
        var slot = (_first + _count) % MaximumStates;
        _lengths[slot] = length;
        _numbers[slot] = number;
        _packets[slot] = -1;
        _confirmed[slot] = false;
        _held += length;
        _count++;
        _added++;
        return slot;
    }

    // Moves the held records to the start and grows the storage up to the most the ring can hold.
    private void MakeRoom(int length, long limit)
    {
        var start = _count == 0 ? 0 : _offsets[_first];
        var used = _end - start;
        var target = _bytes;
        if (_bytes.Length - used < length)
        {
            var bound = Math.Max(Math.Min(limit, (long)MaximumStates * _maxRecord), _maxRecord);
            target = new byte[(int)Math.Min(bound, Math.Max((long)_bytes.Length * 2, used + length))];
        }

        _bytes.AsSpan(start, used).CopyTo(target);
        _bytes = target;
        for (var index = 0; index < _count; index++) _offsets[(_first + index) % MaximumStates] -= start;
        _end = used;
    }

    // Records the packet that carried the last fragment of the next state; a state no longer held is skipped.
    internal void MarkSent(long packet)
    {
        var index = _completed++;
        var oldest = _added - _count;
        if (index >= oldest && index < _added) _packets[(_first + (int)(index - oldest)) % MaximumStates] = packet;
    }

    // Whether the held state with the number is confirmed; false when the ring does not hold it.
    internal bool IsConfirmed(ushort number)
    {
        for (var index = _count - 1; index >= 0; index--)
        {
            var slot = (_first + index) % MaximumStates;
            if (_numbers[slot] == number) return _confirmed[slot];
        }

        return false;
    }

    // Confirms the held state with the number; a state no longer held is skipped.
    internal void Confirm(ushort number)
    {
        for (var index = _count - 1; index >= 0; index--)
        {
            var slot = (_first + index) % MaximumStates;
            if (_numbers[slot] != number) continue;
            _confirmed[slot] = true;
            return;
        }
    }

    // The slot of the newest confirmed state, confirmed directly or carried completely by a packet up to the acknowledged one;
    // -1 when none is confirmed.
    private int Newest(long acknowledged)
    {
        for (var index = _count - 1; index >= 0; index--)
        {
            var slot = (_first + index) % MaximumStates;
            var packet = _packets[slot];
            if (_confirmed[slot] || (packet >= 0 && packet <= acknowledged)) return slot;
        }

        return -1;
    }

    // Finds the held received state with the number; false when the ring does not hold it.
    internal bool Find(ushort number, out ReadOnlySpan<byte> record)
    {
        for (var index = _count - 1; index >= 0; index--)
        {
            var slot = (_first + index) % MaximumStates;
            if (_numbers[slot] != number) continue;
            record = _bytes.AsSpan(_offsets[slot], _lengths[slot]);
            return true;
        }

        record = default;
        return false;
    }

    // Empties the ring; the numbering continues.
    internal void Clear()
    {
        if (Share is { } share)
            for (var index = 0; index < _count; index++) share.Drop(ref _states[(_first + index) % MaximumStates]);
        _first = _count = _end = 0;
        _held = 0;
    }

    // A resumed session (specs/Network.md#resuming): the peer holds every state but the newest unsent ones, which are sent
    // again and confirmed anew; the packets of the previous transport no longer count.
    internal void Resume(int unsent)
    {
        for (var index = 0; index < _count; index++)
        {
            var slot = (_first + index) % MaximumStates;
            var resent = _count - index <= unsent;
            _packets[slot] = -1;
            _confirmed[slot] = !resent;
        }

        _completed = _added - Math.Min(unsent, _added);
    }

    // Lets every published state go.
    internal void ReleaseStates()
    {
        if (Share is null) return;
        Clear();
        Share.Release(ref Message);
    }

    // Empties the ring and restarts the numbering, as for a new session.
    internal void Reset()
    {
        Clear();
        Share?.Release(ref Message);
        Next = 0;
        _added = _completed = 0;
    }
}
