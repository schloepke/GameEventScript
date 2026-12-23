// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

/// One connection's transport as an end drives it: it passes received packets to the connection and hands the
/// connection's packets to the transport. Implementations come from a connector or an acceptor.
public protocol GesNetworkLink: AnyObject {
    /// The connection this link carries.
    var connection: GesNetworkConnection { get }

    /// The address of the client whose transport an acceptor accepted (specs/Network.md#client-addresses), or nil, the
    /// default, when the transport has none or does not know it. A server end reads it once, when it takes the link.
    var remoteAddress: GesNetworkAddress? { get }

    /// Passes every received packet to the connection, advances it to `now` and reports the end of the transport with
    /// `GesNetworkConnection.transportClosed()`.
    /// - Parameter now: The current time in microseconds.
    /// - Throws: `GesApiError.invalidArgument` when the time goes back behind the connection's.
    func receive(now: Int64) throws

    /// Hands every packet the connection has due to the transport.
    /// - Throws: An error of the connection's `transmit(into:)`.
    func transmit() throws

    /// Releases the transport once the packets already handed to it have left. Does nothing when called again.
    func close()
}

extension GesNetworkLink {
    /// No address, the default of a transport that has none or does not know it.
    public var remoteAddress: GesNetworkAddress? { nil }
}

/// Opens the transport of a client end.
public protocol GesNetworkConnector: AnyObject {
    /// The transport the connector opens; the client end's options must use it.
    var transport: GesNetworkTransport { get }

    /// Starts opening the transport of a client connection without blocking. The link may still be connecting: it
    /// takes packets once the transport is open, and a failure to open ends the transport.
    /// - Parameter connection: The client connection.
    /// - Returns: The link of the connection.
    /// - Throws: An error when the connector cannot start opening the transport at all.
    func connect(_ connection: GesNetworkConnection) throws -> any GesNetworkLink
}

/// Accepts the transports of a server end's clients.
public protocol GesNetworkAcceptor: AnyObject {
    /// The link type of the accepted clients; a server end sees it as `any GesNetworkLink`.
    associatedtype Accepted: GesNetworkLink

    /// Takes the next accepted client without blocking.
    /// - Parameter now: The current time in microseconds, which the new server connection starts at.
    /// - Returns: The link of a new server connection, or `nil` when no client waits.
    /// - Throws: An error when the acceptor cannot create the server connection.
    func accept(now: Int64) throws -> Accepted?

    /// Stops accepting and releases the clients that wait. Does nothing when called again.
    func close()
}

/// The kind of an end event.
public enum GesNetworkEndEventKind: Sendable, Equatable {
    /// A client asks to connect; the payload is its token. Server only: the end accepts it after the handler returns
    /// unless the handler refused it with `GesNetworkServerEnd.refuse(client:detail:)`.
    case connecting
    /// The client's session is established, with the reached security. Client only.
    case connected
    /// The client's connection closed, with its code, detail and whether the peer closed it. Client only.
    case disconnected
    /// A client was accepted and is connected, with the reached security. Server only.
    case clientConnected
    /// A client's connection closed, with its code, detail and whether the peer closed it; the client leaves the end.
    /// Server only.
    case clientDisconnected
    /// A complete message arrived on a route.
    case message
    /// A tick is complete: the message events of its changed members precede it.
    case tick
    /// A transfer on a bulk route advanced.
    case transferProgress
    /// A transfer was cancelled; the session continues.
    case transferCancelled
    /// A receiver store changed; `GesNetworkEndEvent.route` tells the store's index.
    case storeUpdated
    /// The other side sent a change request to stores this side owns; `GesNetworkEndEvent.changeRequest` holds it and
    /// `GesNetworkEndEvent.route` tells the store index of its first operation.
    case changeRequested
    /// The owner answered a change request this side sent: `GesNetworkEndEvent.transaction`, `GesNetworkEndEvent.reason`
    /// and `GesNetworkEndEvent.detail` tell the answer.
    case changeAnswered
    /// The other side asked this owner to compensate a change request; `GesNetworkEndEvent.compensationRequest` holds it
    /// and `GesNetworkEndEvent.route` tells the store index of the request's first operation.
    case compensationRequested
    /// The owner answered a compensation this side sent: `GesNetworkEndEvent.transaction` and `GesNetworkEndEvent.reason`
    /// tell the answer.
    case compensationAnswered
    /// The owner or this side's cache refused a store subscription this side sent, which has ended
    /// (specs/Network.md#store-subscriptions): `GesNetworkEndEvent.subscription` and `GesNetworkEndEvent.refusal` tell which
    /// and why. The connection has already ended it in its `GesNetworkConnection.receivingHost`; the event only informs the
    /// embedding, which does not pass it on.
    case subscriptionRefused
    /// The last event of a poll that reported at least one message or tick.
    case received
    /// The client's session lost its transport and the end connects again (specs/Network.md#reconnecting):
    /// `GesNetworkEndEvent.attempt` and `GesNetworkEndEvent.delayMicroseconds` tell the next attempt, `GesNetworkEndEvent.code`,
    /// `GesNetworkEndEvent.detail` and `GesNetworkEndEvent.byPeer` the drop. The handler may set the token of the attempt
    /// with `GesNetworkClientEnd.setToken(_:)`. Client only.
    case reconnecting
    /// The client's end connected again, with the reached security; `GesNetworkEndEvent.resumed` tells whether the session
    /// resumed or is new. A new session dropped the sends that waited and emptied the caches. Client only.
    case reconnected
    /// A client's transport ended and the server keeps its session for its resume window (specs/Network.md#resuming):
    /// `GesNetworkEndEvent.code`, `GesNetworkEndEvent.detail` and `GesNetworkEndEvent.byPeer` tell the drop. The client
    /// stays in the end and receives what the host sends while it is suspended; it ends with `clientDisconnected` and
    /// `network.notResumed` when it does not resume. Server only.
    case clientSuspended
    /// A suspended client resumed its session over a new transport, with the reached security, after the host's
    /// `GesNetworkServerEnd.resume(client:previous:)` and the client's first data packet. Server only.
    case clientResumed
}

