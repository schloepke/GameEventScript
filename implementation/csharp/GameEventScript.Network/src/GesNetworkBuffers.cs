// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Network;

// A FIFO of reliable or bulk messages to send. The bytes and entries are reused. Every transport keeps a message until
// the peer acknowledged it (specs/Network.md#retention). A stream or message transport sends the first message not yet
// written in fragments, then keeps it with the packet that carried its last fragment until the peer acknowledges that
// packet; a datagram transport keeps each message until all its bytes are acknowledged, sends new fragments at a cursor
// and resends lost ranges first. A bulk queue numbers its transfers when
// they are queued and keeps a cancelled transfer as a placeholder until its cancel is sent in queue order.
internal sealed class GesNetworkSendQueue(bool preassigned = false)
{
    // The most messages a datagram transport has started and still holds.
    internal const int MaximumStarted = 8192;

    // The most reliable messages that wait to be sent, so that empty messages cannot grow the queue without bound.
    internal const int MaximumReliable = 65536;

    private byte[] _bytes = [];
    private int _head;
    private int _tail;
    private int[] _routes = new int[8];
    private int[] _starts = new int[8];
    private int[] _lengths = new int[8];
    private int[] _numbers = new int[8];
    private ushort[] _ids = new ushort[8];
    private int[] _acknowledged = new int[8];
    private bool[] _done = new bool[8];
    private bool[] _cancelled = new bool[8];
    private string[] _codes = new string[8];
    private long[] _packets = new long[8];
    private int _first;
    private int _count;
    private long _firstSerial;

    internal int Count => _count;

    // Whether the ids were assigned when the messages were queued.
    internal bool Preassigned => preassigned;

    // Bytes of the messages the queue holds: not yet completely sent, or not yet acknowledged.
    internal long Bytes => _tail - _head;

    // On a stream or message transport: the messages, counted from the head, that are completely written and wait for
    // the acknowledgement of their last packet, and the send state of the message after them.
    internal int Written;
    internal bool Started;
    internal int Offset;
    internal ushort Id;

    // Whether a stream or message transport has a message not yet completely written.
    internal bool HasUnwritten => _count > Written;

    // The serial of the first message not yet written on a stream or message transport; on a datagram transport, which
    // writes none, of the first one not yet acknowledged.
    internal long WrittenSerial => _firstSerial + Written;

    internal int CurrentRoute => Route(Written);

    internal ReadOnlySpan<byte> Current => Entry(Written);

    // On a datagram transport: the message, counted from the head, whose new fragments are sent next, whether it is
    // started, its offset, and the ranges of lost fragments to resend first.
    internal int Cursor;
    internal bool CursorStarted;
    internal int CursorOffset;
    internal readonly GesNetworkRanges Lost = new();

    private int Slot(int index) => (_first + index) & (_routes.Length - 1);

    internal ReadOnlySpan<byte> Entry(int index)
    {
        var slot = Slot(index);
        return _bytes.AsSpan(_starts[slot], _lengths[slot]);
    }

    internal int Route(int index) => _routes[Slot(index)];

    internal ushort EntryId(int index) => _ids[Slot(index)];

    internal void SetEntryId(int index, ushort id) => _ids[Slot(index)] = id;

    internal long Serial(int index) => _firstSerial + index;

    // The serial the next queued message gets.
    internal long NextSerial => _firstSerial + _count;

    internal bool Cancelled(int index) => _cancelled[Slot(index)];

    internal string Code(int index) => _codes[Slot(index)];

    // The acknowledged bytes of a held message on a datagram transport.
    internal int AcknowledgedBytes(int index) => _acknowledged[Slot(index)];

    // Turns a message into a cancelled placeholder; a datagram transport no longer sends or resends its fragments.
    internal void Cancel(int index, string code)
    {
        var slot = Slot(index);
        _cancelled[slot] = true;
        _done[slot] = true;
        _codes[slot] = code;
    }

