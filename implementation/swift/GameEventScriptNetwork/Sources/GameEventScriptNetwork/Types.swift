// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

/// The stable `network.*` codes a connection closes or cancels a transfer with.
public enum GesNetworkCodes {
    /// The peer speaks another protocol or another protocol version.
    public static let protocolMismatch = "network.protocolMismatch"
    /// The networks of both sides differ; the detail names the differing roots.
    public static let schemaMismatch = "network.schemaMismatch"
    /// A received packet or frame breaks the wire format.
    public static let malformed = "network.malformed"
    /// A received packet exceeds the packet limit.
    public static let packetTooLarge = "network.packetTooLarge"
    /// A received message exceeds the largest encoding of its route's root.
    public static let messageTooLarge = "network.messageTooLarge"
    /// Received messages not yet taken exceed the pending limit.
    public static let queueFull = "network.queueFull"
    /// The peer sends more frames per second than allowed.
    public static let rateExceeded = "network.rateExceeded"
    /// Nothing arrived from the peer within the timeout.
    public static let timeout = "network.timeout"
    /// The server refused the client.
    public static let refused = "network.refused"
    /// The peer sent on a route only this side may send on.
    public static let unexpectedRoute = "network.unexpectedRoute"
    /// One side closed the connection in order.
    public static let closed = "network.closed"
    /// The transport ended without a close packet.
    public static let transportClosed = "network.transportClosed"
    /// A transfer announces more bytes than the receiver's transfer limit.
    public static let transferTooLarge = "network.transferTooLarge"
    /// A transfer's header, compressed data or hash is invalid.
    public static let transferCorrupt = "network.transferCorrupt"
    /// The host cancelled a transfer without giving its own code.
    public static let transferCancelled = "network.transferCancelled"
    /// A server without a key received a key request or a sealed `hello`.
    public static let insecure = "network.insecure"
    /// A sealed `hello`, `welcome` or packet does not authenticate.
    public static let authenticationFailed = "network.authenticationFailed"
    /// The owner's resolver of a store failed or gave an invalid answer.
    public static let storeFailed = "network.storeFailed"
    /// The server closed the session to restart: a client end with a reconnect policy connects again
    /// (specs/Network.md#reconnecting).
    public static let restarting = "network.restarting"
    /// A suspended client of a server ended without being resumed: its resume window passed, a hello that presented its key
    /// started a new session or was refused, or the server end held more suspended clients than it keeps
    /// (specs/Network.md#resuming).
    public static let notResumed = "network.notResumed"
}

/// The result of queueing a message.
public enum GesNetworkSendStatus: Sendable, Equatable {
    /// The message is queued; on a latest route it replaces an older message not yet started.
    case queued
    /// The connection is not connected.
    case notConnected
    /// The reliable queue or the bulk queue would exceed its limit; the message is not queued.
    case queueFull
    /// The message exceeds the largest encoding of the route's root, or, on a bulk route, this side's or the peer's
    /// transfer limit.
    case messageTooLarge
    /// The route does not exist, or this side does not send it with this verb.
    case invalidRoute
    /// The server's host has not subscribed the client to the topic.
    case notSubscribed
}

/// The state of a connection.
public enum GesNetworkState: Sendable, Equatable {
    /// A client that has not received the welcome yet.
    case hello
    /// A server waiting for the client's hello.
    case awaitHello
    /// A server waiting for the host to accept or refuse the client.
    case awaitAccept
    /// Both sides exchange messages.
    case connected
    /// The connection ended; it sends at most its close packet.
    case closed
    /// The session lost its transport and waits for the next one (specs/Network.md#reconnecting): a client of a client end
    /// with a reconnect policy that connects again, or a server with a resume window whose client may resume
    /// (specs/Network.md#resuming). It counts as connected: sends, publishes and store requests wait within the connected
    /// limits; a resumed session delivers them, a new one drops them.
    case suspended
}

/// How the transport delimits packets.
public enum GesNetworkTransport: Sendable, Equatable {
    /// The transport keeps packet boundaries, as a WebSocket or an in-process channel.
    case message
    /// The transport is a byte stream, as TCP; every packet carries a varint length prefix.
    case stream
    /// One datagram per packet, for example UDP. Packets may be lost, duplicated, delayed or reordered; the connection
    /// resends what is lost and restores the order of each class.
    case datagram
}

