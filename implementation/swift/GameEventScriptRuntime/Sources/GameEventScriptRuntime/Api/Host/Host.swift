// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Autonomous serial event host. Pumping is synchronous; embedding code serializes access.
public final class GameEventScriptHost {
    let random: GesRandomGenerator
    private let profiler: (any GesProfiler)?
    let observer: (any GesRuntimeObserver)?
    private let extensions: (any GesExtensionRegistry)?
    private let externalTypes: (any GesExternalTypeRegistry)?
    let limits: GesRuntimeLimits
    let clock: GesCallClock
    // Whether the active handler already reported a runtime error; its random-scope cleanup is then expected recovery.
    @exclusivity(unchecked) var activeHandlerFailed = false
    @exclusivity(unchecked) var delayed = GesDelayedQueue()
    // Host-local send IDs start at 1; 0 reports a send without an ID. This and the other plain values marked below are read or
    // written at once, never across a call out of the host, so they need no exclusivity check at run time.
    @exclusivity(unchecked) private var lastSendID: Int64 = 0
    private let sink: (any GesPublishSink)?
    // Created with the host, which it refers to weakly. Set once, so a read needs no exclusivity check.
    @exclusivity(unchecked) private(set) var context: GesContext!
    // The registrations of each message name, which answer dispatch and wants with one lookup. Read or changed at once, never
    // across a call out of the host.
    @exclusivity(unchecked) var handlers = GesHandlerTable()
    @exclusivity(unchecked) private(set) var undeliverableHandlers: GesNamedHandlers?
    /// A number that changes whenever the answers of `wants(_:tags:)` may change: on every successful `load(_:priority:)`,
    /// successful detach (also the detaches of a failed `start()` and of a failed later initialization), native subscribe, successful
    /// unsubscribe, a `start()` that makes the host ready, and `reset(keepStorage:)`.
    ///
    /// The value starts at 0; by how much it changes is not specified. Receiving, emitting, publishing, pumping, dispatch,
    /// timers, watchers and store subscriptions never change it, so an embedding may cache `wants` answers per name and tags
    /// until it changes. See specs/HostRuntime.md#message-semantics.
    public private(set) var handlerRevision: Int64 = 0
    private var native: [Int64: GesSubscriptionEntry] = [:]
    private(set) var instances: [Int64: GesProgramInstance] = [:]
    @exclusivity(unchecked) private var queue = GesMessageQueue()
    @exclusivity(unchecked) private var active: GesPendingMessage?
    @exclusivity(unchecked) var activeHandler: GesSubscriptionEntry?
    @exclusivity(unchecked) private(set) var scriptActive = false
    @exclusivity(unchecked) private var startupQueue = GesMessageQueue(capacity: 0)
    @exclusivity(unchecked) private var startupResult: GesStartResult?
    private var initializationFailure: GesStartResult?
    @exclusivity(unchecked) private var initializationOpcodes = 0
    @exclusivity(unchecked) private var initializationEmits = 0
    @exclusivity(unchecked) private var initializationPublishes = 0
    @exclusivity(unchecked) private(set) var starting = false
    @exclusivity(unchecked) var executingScript = false
    // Counts host operations outside pumping that may call the observer or publish sink, so those callbacks cannot reset the host.
    var callbackDepth = 0
    // Whether a commit writer or a native source's commit is called, which a load does outside the pump: the host then neither
    // pumps nor starts.
    private var storageCallback = false
    @exclusivity(unchecked) var initializationInstance: GesProgramInstance?
    @exclusivity(unchecked) private var initializationDiagnostic: GesStartDiagnostic?
    private var initializationPublications: [GesDeferredPublication] = []
    private var startupPublications: [GesDeferredPublication] = []
    @exclusivity(unchecked) private(set) var vm: GesVirtualMachine?
    private var nextID: Int64 = 0
    private var nextOrder: Int64 = 0
    @exclusivity(unchecked) private var opcodes = 0
    @exclusivity(unchecked) private var processed = 0
    @exclusivity(unchecked) private var emitted = 0
    @exclusivity(unchecked) private var published = 0
    @exclusivity(unchecked) private var diagnostic: GesDiagnostic?
    @exclusivity(unchecked) private var randomBoundary = 0
    @exclusivity(unchecked) var pumping = false
    @exclusivity(unchecked) private var idleSinceMicroseconds: Int64?
    // Named timers of all instances, keyed by the sending instance's registration ID and the name
    // (specs/HostRuntime.md#named-timers). A one-shot timer leaves the registry when its firing starts dispatch; a
    // repeating one stays until it is cancelled, replaced or its sender is detached.
    var timers: [GesNamedTimer.Key: GesNamedTimer] = [:]
    // The deferred sends that still watch, in setup order (specs/HostRuntime.md#deferred-sends).
    var watchers: [GesWatcher] = []
    // Named deferred sends, keyed like named timers; a name names either a timer or a deferred send.
    var namedWatchers: [GesNamedTimer.Key: GesWatcher] = [:]
    // The targets each instance subscribed, keyed by its registration id, each with the sequence number of its subscription
    // (specs/HostRuntime.md#subscriptions).
    var instanceSubscriptions: [Int64: [GesSubscriptionTarget: Int64]] = [:]
    // The host-wide count of instances per target, with the route that accepted it and the sequence number of its first
    // subscription; the route hears only 0→1 and 1→0.
    var subscriptionCounts: [GesSubscriptionTarget: (route: any GesChangeRoute, count: Int, order: Int64)] = [:]
    // The targets of subscriptionCounts by type name, so that a watch of a cached type looks only at its own targets.
    var subscriptionTypes: [String: [GesSubscriptionTarget]] = [:]
    // The host-wide count of holders per target of a store the host owns, apart for its instances and for network
    // connections (which a reset keeps), with the sequence number of its first hold; its native source hears 0→1 and 1→0
    // as a change of its watches.
    var ownedSubscriptions: [GesSubscriptionTarget: (instances: Int, connections: Int, order: Int64)] = [:]
    // The last sequence number a subscription or hold received; detach and reset release in this order.
    var subscriptionSequence: Int64 = 0
    // The watchers one commit fires, reused so that a commit allocates no copy of the watcher list.
    private var firingWatchers: [GesWatcher] = []
    // The resolvers by handle type name: those the builder registered, the transaction log and the internal store of each
    // `handle` a loaded Program declares (specs/HostRuntime.md#storage). Each linked Program copies it at link time, after
    // its own stores are declared.
    var handleResolvers: [String: GesHandleBinding] = [:]
    // The wall clock that `:host.now()` reads, the system's by default, and its reading for the running logical message, which the
    // first call takes (specs/HostRuntime.md#wall-clock).
    var wallClock: any GesWallClock = GesSystemWallClock()
    @exclusivity(unchecked) var wallReading: Int64?

    func readWallClock() -> Int64 {
        if let wallReading { return wallReading }
        let reading = wallClock.unixMilliseconds
        wallReading = reading
        return reading
    }

    // Whether model answers are checked like Record answers (GesHostBuilder.withModelChecks).
    @_spi(Network) public internal(set) var modelChecks = false
    // The states the host holds across handler invocations (specs/HostRuntime.md#state-cache).
    let handleCache: GesHandleCache
    // The internal stores of the loaded Programs, the storage limit and the transaction log (specs/HostRuntime.md#storage).
    let storage: GesStorage
    // The owner side of change requests (HostChanges.swift).
    @exclusivity(unchecked) var changeWork: [ChangeWork] = []
    @exclusivity(unchecked) var pendingChanges: [PendingChange] = []
    // The repeats of keyed requests waiting for their pending first request; each takes a place in the queue.
    @exclusivity(unchecked) var waitingRepeats = 0
    var changeValidators: [String: any GesChangeValidator] = [:]
    var changeParticipants: [String: any GesChangeParticipant] = [:]
    @exclusivity(unchecked) var changeTimeout: Int64 = 0
    // The checks of a request over the host's storage, which GesChangeCheck shares (specs/HostRuntime.md#change-checks).
    lazy var changeChecker = GesChangeChecker(storage, proposing: false)
    // Compensation (specs/HostRuntime.md#compensation). The owner keeps the before-images of the requests it committed for
    // the window; the writer remembers the routed requests the timeout settled for the window, and the late-accepted ones
    // whose compensation it awaits.
    let compensationImages = GesCompensationImages()
    @exclusivity(unchecked) var lateChanges: [LateChange] = []
    @exclusivity(unchecked) var compensationDeadlines = 0
    var compensationDeltas: [(field: String, delta: Int64, unit: GesQuantityUnit)] = []
    var compensationValues: [(field: Int, value: Int64)] = []
    // A fault a native publish raised; the typed-throwing publish API cannot carry it, so it ends the handler afterwards.
    @exclusivity(unchecked) var pendingFault: GesRuntimeError?
    // The batches native sources reported and the accepted subscriptions, which the next pump applies in report order
    // (specs/HostRuntime.md#sources).
    @exclusivity(unchecked) var reports: [(changes: [GesHandleChange]?, accepted: GesSubscriptionTarget?)] = []
    private var reportCount: Int { reports.count }
    // The leases the host reads and enforces, in registration order; empty without any (specs/HostRuntime.md#leases-in-a-host).
    var leases: [GesLeases] = []
    // Held messages per route in arrival order; messages without a route wait on their own
    // (specs/HostRuntime.md#resolved-arguments).
    private var heldRoutes: [(route: HeldRoute, messages: [HeldMessage])] = []
    private var heldUnrouted: [HeldMessage] = []
    // Whether any handler registered since the host was built marks an argument `resolved`. Without one no message is ever held.
    @exclusivity(unchecked) private var anyResolving = false
    @exclusivity(unchecked) private var heldCount = 0
    @exclusivity(unchecked) fileprivate var heldArrived = false
    private lazy var heldWaiter = HeldWaiter(host: self)
    private var resolvingEntries: ContiguousArray<GesSubscriptionEntry> = []
    private var heldAsks: [(binding: GesHandleBinding, handle: GesHandle)] = []
    private lazy var heldBatch = GesHandleResolveBatch()
    private lazy var heldCall = GesHandleResolveCall()
    private lazy var watchResolveCall = GesHandleResolveCall()
    /// The number of handler dispatches skipped because a `resolved` argument was missing or its resolver failed. Each skip is also reported
    /// through `GesRuntimeObserver.dispatchSkipped(_:id:signatureID:argument:)`; the count survives `reset()`.
    public private(set) var skippedDispatchCount: Int64 = 0
    // The route of the message `receive(_:source:route:latestReplaces:)` is enqueueing, or nil for local and unrouted
    // messages.
    private var heldNextRoute: (route: HeldRoute, latest: Bool)?

    // Calls of exported functions through the host (HostCalls.swift): the machine they run on, the running call from its start until
    // everything it held is released, the seed the random states of functions derive from, the number of programs loaded so far,
    // which gives each its load position, and how often the host was reset, after which a prepared function begins its random
    // state anew.
    @exclusivity(unchecked) var functions: GesFunctionMachine?
    @exclusivity(unchecked) var call: GesPreparedFunction?
    var functionSeed: Int64?
    private var loads: Int64 = 0
    @exclusivity(unchecked) private(set) var resetCount = 0
    // Counts operations outside a pump that call the application while the host cannot run a function: reading resolved arguments,
    // printing, loading, answers to changes.
    @exclusivity(unchecked) var operationDepth = 0
    // Whether a function runs whose effects are held, and what it holds (HostHolding.swift).
    @exclusivity(unchecked) var holds = false
    @exclusivity(unchecked) var held = GesHeldEffects()
    // The places in the queue that nobody but the held steps may take.
    @exclusivity(unchecked) var heldPlaces = 0

    // Hosts are created only through `GesHostBuilder.build()`, which forwards its complete configuration here.
    init(
        seed: Int64? = nil,
        sequence: [Double] = [],
        limits: GesRuntimeLimits = .init(),
        observer: (any GesRuntimeObserver)? = nil,
        extensions: (any GesExtensionRegistry)? = nil,
        externalTypes: (any GesExternalTypeRegistry)? = nil,
        publishSink: (any GesPublishSink)? = nil,
        clock: (any GesClock)? = nil,
        profiler: (any GesProfiler)? = nil,
        handleCacheLimit: Int = GesHandleCache.defaultLimit
    ) throws {
        guard (0...65535).contains(limits.maxRandomScopeDepth) else { throw GesApiError.invalidArgument("Invalid random scope depth") }
        self.limits = limits
        self.observer = observer
        self.profiler = profiler
        self.extensions = extensions
        self.externalTypes = externalTypes
        sink = publishSink
        self.clock = GesCallClock(clock.map(GesClockSource.init))
        functionSeed = seed
        random = GesRandomGenerator(seed: seed ?? GesRandomGenerator.entropySeed(), sequence: sequence, maxScopeDepth: limits.maxRandomScopeDepth)
        handleCache = GesHandleCache(limit: handleCacheLimit)
        storage = GesStorage(logCapacity: limits.maxTransactionLog, clock: self.clock)
        storage.pendingLimit = limits.maxPendingTransactions
        storage.keys.maxKeys = limits.maxIdempotencyKeys
        storage.keys.maxKeysPerParty = limits.maxIdempotencyKeysPerParty
        compensationImages.maxImages = limits.maxCompensationImages
        handleResolvers[GesHandleType.transactionTypeName] = GesHandleBinding(type: .transaction, resolver: storage.log)
        handleResolvers[GesHandleType.conflictTypeName] = GesHandleBinding(type: .conflict, resolver: storage.conflicts)
        context = GesContext(host: self, random: random, limits: limits, extensions: extensions, observer: observer)
        storage.host = self
    }

    // Marks the call of a commit writer or of a native source's commit as a callback of the host.
    func beginStorageCallback() {
        callbackDepth += 1
        storageCallback = true
    }

    func endStorageCallback() {
        storageCallback = false
        callbackDepth -= 1
    }

    /// Creates mutable configuration for independent hosts; equivalent to `GesHostBuilder()`.
    public static func makeBuilder() -> GesHostBuilder { .init() }

