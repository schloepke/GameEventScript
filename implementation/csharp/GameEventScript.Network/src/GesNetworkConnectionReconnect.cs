// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// Reconnecting (specs/Network.md#reconnecting): a client of a client end with a reconnect policy keeps its connection when
// the session's transport ends. It suspends, keeps what it queued and cached, and greets the server again over the next
// transport the end opens; the welcome starts a new session, which drops what the previous one queued and empties the
// caches.
public sealed partial class GesNetworkConnection
{
    // Whether the client end reconnects this connection; set once before the first transmission.
    internal bool Reconnects;

    // Whether the suspended connection has no transport: it sends nothing, times nothing out and ignores the end of the
    // transport until the end attaches the next one.
    private bool _detached;

    // The drop that suspended the connection: its code, its detail and whether the peer sent it.
    internal string DropCode { get; private set; } = string.Empty;

    internal string DropDetail { get; private set; } = string.Empty;

    internal bool DropByPeer { get; private set; }

    // Whether the suspended connection waits for the end to attach a transport.
    internal bool Detached => _detached;

    // Connected or suspended: sends, publishes and store requests queue within the connected limits.
    internal bool Live => State is GesNetworkState.Connected or GesNetworkState.Suspended;

    // A client greets the server: the first time and again after each attached transport while suspended.
    private bool AwaitsWelcome => State is GesNetworkState.Hello or GesNetworkState.Suspended;

    // Whether a drop with the code suspends instead of closing: only a session that reached connected reconnects, and only
    // after the transport ended, the peer stayed silent or the server restarts. A server with a resume window keeps the
    // session of a client that holds its key after the transport ended or the client stayed silent
    // (specs/Network.md#resuming).
    private bool Suspends(string code) =>
        State is GesNetworkState.Connected or GesNetworkState.Suspended
        && (_client
            ? Reconnects && code is GesNetworkCodes.TransportClosed or GesNetworkCodes.Timeout or GesNetworkCodes.Restarting
            : _resumeWindow > 0 && _resumeKey is not null && code is GesNetworkCodes.TransportClosed or GesNetworkCodes.Timeout);

    // Sets the token of the next hello.
    internal void SetToken(ReadOnlySpan<byte> token)
    {
        if (token.Length > GesNetworkWire.MaximumTokenBytes) throw new ArgumentException("A token holds at most 512 bytes.", nameof(token));
        _token = token.ToArray();
    }

    // Suspends after a drop: the transport and its handshake state are gone; queues, numbering and caches stay until the
    // next welcome.
    private void Suspend(string code, string detail, bool byPeer)
    {
        State = GesNetworkState.Suspended;
        _detached = true;
        _carrier = null;
        DropCode = code;
        DropDetail = detail;
        DropByPeer = byPeer;
        _closePending = false;
        _helloSent = false;
        _welcomePending = false;
        _retryPending = false;
        _retryAccepted = false;
        _helloSealed = false;
        _ephemeralStale = true;
        _encrypted = false;
        _sealing = false;
        _keys = null;
        if (!_pinned) _serverKey = null;
        _streamLength = 0;
        _sentCount = 0;
        _ackedIndex = -1;
        _receivedCount = 0;
        _ackDue = false;
        RoundTripMicroseconds = -1;
        _bulkWritten = 0;
        ResetDatagramTransport();
        SuspendLeases();
    }

    // Attaches the next transport at the time: the connection greets the server again, and the timeout counts from now.
    internal void Reattach(long now)
    {
        Advance(now);
        _lastReceive = _lastSend = _now;
        _detached = false;
    }

    // Gives up reconnecting: the connection closes with the code of the last drop, without a packet.
    internal void GiveUp()
    {
        if (State != GesNetworkState.Suspended) return;
        _detached = false;
        State = GesNetworkState.Closed;
        DropSending();
        ForgetParty();
        NotifyStoreWaiters();
        EndStoreSubscriptions();
        AddEvent(GesNetworkEventKind.Closed, -1, default, Counter.None, DropCode, DropDetail, DropByPeer);
        CloseLeases();
    }

