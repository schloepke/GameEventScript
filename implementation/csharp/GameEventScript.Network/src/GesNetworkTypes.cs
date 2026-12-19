// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Network;

/// <summary>The codes a connection closes or cancels a transfer with. Each is stable and language-neutral.</summary>
public static class GesNetworkCodes
{
    /// <summary>A <c>hello</c> has a wrong magic or version.</summary>
    public const string ProtocolMismatch = "network.protocolMismatch";

    /// <summary>The network hash or route count differs.</summary>
    public const string SchemaMismatch = "network.schemaMismatch";

    /// <summary>A packet or frame breaks the wire format or the session order.</summary>
    public const string Malformed = "network.malformed";

    /// <summary>A packet exceeds the packet limit.</summary>
    public const string PacketTooLarge = "network.packetTooLarge";

    /// <summary>A message exceeds its route's largest encoding.</summary>
    public const string MessageTooLarge = "network.messageTooLarge";

    /// <summary>Pending received bytes exceed their limit.</summary>
    public const string QueueFull = "network.queueFull";

    /// <summary>More frames arrive than the frame limit allows.</summary>
    public const string RateExceeded = "network.rateExceeded";

    /// <summary>No packet arrived within the timeout.</summary>
    public const string Timeout = "network.timeout";

    /// <summary>The server's host refused the client.</summary>
    public const string Refused = "network.refused";

    /// <summary>A frame uses a route the peer does not send.</summary>
    public const string UnexpectedRoute = "network.unexpectedRoute";

    /// <summary>The host closed the connection.</summary>
    public const string Closed = "network.closed";

    /// <summary>The transport ended without a <c>close</c> packet.</summary>
    public const string TransportClosed = "network.transportClosed";

    /// <summary>A transfer announces more bytes than the receiver's transfer limit.</summary>
    public const string TransferTooLarge = "network.transferTooLarge";

    /// <summary>A transfer's header, compressed data or hash is invalid.</summary>
    public const string TransferCorrupt = "network.transferCorrupt";

    /// <summary>The host cancelled a transfer without giving its own code.</summary>
    public const string TransferCancelled = "network.transferCancelled";

    /// <summary>A server without a key received a key request or a sealed <c>hello</c>.</summary>
    public const string Insecure = "network.insecure";

    /// <summary>A sealed <c>hello</c>, <c>welcome</c> or packet does not authenticate.</summary>
    public const string AuthenticationFailed = "network.authenticationFailed";

    /// <summary>The owner's resolver of a store failed or gave an invalid answer.</summary>
    public const string StoreFailed = "network.storeFailed";

    /// <summary>
    /// The server closed the session to restart: a client end with a reconnect policy connects again
    /// (specs/Network.md#reconnecting).
    /// </summary>
    public const string Restarting = "network.restarting";

    /// <summary>
    /// A suspended client of a server ended without being resumed: its resume window passed, a hello that presented its key
    /// started a new session or was refused, or the server end held more suspended clients than it keeps
    /// (specs/Network.md#resuming).
    /// </summary>
    public const string NotResumed = "network.notResumed";
}

/// <summary>The result of sending a payload on a route.</summary>
public enum GesNetworkSendStatus
{
    /// <summary>The message is queued.</summary>
    Queued,

    /// <summary>The connection is not connected.</summary>
    NotConnected,

    /// <summary>The reliable queue or the bulk queue would exceed its limit.</summary>
    QueueFull,

    /// <summary>
    /// The payload is longer than the route root's largest encoding, or, on a bulk route, than this side's or the peer's
    /// transfer limit.
    /// </summary>
    MessageTooLarge,

    /// <summary>The route index is out of range, or the route is not sent by this side with this verb.</summary>
    InvalidRoute,

    /// <summary>The server's host has not subscribed the client to the topic.</summary>
    NotSubscribed
}

/// <summary>The state of a connection.</summary>
public enum GesNetworkState
{
    /// <summary>A client that has sent or will send <c>hello</c> and waits for <c>welcome</c>.</summary>
    Hello,

    /// <summary>A server that waits for <c>hello</c>.</summary>
    AwaitHello,