    // Finds the held, not cancelled transfer with the route and id.
    internal bool FindTransfer(int route, ushort id, out int index)
    {
        for (index = 0; index < _count; index++)
        {
            var slot = Slot(index);
            if (_routes[slot] == route && _ids[slot] == id && !_cancelled[slot]) return true;
        }

        return false;
    }

    // Whether a datagram transport has new fragments to send.
    internal bool HasNew => Cursor < _count && (CursorStarted || Cursor < MaximumStarted);

    // Adds a message; number is the topic state's number, or -1.
    internal void Enqueue(int route, ReadOnlySpan<byte> payload, int number = -1) => payload.CopyTo(Reserve(route, payload.Length, number));

    // Adds a message of the length and returns its bytes to fill; Shrink may shorten it before the next change.
    internal Span<byte> Reserve(int route, int length, int number = -1, ushort id = 0)
    {
        if (_count == _routes.Length) Grow();
        if (_bytes.Length - _tail < length)
        {
            var used = _tail - _head;
            var target = _bytes.Length - used >= length && _head > 0
                ? _bytes
                : new byte[Math.Max(Math.Max(_bytes.Length * 2, 256), used + length)];
            _bytes.AsSpan(_head, used).CopyTo(target);
            _bytes = target;
            for (var index = 0; index < _count; index++) _starts[Slot(index)] -= _head;
            _head = 0;
            _tail = used;
        }

        var slot = Slot(_count);
        _routes[slot] = route;
        _starts[slot] = _tail;
        _lengths[slot] = length;
        _numbers[slot] = number;
        _ids[slot] = id;
        _acknowledged[slot] = 0;
        _done[slot] = false;
        _cancelled[slot] = false;
        _codes[slot] = string.Empty;
        var bytes = _bytes.AsSpan(_tail, length);
        _tail += length;
        _count++;
        return bytes;
    }

    // Shortens the newest message to the length.
    internal void Shrink(int length)
    {
        var slot = Slot(_count - 1);
        _tail -= _lengths[slot] - length;
        _lengths[slot] = length;
    }

    // Removes the newest messages down to the count; none of them may be started.
    internal void Truncate(int count)
    {
        while (_count > count)
        {
            _tail = _starts[Slot(_count - 1)];
            _count--;
        }
    }

    private void Grow()
    {
        var size = _routes.Length * 2;
        var routes = new int[size];
        var starts = new int[size];
        var lengths = new int[size];
        var numbers = new int[size];
        var ids = new ushort[size];
        var acknowledged = new int[size];
        var done = new bool[size];
        var cancelled = new bool[size];
        var codes = new string[size];
        var packets = new long[size];
        for (var index = 0; index < _count; index++)
        {
            var slot = Slot(index);
            routes[index] = _routes[slot];
            starts[index] = _starts[slot];
            lengths[index] = _lengths[slot];
            numbers[index] = _numbers[slot];
            ids[index] = _ids[slot];
            acknowledged[index] = _acknowledged[slot];
            done[index] = _done[slot];
            cancelled[index] = _cancelled[slot];
            codes[index] = _codes[slot];
            packets[index] = _packets[slot];
        }

        _routes = routes;
        _starts = starts;
        _lengths = lengths;
        _numbers = numbers;
        _ids = ids;
        _acknowledged = acknowledged;
        _done = done;
        _cancelled = cancelled;
        _codes = codes;
        _packets = packets;
        _first = 0;
    }

    // Removes the head message of a datagram transport.
    internal void Pop()
    {
        RemoveHead();
        if (Cursor > 0) Cursor--;
    }

    private void RemoveHead()
    {
        _head += _lengths[_first];
        _first = Slot(1);
        _count--;
        _firstSerial++;
        if (_count == 0) _head = _tail = 0;
    }

    // Keeps the message being written on a stream or message transport, completely written in the packet, until the
    // peer acknowledges that packet.
    internal void MarkWritten(long packet)
    {
        _packets[Slot(Written)] = packet;
        Written++;
        Started = false;
        Offset = 0;
    }

