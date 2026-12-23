// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Security.Cryptography;
using GameEventScript.Api;

namespace GameEventScript.Network;

/// <summary>
/// One side of a network session: a synchronous state machine without threads, sockets or clocks. The host passes
/// received bytes and the current time, takes events and takes packets to transmit. Times are microseconds of a
/// monotonic clock chosen by the host. Not thread-safe; one caller at a time.
/// </summary>
public sealed partial class GesNetworkConnection
{
    private const long MicrosecondsPerSecond = 1_000_000;
    private const int SendTimeWindow = 256;
    private const int MaxPendingEvents = 65536;

    // While a receiving connection of the pair or the simulator takes no bytes and this many packets wait for it, the
    // sending connection keeps its further packets, as with a socket whose peer stops reading; only the close packet of a
    // closed connection still leaves.
    internal const int HeldPackets = 64;

    private readonly bool _client;
    private readonly GesNetworkTransport _transport;
    private readonly int _maxPacket;
    private readonly long _maxPending;
    private readonly long _framesPerSecond;
    private readonly long _maxSendQueue;
    private readonly long _timeout;
    private readonly long _keepalive;
    private readonly long _ackDelay;
    private readonly long _maxBaseline;
    private long _baselineLimit;
    private readonly long _maxTransfer;
    private readonly bool _deflate;
    private long _peerTransferLimit;
    private bool _peerDeflate;

    private readonly int _routeCount;
    // Routes and store channels: a store's channel follows the routes (specs/Network.md#store-frames).
    private readonly int _channelCount;
    private readonly GesNetworkClass[] _classes;
    private readonly bool[] _localSends;
    // Whether this is the server of a network with `trim text from client`, which trims the client's change requests, and the
    // payload of the last message a Text was trimmed in.
    private readonly bool _trimsChanges;
    private byte[] _trimmed = [];
    private readonly long[] _maxBytes;
    private readonly GesNetworkTopic?[] _topics;

    private byte[] _token = [];
    private bool _helloSent;
    private bool _welcomePending;
    private int _peerPacketLimit = GesNetworkWire.MinimumPacketBytes;

    private bool _closePending;
    private string _closeCode = string.Empty;
    private byte[] _closeDetail = [];
    private string? _closeCause;

    private long _now;
    private long _lastReceive;
    private long _lastSend;

    private readonly GesNetworkSendQueue _sendReliable = new();
    private readonly GesNetworkSendQueue _sendBulk = new(preassigned: true);
    private readonly GesNetworkLatestSlot?[] _sendLatest;
    private ushort _nextReliableId;
    private ushort _nextBulkId;
    // Set once the bulk ids wrapped around, so every id may name a transfer of this side.
    private bool _bulkIdsWrapped;

    private readonly GesNetworkReassembly _receiveReliable = new();
    private readonly GesNetworkReassembly _receiveBulk = new();
    private readonly GesNetworkReassembly?[] _receiveLatest;

    private long _sentCount;
    private readonly long[] _sendTimes = new long[SendTimeWindow];
    // Whether the sent packet asked for acknowledgement; only those give a round-trip sample.
    private readonly bool[] _sendAsks = new bool[SendTimeWindow];
    private long _ackedIndex = -1;
    private long _receivedCount;
    private bool _ackDue;
    private long _ackDeadline;

    private long _frameUnits;
    private long _packetFrames;
    private long _budget;
    private long _budgetUnits;

    private EventEntry[] _events = new EventEntry[8];
    private int _eventHead;
    private int _eventCount;
    private byte[] _arena = [];
    private int _arenaLength;
    private long _pending;
    private long _pendingBulk;

    private byte[] _stream = [];
    private int _streamLength;