    /// <summary>A server that reported <c>connecting</c> and waits for the host to accept or refuse.</summary>
    AwaitAccept,

    /// <summary>Both sides exchange data.</summary>
    Connected,

    /// <summary>The connection has closed; it only sends its own pending <c>close</c> packet.</summary>
    Closed,

    /// <summary>
    /// The session lost its transport and waits for the next one (specs/Network.md#reconnecting): a client of a client end
    /// with a reconnect policy that connects again, or a server with a resume window whose client may resume
    /// (specs/Network.md#resuming). It counts as connected: sends, publishes and store requests wait within the connected
    /// limits; a resumed session delivers them, a new one drops them.
    /// </summary>
    Suspended
}

/// <summary>How a transport carries packets.</summary>
public enum GesNetworkTransport
{
    /// <summary>One binary message per packet, for example WebSocket or in-process.</summary>
    Message,

    /// <summary>A byte stream, for example TCP; each packet is preceded by its varint length.</summary>
    Stream,

    /// <summary>
    /// One datagram per packet, for example UDP. Packets may be lost, duplicated, delayed or reordered; the connection
    /// resends what is lost and restores the order of each class.
    /// </summary>
    Datagram
}

/// <summary>The kind of a connection event.</summary>
public enum GesNetworkEventKind
{
    /// <summary>No event is pending.</summary>
    None,

    /// <summary>A client asks to connect; the payload is its token. Server only.</summary>
    Connecting,

    /// <summary>The session is established.</summary>
    Connected,

    /// <summary>A complete message arrived on a route.</summary>
    Message,

    /// <summary>The connection closed.</summary>
    Closed,

    /// <summary>
    /// A transfer on a bulk route advanced: the receiver got more of its bytes, or the peer confirmed more of the bytes sent.
    /// </summary>
    TransferProgress,

    /// <summary>A transfer was cancelled by this side, by its host or by the peer; the session continues.</summary>
    TransferCancelled,

    /// <summary>
    /// A tick is complete: the message events of its changed members precede it. <see cref="GesNetworkEvent.TickNumber"/>
    /// tells its number.
    /// </summary>
    Tick,

    /// <summary>
    /// A receiver store changed: entries of a fetch, a resolve, sending state or a store subscription arrived.
    /// <see cref="GesNetworkEvent.Route"/> tells the store's index in <see cref="GameEventScript.Api.GesBoundNetwork.Stores"/>;
    /// <see cref="GesNetworkEvent.Changes"/> holds the changes a host passes to
    /// <see cref="GameEventScript.Api.GameEventScriptHost.ReportChanges"/> for its cache watchers.
    /// </summary>
    StoreUpdated,

    /// <summary>
    /// The other side sent a change request to stores this side owns and accepts changes for:
    /// <see cref="GesNetworkEvent.ChangeRequest"/> holds it, for <see cref="GameEventScript.Api.GameEventScriptHost.SubmitChangeRequest"/>
    /// with <see cref="GesNetworkConnection.ChangeAnswers"/>. <see cref="GesNetworkEvent.Route"/> tells the store index of
    /// its first operation.
    /// </summary>
    ChangeRequested,

    /// <summary>
    /// The owner answered a change request this side sent through <see cref="GesNetworkConnection.ChangeRoute"/>:
    /// <see cref="GesNetworkEvent.Transaction"/>, <see cref="GesNetworkEvent.Reason"/>, <see cref="GesNetworkEvent.Detail"/>,
    /// <see cref="GesNetworkEvent.Conflicts"/> and <see cref="GesNetworkEvent.Issues"/> are the arguments of
    /// <see cref="GameEventScript.Api.GameEventScriptHost.ReceiveChangeAnswer"/>.
    /// <see cref="GesNetworkEvent.Route"/> tells the store index of the request's first operation.
    /// </summary>
    ChangeAnswered,

    /// <summary>
    /// The other side asked this owner to compensate a change request it sent: <see cref="GesNetworkEvent.CompensationRequest"/>
    /// holds it, for <see cref="GameEventScript.Api.GameEventScriptHost.CompensateChangeRequest"/> with
    /// <see cref="GesNetworkConnection.CompensationAnswers"/>. <see cref="GesNetworkEvent.Route"/> tells the store index of the
    /// request's first operation.
    /// </summary>
    CompensationRequested,