/// One end event. The payload is borrowed and valid only until the handler returns.
public struct GesNetworkEndEvent {
    /// The event kind.
    public let kind: GesNetworkEndEventKind
    /// The end-local id of the client on a server end; -1 on a client end and for `GesNetworkEndEventKind.received`.
    public let client: Int
    /// The end-local id of the suspended or connected client whose resume key a `GesNetworkEndEventKind.connecting` event's
    /// hello presented, which the handler may resume with `GesNetworkServerEnd.resume(client:previous:)`
    /// (specs/Network.md#resuming); -1 without one and for other events.
    public let previous: Int
    /// The address of the client's transport on a `GesNetworkEndEventKind.connecting`, `GesNetworkEndEventKind.clientConnected`
    /// or `GesNetworkEndEventKind.clientResumed` event, after a resumption that of the new transport
    /// (specs/Network.md#client-addresses); nil for other events and when the transport has none.
    /// `GesNetworkServerEnd.remoteAddress(client:)` gives it at any time.
    public let remoteAddress: GesNetworkAddress?
    /// The route index of a message or transfer event; -1 for other events.
    public let route: Int
    /// The message payload or the client's token; empty for other events. The bytes stay valid until the handler
    /// returns; copy them to keep them.
    public let payload: UnsafeRawBufferPointer
    /// The close code of a disconnect, reconnecting or suspended event or the code of a cancelled transfer; empty for other events.
    public let code: String
    /// The close detail of a disconnect, reconnecting or suspended event or the detail tag name of a change answer; empty for other
    /// events.
    public let detail: String
    /// Why this side closed the connection of a disconnect when an error caused the close, such as the description of the
    /// error an owner's store resolver threw (specs/Network.md#stores). It stays on this side: the peer receives only
    /// `detail`. Empty for other disconnects and events.
    public let cause: String
    /// Whether the peer closed the connection of a disconnect, reconnecting or suspended event or cancelled the transfer of a
    /// cancelled event.
    public let byPeer: Bool
    /// The reached security of a connect, reconnect or resumed event; `GesNetworkSecurity.none` for other events.
    public let security: GesNetworkSecurity
    /// The number of the next attempt of a `GesNetworkEndEventKind.reconnecting` event, from 1; 0 for other events.
    public let attempt: Int
    /// The delay in microseconds before the next attempt of a `GesNetworkEndEventKind.reconnecting` event, its jitter
    /// included; 0 for other events.
    public let delayMicroseconds: Int64
    /// Whether the session of a `GesNetworkEndEventKind.reconnected` event resumed; false for a new session and other
    /// events.
    public let resumed: Bool
    /// The number, 0 to 65535, of a tick event; -1 for other events.
    public let tickNumber: Int
    /// The transfer id of a transfer event or of a message on a bulk route; -1 for other events.
    public let transferId: Int
    /// The bytes of a progress event; 0 for other events.
    public let bytes: Int64
    /// The encoded length of a progress event's transfer; 0 for other events.
    public let total: Int64
    /// The request of a `GesNetworkEndEventKind.changeRequested` event; nil for other events.
    public let changeRequest: GesChangeRequest?
    /// The request of a `GesNetworkEndEventKind.compensationRequested` event; nil for other events.
    public let compensationRequest: GesCompensationRequest?
    /// This side's transaction id that a `GesNetworkEndEventKind.changeAnswered` or
    /// `GesNetworkEndEventKind.compensationAnswered` event answers; 0 for other events.
    public let transaction: Int64
    /// The reason of a `GesNetworkEndEventKind.changeAnswered` event: `GesTransactionReason.none` when the owner applied the
    /// request; of a `GesNetworkEndEventKind.compensationAnswered` event: `GesTransactionReason.none` when the owner
    /// compensated it; `GesTransactionReason.none` for other events.
    public let reason: GesTransactionReason
    /// The number of conflicts the owner parked a `GesNetworkEndEventKind.changeAnswered` event's request with, whose
    /// reason is then `GesTransactionReason.conflict`; 0 for other answers and events.
    public let conflicts: Int
    /// The issues of a `GesNetworkEndEventKind.changeAnswered` event's rejection in strictly ascending operation order
    /// (specs/HostRuntime.md#answer-issues); empty for other answers and events.
    public let issues: [GesChangeIssue]
    /// The target of a `GesNetworkEndEventKind.subscriptionRefused` event; nil for other events.
    public let subscription: GesSubscriptionTarget?
    /// Why a `GesNetworkEndEventKind.subscriptionRefused` event's subscription was refused; `GesSubscriptionRefusal.limit`
    /// for other events.
    public let refusal: GesSubscriptionRefusal
    /// The changes of a `GesNetworkEndEventKind.storeUpdated` event's cache in handle order, for the cache watchers of the
    /// receiving host (specs/Network.md#store-subscriptions); empty for other events.
    public let changes: [GesHandleChange]
    /// The identities a `GesNetworkEndEventKind.storeUpdated` event's cache gained, in handle order, whatever brought them
    /// (specs/Network.md#cache-updates); empty for other events.
    public let added: [GesHandle]
    /// The identities a `GesNetworkEndEventKind.storeUpdated` event's cache now holds at another content hash, in handle
    /// order; empty for other events.
    public let changed: [GesHandle]
    /// The entries the owner removed from a `GesNetworkEndEventKind.storeUpdated` event's cache, in handle order, each with
    /// its reason (`GesNetworkEvent.removed`); empty for other events.
    public let removed: [GesStoreRemoval]
    /// The entries this side evicted from a `GesNetworkEndEventKind.storeUpdated` event's cache, in handle order, each with
    /// the reason `GesStoreRemovalReason.evicted`; empty for other events.
    public let evicted: [GesStoreRemoval]

