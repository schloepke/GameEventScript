// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Network;

/// <summary>
/// One connection's transport as an end drives it: it passes received packets to the connection and hands the
/// connection's packets to the transport. Implementations come from a connector or an acceptor.
/// </summary>
public interface IGesNetworkLink : IDisposable
{
    /// <summary>Gets the connection this link carries.</summary>
    GesNetworkConnection Connection { get; }

    /// <summary>
    /// Gets the address of the client whose transport an acceptor accepted (specs/Network.md#client-addresses), or null, the
    /// default, when the transport has none or does not know it. A server end reads it once, when it takes the link.
    /// </summary>
    GesNetworkAddress? RemoteAddress => null;

    /// <summary>
    /// Passes every received packet to the connection, advances it to <paramref name="now"/> and reports the end of
    /// the transport with <see cref="GesNetworkConnection.TransportClosed"/>.
    /// </summary>
    /// <param name="now">The current time in microseconds.</param>
    void Receive(long now);

    /// <summary>Hands every packet the connection has due to the transport.</summary>
    void Transmit();
}

/// <summary>Opens the transport of a client end.</summary>
public interface IGesNetworkConnector
{
    /// <summary>Gets the transport the connector opens; the client end's options must use it.</summary>
    GesNetworkTransport Transport { get; }

    /// <summary>
    /// Starts opening the transport of a client connection without blocking. The link may still be connecting: it
    /// takes packets once the transport is open, and a failure to open ends the transport.
    /// </summary>
    /// <param name="connection">The client connection.</param>
    /// <returns>The link of the connection.</returns>
    IGesNetworkLink Connect(GesNetworkConnection connection);
}

/// <summary>Accepts the transports of a server end's clients.</summary>
public interface IGesNetworkAcceptor : IDisposable
{
    /// <summary>Takes the next accepted client without blocking.</summary>
    /// <param name="now">The current time in microseconds, which the new server connection starts at.</param>
    /// <returns>The link of a new server connection, or null when no client waits.</returns>
    IGesNetworkLink? Accept(long now);
}

/// <summary>The kind of an end event.</summary>
public enum GesNetworkEndEventKind
{
    /// <summary>
    /// A client asks to connect; the payload is its token. Server only: the end accepts it after the handler returns
    /// unless the handler refused it with <see cref="GesNetworkServerEnd.Refuse"/>.
    /// </summary>
    Connecting,

    /// <summary>The client's session is established, with the reached security. Client only.</summary>
    Connected,

    /// <summary>The client's connection closed, with its code, detail and whether the peer closed it. Client only.</summary>
    Disconnected,

    /// <summary>A client was accepted and is connected, with the reached security. Server only.</summary>
    ClientConnected,

    /// <summary>A client's connection closed, with its code, detail and whether the peer closed it; the client leaves the end. Server only.</summary>
    ClientDisconnected,

    /// <summary>A complete message arrived on a route.</summary>
    Message,

    /// <summary>A tick is complete: the message events of its changed members precede it.</summary>
    Tick,

    /// <summary>A transfer on a bulk route advanced.</summary>
    TransferProgress,

    /// <summary>A transfer was cancelled; the session continues.</summary>
    TransferCancelled,

    /// <summary>A receiver store changed; <see cref="GesNetworkEndEvent.Route"/> tells the store's index.</summary>
    StoreUpdated,

    /// <summary>
    /// The other side sent a change request to stores this side owns; <see cref="GesNetworkEndEvent.ChangeRequest"/> holds it
    /// and <see cref="GesNetworkEndEvent.Route"/> tells the store index of its first operation.
    /// </summary>
    ChangeRequested,

    /// <summary>
    /// The owner answered a change request this side sent: <see cref="GesNetworkEndEvent.Transaction"/>,
    /// <see cref="GesNetworkEndEvent.Reason"/>, <see cref="GesNetworkEndEvent.Detail"/>, <see cref="GesNetworkEndEvent.Conflicts"/>
    /// and <see cref="GesNetworkEndEvent.Issues"/> tell the answer.
    /// </summary>
    ChangeAnswered,