    /// <summary>
    /// The owner answered a compensation this side sent through <see cref="GesNetworkConnection.ChangeRoute"/>:
    /// <see cref="GesNetworkEvent.Transaction"/> and <see cref="GesNetworkEvent.Reason"/> are the arguments of
    /// <see cref="GameEventScript.Api.GameEventScriptHost.ReceiveCompensationAnswer"/>. <see cref="GesNetworkEvent.Route"/>
    /// tells the store index of the request's first operation.
    /// </summary>
    CompensationAnswered,

    /// <summary>
    /// The owner or this side's cache refused a store subscription this side sent through
    /// <see cref="GesNetworkConnection.ChangeRoute"/> (specs/Network.md#store-subscriptions): <see cref="GesNetworkEvent.Subscription"/>
    /// and <see cref="GesNetworkEvent.Refusal"/> tell which and why. The connection has already ended it in its
    /// <see cref="GesNetworkConnection.ReceivingHost"/>; the event only informs the embedding, which does not pass it on.
    /// <see cref="GesNetworkEvent.Route"/> tells the index of the target's store, -1 with
    /// <see cref="GameEventScript.Api.GesSubscriptionRefusal.NotShared"/>, for which there is none.
    /// </summary>
    SubscriptionRefused
}

/// <summary>
/// One connection event. The payload is borrowed from the connection and valid until the next event is taken.
/// </summary>
public readonly ref struct GesNetworkEvent
{
    private readonly string? _code;
    private readonly string? _detail;
    private readonly string? _cause;

    internal GesNetworkEvent(
        GesNetworkEventKind kind,
        int route,
        ReadOnlySpan<byte> payload,
        string code,
        string detail,
        bool byPeer,
        int transferId,
        long bytes,
        long total,
        int tickNumber = -1,
        GesChangeRequest? changeRequest = null,
        long transaction = 0,
        GesTransactionReason reason = GesTransactionReason.None,
        int conflicts = 0,
        GesCompensationRequest? compensationRequest = null,
        GesSubscriptionTarget? subscription = null,
        GesSubscriptionRefusal refusal = GesSubscriptionRefusal.Limit,
        GesNetworkStoreUpdate? update = null,
        string? cause = null,
        IReadOnlyList<GesChangeIssue>? issues = null)
    {
        _cause = cause;
        Issues = issues ?? Array.Empty<GesChangeIssue>();
        Subscription = subscription;
        Refusal = refusal;
        Changes = update?.Changes ?? Array.Empty<GesHandleChange>();
        Added = update?.Added ?? Array.Empty<GesHandle>();
        Changed = update?.Changed ?? Array.Empty<GesHandle>();
        Removed = update?.Removed ?? Array.Empty<GesStoreRemoval>();
        Evicted = update?.Evicted ?? Array.Empty<GesStoreRemoval>();
        Conflicts = conflicts;
        CompensationRequest = compensationRequest;
        TickNumber = tickNumber;
        ChangeRequest = changeRequest;
        Transaction = transaction;
        Reason = reason;
        Kind = kind;
        Route = route;
        Payload = payload;
        _code = code;
        _detail = detail;
        ByPeer = byPeer;
        TransferId = transferId;
        Bytes = bytes;
        Total = total;
    }

    /// <summary>Gets the event kind; <see cref="GesNetworkEventKind.None"/> when no event was pending.</summary>
    public GesNetworkEventKind Kind { get; }

    /// <summary>Gets the route index of a message or transfer event; -1 for other events.</summary>
    public int Route { get; }

    /// <summary>Gets the message payload or the client's token; empty for other events.</summary>
    public ReadOnlySpan<byte> Payload { get; }

    /// <summary>Gets the close code of a closed event or the code of a cancelled transfer; empty for other events.</summary>
    public string Code => _code ?? string.Empty;

    /// <summary>Gets the close detail of a closed event or the detail tag name of a change answer; empty for other events.</summary>
    public string Detail => _detail ?? string.Empty;

    /// <summary>
    /// Gets why this side closed the connection of a closed event when an error caused the close, such as the description of
    /// the error an owner's store resolver threw (specs/Network.md#stores). It stays on this side: the peer receives only
    /// <see cref="Detail"/>. Empty for other closes and events.
    /// </summary>
    public string Cause => _cause ?? string.Empty;

    /// <summary>Gets whether the peer sent the close of a closed event or cancelled the transfer of a cancelled event.</summary>
    public bool ByPeer { get; }

    /// <summary>Gets the transfer id, 0 to 65535, of a transfer event or of a message on a bulk route; -1 for other events.</summary>
    public int TransferId { get; }

    /// <summary>
    /// Gets the bytes of a progress event: received ones on the receiver, confirmed ones on the sender. Both count the
    /// transfer's encoded bytes; 0 for other events.
    /// </summary>
    public long Bytes { get; }

    /// <summary>Gets the encoded length of a progress event's transfer; 0 for other events.</summary>
    public long Total { get; }

    /// <summary>Gets the number, 0 to 65535, of a tick event; -1 for other events.</summary>
    public int TickNumber { get; }

    /// <summary>Gets the request of a <see cref="GesNetworkEventKind.ChangeRequested"/> event; <see langword="null"/> for other events.</summary>
    public GesChangeRequest? ChangeRequest { get; }

    /// <summary>Gets the request of a <see cref="GesNetworkEventKind.CompensationRequested"/> event; <see langword="null"/> for other events.</summary>
    public GesCompensationRequest? CompensationRequest { get; }

    /// <summary>
    /// Gets this side's transaction id that a <see cref="GesNetworkEventKind.ChangeAnswered"/> or
    /// <see cref="GesNetworkEventKind.CompensationAnswered"/> event answers; 0 for other events.
    /// </summary>
    public long Transaction { get; }

    /// <summary>
    /// Gets the reason of a <see cref="GesNetworkEventKind.ChangeAnswered"/> event: <see cref="GesTransactionReason.None"/>
    /// when the owner applied the request, otherwise the reason it rejected it with; of a
    /// <see cref="GesNetworkEventKind.CompensationAnswered"/> event: <see cref="GesTransactionReason.None"/> when the owner
    /// compensated it, otherwise why not; <see cref="GesTransactionReason.None"/> for other events.
    /// </summary>
    public GesTransactionReason Reason { get; }

    /// <summary>
    /// Gets the number of conflicts the owner parked a <see cref="GesNetworkEventKind.ChangeAnswered"/> event's request with,
    /// whose reason is then <see cref="GesTransactionReason.Conflict"/>; 0 for other answers and events.
    /// </summary>
    public int Conflicts { get; }

    /// <summary>
    /// Gets the issues of a <see cref="GesNetworkEventKind.ChangeAnswered"/> event's rejection in strictly ascending operation
    /// order (specs/HostRuntime.md#answer-issues), which a host passes to
    /// <see cref="GameEventScript.Api.GameEventScriptHost.ReceiveChangeAnswer"/>; empty for other answers and events.
    /// </summary>
    public IReadOnlyList<GesChangeIssue> Issues { get; }

    /// <summary>Gets the target of a <see cref="GesNetworkEventKind.SubscriptionRefused"/> event; <see langword="null"/> for other events.</summary>
    public GesSubscriptionTarget? Subscription { get; }

    /// <summary>
    /// Gets why a <see cref="GesNetworkEventKind.SubscriptionRefused"/> event's subscription was refused;
    /// <see cref="GesSubscriptionRefusal.Limit"/> for other events.
    /// </summary>
    public GesSubscriptionRefusal Refusal { get; }

    /// <summary>
    /// Gets the changes of a <see cref="GesNetworkEventKind.StoreUpdated"/> event's cache in handle order, for the cache
    /// watchers (specs/Network.md#store-subscriptions): a pushed frame creates, changes and removes entries; other entries
    /// that arrive change an entry the cache held at another version; an eviction changes nothing. Empty for other events.
    /// </summary>
    public IReadOnlyList<GesHandleChange> Changes { get; }

    /// <summary>
    /// Gets the identities a <see cref="GesNetworkEventKind.StoreUpdated"/> event's cache gained, in handle order, whatever
    /// brought them: an answer, a pushed frame or the state sent with a message (specs/Network.md#cache-updates). Empty for
    /// other events.
    /// </summary>
    public IReadOnlyList<GesHandle> Added { get; }

    /// <summary>
    /// Gets the identities a <see cref="GesNetworkEventKind.StoreUpdated"/> event's cache held before and now holds at
    /// another content hash, in handle order. Empty for other events.
    /// </summary>
    public IReadOnlyList<GesHandle> Changed { get; }

    /// <summary>
    /// Gets the entries the owner removed from a <see cref="GesNetworkEventKind.StoreUpdated"/> event's cache, in handle
    /// order, each with its reason: <see cref="GesStoreRemovalReason.Missing"/>, <see cref="GesStoreRemovalReason.NotVisible"/>
    /// or <see cref="GesStoreRemovalReason.Removed"/> as the owner answered or pushed it, or
    /// <see cref="GesStoreRemovalReason.Unlisted"/> for an entry an index no longer lists. It also holds, with
    /// <see cref="GesStoreRemovalReason.NotVisible"/>, an entry the cache did not hold that the owner answered not visible
    /// for an unanswered subscription, such as the initial state of an entry subscription. Empty for other events.
    /// </summary>
    public IReadOnlyList<GesStoreRemoval> Removed { get; }

    /// <summary>
    /// Gets the entries this side evicted from a <see cref="GesNetworkEventKind.StoreUpdated"/> event's cache, in handle
    /// order (specs/Network.md#cache-eviction), each with the reason <see cref="GesStoreRemovalReason.Evicted"/>. Empty for
    /// other events.
    /// </summary>
    public IReadOnlyList<GesStoreRemoval> Evicted { get; }
}