/// The security level of a session.
public enum GesNetworkSecurity: Sendable, Equatable {
    /// The session is not encrypted.
    case none
    /// The session is encrypted with a server key the client received during the handshake; it protects only against
    /// attackers who read but do not change packets. A server reports this level for every encrypted session.
    case encrypted
    /// The session is encrypted with the server key the client was given in advance.
    case verified
}

/// The kind of a connection event.
public enum GesNetworkEventKind: Sendable, Equatable {
    /// No event is waiting.
    case none
    /// A client's hello arrived; the payload is its token. The host accepts or refuses it.
    case connecting
    /// The connection is connected.
    case connected
    /// A message arrived on a route.
    case message
    /// The connection closed with a code and a detail.
    case closed
    /// A transfer on a bulk route advanced: the receiver got more of its bytes, or the peer confirmed more of the bytes
    /// sent.
    case transferProgress
    /// A transfer was cancelled by this side, by its host or by the peer; the session continues.
    case transferCancelled
    /// A tick is complete: the message events of its changed members precede it. `GesNetworkEvent.tickNumber` tells
    /// its number.
    case tick
    /// A receiver store changed: entries of a fetch, a resolve, sending state or a store subscription arrived.
    /// `GesNetworkEvent.route` tells the store's index in `GesBoundNetwork.stores`; `GesNetworkEvent.changes` holds the
    /// changes a host passes to `GameEventScriptHost.reportChanges(_:_:)` for its cache watchers.
    case storeUpdated
    /// The other side sent a change request to stores this side owns and accepts changes for: `GesNetworkEvent.changeRequest`
    /// holds it, for `GameEventScriptHost.submitChangeRequest(_:sink:)` with `GesNetworkConnection.changeAnswers`.
    /// `GesNetworkEvent.route` tells the store index of its first operation.
    case changeRequested
    /// The owner answered a change request this side sent through `GesNetworkConnection.changeRoute`:
    /// `GesNetworkEvent.transaction`, `GesNetworkEvent.reason` and `GesNetworkEvent.detail` are the arguments of
    /// `GameEventScriptHost.receiveChangeAnswer(_:reason:detail:conflicts:issues:)`. `GesNetworkEvent.route` tells the store index of the
    /// request's first operation.
    case changeAnswered
    /// The other side asked this owner to compensate a change request it sent: `GesNetworkEvent.compensationRequest` holds
    /// it, for `GameEventScriptHost.compensateChangeRequest(_:sink:)` with `GesNetworkConnection.compensationAnswers`.
    /// `GesNetworkEvent.route` tells the store index of the request's first operation.
    case compensationRequested
    /// The owner answered a compensation this side sent through `GesNetworkConnection.changeRoute`:
    /// `GesNetworkEvent.transaction` and `GesNetworkEvent.reason` are the arguments of
    /// `GameEventScriptHost.receiveCompensationAnswer(_:reason:)`. `GesNetworkEvent.route` tells the store index of the
    /// request's first operation.
    case compensationAnswered
    /// The owner or this side's cache refused a store subscription this side sent through `GesNetworkConnection.changeRoute`
    /// (specs/Network.md#store-subscriptions): `GesNetworkEvent.subscription` and `GesNetworkEvent.refusal` tell which and
    /// why. The connection has already ended it in its `GesNetworkConnection.receivingHost`; the event only informs the
    /// embedding, which does not pass it on. `GesNetworkEvent.route` tells the index of the target's store, -1 with
    /// `GesSubscriptionRefusal.notShared`, for which there is none.
    case subscriptionRefused
}

