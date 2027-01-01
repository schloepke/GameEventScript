// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

/// One side of a network connection: a synchronous state machine without threads, clocks or I/O.
///
/// The host feeds received bytes with `receive(_:now:)`, takes packets to send with `transmit(into:)`, advances the
/// time with `advance(_:)` and takes events with `nextEvent()`. Times are microseconds of one monotonic clock. A
/// connection is serial: one caller at a time; it may move between threads with a happens-before handoff.
public final class GesNetworkConnection {
    static let microsecondsPerSecond: Int64 = 1_000_000
    static let sendTimeWindow = 256
    static let maxPendingEvents = 65536

    // While a receiving connection of the pair or the simulator takes no bytes and this many packets wait for it, the
    // sending connection keeps its further packets, as with a socket whose peer stops reading; only the close packet of a
    // closed connection still leaves.
    static let heldPackets = 64

    /// The bound network both sides must share.
    public let network: GesBoundNetwork
    /// Whether this side is the client.
    public let isClient: Bool
    /// How the transport delimits packets.
    public let transport: GesNetworkTransport
    /// The largest packet this side sends or receives.
    public let maxPacketBytes: Int
    /// The state of the connection. A server connection whose client resumed an earlier session reports the state of that
    /// session, which its transport now carries (specs/Network.md#resuming).
    public var state: GesNetworkState { forward == nil ? ownState : resumeTarget?.ownState ?? .closed }
    // The plain values that every push round and idle transmit read check no exclusivity at run time: each access is a single
    // read or write. Collections and references keep the check, since a resolver may call back into the connection.
    @exclusivity(unchecked) var ownState: GesNetworkState
    /// The current time in microseconds.
    public internal(set) var now: Int64
    /// The smoothed round-trip time in microseconds; -1 before the first sample.
    public internal(set) var roundTripMicroseconds: Int64 = -1

    let maxPending: Int64
    let framesPerSecond: Int64
    let maxSendQueue: Int64
    let timeout: Int64
    let keepalive: Int64
    let ackDelay: Int64
    let maxBaseline: Int64
    var baselineLimit: Int64 = 0
    let maxTransfer: Int64
    let deflate: Bool
    var peerTransferLimit: Int64 = 0
    var peerDeflate = false

    let routeCount: Int
    // Routes and store channels: a store's channel follows the routes (specs/Network.md#store-frames).
    let channelCount: Int
    let classes: [GesNetworkClass]
    let localSends: [Bool]
    // Whether this is the server of a network with `trim text from client`, which trims the client's change requests, and the
    // payload of the last message a Text was trimmed in.
    let trimsChanges: Bool
    private var trimmed = UnsafeMutableRawBufferPointer(start: nil, count: 0)
    let maxBytes: [Int64]
    let topics: [GesNetworkTopic?]

    // Stores, see ConnectionStore.swift.
    let storeLinks: [GesNetworkStoreLink]
    let maxStoreBytes: Int64
    // Store subscriptions, see ConnectionSubscriptions.swift: the owner's limits, the accepted subscriptions of the other
    // side on every store and the bytes of their initial states, and the receiver's number of the last subscribe frame.
    let maxSubscriptions: Int
    let maxSubscribedBytes: Int64
    var subscriberCount = 0
    var subscribedBytes: Int64 = 0
    // The owner's subscriptions on every store that wait for own; they count against the subscription limit.
    var pendingSubscriberCount = 0
    var subscriptionNumber: UInt64 = 0
    // The reliable serial behind the last queued store frame: a latest message set now waits until it is written.
    var storeBarrier: Int64 = 0
    // The bytes of deferred owner requests and the encoded bytes all receiver caches hold.
    var storeDeferredBytes: Int64 = 0
    var storeBytes: Int64 = 0
    // The bytes of every unfinished index; together with the cache bytes they make the account the store limit bounds.
    var storeIndexBytes: Int64 = 0
    // The use clock of the receiver caches: each read or receipt of an entry takes the next stamp.
    var storeClock: Int64 = 0
    // The change route and answer sink, made on first use; it holds the connection unowned.
    var changeEndStorage: ChangeEnd?
    // The lease views, made with the first one.
    var leaseViewsStorage: GesNetworkLeaseViews?

    /// The host that registered `changeRoute` for the stores this side receives, or nil; held weakly, since the host holds
    /// the route. When the owner refuses a store subscription, or this side refuses its newest one because its cache cannot
    /// free enough bytes, the connection ends it in this host itself with `GameEventScriptHost.refuseSubscription(_:reason:)`,
    /// so that every instance gives it up and the host's observer hears it, static subscriptions included
    /// (specs/Network.md#store-subscriptions). The `GesNetworkEventKind.subscriptionRefused` event that follows only informs
    /// the embedding, which does not pass it on.
    public weak var receivingHost: GameEventScriptHost?
    let storeFrame = GesWireBuffer()
    let storeBody = GesWireBuffer()
    let storeEntry = GesWireBuffer()
    let storeBatch = GesHandleResolveBatch()
    var storeStates: [GesHandleState] = []
    // The party values the embedding set (specs/Network.md#party-values) as a Map from name to value, and that Map, which the
    // visibility rules read through one reusable scope, so that a test allocates nothing.
    var partyValues = GesNetworkConnection.noPartyValues
    var partyMap = GesNetworkConnection.noPartyValues.asMap!
    let ruleScope = GesSchemaValues.StateScope()
    // How deep resolvers of this connection's stores are running: a party change from inside one is a usage error.
    @exclusivity(unchecked) var resolverDepth = 0
    // Whether a party change re-tests what the other side holds: an entry held at the same content hash takes the version
    // the resolver now answered.
    var retesting = false
    // Per entry of storeStates, whether the resolver answered it unchanged, and the owner entry table's entry of a state.
    var storeUnchanged: [Bool] = []
    var storeOwned: [GesNetworkOwnedState?] = []
    // The owner work this connection shares with the other connections of its server end; a lone connection owns its own.
    var ownerShare: GesNetworkOwnerShare?
    // The leases this side enforces, each with the other side's session (specs/Network.md#leases).
    var leases: [GesNetworkLeaseSession] = []

    // The leases whose entry must show, with their positions in the answers they belong to, and whether it does.
    var sightPositions: [Int] = []
    var sightLeases: [GesHandle] = []
    var rootsShown: [Bool] = []
    // The hash of the party values, which groups the connections of a push round (specs/Network.md#push-work).
    @exclusivity(unchecked) var partyHash = GesNetworkConnection.noPartyValues.asMap!.hashValue
    var storeChanges: [GesEntryChange] = []
    var storeIdentities: [GesHandle] = []
    // The entries of the applied store that the last apply evicted, in identity order, for its update event.
    var storeEvicted: [GesStoreRemoval] = []
    @exclusivity(unchecked) var storeCount = 0
    // While a send queues its companion state, the changes of what the receiver holds, so that a send whose message and
    // frames do not fit the send queue can take them back (sendState).
    var stateUndo: [(link: GesNetworkStoreLink, holding: GesNetworkHeld, held: Bool, encoding: GesNetworkEncoding, answer: GesValue)] = []
    var sendingState = false