// The changes of a store updated event: the watchers' changes and the cache view.
internal sealed class GesNetworkStoreUpdate(
    GesHandleChange[] changes,
    GesHandle[] added,
    GesHandle[] changed,
    GesStoreRemoval[] removed,
    GesStoreRemoval[] evicted)
{
    internal GesHandleChange[] Changes { get; } = changes;

    internal GesHandle[] Added { get; } = added;

    internal GesHandle[] Changed { get; } = changed;

    internal GesStoreRemoval[] Removed { get; } = removed;

    internal GesStoreRemoval[] Evicted { get; } = evicted;
}

/// <summary>
/// Why a receiver's cache does not hold an entry (specs/Network.md#cache-updates): the owner's answer, an index that no
/// longer lists it, or this side's eviction.
/// </summary>
public enum GesStoreRemovalReason
{
    /// <summary>The owner answered or pushed <c>missing</c>: it has no such object, as for an object it deleted.</summary>
    Missing,

    /// <summary>
    /// The owner answered or pushed <c>notVisible</c>: the object exists, but the owner does not show it to this side, or
    /// it left a filtered projection.
    /// </summary>
    NotVisible,

    /// <summary>The owner answered or pushed the entry form <c>removed</c>: the object left the listed set.</summary>
    Removed,

    /// <summary>
    /// An index no longer lists the entry; it leaves out missing and invisible objects alike, so it does not tell which.
    /// </summary>
    Unlisted,