/// One event of a connection.
public struct GesNetworkEvent {
    /// The kind of the event.
    public let kind: GesNetworkEventKind
    /// The route of a message or transfer event; -1 for other events.
    public let route: Int
    /// The message bytes or the client's token. The bytes stay valid until the next call of
    /// `GesNetworkConnection.nextEvent()` or the release of the connection.
    public let payload: UnsafeRawBufferPointer
    /// The `network.*` code of a close or the code of a cancelled transfer; empty otherwise.
    public let code: String
    /// The detail of a close, at most 512 UTF-8 bytes, or the detail tag name of a change answer; empty otherwise.
    public let detail: String
    /// Whether the peer closed the connection or cancelled the transfer.
    public let byPeer: Bool
    /// The transfer id, 0 to 65535, of a transfer event or of a message on a bulk route; -1 for other events.
    public let transferId: Int
    /// The bytes of a progress event: received ones on the receiver, confirmed ones on the sender. Both count the
    /// transfer's encoded bytes; 0 for other events.
    public let bytes: Int64
    /// The encoded length of a progress event's transfer; 0 for other events.
    public let total: Int64
    /// The number, 0 to 65535, of a tick event; -1 for other events.
    public let tickNumber: Int
    /// The request of a `GesNetworkEventKind.changeRequested` event; nil for other events.
    public var changeRequest: GesChangeRequest? = nil
    /// This side's transaction id that a `GesNetworkEventKind.changeAnswered` or `GesNetworkEventKind.compensationAnswered`
    /// event answers; 0 for other events.
    public var transaction: Int64 = 0
    /// The reason of a `GesNetworkEventKind.changeAnswered` event: `GesTransactionReason.none` when the owner applied the
    /// request, otherwise the reason it rejected it with; of a `GesNetworkEventKind.compensationAnswered` event:
    /// `GesTransactionReason.none` when the owner compensated it, otherwise why not; `GesTransactionReason.none` for other
    /// events.
    public var reason: GesTransactionReason = .none
    /// The number of conflicts the owner parked a `GesNetworkEventKind.changeAnswered` event's request with, whose reason
    /// is then `GesTransactionReason.conflict`; 0 for other answers and events.
    public var conflicts = 0
    /// The issues of a `GesNetworkEventKind.changeAnswered` event's rejection in strictly ascending operation order
    /// (specs/HostRuntime.md#answer-issues), which a host passes to
    /// `GameEventScriptHost.receiveChangeAnswer(_:reason:detail:conflicts:issues:)`; empty for other answers and events.
    public var issues: [GesChangeIssue] = []
    /// The request of a `GesNetworkEventKind.compensationRequested` event; nil for other events.
    public var compensationRequest: GesCompensationRequest? = nil
    /// The target of a `GesNetworkEventKind.subscriptionRefused` event; nil for other events.
    public var subscription: GesSubscriptionTarget? = nil
    /// Why a `GesNetworkEventKind.subscriptionRefused` event's subscription was refused; `GesSubscriptionRefusal.limit`
    /// for other events.
    public var refusal: GesSubscriptionRefusal = .limit
    /// The changes of a `GesNetworkEventKind.storeUpdated` event's cache in handle order, for the cache watchers
    /// (specs/Network.md#store-subscriptions): a pushed frame creates, changes and removes entries; other entries that
    /// arrive change an entry the cache held at another version; an eviction changes nothing. Empty for other events.
    public var changes: [GesHandleChange] = []
    /// The identities a `GesNetworkEventKind.storeUpdated` event's cache gained, in handle order, whatever brought them: an
    /// answer, a pushed frame or the state sent with a message (specs/Network.md#cache-updates). Empty for other events.
    public var added: [GesHandle] = []
    /// The identities a `GesNetworkEventKind.storeUpdated` event's cache held before and now holds at another content hash,
    /// in handle order. Empty for other events.
    public var changed: [GesHandle] = []
    /// The entries the owner removed from a `GesNetworkEventKind.storeUpdated` event's cache, in handle order, each with its
    /// reason: `GesStoreRemovalReason.missing`, `.notVisible` or `.removed` as the owner answered or pushed it, or
    /// `.unlisted` for an entry an index no longer lists. It also holds, with `.notVisible`, an entry the cache did not
    /// hold that the owner answered not visible for an unanswered subscription, such as the initial state of an entry
    /// subscription. Empty for other events.
    public var removed: [GesStoreRemoval] = []
    /// The entries this side evicted from a `GesNetworkEventKind.storeUpdated` event's cache, in handle order
    /// (specs/Network.md#cache-eviction), each with the reason `GesStoreRemovalReason.evicted`. Empty for other events.
    public var evicted: [GesStoreRemoval] = []
    /// Why this side closed the connection of a `GesNetworkEventKind.closed` event when an error caused the close, such
    /// as the description of the error an owner's store resolver threw (specs/Network.md#stores). It stays on this side:
    /// the peer receives only `detail`. Empty for other closes and events.
    public var cause = ""
}