    init(
        _ kind: GesNetworkEndEventKind,
        client: Int,
        source: GesNetworkEvent,
        security: GesNetworkSecurity,
        resumed: Bool = false,
        previous: Int = -1,
        remoteAddress: GesNetworkAddress? = nil
    ) {
        self.kind = kind
        self.client = client
        self.previous = previous
        self.remoteAddress = remoteAddress
        route = source.route
        payload = source.payload
        code = source.code
        detail = source.detail
        cause = source.cause
        byPeer = source.byPeer
        self.security = security
        attempt = 0
        delayMicroseconds = 0
        self.resumed = resumed
        tickNumber = source.tickNumber
        transferId = source.transferId
        bytes = source.bytes
        total = source.total
        changeRequest = source.changeRequest
        compensationRequest = source.compensationRequest
        transaction = source.transaction
        reason = source.reason
        conflicts = source.conflicts
        issues = source.issues
        subscription = source.subscription
        refusal = source.refusal
        changes = source.changes
        added = source.added
        changed = source.changed
        removed = source.removed
        evicted = source.evicted
    }

    init(_ kind: GesNetworkEndEventKind, client: Int, security: GesNetworkSecurity, remoteAddress: GesNetworkAddress? = nil) {
        self.init(kind, client: client, security: security, code: "", detail: "", byPeer: false, attempt: 0, delay: 0, resumed: false, remoteAddress: remoteAddress)
    }