    /// Whether the complete initial load group started successfully; later instance failures do not clear readiness.
    @exclusivity(unchecked) public private(set) var isReady = false
    /// Number of queued ordinary and initialization messages, excluding an active dispatch.
    public var pendingMessageCount: Int { queue.count + startupQueue.count + delayed.count + heldCount + changeWork.count }
    /// Whether no dispatch is active and both message queues are empty; this does not imply readiness.
    public var isIdle: Bool { active == nil && pendingMessageCount == 0 && reportCount == 0 && !hasChangeDeadline }

    /// Elapsed whole microseconds in the current ready, work-free phase, or nil before readiness or while work
    /// is active, queued or delayed. Uses the host's monotonic clock; reading never pumps or schedules work.
    /// Rejected messages do not reset the duration. Access requires the same serialization as other host operations.
    public var idleDurationMicroseconds: Int64? {
        guard isReady, !pumping, isIdle, let since = idleSinceMicroseconds else { return nil }
        return max(0, elapsedMicroseconds - since)
    }

    func updateIdleDuration() {
        if isReady && isIdle {
            if idleSinceMicroseconds == nil { idleSinceMicroseconds = elapsedMicroseconds }
        } else {
            idleSinceMicroseconds = nil
        }
    }

    /// Validates and links before atomically publishing registrations and initialization.
    /// Before `start()`, the instance joins the initial load group. On a ready host, its initialization enters
    /// the normal FIFO; `startResult` remains nil until initialization completes. Failure removes that instance
    /// and its captured deliveries while preserving other recipients.
    ///
    /// - Returns: An idempotently detachable Program instance; loading itself does not pump messages.
    /// - Throws: A format or linking error for invalid/unresolvable Programs, or an API error during
    ///   initialization, script execution or after failed initial startup without a reset. Failed linking adds no
    ///   registrations.
    public func load(_ program: GameEventScriptProgram, priority: Int = 0) throws -> GesProgramInstance {
        guard !starting, !executingScript, startupResult == nil || isReady else { throw GesApiError.invalidOperation("Loading is not allowed during initialization, script execution, or after a failed start without a reset") }
        try program.ensureValid()
        let registers = GesFunctionMachine.registerLimit(limits)
        let depth = GesFunctionMachine.callDepthLimit(limits)
        if program.requiredRegisterCount > registers {
            throw GesDynamicLinkError(
                code: "link.requiredRegisterCountExceeded",
                program: program.moduleName,
                message: "Program requires \(program.requiredRegisterCount) registers but the host limit is \(registers)."
            )
        }
        if program.requiredCallStackDepth > depth {
            throw GesDynamicLinkError(
                code: "link.requiredCallStackDepthExceeded",
                program: program.moduleName,
                message: "Program requires call-stack depth \(program.requiredCallStackDepth) but the host limit is \(depth)."
            )
        }
        let declared = try declareStores(program)
        let linked: GesLinkedProgram
        do {
            linked = try GesLinkedProgram(program, extensions: extensions, types: externalTypes, handleResolvers: handleResolvers)
            for handler in linked.changeRequestHandlers {
                guard !storage.isInternal(handler.typeName), let store = storage.store(handler.typeName) else {
                    throw GesDynamicLinkError(code: GesDiagnosticCodes.linkInvalidChangeRequestHandler, program: program.moduleName, message: "The host has no source for '@\(handler.typeName)' that takes change requests.")
                }
                if store.readOnly && changeParticipants[handler.typeName] == nil {
                    throw GesDynamicLinkError(
                        code: GesDiagnosticCodes.linkInvalidChangeRequestHandler,
                        program: program.moduleName,
                        message: "The source of '@\(handler.typeName)' is read only and the host has no participant for it."
                    )
                }
            }
            if queueFull && linked.handlers.contains(where: { $0.signature.name == "initialization" }) {
                throw GesDynamicLinkError(code: "link.initializationQueueFull", program: program.moduleName, message: "The host message queue has no capacity for program initialization.")
            }
        } catch {
            forgetStores(declared)
            throw error
        }
        if vm == nil {
            vm = GesVirtualMachine(maxRegisters: registers, maxCallDepth: depth)
            vm!.modelChecks = modelChecks
            vm!.handleCache = handleCache
        }
        vm!.prepareCapacity(Int(program.requiredRegisterCount))
        let id = try registrationID()
        linked.profiler = profiler?.createProgramProfiler(program)
        loads += 1
        let instance = GesProgramInstance(host: self, id: id, linked: linked, loadPosition: loads)
        var initialization: ContiguousArray<GesSubscriptionEntry> = []
        // Handlers of one signature follow each other and are registered together, because each registration copies those before it.
        var group: ContiguousArray<GesSubscriptionEntry> = []
        for handler in linked.handlers {
            let entry = GesSubscriptionEntry(
                signature: handler.signature,
                requiredTags: handler.requiredTags,
                requiredTagAlternatives: handler.requiredTagAlternatives,
                excludedTags: handler.excludedTags,
                matchArguments: handler.binding.kind == .messageHandler,
                priority: priority,
                order: order(),
                id: 0,
                native: nil,
                instance: instance,
                address: Int(handler.binding.entryAddress),
                resolvedArguments: handler.binding.resolvedArguments.isEmpty ? nil : handler.binding.resolvedArguments
            )
            if handler.signature.name == "initialization" {
                initialization.append(entry)
                continue
            }
            if let first = group.first, !first.sharesRegistration(entry) {
                register(group)
                group.removeAll(keepingCapacity: true)
            }
            group.append(entry)
        }
        if !group.isEmpty { register(group) }
        instances[instance.registrationID] = instance
        changeHandlers()
        if !initialization.isEmpty {
            let message = GameEventScriptMessage(normalizedName: "initialization", arguments: .empty, signatureId: "initialization()", tags: .empty)
            lastSendID += 1
            initialization.sort(by: GesSubscriptionEntry.precedes)
            instance.initialization = initialization
            let pending = GesPendingMessage(message: message, exact: instance.initialization!, names: [], id: lastSendID, initialization: instance)
            idleSinceMicroseconds = nil
            if isReady { queue.enqueue(pending) } else { startupQueue.enqueue(pending) }
        } else if isReady {
            instance.startResult = .init(state: .ready)
        }
        return instance
    }

    /// Registers a synchronous native handler for an exact signature and optional tag filters. Higher priority runs
    /// first, then registration order.
    ///
    /// - Returns: An idempotently detachable subscription.
    /// - Throws: An API error for invalid tag names or exhausted registration IDs.
    public func subscribe(_ signature: GesMessageSignature, handler: any GesNativeMessageHandler, matchingTags: [String] = [], withoutTags: [String] = [], priority: Int = 0) throws -> GesSubscription {
        try subscribe(signature, handler: handler, matchingTags: matchingTags, withoutTags: withoutTags, priority: priority, matchArguments: true)
    }

    /// Registers a native handler matching a message name with any argument labels and optional tag filters.
    ///
    /// - Returns: An idempotently detachable subscription.
    /// - Throws: An API error for an empty name, invalid tags or exhausted registration IDs.
    public func subscribeMessageName(_ name: String, handler: any GesNativeMessageHandler, matchingTags: [String] = [], withoutTags: [String] = [], priority: Int = 0) throws -> GesSubscription {
        guard !GesReferenceNames.trim(name).isEmpty else { throw GesApiError.invalidArgument("Empty message name") }
        return try subscribe(.init(name: name), handler: handler, matchingTags: matchingTags, withoutTags: withoutTags, priority: priority, matchArguments: false)
    }

    private func subscribe(_ signature: GesMessageSignature, handler: any GesNativeMessageHandler, matchingTags: [String], withoutTags: [String], priority: Int, matchArguments: Bool) throws -> GesSubscription {
        let required = try GesMessageTags(matchingTags).map { GesTagName($0, word: GesNameWord.tag($0)) }
        let excluded = try GesMessageTags(withoutTags).map { GesTagName($0, word: GesNameWord.tag($0)) }
        let id = try registrationID()
        let entry = GesSubscriptionEntry(signature: signature, requiredTags: required, excludedTags: excluded, matchArguments: matchArguments, priority: priority, order: order(), id: id, native: handler, instance: nil, address: 0)
        register([entry])
        native[id] = entry
        return GesSubscription(host: self, id: id)
    }

    /// Enqueues an external message using the current subscription snapshot. Returns false before readiness, for
    /// initialization messages, or when the queue rejects delivery.
    ///
    /// - Throws: `GesWireError` with `wire.unresolvedRef` when an argument contains a handle that carries a ref; nothing
    ///   is enqueued.
    @discardableResult public func receive(_ message: GameEventScriptMessage) throws(GesWireError) -> Bool {
        try Self.rejectRefs(message)
        if !isReady || message.name.isEmpty || message.name == "initialization" { return false }
        return enqueue(message) != 0
    }

    /// Turns the ref a handle read from a document carries into a version through the resolver of its type. Messages
    /// and values passed to the host must not contain refs; see specs/HostRuntime.md#handles.
    ///
    /// - Parameter handle: The handle; one without a ref is returned unchanged.
    /// - Returns: The handle carrying the version its resolver named for the ref, or nil when the resolver returned
    ///   Nothing because no such ref exists.
    /// - Throws: `GesHandleError` when no resolver is registered for the type, the resolver failed, or it returned no
    ///   valid version; a `GesFatalRuntimeError` the resolver threw, unchanged.
    public func resolveRef(_ handle: GesHandle) throws -> GesHandle? {
        if handle.ref.isNothing { return handle }
        return try GesHandleStates.resolveRef(handleResolvers[handle.typeName], handle)
    }

    // Declares the internal store of each `handle` of the Program, roots before the types keyed by them, and returns the
    // names of the stores it created, which a failed Load takes back. A type another loaded Program declared with the
    // same hash shares its store.
    private func declareStores(_ program: GameEventScriptProgram) throws -> [String] {
        var pending: [(name: String, layout: GesStoreTypeLayout)] = []
        for bind in program.bindings.entries where bind.kind == .storeType {
            pending.append((program.stringConstants[Int(bind.name)], GesStoreTypeLayout.read(bind.argumentNames)))
        }
        var created: [String] = []
        if pending.isEmpty { return created }
        do {
            while !pending.isEmpty {
                var progress = false
                var index = 0
                while index < pending.count {
                    let (name, layout) = pending[index]
                    var root: GesHandleType?
                    if layout.rooted {
                        let rootName = program.stringConstants[Int(layout.rootName)]
                        guard let rootBinding = handleResolvers[rootName] else {
                            if pending.contains(where: { $0.name == rootName }) {
                                index += 1
                                continue
                            }
                            throw Self.linkError(GesDiagnosticCodes.linkMismatchedStoreType, "The internal handle type \(name) is keyed by \(rootName), which no Program declares.", program)
                        }
                        // An external root links through the Program's HandleType binding, which checks its schema hash.
                        root = rootBinding.type
                    }
                    pending.remove(at: index)
                    progress = true
                    let key = layout.parted || !layout.rooted ? layout.key(part: layout.parted) : GesHandleType.internalKey(false, 0, 0, 0)
                    let type = GesHandleType.createInternal(name, program.stringConstants[Int(layout.stateName)], key, root, layout.parted)
                    if let existing = handleResolvers[name], (existing.resolver as? GesInternalStore)?.type.isInternal != true {
                        throw Self.linkError(GesDiagnosticCodes.linkMismatchedStoreType, "The handle type \(name) has a resolver of the host and cannot be declared internal.", program)
                    }
                    // The validator knows only the store's own key; the root's key is known once the root is linked.
                    if layout.entryBytes < 8 + Self.keyBytes(type) {
                        throw Self.linkError(GesDiagnosticCodes.linkMismatchedStoreType, "The internal handle type \(name) declares fewer entry bytes than its key needs.", program)
                    }
                    guard let (store, made) = storage.declare(type, layout.hash, layout.entryBytes) else {
                        throw Self.linkError(GesDiagnosticCodes.linkMismatchedStoreType, "A loaded Program declares the internal handle type \(name) differently.", program)
                    }
                    if !made { continue }
                    handleResolvers[name] = GesHandleBinding(type: type, resolver: store)
                    created.append(name)
                }
                if !progress { throw Self.linkError(GesDiagnosticCodes.linkMismatchedStoreType, "The internal handle types of the Program are keyed in a cycle.", program) }
            }
        } catch {
            forgetStores(created)
            throw error
        }
        return created
    }

    // The bytes of a type's key at its largest: a Text 2 plus its maximum length, an integer 8; a part adds to its root's key.
    private static func keyBytes(_ type: GesHandleType) -> Int64 {
        if let id = type.id { return keyBytes(id) }
        return (type.root.map { keyBytes($0) } ?? 0) + (type.part.map { keyBytes($0) } ?? 0)
    }

    private static func keyBytes(_ key: GesHandleKey) -> Int64 { key.isText ? 2 + key.maxLength : 8 }

    // Takes back the stores a failed Load created, newest first, so a keyed type goes before its root.
    private func forgetStores(_ created: [String]) {
        for name in created.reversed() {
            handleResolvers[name] = nil
            storage.forget(name)
        }
    }

    private static func linkError(_ code: String, _ message: String, _ program: GameEventScriptProgram) -> GesDynamicLinkError {
        GesDynamicLinkError(code: code, program: program.moduleName, message: message)
    }

    // A message that would carry an internal handle out of the host is a fault (specs/HostRuntime.md#storage).
    func rejectInternal(_ message: GameEventScriptMessage) throws(GesRuntimeError) {
        if let fault = internalFault(message) { throw fault }
    }

    private func internalFault(_ message: GameEventScriptMessage) -> GesRuntimeError? {
        let index = GesHandleStates.internalArgument(message, storage)
        if index < 0 { return nil }
        let label = message.arguments.nameAt(index)
        let symbol = message.name + "." + (label.isEmpty || label == GesMessageSignature.unlabeledParameterName ? String(index) : label)
        return GesHandleStates.fault(GesDiagnosticCodes.runtimeInternalHandleOutbound, "\(symbol) holds a handle of an internal type, which never leaves the host.", symbol)
    }