/// Why a receiver's cache does not hold an entry (specs/Network.md#cache-updates): the owner's answer, an index that no
/// longer lists it, or this side's eviction.
public enum GesStoreRemovalReason: Sendable, Equatable {
    /// The owner answered or pushed `missing`: it has no such object, as for an object it deleted.
    case missing

    /// The owner answered or pushed `notVisible`: the object exists, but the owner does not show it to this side, or it left
    /// a filtered projection.
    case notVisible

    /// The owner answered or pushed the entry form `removed`: the object left the listed set.
    case removed

    /// An index no longer lists the entry; it leaves out missing and invisible objects alike, so it does not tell which.
    case unlisted

    /// This side evicted the entry to make room (specs/Network.md#cache-eviction); the owner may still have it.
    case evicted

    /// A reconnected client started a new session, which empties every cache (specs/Network.md#reconnecting); the owner may
    /// still have the entry.
    case reset
}

/// One entry a receiver's cache dropped, with the reason it dropped it.
public struct GesStoreRemoval: Sendable, Hashable {
    /// The entry's identity, without version, ref or projection.
    public let handle: GesHandle
    /// Why the cache dropped the entry.
    public let reason: GesStoreRemovalReason

    /// Creates a removal.
    ///
    /// - Parameters:
    ///   - handle: The entry's identity, without version, ref or projection.
    ///   - reason: Why the cache dropped it.
    public init(handle: GesHandle, reason: GesStoreRemovalReason) {
        self.handle = handle
        self.reason = reason
    }
}

/// The limits and timings of a connection. Times are microseconds.
public struct GesNetworkOptions: Sendable, Equatable {
    /// How the transport delimits packets.
    public var transport: GesNetworkTransport = .message
    /// The largest packet this side sends or receives, from 1200 to 65535 bytes, or 0 for the transport's default:
    /// 1200 on the datagram transport, else 16384.
    public var maxPacketBytes = 0
    /// The largest number of received bytes not yet taken as events, 1 to 1073741824. Unset, the default, it is the
    /// larger of 4194304 and the largest message this side receives outside bulk routes, topic mode byte included, at most
    /// 1073741824.
    public var maxPendingReceiveBytes: Int64?
    /// The most frames the peer may send per second, 1 to 1000000.
    public var maxFramesPerSecond = 4096
    /// The largest number of reliable bytes waiting to be sent, 1 to 1073741824. Unset, the default, it is the larger of
    /// 1048576 and the largest reliable payload this side sends, at most 1073741824.
    public var maxSendQueueBytes: Int64?
    /// How long the connection waits for anything from the peer, 1 to 3600000000, or 0 for no timeout.
    public var timeoutMicroseconds: Int64 = 10_000_000
    /// How long a connected side stays silent before it sends an empty data packet, 1 to 3600000000, or 0 for no
    /// keepalive.
    public var keepaliveMicroseconds: Int64 = 1_000_000
    /// How long an acknowledgement may wait for frames to travel with, 0 to 3600000000.
    public var ackDelayMicroseconds: Int64 = 10_000
    /// The limit of the encoded entry bytes all receiver stores of a connection hold together, 1 to 1073741824. The
    /// default is 67108864.
    public var maxStoreBytes: Int64 = GesNetworkOptions.defaultStoreBytes
    /// How many store subscriptions the other side may hold at once on the stores this side owns, 0 to 1048576
    /// (specs/Network.md#store-subscriptions). The default is 256.
    public var maxSubscriptions = GesNetworkOptions.defaultSubscriptions
    /// The encoded entry bytes the initial states of the other side's store subscriptions may hold together, 0 to
    /// 1073741824, checked when a subscription arrives; later growth is never refused. The default is 67108864.
    public var maxSubscribedBytes: Int64 = GesNetworkOptions.defaultStoreBytes
    /// The bytes per second this side sends, 0 to 1073741824; 0 sends without a budget.
    public var sendBudgetBytesPerSecond: Int64 = 0
    /// The baseline limit this side announces, 0 to 1073741824: the full record bytes a topic's ring of recent states
    /// holds. The smaller limit of both sides applies. Unset, the default, it is the larger of 65536 and the largest full
    /// record of a topic of the network, at most 1073741824.
    public var maxBaselineBytes: Int64?
    /// The transfer limit this side announces, 0 to 1073741824: the largest uncompressed data of one bulk message it
    /// sends or receives. It also bounds the bulk send queue. Unset, the default, it is the larger of 67108864 and the
    /// largest record of a bulk route of the network, at most 1073741824.
    public var maxTransferBytes: Int64?
    /// Whether this side accepts and sends deflate-compressed transfers.
    public var deflateTransfers = true
    /// How a client protects its session; client only. A client without one cannot be created. The default is none.
    public var clientSecurity: GesNetworkClientSecurity?
    /// How a server protects its sessions; server only. A server without one cannot be created. The default is none.
    public var serverSecurity: GesNetworkServerSecurity?
    /// How long a server keeps the session of a client whose transport ended, so that the client may resume it, in
    /// microseconds, 0 to 3600000000 (specs/Network.md#resuming). With a window the server's `welcome` gives the client a
    /// resume key. 0, the default, closes such a session at once; a client ignores the option.
    public var resumeWindowMicroseconds: Int64 = 0
    /// A seed that derives the connection's ephemeral keys and a server's resume keys instead of the system's random generator. INSECURE: anyone
    /// who knows the seed reads the session. For tests and golden bytes only: the socket transports refuse such
    /// options and connections. The default is none.
    public var insecureTestKeySeed: UInt64?