    var token: [UInt8]
    @exclusivity(unchecked) var helloSent = false

    // Reconnecting (specs/Network.md#reconnecting): whether the client end reconnects this connection, set once before the
    // first transmission; whether the suspended connection has no transport, so it sends nothing, times nothing out and
    // ignores the end of the transport until the end attaches the next one; and the drop that suspended it.
    var reconnects = false
    @exclusivity(unchecked) var detached = false
    var dropCode = ""
    var dropDetail = ""
    var dropByPeer = false

    // Resuming (specs/Network.md#resuming). A server's resume window in microseconds; 0 for none and on a client.
    let resumeWindow: Int64
    // Client: the key of the last welcome, presented by the next resume hello. Server: the valid key of the session, and the
    // key of a resuming welcome until the client's first data packet commits the resumption; both stay valid until then.
    var resumeKey: [UInt8]?
    var pendingKey: [UInt8]?
    var resumePending = false
    // Server: the resume field of the welcome: none, a new session or a resumed one, with its key and received counts.
    var welcomeResume: UInt8 = 0
    var welcomeKey: [UInt8] = []
    var welcomeReliable: Int64 = 0
    var welcomeTransfer: Int64 = 0
    // Client: whether the last hello presented a key; a welcome that resumes answers only such a hello.
    var helloResumes = false
    // The queue serials of the first reliable message and transfer of the session: the counts of the peer start there.
    var reliableBase: Int64 = 0
    var transferBase: Int64 = 0
    // Server: the connection the transport of this connection now carries after a resumption (this one then forwards every
    // call of its link), and the connection whose transport this one uses; nil for its own.
    var forward: GesNetworkConnection?
    weak var carrier: GesNetworkConnection?
    var keyDraws: UInt64 = 0
    // Client: whether a reconnect attempt presents the resume key; set by the client end from its policy.
    var resumeAttempts = false
    // Client: whether the last welcome resumed the session.
    var lastResumed = false
    // Server: the draws of the test resume keys, shared by the connections of a server end so that no two keys repeat.
    var keySource: GesNetworkResumeKeys?
    // Server: the key and counts a resume hello presented; nil without one.
    var presentedKey: [UInt8]?
    var presentedReliable: Int64 = 0
    var presentedTransfer: Int64 = 0
    // Receiver: the change requests sent and not yet answered, by the store index of their first operation, in send order.
    // A new session after a reconnect answers them #unreachable.
    var openChanges: [(store: Int, transaction: Int64)] = []
    @exclusivity(unchecked) var welcomePending = false
    var peerPacketLimit = GesNetworkWire.minimumPacketBytes

    @exclusivity(unchecked) var closePending = false
    var closeCode = ""
    var closeDetail: [UInt8] = []
    var closeCause = ""

    var lastReceive: Int64
    var lastSend: Int64

    let sendReliable = GesNetworkSendQueue()
    let sendBulk = GesNetworkSendQueue(preassigned: true)
    let sendLatest: [GesNetworkLatestSlot?]
    var nextReliableId: UInt16 = 0
    var nextBulkId: UInt16 = 0
    // Set once the bulk ids wrapped around, so every id may name a transfer of this side.
    var bulkIdsWrapped = false

    let receiveReliable = GesNetworkReassembly()
    let receiveBulk = GesNetworkReassembly()
    let receiveLatest: [GesNetworkReassembly?]

    var sentCount: Int64 = 0
    var sendTimes = [Int64](repeating: 0, count: GesNetworkConnection.sendTimeWindow)
    // Whether the sent packet asked for acknowledgement; only those give a round-trip sample.
    var sendAsks = [Bool](repeating: false, count: GesNetworkConnection.sendTimeWindow)
    var ackedIndex: Int64 = -1
    var receivedCount: Int64 = 0
    var ackDue = false
    var ackDeadline: Int64 = 0

    var frameUnits: Int64
    var packetFrames: Int64 = 0
    var budget: Int64
    var budgetUnits: Int64 = 0

    var events: [EventEntry] = []
    var eventHead = 0
    // The event bytes. A grown arena is retired, not freed, while the payload of the last returned event may point
    // into it; nextEvent() frees it.
    private var arena: UnsafeMutableRawPointer?
    private var arenaCapacity = 0
    var arenaLength = 0
    private var retiredArena: UnsafeMutableRawPointer?
    var pending: Int64 = 0
    var pendingBulk: Int64 = 0

    // The bytes of an incomplete stream packet: at most a prefix and a packet.
    var stream: UnsafeMutableRawBufferPointer?
    var streamLength = 0

    // Datagram delivery, see ConnectionDatagram.swift.
    let datagram: Bool

    // Receiving: the newest sequence, a bit for each of the 32 before it, and the asking packets since the last send.
    var receivedAny = false
    var newestSequence: UInt16 = 0
    var sequenceBits: UInt32 = 0
    var asksSinceSend = 0
    let orderedReliable: GesNetworkOrderedReceive?
    let orderedBulk: GesNetworkOrderedReceive?
    let partialLatest: [GesNetworkPartial?]

    // Owed confirmation frames per route.
    var owed: [Bool]
    var owedNumbers: [UInt16]

    // Sent packets: time, whether it asked, whether it is outstanding, and its fragments in the fragment ring.
    var recordTimes: [Int64]
    var recordAsks: [Bool]
    var recordOutstanding: [Bool]
    var recordFragments: [Int64]
    var recordFragmentCounts: [Int]
    var fragmentLanes: [Int]
    var fragmentKeys: [Int64]
    var fragmentOffsets: [Int]
    var fragmentLengths: [Int]
    var fragmentTail: Int64 = 0
    var fragmentRoom = 0
    var outstanding = 0
    var oldestOutstanding: Int64 = 0

    var largestAcked: Int64 = -1
    var variation: Int64 = GesNetworkConnection.initialVariation
    var latestSample: Int64 = GesNetworkConnection.initialRoundTrip
    var lossTime: Int64 = .max
    var probeCount = 0
    var probeDue = false
    var lastAskSend: Int64 = 0

    // The client's hello repetition and the cookie of the latest retry.
    var helloWritten = false
    var helloNext: Int64 = 0
    var helloInterval: Int64 = GesNetworkConnection.helloRepeatInterval
    var cookie: [UInt8] = []