    /// <summary>
    /// The other side asked this owner to compensate a change request; <see cref="GesNetworkEndEvent.CompensationRequest"/>
    /// holds it and <see cref="GesNetworkEndEvent.Route"/> tells the store index of the request's first operation.
    /// </summary>
    CompensationRequested,

    /// <summary>
    /// The owner answered a compensation this side sent: <see cref="GesNetworkEndEvent.Transaction"/> and
    /// <see cref="GesNetworkEndEvent.Reason"/> tell the answer.
    /// </summary>
    CompensationAnswered,

    /// <summary>
    /// The owner or this side's cache refused a store subscription this side sent, which has ended
    /// (specs/Network.md#store-subscriptions): <see cref="GesNetworkEndEvent.Subscription"/> and
    /// <see cref="GesNetworkEndEvent.Refusal"/> tell which and why. The connection has already ended it in its
    /// <see cref="GesNetworkConnection.ReceivingHost"/>; the event only informs the embedding, which does not pass it on.
    /// </summary>
    SubscriptionRefused,

    /// <summary>The last event of a poll that reported at least one message or tick.</summary>
    Received,

    /// <summary>
    /// The client's session lost its transport and the end connects again (specs/Network.md#reconnecting):
    /// <see cref="GesNetworkEndEvent.Attempt"/> and <see cref="GesNetworkEndEvent.DelayMicroseconds"/> tell the next attempt,
    /// <see cref="GesNetworkEndEvent.Code"/>, <see cref="GesNetworkEndEvent.Detail"/> and <see cref="GesNetworkEndEvent.ByPeer"/>
    /// the drop. The handler may set the token of the attempt with <see cref="GesNetworkClientEnd.SetToken"/>. Client only.
    /// </summary>
    Reconnecting,

    /// <summary>
    /// The client's end connected again, with the reached security; <see cref="GesNetworkEndEvent.Resumed"/> tells whether the
    /// session resumed or is new. A new session dropped the sends that waited and emptied the caches. Client only.
    /// </summary>
    Reconnected,

    /// <summary>
    /// A client's transport ended and the server keeps its session for its resume window (specs/Network.md#resuming):
    /// <see cref="GesNetworkEndEvent.Code"/>, <see cref="GesNetworkEndEvent.Detail"/> and <see cref="GesNetworkEndEvent.ByPeer"/>
    /// tell the drop. The client stays in the end and receives what the host sends while it is suspended; it ends with
    /// <see cref="ClientDisconnected"/> and <c>network.notResumed</c> when it does not resume. Server only.
    /// </summary>
    ClientSuspended,

    /// <summary>
    /// A suspended client resumed its session over a new transport, with the reached security, after the host's
    /// <see cref="GesNetworkServerEnd.Resume"/> and the client's first data packet. Server only.
    /// </summary>
    ClientResumed
}