    // The publish of a native handler or an extension: a message with an internal handle is not published, and its fault
    // ends the running handler once control returns to the host.
    func publishFromNative(_ message: GameEventScriptMessage) -> GesPublishResult {
        if let fault = internalFault(message) {
            if pendingFault == nil { pendingFault = fault }
            return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false)
        }
        return publish(message)
    }

    // A ref never reaches the VM; the check runs before anything is enqueued.
    static func rejectRefs(_ message: GameEventScriptMessage) throws(GesWireError) {
        let index = GesHandleStates.refArgument(message)
        if index < 0 { return }
        let label = message.arguments.nameAt(index)
        throw GesHandleStates.unresolvedRef(message.name + "." + (label.isEmpty || label == GesMessageSignature.unlabeledParameterName ? String(index) : label))
    }

    /// Processes queued work until an opcode budget is used up, preserving a paused script for the next frame. Native callbacks
    /// execute atomically.
    ///
    /// A handler never pauses inside a `transaction` block, so a frame that reaches its budget there runs over it until the
    /// block ends, at most up to `maxExecutionSteps` of that handler. The result counts the overrun; the next frame gets the
    /// budget it is given.
    ///
    /// - Returns: Execution state, counters and an optional runtime diagnostic.
    /// - Throws: An API error for a nonpositive budget, a host that is not ready or reentrant execution.
    public func executeFrame(opcodeBudget: Int) throws -> GesExecutionResult {
        guard opcodeBudget > 0 else { throw GesApiError.invalidArgument("Opcode budget must be positive") }
        guard isReady else { throw GesApiError.invalidOperation("Start the host before processing messages") }
        guard !pumping, !storageCallback else { throw GesApiError.invalidOperation("A host cannot be pumped recursively") }
        pumping = true
        defer {
            pumping = false
            updateIdleDuration()
        }
        return try executeFrameCore(opcodeBudget: opcodeBudget)
    }

    private func executeFrameCore(opcodeBudget: Int) throws -> GesExecutionResult {
        opcodes = 0
        processed = 0
        emitted = 0
        published = 0
        diagnostic = nil
        var remaining = opcodeBudget
        var limitReached = false
        // Held for the frame, so that no use below retains them again.
        let context: GesContext = context
        let handlerBudget: GesRuntimeBudget = context.budget
        // A handler that resumes sees the leases of this frame.
        if active != nil && !leases.isEmpty { advanceLeases() }
        while remaining > 0 {
            if active == nil {
                if !leases.isEmpty { advanceLeases() }
                if !starting && reportCount > 0 { applyReports() }
                if !starting && heldArrived { releaseHeld() }
                if !starting { promoteDelayed() }
                if !starting { try expireChanges() }
                if !starting && limits.maxProcessedMessagesPerRun > 0 && processed >= limits.maxProcessedMessagesPerRun && (queue.count > 0 || !changeWork.isEmpty) {
                    context.reportLimit("MaxProcessedMessagesPerRun", limits.maxProcessedMessagesPerRun)
                    limitReached = true
                    break
                }
                if !starting && !changeWork.isEmpty {
                    try processNextChange()
                    processed += 1
                    continue
                }
                active = starting ? startupQueue.dequeue() : queue.dequeue()
                if active == nil { break }
                wallReading = nil
                if let timer = active!.timer { startTimerDispatch(timer) } else if let watcher = active!.watcher { startWatchDispatch(watcher, active!.id) }
                initializationInstance = active?.initialization
                initializationOpcodes = 0
                initializationEmits = 0
                initializationPublishes = 0
                initializationDiagnostic = nil
            }
            if scriptActive {
                let vm = vm!
                executingScript = true
                var executed = vm.runSlice(context: context, budget: remaining)
                // A handler never pauses inside a transaction block.
                while storage.inBlock && vm.processing && vm.error == nil && pendingFault == nil && !handlerBudget.isExhausted {
                    handlerBudget.endNextSliceWithBlock()
                    executed += vm.runSlice(context: context, budget: .max)
                }
                executingScript = false
                opcodes += executed
                if initializationInstance != nil { initializationOpcodes += executed }
                remaining -= executed
                if handlerBudget.isExhausted {
                    vm.reset()
                    completeHandler()
                    failInitialization(.runtimeLimitReached)
                    limitReached = true
                    break
                }
                if let fault = pendingFault {
                    pendingFault = nil
                    if vm.error == nil { record(fault.diagnostic) }
                } else if vm.processing {
                    break
                }
                if let error = vm.error { record(error) }
                vm.reset()
                completeHandler()
                if initializationInstance != nil && handlerBudget.isExhausted {
                    failInitialization(.runtimeLimitReached)
                    limitReached = true
                    break
                }
                if initializationDiagnostic != nil {
                    failInitialization(.runtimeError)
                    if starting { break }
                }
                continue
            }
            guard let next = active!.nextMatching() else {
                completeInitialization()
                let timer = active!.timer
                active = nil
                processed += 1
                if let timer { completeTimerDispatch(timer) }
                continue
            }
            if next.resolvedArguments != nil {
                let (argument, failure) = skippedArgument(next)
                if argument >= 0 {
                    skipDispatch(next, argument: argument, failure: failure)
                    continue
                }
            }
            activeHandler = next
            activeHandlerFailed = false
            randomBoundary = context.beginHandler()
            observer?.dispatchStarted(active!.message, id: active!.id, signatureID: next.dispatchSignature)
            if let handler = next.native {
                do { try handler.handle(active!.message, context: context) } catch let fault as any GesFatalRuntimeError { record(fault.diagnostic) } catch {
                    record(runtimeDiagnostic("runtime.nativeHandlerFailure", error: error))
                }
                if let fault = pendingFault {
                    pendingFault = nil
                    record(fault.diagnostic)
                }
                completeHandler()
                if handlerBudget.isExhausted {
                    limitReached = true
                    break
                }
            } else {
                let vm = vm!
                executingScript = true
                defer { executingScript = false }
                do {
                    try vm.begin(linked: next.instance!.linked, message: active!.message, matchArguments: next.matchArguments, entry: next.address, signature: next.dispatchSignature, budget: handlerBudget)
                    vm.seedHandleSnapshot(active!.snapshot, context: context)
                    scriptActive = true
                } catch let fault as any GesFatalRuntimeError {
                    record(fault.diagnostic)
                    vm.reset()
                    completeHandler()
                    failInitialization(.runtimeError)
                    if starting { break }
                } catch {
                    record(runtimeDiagnostic("runtime.preparationFailed", error: error))
                    vm.reset()
                    completeHandler()
                    failInitialization(.runtimeError)
                    if starting { break }
                }
            }
        }
        return .init(
            state: diagnostic != nil ? .runtimeError : limitReached ? .runtimeLimitReached : isIdle ? .completed : active == nil && queue.count == 0 && !starting ? .waiting : .paused,
            executedOpcodes: opcodes,
            processedMessages: processed,
            emittedMessages: emitted,
            publishedMessages: published,
            diagnostic: diagnostic
        )
    }

    /// Pumps runnable work until idle, waiting for future messages, a runtime fault or a runtime limit; never sleeps or starts a loading host.
    ///
    /// - Returns: Execution state and counters for this call.
    /// - Throws: An API error for invalid lifecycle or reentrant execution.
    public func runToCompletion() throws -> GesExecutionResult {
        var totalOpcodes = 0
        var totalProcessed = 0
        var totalEmitted = 0
        var totalPublished = 0
        while true {
            let step = try executeFrame(opcodeBudget: Int(Int32.max))
            totalOpcodes += step.executedOpcodes
            totalProcessed += step.processedMessages
            totalEmitted += step.emittedMessages
            totalPublished += step.publishedMessages
            if step.state != .paused || step.executedOpcodes + step.processedMessages + step.emittedMessages + step.publishedMessages == 0 {
                return .init(state: step.state, executedOpcodes: totalOpcodes, processedMessages: totalProcessed, emittedMessages: totalEmitted, publishedMessages: totalPublished, diagnostic: step.diagnostic)
            }
        }
    }

    // The time on the monotonic clock, which stands still during a function call.
    var elapsedMicroseconds: Int64 { clock.now }

    // Whether the running handler left a random scope that refuses its sends; what a function call sends was checked before.
    var hasScopeFault: Bool { random.hasActiveScopeFault && call == nil }

    /// Whole microseconds until the earliest delayed message or change request deadline, or nil when neither remains.
    /// Reading does not pump.
    public var nextMessageDelay: Int64? {
        var first = delayed.first?.deadline
        if let deadline = nextChangeDeadline, first == nil || deadline < first! { first = deadline }
        return first.map { max(0, $0 - elapsedMicroseconds) }
    }

    func send(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64) throws(GesRuntimeError) -> Bool {
        // Pumping already rejects reset, so the hot path skips the guard.
        if pumping { return try sendCore(message, publish: publish, microseconds: microseconds) }
        callbackDepth += 1
        defer { callbackDepth -= 1 }
        return try sendCore(message, publish: publish, microseconds: microseconds)
    }

    private func sendCore(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64) throws(GesRuntimeError) -> Bool {
        guard microseconds >= 0 && !hasScopeFault else { return false }
        if microseconds == 0 {
            if queueFull && findRecipients(message).local {
                sendContext.budget.exhaust("MaxQueuedMessages", limits.maxQueuedMessages)
                return false
            }
            if publish {
                try rejectInternal(message)
                _ = self.publish(message)
            } else {
                _ = emit(message)
            }
            return !sendContext.budget.isExhausted
        }
        if publish { try rejectInternal(message) }
        let now = elapsedMicroseconds
        guard now >= 0 && microseconds <= Int64.max - now else { return false }
        let (local, exact, names) = findRecipients(message)
        // An emit without recipients can never be delivered; like the instant emit it is observed as not queued.
        if !local && !publish {
            _ = emit(message)
            return !sendContext.budget.isExhausted
        }
        if queueFull {
            sendContext.budget.exhaust("MaxQueuedMessages", limits.maxQueuedMessages)
            return false
        }
        lastSendID += 1
        let pending = GesPendingMessage(message: message, exact: exact, names: names, id: lastSendID, initializationOutputID: initializationInstance?.registrationID ?? 0)
        let entry = GesDelayedMessage(deadline: now + microseconds, pending: pending, publish: publish, owner: initializationInstance, sender: sender)
        delayed.add(entry)
        idleSinceMicroseconds = nil
        observer?.messageScheduled(message, id: entry.id, deadline: entry.deadline, publish: publish, name: .nothing, period: 0)
        if publish {
            published += 1
            if initializationInstance != nil { initializationPublishes += 1 }
        } else {
            emitted += 1
            if initializationInstance != nil { initializationEmits += 1 }
            observer?.messageEmitted(message, id: entry.id, accepted: true)
        }
        return true
    }

    private func promoteDelayed() {
        guard !delayed.isEmpty else { return }
        let now = elapsedMicroseconds
        while let next = delayed.first, next.deadline <= now {
            // Failed initializations removed their entries already, so every due entry is delivered.
            let entry = delayed.removeFirst()
            if entry.timer != nil {
                promoteTimer(entry, now: now)
                continue
            }
            let local = entry.pending.hasRecipients && admit(entry.pending)
            if entry.publish {
                let attempted = sink != nil
                var accepted = false
                if attempted { do { accepted = try sink!.publish(entry.pending.message) } catch { observer?.runtimeError(runtimeDiagnostic("runtime.publishSinkFailure", error: error)) } }
                observer?.messagePublished(entry.pending.message, id: entry.id, result: .init(localAccepted: local, outboundAttempted: attempted, outboundAccepted: accepted))
            }
        }
    }

    func emit(_ message: GameEventScriptMessage) -> Bool {
        // Pumping already rejects reset, so the hot path skips the guard.
        if pumping { return emitCore(message) }
        callbackDepth += 1
        defer { callbackDepth -= 1 }
        return emitCore(message)
    }

    private func emitCore(_ message: GameEventScriptMessage) -> Bool {
        let id = hasScopeFault ? 0 : enqueue(message, initializationOutput: initializationInstance != nil)
        emitted += 1
        if initializationInstance != nil { initializationEmits += 1 }
        observer?.messageEmitted(message, id: id, accepted: id != 0)
        return id != 0
    }

    func publish(_ message: GameEventScriptMessage) -> GesPublishResult {
        // Pumping already rejects reset, so the hot path skips the guard.
        if pumping { return publishCore(message) }
        callbackDepth += 1
        defer { callbackDepth -= 1 }
        return publishCore(message)
    }

    private func publishCore(_ message: GameEventScriptMessage) -> GesPublishResult {
        if initializationInstance != nil { initializationPublishes += 1 }
        let fault = hasScopeFault
        // A publish owns its ID even without local recipients; the local entry reuses it.
        var id: Int64 = 0
        if !fault {
            lastSendID += 1
            id = lastSendID
        }
        let accepted = !fault && enqueue(message, initializationOutput: initializationInstance != nil, reservedID: id) != 0
        if let instance = initializationInstance {
            if fault {
                published += 1
                let result = GesPublishResult(localAccepted: false, outboundAttempted: false, outboundAccepted: false)
                observer?.messagePublished(message, id: 0, result: result)
                return result
            }
            initializationPublications.append(.init(message: message, id: id, localAccepted: accepted, instance: instance))
            published += 1
            return .init(localAccepted: accepted, outboundAttempted: false, outboundAccepted: false, outboundDeferred: !fault && sink != nil)
        }
        let attempted = !fault && sink != nil
        var outbound = false
        if attempted { do { outbound = try sink!.publish(message) } catch { observer?.runtimeError(runtimeDiagnostic("runtime.publishSinkFailure", error: error)) } }
        let result = GesPublishResult(localAccepted: accepted, outboundAttempted: attempted, outboundAccepted: outbound)
        published += 1
        observer?.messagePublished(message, id: id, result: result)
        return result
    }

    func record(_ value: GesDiagnostic) {
        var value = value
        if value.programName == nil { value.programName = runningProgramName }
        if value.handlerName == nil { value.handlerName = runningName }
        if diagnostic == nil { diagnostic = value }
        if activeHandler != nil { activeHandlerFailed = true }
        if initializationInstance != nil && initializationDiagnostic == nil { initializationDiagnostic = GesStartDiagnostic(value) }
        observer?.runtimeError(value)
    }

    // The program and the signature of the running function call or handler, which diagnostics name.
    private var runningProgramName: String? { call != nil ? call!.programName : activeHandler?.instance?.program.moduleName }

    private var runningName: String? { call != nil ? call!.function.signatureID : activeHandler?.dispatchSignature }

    private func runtimeDiagnostic(_ code: String, error: (any Error)? = nil) -> GesDiagnostic {
        .init(phase: .runtime, code: code, programName: runningProgramName, handlerName: runningName, technicalDetails: error.map { String(describing: $0) })
    }

    private func completeHandler() {
        // A handler that ends inside a transaction block, by a fault or a limit, ends the block without writing it.
        if storage.inBlock { storage.discard() }
        let fault = context.endBoundary(randomBoundary)
        // Only this handler's own failure suppresses the scope diagnostics, not one of an earlier handler or message.
        if !activeHandlerFailed && !context.budget.isExhausted {
            if fault == .boundaryUnderflow { record(runtimeDiagnostic("runtime.randomStackUnderflow")) }
            if fault == .unbalanced { record(runtimeDiagnostic("runtime.randomScopeImbalance")) }
        }
        scriptActive = false
        guard let observer else {
            activeHandler = nil
            return
        }
        let handler = activeHandler
        activeHandler = nil
        if let handler { observer.dispatchCompleted(active!.message, id: active!.id, signatureID: handler.dispatchSignature) }
    }

    // Watchers, the repeats waiting for a pending change request and what a function call holds take places in the queue as well.
    var queueFull: Bool { limits.maxQueuedMessages > 0 && pendingMessageCount + watchers.count + waitingRepeats + heldPlaces >= limits.maxQueuedMessages }

    // The questions of a function call that holds its sends for this host (GesContext).
    func hasRecipient(_ message: GameEventScriptMessage) -> Bool { findRecipients(message).local }

    func hasRoom(_ reserved: Int) -> Bool { limits.maxQueuedMessages <= 0 || pendingMessageCount + watchers.count + waitingRepeats + heldPlaces + reserved < limits.maxQueuedMessages }

    var hasPublishSink: Bool { sink != nil }

    // Enqueues under a fresh send ID, or under the ID a publish reserved. Returns that ID, or 0 when nothing was enqueued.
    private func enqueue(_ message: GameEventScriptMessage, initializationOutput: Bool = false, reservedID: Int64 = 0) -> Int64 {
        let (local, exact, names) = findRecipients(message)
        if !local { return 0 }
        replaceLatest(message.signatureId)
        if queueFull {
            if initializationOutput {
                sendContext.budget.exhaust("MaxQueuedMessages", limits.maxQueuedMessages)
            } else {
                observer?.runtimeLimitReached("MaxQueuedMessages", detail: "Message queue limit reached. Dropped '" + message.name + "'.", limit: limits.maxQueuedMessages)
            }
            return 0
        }
        let id = reservedID != 0 ? reservedID : lastSendID + 1
        guard admit(GesPendingMessage(message: message, exact: exact, names: names, id: id, initializationOutputID: initializationOutput ? (initializationInstance?.registrationID ?? 0) : 0)) else { return 0 }
        idleSinceMicroseconds = nil
        if reservedID == 0 { lastSendID = id }
        return id
    }

    private func registrationID() throws -> Int64 {
        if nextID == .max { throw GesApiError.invalidOperation("Registration IDs exhausted") }
        nextID += 1
        return nextID
    }

    private func order() -> Int64 {
        defer { nextOrder += 1 }
        return nextOrder
    }

    // Registers entries that share their registration and priority, in registration order.
    private func register(_ added: ContiguousArray<GesSubscriptionEntry>) {
        let entry = added[0]
        if added.contains(where: { $0.resolvedArguments != nil }) { anyResolving = true }
        let named = handlers.findOrAdd(entry.signature.name)
        if entry.signature.name == "undeliverable" { undeliverableHandlers = named }
        let key = entry.matchArguments ? entry.signature.signatureId : nil
        var items = named.entries(key)
        // No earlier entry stands between the added ones, because they share their priority and are the newest.
        var target = items.count
        while target > 0 && GesSubscriptionEntry.precedes(entry, items[target - 1]) { target -= 1 }
        items.insert(contentsOf: added, at: target)
        named.set(key, items)
        changeHandlers()
    }

    // Records a change of the registrations or of readiness, which invalidates cached answers of wants.
    private func changeHandlers() { handlerRevision &+= 1 }

    private func removeEntries(_ signature: GesMessageSignature, matchArguments: Bool, where removed: (GesSubscriptionEntry) -> Bool) {
        guard let named = handlers.find(signature.name) else { return }
        let key = matchArguments ? signature.signatureId : nil
        named.set(key, named.entries(key).filter { !removed($0) })
    }

    func isAttached(_ id: Int64) -> Bool { instances[id] != nil }

    func isSubscribed(_ id: Int64) -> Bool { native[id] != nil }

    func detach(_ id: Int64) -> Bool {
        guard let instance = instances.removeValue(forKey: id) else { return false }
        for handler in instance.linked.handlers where handler.signature.name != "initialization" {
            removeEntries(handler.signature, matchArguments: handler.binding.kind == .messageHandler) { $0.instance === instance }
        }
        changeHandlers()
        callbackDepth += 1
        defer { callbackDepth -= 1 }
        detachTimers(instance)
        detachWatchers(instance)
        detachSubscriptions(instance)
        return true
    }

    func unsubscribe(_ id: Int64) -> Bool {
        guard let entry = native.removeValue(forKey: id) else { return false }
        removeEntries(entry.signature, matchArguments: entry.matchArguments) { $0 === entry }
        changeHandlers()
        return true
    }
}