    /// <summary>This side evicted the entry to make room (specs/Network.md#cache-eviction); the owner may still have it.</summary>
    Evicted,

    /// <summary>
    /// A reconnected client started a new session, which empties every cache (specs/Network.md#reconnecting); the owner may
    /// still have the entry.
    /// </summary>
    Reset,
}

/// <summary>One entry a receiver's cache dropped, with the reason it dropped it.</summary>
public readonly struct GesStoreRemoval
{
    /// <summary>Creates a removal.</summary>
    /// <param name="handle">The entry's identity, without version, ref or projection.</param>
    /// <param name="reason">Why the cache dropped it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    public GesStoreRemoval(GesHandle handle, GesStoreRemovalReason reason)
    {
        Handle = handle ?? throw new ArgumentNullException(nameof(handle));
        Reason = reason;
    }

    /// <summary>Gets the entry's identity.</summary>
    public GesHandle Handle { get; }

    /// <summary>Gets why the cache dropped the entry.</summary>
    public GesStoreRemovalReason Reason { get; }
}

/// <summary>The limits and transport of one connection. Values are checked when a connection is created.</summary>
public sealed class GesNetworkOptions
{
    /// <summary>
    /// Creates the options of a connection within one process, such as a loopback: the message transport, packets of 65535
    /// bytes, no acknowledgement delay, no timeout or keepalive and no encryption on either side.
    /// </summary>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions InProcess() => new()
    {
        Transport = GesNetworkTransport.Message,
        MaxPacketBytes = GesNetworkWire.MaximumPacketBytes,
        AckDelayMicroseconds = 0,
        TimeoutMicroseconds = 0,
        KeepaliveMicroseconds = 0,
        ClientSecurity = GesNetworkClientSecurity.None,
        ServerSecurity = GesNetworkServerSecurity.None,
    };