    // Encryption, see ConnectionSecurity.swift.
    let minimumSecurity: GesNetworkSecurity
    let key: GesNetworkKey?
    let pinned: Bool
    let testKeys: Bool
    let testKeySeed: UInt64
    var ephemeralCount: UInt64 = 0
    // The server's public key: the pinned one or the one a retry gave the client.
    var serverKey: [UInt8]?
    var keys: Keys?
    // The session is encrypted: the client read a sealed welcome, the server opened a sealed hello.
    var encrypted = false
    // This side sends sealed packets: from the server's welcome or the client's reading of it on.
    var sealing = false
    @exclusivity(unchecked) var retryPending = false
    var retryAccepted = false
    // The hello the client holds is sealed; its next one needs a fresh ephemeral key.
    var helloSealed = false
    var ephemeralStale = true

    /// The security level the session reached: `GesNetworkSecurity.none` until it is connected; a server reports
    /// `GesNetworkSecurity.encrypted` for every encrypted session.
    public internal(set) var security: GesNetworkSecurity = .none

    /// Whether the connection derives its ephemeral keys from `GesNetworkOptions.insecureTestKeySeed`.
    public var usesInsecureTestKeys: Bool { testKeys }

    // Bulk transfers, see ConnectionTransfer.swift: the codecs and hash, created when first needed.
    var deflater: GesNetworkDeflater?
    var inflater: GesNetworkInflater?
    let hash = UnsafeMutableRawBufferPointer.allocate(byteCount: GesNetworkWire.hashBytes, alignment: 1)
    var sha256: GesSha256?

    // Cancel frames to send: the route, the id, the code and whether it is sent and unconfirmed or confirmed.
    let cancels = GesNetworkCancels()

    // The ids of local transfers the peer cancelled, so a repeated cancel is reported once.
    var peerCancelled = [UInt64](repeating: 0, count: 65536 / 64)

    // Stream sender progress: written bulk bytes, their count at each sent packet, and the written transfers not yet
    // confirmed completely.
    var bulkWritten: Int64 = 0
    var bulkMarks = [Int64](repeating: 0, count: GesNetworkConnection.sendTimeWindow)
    let written = GesNetworkWrittenTransfers()

    /// The id of the transfer the latest successful `send(route:payload:)` on a bulk route queued; -1 before the first.
    public internal(set) var lastTransferId = -1

    // The published states: those of the server end, which sets them before the connection publishes, else the connection's own.
    private var stateShare: GesNetworkStateShare?

    // Ticks, see ConnectionTick.swift. The last published state of each latest topic this side publishes; a closed
    // connection holds none.
    var lastStates: [GesNetworkTopicState?]
    var hasLast: [Bool]

    // The members of the open tick, or of the closed tick that waits, with the states of the published ones.
    var tickOpen = false
    var tickWaiting = false
    var stageKinds: [UInt8]
    var stageStates: [GesNetworkTopicState?]
    var stageCount = 0

    // The tick in transmission: its members, the states they name, the members whose state is not yet completely sent,
    // and whether its frame is due. After its frame is written it stays current for resends on a datagram transport
    // until the next tick starts.
    var tickSending = false
    var tickCurrent = false
    var tickFrameDue = false
    var tickNumber: UInt16 = 0
    var nextTick: UInt16 = 0
    var tickPending = 0
    var tickMembers: [Bool]
    var tickUnsent: [Bool]
    var tickNames: [UInt16]

    // Receiving: the held member state per route, the last reported state per latest topic, the held incomplete tick
    // and the last reported tick.
    var heldRecords: [[UInt8]]
    var heldLengths: [Int]
    var heldNumbers: [UInt16]
    var held: [Bool]
    var reportedNumbers: [UInt16]
    var reported: [Bool]
    var hasHeldTick = false
    var heldTick: UInt16 = 0
    var heldTickCount = 0
    var heldTickRoutes: [Int]
    var heldTickStates: [UInt16]
    var hasReportedTick = false
    var reportedTick: UInt16 = 0

    // An unset limit is the larger of its default and what the network needs, at most the largest limit.
    private static func derived(_ limit: Int64?, _ fallback: Int64, _ needed: Int64, _ maximum: Int64) -> Int64 { limit ?? min(max(fallback, needed), maximum) }