    // Removes the written messages whose last packet the peer acknowledged with the packet at the index.
    internal void Release(long acknowledged)
    {
        while (Written > 0 && _packets[_first] <= acknowledged)
        {
            RemoveHead();
            Written--;
        }
    }

    // Moves the datagram cursor past a message whose last new fragment is sent.
    internal void Advance()
    {
        Cursor++;
        CursorStarted = false;
        CursorOffset = 0;
    }

    // Acknowledges a fragment of the message with the serial. Returns true when that completes the message, with its
    // route and topic state number.
    internal bool Acknowledge(long serial, int length, out int route, out int number)
    {
        route = number = -1;
        var index = serial - _firstSerial;
        if (index < 0 || index >= _count) return false;
        var slot = Slot((int)index);
        if (_done[slot]) return false;
        _acknowledged[slot] += length;
        if (_acknowledged[slot] != _lengths[slot]) return false;
        _done[slot] = true;
        route = _routes[slot];
        number = _numbers[slot];
        return true;
    }

    // Removes the acknowledged messages at the head.
    internal void PopDone()
    {
        while (_count > 0 && _done[_first]) Pop();
    }

    // Queues a lost fragment of a held message to be resent.
    internal void Lose(long serial, int offset, int length)
    {
        var index = serial - _firstSerial;
        if (index >= 0 && index < _count) Lost.Add(serial, offset, length);
    }

    // Finds the held message with the serial; false when it is no longer held.
    internal bool Find(long serial, out int index)
    {
        var relative = serial - _firstSerial;
        index = (int)relative;
        return relative >= 0 && relative < _count;
    }

    // The serial of the first message held.
    internal long FirstSerial => _firstSerial;

    // The serial after the last message the peer can have received completely: on a stream or message transport the
    // first one not completely written, on a datagram transport the first one whose fragments were not all sent once.
    internal long SentSerial(bool datagram) => _firstSerial + (datagram ? Cursor : Written);

    // A resumed session sends again from the message with the serial: the earlier ones, which the peer received, leave, and
    // every later one is sent anew from offset 0, unwritten and unacknowledged (specs/Network.md#resuming).
    internal void Rewind(long serial)
    {
        while (_count > 0 && _firstSerial < serial) RemoveHead();
        Written = 0;
        Started = false;
        Offset = 0;
        Cursor = 0;
        CursorStarted = false;
        CursorOffset = 0;
        Lost.Clear();
        for (var index = 0; index < _count; index++)
        {
            var slot = Slot(index);
            _acknowledged[slot] = 0;
            _done[slot] = _cancelled[slot];
        }
    }

    // Drops every message; the serials continue, so a barrier below them stays open.
    internal void Clear()
    {
        _firstSerial += _count;
        _head = _tail = _first = _count = 0;
        Written = 0;
        Started = false;
        Offset = 0;
        Cursor = 0;
        CursorStarted = false;
        CursorOffset = 0;
        Lost.Clear();
    }
}

// A FIFO of byte ranges of messages to resend: the message key, the offset and the length.
internal sealed class GesNetworkRanges
{
    private long[] _messages = new long[8];
    private int[] _offsets = new int[8];
    private int[] _lengths = new int[8];
    private int _first;
    private int _count;

    internal int Count => _count;

    internal long Message => _messages[_first];

    internal int Offset => _offsets[_first];

    internal int Length => _lengths[_first];

    internal void Add(long message, int offset, int length)
    {
        if (_count == _messages.Length)
        {
            var size = _messages.Length * 2;
            var messages = new long[size];
            var offsets = new int[size];
            var lengths = new int[size];
            for (var index = 0; index < _count; index++)
            {
                var slot = (_first + index) & (_messages.Length - 1);
                messages[index] = _messages[slot];
                offsets[index] = _offsets[slot];
                lengths[index] = _lengths[slot];
            }

            _messages = messages;
            _offsets = offsets;
            _lengths = lengths;
            _first = 0;
        }

        var target = (_first + _count) & (_messages.Length - 1);
        _messages[target] = message;
        _offsets[target] = offset;
        _lengths[target] = length;
        _count++;
    }