    /// <summary>Creates the options of a client on the message transport, such as a WebSocket.</summary>
    /// <param name="security">How the client protects its session.</param>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions Message(GesNetworkClientSecurity security) => Client(GesNetworkTransport.Message, security);

    /// <summary>Creates the options of a server on the message transport, such as a WebSocket.</summary>
    /// <param name="security">How the server protects its sessions.</param>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions Message(GesNetworkServerSecurity security) => Server(GesNetworkTransport.Message, security);

    /// <summary>Creates the options of a client on the stream transport, such as TCP.</summary>
    /// <param name="security">How the client protects its session.</param>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions Stream(GesNetworkClientSecurity security) => Client(GesNetworkTransport.Stream, security);

    /// <summary>Creates the options of a server on the stream transport, such as TCP.</summary>
    /// <param name="security">How the server protects its sessions.</param>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions Stream(GesNetworkServerSecurity security) => Server(GesNetworkTransport.Stream, security);

    /// <summary>Creates the options of a client on the datagram transport, such as UDP.</summary>
    /// <param name="security">How the client protects its session.</param>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions Datagram(GesNetworkClientSecurity security) => Client(GesNetworkTransport.Datagram, security);

    /// <summary>Creates the options of a server on the datagram transport, such as UDP.</summary>
    /// <param name="security">How the server protects its sessions.</param>
    /// <returns>New options; change them freely.</returns>
    public static GesNetworkOptions Datagram(GesNetworkServerSecurity security) => Server(GesNetworkTransport.Datagram, security);

    private static GesNetworkOptions Client(GesNetworkTransport transport, GesNetworkClientSecurity security) =>
        new() { Transport = transport, ClientSecurity = security ?? throw new ArgumentNullException(nameof(security)) };

    private static GesNetworkOptions Server(GesNetworkTransport transport, GesNetworkServerSecurity security) =>
        new() { Transport = transport, ServerSecurity = security ?? throw new ArgumentNullException(nameof(security)) };

    /// <summary>Gets or sets the transport kind. The default is <see cref="GesNetworkTransport.Message"/>.</summary>
    public GesNetworkTransport Transport { get; set; } = GesNetworkTransport.Message;

    /// <summary>
    /// Gets or sets the largest packet received and sent, 1200 to 65535 bytes, or 0 for the transport's default: 1200 on
    /// the datagram transport, else 16384. The default is 0.
    /// </summary>
    public int MaxPacketBytes { get; set; }

    /// <summary>
    /// Gets or sets the limit of pending received bytes, 1 to 1073741824: incomplete messages and undelivered events. Unset,
    /// the default, it is the larger of 4194304 and the largest message this side receives outside bulk routes, topic mode
    /// byte included, at most 1073741824.
    /// </summary>
    public long? MaxPendingReceiveBytes { get; set; }

    /// <summary>Gets or sets the frames received per second, 1 to 1000000, a token bucket of one second. The default is 4096.</summary>
    public int MaxFramesPerSecond { get; set; } = 4096;