    private GesNetworkConnection(GesBoundNetwork network, bool client, ReadOnlySpan<byte> token, long now, GesNetworkOptions options)
    {
        Network = network ?? throw new ArgumentNullException(nameof(network));
        if (options is null) throw new ArgumentNullException(nameof(options));
        options.Validate();
        _client = client;
        _trimsChanges = !client && network.Network.TrimsText;
        _transport = options.Transport;
        _datagram = _transport == GesNetworkTransport.Datagram;
        _maxPacket = options.PacketLimit;
        _framesPerSecond = options.MaxFramesPerSecond;
        _timeout = options.TimeoutMicroseconds;
        _keepalive = options.KeepaliveMicroseconds;
        _ackDelay = options.AckDelayMicroseconds;
        _budget = options.SendBudgetBytesPerSecond;
        _deflate = options.DeflateTransfers;

        var routes = network.Network.Routes;
        // Both sides send and receive store frames.
        var storeFrames = GesNetworkStoreLink.FrameLimitOf(network);
        // Unset limits grow to the largest message of the network they bound.
        long received = storeFrames, sent = storeFrames, baseline = 0, transfer = 0;
        for (var index = 0; index < routes.Count; index++)
        {
            var route = routes[index];
            var bytes = network.Roots[index].MaxByteCount;
            var publishes = route.Verb == GesNetworkVerb.Publishes;
            var local = route.Side == GesNetworkSide.Client == client;
            if (publishes) baseline = Math.Max(baseline, bytes);
            if (route.DeliveryClass == GesNetworkClass.Bulk) transfer = Math.Max(transfer, bytes);
            else if (!local) received = Math.Max(received, publishes ? bytes + 1 : bytes);
            else
            {
                // A send that carries state queues its message after the store frames, so both must fit together.
                var reliable = route.DeliveryClass == GesNetworkClass.Reliable ? publishes ? bytes + 1 : bytes : 0;
                sent = Math.Max(sent, network.CarriesState(index) && network.Stores.Count > 0 ? reliable + storeFrames : reliable);
            }
        }

        _maxPending = Derived(options.MaxPendingReceiveBytes, GesNetworkOptions.DefaultPendingReceiveBytes, received, GesNetworkOptions.MaximumBytes);
        _maxSendQueue = Derived(options.MaxSendQueueBytes, GesNetworkOptions.DefaultSendQueueBytes, sent, GesNetworkOptions.MaximumBytes);
        _maxBaseline = Derived(options.MaxBaselineBytes, GesNetworkOptions.DefaultBaselineBytes, baseline, GesNetworkWire.MaximumBaselineBytes);
        _maxTransfer = Derived(options.MaxTransferBytes, GesNetworkOptions.DefaultTransferBytes, transfer, GesNetworkWire.MaximumTransferBytes);
        _routeCount = routes.Count;
        _channelCount = _routeCount + network.Stores.Count;
        _classes = new GesNetworkClass[_channelCount];
        _localSends = new bool[_channelCount];
        _maxBytes = new long[_channelCount];
        _sendLatest = new GesNetworkLatestSlot?[_routeCount];
        _receiveLatest = new GesNetworkReassembly?[_routeCount];
        _topics = new GesNetworkTopic?[_channelCount];
        // Only a datagram connection records its packets and restores the order of what it receives.
        var datagramRoutes = _datagram ? _routeCount : 0;
        var records = _datagram ? RecordedPackets : 0;
        var fragments = _datagram ? RecordedFragments : 0;
        _partialLatest = new GesNetworkPartial?[datagramRoutes];
        _owed = new bool[datagramRoutes];
        _owedNumbers = new ushort[datagramRoutes];
        _recordTimes = new long[records];
        _recordAsks = new bool[records];
        _recordOutstanding = new bool[records];
        _recordFragments = new long[records];
        _recordFragmentCounts = new int[records];
        _fragmentLanes = new int[fragments];
        _fragmentKeys = new long[fragments];
        _fragmentOffsets = new int[fragments];
        _fragmentLengths = new int[fragments];
        if (_datagram)
        {
            _orderedReliable = new GesNetworkOrderedReceive(_maxPending);
            _orderedBulk = new GesNetworkOrderedReceive(MaxPendingBulk);
        }

        for (var index = 0; index < _routeCount; index++)
        {
            var route = routes[index];
            _classes[index] = route.DeliveryClass;
            _localSends[index] = route.Side == GesNetworkSide.Client == client;
            _maxBytes[index] = network.Roots[index].MaxByteCount;
            if (route.Verb == GesNetworkVerb.Publishes)
            {
                // A topic message adds its mode byte; a client's own topics are always subscribed.
                _maxBytes[index]++;
                if (_localSends[index]) _stateShare ??= new GesNetworkStateShare(false);
                _topics[index] = new GesNetworkTopic(network.Roots[index], client, _localSends[index] ? _stateShare : null);
            }

            if (route.DeliveryClass != GesNetworkClass.Latest) continue;
            if (_localSends[index]) _sendLatest[index] = new GesNetworkLatestSlot(_datagram) { Share = _topics[index]?.Share };
            else if (_datagram) _partialLatest[index] = new GesNetworkPartial();
            else _receiveLatest[index] = new GesNetworkReassembly();
        }

        // A store channel is reliable, and both sides send on it.
        _storeLinks = new GesNetworkStoreLink[network.Stores.Count];
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var store = network.Stores[index];
            _classes[_routeCount + index] = GesNetworkClass.Reliable;
            _maxBytes[_routeCount + index] = storeFrames;
            _storeLinks[index] = new GesNetworkStoreLink(store, network.Views(store.Type.Name), store.Side == GesNetworkSide.Client == client, storeFrames);
        }

        if (network.HasLeaseStores)
            foreach (var link in _storeLinks)
                if (link.Owner && link.Type.IsLease) link.LeaseRoot = _storeLinks[network.Views(link.Type.Root!.Name)[0].Index];