    // Removes the first bytes of the head range, and the range once none remain; a range of length 0 is removed.
    internal void Consume(int length)
    {
        _offsets[_first] += length;
        _lengths[_first] -= length;
        if (_lengths[_first] > 0) return;
        _first = (_first + 1) & (_messages.Length - 1);
        _count--;
    }

    internal void Clear() => _first = _count = 0;
}

// The message of a latest route being sent and the newer one waiting in its place. On a datagram transport the
// current message stays after it is sent once, so its lost ranges can be resent until a newer message replaces it. A send
// route's slot copies the payloads, a topic's refers to the published states.
internal sealed class GesNetworkLatestSlot(bool datagram)
{
    private byte[] _current = [];
    private byte[] _waiting = [];
    private GesNetworkTopicState? _currentState;
    private GesNetworkTopicState? _waitingState;

    // The states of a topic; null for a send route.
    internal GesNetworkStateShare? Share { get; set; }

    internal int CurrentLength;
    internal bool HasCurrent;
    internal bool Started;
    internal int Offset;
    internal ushort Id;
    internal int WaitingLength;
    internal bool HasWaiting;
    internal ushort NextId;

    // On a datagram transport: whether every fragment of the current message is sent once, and its lost ranges.
    internal bool Sent;
    internal readonly GesNetworkRanges Lost = new();

    internal ReadOnlySpan<byte> Current => _current.AsSpan(0, CurrentLength);

    internal GesNetworkTopicState CurrentState => _currentState!;

    // Whether the current message has fragments to send, new or lost.
    internal bool HasPending => (HasCurrent && !Sent) || Lost.Count > 0;

    // Whether the current or the waiting message is a tick member. A later message that replaces an unstarted member
    // takes its membership, so the tick names the newest state.
    internal bool CurrentMember;
    internal bool WaitingMember;

    // Whether a message was ever completely sent: Id then names the newest one.
    internal bool HasSent;

    // The reliable serial below which every message must be written, on a datagram transport acknowledged, before the current
    // or the waiting message starts: the store frames queued before it (specs/Network.md#store-frames).
    internal long Barrier;
    internal long WaitingBarrier;

    // On a stream or message transport: whether the current buffer still holds the last completely written message, which a
    // resumed session sends again.
    private bool _resendable;

    internal void Set(ReadOnlySpan<byte> payload, bool member = false, long barrier = 0)
    {
        ref byte[] target = ref _current;
        if (Queue(payload.Length, member, barrier)) target = ref _waiting;
        if (target.Length < payload.Length) target = new byte[Math.Max(payload.Length, target.Length * 2)];
        payload.CopyTo(target);
    }

    internal void Set(GesNetworkTopicState state, bool member = false, long barrier = 0)
    {
        if (Queue(state.Length, member, barrier)) Share!.Put(ref _waitingState, state);
        else Share!.Put(ref _currentState, state);
    }

    // Makes room for a new message: true when it waits behind the one being sent, false when it is the current one.
    private bool Queue(int length, bool member, long barrier)
    {
        Lost.Clear();
        if (HasCurrent && Started && !Sent)
        {
            WaitingBarrier = barrier;
            WaitingLength = length;
            WaitingMember = member || (HasWaiting && WaitingMember);
            HasWaiting = true;
            return true;
        }

        _resendable = false;
        CurrentMember = member || (HasCurrent && !Started && CurrentMember);
        Barrier = barrier;
        CurrentLength = length;
        HasCurrent = true;
        Started = Sent = false;
        Offset = 0;
        return false;
    }

    // Moves the waiting message into the place of the current one.
    private void TakeWaiting()
    {
        (_current, _waiting) = (_waiting, _current);
        Share?.Drop(ref _currentState);
        (_currentState, _waitingState) = (_waitingState, null);
        CurrentLength = WaitingLength;
        Barrier = WaitingBarrier;
        HasWaiting = false;
    }