    /// <summary>
    /// Gets or sets the limit of queued reliable bytes to send, 1 to 1073741824. Unset, the default, it is the larger of
    /// 1048576 and the largest reliable payload this side sends, at most 1073741824.
    /// </summary>
    public long? MaxSendQueueBytes { get; set; }

    /// <summary>
    /// Gets or sets the timeout without a received packet in microseconds, 1 to 3600000000, or 0 for none. The default is 10
    /// seconds.
    /// </summary>
    public long TimeoutMicroseconds { get; set; } = 10_000_000;

    /// <summary>
    /// Gets or sets the keepalive interval after the last sent packet in microseconds, 1 to 3600000000, or 0 for none. The
    /// default is 1 second.
    /// </summary>
    public long KeepaliveMicroseconds { get; set; } = 1_000_000;

    /// <summary>Gets or sets the delay of an acknowledgement in microseconds, 0 to 3600000000. The default is 10 milliseconds.</summary>
    public long AckDelayMicroseconds { get; set; } = 10_000;

    /// <summary>
    /// Gets or sets the limit of the encoded entry bytes all receiver stores of a connection hold together, 1 to
    /// 1073741824. The default is 67108864.
    /// </summary>
    public long MaxStoreBytes { get; set; } = DefaultStoreBytes;

    /// <summary>
    /// Gets or sets how many store subscriptions the other side may hold at once on the stores this side owns, 0 to 1048576
    /// (specs/Network.md#store-subscriptions). The default is 256.
    /// </summary>
    public int MaxSubscriptions { get; set; } = DefaultSubscriptions;

    /// <summary>
    /// Gets or sets the encoded entry bytes the initial states of the other side's store subscriptions may hold together,
    /// 0 to 1073741824, checked when a subscription arrives; later growth is never refused. The default is 67108864.
    /// </summary>
    public long MaxSubscribedBytes { get; set; } = DefaultStoreBytes;

    // A copy whose changes leave these options alone.
    internal GesNetworkOptions Copy() => (GesNetworkOptions)MemberwiseClone();

    /// <summary>Gets or sets the initial send budget in bytes per second, 0 to 1073741824; 0 for none. The default is 0.</summary>
    public long SendBudgetBytesPerSecond { get; set; }

    /// <summary>
    /// Gets or sets the baseline limit this side announces, 0 to 1073741824: the full record bytes a topic's ring of recent
    /// states holds. The smaller limit of both sides applies. Unset, the default, it is the larger of 65536 and the largest
    /// full record of a topic of the network, at most 1073741824.
    /// </summary>
    public long? MaxBaselineBytes { get; set; }

    /// <summary>
    /// Gets or sets the transfer limit this side announces, 0 to 1073741824: the largest uncompressed data of one bulk
    /// message it sends or receives. It also bounds the bulk send queue. Unset, the default, it is the larger of 67108864
    /// and the largest record of a bulk route of the network, at most 1073741824.
    /// </summary>
    public long? MaxTransferBytes { get; set; }

    /// <summary>Gets or sets whether this side accepts and sends deflate-compressed transfers. The default is true.</summary>
    public bool DeflateTransfers { get; set; } = true;

    /// <summary>
    /// Gets or sets how a client protects its session; required to create a client. The default is none set.
    /// </summary>
    public GesNetworkClientSecurity? ClientSecurity { get; set; }

    /// <summary>
    /// Gets or sets how a server protects its sessions; required to create a server. The default is none set.
    /// </summary>
    public GesNetworkServerSecurity? ServerSecurity { get; set; }

    /// <summary>
    /// Gets or sets how long a server keeps the session of a client whose transport ended, so that the client may resume it,
    /// in microseconds, 0 to 3600000000 (specs/Network.md#resuming). With a window the server's <c>welcome</c> gives the
    /// client a resume key. 0, the default, closes such a session at once; a client ignores the option.
    /// </summary>
    public long ResumeWindowMicroseconds { get; set; }