    private init(network: GesBoundNetwork, client: Bool, token: [UInt8], now: Int64, options: GesNetworkOptions) throws {
        try options.validate()
        if token.count > GesNetworkWire.maximumTokenBytes { throw GesApiError.invalidArgument("A token holds at most 512 bytes.") }
        self.network = network
        isClient = client
        transport = options.transport
        datagram = options.transport == .datagram
        maxPacketBytes = options.packetLimit
        framesPerSecond = Int64(options.maxFramesPerSecond)
        timeout = options.timeoutMicroseconds
        keepalive = options.keepaliveMicroseconds
        ackDelay = options.ackDelayMicroseconds
        budget = options.sendBudgetBytesPerSecond
        deflate = options.deflateTransfers
        if client {
            guard let security = options.clientSecurity else { throw GesApiError.invalidArgument("A client needs a security.") }
            minimumSecurity = security.level
            pinned = security.level == .verified
            serverKey = pinned ? security.serverPublicKey : nil
            key = nil
        } else {
            guard let security = options.serverSecurity else { throw GesApiError.invalidArgument("A server needs a security.") }
            key = security.serverKey
            minimumSecurity = key == nil ? .none : .encrypted
            pinned = false
        }
        resumeWindow = client ? 0 : options.resumeWindowMicroseconds
        testKeys = options.insecureTestKeySeed != nil
        testKeySeed = options.insecureTestKeySeed ?? 0

        let routes = network.network.routes
        routeCount = routes.count
        // Both sides send and receive store frames.
        let storeFrames = GesNetworkStoreLink.frameLimit(of: network)
        // Unset limits grow to the largest message of the network they bound.
        var received = storeFrames
        var sent = storeFrames
        var baseline: Int64 = 0
        var transfer: Int64 = 0
        for (index, route) in routes.enumerated() {
            let bytes = Int64(network.roots[index].maxByteCount)
            let publishes = route.verb == .publishes
            let local = (route.side == .client) == client
            if publishes { baseline = max(baseline, bytes) }
            if route.deliveryClass == .bulk {
                transfer = max(transfer, bytes)
            } else if !local {
                received = max(received, publishes ? bytes + 1 : bytes)
            } else {
                // A send that carries state queues its message after the store frames, so both must fit together.
                let reliable = route.deliveryClass == .reliable ? (publishes ? bytes + 1 : bytes) : 0
                sent = max(sent, network.carriesState(index) && !network.stores.isEmpty ? reliable + storeFrames : reliable)
            }
        }
        maxPending = Self.derived(options.maxPendingReceiveBytes, GesNetworkOptions.defaultPendingReceiveBytes, received, GesNetworkOptions.maximumBytes)
        maxSendQueue = Self.derived(options.maxSendQueueBytes, GesNetworkOptions.defaultSendQueueBytes, sent, GesNetworkOptions.maximumBytes)
        maxBaseline = Self.derived(options.maxBaselineBytes, GesNetworkOptions.defaultBaselineBytes, baseline, Int64(GesNetworkWire.maximumBaselineBytes))
        maxTransfer = Self.derived(options.maxTransferBytes, GesNetworkOptions.defaultTransferBytes, transfer, Int64(GesNetworkWire.maximumTransferBytes))
        var classes: [GesNetworkClass] = []
        var localSends: [Bool] = []
        var maxBytes: [Int64] = []
        var sendLatest: [GesNetworkLatestSlot?] = []
        var receiveLatest: [GesNetworkReassembly?] = []
        var partialLatest: [GesNetworkPartial?] = []
        var topics: [GesNetworkTopic?] = []
        var stateShare: GesNetworkStateShare?
        for (index, route) in routes.enumerated() {
            let local = (route.side == .client) == client
            classes.append(route.deliveryClass)
            localSends.append(local)
            let root = network.roots[index]
            if route.verb == .publishes {
                // A topic message adds its mode byte; a client's own topics are always subscribed.
                maxBytes.append(Int64(root.maxByteCount) + 1)
                if local && stateShare == nil { stateShare = GesNetworkStateShare(keeps: false) }
                topics.append(GesNetworkTopic(root, subscribed: client, share: local ? stateShare : nil))
            } else {
                maxBytes.append(Int64(root.maxByteCount))
                topics.append(nil)
            }
            let latest = route.deliveryClass == .latest
            sendLatest.append(latest && local ? GesNetworkLatestSlot(datagram: datagram, share: topics[index]?.share) : nil)
            receiveLatest.append(latest && !local && !datagram ? GesNetworkReassembly() : nil)
            if datagram { partialLatest.append(latest && !local ? GesNetworkPartial() : nil) }
        }
        // A store channel is reliable, and both sides send on it.
        var storeLinks: [GesNetworkStoreLink] = []
        for store in network.stores {
            classes.append(.reliable)
            localSends.append(false)
            maxBytes.append(storeFrames)
            topics.append(nil)
            storeLinks.append(GesNetworkStoreLink(store, views: network.views(store.type.name), owner: (store.side == .client) == client, frameLimit: storeFrames))
        }
        if network.hasLeaseStores {
            for link in storeLinks where link.owner && link.type.isLease { link.leaseRoot = storeLinks[network.views(link.type.root!.name)[0].index] }
        }
        channelCount = routeCount + network.stores.count
        self.storeLinks = storeLinks
        maxStoreBytes = options.maxStoreBytes
        maxSubscriptions = options.maxSubscriptions
        maxSubscribedBytes = options.maxSubscribedBytes
        self.classes = classes
        self.localSends = localSends
        trimsChanges = !client && network.network.trimsText
        self.maxBytes = maxBytes
        self.topics = topics
        self.stateShare = stateShare
        self.sendLatest = sendLatest
        self.receiveLatest = receiveLatest
        self.partialLatest = partialLatest
        lastStates = [GesNetworkTopicState?](repeating: nil, count: routeCount)
        hasLast = [Bool](repeating: false, count: routeCount)
        stageKinds = [UInt8](repeating: 0, count: routeCount)
        stageStates = [GesNetworkTopicState?](repeating: nil, count: routeCount)
        tickMembers = [Bool](repeating: false, count: routeCount)
        tickUnsent = [Bool](repeating: false, count: routeCount)
        tickNames = [UInt16](repeating: 0, count: routeCount)
        heldRecords = [[UInt8]](repeating: [], count: routeCount)
        heldLengths = [Int](repeating: 0, count: routeCount)
        heldNumbers = [UInt16](repeating: 0, count: routeCount)
        held = [Bool](repeating: false, count: routeCount)
        reportedNumbers = [UInt16](repeating: 0, count: routeCount)
        reported = [Bool](repeating: false, count: routeCount)
        heldTickRoutes = [Int](repeating: 0, count: routeCount)
        heldTickStates = [UInt16](repeating: 0, count: routeCount)
        // Only a datagram connection records its packets and restores the order of what it receives.
        let datagramRoutes = datagram ? routeCount : 0
        let records = datagram ? Self.recordedPackets : 0
        let fragments = datagram ? Self.recordedFragments : 0
        owed = [Bool](repeating: false, count: datagramRoutes)
        owedNumbers = [UInt16](repeating: 0, count: datagramRoutes)
        recordTimes = [Int64](repeating: 0, count: records)
        recordAsks = [Bool](repeating: false, count: records)
        recordOutstanding = [Bool](repeating: false, count: records)
        recordFragments = [Int64](repeating: 0, count: records)
        recordFragmentCounts = [Int](repeating: 0, count: records)
        fragmentLanes = [Int](repeating: 0, count: fragments)
        fragmentKeys = [Int64](repeating: 0, count: fragments)
        fragmentOffsets = [Int](repeating: 0, count: fragments)
        fragmentLengths = [Int](repeating: 0, count: fragments)
        orderedReliable = datagram ? GesNetworkOrderedReceive(retention: maxPending) : nil
        orderedBulk = datagram ? GesNetworkOrderedReceive(retention: 2 * (maxTransfer + Int64(GesNetworkWire.transferHeaderBytes))) : nil
        self.token = token
        self.now = now
        lastReceive = now
        lastSend = now
        frameUnits = framesPerSecond * Self.microsecondsPerSecond
        ownState = client ? .hello : .awaitHello
        budgetUnits = budgetCapacity
    }

    deinit {
        arena?.deallocate()
        retiredArena?.deallocate()
        stream?.deallocate()
        hash.deallocate()
        trimmed.deallocate()
    }

    /// Creates the client side of a connection.
    /// - Parameters:
    ///   - network: The bound network the server must share.
    ///   - token: At most 512 bytes the server receives with the client's hello, such as a ticket.
    ///   - now: The current time in microseconds, from which the timeout runs.
    ///   - options: The limits, transport and `GesNetworkOptions.clientSecurity`.
    /// - Returns: The connection in the `hello` state; its first transmitted packet is the hello.
    /// - Throws: `GesApiError.invalidArgument` when the token or an option is out of range, or the client security is unset.
    public static func makeClient(network: GesBoundNetwork, token: [UInt8] = [], now: Int64, options: GesNetworkOptions) throws -> GesNetworkConnection {
        try GesNetworkConnection(network: network, client: true, token: token, now: now, options: options)
    }