extension GameEventScriptHost {
    /// Initializes the initial load group in Load order without dispatching its emitted messages.
    /// The host becomes ready only if the entire group succeeds; staged outbound publications are then committed.
    /// On failure the host stays unready and initial Program registrations and staged deliveries are discarded.
    /// Repeated non-reentrant calls return the original outcome. A failed start is terminal until `reset()` returns the
    /// host to the loading state.
    ///
    /// - Returns: The retained group initialization result, including runtime failures and limit violations.
    /// - Throws: An API error if startup or pumping is reentered.
    public func start() throws -> GesStartResult {
        guard !pumping, !starting, !storageCallback else { throw GesApiError.invalidOperation("A host cannot be started recursively") }
        if let result = startupResult { return result }
        var totalOpcodes = 0
        var totalProcessed = 0
        var totalEmitted = 0
        var totalPublished = 0
        starting = true
        pumping = true
        defer {
            starting = false
            pumping = false
            updateIdleDuration()
        }
        if let observer {
            for (type, root) in storage.inactiveRootRules() { observer.rootRuleInactive(type, rootName: root) }
        }
        while startupQueue.count > 0 || active != nil {
            let execution = try executeFrameCore(opcodeBudget: Int(Int32.max))
            totalOpcodes += execution.executedOpcodes
            totalProcessed += execution.processedMessages
            totalEmitted += execution.emittedMessages
            totalPublished += execution.publishedMessages
            if execution.state == .runtimeError || execution.state == .runtimeLimitReached {
                let result = GesStartResult(
                    state: execution.state == .runtimeError ? .runtimeError : .runtimeLimitReached,
                    diagnostic: execution.diagnostic ?? initializationFailure?.diagnostic ?? initializationLimitDiagnostic(nil),
                    executedOpcodes: totalOpcodes,
                    processedMessages: totalProcessed,
                    emittedMessages: totalEmitted,
                    publishedMessages: totalPublished
                )
                startupResult = result
                for instance in Array(instances.values) {
                    let prior = instance.startResult
                    instance.startResult = .init(
                        state: result.state,
                        diagnostic: result.diagnostic,
                        executedOpcodes: prior?.executedOpcodes ?? 0,
                        processedMessages: prior?.processedMessages ?? 0,
                        emittedMessages: prior?.emittedMessages ?? 0,
                        publishedMessages: prior?.publishedMessages ?? 0
                    )
                    _ = instance.detach()
                }
                // Discards are reported once: pending initializations, then queued messages, then delayed entries.
                // Observers see copies: a callback that reenters the host never meets a queue in the middle of a change.
                let startupEntries = startupQueue
                startupEntries.reportDiscarded(to: observer)
                startupQueue.clear()
                let queuedEntries = queue
                queuedEntries.reportDiscarded(to: observer)
                queue.clear()
                clearDelayed()
                discardDeferredPublications(startupPublications)
                startupPublications.removeAll(keepingCapacity: true)
                return result
            }
        }
        let result = GesStartResult(state: .ready, executedOpcodes: totalOpcodes, processedMessages: totalProcessed, emittedMessages: totalEmitted, publishedMessages: totalPublished)
        for instance in instances.values where instance.startResult == nil { instance.startResult = .init(state: .ready) }
        startupResult = result
        isReady = true
        changeHandlers()
        let publications = startupPublications
        startupPublications.removeAll(keepingCapacity: true)
        flushPublications(publications)
        return result
    }

    private func completeInitialization() {
        guard let instance = initializationInstance else { return }
        instance.startResult = .init(state: .ready, executedOpcodes: initializationOpcodes, processedMessages: 1, emittedMessages: initializationEmits, publishedMessages: initializationPublishes)
        initializationInstance = nil
        initializationDiagnostic = nil
        let publications = initializationPublications
        initializationPublications.removeAll(keepingCapacity: true)
        if starting { startupPublications.append(contentsOf: publications) } else { flushPublications(publications) }
    }

    private func failInitialization(_ state: GesStartState) {
        guard let instance = initializationInstance else { return }
        instance.startResult = .init(
            state: state,
            diagnostic: initializationDiagnostic?.value ?? initializationLimitDiagnostic(instance),
            executedOpcodes: initializationOpcodes,
            emittedMessages: initializationEmits,
            publishedMessages: initializationPublishes
        )
        initializationFailure = instance.startResult
        _ = instance.detach()
        let publications = initializationPublications
        initializationPublications.removeAll(keepingCapacity: true)
        initializationInstance = nil
        initializationDiagnostic = nil
        active = nil
        // A failure during start fails the whole group, which then discards and reports every entry in one pass.
        if starting {
            startupPublications.append(contentsOf: publications)
            return
        }
        let queuedEntries = queue
        queuedEntries.reportFailedRecipients(discardingOutputsFrom: instance.registrationID, to: observer)
        queue.removeFailedRecipients(discardingOutputsFrom: instance.registrationID)
        removeFailedDelayed()
        discardDeferredPublications(publications)
    }

    // A deferred publication with a local queue entry was reported with that entry; one that only waited for the sink is
    // reported here, in send-ID order, so every send ID of a failed initialization reaches the observer.
    private func discardDeferredPublications(_ publications: [GesDeferredPublication]) {
        guard let observer else { return }
        for publication in publications where !publication.localAccepted { observer.messageDiscarded(id: publication.id) }
    }

    // Removes entries abandoned by a failed initialization. Each is reported in deadline order before the array
    // changes, so a throwing observer cannot leave it inconsistent.
    private func removeFailedDelayed() {
        if let observer { for entry in delayed.inOrder where entry.isAbandoned { observer.messageDiscarded(id: entry.id) } }
        delayed.removeAll { $0.isAbandoned }
    }

    // Discards every delayed entry, reporting each in deadline order.
    private func clearDelayed() {
        if let observer { for entry in delayed.inOrder { observer.messageDiscarded(id: entry.id) } }
        delayed.removeAll()
    }

    private func initializationLimitDiagnostic(_ instance: GesProgramInstance?) -> GesDiagnostic {
        .init(phase: .runtime, code: "runtime.initializationLimitReached", programName: instance?.program.moduleName, handlerName: "initialization()")
    }

    private func flushPublications(_ publications: [GesDeferredPublication]) {
        for publication in publications {
            let attempted = sink != nil
            var accepted = false
            if attempted {
                do { accepted = try sink!.publish(publication.message) } catch {
                    observer?.runtimeError(.init(phase: .runtime, code: "runtime.publishSinkFailure", programName: publication.instance.program.moduleName, handlerName: "initialization()", technicalDetails: String(describing: error)))
                }
            }
            observer?.messagePublished(publication.message, id: publication.id, result: .init(localAccepted: publication.localAccepted, outboundAttempted: attempted, outboundAccepted: accepted))
        }
    }
}

extension GameEventScriptHost {
    /// A snapshot of the pending named timers of all instances, ordered by deadline and then by send order.
    ///
    /// Reading never pumps the host. A timer whose firing waits in or runs from the message queue keeps that firing's
    /// deadline; a repeating timer stays listed while its handlers run. Each read returns a new array.
    public var pendingTimers: [GesTimerInfo] {
        guard !timers.isEmpty else { return [] }
        return timers.values.sorted(by: Self.timerPrecedes).map {
            GesTimerInfo(name: $0.name, deadline: $0.deadline, period: $0.period, messageName: $0.message.name, instance: $0.instance, publish: $0.publish)
        }
    }