/// <summary>One end event. The payload is borrowed and valid until the handler returns.</summary>
public readonly ref struct GesNetworkEndEvent
{
    private readonly string? _code;
    private readonly string? _detail;
    private readonly string? _cause;

    internal GesNetworkEndEvent(GesNetworkEndEventKind kind, int client, GesNetworkEvent source, GesNetworkSecurity security, bool resumed = false, int previous = -1, GesNetworkAddress? remoteAddress = null)
    {
        Kind = kind;
        Client = client;
        Resumed = resumed;
        Previous = previous;
        RemoteAddress = remoteAddress;
        Route = source.Route;
        Payload = source.Payload;
        _code = source.Code;
        _detail = source.Detail;
        _cause = source.Cause;
        ByPeer = source.ByPeer;
        Security = security;
        TickNumber = source.TickNumber;
        TransferId = source.TransferId;
        Bytes = source.Bytes;
        Total = source.Total;
        ChangeRequest = source.ChangeRequest;
        CompensationRequest = source.CompensationRequest;
        Transaction = source.Transaction;
        Reason = source.Reason;
        Conflicts = source.Conflicts;
        Issues = source.Issues;
        Subscription = source.Subscription;
        Refusal = source.Refusal;
        Changes = source.Changes;
        Added = source.Added;
        Changed = source.Changed;
        Removed = source.Removed;
        Evicted = source.Evicted;
    }

    internal GesNetworkEndEvent(GesNetworkEndEventKind kind, GesNetworkSecurity security, string code, string detail, bool byPeer, int attempt, long delay, bool resumed, int client = -1)
        : this(kind, client, security)
    {
        _code = code;
        _detail = detail;
        ByPeer = byPeer;
        Attempt = attempt;
        DelayMicroseconds = delay;
        Resumed = resumed;
    }

    internal GesNetworkEndEvent(GesNetworkEndEventKind kind, int client, GesNetworkSecurity security, GesNetworkAddress? remoteAddress = null)
    {
        Kind = kind;
        Client = client;
        RemoteAddress = remoteAddress;
        Previous = -1;
        Route = -1;
        Security = security;
        TickNumber = -1;
        TransferId = -1;
        Issues = [];
        Changes = [];
        Added = [];
        Changed = [];
        Removed = [];
        Evicted = [];
    }

    /// <summary>Gets the event kind.</summary>
    public GesNetworkEndEventKind Kind { get; }

    /// <summary>Gets the end-local id of the client on a server end; -1 on a client end and for <see cref="GesNetworkEndEventKind.Received"/>.</summary>
    public int Client { get; }

    /// <summary>
    /// Gets the end-local id of the suspended or connected client whose resume key a <see cref="GesNetworkEndEventKind.Connecting"/>
    /// event's hello presented, which the handler may resume with <see cref="GesNetworkServerEnd.Resume"/>
    /// (specs/Network.md#resuming); -1 without one and for other events.
    /// </summary>
    public int Previous { get; }

    /// <summary>
    /// Gets the address of the client's transport on a <see cref="GesNetworkEndEventKind.Connecting"/>,
    /// <see cref="GesNetworkEndEventKind.ClientConnected"/> or <see cref="GesNetworkEndEventKind.ClientResumed"/> event, after a
    /// resumption that of the new transport (specs/Network.md#client-addresses); null for other events and when the transport
    /// has none. <see cref="GesNetworkServerEnd.RemoteAddress"/> gives it at any time.
    /// </summary>
    public GesNetworkAddress? RemoteAddress { get; }

    /// <summary>Gets the route index of a message or transfer event; -1 for other events.</summary>
    public int Route { get; }

    /// <summary>Gets the message payload or the client's token; empty for other events.</summary>
    public ReadOnlySpan<byte> Payload { get; }

    /// <summary>Gets the close code of a disconnect, reconnecting or suspended event or the code of a cancelled transfer; empty for other events.</summary>
    public string Code => _code ?? string.Empty;

    /// <summary>Gets the close detail of a disconnect, reconnecting or suspended event or the detail tag name of a change answer; empty for other events.</summary>
    public string Detail => _detail ?? string.Empty;

    /// <summary>
    /// Gets why this side closed the connection of a disconnect when an error caused the close, such as the description of
    /// the error an owner's store resolver threw (specs/Network.md#stores). It stays on this side: the peer receives only
    /// <see cref="Detail"/>. Empty for other disconnects and events.
    /// </summary>
    public string Cause => _cause ?? string.Empty;

    /// <summary>Gets whether the peer closed the connection of a disconnect, reconnecting or suspended event or cancelled the transfer of a cancelled event.</summary>
    public bool ByPeer { get; }

    /// <summary>Gets the reached security of a connect, reconnect or resumed event; <see cref="GesNetworkSecurity.None"/> for other events.</summary>
    public GesNetworkSecurity Security { get; }

    /// <summary>Gets the number of the next attempt of a <see cref="GesNetworkEndEventKind.Reconnecting"/> event, from 1; 0 for other events.</summary>
    public int Attempt { get; }

    /// <summary>
    /// Gets the delay in microseconds before the next attempt of a <see cref="GesNetworkEndEventKind.Reconnecting"/> event,
    /// its jitter included; 0 for other events.
    /// </summary>
    public long DelayMicroseconds { get; }

    /// <summary>
    /// Gets whether the session of a <see cref="GesNetworkEndEventKind.Reconnected"/> event resumed; false for a new session
    /// and other events.
    /// </summary>
    public bool Resumed { get; }

    /// <summary>Gets the number, 0 to 65535, of a tick event; -1 for other events.</summary>
    public int TickNumber { get; }

    /// <summary>Gets the transfer id of a transfer event or of a message on a bulk route; -1 for other events.</summary>
    public int TransferId { get; }

    /// <summary>Gets the bytes of a progress event; 0 for other events.</summary>
    public long Bytes { get; }

    /// <summary>Gets the encoded length of a progress event's transfer; 0 for other events.</summary>
    public long Total { get; }

    /// <summary>Gets the request of a <see cref="GesNetworkEndEventKind.ChangeRequested"/> event; <see langword="null"/> for other events.</summary>
    public GesChangeRequest? ChangeRequest { get; }

    /// <summary>Gets the request of a <see cref="GesNetworkEndEventKind.CompensationRequested"/> event; <see langword="null"/> for other events.</summary>
    public GesCompensationRequest? CompensationRequest { get; }

    /// <summary>
    /// Gets this side's transaction id that a <see cref="GesNetworkEndEventKind.ChangeAnswered"/> or
    /// <see cref="GesNetworkEndEventKind.CompensationAnswered"/> event answers; 0 for other events.
    /// </summary>
    public long Transaction { get; }

    /// <summary>
    /// Gets the reason of a <see cref="GesNetworkEndEventKind.ChangeAnswered"/> event: <see cref="GesTransactionReason.None"/>
    /// when the owner applied the request; of a <see cref="GesNetworkEndEventKind.CompensationAnswered"/> event:
    /// <see cref="GesTransactionReason.None"/> when the owner compensated it; <see cref="GesTransactionReason.None"/> for other events.
    /// </summary>
    public GesTransactionReason Reason { get; }

    /// <summary>
    /// Gets the number of conflicts the owner parked a <see cref="GesNetworkEndEventKind.ChangeAnswered"/> event's request
    /// with, whose reason is then <see cref="GesTransactionReason.Conflict"/>; 0 for other answers and events.
    /// </summary>
    public int Conflicts { get; }

    /// <summary>
    /// Gets the issues of a <see cref="GesNetworkEndEventKind.ChangeAnswered"/> event's rejection in strictly ascending
    /// operation order (specs/HostRuntime.md#answer-issues); empty for other answers and events.
    /// </summary>
    public IReadOnlyList<GesChangeIssue> Issues { get; }

    /// <summary>Gets the target of a <see cref="GesNetworkEndEventKind.SubscriptionRefused"/> event; <see langword="null"/> for other events.</summary>
    public GesSubscriptionTarget? Subscription { get; }

    /// <summary>
    /// Gets why a <see cref="GesNetworkEndEventKind.SubscriptionRefused"/> event's subscription was refused;
    /// <see cref="GesSubscriptionRefusal.Limit"/> for other events.
    /// </summary>
    public GesSubscriptionRefusal Refusal { get; }

    /// <summary>
    /// Gets the changes of a <see cref="GesNetworkEndEventKind.StoreUpdated"/> event's cache in handle order, for the cache
    /// watchers of the receiving host (specs/Network.md#store-subscriptions); empty for other events.
    /// </summary>
    public IReadOnlyList<GesHandleChange> Changes { get; }

    /// <summary>
    /// Gets the identities a <see cref="GesNetworkEndEventKind.StoreUpdated"/> event's cache gained, in handle order, whatever
    /// brought them (specs/Network.md#cache-updates); empty for other events.
    /// </summary>
    public IReadOnlyList<GesHandle> Added { get; }

    /// <summary>
    /// Gets the identities a <see cref="GesNetworkEndEventKind.StoreUpdated"/> event's cache now holds at another content
    /// hash, in handle order; empty for other events.
    /// </summary>
    public IReadOnlyList<GesHandle> Changed { get; }

    /// <summary>
    /// Gets the entries the owner removed from a <see cref="GesNetworkEndEventKind.StoreUpdated"/> event's cache, in handle
    /// order, each with its reason (<see cref="GesNetworkEvent.Removed"/>); empty for other events.
    /// </summary>
    public IReadOnlyList<GesStoreRemoval> Removed { get; }

    /// <summary>
    /// Gets the entries this side evicted from a <see cref="GesNetworkEndEventKind.StoreUpdated"/> event's cache, in handle
    /// order, each with the reason <see cref="GesStoreRemovalReason.Evicted"/>; empty for other events.
    /// </summary>
    public IReadOnlyList<GesStoreRemoval> Evicted { get; }
}