    /// Creates the server side of a connection.
    /// - Parameters:
    ///   - network: The bound network the client must share.
    ///   - now: The current time in microseconds, from which the timeout runs.
    ///   - options: The limits, transport and `GesNetworkOptions.serverSecurity`.
    /// - Returns: The connection in the `awaitHello` state.
    /// - Throws: `GesApiError.invalidArgument` when an option is out of range, or the server security is unset.
    public static func makeServer(network: GesBoundNetwork, now: Int64, options: GesNetworkOptions) throws -> GesNetworkConnection {
        try GesNetworkConnection(network: network, client: false, token: [], now: now, options: options)
    }

    /// The received bytes of incomplete messages and transfers and of events not yet taken.
    public var pendingReceiveBytes: Int64 { pending + pendingBulk }

    /// The queued reliable and bulk bytes the peer has not yet completely acknowledged, on every transport: sent messages
    /// and transfers stay queued until then.
    public var queuedSendBytes: Int64 { sendReliable.byteCount + sendBulk.byteCount }

    // The reliable messages (store frames included) and the bulk transfers (cancelled ones included) completely
    // received from the peer, in order: the next id of each is its count modulo 65536 (specs/Network.md#retention).
    var receivedReliableCount: Int64 = 0
    var receivedTransferCount: Int64 = 0

    /// Whether `receive(_:now:)` takes further bytes. On a stream or message transport it is false while the frame
    /// bucket holds less than one frame, after the frames received drew it down; leave the bytes unread until
    /// `advance(_:)` refilled the bucket, which `nextDeadline` includes. Always true on a datagram transport.
    public var canReceive: Bool {
        if forward != nil { return resumeTarget?.canReceive ?? true }
        return datagram || state == .closed || frameUnits >= Self.microsecondsPerSecond
    }

    // The time at which the frame bucket of a stream or message connection holds a frame again.
    var frameRefill: Int64 {
        frameUnits >= Self.microsecondsPerSecond ? now : now + (Self.microsecondsPerSecond - frameUnits + framesPerSecond - 1) / framesPerSecond
    }

    /// The bytes per second this side sends; 0 sends without a budget. Change it with
    /// `setSendBudgetBytesPerSecond(_:)`, for example from a congestion controller.
    public var sendBudgetBytesPerSecond: Int64 { budget }

    /// Changes the send budget.
    /// - Parameter value: The bytes per second this side sends; 0 sends without a budget.
    /// - Throws: `GesApiError.invalidArgument` when the value is negative or above 1073741824.
    public func setSendBudgetBytesPerSecond(_ value: Int64) throws {
        if !(0...GesNetworkOptions.maximumBytes).contains(value) { throw GesApiError.invalidArgument("The send budget is 0 to 1073741824 bytes per second.") }
        if budget == 0 { budgetUnits = budgetCapacity }
        budget = value
    }

    /// The time in microseconds at which the connection next needs `advance(_:)` or `transmit(into:)`: the timeout,
    /// keepalive, acknowledgement, budget refill or, while `canReceive` is false, the frame refill, and on a datagram
    /// transport also the repetition of the hello, loss
    /// detection or probe timeout; `Int64.max` once closed.
    public var nextDeadline: Int64 {
        if forward != nil { return resumeTarget?.nextDeadline ?? .max }
        if state == .closed || detached { return .max }
        var deadline = timeout != 0 ? lastReceive + timeout : Int64.max
        if state == .connected && keepalive != 0 { deadline = min(deadline, lastSend + keepalive) }
        if ackDue { deadline = min(deadline, ackDeadline) }
        if budget > 0 && budgetUnits < 0 && hasPendingFrames() {
            deadline = min(deadline, now + (-budgetUnits + budget - 1) / budget)
        }
        if !datagram && frameUnits < Self.microsecondsPerSecond {
            deadline = min(deadline, frameRefill)
        }
        if datagram { deadline = min(deadline, datagramDeadline()) }
        return deadline
    }

    var sendPacketLimit: Int64 { Int64(min(maxPacketBytes, peerPacketLimit)) }

    var budgetCapacity: Int64 { sendPacketLimit * Self.microsecondsPerSecond }

    /// Advances the time; closes the connection with `network.timeout` when nothing arrived within the timeout.
    /// - Parameter now: The current time in microseconds.
    /// - Throws: `GesApiError.invalidArgument` when the time goes back.
    public func advance(_ now: Int64) throws {
        if now < self.now { throw GesApiError.invalidArgument("Time does not go back.") }
        if forward != nil {
            self.now = now
            if let target = resumeTarget { try target.advance(max(now, target.now)) }
            return
        }
        let elapsed = now - self.now
        self.now = now
        frameUnits = Self.refill(frameUnits, framesPerSecond * Self.microsecondsPerSecond, elapsed, framesPerSecond)
        budgetUnits = budget == 0 ? budgetCapacity : Self.refill(budgetUnits, budgetCapacity, elapsed, budget)
        if state != .closed && !detached && timeout != 0 && now - lastReceive >= timeout {
            closeLocal(GesNetworkCodes.timeout, "", true)
        } else if datagram {
            advanceDatagram()
        }
    }

    /// Queues a message on a route this side sends. On a bulk route the message is a transfer: it is hashed, compressed
    /// when that is shorter and both sides allow it, and gets its id at once (`lastTransferId`).
    /// - Parameters:
    ///   - route: The route index of a `sends` route of this side.
    ///   - payload: The encoded message; the bytes are copied.
    /// - Returns: Whether the message is queued, and why not.
    public func send(route: Int, payload: UnsafeRawBufferPointer) -> GesNetworkSendStatus {
        if route < 0 || route >= routeCount || !localSends[route] || topics[route] != nil { return .invalidRoute }
        if !live { return .notConnected }
        // Bulk routes carry no state; on the others every refusal comes before the companion state is queued.
        if classes[route] == .bulk { return sendTransfer(route, payload) }
        if Int64(payload.count) > maxBytes[route] { return .messageTooLarge }
        if let slot = sendLatest[route] {
            let status = sendState(route, payload, 0, 0)
            if status != .queued { return status }
            slot.set(payload, barrier: storeBarrier)
            return .queued
        }
        if sendReliable.count >= GesNetworkSendQueue.maximumReliable || sendReliable.byteCount + Int64(payload.count) > maxSendQueue { return .queueFull }
        let status = sendState(route, payload, 1, Int64(payload.count))
        if status != .queued { return status }
        sendReliable.enqueue(route, payload)
        return .queued
    }

    /// Queues a message on a route this side sends. On a bulk route the message is a transfer: it is hashed, compressed
    /// when that is shorter and both sides allow it, and gets its id at once (`lastTransferId`).
    /// - Parameters:
    ///   - route: The route index of a `sends` route of this side.
    ///   - payload: The encoded message; the bytes are copied.
    /// - Returns: Whether the message is queued, and why not.
    public func send(route: Int, payload: [UInt8]) -> GesNetworkSendStatus {
        payload.withUnsafeBytes { send(route: route, payload: $0) }
    }