    /// Discards all queued, delayed and active work and returns the host to the loading state, keeping its Programs,
    /// instances, registrations and random state.
    ///
    /// The runnable queue, delayed entries and named timers, buffered initialization outputs, a paused handler, the
    /// waiting state and every start result are cleared without individual discard reports; the observer receives one
    /// `hostReset()`. The initialization of each attached instance is queued again in load order under new send IDs, so
    /// a following `start()` runs it as the initial group. Send IDs keep counting and the random generator is neither
    /// reseeded nor rewound. A reset is also allowed after a failed start, which has already detached its Programs.
    /// Unless `keepStorage` is set, every internal store is emptied, the transaction log cleared and transaction ids start
    /// again at 1; the declared store types and the storage limit remain. The idempotency keys of
    /// keyed transactions are forgotten either way.
    ///
    /// - Parameter keepStorage: Whether the internal stores and the transaction log keep their contents.
    /// - Throws: An API error while the host is starting or pumping, or from an observer or publish-sink callback of another
    ///   host operation.
    public func reset(keepStorage: Bool = false) throws {
        guard !pumping, !starting, !executingScript, callbackDepth == 0 else { throw GesApiError.invalidOperation("A host cannot be reset while it is starting or executing.") }
        resetCount += 1
        if !leases.isEmpty && !keepStorage {
            // First, so that the reset also drops what the listeners of the leases cause at the host.
            callbackDepth += 1
            defer { callbackDepth -= 1 }
            releaseStoredLeases()
        }
        if active != nil {
            if scriptActive { vm?.reset() }
            if activeHandler != nil { _ = random.releaseBoundary(randomBoundary) }
        }
        // A paused handler stands in no block. One is open only while a load stages, whose native source calls this; it writes
        // nothing, whether or not the storage stays.
        if storage.inBlock { storage.discard() }
        active = nil
        scriptActive = false
        activeHandler = nil
        initializationInstance = nil
        initializationDiagnostic = nil
        initializationFailure = nil
        initializationPublications.removeAll()
        startupPublications.removeAll()
        queue.reset()
        startupQueue.reset()
        delayed.removeAll()
        clearHeld()
        for timer in timers.values { timer.registered = false }
        timers.removeAll()
        clearWatchers()
        callbackDepth += 1
        do {
            defer { callbackDepth -= 1 }
            try clearSubscriptions()
        }
        reports.removeAll()
        startupResult = nil
        isReady = false
        changeHandlers()
        idleSinceMicroseconds = nil
        callbackDepth += 1
        abandonChanges()
        callbackDepth -= 1
        // Keys live only as long as the work they guard; a reset forgets them with or without the storage.
        storage.keys.clear()
        // Held states may predate the reset; every later read asks its resolver afresh.
        handleCache.clear()
        // The entries the reset empties, which the listeners of their stores hear as removed once the host is loading again.
        var emptied: [(store: GesInternalStore, keys: [GesHandle])] = []
        if !keepStorage {
            for store in storage.listenedOwnStores() { emptied.append((store, (0..<store.count).map { store.key($0) })) }
            storage.clear()
            storage.log.clear()
            vm?.clearHandleCaches()
        }
        // Initialization runs again in load order, which registration IDs follow.
        for instance in instances.values.sorted(by: { $0.registrationID < $1.registrationID }) {
            instance.startResult = nil
            if let entries = instance.initialization, !entries.isEmpty {
                lastSendID += 1
                let message = GameEventScriptMessage(normalizedName: "initialization", arguments: .empty, signatureId: "initialization()", tags: .empty)
                startupQueue.enqueue(GesPendingMessage(message: message, exact: entries, names: [], id: lastSendID, initialization: instance))
            }
        }
        observer?.hostReset()
        for (store, keys) in emptied { callListeners(store, created: [], changed: [], removed: keys) }
    }

    private static func timerPrecedes(_ left: GesNamedTimer, _ right: GesNamedTimer) -> Bool {
        left.deadline != right.deadline ? left.deadline < right.deadline : left.id < right.id
    }

    // The registrations a message captures: those of its signature and its name when one of them takes it, else those of
    // `undeliverable`; `local` tells whether one of them takes it.
    private func findRecipients(_ message: GameEventScriptMessage) -> (local: Bool, exact: ContiguousArray<GesSubscriptionEntry>, names: ContiguousArray<GesSubscriptionEntry>) {
        if let found = handlers.find(message.name) {
            let exact = found.entries(message.signatureId)
            let names = found.names
            if hasMatch(message, exact, names) { return (true, exact, names) }
        }
        guard let undeliverable = undeliverableHandlers, message.name != "undeliverable" else { return (false, [], []) }
        let exact = undeliverable.entries("undeliverable(message)")
        let names = undeliverable.names
        return (hasMatch(message, exact, names), exact, names)
    }

    private func hasMatch(_ message: GameEventScriptMessage, _ exact: ContiguousArray<GesSubscriptionEntry>, _ names: ContiguousArray<GesSubscriptionEntry>) -> Bool {
        exact.contains(where: { $0.matches(message) }) || names.contains(where: { $0.matches(message) })
    }

    func sendNamed(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64, name: GesValue, repeats: Bool) throws(GesRuntimeError) -> Bool {
        if publish { try rejectInternal(message) }
        guard !hasScopeFault, let sender else { return false }
        guard repeats ? microseconds > 0 : microseconds >= 0 else { return false }
        let now = elapsedMicroseconds
        guard now >= 0 && microseconds <= Int64.max - now else { return false }
        if holds { return holdTimer(message, publish: publish, microseconds: microseconds, name: name, repeats: repeats) }
        let key = GesNamedTimer.Key(instance: sender.registrationID, name: name)
        let old = timers[key]
        // A name names either a timer or a deferred send; the new timer replaces a deferred send of the same name.
        let oldWatcher = namedWatchers[key]
        if old == nil && oldWatcher == nil && limits.maxNamedTimers > 0 && namedCount >= limits.maxNamedTimers {
            sendContext.budget.exhaust("MaxNamedTimers", limits.maxNamedTimers)
            return false
        }
        // A replaced firing that still waits gives its queue slot to the new one.
        if !(old?.state == .delayed || old?.state == .runnable) && oldWatcher?.watching != true && queueFull {
            sendContext.budget.exhaust("MaxQueuedMessages", limits.maxQueuedMessages)
            return false
        }
        var exact: ContiguousArray<GesSubscriptionEntry> = []
        var names: ContiguousArray<GesSubscriptionEntry> = []
        var local = false
        if !repeats {
            (local, exact, names) = findRecipients(message)
        }
        if let old { removeTimer(old, report: true) }
        if let oldWatcher { removeWatcher(oldWatcher, report: true) }
        // Like an unnamed delayed emit, a one-shot emit without recipients is never queued; the name stays free.
        if !repeats && !local && !publish {
            _ = emit(message)
            return !sendContext.budget.isExhausted
        }
        let timer = GesNamedTimer(instance: sender, name: name, period: repeats ? microseconds : 0, publish: publish, message: message, owner: initializationInstance)
        timer.registered = true
        timers[key] = timer
        lastSendID += 1
        timer.id = lastSendID
        timer.deadline = now + microseconds
        timer.state = .delayed
        var pending = GesPendingMessage(message: message, exact: exact, names: names, id: timer.id, initializationOutputID: initializationInstance?.registrationID ?? 0)
        pending.timer = timer
        delayed.add(.init(deadline: timer.deadline, pending: pending, publish: publish, owner: initializationInstance, sender: sender, timer: timer))
        idleSinceMicroseconds = nil
        observer?.messageScheduled(message, id: timer.id, deadline: timer.deadline, publish: publish, name: name, period: timer.period)
        if publish {
            published += 1
            if initializationInstance != nil { initializationPublishes += 1 }
        } else {
            emitted += 1
            if initializationInstance != nil { initializationEmits += 1 }
            if !repeats { observer?.messageEmitted(message, id: timer.id, accepted: true) }
        }
        return true
    }

    // Mode 0 cancels one name, mode 1 every named timer and mode 2 also the unnamed delayed sends of the active instance.
    func cancelTimers(mode: Int, name: GesValue?) -> Bool {
        if holds { return holdCancel(mode: mode, name: name) }
        guard let sender else { return false }
        var selected: [GesNamedTimer] = []
        if !timers.isEmpty {
            if mode == 0 {
                if let name, let timer = timers[.init(instance: sender.registrationID, name: name)] { selected.append(timer) }
            } else {
                selected = timers.values.filter { $0.instance === sender }
            }
        }
        let unnamed = mode == 2 && !delayed.isEmpty ? delayed.inOrder.filter { $0.timer == nil && $0.sender === sender } : []
        let watching = collectWatchers(mode: mode, name: name, sender: sender)
        if selected.isEmpty && unnamed.isEmpty && watching.isEmpty { return false }
        // Discards are reported before anything changes: waiting runnable firings in send order, then delayed entries in
        // deadline order. A firing whose handlers already run only loses its name.
        if let observer {
            var runnable: [Int64] = []
            var waiting: [(deadline: Int64, id: Int64)] = []
            for timer in selected {
                if timer.state == .runnable { runnable.append(timer.id) } else if timer.state == .delayed { waiting.append((timer.deadline, timer.id)) }
            }
            for watcher in watching { for pending in watcher.pending { runnable.append(pending.id) } }
            for entry in unnamed { waiting.append((entry.deadline, entry.id)) }
            runnable.sort()
            waiting.sort { $0.deadline != $1.deadline ? $0.deadline < $1.deadline : $0.id < $1.id }
            for id in runnable { observer.messageDiscarded(id: id) }
            for entry in waiting { observer.messageDiscarded(id: entry.id) }
        }
        for timer in selected { removeTimer(timer, report: false) }
        for watcher in watching { removeWatcher(watcher, report: false) }
        for entry in unnamed { delayed.remove(id: entry.id) }
        return true
    }

    // Unregisters a timer and removes its waiting firing, if any.
    private func removeTimer(_ timer: GesNamedTimer, report: Bool) {
        unregisterTimer(timer)
        let removed =
            switch timer.state {
            case .delayed: delayed.remove(id: timer.id)
            case .runnable: queue.remove(id: timer.id)
            case .dispatching: false
            }
        if removed && report { observer?.messageDiscarded(id: timer.id) }
    }

    private func unregisterTimer(_ timer: GesNamedTimer) {
        guard timer.registered else { return }
        timer.registered = false
        timers[timer.key] = nil
    }

    // Promotes one due named firing. A repeating timer snapshots its recipients only now; without one it is armed again at
    // once, as if its handlers had completed.
    private func promoteTimer(_ entry: GesDelayedMessage, now: Int64) {
        let timer = entry.timer!
        var pending = entry.pending
        if timer.repeats {
            let message = timer.message
            let (_, exact, names) = findRecipients(message)
            pending = GesPendingMessage(message: message, exact: exact, names: names, id: timer.id, initializationOutputID: entry.owner?.registrationID ?? 0)
            pending.timer = timer
        }
        let local = pending.hasRecipients
        if local {
            queue.enqueue(pending)
            timer.state = .runnable
            if timer.repeats && !timer.publish { observer?.messageEmitted(timer.message, id: timer.id, accepted: true) }
        } else {
            // A due one-shot firing without a recipient is dropped silently, like an unnamed delayed send.
            if timer.repeats {
                if !timer.publish { observer?.messageDiscarded(id: timer.id) }
            } else {
                unregisterTimer(timer)
            }
        }
        if timer.publish {
            let attempted = sink != nil
            var accepted = false
            if attempted { do { accepted = try sink!.publish(timer.message) } catch { observer?.runtimeError(runtimeDiagnostic("runtime.publishSinkFailure", error: error)) } }
            observer?.messagePublished(timer.message, id: timer.id, result: .init(localAccepted: local, outboundAttempted: attempted, outboundAccepted: accepted))
        }
        if !local && timer.repeats && timer.registered { armTimer(timer, now: now) }
    }

    // Arms a repeating timer for its next firing, one period after now, under a new send ID. No firing is caught up. The
    // waiting firing needs a queue slot; without one the timer ends and the observer learns of the limit, like a dropped
    // emit.
    private func armTimer(_ timer: GesNamedTimer, now: Int64) {
        guard now >= 0 && timer.period <= Int64.max - now else {
            unregisterTimer(timer)
            return
        }
        if queueFull {
            unregisterTimer(timer)
            observer?.runtimeLimitReached("MaxQueuedMessages", detail: "Message queue limit reached. Dropped '" + timer.message.name + "'.", limit: limits.maxQueuedMessages)
            return
        }
        lastSendID += 1
        timer.id = lastSendID
        timer.deadline = now + timer.period
        timer.state = .delayed
        var pending = GesPendingMessage(message: timer.message, exact: [], names: [], id: timer.id)
        pending.timer = timer
        delayed.add(.init(deadline: timer.deadline, pending: pending, publish: timer.publish, owner: timer.owner, sender: timer.instance, timer: timer))
        idleSinceMicroseconds = nil
        observer?.messageScheduled(timer.message, id: timer.id, deadline: timer.deadline, publish: timer.publish, name: timer.name, period: timer.period)
    }

    // A one-shot firing releases its name when its dispatch starts; a repeating one marks itself as running.
    private func startTimerDispatch(_ timer: GesNamedTimer) {
        if timer.repeats { timer.state = .dispatching } else { unregisterTimer(timer) }
    }

    // Arms a repeating timer again once all handlers of its firing completed, unless it was cancelled meanwhile.
    private func completeTimerDispatch(_ timer: GesNamedTimer) {
        if timer.repeats && timer.registered { armTimer(timer, now: elapsedMicroseconds) }
    }

    // Ends the named timers of a detached instance. A waiting repeating firing is discarded unless the instance failed its
    // initialization, whose entries the failure path discards; queued firings and one-shot entries keep their delivery.
    private func detachTimers(_ instance: GesProgramInstance) {
        guard !timers.isEmpty else { return }
        let ended = timers.values.filter { $0.instance === instance }.sorted(by: Self.timerPrecedes)
        let failed = instance.startResult != nil && instance.startResult?.state != .ready
        for timer in ended {
            if timer.repeats && !failed && timer.state == .delayed { removeTimer(timer, report: true) } else { unregisterTimer(timer) }
        }
    }
}

// Messages held until the `resolved` arguments their handlers read are current (specs/HostRuntime.md#resolved-arguments).
extension GameEventScriptHost {
    // The order key of a received message: the source it came from and its route within that source.
    fileprivate struct HeldRoute: Equatable {
        let source: Int64
        let route: Int
    }

    // One held message: its captured plan with the answers received so far, the route it arrived on and the handles
    // whose answers are still pending.
    fileprivate final class HeldMessage {
        var pending: GesPendingMessage
        let route: HeldRoute?
        var waiting: [GesHandle] = []

        init(_ pending: GesPendingMessage, _ route: HeldRoute?) {
            self.pending = pending
            self.route = route
        }
    }