/// <summary>Receives the events of an end during its poll.</summary>
public interface IGesNetworkEndHandler
{
    /// <summary>Handles one event. It may send, publish, close and open or close ticks on the end.</summary>
    /// <param name="networkEvent">The event; its payload is valid until the method returns.</param>
    void Handle(GesNetworkEndEvent networkEvent);
}

/// <summary>Receives the events of a server end during <see cref="GesNetworkServerEnd.PollValues{THandler}"/>, each message decoded.</summary>
public interface IGesNetworkValueHandler
{
    /// <summary>Handles one event. It may send, publish, close and open or close ticks on the end.</summary>
    /// <param name="networkEvent">The event; its payload is valid until the method returns.</param>
    /// <param name="value">
    /// The decoded root of a <see cref="GesNetworkEndEventKind.Message"/> event, which may be kept: a Message for a message or
    /// message set, whose set with parameters is its envelope, and a Record for a schema; Nothing for every other event.
    /// </param>
    void Handle(GesNetworkEndEvent networkEvent, GesValue value);
}

// Translates connection events into end events.
internal static class GesNetworkEnds
{
    internal static GesNetworkEndEventKind Kind(GesNetworkEventKind kind, bool client) => kind switch
    {
        GesNetworkEventKind.Connecting => GesNetworkEndEventKind.Connecting,
        GesNetworkEventKind.Connected => client ? GesNetworkEndEventKind.Connected : GesNetworkEndEventKind.ClientConnected,
        GesNetworkEventKind.Closed => client ? GesNetworkEndEventKind.Disconnected : GesNetworkEndEventKind.ClientDisconnected,
        GesNetworkEventKind.Message => GesNetworkEndEventKind.Message,
        GesNetworkEventKind.Tick => GesNetworkEndEventKind.Tick,
        GesNetworkEventKind.TransferProgress => GesNetworkEndEventKind.TransferProgress,
        GesNetworkEventKind.StoreUpdated => GesNetworkEndEventKind.StoreUpdated,
        GesNetworkEventKind.ChangeRequested => GesNetworkEndEventKind.ChangeRequested,
        GesNetworkEventKind.ChangeAnswered => GesNetworkEndEventKind.ChangeAnswered,
        GesNetworkEventKind.CompensationRequested => GesNetworkEndEventKind.CompensationRequested,
        GesNetworkEventKind.CompensationAnswered => GesNetworkEndEventKind.CompensationAnswered,
        GesNetworkEventKind.SubscriptionRefused => GesNetworkEndEventKind.SubscriptionRefused,
        _ => GesNetworkEndEventKind.TransferCancelled,
    };

    // A handler for polls that report nothing, such as the handshake of a synchronous pair.
    internal struct Silent : IGesNetworkEndHandler
    {
        public readonly void Handle(GesNetworkEndEvent networkEvent)
        {
        }
    }
}