    /// Publishes a state on a topic this side publishes. The receiver gets the full record; on the wire it travels as
    /// a delta against a confirmed earlier state when that is shorter.
    /// - Parameters:
    ///   - route: The route index of a `publishes` route of this side.
    ///   - payload: The full record of the topic's schema; the bytes are copied and not validated.
    /// - Returns: Whether the state is queued, and why not; `notSubscribed` for a server topic the client is not
    ///   subscribed to.
    public func publish(route: Int, payload: UnsafeRawBufferPointer) -> GesNetworkSendStatus {
        var state: GesNetworkTopicState?
        let status = publish(route, payload, &state)
        if let state { stateShare!.release(state) }
        return status
    }

    // Publishes a record; the first connection that takes it finds or makes its state, which the caller hands to the further
    // connections of the end and releases.
    func publish(_ route: Int, _ payload: UnsafeRawBufferPointer, _ state: inout GesNetworkTopicState?) -> GesNetworkSendStatus {
        if route < 0 || route >= routeCount || !localSends[route] { return .invalidRoute }
        guard let topic = topics[route] else { return .invalidRoute }
        if !live { return .notConnected }
        if !topic.subscribed { return .notSubscribed }
        if Int64(payload.count) >= maxBytes[route] { return .messageTooLarge }
        if let slot = sendLatest[route] {
            let status = sendState(route, payload, 0, 0)
            if status != .queued { return status }
            let published = state ?? topic.share!.take(route, payload)
            state = published
            keepLast(route, published)
            if tickOpen { stageState(route, published) } else { slot.set(published, barrier: storeBarrier) }
            return .queued
        }
        let published = state ?? topic.share!.take(route, payload)
        state = published
        var message = topic.encode(published, acknowledged, topic.next, 0)
        defer { topic.share!.release(&message) }
        let length = message.length
        if sendReliable.count >= GesNetworkSendQueue.maximumReliable || sendReliable.byteCount + Int64(length) > maxSendQueue { return .queueFull }
        let status = sendState(route, payload, 1, Int64(length))
        if status != .queued { return status }
        sendReliable.reserve(route, length, Int(topic.next))
        sendReliable.withNewest { bytes in
            bytes[0] = message.mode
            let body = message.body
            if body.count > 0 { (bytes.baseAddress! + 1).copyMemory(from: body.baseAddress!, byteCount: body.count) }
        }
        topic.add(published, baselineLimit, topic.next)
        topic.next &+= 1
        return .queued
    }

    // The newest packet whose acknowledgement confirms topic states; a datagram transport confirms each state itself.
    var acknowledged: Int64 { datagram ? -1 : ackedIndex }

    func shareStates(_ share: GesNetworkStateShare) {
        stateShare = share
        for route in 0..<routeCount {
            guard let topic = topics[route], topic.share != nil else { continue }
            topic.share = share
            sendLatest[route]?.share = share
        }
    }

    // A closed session holds no published state.
    private func releaseStates() {
        guard let share = stateShare else { return }
        for route in 0..<routeCount {
            topics[route]?.releaseStates()
            share.drop(&lastStates[route])
            share.drop(&stageStates[route])
        }
    }

    /// Publishes a state on a topic this side publishes. The receiver gets the full record; on the wire it travels as
    /// a delta against a confirmed earlier state when that is shorter.
    /// - Parameters:
    ///   - route: The route index of a `publishes` route of this side.
    ///   - payload: The full record of the topic's schema; the bytes are copied and not validated.
    /// - Returns: Whether the state is queued, and why not; `notSubscribed` for a server topic the client is not
    ///   subscribed to.
    public func publish(route: Int, payload: [UInt8]) -> GesNetworkSendStatus {
        payload.withUnsafeBytes { publish(route: route, payload: $0) }
    }

    /// Subscribes the client to a topic the server publishes. Sends nothing by itself; does nothing when subscribed.
    /// - Parameter route: The route index of a topic the server publishes.
    /// - Throws: `GesApiError.invalidOperation` on a client connection; `GesApiError.invalidArgument` when the route is
    ///   no topic the server publishes.
    public func subscribe(route: Int) throws {
        try serverTopic(route).subscribed = true
    }

    /// Unsubscribes the client from a topic the server publishes: drops its waiting latest state and the ring of sent
    /// states. A latest state already started and queued reliable states are still sent. Does nothing when not
    /// subscribed.
    /// - Parameter route: The route index of a topic the server publishes.
    /// - Throws: `GesApiError.invalidOperation` on a client connection; `GesApiError.invalidArgument` when the route is
    ///   no topic the server publishes.
    public func unsubscribe(route: Int) throws {
        let topic = try serverTopic(route)
        if !topic.subscribed { return }
        topic.subscribed = false
        topic.clear()
        if sendLatest[route]?.dropUnstarted() == true { dropMember(route) }
    }

    private func serverTopic(_ route: Int) throws -> GesNetworkTopic {
        if isClient { throw GesApiError.invalidOperation("Only the server subscribes clients to topics.") }
        if route < 0 || route >= routeCount || !localSends[route] { throw GesApiError.invalidArgument("The route is no topic the server publishes.") }
        guard let topic = topics[route] else { throw GesApiError.invalidArgument("The route is no topic the server publishes.") }
        return topic
    }

    /// Accepts a connecting client; the server sends its welcome next.
    /// - Throws: `GesApiError.invalidOperation` unless the state is `awaitAccept`.
    public func accept() throws {
        if state != .awaitAccept { throw GesApiError.invalidOperation("Only a connecting client can be accepted.") }
        ownState = .connected
        security = encrypted ? .encrypted : .none
        welcomePending = true
        issueResumeKey()
        openLeases()
        _ = addEvent(.connected, -1, UnsafeRawBufferPointer(start: nil, count: 0), .none, "", "", false)
        startStaticSubscriptions()
    }

    /// Refuses a connecting client with `network.refused`.
    /// - Parameter detail: The reason the client receives, shortened to 512 UTF-8 bytes.
    /// - Throws: `GesApiError.invalidOperation` unless the state is `awaitAccept`.
    public func refuse(_ detail: String) throws {
        if state != .awaitAccept { throw GesApiError.invalidOperation("Only a connecting client can be refused.") }
        closeLocal(GesNetworkCodes.refused, detail, true)
    }

    /// Closes the connection with `network.closed`; the close packet is transmitted next. Does nothing once closed.
    /// - Parameter detail: The reason the peer receives, shortened to 512 UTF-8 bytes.
    public func close(_ detail: String) {
        if state != .closed { closeLocal(GesNetworkCodes.closed, detail, true) }
    }