    // A welcome after a reconnect starts a new session: what the previous one queued is dropped, the numbering of every
    // message, transfer, topic state and tick restarts, and the owner forgets the other side's subscriptions. The token and
    // the party values stay.
    private void ResetSession()
    {
        DropSending();
        _reliableBase = _sendReliable.NextSerial;
        _transferBase = _sendBulk.NextSerial;
        Array.Clear(_peerCancelled, 0, _peerCancelled.Length);
        foreach (var slot in _sendLatest) slot?.Reset();
        ResetTicks();
        _nextReliableId = 0;
        _nextBulkId = 0;
        _bulkIdsWrapped = false;
        _receiveReliable.Reset(true);
        _receiveBulk.Reset(true);
        foreach (var assembly in _receiveLatest) assembly?.Reset(true);
        ResetDatagramSession();
        foreach (var topic in _topics) topic?.Reset();
        ReceivedReliableCount = 0;
        ReceivedTransferCount = 0;
        UnholdAll();
        foreach (var link in _storeLinks)
        {
            foreach (var subscriber in link.Subscribers.Values) ReleaseSubscriber(link, subscriber);
            link.ClearSubscribers();
            link.Pending.Clear();
            link.StaticPending = false;
            link.LastNumber = 0;
            foreach (var message in link.Deferred) _storeDeferredBytes -= message.Length;
            link.Deferred.Clear();
            link.Fetches.Clear();
            link.IndexItems.Clear();
            link.Requested.Clear();
            link.Unsent.Clear();
            link.UnsentIds.Clear();
            link.Misses.Clear();
            link.MissIds.Clear();
            link.Forgotten.Clear();
            link.PushedPages.Clear();
            _storeIndexBytes -= link.IndexBytes + link.PushedBytes;
            link.IndexBytes = 0;
            link.PushedBytes = 0;
        }

        _pendingSubscriberCount = 0;
        RecountPending();
    }

    // After the connected event of a new session: every open change request is answered #unreachable, every cache is
    // emptied with reason reset, and the held messages ask again.
    private void ReportReset()
    {
        foreach (var (store, transaction) in _openChanges)
        {
            if (!ReserveEvent(GesNetworkEventKind.ChangeAnswered, store, 0, Counter.None, string.Empty, string.Empty, false, 0, transaction, (long)GesTransactionReason.Unreachable, out _))
            {
                Fail(GesNetworkCodes.QueueFull);
                return;
            }
        }

        _openChanges.Clear();
        for (var index = 0; index < _storeLinks.Length && State == GesNetworkState.Connected; index++)
        {
            var link = _storeLinks[index];
            if (link.Owner) continue;
            var entries = link.Cache.Entries;
            _storeBytes -= link.Bytes;
            link.Bytes = 0;
            link.Uses.Clear();
            if (entries.Count == 0) continue;
            var removed = new List<GesStoreRemoval>(entries.Count);
            foreach (var entry in entries) removed.Add(new GesStoreRemoval(entry.Handle.WithView(default, ""), GesStoreRemovalReason.Reset));
            removed.Sort(static (left, right) => left.Handle.CompareTo(right.Handle));
            link.Cache = link.EmptyCache();
            AddStoreUpdated(index, null, null, null, removed);
        }

        NotifyStoreWaiters();
    }

    // After the static subscriptions of a new session: the receiver's other subscriptions are sent again under their
    // numbers, in ascending order, each waiting for its answer.
    private void Resubscribe()
    {
        var live = new List<(ulong Number, int Index, GesSubscriptionTarget Target)>();
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            if (link.Owner) continue;
            foreach (var pair in link.Subscriptions)
                if (pair.Key > 0) live.Add((pair.Key, index, pair.Value.Target));
        }

        live.Sort(static (left, right) => left.Number.CompareTo(right.Number));
        foreach (var (number, index, target) in live)
        {
            if (State != GesNetworkState.Connected) return;
            _storeLinks[index].Subscriptions[number] = (target, false);
            if (!WriteSubscribe(index, number, target, false)) Fail(GesNetworkCodes.QueueFull);
        }
    }

    // The pending received bytes after a new session dropped the messages being received: the events not yet taken.
    private void RecountPending()
    {
        _pending = 0;
        _pendingBulk = 0;
        for (var position = _eventHead; position < _eventCount; position++)
        {
            ref readonly var entry = ref _events[position];
            if (entry.Counter == Counter.Pending) _pending += entry.Length;
            else if (entry.Counter == Counter.Bulk) _pendingBulk += entry.Length;
        }
    }
}
