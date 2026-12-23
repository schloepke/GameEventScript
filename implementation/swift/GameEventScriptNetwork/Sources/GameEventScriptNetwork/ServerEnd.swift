// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime

/// The server end of a session: it accepts clients from an acceptor, owns one server connection per client and drives
/// all of them from `poll(_:)`.
///
/// Clients have stable end-local ids. Publishes and ticks reach every client. One caller at a time; not thread-affine.
public final class GesNetworkServerEnd {
    private final class Client {
        let id: Int
        let connection: GesNetworkConnection
        // The client's transport; none while it is suspended, and none once a resumption moved it to the previous client.
        var link: (any GesNetworkLink)?
        // The address of the transport, also after the client lost it.
        var remoteAddress: GesNetworkAddress?
        var left = false
        // Resuming (specs/Network.md#resuming): the end reported the client suspended, at the time and in the order; the
        // host resumed it and the next connected event reports it resumed; its transport moved to a previous client, and it
        // leaves silently; it is in its connecting event, whose hello presented the previous client's key; it ended outside
        // its own turn and reports its disconnect later in the poll.
        var reported = false
        var suspendedAt: Int64 = 0
        var suspension: Int64 = 0
        var resuming = false
        var merged = false
        var connecting = false
        var previous = -1
        var ended = false
        // The end took the client's connected event: a subscription that starts from now on replays at once.
        var joined = false
        // The handler closed the connection while it handled the late ClientConnected event.
        var skipping = false

        init(id: Int, link: any GesNetworkLink) {
            self.id = id
            self.link = link
            remoteAddress = link.remoteAddress
            connection = link.connection
        }
    }

    /// The bound network the end's connections use.
    public let network: GesBoundNetwork
    /// The acceptor of the clients' transports; the end closes it when released.
    public let acceptor: any GesNetworkAcceptor
    /// The clock the end reads the time from.
    public let clock: any GesClock

    private let subscribeAll: Bool
    private let maxSuspended: Int
    // The order of suspensions, which picks the oldest suspended client beyond the bound.
    private var suspensions: Int64 = 0
    // The draws of the test resume keys of all connections.
    private let keys = GesNetworkResumeKeys()
    // Answers the checks of sends and publishes without a client.
    private let checker: GesNetworkConnection
    private var clients: [Client] = []
    private var byId: [Int: Client] = [:]
    private var nextId = 0
    private var released = false
    private(set) var polling = false
    // Whether a send, publish, tick or close outside a poll left packets that only the next poll transmits.
    private var transmitDue = false
    private var tickOpen = false
    // The last published state of each topic: a latest one's for a client connected during a tick and include, a reliable
    // one's for each client whose subscription starts (specs/Network.md#ends). One copy per topic, reused.
    private var kept: [[UInt8]]
    private var keptLengths: [Int]
    private var hasKept: [Bool]
    // The members of the open tick, which a client connected during it receives.
    private var members: [Bool]
    // Set by a synchronous pair, which runs both ends after every send.
    var pair: GesNetworkPair.Core?
    // Clients whose connected or resumed event a synchronous pair's handshake took and the next poll reports.
    private var reportConnected: [(id: Int, kind: GesNetworkEndEventKind)] = []

    /// Creates a server end. Accepts nothing until the first `poll(_:)`.
    /// - Parameters:
    ///   - network: The bound network both sides share.
    ///   - acceptor: Accepts the transports of clients; the end closes it when released.
    ///   - clock: The clock the end reads on every poll.
    ///   - subscribeAll: Whether every connected client is subscribed to every topic the server publishes.
    ///   - maxSuspended: How many suspended clients the end keeps for their resume window (specs/Network.md#resuming);
    ///     beyond it the client suspended longest ends with `network.notResumed`. The default is 256.
    /// - Throws: `GesApiError.invalidArgument` when `maxSuspended` is negative or the network cannot form a server
    ///   connection.
    public init(network: GesBoundNetwork, acceptor: any GesNetworkAcceptor, clock: any GesClock, subscribeAll: Bool = true, maxSuspended: Int = 256) throws {
        if maxSuspended < 0 { throw GesApiError.invalidArgument("The suspended clients are at least 0.") }
        self.maxSuspended = maxSuspended
        self.network = network
        self.acceptor = acceptor
        self.clock = clock
        self.subscribeAll = subscribeAll
        checker = try GesNetworkConnection.makeServer(network: network, now: 0, options: .inProcess())
        let routes = checker.routeCount
        kept = [[UInt8]](repeating: [], count: routes)
        keptLengths = [Int](repeating: 0, count: routes)
        hasKept = [Bool](repeating: false, count: routes)
        members = [Bool](repeating: false, count: routes)
    }