    /// Closes the connection as `close(_:)` does; with `reconnect` a server closes it with `network.restarting` instead,
    /// which a client end with a reconnect policy answers by connecting again (specs/Network.md#reconnecting). Does
    /// nothing once closed.
    /// - Parameters:
    ///   - detail: The reason the peer receives, shortened to 512 UTF-8 bytes.
    ///   - reconnect: Whether the client should connect again; only a server asks for it.
    /// - Throws: `GesApiError.invalidOperation` when `reconnect` is true on a client.
    public func close(_ detail: String, reconnect: Bool) throws {
        if reconnect && isClient { throw GesApiError.invalidOperation("Only a server asks its client to reconnect.") }
        if state != .closed { closeLocal(reconnect ? GesNetworkCodes.restarting : GesNetworkCodes.closed, detail, true) }
    }

    /// Reports that the transport ended; closes with `network.transportClosed` without sending anything.
    public func transportClosed() {
        if forward != nil {
            resumeTarget?.transportClosed()
            return
        }
        if detached { return }
        closePending = false
        if state != .closed { closeLocal(GesNetworkCodes.transportClosed, "", false) }
    }

    /// Takes the next event.
    /// - Returns: The event, or an event of kind `none` when no event waits. Its payload stays valid until the next
    ///   call of this method.
    public func nextEvent() -> GesNetworkEvent {
        if let retired = retiredArena {
            retired.deallocate()
            retiredArena = nil
        }
        // A waiting acceptance yields no event: it is reported to the receiving host and the next entry is taken.
        while eventHead < events.count, events[eventHead].kind == .none, let accepted = events[eventHead].subscription {
            let route = events[eventHead].route
            let number = UInt64(bitPattern: events[eventHead].total)
            events[eventHead].subscription = nil
            eventHead += 1
            takeAcceptedSubscription(route, number, accepted)
        }
        if eventHead == events.count {
            eventHead = 0
            events.removeAll(keepingCapacity: true)
            arenaLength = 0
            if let leaseViewsStorage {
                leaseViewsStorage.settle()
                // A request of a view that heard of a change may have closed the connection.
                if !events.isEmpty { return nextEvent() }
            }
            return GesNetworkEvent(
                kind: .none,
                route: -1,
                payload: UnsafeRawBufferPointer(start: nil, count: 0),
                code: "",
                detail: "",
                byPeer: false,
                transferId: -1,
                bytes: 0,
                total: 0,
                tickNumber: -1
            )
        }
        compactEvents()
        let entry = events[eventHead]
        eventHead += 1
        if entry.counter == .pending {
            pending -= Int64(entry.length)
        } else if entry.counter == .bulk {
            pendingBulk -= Int64(entry.length)
        }
        let payload = UnsafeRawBufferPointer(start: entry.length == 0 ? nil : arena! + entry.offset, count: entry.length)
        let answer = entry.kind == .changeAnswered || entry.kind == .compensationAnswered
        if let leaseViewsStorage {
            if let update = entry.update {
                leaseViewsStorage.storeUpdated(entry.route, update)
            } else if entry.kind == .changeAnswered {
                leaseViewsStorage.changeAnswered(entry.bytes, GesTransactionReason(rawValue: UInt16(entry.total)) ?? .none, entry.detail)
            }
        }
        // A taken event keeps no request alive.
        if entry.item != nil { events[eventHead - 1].item = nil }
        if entry.compensation != nil { events[eventHead - 1].compensation = nil }
        if entry.subscription != nil { events[eventHead - 1].subscription = nil }
        if entry.update != nil { events[eventHead - 1].update = nil }
        if !entry.issues.isEmpty { events[eventHead - 1].issues = [] }
        return GesNetworkEvent(
            kind: entry.kind,
            route: entry.route,
            payload: payload,
            code: entry.code,
            detail: entry.detail,
            byPeer: entry.byPeer,
            transferId: entry.kind == .tick || answer ? -1 : entry.transferId,
            bytes: answer ? 0 : entry.bytes,
            total: answer || entry.kind == .subscriptionRefused ? 0 : entry.total,
            tickNumber: entry.kind == .tick ? entry.transferId : -1,
            changeRequest: entry.item,
            transaction: answer ? entry.bytes : 0,
            reason: answer ? GesTransactionReason(rawValue: UInt16(entry.total)) ?? .none : .none,
            conflicts: entry.kind == .changeAnswered ? entry.transferId : 0,
            issues: entry.issues,
            compensationRequest: entry.compensation,
            subscription: entry.subscription,
            refusal: entry.kind == .subscriptionRefused ? Self.refusal(entry.total) : .limit,
            changes: entry.update?.changes ?? [],
            added: entry.update?.added ?? [],
            changed: entry.update?.changed ?? [],
            removed: entry.update?.removed ?? [],
            evicted: entry.update?.evicted ?? [],
            cause: entry.kind == .closed ? closeCause : ""
        )
    }

    // Moves the pending events and their payloads to the front once the taken ones occupy at least as much as the pending
    // ones, so the queue and its arena stay within twice their pending size while a host never empties them.
    private func compactEvents() {
        let taken = events[eventHead].offset
        let count = events.count - eventHead
        if eventHead < 16 || eventHead < count || taken < arenaLength - taken { return }
        if arenaLength > taken { arena!.copyMemory(from: arena! + taken, byteCount: arenaLength - taken) }
        arenaLength -= taken
        for index in 0..<count {
            let entry = events[eventHead + index]
            events[index] = EventEntry(
                kind: entry.kind,
                route: entry.route,
                offset: entry.offset - taken,
                length: entry.length,
                counter: entry.counter,
                code: entry.code,
                detail: entry.detail,
                byPeer: entry.byPeer,
                transferId: entry.transferId,
                bytes: entry.bytes,
                total: entry.total,
                item: entry.item,
                compensation: entry.compensation,
                subscription: entry.subscription,
                update: entry.update
            )
        }
        events.removeLast(eventHead)
        eventHead = 0
    }

    func closeLocal(_ code: String, _ detail: String, _ sendPacket: Bool) {
        if suspends(code) {
            suspend(code, "", false)
            return
        }
        // A connection without a transport closes without a packet.
        let wasDetached = detached
        endSession()
        var reported = ""
        if sendPacket {
            closePending = !wasDetached
            closeCode = code
            closeDetail = GesNetworkWire.detailBytes(detail)
            reported = closeDetail.isEmpty ? "" : String(decoding: closeDetail, as: UTF8.self)
        }
        _ = addEvent(.closed, -1, UnsafeRawBufferPointer(start: nil, count: 0), .none, code, reported, false)
        closeLeases()
    }

    // Closes the session, whoever ended it: its queues, party values, waits and store subscriptions are gone. The caller then
    // reports the closed event and closes the leases.
    func endSession() {
        ownState = .closed
        detached = false
        dropSending()
        releaseStates()
        forgetParty()
        notifyStoreWaiters()
        endStoreSubscriptions()
    }