    // Ends the current message once every fragment is sent and moves the waiting one in its place. On a datagram
    // transport a message without a waiting successor stays current for resends.
    internal void Complete()
    {
        Started = false;
        Offset = 0;
        HasSent = true;
        if (HasWaiting)
        {
            TakeWaiting();
            CurrentMember = WaitingMember;
            Lost.Clear();
            return;
        }

        CurrentMember = false;
        if (datagram)
        {
            Started = Sent = true;
            return;
        }

        HasCurrent = false;
        _resendable = true;
    }

    // Queues a lost fragment for resending while its message is still current and no newer one waits.
    internal void Lose(ushort id, int offset, int length)
    {
        if (HasCurrent && Started && Id == id && !HasWaiting) Lost.Add(id, offset, length);
    }

    internal void Clear()
    {
        HasCurrent = HasWaiting = Started = Sent = CurrentMember = WaitingMember = HasSent = _resendable = false;
        Offset = 0;
        Lost.Clear();
        Share?.Drop(ref _currentState);
        Share?.Drop(ref _waitingState);
    }

    // A resumed session (specs/Network.md#resuming): the newest state, sent or not, is sent again in full under a restarted
    // numbering, since the drop may have lost it; no state is a tick member any longer.
    internal void Resume()
    {
        if (HasWaiting)
        {
            TakeWaiting();
            HasCurrent = true;
        }
        else if (_resendable)
        {
            HasCurrent = true;
        }

        Started = Sent = HasSent = CurrentMember = WaitingMember = _resendable = false;
        Offset = 0;
        NextId = Id = 0;
        Lost.Clear();
    }

    // Drops every message and restarts the numbering, as for a new session.
    internal void Reset()
    {
        Clear();
        NextId = Id = 0;
    }

    // Drops the messages not yet started; a started one is completed. Returns whether a dropped one was a tick member.
    internal bool DropUnstarted()
    {
        var member = HasWaiting && WaitingMember;
        HasWaiting = WaitingMember = false;
        Share?.Drop(ref _waitingState);
        if (Started) return member;
        member |= HasCurrent && CurrentMember;
        if (HasCurrent)
        {
            _resendable = false;
            Share?.Drop(ref _currentState);
        }

        HasCurrent = CurrentMember = false;
        return member;
    }
}

// A message being received in fragments.
internal sealed class GesNetworkReassembly
{
    private byte[] _buffer = [];

    internal bool Active;
    internal uint Channel;
    internal ushort Id;
    internal uint Total;
    internal int Received;
    internal ushort NextId;

    internal ReadOnlySpan<byte> Message => _buffer.AsSpan(0, Received);

    // Drops a partly received message; a new session also restarts the numbering.
    internal void Reset(bool numbering)
    {
        Active = false;
        Received = 0;
        if (numbering) NextId = 0;
    }

    internal void Start(uint channel, ushort id, uint total)
    {
        Active = true;
        Channel = channel;
        Id = id;
        Total = total;
        Received = 0;
    }

    internal void Append(ReadOnlySpan<byte> chunk)
    {
        var needed = Received + chunk.Length;
        if (_buffer.Length < needed)
        {
            var grown = new byte[(int)Math.Min(Total, Math.Max(needed, (long)_buffer.Length * 2))];
            _buffer.AsSpan(0, Received).CopyTo(grown);
            _buffer = grown;
        }

        chunk.CopyTo(_buffer.AsSpan(Received));
        Received = needed;
    }
}

// A message received in fragments in any order on a datagram transport: its bytes and which of them arrived. A latest
// route also keeps the id of the message it reported last.
internal sealed class GesNetworkPartial
{
    private byte[] _buffer = [];
    private byte[] _arrived = [];

    internal bool Active;
    internal uint Channel;
    internal ushort Id;
    internal uint Total;
    internal long Received;
    internal ushort Reported;
    internal bool HasReported;

    // Whether the sender cancelled the bulk message before it was reported.
    internal bool Cancelled;

    internal ReadOnlySpan<byte> Message => _buffer.AsSpan(0, (int)Total);

    // The bytes the message's storage holds.
    internal long Capacity => _buffer.Length + _arrived.Length;