    /// Creates the default options. They set no security; use a preset or set `clientSecurity` or `serverSecurity`.
    public init() {}

    /// Creates the options of a connection within one process, such as a loopback: the message transport, packets of
    /// 65535 bytes, no acknowledgement delay, no timeout or keepalive and no encryption on either side.
    /// - Returns: New options; change them freely.
    public static func inProcess() -> GesNetworkOptions {
        var options = GesNetworkOptions()
        options.maxPacketBytes = GesNetworkWire.maximumPacketBytes
        options.ackDelayMicroseconds = 0
        options.timeoutMicroseconds = 0
        options.keepaliveMicroseconds = 0
        options.clientSecurity = .unencrypted
        options.serverSecurity = .unencrypted
        return options
    }

    /// Creates the options of a client on the message transport, such as a WebSocket.
    /// - Parameter client: How the client protects its session.
    /// - Returns: New options; change them freely.
    public static func message(client: GesNetworkClientSecurity) -> GesNetworkOptions { make(.message, client: client) }

    /// Creates the options of a server on the message transport, such as a WebSocket.
    /// - Parameter server: How the server protects its sessions.
    /// - Returns: New options; change them freely.
    public static func message(server: GesNetworkServerSecurity) -> GesNetworkOptions { make(.message, server: server) }

    /// Creates the options of a client on the stream transport, such as TCP.
    /// - Parameter client: How the client protects its session.
    /// - Returns: New options; change them freely.
    public static func stream(client: GesNetworkClientSecurity) -> GesNetworkOptions { make(.stream, client: client) }

    /// Creates the options of a server on the stream transport, such as TCP.
    /// - Parameter server: How the server protects its sessions.
    /// - Returns: New options; change them freely.
    public static func stream(server: GesNetworkServerSecurity) -> GesNetworkOptions { make(.stream, server: server) }

    /// Creates the options of a client on the datagram transport, such as UDP.
    /// - Parameter client: How the client protects its session.
    /// - Returns: New options; change them freely.
    public static func datagram(client: GesNetworkClientSecurity) -> GesNetworkOptions { make(.datagram, client: client) }

    /// Creates the options of a server on the datagram transport, such as UDP.
    /// - Parameter server: How the server protects its sessions.
    /// - Returns: New options; change them freely.
    public static func datagram(server: GesNetworkServerSecurity) -> GesNetworkOptions { make(.datagram, server: server) }