    func dropSending() {
        sendReliable.clear()
        sendBulk.clear()
        dropTransfers()
        for slot in sendLatest { slot?.clear() }
        dropTicks()
        ackDue = false
        welcomePending = false
        retryPending = false
        dropDatagramSending()
    }

    func hasPendingFrames() -> Bool {
        if datagram { return hasPendingDatagramFrames() }
        if sendReliable.hasUnwritten || sendBulk.hasUnwritten || cancels.pendingCount > 0 || tickFrameDue { return true }
        for case let slot? in sendLatest where slot.hasCurrent && !barred(slot) { return true }
        return false
    }

    // Adds an event; a counted payload adds to its pending received bytes. Returns false when they exceed their limit or
    // the pending events their count; a closed event always fits.
    func addEvent(
        _ kind: GesNetworkEventKind,
        _ route: Int,
        _ payload: UnsafeRawBufferPointer,
        _ counter: Counter,
        _ code: String,
        _ detail: String,
        _ byPeer: Bool,
        _ transferId: Int = -1
    ) -> Bool {
        guard let reserved = reserveEvent(kind, route, payload.count, counter, code, detail, byPeer, transferId, 0, 0) else { return false }
        if payload.count > 0 { reserved.baseAddress!.copyMemory(from: payload.baseAddress!, byteCount: payload.count) }
        return true
    }

    // Adds the event of a received message, whose payload the server of a network with `trim text from client` trims first
    // (specs/Network.md#trimmed-text). Everything the session keeps of the message stays as it arrived.
    func addMessage(_ route: Int, _ payload: UnsafeRawBufferPointer) -> Bool {
        addEvent(.message, route, trimmedPayload(route, payload) ?? payload, .pending, "", "", false)
    }

    // The payload with its Texts trimmed, valid until the next one; nil when it stays as it is.
    func trimmedPayload(_ route: Int, _ payload: UnsafeRawBufferPointer) -> UnsafeRawBufferPointer? {
        network.trims(route) ? GesSchemaTrim.payload(network.roots[route], payload, into: &trimmed) : nil
    }

    // Adds an event with a payload of the length and returns its bytes to fill; nil when the counted bytes exceed their
    // limit.
    func reserveEvent(
        _ kind: GesNetworkEventKind,
        _ route: Int,
        _ length: Int,
        _ counter: Counter,
        _ code: String,
        _ detail: String,
        _ byPeer: Bool,
        _ transferId: Int,
        _ bytes: Int64,
        _ total: Int64,
        _ item: GesChangeRequest? = nil,
        _ compensation: GesCompensationRequest? = nil,
        subscription: GesSubscriptionTarget? = nil,
        update: GesNetworkStoreUpdate? = nil,
        issues: [GesChangeIssue] = []
    ) -> UnsafeMutableRawBufferPointer? {
        if events.count - eventHead >= GesNetworkConnection.maxPendingEvents && kind != .closed { return nil }
        if counter == .pending {
            pending += Int64(length)
            if pending > maxPending { return nil }
        } else if counter == .bulk {
            pendingBulk += Int64(length)
            if pendingBulk > maxPendingBulk { return nil }
        }
        if arenaCapacity - arenaLength < length {
            let capacity = max(arenaCapacity * 2, 256, arenaLength + length)
            let grown = UnsafeMutableRawPointer.allocate(byteCount: capacity, alignment: 8)
            if let old = arena {
                if arenaLength > 0 { grown.copyMemory(from: old, byteCount: arenaLength) }
                if retiredArena == nil { retiredArena = old } else { old.deallocate() }
            }
            arena = grown
            arenaCapacity = capacity
        }
        events.append(
            EventEntry(
                kind: kind,
                route: route,
                offset: arenaLength,
                length: length,
                counter: counter,
                code: code,
                detail: detail,
                byPeer: byPeer,
                transferId: transferId,
                bytes: bytes,
                total: total,
                item: item,
                compensation: compensation,
                subscription: subscription,
                update: update,
                issues: issues
            )
        )
        let reserved = UnsafeMutableRawBufferPointer(start: length == 0 ? nil : arena! + arenaLength, count: length)
        arenaLength += length
        return reserved
    }

    // Reports the progress of a transfer; it replaces the newest event when that reports the same transfer. False when
    // it closed the connection because too many events are pending.
    func addProgress(_ route: Int, _ id: UInt16, _ bytes: Int64, _ total: Int64) -> Bool {
        if events.count > eventHead {
            let last = events[events.count - 1]
            if last.kind == .transferProgress && last.route == route && last.transferId == Int(id) {
                events[events.count - 1] = EventEntry(
                    kind: last.kind,
                    route: route,
                    offset: last.offset,
                    length: 0,
                    counter: .none,
                    code: "",
                    detail: "",
                    byPeer: false,
                    transferId: Int(id),
                    bytes: bytes,
                    total: total
                )
                return true
            }
        }
        return reserveEvent(.transferProgress, route, 0, .none, "", "", false, Int(id), bytes, total) != nil || fail(GesNetworkCodes.queueFull)
    }

    // Refills a token bucket of units per microsecond up to its capacity, without overflow.
    static func refill(_ units: Int64, _ capacity: Int64, _ elapsed: Int64, _ rate: Int64) -> Int64 {
        if units >= capacity { return capacity }
        let room = capacity - units
        if elapsed >= room / rate + 1 { return capacity }
        return units + elapsed * rate
    }

    // Which pending count an event's payload adds to.
    enum Counter {
        case none
        case pending
        case bulk
    }

    struct EventEntry {
        let kind: GesNetworkEventKind
        let route: Int
        let offset: Int
        var length: Int
        let counter: Counter
        let code: String
        let detail: String
        let byPeer: Bool
        let transferId: Int
        let bytes: Int64
        let total: Int64
        // The change request of a change requested event.
        var item: GesChangeRequest? = nil
        // The compensation request of a compensation requested event.
        var compensation: GesCompensationRequest? = nil
        // The target of a subscription refused event.
        var subscription: GesSubscriptionTarget? = nil
        // The changes of a store updated event.
        var update: GesNetworkStoreUpdate? = nil
        // The issues of a received change answer.
        var issues: [GesChangeIssue] = []
    }
}

// The changes of a store updated event: the watchers' changes and the cache view.
final class GesNetworkStoreUpdate {
    let changes: [GesHandleChange]
    let added: [GesHandle]
    let changed: [GesHandle]
    let removed: [GesStoreRemoval]
    let evicted: [GesStoreRemoval]

    init(_ changes: [GesHandleChange], _ added: [GesHandle], _ changed: [GesHandle], _ removed: [GesStoreRemoval], _ evicted: [GesStoreRemoval]) {
        self.changes = changes
        self.added = added
        self.changed = changed
        self.removed = removed
        self.evicted = evicted
    }
}