    /// The number of clients the end holds, connecting, connected or suspended.
    public var clientCount: Int { clients.count }

    /// The earliest deadline of all clients, now while a send, publish, tick or close outside a poll left packets for
    /// the next poll, or the next end of a lease (``addLeases(_:)``); `Int64.max` without clients and leases. An acceptor has no deadline: a server end that waits for clients
    /// polls at its own pace.
    public var nextDeadline: Int64 {
        if transmitDue && !clients.isEmpty { return clock.elapsedMicroseconds }
        var deadline = Int64.max
        for client in clients where !client.merged {
            deadline = min(deadline, client.connection.nextDeadline)
            // A suspended client ends when its resume window passes.
            if Self.waitsSuspended(client) { deadline = min(deadline, client.suspendedAt + client.connection.resumeWindow) }
        }
        for feed in leaseFeeds { deadline = min(deadline, feed.leases.nextDeadline) }
        return deadline
    }

    /// The connection of a client.
    /// - Parameter client: The end-local client id.
    /// - Returns: The server connection of the client.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id.
    public func connection(client: Int) throws -> GesNetworkConnection { try find(client).connection }

    /// The address of a client's transport (specs/Network.md#client-addresses), from its `GesNetworkEndEventKind.connecting`
    /// event until the handler of its `GesNetworkEndEventKind.clientDisconnected` event returns: after a resumption that of
    /// the new transport, and while the client is suspended the last one. GES only hands it to the application and writes it
    /// nowhere.
    /// - Parameter client: The end-local client id.
    /// - Returns: The address with its port, or nil when the transport has none, such as in process.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id.
    public func remoteAddress(client: Int) throws -> GesNetworkAddress? { try find(client).remoteAddress }

    /// Publishes a state on a topic the server publishes to every subscribed client. In an open tick a latest state is
    /// a member of it. The end keeps the state as the topic's last one; for a reliable topic each client whose
    /// subscription starts later receives it (`subscribe(client:route:)`), until `unpublish(route:)`.
    /// - Parameters:
    ///   - route: The route index of a `publishes` route of the server.
    ///   - payload: The full record of the topic's schema; the bytes are copied.
    /// - Returns: `queued`; `messageTooLarge` when the payload exceeds the limit of some client, and then no client
    ///   receives it; `queueFull` when the queue of some client is full and the others received it; or the status of an invalid route or payload. Clients that are not connected or not subscribed are skipped.
    public func publish(route: Int, payload: UnsafeRawBufferPointer) -> GesNetworkSendStatus {
        var status = checker.check(route, payload.count, publish: true)
        if status != .queued { return status }
        gesNetworkKeep(&kept[route], payload)
        keptLengths[route] = payload.count
        hasKept[route] = true
        if tickOpen && checker.isLatest(route) { members[route] = true }
        var state: GesNetworkTopicState?
        for client in clients where !client.merged {
            // An acceptor may bind its connections to a network of its own.
            if client.connection.network !== network {
                status = Self.merge(status, client.connection.publish(route: route, payload: payload))
            } else {
                status = Self.merge(status, client.connection.publish(route, payload, &state))
            }
        }
        if let state { states.release(state) }
        return after(status)
    }

    /// The listener an owner host registers with `withStoreListener` for each store the server owns: it pushes each
    /// commit's or report's changes to all clients in one round, as each client's ``GesNetworkConnection/storeListener``
    /// would push what that client's store subscriptions cover, but resolving, checking, encoding and hashing each changed
    /// entry once for the clients whose resolve calls see the same inputs (specs/Network.md#push-work).
    public var storeListener: any GesStoreListener {
        if let listener = storeListenerStorage { return listener }
        let listener = ClientsListener(self)
        storeListenerStorage = listener
        return listener
    }

    private var storeListenerStorage: ClientsListener?

    // The owner entry tables and push rounds all clients' connections share.
    private let share = GesNetworkOwnerShare()

    // The published states all clients' connections share, which are encoded once per state and base.
    private(set) var states = GesNetworkStateShare(keeps: true)

    // Off, each connection encodes for itself, as the tests compare; set before the first client.
    var sharesStates: Bool {
        get { states.keeps }
        set { states = GesNetworkStateShare(keeps: newValue) }
    }