    /// <summary>
    /// Gets or sets a seed that derives the connection's ephemeral keys and a server's resume keys instead of the system's random generator.
    /// INSECURE: anyone who knows the seed reads the session. For tests and golden bytes only: the socket transports
    /// refuse such options and connections. The default is none.
    /// </summary>
    public ulong? InsecureTestKeySeed { get; set; }

    // The defaults of the derived byte limits.
    internal const long DefaultPendingReceiveBytes = 4194304;
    internal const long DefaultSendQueueBytes = 1048576;
    internal const long DefaultBaselineBytes = 65536;
    internal const long DefaultTransferBytes = 67108864;
    internal const long DefaultStoreBytes = 67108864;
    internal const int DefaultSubscriptions = 256;
    internal const int MaximumSubscriptions = 1_048_576;

    // The largest byte limits and send budget, frame rate and time interval in microseconds.
    internal const long MaximumBytes = 1 << 30;
    internal const int MaximumFramesPerSecond = 1_000_000;
    internal const long MaximumInterval = 3_600_000_000;

    // The packet limit in effect: the configured one, or the transport's default.
    internal int PacketLimit => MaxPacketBytes != 0 ? MaxPacketBytes : Transport == GesNetworkTransport.Datagram ? GesNetworkWire.MinimumPacketBytes : 16384;

    internal void Validate()
    {
        if (MaxPacketBytes != 0 && MaxPacketBytes is < GesNetworkWire.MinimumPacketBytes or > GesNetworkWire.MaximumPacketBytes)
            throw new ArgumentOutOfRangeException(nameof(MaxPacketBytes), "The packet limit is 0 or 1200 to 65535 bytes.");
        if (MaxPendingReceiveBytes is < 1 or > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(MaxPendingReceiveBytes));
        if (MaxFramesPerSecond is < 1 or > MaximumFramesPerSecond) throw new ArgumentOutOfRangeException(nameof(MaxFramesPerSecond));
        if (MaxSendQueueBytes is < 1 or > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(MaxSendQueueBytes));
        if (MaxStoreBytes is < 1 or > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(MaxStoreBytes));
        if (MaxSubscriptions is < 0 or > MaximumSubscriptions) throw new ArgumentOutOfRangeException(nameof(MaxSubscriptions));
        if (MaxSubscribedBytes is < 0 or > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(MaxSubscribedBytes));
        if (TimeoutMicroseconds is < 0 or > MaximumInterval) throw new ArgumentOutOfRangeException(nameof(TimeoutMicroseconds));
        if (KeepaliveMicroseconds is < 0 or > MaximumInterval) throw new ArgumentOutOfRangeException(nameof(KeepaliveMicroseconds));
        if (AckDelayMicroseconds is < 0 or > MaximumInterval) throw new ArgumentOutOfRangeException(nameof(AckDelayMicroseconds));
        if (ResumeWindowMicroseconds is < 0 or > MaximumInterval) throw new ArgumentOutOfRangeException(nameof(ResumeWindowMicroseconds));
        if (SendBudgetBytesPerSecond is < 0 or > MaximumBytes) throw new ArgumentOutOfRangeException(nameof(SendBudgetBytesPerSecond));
        if (MaxBaselineBytes is < 0 or > GesNetworkWire.MaximumBaselineBytes) throw new ArgumentOutOfRangeException(nameof(MaxBaselineBytes));
        if (MaxTransferBytes is < 0 or > GesNetworkWire.MaximumTransferBytes) throw new ArgumentOutOfRangeException(nameof(MaxTransferBytes));
        if (Transport is not (GesNetworkTransport.Message or GesNetworkTransport.Stream or GesNetworkTransport.Datagram))
            throw new ArgumentOutOfRangeException(nameof(Transport));
    }
}

/// <summary>The security level of a session.</summary>
public enum GesNetworkSecurity
{
    /// <summary>The session is not encrypted.</summary>
    None,

    /// <summary>
    /// The session is encrypted with a server key the client received during the handshake; it protects only against
    /// attackers who read but do not change packets. A server reports this level for every encrypted session.
    /// </summary>
    Encrypted,

    /// <summary>The session is encrypted with the server key the client was given in advance.</summary>
    Verified,
}