    // Starts a message; its storage grows to exactly the total, which the caller counted as pending before.
    internal void Start(uint channel, ushort id, uint total)
    {
        if (_buffer.Length < total) _buffer = new byte[total];
        var bits = (int)((total + 7) / 8);
        if (_arrived.Length < bits) _arrived = new byte[bits];
        else Array.Clear(_arrived, 0, bits);
        Active = true;
        Cancelled = false;
        Channel = channel;
        Id = id;
        Total = total;
        Received = 0;
    }

    // Marks the message with the id cancelled and frees its storage; its fragments are ignored and it is skipped in
    // order.
    internal void Cancel(uint channel, ushort id)
    {
        FreeStorage();
        Active = Cancelled = true;
        Channel = channel;
        Id = id;
        Total = 0;
        Received = 0;
    }

    internal void FreeStorage()
    {
        _buffer = [];
        _arrived = [];
    }

    // Writes the bytes of a chunk that did not arrive before; bytes that did keep their first value. Runs of eight
    // bytes that share a bitmap byte are copied or skipped together.
    internal void Write(int offset, ReadOnlySpan<byte> chunk)
    {
        var end = offset + chunk.Length;
        var position = offset;
        while (position < end)
        {
            if ((position & 7) == 0 && end - position >= 8)
            {
                var run = position;
                while (end - run >= 8 && _arrived[run >> 3] == 0)
                {
                    _arrived[run >> 3] = 0xff;
                    run += 8;
                }

                if (run != position)
                {
                    chunk.Slice(position - offset, run - position).CopyTo(_buffer.AsSpan(position));
                    Received += run - position;
                    position = run;
                    continue;
                }

                if (_arrived[position >> 3] == 0xff)
                {
                    position += 8;
                    continue;
                }
            }

            var mask = (byte)(1 << (position & 7));
            ref var bits = ref _arrived[position >> 3];
            if ((bits & mask) == 0)
            {
                bits |= mask;
                _buffer[position] = chunk[position - offset];
                Received++;
            }

            position++;
        }
    }
}

// The reliable or bulk messages being received on a datagram transport: the window of ids from the next to report.
internal sealed class GesNetworkOrderedReceive
{
    internal const int Window = 8192;

    private readonly GesNetworkPartial?[] _messages = new GesNetworkPartial?[Window];

    // Delivered messages wait here for reuse, so a warmed session receives without allocating. The storage they keep
    // stays within the retention limit: a message whose storage would exceed it is kept without.
    private readonly Stack<GesNetworkPartial> _free = new();
    private readonly long _retention;
    private long _retained;

    internal ushort NextId;

    // The storage the messages kept for reuse hold.
    internal long Retained => _retained;

    internal GesNetworkOrderedReceive(long retention) => _retention = retention;

    internal GesNetworkPartial Message(ushort id)
    {
        ref var slot = ref _messages[id % Window];
        if (slot is not null) return slot;
        if (_free.Count == 0) return slot = new GesNetworkPartial();
        slot = _free.Pop();
        _retained -= slot.Capacity;
        return slot;
    }

    // Whether a message with the id is being received or was cancelled.
    internal bool Holds(ushort id) => _messages[id % Window] is { Active: true };

    // Frees the slot of a delivered message and keeps the message for reuse.
    internal void Release(GesNetworkPartial message)
    {
        message.Active = false;
        _messages[message.Id % Window] = null;
        if (_retained + message.Capacity > _retention) message.FreeStorage();
        _retained += message.Capacity;
        _free.Push(message);
    }

    // Drops the messages being received; a new session also restarts the numbering.
    internal void Reset(bool numbering)
    {
        for (var slot = 0; slot < Window; slot++)
            if (_messages[slot] is { } message) Release(message);
        if (numbering) NextId = 0;
    }

    // The next message to report when it is complete or cancelled; null otherwise.
    internal GesNetworkPartial? Ready => _messages[NextId % Window] is { Active: true } message && (message.Cancelled || message.Received == message.Total) ? message : null;
}