    init(
        _ kind: GesNetworkEndEventKind,
        client: Int = -1,
        security: GesNetworkSecurity,
        code: String,
        detail: String,
        byPeer: Bool,
        attempt: Int,
        delay: Int64,
        resumed: Bool,
        remoteAddress: GesNetworkAddress? = nil
    ) {
        self.kind = kind
        self.client = client
        previous = -1
        self.remoteAddress = remoteAddress
        route = -1
        payload = UnsafeRawBufferPointer(start: nil, count: 0)
        self.code = code
        self.detail = detail
        cause = ""
        self.byPeer = byPeer
        self.security = security
        self.attempt = attempt
        delayMicroseconds = delay
        self.resumed = resumed
        tickNumber = -1
        transferId = -1
        bytes = 0
        total = 0
        changeRequest = nil
        compensationRequest = nil
        transaction = 0
        reason = .none
        conflicts = 0
        issues = []
        subscription = nil
        refusal = .limit
        changes = []
        added = []
        changed = []
        removed = []
        evicted = []
    }

    // Translates a connection event kind into an end event kind.
    static func kind(_ kind: GesNetworkEventKind, client: Bool) -> GesNetworkEndEventKind {
        switch kind {
        case .connecting: .connecting
        case .connected: client ? .connected : .clientConnected
        case .closed: client ? .disconnected : .clientDisconnected
        case .message: .message
        case .tick: .tick
        case .transferProgress: .transferProgress
        case .storeUpdated: .storeUpdated
        case .changeRequested: .changeRequested
        case .changeAnswered: .changeAnswered
        case .compensationRequested: .compensationRequested
        case .compensationAnswered: .compensationAnswered
        case .subscriptionRefused: .subscriptionRefused
        case .none, .transferCancelled: .transferCancelled
        }
    }
}

// What the ends ask a connection without sending: the checks of send and publish apart from the state, and the kept
// states of latest topics.
extension GesNetworkConnection {
    var maxSendQueueBytes: Int64 { maxSendQueue }

    // The status send or publish would give for a payload of this length on a connected connection, apart from the
    // queue and, on a server, the subscription.
    func check(_ route: Int, _ length: Int, publish: Bool) -> GesNetworkSendStatus {
        if route < 0 || route >= routeCount || !localSends[route] || (topics[route] == nil) == publish { return .invalidRoute }
        if classes[route] == .bulk { return Int64(length) > transferLimit(route) ? .messageTooLarge : .queued }
        if publish { return Int64(length) >= maxBytes[route] ? .messageTooLarge : .queued }
        return Int64(length) > maxBytes[route] ? .messageTooLarge : .queued
    }

    // Whether the route is a latest topic this side publishes: one a tick can name.
    func isLocalLatestTopic(_ route: Int) -> Bool {
        route >= 0 && route < routeCount && localSends[route] && topics[route] != nil && sendLatest[route] != nil
    }

    // Whether the route queues reliably: a reliable send or a reliable topic.
    func isReliable(_ route: Int) -> Bool { classes[route] == .reliable }

    func isLatest(_ route: Int) -> Bool { classes[route] == .latest }

    func isBulk(_ route: Int) -> Bool { classes[route] == .bulk }

    // The bytes an uncompressed transfer of this length takes in the send queue: its header and its data.
    static func queuedTransferBytes(_ length: Int) -> Int64 { Int64(1 + GesNetworkWire.varintSize64(UInt64(length)) + GesNetworkWire.hashBytes + length) }

    /// Whether the last published state of a latest topic is the record.
    func lastIs(_ route: Int, _ record: [UInt8], _ length: Int) -> Bool {
        guard hasLast[route], let last = lastStates[route]?.record else { return false }
        return last.count == length && gesNetworkWith(record, length) { GesNetworkStateShare.equal($0, last) }
    }

    func isSubscribed(_ route: Int) -> Bool { topics[route]?.subscribed == true }

    // Closes the connection with a code of this side, as an error found in its own sending does.
    func closeWith(_ code: String) { closeLocal(code, "", true) }
}

// Keeps a copy of a payload in a reusable buffer, which grows at least to double its size.
func gesNetworkKeep(_ buffer: inout [UInt8], _ payload: UnsafeRawBufferPointer) {
    if buffer.count < payload.count { buffer = [UInt8](repeating: 0, count: max(payload.count, 16, buffer.count * 2)) }
    if payload.count > 0 { buffer.withUnsafeMutableBytes { $0.copyMemory(from: payload) } }
}

// Passes the first bytes of a buffer as a borrowed payload.
func gesNetworkWith<Result>(_ buffer: [UInt8], _ length: Int, _ body: (UnsafeRawBufferPointer) throws -> Result) rethrows -> Result {
    try buffer.withUnsafeBytes { try body(UnsafeRawBufferPointer(rebasing: $0[0..<length])) }
}