    private static func make(_ transport: GesNetworkTransport, client: GesNetworkClientSecurity? = nil, server: GesNetworkServerSecurity? = nil) -> GesNetworkOptions {
        var options = GesNetworkOptions()
        options.transport = transport
        options.clientSecurity = client
        options.serverSecurity = server
        return options
    }

    // The defaults of the derived byte limits.
    static let defaultPendingReceiveBytes: Int64 = 4_194_304
    static let defaultSendQueueBytes: Int64 = 1_048_576
    static let defaultBaselineBytes: Int64 = 65536
    static let defaultTransferBytes: Int64 = 67_108_864
    static let defaultStoreBytes: Int64 = 67_108_864
    static let defaultSubscriptions = 256
    static let maximumSubscriptions = 1_048_576

    // The largest byte limits and send budget, frame rate and time interval in microseconds.
    static let maximumBytes: Int64 = 1 << 30
    static let maximumFramesPerSecond = 1_000_000
    static let maximumInterval: Int64 = 3_600_000_000

    // The packet limit in effect: the configured one, or the transport's default.
    var packetLimit: Int { maxPacketBytes != 0 ? maxPacketBytes : transport == .datagram ? GesNetworkWire.minimumPacketBytes : 16384 }

    func validate() throws {
        if maxPacketBytes != 0 && (maxPacketBytes < GesNetworkWire.minimumPacketBytes || maxPacketBytes > GesNetworkWire.maximumPacketBytes) {
            throw GesApiError.invalidArgument("The packet limit is 0 or 1200 to 65535 bytes.")
        }
        if let maxPendingReceiveBytes, !(1...Self.maximumBytes).contains(maxPendingReceiveBytes) { throw GesApiError.invalidArgument("The pending receive limit is 1 to 1073741824 bytes.") }
        if !(1...Self.maximumFramesPerSecond).contains(maxFramesPerSecond) { throw GesApiError.invalidArgument("The frame rate is 1 to 1000000 frames per second.") }
        if let maxSendQueueBytes, !(1...Self.maximumBytes).contains(maxSendQueueBytes) { throw GesApiError.invalidArgument("The send queue limit is 1 to 1073741824 bytes.") }
        if !(1...Self.maximumBytes).contains(maxStoreBytes) { throw GesApiError.invalidArgument("The store limit is 1 to 1073741824 bytes.") }
        if !(0...Self.maximumSubscriptions).contains(maxSubscriptions) { throw GesApiError.invalidArgument("The subscription limit is 0 to 1048576.") }
        if !(0...Self.maximumBytes).contains(maxSubscribedBytes) { throw GesApiError.invalidArgument("The subscribed bytes limit is 0 to 1073741824 bytes.") }
        if !(0...Self.maximumInterval).contains(timeoutMicroseconds) { throw GesApiError.invalidArgument("The timeout is 0 to 3600000000 microseconds.") }
        if !(0...Self.maximumInterval).contains(keepaliveMicroseconds) { throw GesApiError.invalidArgument("The keepalive is 0 to 3600000000 microseconds.") }
        if !(0...Self.maximumInterval).contains(ackDelayMicroseconds) { throw GesApiError.invalidArgument("The acknowledgement delay is 0 to 3600000000 microseconds.") }
        if !(0...Self.maximumInterval).contains(resumeWindowMicroseconds) { throw GesApiError.invalidArgument("The resume window is 0 to 3600000000 microseconds.") }
        if !(0...Self.maximumBytes).contains(sendBudgetBytesPerSecond) { throw GesApiError.invalidArgument("The send budget is 0 to 1073741824 bytes per second.") }
        if let maxBaselineBytes, maxBaselineBytes < 0 || maxBaselineBytes > Int64(GesNetworkWire.maximumBaselineBytes) {
            throw GesApiError.invalidArgument("The baseline limit is 0 to 1073741824 bytes.")
        }
        if let maxTransferBytes, maxTransferBytes < 0 || maxTransferBytes > Int64(GesNetworkWire.maximumTransferBytes) {
            throw GesApiError.invalidArgument("The transfer limit is 0 to 1073741824 bytes.")
        }
    }
}