        _maxStoreBytes = options.MaxStoreBytes;
        _maxSubscriptions = options.MaxSubscriptions;
        _maxSubscribedBytes = options.MaxSubscribedBytes;
        _lastStates = new GesNetworkTopicState?[_routeCount];
        _hasLast = new bool[_routeCount];
        _stageKinds = new byte[_routeCount];
        _stageStates = new GesNetworkTopicState?[_routeCount];
        _tickMembers = new bool[_routeCount];
        _tickUnsent = new bool[_routeCount];
        _tickNames = new ushort[_routeCount];
        _heldRecords = new byte[]?[_routeCount];
        _heldLengths = new int[_routeCount];
        _heldNumbers = new ushort[_routeCount];
        _held = new bool[_routeCount];
        _reportedNumbers = new ushort[_routeCount];
        _reported = new bool[_routeCount];
        _heldTickRoutes = new int[_routeCount];
        _heldTickStates = new ushort[_routeCount];

        if (token.Length > GesNetworkWire.MaximumTokenBytes) throw new ArgumentException("A token holds at most 512 bytes.", nameof(token));
        _token = token.ToArray();
        if (client)
        {
            var security = options.ClientSecurity ?? throw new ArgumentException("A client needs a security.", nameof(options));
            _minimumSecurity = security.Level;
            _pinned = _minimumSecurity == GesNetworkSecurity.Verified;
            _serverKey = _pinned ? security.ServerPublicKey.ToArray() : null;
        }
        else
        {
            var security = options.ServerSecurity ?? throw new ArgumentException("A server needs a security.", nameof(options));
            _key = security.ServerKey;
            _minimumSecurity = _key is null ? GesNetworkSecurity.None : GesNetworkSecurity.Encrypted;
        }