    // Marks the held messages for another ask once a resolver reports arrived answers.
    fileprivate final class HeldWaiter: GesHandleWaiter {
        private weak var host: GameEventScriptHost?

        init(host: GameEventScriptHost) { self.host = host }

        func arrived() { host?.heldArrived = true }
    }

    /// The number of messages held until the state their `resolved` arguments read is current. Held messages count
    /// towards `pendingMessageCount` and the queue limit.
    public var heldMessageCount: Int { heldCount }

    /// Enqueues one externally received message on an ordered route, for local dispatch only
    /// (specs/HostRuntime.md#resolved-arguments).
    ///
    /// A message whose captured handlers mark an argument `resolved` asks the resolvers for current state through
    /// `GesHandleResolver.resolveCurrent(_:waiter:)`; while an answer is pending, the message and every later message of
    /// its route are held outside the queue. This method never invokes the publish sink or pumps the host.
    ///
    /// - Parameters:
    ///   - message: The immutable message to enqueue.
    ///   - source: The host-local number of the connection or party the message came from.
    ///   - route: The order key within the source: messages of one route are dispatched in arrival order.
    ///   - latestReplaces: Whether this message replaces the held messages of the same route and signature that wait for
    ///     state.
    /// - Returns: True when the host accepted the message, queued or held; otherwise false.
    /// - Throws: `GesWireError` with `wire.unresolvedRef` when an argument contains a handle that carries a ref; nothing
    ///   is enqueued.
    @discardableResult public func receive(_ message: GameEventScriptMessage, source: Int64, route: Int, latestReplaces: Bool) throws(GesWireError) -> Bool {
        try Self.rejectRefs(message)
        if !isReady || message.name.isEmpty || message.name == "initialization" { return false }
        heldNextRoute = (HeldRoute(source: source, route: route), latestReplaces)
        defer { heldNextRoute = nil }
        return enqueue(message) != 0
    }

    /// Drops the held messages of one source, for example when its connection closes.
    ///
    /// - Parameter source: The source number passed to `receive(_:source:route:latestReplaces:)`.
    /// - Returns: The number of dropped messages; each is reported through `GesRuntimeObserver.messageDiscarded(id:)`.
    @discardableResult public func discardHeld(source: Int64) -> Int {
        var dropped = 0
        var kept: [(route: HeldRoute, messages: [HeldMessage])] = []
        for entry in heldRoutes {
            if entry.route.source != source {
                kept.append(entry)
                continue
            }
            heldCount -= entry.messages.count
            dropped += entry.messages.count
            operationDepth += 1
            for message in entry.messages { observer?.messageDiscarded(id: message.pending.id) }
            operationDepth -= 1
        }
        if dropped > 0 { heldRoutes = kept }
        return dropped
    }

    // Queues the message, or holds it while an answer for its `resolved` arguments is pending or an earlier message of its
    // route is held. False when the message was dropped.
    fileprivate func admit(_ pending: consuming GesPendingMessage) -> Bool {
        if anyResolving { return admitResolving(pending) }
        queue.enqueue(pending)
        return true
    }

    private func admitResolving(_ pending: GesPendingMessage) -> Bool {
        let next = heldNextRoute
        let routeIndex = next.flatMap { next in heldRoutes.firstIndex { $0.route == next.route } }
        if routeIndex == nil && !pending.hasResolving {
            queue.enqueue(pending)
            return true
        }
        let held = HeldMessage(pending, next?.route)
        operationDepth += 1
        ask(held, initial: true)
        operationDepth -= 1
        if routeIndex == nil && held.waiting.isEmpty {
            queue.enqueue(held.pending)
            return true
        }
        if let next {
            let index: Int
            if let routeIndex {
                index = routeIndex
            } else {
                index = heldRoutes.count
                heldRoutes.append((next.route, []))
            }
            heldRoutes[index].messages.append(held)
        } else {
            heldUnrouted.append(held)
        }
        heldCount += 1
        return true
    }

    // Drops the held messages of the route with the signature a latest-replaces message carries, before the queue limit
    // is checked, so a replacing message also finds room in a full queue.
    fileprivate func replaceLatest(_ signatureId: String) {
        guard let next = heldNextRoute, next.latest, let routeIndex = heldRoutes.firstIndex(where: { $0.route == next.route }) else { return }
        var index = heldRoutes[routeIndex].messages.count - 1
        while index >= 0 {
            let message = heldRoutes[routeIndex].messages[index]
            if message.pending.message.signatureId.utf8.elementsEqual(signatureId.utf8) {
                heldRoutes[routeIndex].messages.remove(at: index)
                heldCount -= 1
                observer?.messageDiscarded(id: message.pending.id)
            }
            index -= 1
        }
        // Resolved messages that waited only for a dropped one go to the queue in their order; an empty route holds nothing
        // back, so the replacing message is admitted as if the route had never held one.
        var released = 0
        while released < heldRoutes[routeIndex].messages.count && heldRoutes[routeIndex].messages[released].waiting.isEmpty {
            heldCount -= 1
            queue.enqueue(heldRoutes[routeIndex].messages[released].pending)
            released += 1
        }
        heldRoutes[routeIndex].messages.removeFirst(released)
        if heldRoutes[routeIndex].messages.isEmpty { heldRoutes.remove(at: routeIndex) }
    }

    // Asks the cache resolvers for the current state of the message's `resolved` arguments, first all of them, later
    // those still pending. A resolver that fails, or answers invalidly, fails its handles in the message's snapshot, so
    // the handlers that mark them are skipped with the failure when the message is dispatched; nothing escapes receive.
    private func ask(_ held: HeldMessage, initial: Bool) {
        heldAsks.removeAll(keepingCapacity: true)
        defer { heldAsks.removeAll(keepingCapacity: true) }
        if initial {
            resolvingEntries.removeAll(keepingCapacity: true)
            defer { resolvingEntries.removeAll(keepingCapacity: true) }
            if !held.pending.collectResolving(into: &resolvingEntries) { return }
            let arguments = held.pending.message.arguments
            for entry in resolvingEntries {
                for position in entry.resolvedArguments! {
                    guard Int(position) < arguments.count, let handle = arguments.valueAt(Int(position)).handleValue else { continue }
                    guard let binding = heldBinding(handle), binding.resolver.authority == .cache, binding.type.hasState else { continue }
                    if heldAsks.contains(where: { GesHandleStateComparer($0.handle) == GesHandleStateComparer(handle) }) { continue }
                    if binding.type.takesId(handle) {
                        heldAsks.append((binding, handle))
                    } else {
                        let snapshot = held.pending.snapshot ?? GesHeldSnapshot()
                        held.pending.snapshot = snapshot
                        snapshot.add(binding, handle, GesHandleStates.missingState)
                    }
                }
            }
        } else {
            for handle in held.waiting { if let binding = heldBinding(handle) { heldAsks.append((binding, handle)) } }
            held.waiting.removeAll()
        }
        if heldAsks.isEmpty { return }
        let snapshot = held.pending.snapshot ?? GesHeldSnapshot()
        held.pending.snapshot = snapshot
        let batch = heldBatch
        for start in heldAsks.indices {
            let binding = heldAsks[start].binding
            // An earlier ask of the list used the binding, so its batch already ran.
            if start > 0 && heldAsks[..<start].contains(where: { $0.binding === binding }) { continue }
            defer { batch.end() }
            for index in start..<heldAsks.count where heldAsks[index].binding === binding {
                let handle = heldAsks[index].handle
                let holding = handleCache.find(binding, handle, 0)
                let call = batch.add(handle, binding.type, Self.projection(binding, handle), 0, heldVersion: holding?.answerVersion ?? .nothing)
                if !initial { call.markRepeated() }
            }
            var failure: GesDiagnostic?
            do {
                try binding.resolver.resolveCurrent(batch, waiter: heldWaiter)
            } catch let fault as any GesFatalRuntimeError {
                failure = fault.diagnostic
            } catch {
                let first = batch[0].handle
                failure = (GesHandleStates.fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The resolver of @\(first.typeName) failed.", first.description, error)).diagnostic
            }
            for index in 0..<batch.count {
                let call = batch[index]
                if let failure {
                    snapshot.fail(binding, call.handle, failure)
                    continue
                }
                if call.answer == .pending {
                    held.waiting.append(call.handle)
                    continue
                }
                do {
                    let holding = handleCache.find(binding, call.handle, 0)
                    let state = try GesHandleStates.check(binding.type, call, modelChecks: modelChecks, held: holding?.state)
                    handleCache.store(binding, call.handle, 0, state, holding)
                    if state.notVisible { context.recordHandleNotVisible(call.handle.description) }
                    snapshot.add(binding, call.handle, state)
                } catch {
                    snapshot.fail(binding, call.handle, Self.diagnostic(error))
                }
            }
        }
    }

    // The diagnostic a failed state resolution carries.
    private static func diagnostic(_ error: any Error) -> GesDiagnostic {
        (error as? any GesFatalRuntimeError)?.diagnostic ?? .init(phase: .runtime, code: GesDiagnosticCodes.runtimeHandleResolveFailed, technicalDetails: String(describing: error))
    }

    private static func projection(_ binding: GesHandleBinding, _ handle: GesHandle) -> GesSchema? { handle.projection.isEmpty ? nil : binding.type.findProjection(handle.projection) }

    private func heldBinding(_ handle: GesHandle) -> GesHandleBinding? { handleResolvers[handle.typeName] }

    // Asks again for the answers still pending once a resolver reported arrivals, and queues every held message whose
    // answers are complete and that no earlier message of its route waits ahead of.
    fileprivate func releaseHeld() {
        heldArrived = false
        if heldCount == 0 { return }
        if !heldRoutes.isEmpty {
            for index in heldRoutes.indices { heldRoutes[index].messages = release(heldRoutes[index].messages, ordered: true) }
            heldRoutes.removeAll { $0.messages.isEmpty }
        }
        if !heldUnrouted.isEmpty { heldUnrouted = release(heldUnrouted, ordered: false) }
    }

    private func release(_ held: [HeldMessage], ordered: Bool) -> [HeldMessage] {
        var kept: [HeldMessage] = []
        for message in held {
            let blocked = ordered && !kept.isEmpty
            if !blocked && !message.waiting.isEmpty { ask(message, initial: false) }
            if !blocked && message.waiting.isEmpty {
                heldCount -= 1
                queue.enqueue(message.pending)
                continue
            }
            kept.append(message)
        }
        return kept
    }

    fileprivate func clearHeld() {
        heldRoutes.removeAll()
        heldUnrouted.removeAll()
        heldCount = 0
        heldArrived = false
    }

    // The position of the handler's first `resolved` argument that is missing or failed, so the dispatch is skipped, with
    // the failure; -1 when every one is present. Authoritative resolvers answer here, once per message: the answers and
    // failures join the message's snapshot, so every handler of the message sees the same.
    fileprivate func skippedArgument(_ handler: GesSubscriptionEntry) -> (argument: Int, failure: GesDiagnostic?) {
        guard let positions = handler.resolvedArguments else { return (-1, nil) }
        let arguments = active!.message.arguments
        for position in positions {
            guard Int(position) < arguments.count, let handle = arguments.valueAt(Int(position)).handleValue else { continue }
            let snapshot = active!.snapshot ?? GesHeldSnapshot()
            active!.snapshot = snapshot
            if let found = snapshot.find(handle) {
                if found.missing { return (Int(position), found.failure) }
                continue
            }
            guard let binding = heldBinding(handle) else { return (Int(position), nil) }
            if !binding.type.hasState { continue }
            let state: GesHandleState
            do {
                let holding = handleCache.find(binding, handle, 0)
                state = try GesHandleStates.resolve(binding, heldCall, handle, Self.projection(binding, handle), 0, modelChecks: modelChecks, held: holding)
                handleCache.store(binding, handle, 0, state, holding)
            } catch {
                let failure = Self.diagnostic(error)
                snapshot.fail(binding, handle, failure)
                return (Int(position), failure)
            }
            if state.notVisible { context.recordHandleNotVisible(handle.description) }
            snapshot.add(binding, handle, state)
            if state.state.isNothing { return (Int(position), nil) }
        }
        return (-1, nil)
    }

    // Skips the handler: a failed `resolved` argument records its failure for the handler first.
    fileprivate func skipDispatch(_ handler: GesSubscriptionEntry, argument: Int, failure: GesDiagnostic?) {
        if var failure {
            failure.programName = handler.instance?.program.moduleName
            failure.handlerName = handler.dispatchSignature
            record(failure)
        }
        skippedDispatchCount += 1
        observer?.dispatchSkipped(active!.message, id: active!.id, signatureID: handler.dispatchSignature, argument: argument)
    }
}

// Deferred sends: `emit|publish on [every] CONDITION of X` (specs/HostRuntime.md#deferred-sends).
extension GameEventScriptHost {
    var namedCount: Int { timers.count + namedWatchers.count }