    // Hands store changes to the connections of all clients at once; one a push closes leaves the end at the next poll.
    private final class ClientsListener: GesStoreListener {
        private unowned let end: GesNetworkServerEnd

        init(_ end: GesNetworkServerEnd) { self.end = end }

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
            // One shared push round for all clients (specs/Network.md#push-work).
            GesNetworkConnection.pushRound(end.clients.compactMap { $0.merged ? nil : $0.connection }, typeName, created, changed, removed)
            end.transmitDue = true
            if !removed.isEmpty { for feed in end.leaseFeeds { feed.rootChanged(typeName, removed) } }
        }
    }

    // The leases the end enforces on every client.
    private var leaseFeeds: [GesNetworkLeaseFeed] = []

    /// Enforces leases on every client (specs/Network.md#leases).
    ///
    /// The end serves the lease type's store, when the network lists it, in place of a call of
    /// `GesNetworkConnection.own(_:resolver:party:host:)`, opens one session per client when it connects, keeps it while the client is
    /// suspended and resumed, closes it when the client leaves, releases its leases when its party values change, decides the
    /// clients' requests for leases, pushes every lease that begins or ends, refuses a change request against another session's
    /// lease with `GesTransactionReason.leased`, and calls `GesLeases.advance()` in each poll. ``storeListener`` passes the removed
    /// entries of the leased type on. Clients connected already get a session at once.
    /// - Parameter leases: The leases, with the clock of the end; they serve until the end is released, which closes the sessions.
    /// - Throws: `GesApiError.invalidArgument` when the server owns no store of the leased type, the end has leases of the type or a
    ///   client's connection has another source for its store already, or the network declares the type differently, and nothing
    ///   changes; `GesApiError.invalidOperation` when the end is released.
    public func addLeases(_ leases: GesLeases) throws {
        if released { throw GesApiError.invalidOperation("The end is released.") }
        if leaseFeeds.contains(where: { $0.leases.type.name == leases.type.name }) {
            throw GesApiError.invalidArgument("The leases of '@\(leases.type.name)' are in use already.")
        }
        try checker.requireLeases(leases)
        for client in clients where !client.merged { try client.connection.requireLeases(leases) }
        let added = GesNetworkLeaseFeed(leases, storeListener, share)
        leaseFeeds.append(added)
        for client in clients where !client.merged { client.connection.addLeases(added, 0) }
        _ = after(.queued)
    }

    /// The session of a client in the leases of a type, for `GesLeases.mayChange(_:session:)`, `GesLeases.check(_:session:)` and the
    /// like.
    /// - Parameters:
    ///   - client: The end-local client id.
    ///   - type: The lease type.
    /// - Returns: The number of the session; 0 before the client is connected, once it closed and without leases of the type.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id.
    public func leaseSession(client: Int, type: GesHandleType) throws -> Int64 { try find(client).connection.leaseSession(type) }

    /// Publishes a state on a topic the server publishes to every subscribed client, as `publish(route:payload:)` with
    /// borrowed bytes.
    /// - Parameters:
    ///   - route: The route index of a `publishes` route of the server.
    ///   - payload: The full record of the topic's schema; the bytes are copied.
    /// - Returns: The send status.
    public func publish(route: Int, payload: [UInt8]) -> GesNetworkSendStatus {
        payload.withUnsafeBytes { publish(route: route, payload: $0) }
    }

    /// Sends a payload on a route the server sends to every connected client.
    /// - Parameters:
    ///   - route: The route index of a `sends` route of the server.
    ///   - payload: The encoded root value; the bytes are copied.
    /// - Returns: As `publish(route:payload:)`.
    public func send(route: Int, payload: UnsafeRawBufferPointer) -> GesNetworkSendStatus {
        var status = checker.check(route, payload.count, publish: false)
        if status != .queued { return status }
        // A transfer limit differs per client; a transfer some client rejects goes to none of them.
        if checker.isBulk(route) && clients.contains(where: { !$0.merged && $0.connection.rejectsTransfer(route, payload.count) }) { return .messageTooLarge }
        for client in clients where !client.merged { status = Self.merge(status, client.connection.send(route: route, payload: payload)) }
        return after(status)
    }

    // The status of a send to every client: messageTooLarge when the payload exceeds the limit of some client, else
    // queueFull when the queue of some client is full; clients that are not connected or not subscribed are skipped.
    private static func merge(_ status: GesNetworkSendStatus, _ client: GesNetworkSendStatus) -> GesNetworkSendStatus {
        switch client {
        case .messageTooLarge: return client
        case .queueFull where status == .queued: return client
        default: return status
        }
    }

    /// Sends a payload on a route the server sends to every connected client, as `send(route:payload:)` with borrowed
    /// bytes.
    /// - Parameters:
    ///   - route: The route index of a `sends` route of the server.
    ///   - payload: The encoded root value; the bytes are copied.
    /// - Returns: The send status.
    public func send(route: Int, payload: [UInt8]) -> GesNetworkSendStatus {
        payload.withUnsafeBytes { send(route: route, payload: $0) }
    }

    /// Sends a payload on a route the server sends to one client.
    /// - Parameters:
    ///   - route: The route index of a `sends` route of the server.
    ///   - payload: The encoded root value; the bytes are copied.
    ///   - client: The end-local client id.
    /// - Returns: The send status of the client's connection.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id.
    public func send(route: Int, payload: UnsafeRawBufferPointer, client: Int) throws -> GesNetworkSendStatus {
        after(try find(client).connection.send(route: route, payload: payload))
    }

    /// Sends a payload on a route the server sends to one client, as `send(route:payload:client:)` with borrowed bytes.
    /// - Parameters:
    ///   - route: The route index of a `sends` route of the server.
    ///   - payload: The encoded root value; the bytes are copied.
    ///   - client: The end-local client id.
    /// - Returns: The send status of the client's connection.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id.
    public func send(route: Int, payload: [UInt8], client: Int) throws -> GesNetworkSendStatus {
        try payload.withUnsafeBytes { try send(route: route, payload: $0, client: client) }
    }

    /// Opens a tick on every client, as `GesNetworkConnection.beginTick()`; a client connected during it joins it.
    /// - Throws: `GesApiError.invalidOperation` when a tick is open already.
    public func beginTick() throws {
        if tickOpen { throw GesApiError.invalidOperation("A tick is open already.") }
        tickOpen = true
        for client in clients where !client.merged && client.connection.state == .connected { try client.connection.beginTick() }
    }

    /// Makes a latest topic a member of the open tick with its last published state: a client that has received the
    /// state names it, a subscribed client that has not receives it.
    /// - Parameter route: The route index of a latest topic the server publishes.
    /// - Throws: `GesApiError.invalidOperation` when no tick is open or the topic has no published state;
    ///   `GesApiError.invalidArgument` when the route is no latest topic the server publishes.
    public func include(route: Int) throws {
        if !tickOpen { throw GesApiError.invalidOperation("No tick is open.") }
        if !checker.isLocalLatestTopic(route) { throw GesApiError.invalidArgument("The route is no latest topic this side publishes.") }
        if !hasKept[route] { throw GesApiError.invalidOperation("The topic has no published state.") }
        members[route] = true
        for client in clients where !client.merged && client.connection.tickOpen { try includeKept(client.connection, route) }
    }

    /// Closes the open tick on every client.
    /// - Returns: `queued`.
    /// - Throws: `GesApiError.invalidOperation` when no tick is open.
    @discardableResult
    public func endTick() throws -> GesNetworkSendStatus {
        if !tickOpen { throw GesApiError.invalidOperation("No tick is open.") }
        tickOpen = false
        for index in members.indices { members[index] = false }
        for client in clients where !client.merged && client.connection.tickOpen { try client.connection.endTick() }
        return after(.queued)
    }

    /// Subscribes a client to a topic the server publishes.
    ///
    /// When the subscription of a connected client starts, a reliable topic's last published state is published to it
    /// at once, after the reliable messages queued to it before; a client subscribed before it connects receives it
    /// when it connects. A latest topic sends nothing. Does nothing when the client is subscribed.
    /// - Parameters:
    ///   - client: The end-local client id.
    ///   - route: The route index of a topic the server publishes.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id or the route is no topic the server publishes.
    public func subscribe(client: Int, route: Int) throws {
        let found = try find(client)
        let connection = found.connection
        let subscribed = connection.isSubscribed(route)
        try connection.subscribe(route: route)
        if !subscribed && found.joined { replay(connection, route) }
        _ = after(.queued)
    }

    /// Sets all party values of a client, as `GesNetworkConnection.setParty(_:)`: the visibility rules and resolvers of the
    /// stores the server owns read them, and a change re-tests every owned store and pushes what it shows or hides to that
    /// client before any message sent after the call. GES authenticates no party: the embedding sets the values after its login and must clear them at logout itself,
    /// for example with `setParty(.nothing, client:)` (specs/Network.md#party-values).
    /// - Parameters:
    ///   - values: A Map or Record keyed by party values of the network, or Nothing to clear all.
    ///   - client: The end-local client id.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id or the values do not fit the network's party values;
    ///   `GesApiError.invalidOperation` when the call comes from inside a resolver the client's connection runs.
    public func setParty(_ values: GesValue, client: Int) throws {
        try find(client).connection.setParty(values)
        _ = after(.queued)
    }

    /// Forgets the last published state of a reliable topic, so that a subscription that starts later receives nothing
    /// until the next `publish(route:payload:)`. Sends nothing: clients that received the state keep it. Does nothing
    /// when the topic has no published state.
    /// - Parameter route: The route index of a reliable topic the server publishes.
    /// - Throws: `GesApiError.invalidArgument` when the route is no reliable topic the server publishes.
    public func unpublish(route: Int) throws {
        if checker.check(route, 0, publish: true) == .invalidRoute || checker.isLatest(route) {
            throw GesApiError.invalidArgument("The route is no reliable topic this side publishes.")
        }
        hasKept[route] = false
        kept[route] = []
        keptLengths[route] = 0
    }

    /// Unsubscribes a client from a topic the server publishes, as `GesNetworkConnection.unsubscribe(route:)`.
    /// - Parameters:
    ///   - client: The end-local client id.
    ///   - route: The route index of a topic the server publishes.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id or the route is no topic the server publishes.
    public func unsubscribe(client: Int, route: Int) throws { try find(client).connection.unsubscribe(route: route) }

    /// Refuses a client during its `GesNetworkEndEventKind.connecting` event.
    /// - Parameters:
    ///   - client: The end-local client id.
    ///   - detail: The detail sent to the client.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id; `GesApiError.invalidOperation` when the client
    ///   is not connecting.
    public func refuse(client: Int, detail: String) throws {
        try find(client).connection.refuse(detail)
        _ = after(.queued)
    }

    /// Resumes the session of a suspended or connected client during the `GesNetworkEndEventKind.connecting` event of a
    /// client whose hello presented that session's resume key (specs/Network.md#resuming). Call it after checking the token
    /// as for any client. The connecting client leaves the end silently and its transport carries the previous client's
    /// session: the end reports `GesNetworkEndEventKind.clientResumed` for the previous client once the client's first data
    /// packet arrives, and both sides send again what the other lacks. A transport of a still connected previous client ends
    /// without a close packet. When the hello's received counts lie outside what the session holds, the connecting client
    /// closes with `network.malformed` and the previous client with `network.notResumed`.
    /// - Parameters:
    ///   - client: The end-local id of the connecting client.
    ///   - previous: The client the event's `GesNetworkEndEvent.previous` names.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id or `previous` is not the event's previous client;
    ///   `GesApiError.invalidOperation` when the client is not connecting.
    public func resume(client: Int, previous: Int) throws {
        let found = try find(client)
        if !found.connecting || found.connection.state != .awaitAccept { throw GesApiError.invalidOperation("The client is not connecting.") }
        if previous < 0 || previous != found.previous { throw GesApiError.invalidArgument("The client's hello presented no resume key of that client.") }
        let resumed = try find(previous)
        found.previous = -1
        let shell = found.connection
        if !resumed.connection.acceptsCounts(shell.presentedReliable, shell.presentedTransfer) {
            shell.closeWith(GesNetworkCodes.malformed)
            Self.endPrevious(resumed)
            return
        }
        // The old transport ends first, so that its end reaches the session before it moves to the new one.
        if let old = resumed.link {
            resumed.link = nil
            old.close()
        }
        resumed.connection.adopt(shell, max(clock.elapsedMicroseconds, shell.now))
        resumed.link = found.link
        resumed.remoteAddress = found.remoteAddress
        resumed.resuming = true
        found.link = nil
        found.merged = true
        byId[found.id] = nil
        _ = after(.queued)
    }

    /// Closes the connection of a client; it leaves the end with its disconnect event. Does nothing once closed.
    /// - Parameters:
    ///   - client: The end-local client id.
    ///   - detail: The detail sent to the client.
    /// - Throws: `GesApiError.invalidArgument` when no client has the id.
    public func close(client: Int, detail: String) throws {
        try find(client).connection.close(detail)
        _ = after(.queued)
    }

    /// Closes the connections of all clients. This only queues the close packets, which the next poll sends: poll once
    /// more before releasing the end.
    /// - Parameter detail: The detail sent to the clients.
    public func close(_ detail: String) {
        close(detail, reconnect: false)
    }

    /// Closes the connections of all clients; with `reconnect` it closes them with `network.restarting` instead of
    /// `network.closed`, so that client ends with a reconnect policy connect again (specs/Network.md#reconnecting), for
    /// example to a restarted server. The next poll sends the close packets, as with `close(_:)`.
    /// - Parameters:
    ///   - detail: The detail sent to the clients.
    ///   - reconnect: Whether the clients should connect again.
    public func close(_ detail: String, reconnect: Bool) {
        for client in clients where !client.merged { try? client.connection.close(detail, reconnect: reconnect) }
        _ = after(.queued)
    }

    /// Accepts every waiting client, passes received packets to every connection, hands every event to the handler and
    /// transmits every due packet. A connecting client is accepted after its event unless the handler accepted or
    /// refused it, also when the handler throws; after the handler closes or refuses a client, that client's remaining
    /// events up to its disconnect are skipped, and a closed client leaves the end after its event. Never blocks and
    /// never calls the handler outside this call.
    /// - Parameter handler: The handler of the events. It may send, publish, close, refuse and open or close ticks on
    ///   the end; an event's payload is valid only until it returns.
    /// - Throws: `GesApiError.invalidOperation` when the end is released or the handler polls the end again; an error
    ///   of the acceptor, a link or the handler.
    public func poll(_ handler: (GesNetworkEndEvent) throws -> Void) throws {
        try poll(handler, report: true)
    }

    /// Polls the end as `poll(_:)` does and hands the handler each message decoded, for code that serves any network without
    /// generated types (specs/Network.md#decoded-messages). The events and their order are the same. A message whose bytes
    /// do not decode as its route's root closes that client with the detail `undecodable Root` (`undecodable :Root` for a
    /// schema) and never reaches the handler. Decoding allocates for every message.
    /// - Parameter handler: The handler of the events. Its value is the decoded root of a `message` event, which may be kept:
    ///   a Message for a message or message set, whose set with parameters is its envelope, and a Record for a schema; it is
    ///   `nothing` for every other event. An event's payload is valid only until the handler returns.
    /// - Throws: As `poll(_:)`; never for the bytes of a message.
    public func pollValues(_ handler: (GesNetworkEndEvent, GesValue) throws -> Void) throws {
        try poll(
            { event in
                guard event.kind == .message else { return try handler(event, .nothing) }
                guard let decoded = try? GesSchemaValues.decode(network.roots[event.route], [UInt8](event.payload)) else {
                    // As the generated typed ends close it; the route spells a schema with a colon.
                    let root = network.network.routes[event.route].root
                    return try close(client: event.client, detail: (root.kind == .schema ? "undecodable :" : "undecodable ") + root.name)
                }
                try handler(event, decoded.value)
            },
            report: true
        )
    }

    func poll(_ handler: (GesNetworkEndEvent) throws -> Void, report: Bool) throws {
        if released { throw GesApiError.invalidOperation("The end is released.") }
        if polling { throw GesApiError.invalidOperation("The end is polled already.") }
        polling = true
        transmitDue = true
        do {
            defer { polling = false }
            for feed in leaseFeeds { feed.leases.advance() }
            let now = clock.elapsedMicroseconds
            while let link = try acceptor.accept(now: now) {
                let client = Client(id: nextId, link: link)
                client.connection.keySource = keys
                client.connection.ownerShare = share
                if client.connection.network === network { client.connection.shareStates(states) }
                for feed in leaseFeeds { client.connection.addLeases(feed, 0) }
                nextId += 1
                clients.append(client)
                byId[client.id] = client
                states.fit(clients: clients.count, left: false)
            }
            // A suspended client whose resume window passed ends; its disconnect is reported below.
            for client in clients where Self.waitsSuspended(client) && now - client.suspendedAt >= client.connection.resumeWindow {
                client.connection.expire(GesNetworkCodes.notResumed)
            }
            var received = false
            if report {
                let waiting = reportConnected
                reportConnected.removeAll()
                for (id, kind) in waiting {
                    guard let client = byId[id] else { continue }
                    let open = client.connection.state != .closed
                    try handler(GesNetworkEndEvent(kind, client: id, security: client.connection.security, remoteAddress: client.remoteAddress))
                    client.skipping = open && client.connection.state == .closed
                }
            }
            // Clients that join during the poll wait for the next one; a client that leaves is removed after its events.
            let count = clients.count
            for index in 0..<count {
                let client = clients[index]
                if client.merged { continue }
                try client.link?.receive(now: max(now, client.connection.now))
                try drain(client, handler, report, now, &received)
            }
            // Clients that a later client's hello or the bound on suspended clients ended report their disconnect too.
            for index in 0..<count where clients[index].ended {
                let client = clients[index]
                client.ended = false
                try drain(client, handler, report, now, &received)
            }
            var left = false
            for index in clients.indices.reversed() where clients[index].left || clients[index].merged {
                let client = clients.remove(at: index)
                left = true
                if client.merged { continue }
                byId[client.id] = nil
                try client.link?.transmit()
                client.link?.close()
            }
            if left { states.fit(clients: clients.count, left: true) }
            if received { try handler(GesNetworkEndEvent(.received, client: -1, security: .none)) }
            for client in clients { try client.link?.transmit() }
            transmitDue = false
        }
        pair?.exchange()
    }

    // Hands a client's events to the handler. After the handler closed or refused the connection, its remaining events up to
    // the disconnect are skipped, also after the ClientConnected event that a synchronous pair reports late. A client whose
    // transport ended with a resume key is suspended: the end releases its transport and reports it once.
    private func drain(_ client: Client, _ handler: (GesNetworkEndEvent) throws -> Void, _ report: Bool, _ now: Int64, _ received: inout Bool) throws {
        let connection = client.connection
        var skipping = client.skipping
        client.skipping = false
        while true {
            while true {
                let next = connection.nextEvent()
                if next.kind == .none { break }
                if skipping && next.kind != .closed { continue }
                var kind = GesNetworkEndEvent.kind(next.kind, client: false)
                if kind == .clientConnected {
                    if client.resuming {
                        kind = .clientResumed
                        client.resuming = false
                        client.reported = false
                        try joinTick(connection)
                    } else {
                        try join(client)
                    }
                } else if kind == .clientDisconnected {
                    client.left = true
                }
                if !report {
                    if kind == .clientConnected || kind == .clientResumed {
                        reportConnected.append((client.id, kind))
                    } else if kind == .connecting && connection.state == .awaitAccept {
                        // A client is accepted when no handler sees its request.
                        try connection.accept()
                    }
                    continue
                }
                if kind == .connecting {
                    let previous = findPrevious(client)
                    client.previous = previous
                    client.connecting = true
                    do {
                        try handler(GesNetworkEndEvent(kind, client: client.id, source: next, security: .none, previous: previous, remoteAddress: client.remoteAddress))
                    } catch {
                        try finishConnecting(client)
                        throw error
                    }
                    try finishConnecting(client)
                    if client.merged { return }
                    skipping = connection.state == .closed
                    continue
                }
                if kind == .message || kind == .tick { received = true }
                let open = connection.state != .closed
                let connected = kind == .clientConnected || kind == .clientResumed
                try handler(
                    GesNetworkEndEvent(kind, client: client.id, source: next, security: connected ? connection.security : .none, remoteAddress: connected ? client.remoteAddress : nil)
                )
                skipping = open && connection.state == .closed
            }
            guard report, connection.state == .suspended, connection.detached, let link = client.link else { return }
            link.close()
            client.link = nil
            if client.reported { continue }
            client.reported = true
            client.suspendedAt = now
            client.suspension = suspensions
            suspensions += 1
            let open = connection.state != .closed
            try handler(
                GesNetworkEndEvent(
                    .clientSuspended,
                    client: client.id,
                    security: .none,
                    code: connection.dropCode,
                    detail: connection.dropDetail,
                    byPeer: connection.dropByPeer,
                    attempt: 0,
                    delay: 0,
                    resumed: false
                )
            )
            skipping = open && connection.state == .closed
            limitSuspended()
        }
    }

    // After a connecting event: a client the handler neither accepted, refused nor resumed is accepted, also when the handler
    // throws; a hello that presented a key and was not resumed consumes it, and the previous client ends.
    private func finishConnecting(_ client: Client) throws {
        client.connecting = false
        if !client.merged && client.connection.state == .awaitAccept { try client.connection.accept() }
        if client.previous >= 0, let ended = byId[client.previous] { Self.endPrevious(ended) }
        client.previous = -1
    }

    // Whether a client is suspended without a transport and waits for its resumption or the end of its window.
    private static func waitsSuspended(_ client: Client) -> Bool {
        client.reported && client.connection.state == .suspended && client.connection.detached
    }

    // Beyond the bound, the client suspended longest ends with network.notResumed.
    private func limitSuspended() {
        while true {
            var oldest: Client?
            var waiting = 0
            for client in clients where !client.merged && Self.waitsSuspended(client) {
                waiting += 1
                if oldest == nil || client.suspension < oldest!.suspension { oldest = client }
            }
            guard waiting > maxSuspended, let oldest else { return }
            oldest.connection.expire(GesNetworkCodes.notResumed)
            oldest.ended = true
        }
    }

    // The suspended or connected client whose resume key the client's hello presented, at no lower security than the
    // session it resumes; -1 without one. Every candidate's key is compared, in constant time each.
    private func findPrevious(_ client: Client) -> Int {
        let connection = client.connection
        guard let key = connection.presentedKey else { return -1 }
        var found = -1
        for other in clients where other !== client && !other.merged && !other.left {
            let candidate = other.connection
            if candidate.resumeWindow == 0 || (candidate.state != .suspended && candidate.state != .connected) { continue }
            if candidate.matchesKey(key) && found < 0 && (candidate.security == .none || connection.encrypted) { found = other.id }
        }
        return found
    }

    // Ends the client whose key a hello presented that was not resumed, with network.notResumed: a suspended one without a
    // packet, a connected one with a close packet over its old transport.
    private static func endPrevious(_ client: Client) {
        let connection = client.connection
        if connection.state == .suspended {
            connection.expire(GesNetworkCodes.notResumed)
        } else if connection.state == .connected {
            connection.closeWith(GesNetworkCodes.notResumed)
        }
        client.ended = true
    }

    /// Releases every client's transport once the packets already handed to it have left, closes the acceptor and ends the
    /// clients' store subscriptions and lease sessions.
    /// Further polls throw. Does nothing when called again.
    public func release() {
        if released { return }
        released = true
        for feed in leaseFeeds { feed.stop() }
        for client in clients {
            client.connection.releaseOwner()
            client.link?.close()
        }
        clients.removeAll()
        byId.removeAll()
        acceptor.close()
    }

    // Prepares a client that just connected: its subscriptions, the last states of its reliable topics and the open tick
    // with the members so far.
    private func join(_ client: Client) throws {
        let connection = client.connection
        client.joined = true
        for route in 0..<checker.routeCount where checker.check(route, 0, publish: true) != .invalidRoute {
            if subscribeAll { try connection.subscribe(route: route) }
            if connection.isSubscribed(route) { replay(connection, route) }
        }
        try joinTick(connection)
    }

    // A client connected or resumed during an open tick joins it with the members so far.
    private func joinTick(_ connection: GesNetworkConnection) throws {
        if !tickOpen || connection.tickOpen { return }
        try connection.beginTick()
        for route in members.indices where members[route] { try includeKept(connection, route) }
    }

    /// A connection whose last state of the topic is the kept one names it; another one, which missed a later publish
    /// while it was not subscribed, receives the kept state.
    private func includeKept(_ connection: GesNetworkConnection, _ route: Int) throws {
        if connection.lastIs(route, kept[route], keptLengths[route]) {
            try connection.include(route: route)
        } else if connection.isSubscribed(route) {
            _ = gesNetworkWith(kept[route], keptLengths[route]) { connection.publish(route: route, payload: $0) }
        }
    }

    // Publishes a reliable topic's last state to a client whose subscription starts; a replay that does not fit the
    // client's send queue closes its connection, so that the client never misses the state silently.
    private func replay(_ connection: GesNetworkConnection, _ route: Int) {
        if !hasKept[route] || checker.isLatest(route) || !connection.live { return }
        let status = gesNetworkWith(kept[route], keptLengths[route]) { connection.publish(route: route, payload: $0) }
        if status == .queueFull { connection.closeWith(GesNetworkCodes.queueFull) }
    }

    private func find(_ client: Int) throws -> Client {
        guard let found = byId[client] else { throw GesApiError.invalidArgument("No client has the id.") }
        return found
    }

    // Lets a synchronous pair deliver what a send outside a poll produced; another link transmits it with the next
    // poll, which the next deadline brings forward.
    private func after(_ status: GesNetworkSendStatus) -> GesNetworkSendStatus {
        if polling { return status }
        if let pair { pair.exchange() } else { transmitDue = true }
        return status
    }
}