        _resumeWindow = client ? 0 : options.ResumeWindowMicroseconds;
        _testKeys = options.InsecureTestKeySeed.HasValue;
        _testKeySeed = options.InsecureTestKeySeed.GetValueOrDefault();
        _now = _lastReceive = _lastSend = now;
        _frameUnits = _framesPerSecond * MicrosecondsPerSecond;
        _budgetUnits = BudgetCapacity;
        State = client ? GesNetworkState.Hello : GesNetworkState.AwaitHello;
    }

    /// <summary>Creates the client side of a session, which sends <c>hello</c> on its first transmission.</summary>
    /// <param name="network">The bound network both sides share.</param>
    /// <param name="token">The token the server's host receives with <c>connecting</c>, at most 512 bytes.</param>
    /// <param name="now">The current time in microseconds.</param>
    /// <param name="options">The limits, transport and <see cref="GesNetworkOptions.ClientSecurity"/>.</param>
    /// <returns>The new connection in state <see cref="GesNetworkState.Hello"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="network"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">The token or an option is out of range, or the client security is unset.</exception>
    public static GesNetworkConnection CreateClient(GesBoundNetwork network, ReadOnlySpan<byte> token, long now, GesNetworkOptions options) =>
        new(network, true, token, now, options);

    /// <summary>Creates the server side of a session for one client.</summary>
    /// <param name="network">The bound network both sides share.</param>
    /// <param name="now">The current time in microseconds.</param>
    /// <param name="options">The limits, transport and <see cref="GesNetworkOptions.ServerSecurity"/>.</param>
    /// <returns>The new connection in state <see cref="GesNetworkState.AwaitHello"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="network"/> or <paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">An option is out of range, or the server security is unset.</exception>
    public static GesNetworkConnection CreateServer(GesBoundNetwork network, long now, GesNetworkOptions options) =>
        new(network, false, default, now, options);

    /// <summary>Gets the bound network of the session.</summary>
    public GesBoundNetwork Network { get; }

    /// <summary>Gets whether this is the client side.</summary>
    public bool IsClient => _client;

    /// <summary>Gets the transport the packets of <see cref="Transmit"/> and <see cref="Receive"/> are framed for.</summary>
    public GesNetworkTransport Transport => _transport;

    /// <summary>Gets the largest packet this side receives and sends in bytes.</summary>
    public int MaxPacketBytes => _maxPacket;

    private GesNetworkState _state;

    /// <summary>
    /// Gets the connection state. A server connection whose client resumed an earlier session reports the state of that
    /// session, which its transport now carries (specs/Network.md#resuming).
    /// </summary>
    public GesNetworkState State
    {
        get => _forward is null ? _state : Target?._state ?? GesNetworkState.Closed;
        private set => _state = value;
    }

    /// <summary>Gets the latest time passed to the connection in microseconds.</summary>
    public long Now => Target?._now ?? _now;

    /// <summary>Gets the smoothed round-trip time in microseconds, or -1 before the first sample.</summary>
    public long RoundTripMicroseconds { get; private set; } = -1;

    /// <summary>Gets the received bytes of incomplete messages and transfers and of undelivered events.</summary>
    public long PendingReceiveBytes => _pending + _pendingBulk;

    // The reliable messages (store frames included) and the bulk transfers (cancelled ones included) completely
    // received from the peer, in order: the next id of each is its count modulo 65536 (specs/Network.md#retention).
    internal long ReceivedReliableCount { get; private set; }

    internal long ReceivedTransferCount { get; private set; }

    /// <summary>
    /// Gets the queued reliable and bulk bytes the peer has not yet completely acknowledged, on every transport: sent
    /// messages and transfers stay queued until then.
    /// </summary>
    public long QueuedSendBytes => _sendReliable.Bytes + _sendBulk.Bytes;

    /// <summary>
    /// Gets whether <see cref="Receive"/> takes further bytes. On a stream or message transport it is false while the
    /// frame bucket holds less than one frame, after the frames received drew it down; leave the bytes unread until
    /// <see cref="Advance"/> refilled the bucket, which <see cref="NextDeadline"/> includes. Always true on a datagram
    /// transport.
    /// </summary>
    public bool CanReceive => _forward is not null ? Target?.CanReceive ?? true : _datagram || State == GesNetworkState.Closed || _frameUnits >= MicrosecondsPerSecond;

    // The time at which the frame bucket of a stream or message connection holds a frame again.
    internal long FrameRefill => _frameUnits >= MicrosecondsPerSecond ? _now : _now + (MicrosecondsPerSecond - _frameUnits + _framesPerSecond - 1) / _framesPerSecond;

    /// <summary>
    /// Gets or sets the send budget in bytes per second; 0 for none. The host may change it at any time, for example
    /// from <see cref="RoundTripMicroseconds"/>; this is the congestion hook.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative or above 1073741824.</exception>
    public long SendBudgetBytesPerSecond
    {
        get => _budget;
        set
        {
            if (value is < 0 or > GesNetworkOptions.MaximumBytes) throw new ArgumentOutOfRangeException(nameof(value));
            if (_budget == 0) _budgetUnits = BudgetCapacity;
            _budget = value;
        }
    }

    /// <summary>
    /// Gets the latest time at which <see cref="Advance"/> must be called: the timeout, keepalive, acknowledgement,
    /// budget refill or, while <see cref="CanReceive"/> is false, the frame refill, and on a datagram transport also the repetition of <c>hello</c>, loss detection or probe timeout;
    /// <see cref="long.MaxValue"/> once closed.
    /// </summary>
    public long NextDeadline
    {
        get
        {
            if (_forward is not null) return Target?.NextDeadline ?? long.MaxValue;
            if (State == GesNetworkState.Closed || _detached) return long.MaxValue;
            var deadline = _timeout != 0 ? _lastReceive + _timeout : long.MaxValue;
            if (State == GesNetworkState.Connected && _keepalive != 0) deadline = Math.Min(deadline, _lastSend + _keepalive);
            if (_ackDue) deadline = Math.Min(deadline, _ackDeadline);
            if (_budget > 0 && _budgetUnits < 0 && HasPendingFrames())
                deadline = Math.Min(deadline, _now + (-_budgetUnits + _budget - 1) / _budget);
            if (!_datagram && _frameUnits < MicrosecondsPerSecond)
                deadline = Math.Min(deadline, FrameRefill);
            if (_datagram) deadline = Math.Min(deadline, DatagramDeadline());
            return deadline;
        }
    }

    private long SendPacketLimit => Math.Min(_maxPacket, _peerPacketLimit);

    private long BudgetCapacity => SendPacketLimit * MicrosecondsPerSecond;

    /// <summary>Moves the connection to the current time and closes it with <c>network.timeout</c> when the peer stayed silent.</summary>
    /// <param name="now">The current time in microseconds, not earlier than <see cref="Now"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="now"/> is earlier than <see cref="Now"/>.</exception>
    public void Advance(long now)
    {
        if (now < _now) throw new ArgumentOutOfRangeException(nameof(now), "Time does not go back.");
        if (_forward is not null)
        {
            _now = now;
            Target?.Advance(Math.Max(now, Target._now));
            return;
        }

        var elapsed = now - _now;
        _now = now;
        _frameUnits = Refill(_frameUnits, _framesPerSecond * MicrosecondsPerSecond, elapsed, _framesPerSecond);
        _budgetUnits = _budget == 0 ? BudgetCapacity : Refill(_budgetUnits, BudgetCapacity, elapsed, _budget);
        if (State != GesNetworkState.Closed && !_detached && _timeout != 0 && now - _lastReceive >= _timeout) CloseLocal(GesNetworkCodes.Timeout, string.Empty, true);
        else if (_datagram) AdvanceDatagram();
    }

    /// <summary>
    /// Sends a payload on a route this side sends. On a bulk route the payload is a transfer: it is hashed, compressed
    /// when that is shorter and both sides allow it, and gets its id at once (<see cref="LastTransferId"/>). Never
    /// throws; the status tells the result.
    /// </summary>
    /// <param name="route">The route index of a <c>sends</c> route of this side.</param>
    /// <param name="payload">The encoded root value; it is copied.</param>
    /// <returns>The send status.</returns>
    public GesNetworkSendStatus Send(int route, ReadOnlySpan<byte> payload)
    {
        if ((uint)route >= (uint)_routeCount || !_localSends[route] || _topics[route] is not null) return GesNetworkSendStatus.InvalidRoute;
        if (!Live) return GesNetworkSendStatus.NotConnected;
        // Bulk routes carry no state; on the others every refusal comes before the companion state is queued.
        if (_classes[route] == GesNetworkClass.Bulk) return SendTransfer(route, payload);

        if (payload.Length > _maxBytes[route]) return GesNetworkSendStatus.MessageTooLarge;
        GesNetworkSendStatus status;
        if (_sendLatest[route] is { } slot)
        {
            if ((status = SendState(route, payload, 0, 0)) != GesNetworkSendStatus.Queued) return status;
            slot.Set(payload, false, _storeBarrier);
            return GesNetworkSendStatus.Queued;
        }

        if (_sendReliable.Count >= GesNetworkSendQueue.MaximumReliable || _sendReliable.Bytes + payload.Length > _maxSendQueue) return GesNetworkSendStatus.QueueFull;
        if ((status = SendState(route, payload, 1, payload.Length)) != GesNetworkSendStatus.Queued) return status;
        _sendReliable.Enqueue(route, payload);
        return GesNetworkSendStatus.Queued;
    }

    /// <summary>
    /// Publishes a state on a topic this side publishes. The receiver gets the full record; on the wire it travels as a
    /// delta against a confirmed earlier state when that is shorter. Never throws; the status tells the result.
    /// </summary>
    /// <param name="route">The route index of a <c>publishes</c> route of this side.</param>
    /// <param name="payload">The full record of the topic's schema; it is copied and not validated.</param>
    /// <returns>The send status; <see cref="GesNetworkSendStatus.NotSubscribed"/> for a server topic the client is not subscribed to.</returns>
    public GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload)
    {
        GesNetworkTopicState? state = null;
        var status = Publish(route, payload, ref state);
        if (state is not null) _stateShare!.Release(state);
        return status;
    }

    // Publishes a record; the first connection that takes it finds or makes its state, which the caller hands to the further
    // connections of the end and releases.
    internal GesNetworkSendStatus Publish(int route, ReadOnlySpan<byte> payload, ref GesNetworkTopicState? state)
    {
        if ((uint)route >= (uint)_routeCount || !_localSends[route] || _topics[route] is not { } topic) return GesNetworkSendStatus.InvalidRoute;
        if (!Live) return GesNetworkSendStatus.NotConnected;
        if (!topic.Subscribed) return GesNetworkSendStatus.NotSubscribed;
        if (payload.Length >= _maxBytes[route]) return GesNetworkSendStatus.MessageTooLarge;
        GesNetworkSendStatus status;
        if (_sendLatest[route] is { } slot)
        {
            if ((status = SendState(route, payload, 0, 0)) != GesNetworkSendStatus.Queued) return status;
            state ??= StateOf(topic, route, payload);
            KeepLast(route, state);
            if (_tickOpen) StageState(route, state);
            else slot.Set(state, false, _storeBarrier);
            return GesNetworkSendStatus.Queued;
        }

        state ??= StateOf(topic, route, payload);
        var message = topic.Encode(state, Acknowledged, topic.Next, 0);
        var length = message.Length;
        if (_sendReliable.Count >= GesNetworkSendQueue.MaximumReliable || _sendReliable.Bytes + length > _maxSendQueue) status = GesNetworkSendStatus.QueueFull;
        else status = SendState(route, payload, 1, length);
        if (status == GesNetworkSendStatus.Queued)
        {
            var bytes = _sendReliable.Reserve(route, length, topic.Next);
            bytes[0] = message.Mode;
            message.Body.CopyTo(bytes.Slice(1));
            topic.Add(state, _baselineLimit, topic.Next++);
        }

        topic.Share!.Release(ref message);
        return status;
    }

    private static GesNetworkTopicState StateOf(GesNetworkTopic topic, int route, ReadOnlySpan<byte> payload) => topic.Share!.Take(route, payload);

    // The newest packet whose acknowledgement confirms topic states; a datagram transport confirms each state itself.
    private long Acknowledged => _datagram ? -1 : _ackedIndex;

    // The published states: those of the server end, which sets them before the connection publishes, else the connection's own.
    private GesNetworkStateShare? _stateShare;

    internal void ShareStates(GesNetworkStateShare share)
    {
        _stateShare = share;
        for (var route = 0; route < _routeCount; route++)
        {
            if (_topics[route] is not { Share: not null } topic) continue;
            topic.Share = share;
            if (_sendLatest[route] is { } slot) slot.Share = share;
        }
    }

    // A closed session holds no published state.
    private void ReleaseStates()
    {
        if (_stateShare is not { } share) return;
        for (var route = 0; route < _routeCount; route++)
        {
            _topics[route]?.ReleaseStates();
            share.Drop(ref _lastStates[route]);
            share.Drop(ref _stageStates[route]);
        }
    }

    /// <summary>Subscribes the client to a topic the server publishes. Sends nothing by itself; does nothing when subscribed.</summary>
    /// <param name="route">The route index of a topic the server publishes.</param>
    /// <exception cref="InvalidOperationException">This is a client connection.</exception>
    /// <exception cref="ArgumentException">The route is no topic the server publishes.</exception>
    public void Subscribe(int route) => ServerTopic(route).Subscribed = true;

    /// <summary>
    /// Unsubscribes the client from a topic the server publishes: drops its waiting latest state and the ring of sent
    /// states. A latest state already started and queued reliable states are still sent. Does nothing when not subscribed.
    /// </summary>
    /// <param name="route">The route index of a topic the server publishes.</param>
    /// <exception cref="InvalidOperationException">This is a client connection.</exception>
    /// <exception cref="ArgumentException">The route is no topic the server publishes.</exception>
    public void Unsubscribe(int route)
    {
        var topic = ServerTopic(route);
        if (!topic.Subscribed) return;
        topic.Subscribed = false;
        topic.Clear();
        if (_sendLatest[route]?.DropUnstarted() == true) DropMember(route);
    }

    private GesNetworkTopic ServerTopic(int route)
    {
        if (_client) throw new InvalidOperationException("Only the server subscribes clients to topics.");
        if ((uint)route >= (uint)_routeCount || !_localSends[route] || _topics[route] is not { } topic)
            throw new ArgumentException("The route is no topic the server publishes.", nameof(route));
        return topic;
    }

    /// <summary>Accepts the client of a <c>connecting</c> event: the server sends <c>welcome</c> and reports <c>connected</c>.</summary>
    /// <exception cref="InvalidOperationException">The connection is not in state <see cref="GesNetworkState.AwaitAccept"/>.</exception>
    public void Accept()
    {
        if (State != GesNetworkState.AwaitAccept) throw new InvalidOperationException("Only a connecting client can be accepted.");
        State = GesNetworkState.Connected;
        _security = _encrypted ? GesNetworkSecurity.Encrypted : GesNetworkSecurity.None;
        _welcomePending = true;
        IssueResumeKey();
        OpenLeases();
        AddEvent(GesNetworkEventKind.Connected, -1, default, Counter.None, string.Empty, string.Empty, false);
        StartStaticSubscriptions();
    }

    /// <summary>Refuses the client of a <c>connecting</c> event; the connection closes with <c>network.refused</c>.</summary>
    /// <param name="detail">The detail sent to the client, shortened to 512 UTF-8 bytes.</param>
    /// <exception cref="InvalidOperationException">The connection is not in state <see cref="GesNetworkState.AwaitAccept"/>.</exception>
    public void Refuse(string detail)
    {
        if (State != GesNetworkState.AwaitAccept) throw new InvalidOperationException("Only a connecting client can be refused.");
        CloseLocal(GesNetworkCodes.Refused, detail ?? string.Empty, true);
    }

    /// <summary>Closes the connection with <c>network.closed</c>, drops queued messages and queues a <c>close</c> packet. Does nothing once closed.</summary>
    /// <param name="detail">The detail sent to the peer, shortened to 512 UTF-8 bytes.</param>
    public void Close(string detail)
    {
        if (State != GesNetworkState.Closed) CloseLocal(GesNetworkCodes.Closed, detail ?? string.Empty, true);
    }

    /// <summary>
    /// Closes the connection as <see cref="Close(string)"/> does; with <paramref name="reconnect"/> a server closes it with
    /// <c>network.restarting</c> instead, which a client end with a reconnect policy answers by connecting again
    /// (specs/Network.md#reconnecting). Does nothing once closed.
    /// </summary>
    /// <param name="detail">The detail sent to the peer, shortened to 512 UTF-8 bytes.</param>
    /// <param name="reconnect">Whether the client should connect again; only a server asks for it.</param>
    /// <exception cref="InvalidOperationException"><paramref name="reconnect"/> is true on a client.</exception>
    public void Close(string detail, bool reconnect)
    {
        if (reconnect && _client) throw new InvalidOperationException("Only a server asks its client to reconnect.");
        if (State != GesNetworkState.Closed) CloseLocal(reconnect ? GesNetworkCodes.Restarting : GesNetworkCodes.Closed, detail ?? string.Empty, true);
    }

    /// <summary>Reports the end of the transport: the connection closes with <c>network.transportClosed</c> unless it has closed already, and sends nothing more.</summary>
    public void TransportClosed()
    {
        if (_forward is not null)
        {
            Target?.TransportClosed();
            return;
        }

        if (_detached) return;
        _closePending = false;
        if (State != GesNetworkState.Closed) CloseLocal(GesNetworkCodes.TransportClosed, string.Empty, false);
    }

    /// <summary>Takes the next event. Its payload is valid until the next event is taken.</summary>
    /// <returns>The event, or one of kind <see cref="GesNetworkEventKind.None"/> when none is pending.</returns>
    public GesNetworkEvent NextEvent()
    {
        // A waiting acceptance yields no event: it is reported to the receiving host and the next entry is taken.
        while (_eventHead < _eventCount && _events[_eventHead].Item is AcceptedSubscription accepted)
        {
            var route = _events[_eventHead].Route;
            _events[_eventHead++] = default;
            TakeAcceptedSubscription(route, accepted);
        }

        if (_eventHead == _eventCount)
        {
            _eventHead = _eventCount = 0;
            _arenaLength = 0;
            if (_leaseViews is not null)
            {
                _leaseViews.Settle();
                // A request of a view that heard of a change may have closed the connection.
                if (_eventCount > 0) return NextEvent();
            }

            return new GesNetworkEvent(GesNetworkEventKind.None, -1, default, string.Empty, string.Empty, false, -1, 0, 0);
        }

        CompactEvents();

        ref readonly var entry = ref _events[_eventHead++];

        if (entry.Counter == Counter.Pending) _pending -= entry.Length;
        else if (entry.Counter == Counter.Bulk) _pendingBulk -= entry.Length;
        var answer = entry.Kind is GesNetworkEventKind.ChangeAnswered or GesNetworkEventKind.CompensationAnswered;
        var next = new GesNetworkEvent(
            entry.Kind,
            entry.Route,
            _arena.AsSpan(entry.Offset, entry.Length),
            entry.Code,
            entry.Detail,
            entry.ByPeer,
            entry.Kind == GesNetworkEventKind.Tick || answer ? -1 : entry.TransferId,
            answer ? 0 : entry.Bytes,
            answer || entry.Kind == GesNetworkEventKind.SubscriptionRefused ? 0 : entry.Total,
            entry.Kind == GesNetworkEventKind.Tick ? entry.TransferId : -1,
            entry.Item as GameEventScript.Api.GesChangeRequest,
            answer ? entry.Bytes : 0,
            answer ? (GameEventScript.Api.GesTransactionReason)entry.Total : GameEventScript.Api.GesTransactionReason.None,
            entry.Kind == GesNetworkEventKind.ChangeAnswered ? entry.TransferId : 0,
            entry.Item as GameEventScript.Api.GesCompensationRequest,
            entry.Item as GameEventScript.Api.GesSubscriptionTarget,
            entry.Kind == GesNetworkEventKind.SubscriptionRefused ? (GameEventScript.Api.GesSubscriptionRefusal)entry.Total : GameEventScript.Api.GesSubscriptionRefusal.Limit,
            entry.Item as GesNetworkStoreUpdate,
            entry.Kind == GesNetworkEventKind.Closed ? _closeCause : null,
            (entry.Item as ChangeIssues)?.Issues);
        if (_leaseViews is not null)
        {
            if (entry.Item is GesNetworkStoreUpdate update) _leaseViews.StoreUpdated(entry.Route, update);
            else if (entry.Kind == GesNetworkEventKind.ChangeAnswered) _leaseViews.ChangeAnswered(next.Transaction, next.Reason, entry.Detail);
        }

        // A taken event keeps no request alive.
        if (entry.Item is not null) _events[_eventHead - 1] = default;
        return next;
    }

    // Moves the pending events and their payloads to the front once the taken ones occupy at least as much as the pending
    // ones, so the queue and its arena stay within twice their pending size while a host never empties them.
    private void CompactEvents()
    {
        var taken = _events[_eventHead].Offset;
        var count = _eventCount - _eventHead;
        if (_eventHead < 16 || _eventHead < count || taken < _arenaLength - taken) return;
        _arena.AsSpan(taken, _arenaLength - taken).CopyTo(_arena);
        _arenaLength -= taken;
        for (var i = 0; i < count; i++)
        {
            ref readonly var entry = ref _events[_eventHead + i];
            _events[i] = new EventEntry(entry.Kind, entry.Route, entry.Offset - taken, entry.Length, entry.Counter, entry.Code, entry.Detail, entry.ByPeer, entry.TransferId, entry.Bytes, entry.Total, entry.Item);
        }

        Array.Clear(_events, count, _eventCount - count);
        _eventHead = 0;
        _eventCount = count;
    }

    private void CloseLocal(string code, string detail, bool sendPacket)
    {
        if (Suspends(code))
        {
            Suspend(code, string.Empty, false);
            return;
        }

        // A connection without a transport closes without a packet.
        var detached = _detached;
        EndSession();
        string reported = string.Empty;
        if (sendPacket)
        {
            _closePending = !detached;
            _closeCode = code;
            _closeDetail = GesNetworkWire.DetailBytes(detail);
            reported = _closeDetail.Length == 0 ? string.Empty : System.Text.Encoding.UTF8.GetString(_closeDetail);
        }

        AddEvent(GesNetworkEventKind.Closed, -1, default, Counter.None, code, reported, false);
        CloseLeases();
    }

    // Closes the session, whoever ended it: its queues, party values, waits and store subscriptions are gone. The caller then
    // reports the closed event and closes the leases.
    private void EndSession()
    {
        State = GesNetworkState.Closed;
        _detached = false;
        DropSending();
        ReleaseStates();
        ForgetParty();
        NotifyStoreWaiters();
        EndStoreSubscriptions();
    }

    private void DropSending()
    {
        _sendReliable.Clear();
        _sendBulk.Clear();
        DropTransfers();
        foreach (var slot in _sendLatest) slot?.Clear();
        DropTicks();
        _ackDue = false;
        _welcomePending = false;
        _retryPending = false;
        DropDatagramSending();
    }

    // An unset limit is the larger of its default and what the network needs, at most the largest limit.
    private static long Derived(long? limit, long fallback, long needed, long maximum) => limit ?? Math.Min(Math.Max(fallback, needed), maximum);

    private bool HasPendingFrames()
    {
        if (_datagram) return HasPendingDatagramFrames();
        if (_sendReliable.HasUnwritten || _sendBulk.HasUnwritten || _cancelCount > 0 || _tickFrameDue) return true;
        foreach (var slot in _sendLatest)
        {
            if (slot is { HasCurrent: true } && !Barred(slot)) return true;
        }

        return false;
    }

    // Adds an event; a counted payload adds to its pending received bytes. Returns false when they exceed their limit or
    // the pending events their count; a closed event always fits.
    private bool AddEvent(
        GesNetworkEventKind kind,
        int route,
        ReadOnlySpan<byte> payload,
        Counter counter,
        string code,
        string detail,
        bool byPeer,
        int transferId = -1)
    {
        if (!ReserveEvent(kind, route, payload.Length, counter, code, detail, byPeer, transferId, 0, 0, out var bytes)) return false;
        payload.CopyTo(bytes);
        return true;
    }

    // Adds the event of a received message, whose payload the server of a network with `trim text from client` trims first
    // (specs/Network.md#trimmed-text). Everything the session keeps of the message stays as it arrived.
    private bool AddMessage(int route, ReadOnlySpan<byte> payload) =>
        AddEvent(GesNetworkEventKind.Message, route, Network.Trims(route) ? GesSchemaTrim.Payload(Network.Roots[route], payload, ref _trimmed) : payload, Counter.Pending, string.Empty, string.Empty, false);

    // Adds an event with a payload of the length and gives its bytes to fill; false when the counted bytes exceed their
    // limit.
    private bool ReserveEvent(
        GesNetworkEventKind kind,
        int route,
        int length,
        Counter counter,
        string code,
        string detail,
        bool byPeer,
        int transferId,
        long bytes,
        long total,
        out Span<byte> reserved,
        object? item = null)
    {
        reserved = default;
        if (_eventCount - _eventHead >= MaxPendingEvents && kind != GesNetworkEventKind.Closed) return false;
        if (counter == Counter.Pending)
        {
            _pending += length;
            if (_pending > _maxPending) return false;
        }
        else if (counter == Counter.Bulk)
        {
            _pendingBulk += length;
            if (_pendingBulk > MaxPendingBulk) return false;
        }

        if (_eventCount == _events.Length) Array.Resize(ref _events, _events.Length * 2);
        if (_arena.Length - _arenaLength < length)
            Array.Resize(ref _arena, (int)Math.Min(Math.Max(Math.Max((long)_arena.Length * 2, 256), (long)_arenaLength + length), int.MaxValue));
        _events[_eventCount++] = new EventEntry(kind, route, _arenaLength, length, counter, code, detail, byPeer, transferId, bytes, total, item);
        reserved = _arena.AsSpan(_arenaLength, length);
        _arenaLength += length;
        return true;
    }

    // Reports the progress of a transfer; it replaces the newest event when that reports the same transfer. False when
    // it closed the connection because too many events are pending.
    private bool AddProgress(int route, ushort id, long bytes, long total)
    {
        if (_eventCount > _eventHead)
        {
            ref var last = ref _events[_eventCount - 1];
            if (last.Kind == GesNetworkEventKind.TransferProgress && last.Route == route && last.TransferId == id)
            {
                last = new EventEntry(last.Kind, route, last.Offset, 0, Counter.None, string.Empty, string.Empty, false, id, bytes, total);
                return true;
            }
        }

        return ReserveEvent(GesNetworkEventKind.TransferProgress, route, 0, Counter.None, string.Empty, string.Empty, false, id, bytes, total, out _)
            || Fail(GesNetworkCodes.QueueFull);
    }

    // Refills a token bucket of units per microsecond up to its capacity, without overflow.
    private static long Refill(long units, long capacity, long elapsed, long rate)
    {
        if (units >= capacity) return capacity;
        var room = capacity - units;
        if (elapsed >= room / rate + 1) return capacity;
        return units + elapsed * rate;
    }

    // Which pending count an event's payload adds to.
    private enum Counter : byte
    {
        None,
        Pending,
        Bulk
    }

    private readonly struct EventEntry(
        GesNetworkEventKind kind,
        int route,
        int offset,
        int length,
        Counter counter,
        string code,
        string detail,
        bool byPeer,
        int transferId,
        long bytes,
        long total,
        object? item = null)
    {
        internal readonly GesNetworkEventKind Kind = kind;
        internal readonly int Route = route;
        internal readonly int Offset = offset;
        internal readonly int Length = length;
        internal readonly Counter Counter = counter;
        internal readonly string Code = code;
        internal readonly string Detail = detail;
        internal readonly bool ByPeer = byPeer;
        internal readonly int TransferId = transferId;
        internal readonly long Bytes = bytes;
        internal readonly long Total = total;
        // The change request of a change requested event.
        internal readonly object? Item = item;
    }
}