    func watch(_ message: GameEventScriptMessage, publish: Bool, condition: GesWatchCondition, every: Bool, name: GesValue?, key: GesHandle?, typeName: String, boundIndex: Int) throws(GesRuntimeError) -> Bool {
        if publish { try rejectInternal(message) }
        guard !hasScopeFault, let sender else { return false }
        let givenName = typeName
        let outcome = condition.rawValue >= GesWatchCondition.success.rawValue
        let transaction = typeName == GesHandleType.transactionTypeName
        if outcome != transaction || transaction && key == nil || every && (outcome || name == nil) { return false }
        var typeName = typeName
        var projection = key?.projection ?? ""
        if !transaction && key == nil {
            // The store form names a projection as `X(:P)`.
            guard let view = Self.splitView(typeName) else { return false }
            (typeName, projection) = view
        }
        let store = transaction ? nil : storage.store(typeName)
        // A type the host neither owns nor caches through a route never fires, so its watch reports false and registers nothing.
        let cached = !transaction && store == nil ? storage.routed(typeName) : nil
        if !transaction && store == nil && cached == nil { return false }
        let type = store?.type ?? cached?.type
        let mode: GesWatchMode =
            transaction
            ? .transaction
            : key == nil
                ? .store
                : type!.part != nil && !key!.hasPart
                    ? .parts
                    : .entry
        // A cached type fires only from the owner's pushes, so the host must hold a subscription that covers the watch
        // (specs/HostRuntime.md#subscriptions).
        var shared: String?
        if let cached {
            // With several views the watch is of the view its projection reads, and only this view's changes fire it.
            if try Self.hasViews(cached) {
                guard let view = try Self.readView(cached, projection) else { return false }
                shared = view
            }
            if !subscriptionCovers(cached, mode, key, shared), !(self.holds && heldSubscriptionCovers(cached, mode, key, shared)), try !Self.routeSubscribesStore(cached.route, typeName, shared ?? "") { return false }
        }

        // Only a filtered projection changes what fires; an unfiltered one sees every entry.
        var view: GesSchema?
        if !projection.isEmpty {
            guard !transaction, mode != .parts, let found = type!.findProjection(projection) else { return false }
            if found.declaration.isFiltered { view = found }
        }

        var members: Set<GesHandle>?
        var member = false
        if let view {
            if mode == .store {
                // The members at watch start, from the entries the store lists; a store that lists none cannot be watched.
                guard let listed = storeMembers(typeName, view) else { return false }
                members = listed
            } else {
                member = inView(typeName, view, key!) == true
            }
        }

        // What already holds: a transaction's outcome, an absent entry's removal, a present entry's creation.
        var holds = false
        if transaction {
            guard key!.id.kind == .integer else { return false }
            // A pending transaction waits for its owner's answer; a settled one fires at once or never.
            if let held = storage.findCallTransaction(key!.id.asInteger) {
                holds = !held.isPending && Self.outcomeHolds(condition, held.reason, 0)
                if !holds && !held.isPending { return false }
            } else if let reason = storage.log.outcome(key!.id.asInteger) {
                holds = Self.outcomeHolds(condition, reason, storage.log.conflicts(key!.id.asInteger))
                if !holds { return false }
            } else if !storage.log.isPending(key!.id.asInteger) {
                return false
            }
        } else if view != nil && mode == .entry && store != nil {
            holds = condition == .removal ? !member : condition == .creation && member
        } else if mode == .entry, let store {
            let present: Bool?
            if store.source == nil {
                present = storage.holdsEntry(store, key!)
            } else {
                do {
                    present = try readingMachine?.sourceHolds(key!)
                } catch let fault as any GesFatalRuntimeError {
                    throw GesRuntimeError(diagnostic: fault.diagnostic)
                } catch {
                    throw GesHandleStates.fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The source of @\(key!.typeName) failed.", key!.description, error)
                }
            }
            if let present { holds = condition == .removal ? !present : condition == .creation && present }
        }

        if self.holds {
            return holdWatch(message, publish: publish, condition: condition, every: every, name: name, key: key, typeName: givenName, boundIndex: boundIndex, holds: holds, isEntry: mode == .entry)
        }

        var oldTimer: GesNamedTimer?
        var oldWatcher: GesWatcher?
        if let name {
            let nameKey = GesNamedTimer.Key(instance: sender.registrationID, name: name)
            oldTimer = timers[nameKey]
            oldWatcher = namedWatchers[nameKey]
            if oldTimer == nil && oldWatcher == nil && limits.maxNamedTimers > 0 && namedCount >= limits.maxNamedTimers {
                sendContext.budget.exhaust("MaxNamedTimers", limits.maxNamedTimers)
                return false
            }
        }

        // A replaced send that still waits gives its slot to the new one.
        let freesSlot = oldTimer?.state == .delayed || oldTimer?.state == .runnable || oldWatcher?.watching == true
        if !freesSlot && queueFull {
            sendContext.budget.exhaust("MaxQueuedMessages", limits.maxQueuedMessages)
            return false
        }

        if let oldTimer { removeTimer(oldTimer, report: true) }
        if let oldWatcher { removeWatcher(oldWatcher, report: true) }
        let added = GesWatcher(
            instance: sender,
            name: name,
            publish: publish,
            message: message,
            owner: initializationInstance,
            condition: condition,
            every: every,
            mode: mode,
            typeName: typeName,
            key: key,
            boundIndex: boundIndex,
            store: store,
            view: view,
            sharedView: shared,
            projection: shared == nil ? "" : projection
        )
        added.watching = true
        added.member = member
        added.members = members
        if let name {
            added.registered = true
            namedWatchers[.init(instance: sender.registrationID, name: name)] = added
        }
        watchers.append(added)
        if let store {
            store.watchers += 1
            notifyWatches(store)
        }
        if publish {
            published += 1
            if initializationInstance != nil { initializationPublishes += 1 }
        } else {
            emitted += 1
            if initializationInstance != nil { initializationEmits += 1 }
        }

        if holds { fire(added, key!, removal: condition == .removal) }
        return true
    }

    // Hands each listener the entries the latest commit or reported batch created, changed and removed in its store, in
    // application order, before any send fires (specs/HostRuntime.md#store-listeners). The listeners of one store hear the
    // same lists in registration order. A fatal error ends the running handler, as a native publish's fault does, and the
    // store's later listeners are not called; any other error is reported to the observer and the next listener still hears
    // the lists.
    private func notifyListeners() {
        let events = storage.events
        var heard: [GesInternalStore] = []
        for start in events.indices {
            let store = events[start].store
            guard !store.listeners.isEmpty, !heard.contains(where: { $0 === store }) else { continue }
            heard.append(store)
            var created: [GesHandle] = []
            var changed: [GesHandle] = []
            var removed: [GesHandle] = []
            for index in start..<events.count where events[index].store === store {
                switch events[index].kind {
                case .insert: created.append(events[index].key)
                case .remove: removed.append(events[index].key)
                case .change: changed.append(events[index].key)
                }
            }
            callListeners(store, created: created, changed: changed, removed: removed)
        }
    }

    // Calls the listeners of one store with the same lists, in registration order.
    private func callListeners(_ store: GesInternalStore, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) {
        callbackDepth += 1
        defer { callbackDepth -= 1 }
        for listener in store.listeners {
            do {
                try listener.storeChanged(store.type.name, created: created, changed: changed, removed: removed)
            } catch let fault as any GesFatalRuntimeError {
                if runsScript {
                    if pendingFault == nil { pendingFault = GesRuntimeError(diagnostic: fault.diagnostic) }
                } else {
                    observer?.runtimeError(fault.diagnostic)
                }
                return
            } catch {
                observer?.runtimeError(runtimeDiagnostic(GesDiagnosticCodes.runtimeStoreListenerFailure, error: error))
            }
        }
    }

    // Fires the deferred sends that watch the entries the latest commit changed: sends in setup order, entries in key order.
    func fireStoreWatchers() {
        if !storage.events.isEmpty {
            notifyListeners()
            if !leases.isEmpty { endLeases() }
        }
        if watchers.isEmpty {
            storage.events.removeAll(keepingCapacity: true)
            return
        }
        if storage.events.count > 1 { storage.events.sort { GesHandle.compare($0.key, $1.key) < 0 } }
        firingWatchers.removeAll(keepingCapacity: true)
        firingWatchers.append(contentsOf: watchers)
        for position in firingWatchers.indices {
            let watcher = firingWatchers[position]
            guard let store = watcher.store else { continue }
            var index = 0
            while index < storage.events.count && watcher.watching {
                let change = storage.events[index]
                index += 1
                if change.store !== store || !Self.matches(watcher, change.key) { continue }
                if let view = watcher.view {
                    fireView(watcher, store.type.name, view, change.key, change.kind == .remove, change.kind == .insert)
                    continue
                }
                let removal = change.kind == .remove
                let fires: Bool =
                    switch watcher.condition {
                    case .change: !removal
                    case .creation: change.kind == .insert
                    default: removal
                    }
                // Watching one entry, `every change` ends with the entry; `every removal` fires once more and ends.
                if fires {
                    fire(watcher, change.key, removal: removal)
                } else if removal && watcher.every && watcher.mode == .entry && watcher.condition == .change {
                    endWatching(watcher)
                }
            }
        }
        firingWatchers.removeAll(keepingCapacity: true)
        storage.events.removeAll(keepingCapacity: true)
    }

    // Fires the deferred sends that watch a cache with the changes the embedding reported of it: sends in setup order,
    // entries in key order, like the commits of an owned store (specs/HostRuntime.md#subscriptions).
    fileprivate func fireCacheWatchers(_ changes: [GesHandleChange]) {
        if watchers.isEmpty { return }
        var ordered = changes.filter { storage.store($0.handle.typeName) == nil }
        if ordered.count > 1 { ordered.sort { GesHandle.compare($0.handle, $1.handle) < 0 } }
        firingWatchers.removeAll(keepingCapacity: true)
        firingWatchers.append(contentsOf: watchers)
        for position in firingWatchers.indices {
            let watcher = firingWatchers[position]
            if watcher.store != nil || watcher.mode == .transaction { continue }
            var index = 0
            while index < ordered.count && watcher.watching {
                let change = ordered[index]
                index += 1
                if change.handle.typeName != watcher.typeName || !Self.matches(watcher, change.handle) { continue }
                if let shared = watcher.sharedView, !GesText.scalarEqual(change.projection, shared) { continue }
                let removal = change.kind == .removed
                if let view = watcher.view {
                    fireView(watcher, watcher.typeName, view, change.handle, removal, change.kind == .created)
                    continue
                }
                let fires: Bool =
                    switch watcher.condition {
                    case .change: !removal
                    case .creation: change.kind == .created
                    default: removal
                    }
                if fires {
                    fire(watcher, watcher.projection.isEmpty ? change.handle : change.handle.withView(.nothing, watcher.projection), removal: removal)
                } else if removal && watcher.every && watcher.mode == .entry && watcher.condition == .change {
                    endWatching(watcher)
                }
            }
        }
        firingWatchers.removeAll(keepingCapacity: true)
    }

    // Through a filtered projection an entry enters the view with a creation, leaves it with a removal and changes while it
    // stays a member (specs/HostRuntime.md#deferred-sends). An entry whose state the source hides keeps its membership. A
    // cache's membership follows what the cache applied; an eviction reports nothing, so a creation always enters afresh.
    private func fireView(_ watcher: GesWatcher, _ typeName: String, _ view: GesSchema, _ key: GesHandle, _ removed: Bool, _ created: Bool) {
        let was = !created && (watcher.members.map { $0.contains(key) } ?? watcher.member)
        let now: Bool
        if removed {
            now = false
        } else if let known = inView(typeName, view, key) {
            now = known
        } else {
            return
        }
        if !was && !now { return }
        if watcher.members != nil {
            if now { watcher.members!.insert(key) } else { watcher.members!.remove(key) }
        } else {
            watcher.member = now
        }

        let fires: Bool =
            switch watcher.condition {
            case .change: was && now
            case .creation: !was
            default: !now
            }
        let bound = key.withView(.nothing, view.name)
        if fires {
            fire(watcher, bound, removal: !now)
        } else if !now && watcher.every && watcher.mode == .entry && watcher.condition == .change {
            endWatching(watcher)
        }
    }

    // Whether an entry passes a filtered projection's rules with its current state: nil when the source hides it or fails,
    // which a runtime error reports. A cache answers from what it holds; an entry it does not hold is no member and is not
    // requested. A resolver with several views answers the projection itself.
    private func inView(_ typeName: String, _ view: GesSchema, _ key: GesHandle) -> Bool? {
        guard let binding = readBinding(typeName) else { return nil }
        do {
            let read = key.withView(.nothing, binding.hasViews ? view.name : "")
            if binding.resolver.authority == .cache, try binding.resolver.contains(read) == false { return false }
            let state = try GesHandleStates.resolve(binding, watchResolveCall, read, binding.hasViews ? view : nil, 0, modelChecks: modelChecks)
            if state.notVisible { return nil }
            return try !state.state.isNothing && (binding.hasViews || !GesSchemaValues.project(view.declaration, state.state).isNothing)
        } catch let fault as any GesFatalRuntimeError {
            watchFault(fault)
            return nil
        } catch {
            record(
                GesDiagnostic(
                    phase: .runtime,
                    code: GesDiagnosticCodes.runtimeHandleResolveFailed,
                    message: "The state of \(key) could not be checked against :\(view.name).",
                    technicalDetails: String(describing: error)
                )
            )
            return nil
        }
    }

    // What answers the reads of a type: for a function call that changed one of its entries the entries as it left them.
    private func readBinding(_ typeName: String) -> GesHandleBinding? { storage.inCall ? storage.store(typeName)?.stagedBinding ?? handleResolvers[typeName] : handleResolvers[typeName] }

    // The entries of a store that pass a filtered projection's rules; nil when the store cannot list its entries.
    private func storeMembers(_ typeName: String, _ view: GesSchema) -> Set<GesHandle>? {
        guard let binding = readBinding(typeName) else { return nil }
        let handles: [GesHandle]
        do {
            guard let listed = try GesHandleStates.handles(binding, nil, projection: view.name) else { return nil }
            handles = listed
        } catch {
            // The listing wraps every resolver error into a fatal fault.
            if let fault = error as? any GesFatalRuntimeError { watchFault(fault) }
            return nil
        }
        var members = Set<GesHandle>()
        for handle in handles where inView(typeName, view, handle) == true { members.insert(handle.withView(.nothing, "")) }
        return members
    }

    // A fatal fault while a watch's membership is derived fails the running handler as it would a read; outside a handler,
    // such as while reported changes apply, it reaches the observer.
    private func watchFault(_ fault: any GesFatalRuntimeError) {
        if runsScript {
            if pendingFault == nil { pendingFault = GesRuntimeError(diagnostic: fault.diagnostic) }
        } else {
            observer?.runtimeError(fault.diagnostic)
        }
    }

    // Re-derives the membership of the filtered watches of a cached type that an accepted subscription covers, from what the
    // cache holds after the initial state arrived; it fires nothing (specs/HostRuntime.md#subscriptions).
    func reseedCacheViews(_ target: GesSubscriptionTarget) {
        if watchers.isEmpty { return }
        firingWatchers.removeAll(keepingCapacity: true)
        firingWatchers.append(contentsOf: watchers)
        for position in firingWatchers.indices {
            let watcher = firingWatchers[position]
            guard watcher.watching, watcher.store == nil, let view = watcher.view, watcher.typeName == target.typeName else { continue }
            if let shared = watcher.sharedView, let routed = storage.routed(target.typeName), !GesText.scalarEqual(Self.targetView(target, routed.type), shared) { continue }
            if watcher.mode == .store {
                if target.kind == .store, let listed = storeMembers(watcher.typeName, view) { watcher.members = listed }
            } else if watcher.mode == .entry, Self.covers(target, watcher.key!), let known = inView(watcher.typeName, view, watcher.key!) {
                watcher.member = known
            }
        }
        firingWatchers.removeAll(keepingCapacity: true)
    }

    // A parked transaction is a failure with conflicts (specs/Language.md#parked-conflicts).
    private static func outcomeHolds(_ condition: GesWatchCondition, _ reason: GesTransactionReason, _ conflicts: Int) -> Bool {
        switch condition {
        case .success: reason == .none
        case .failure: reason != .none
        case .conflict: reason == .conflict && conflicts > 0
        case .result: true
        default: false
        }
    }

    // Fires or ends the deferred sends that wait for a pending transaction the owner settled, in setup order.
    func fireTransactionWatchers(_ id: Int64, _ reason: GesTransactionReason, _ conflicts: Int) {
        if watchers.isEmpty { return }
        firingWatchers.removeAll(keepingCapacity: true)
        for watcher in watchers where watcher.mode == .transaction && watcher.key!.id.asInteger == id { firingWatchers.append(watcher) }
        for position in firingWatchers.indices {
            let watcher = firingWatchers[position]
            if !watcher.watching { continue }
            if Self.outcomeHolds(watcher.condition, reason, conflicts) { fire(watcher, watcher.key!, removal: false) } else { endWatching(watcher) }
        }
        firingWatchers.removeAll(keepingCapacity: true)
    }

    private static func matches(_ watcher: GesWatcher, _ key: GesHandle) -> Bool {
        switch watcher.mode {
        case .store: true
        case .parts: key.hasPart && GesHandle.keyEquals(key.id, watcher.key!.id)
        default: GesHandle.compare(key, watcher.key!) == 0
        }
    }

    // Queues one firing for the entry that met the condition, unless one for that entry still waits.
    private func fire(_ watcher: GesWatcher, _ key: GesHandle, removal: Bool) {
        if watcher.pending.contains(where: { GesHandle.compare($0.key, key) == 0 }) {
            endAfterFiring(watcher, removal: removal)
            return
        }

        var message = watcher.message
        if watcher.boundIndex >= 0 {
            var values = message.arguments.values
            values[watcher.boundIndex] = .handle(key)
            message = GameEventScriptMessage(
                normalizedName: message.name,
                arguments: GesMessageArguments(normalizedNames: message.arguments.signatureLabels, values: values),
                signatureId: message.signatureId,
                tags: message.checkedTags
            )
            if watcher.publish && storage.isInternal(key.typeName) {
                // A publication would carry an internal handle out of the host: the firing is dropped and reported.
                record(
                    GesDiagnostic(
                        phase: .runtime,
                        code: GesDiagnosticCodes.runtimeInternalHandleOutbound,
                        message: message.name + " holds a handle of an internal type, which never leaves the host.",
                        programName: runningProgramName,
                        handlerName: runningName,
                        technicalDetails: message.name
                    )
                )
                endAfterFiring(watcher, removal: removal)
                return
            }
        }

        // The firing takes the slot the watching send held; a send that goes on watching needs one more.
        if watcher.every && !(removal && watcher.mode == .entry) && queueFull {
            endWatching(watcher)
            observer?.runtimeLimitReached("MaxQueuedMessages", detail: "Message queue limit reached. Dropped '" + message.name + "'.", limit: limits.maxQueuedMessages)
            return
        }

        let (_, exact, names) = findRecipients(message)
        lastSendID += 1
        let id = lastSendID
        var firing = GesPendingMessage(message: message, exact: exact, names: names, id: id, initializationOutputID: watcher.owner?.registrationID ?? 0)
        firing.watcher = watcher
        let localAccepted = firing.hasRecipients
        endAfterFiring(watcher, removal: removal)
        if localAccepted {
            queue.enqueue(firing)
            watcher.pending.append((key, id))
            idleSinceMicroseconds = nil
            if !watcher.publish { observer?.messageEmitted(message, id: id, accepted: false) }
        } else if !watcher.watching {
            unregisterWatcher(watcher)
        }

        guard watcher.publish else { return }
        let attempted = sink != nil
        var accepted = false
        if attempted { do { accepted = try sink!.publish(message) } catch { observer?.runtimeError(runtimeDiagnostic("runtime.publishSinkFailure", error: error)) } }
        observer?.messagePublished(message, id: id, result: .init(localAccepted: localAccepted, outboundAttempted: attempted, outboundAccepted: accepted))
    }

    // A send without `every` is done once it fired; one watching an entry also ends with the entry's removal.
    private func endAfterFiring(_ watcher: GesWatcher, removal: Bool) {
        if !watcher.every || removal && watcher.mode == .entry { endWatching(watcher) }
    }

    // Stops watching; the name stays registered while a firing waits, so that `cancel` can still take it back.
    private func endWatching(_ watcher: GesWatcher) {
        guard watcher.watching else { return }
        watcher.watching = false
        if let index = watchers.firstIndex(where: { $0 === watcher }) { watchers.remove(at: index) }
        if let store = watcher.store {
            store.watchers -= 1
            notifyWatches(store)
        }
        if watcher.pending.isEmpty { unregisterWatcher(watcher) }
    }

    // Ends a send and removes its waiting firings.
    private func removeWatcher(_ watcher: GesWatcher, report: Bool) {
        endWatching(watcher)
        unregisterWatcher(watcher)
        for pending in watcher.pending where queue.remove(id: pending.id) && report { observer?.messageDiscarded(id: pending.id) }
        watcher.pending.removeAll()
    }

    private func unregisterWatcher(_ watcher: GesWatcher) {
        guard watcher.registered else { return }
        watcher.registered = false
        namedWatchers[.init(instance: watcher.instance.registrationID, name: watcher.name!)] = nil
    }

    // A firing leaves the waiting list when its dispatch starts; the last one of a send that no longer watches frees the name.
    private func startWatchDispatch(_ watcher: GesWatcher, _ id: Int64) {
        if let index = watcher.pending.firstIndex(where: { $0.id == id }) { watcher.pending.remove(at: index) }
        if !watcher.watching && watcher.pending.isEmpty { unregisterWatcher(watcher) }
    }

    // The deferred sends a cancel takes: one name, every named send, or with mode 2 also the unnamed ones of the instance.
    private func collectWatchers(mode: Int, name: GesValue?, sender: GesProgramInstance) -> [GesWatcher] {
        if mode == 0 {
            if let name, let watcher = namedWatchers[.init(instance: sender.registrationID, name: name)] { return [watcher] }
            return []
        }
        var result = namedWatchers.values.filter { $0.instance === sender }
        if mode == 2 { result += watchers.filter { $0.name == nil && $0.instance === sender } }
        return result
    }

    // A detached instance's sends stop watching and lose their names; firings already queued keep their delivery.
    private func detachWatchers(_ instance: GesProgramInstance) {
        for watcher in watchers where watcher.instance === instance { endWatching(watcher) }
        for watcher in namedWatchers.values where watcher.instance === instance { unregisterWatcher(watcher) }
    }

    private func clearWatchers() {
        for watcher in watchers {
            watcher.watching = false
            guard let store = watcher.store, store.watchers > 0 else { continue }
            store.watchers = 0
            notifyWatches(store)
        }
        watchers.removeAll()
        for watcher in namedWatchers.values { watcher.registered = false }
        namedWatchers.removeAll()
        storage.events.removeAll()
    }
}

extension GameEventScriptHost {
    /// Reports one batch of changes a native source made to its objects (specs/HostRuntime.md#sources): the next
    /// `executeFrame`, between messages, forgets the states the host read of these entries and fires the deferred sends
    /// that watch them, once for the whole batch, as for one committed transaction. It writes no transaction log entry.
    /// A source reports only changes it made itself, never those it took through `GesHandleSource.commit(_:)`; an empty
    /// batch fires nothing. For a type the host caches through a change route, the embedding reports the changes a network
    /// connection applied to the cache (specs/HostRuntime.md#subscriptions); they fire only the deferred sends that watch the
    /// cache.
    ///
    /// - Parameter changes: The changes; versions, refs and projections of their handles are ignored. The host copies them.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when a change names a type the host neither reads from a native source
    ///   nor caches through a change route.
    public func reportChanges(_ changes: [GesHandleChange]) throws(GesApiError) {
        if changes.isEmpty { return }
        var batch: [GesHandleChange] = []
        batch.reserveCapacity(changes.count)
        for change in changes {
            let handle = change.handle
            let store = storage.store(handle.typeName)
            guard store?.source != nil || (store == nil && storage.routed(handle.typeName) != nil) else {
                throw GesApiError.invalidArgument("The handle type \(handle.typeName) has neither a native source nor a change route in this host.")
            }
            let key = handle.hasVersion || !handle.ref.isNothing || !handle.projection.isEmpty ? handle.withView(.nothing, "") : handle
            batch.append(GesHandleChange(kind: change.kind, handle: key, projection: change.projection))
        }
        reports.append((batch, nil))
    }

    /// Returns whether a deferred send of this host watches the store of a handle type now, or a subscription holds it
    /// (specs/HostRuntime.md#subscriptions).
    ///
    /// - Parameter typeName: The handle type name without `@`.
    /// - Returns: Whether a send watches or a subscription holds the type, one of its entries or the parts of one root.
    public func isWatched(_ typeName: String) -> Bool {
        guard let store = storage.store(typeName) else { return false }
        return store.watchers > 0 || store.subscriptions > 0
    }

    /// Returns the entries of a handle type that deferred sends of this host watch or subscriptions hold now, so a native
    /// source reports only those (`GesHandleResolver.watchesChanged(_:)`).
    ///
    /// - Parameter typeName: The handle type name without `@`.
    /// - Returns: The watched or subscribed entries and the roots whose parts are watched or subscribed, distinct and in key
    ///   order; empty when nothing is watched or subscribed, and nil when a send watches or a subscription holds the whole
    ///   store.
    public func watchedHandles(_ typeName: String) -> [GesHandle]? {
        guard let store = storage.store(typeName), store.watchers > 0 || store.subscriptions > 0 else { return [] }
        var handles: [GesHandle] = []
        if store.watchers > 0 {
            for watcher in watchers where watcher.watching && watcher.store === store {
                guard let key = watcher.key else { return nil }
                handles.append(key.hasVersion || !key.ref.isNothing || !key.projection.isEmpty ? key.withView(.nothing, "") : key)
            }
        }
        if store.subscriptions > 0 {
            for target in ownedSubscriptions.keys where target.typeName == typeName {
                guard let handle = target.handle else { return nil }
                handles.append(handle)
            }
        }
        handles.sort { GesHandle.compare($0, $1) < 0 }
        // Sorted, equal keys are neighbours.
        var kept = 0
        for index in handles.indices where kept == 0 || GesHandle.compare(handles[kept - 1], handles[index]) != 0 {
            handles[kept] = handles[index]
            kept += 1
        }
        handles.removeLast(handles.count - kept)
        return handles
    }

    // Makes a registered source the type's source in a new host: the host's storage, a writable source with its shadow, an
    // authoritative resolver with a read-only shadow that binds watchers and reports, or a cache without a store.
    func addSource(_ binding: GesHandleBinding) {
        let type = binding.type
        switch binding.kind {
        case .storage:
            handleResolvers[type.name] = GesHandleBinding(type: type, resolver: storage.declareExternal(type, nil, true), kind: .storage)
            return
        case .writable:
            _ = storage.declareExternal(type, binding.resolver, true)
        case .resolver:
            if type.hasState && binding.resolver.authority == .authoritative { _ = storage.declareExternal(type, binding.resolver, false) }
        }
        handleResolvers[type.name] = binding
    }

    // Queues an accepted subscription behind the reported batches, so that they still fire against the membership they changed.
    func queueAcceptance(_ target: GesSubscriptionTarget) {
        if !watchers.isEmpty { reports.append((nil, target)) }
    }

    // Applies the reported batches; each fires its watchers once.
    fileprivate func applyReports() {
        let batches = reports
        reports.removeAll()
        for report in batches {
            guard let batch = report.changes else {
                // An acceptance takes the membership after the changes reported before it.
                reseedCacheViews(report.accepted!)
                continue
            }
            var cached = false
            for change in batch {
                guard let store = storage.store(change.handle.typeName) else {
                    // A change of a cache forgets the read state and fires the sends that watch the cache.
                    vm?.forgetHandleState(change.handle, -1, change.kind != .changed)
                    cached = true
                    continue
                }
                store.reported = true
                vm?.forgetHandleState(change.handle, -1, change.kind != .changed)
                if !store.recordsEvents { continue }
                let kind: GesStoreEventKind =
                    switch change.kind {
                    case .created: .insert
                    case .removed: .remove
                    case .changed: .change
                    }
                storage.events.append(.init(store: store, key: change.handle, kind: kind))
            }
            fireStoreWatchers()
            if cached { fireCacheWatchers(batch) }
        }
    }

    // Tells a native source that its watched entries changed. A fatal error ends the running handler, as a native
    // publish's fault does; any other error is reported to the observer.
    func notifyWatches(_ store: GesInternalStore) {
        guard let source = store.source else { return }
        do {
            try source.watchesChanged(self)
        } catch let fault as any GesFatalRuntimeError {
            if runsScript {
                if pendingFault == nil { pendingFault = GesRuntimeError(diagnostic: fault.diagnostic) }
            } else {
                observer?.runtimeError(fault.diagnostic)
            }
        } catch {
            let symbol = "@" + store.type.name
            observer?.runtimeError(GesHandleStates.fault(GesDiagnosticCodes.runtimeHandleResolveFailed, "The source of \(symbol) failed when its watches changed.", symbol, error).diagnostic)
        }
    }
}
