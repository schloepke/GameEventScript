// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Mutable single-caller configuration. Each build creates an independent Host and private random stream.
public final class GesHostBuilder {
    private var profiler: (any GesProfiler)?

    /// Sets optional synchronous opcode instrumentation. Returns this builder. The factory is shared across builds;
    /// callbacks must not reenter a host and access across hosts must be serialized by the caller.
    @discardableResult public func withProfiler(_ value: any GesProfiler) -> Self {
        profiler = value
        return self
    }

    private var clock: (any GesClock)?

    /// Borrows a monotonic microsecond clock for subsequently built hosts. Returns this builder.
    @discardableResult public func withClock(_ clock: any GesClock) -> Self {
        self.clock = clock
        return self
    }

    private var wallClock: (any GesWallClock)?

    /// Sets the wall clock that `:host.now()` reads in subsequently built hosts, instead of the system's. The clock may jump and go
    /// back; each host reads it at most once per logical message, serially. Returns this builder.
    @discardableResult public func withWallClock(_ clock: any GesWallClock) -> Self {
        wallClock = clock
        return self
    }

    private var seed: Int64?
    private var sequence: [Double] = []
    private var limits = GesRuntimeLimits()
    private var observer: (any GesRuntimeObserver)?
    private var extensions: (any GesExtensionRegistry)?
    private var externalTypes: (any GesExternalTypeRegistry)?
    private var sink: (any GesPublishSink)?

    /// Creates a builder with default limits and no native registries, observer or publish sink.
    public init() {}

    /// Selects deterministic seeding and clears any configured start sequence. Returns this builder.
    @discardableResult public func withRandomSeed(_ value: Int64) -> Self {
        seed = value
        sequence = []
        return self
    }

    /// Mixes nonempty entropy into a deterministic seed and clears the start sequence. Returns this builder.
    ///
    /// - Throws: An API error for empty entropy.
    @discardableResult public func withRandomEntropy(_ bytes: [UInt8]) throws -> Self {
        seed = try GesRandomGenerator.seedFromEntropy(bytes)
        sequence = []
        return self
    }

    /// Copies initial draws, then uses a private PRNG seeded by `fallbackSeed` or fresh entropy. Returns this builder.
    @discardableResult public func withRandomSequence(_ values: [Double], fallbackSeed: Int64? = nil) -> Self {
        sequence = values
        seed = fallbackSeed
        return self
    }

    /// Sets host execution and resource limits. Returns this builder.
    @discardableResult public func withRuntimeLimits(_ value: GesRuntimeLimits) -> Self {
        limits = value
        return self
    }

    /// Sets the synchronous observer for emissions, dispatch and failures. Returns this builder.
    @discardableResult public func withRuntimeObserver(_ value: any GesRuntimeObserver) -> Self {
        observer = value
        return self
    }

    /// Sets the runtime extension resolver used while linking Programs. Returns this builder.
    @discardableResult public func withExtensionRegistry(_ value: any GesExtensionRegistry) -> Self {
        extensions = value
        return self
    }

    /// Sets the runtime external-constructor resolver. Returns this builder.
    @discardableResult public func withExternalTypeRegistry(_ value: any GesExternalTypeRegistry) -> Self {
        externalTypes = value
        return self
    }

    /// Sets the optional synchronous outbound publish sink. Returns this builder.
    @discardableResult public func withPublishSink(_ value: any GesPublishSink) -> Self {
        sink = value
        return self
    }

    /// Registers the resolver that reads the state of one handle type's objects (specs/HostRuntime.md#sources). An
    /// authoritative resolver, such as store files read through `GesStore` or an engine's state, is a read-only source:
    /// the host owns the type, and scripts read it but cannot change it. A cache resolver reads another side's objects
    /// (`GesHandleResolver.authority`). Loading compares the type's hash with each Program that names it. Returns this
    /// builder.
    ///
    /// - Parameters:
    ///   - resolver: The resolver. It is shared by every host this builder builds afterwards.
    ///   - type: The handle type, from a schema set.
    /// - Throws: An invalid-argument API error when the type is named `Transaction` or `Conflict`, which the host owns,
    ///   or already has a source: a resolver, the host's storage or a native source; or when the resolver is a cache of a
    ///   type with a store listener.
    @discardableResult public func withHandleResolver(_ resolver: any GesHandleResolver, for type: GesHandleType) throws -> Self {
        try addSource(GesHandleBinding(type: type, resolver: resolver, kind: .resolver))
    }

    /// Makes the host's own storage the source of an external handle type (specs/HostRuntime.md#sources): the host owns
    /// the type, its transaction blocks change it as they change internal stores, its entries count against the storage
    /// limit and `GameEventScriptHost.reset(keepStorage:)` clears them unless it keeps storage. When it also keeps the
    /// root of an attached type or of a keyed type with an `on remove` rule, the entries follow their root
    /// (specs/HostRuntime.md#entries-and-their-root).
    /// Returns this builder.
    ///
    /// - Parameter type: The external handle type, from a schema set.
    /// - Throws: An invalid-argument API error when the type is internal, has no state, uses an external digest as its
    ///   version, is named `Transaction` or `Conflict` or already has a source.
    @discardableResult public func withHandleStorage(_ type: GesHandleType) throws -> Self {
        if type.isInternal { throw GesApiError.invalidArgument("An internal handle type is stored by the Programs that declare it.") }
        if !type.hasState { throw GesApiError.invalidArgument("The host stores only handle types with a state.") }
        if type.version == .sha1 || type.version == .sha256 {
            throw GesApiError.invalidArgument("The host's storage keeps revisions or content hashes, not external digests.")
        }
        return try addSource(GesHandleBinding(type: type, resolver: GesHandleStoragePlaceholder(), kind: .storage))
    }

    /// Registers a writable native source of an external handle type (specs/HostRuntime.md#sources): the host owns the
    /// type, reads it through the source and passes it what its transaction blocks commit. Returns this builder.
    ///
    /// - Parameters:
    ///   - source: The source. It is shared by every host this builder builds afterwards.
    ///   - type: The external handle type, from a schema set.
    /// - Throws: An invalid-argument API error when the type is internal, has no state, is named `Transaction` or
    ///   `Conflict` or already has a source, or when the source is not authoritative.
    @discardableResult public func withHandleSource(_ source: any GesHandleSource, for type: GesHandleType) throws -> Self {
        if type.isInternal { throw GesApiError.invalidArgument("An internal handle type is stored by the Programs that declare it.") }
        if !type.hasState { throw GesApiError.invalidArgument("A writable source needs a handle type with a state.") }
        if source.authority != .authoritative { throw GesApiError.invalidArgument("A writable source reads the objects themselves.") }
        return try addSource(GesHandleBinding(type: type, resolver: source, kind: .writable))
    }

    private var leases: [GesLeases] = []

    /// Registers leases at the host that owns the leased type (specs/HostRuntime.md#leases-in-a-host): their
    /// ``GesLeases/type`` becomes a read-only source that scripts read and watch, the host rejects a change request against
    /// another session's lease with `GesTransactionReason.leased` before its validators, compensates no entry under a lease, and
    /// ends the leases on entries it removes. A server end or connection may share them, in any order. Returns this builder.
    ///
    /// - Parameter leases: The leases. They are shared by every host this builder builds afterwards and used from the host's
    ///   serial path.
    /// - Throws: An invalid-argument API error when the lease type already has a source, or a change route in this builder.
    @discardableResult public func withLeases(_ leases: GesLeases) throws -> Self {
        _ = try addSource(GesHandleBinding(type: leases.type, resolver: leases.hostResolver, kind: .resolver))
        self.leases.append(leases)
        return self
    }

    private func hasLeases(_ typeName: String) -> Bool { leases.contains { $0.type.name == typeName } }

    // The registered sources in registration order, so every host declares their stores in the same order.
    private var handleSources: [GesHandleBinding] = []

    private func addSource(_ binding: GesHandleBinding) throws -> Self {
        let name = binding.type.name
        if name == GesHandleType.transactionTypeName {
            throw GesApiError.invalidArgument("The handle type Transaction belongs to the host's transaction log.")
        }
        if name == GesHandleType.conflictTypeName { throw GesApiError.invalidArgument("The handle type Conflict belongs to the host's parked conflicts.") }
        if handleSources.contains(where: { $0.type.name == name }) { throw GesApiError.invalidArgument("The handle type \(name) already has a source.") }
        if changeRoutes.contains(where: { $0.type.name == name }) && Self.owned(binding) {
            throw GesApiError.invalidArgument("The handle type \(name) has a change route, so another host owns it.")
        }
        if storeListeners[name] != nil && !Self.owned(binding) {
            throw GesApiError.invalidArgument("The handle type \(name) has a store listener, so this host owns it.")
        }
        handleSources.append(binding)
        return self
    }

    // Whether a binding makes this host the type's owner: its storage, a writable source or an authoritative resolver.
    private static func owned(_ binding: GesHandleBinding) -> Bool { binding.kind != .resolver || binding.resolver.authority == .authoritative }

    private var changeRoutes: [(type: GesHandleType, route: any GesChangeRoute)] = []

    /// Registers the route to the owner of an external handle type that another host owns
    /// (specs/HostRuntime.md#change-requests): a transaction block that changes the type sends its operations through the
    /// route as one change request instead of being rejected with `GesTransactionReason.notOwned`. Returns this builder.
    ///
    /// - Parameters:
    ///   - route: The route. It is shared by every host this builder builds afterwards.
    ///   - type: The external handle type with a state, from a schema set.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type is internal, named `Transaction` or `Conflict` or has no state, when
    ///   this builder already gave it an owned source (its storage, a writable source or an authoritative resolver; a cache
    ///   resolver may serve it), when it has a store listener, or when it already has a route.
    @discardableResult public func withChangeRoute(_ route: any GesChangeRoute, for type: GesHandleType) throws(GesApiError) -> Self {
        if type.isInternal { throw .invalidArgument("An internal handle type is stored by the Programs that declare it.") }
        if type.name == GesHandleType.transactionTypeName { throw .invalidArgument("The handle type Transaction belongs to the host's transaction log.") }
        if type.name == GesHandleType.conflictTypeName { throw .invalidArgument("The handle type Conflict belongs to the host's parked conflicts.") }
        if !type.hasState { throw .invalidArgument("A change route needs a handle type with a state.") }
        if let binding = handleSources.first(where: { $0.type.name == type.name }), Self.owned(binding) {
            throw .invalidArgument("The handle type \(type.name) has an owned source in this builder.")
        }
        if storeListeners[type.name] != nil { throw .invalidArgument("The handle type \(type.name) has a store listener, so this host owns it.") }
        if changeRoutes.contains(where: { $0.type.name == type.name }) { throw .invalidArgument("The handle type \(type.name) already has a change route.") }
        changeRoutes.append((type, route))
        return self
    }

    private var storeListeners: [String: [any GesStoreListener]] = [:]

    /// Registers a native listener of a handle type the hosts this builder builds own
    /// (specs/HostRuntime.md#store-listeners): it hears the entries each commit that changed the type and each batch its
    /// native source reports created, changed and removed, and a reset without the storage reports the entries it empties as
    /// removed. A type may have several listeners, which the host calls in registration order with the same lists. An internal
    /// type has no source here yet; its Programs declare it when they load. Returns this builder.
    ///
    /// - Parameters:
    ///   - listener: The listener. It is shared by every host this builder builds afterwards.
    ///   - typeName: The handle type name without `@`.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type is named `Transaction` or has a change route or a cache
    ///   resolver in this builder, or the listener is already registered for the type.
    @discardableResult public func withStoreListener(_ listener: any GesStoreListener, for typeName: String) throws(GesApiError) -> Self {
        if typeName == GesHandleType.transactionTypeName { throw .invalidArgument("The handle type Transaction belongs to the host's transaction log.") }
        if changeRoutes.contains(where: { $0.type.name == typeName }) || handleSources.contains(where: { $0.type.name == typeName && !Self.owned($0) }) {
            throw .invalidArgument("The handle type \(typeName) is owned by another host.")
        }
        if storeListeners[typeName]?.contains(where: { $0 === listener }) == true {
            throw .invalidArgument("The listener is already registered for the handle type \(typeName).")
        }
        storeListeners[typeName, default: []].append(listener)
        return self
    }

    private var commitWriter: (any GesCommitWriter)?
    private var keepsTexts = true

    /// Registers the native code that writes each commit of a host's own storage before it counts
    /// (specs/HostRuntime.md#commit-writer): the host calls it once per transaction that changes entries of
    /// ``withHandleStorage(_:)`` types, after every check, and an error rejects the transaction. A host without such a type
    /// never calls it. Returns this builder.
    ///
    /// - Parameters:
    ///   - writer: The writer. It is shared by every host this builder builds afterwards.
    ///   - keepsTexts: Whether ``GesStorageCommit/printStores(_:format:)`` and ``GesStorageCommit/printStoresUtf8(_:format:)`` keep
    ///     the printed text of each entry, so that the next print formats only the entries changed since. The texts take about the
    ///     memory of the document, and none without a print. With false each print formats every entry; the printed text is the same.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when this builder already has a commit writer.
    @discardableResult public func withCommitWriter(_ writer: any GesCommitWriter, keepsTexts: Bool = true) throws(GesApiError) -> Self {
        if commitWriter != nil { throw .invalidArgument("The builder already has a commit writer.") }
        commitWriter = writer
        self.keepsTexts = keepsTexts
        return self
    }

    private var changeValidators: [String: any GesChangeValidator] = [:]
    private var changeParticipants: [String: any GesChangeParticipant] = [:]
    private var changeTimeout: Int64 = 0

    /// Registers the native check of change requests for a handle type this builder already gave an owned source: its
    /// storage, a writable source or an authoritative resolver (specs/HostRuntime.md#change-requests). Returns this builder.
    ///
    /// - Parameters:
    ///   - validator: The validator. It is shared by every host this builder builds afterwards.
    ///   - typeName: The handle type name without `@`.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type has no owned source in this builder, is served by
    ///   leases or already has a validator.
    @discardableResult public func withChangeValidator(_ validator: any GesChangeValidator, for typeName: String) throws(GesApiError) -> Self {
        guard let binding = handleSources.first(where: { $0.type.name == typeName }), binding.type.hasState,
            binding.kind != .resolver || binding.resolver.authority == .authoritative
        else { throw .invalidArgument("The handle type \(typeName) has no owned source in this builder.") }
        if hasLeases(typeName) { throw .invalidArgument("The leases of \(typeName) decide its requests themselves.") }
        if changeValidators[typeName] != nil { throw .invalidArgument("The handle type \(typeName) already has a change validator.") }
        changeValidators[typeName] = validator
        return self
    }

    /// Registers the participant that decides the change requests for a handle type this builder already reads through a
    /// read-only authoritative resolver (specs/HostRuntime.md#change-requests). Returns this builder.
    ///
    /// - Parameters:
    ///   - participant: The participant. It is shared by every host this builder builds afterwards.
    ///   - typeName: The handle type name without `@`.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type has no read-only authoritative resolver with a state in
    ///   this builder, is served by leases or already has a participant.
    @discardableResult public func withChangeParticipant(_ participant: any GesChangeParticipant, for typeName: String) throws(GesApiError) -> Self {
        guard let binding = handleSources.first(where: { $0.type.name == typeName }), binding.kind == .resolver, binding.type.hasState,
            binding.resolver.authority == .authoritative
        else { throw .invalidArgument("The handle type \(typeName) has no read-only authoritative resolver in this builder.") }
        if hasLeases(typeName) { throw .invalidArgument("The leases of \(typeName) decide its requests themselves.") }
        if changeParticipants[typeName] != nil { throw .invalidArgument("The handle type \(typeName) already has a change participant.") }
        changeParticipants[typeName] = participant
        return self
    }

    /// Sets how long a change request may wait for its participant's answer before it is rejected with
    /// `GesTransactionReason.unreachable` (specs/HostRuntime.md#change-requests). Returns this builder.
    ///
    /// - Parameter microseconds: The time in microseconds of the host's clock; 0 or less waits without a deadline, the
    ///   default.
    @discardableResult public func withChangeRequestTimeout(_ microseconds: Int64) -> Self {
        changeTimeout = max(0, microseconds)
        return self
    }

    private var storageLimit: Int64 = 0
    private var modelChecks = false
    private var handleCacheLimit = GesHandleCache.defaultLimit

    /// Sets how many handle states subsequently built hosts hold across handlers (specs/HostRuntime.md#state-cache): the
    /// first read of an object in a handler passes the version of a held state to its resolver, which may answer that it is
    /// unchanged. Beyond the limit the least recently used states go; a running or paused handler keeps the ones it read.
    /// Returns this builder.
    ///
    /// - Parameter entries: The most states, 1024 by default; 0 holds none.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `entries` is negative.
    @discardableResult public func withHandleCacheLimit(_ entries: Int) throws(GesApiError) -> Self {
        if entries < 0 { throw .invalidArgument("The handle cache limit is not negative.") }
        handleCacheLimit = entries
        return self
    }

    /// Sets whether subsequently built hosts check the model answers of resolvers (`GesHandleResolveCall.setState(_:version:)`
    /// with a `GesModel`) like Record answers, against the schema rules, instead of trusting them
    /// (specs/HostRuntime.md#model-answers). Off by default; turn it on while testing a resolver. Returns this builder.
    @discardableResult public func withModelChecks(_ enabled: Bool = true) -> Self {
        modelChecks = enabled
        return self
    }

    /// Sets the storage limit of subsequently built hosts: the logical bytes all internal stores may hold together
    /// (specs/HostRuntime.md#storage); 0 or less means no limit, the default. Returns this builder.
    @discardableResult public func withStorageLimit(_ bytes: Int64) -> Self {
        storageLimit = bytes
        return self
    }

    private var storeDocumentLimits = GesDocumentLimits.stores

    /// Sets how large a store document subsequently built hosts load and print (specs/HostRuntime.md#store-document-limits); a
    /// print the host could not load back is refused. ``GesDocumentLimits/stores`` by default. Returns this builder.
    @discardableResult public func withStoreDocumentLimits(_ limits: GesDocumentLimits) -> Self {
        storeDocumentLimits = limits
        return self
    }

    private var conflictTextLimit = GesStorage.defaultConflictTextLimit

    /// Sets the most UTF-8 bytes of one printed value of a parked conflict in subsequently built hosts
    /// (specs/HostRuntime.md#parked-conflicts): a conflict whose current, proposed or base value prints longer rejects its
    /// change request with `GesTransactionReason.ownerLimit` instead of parking it. Returns this builder.
    ///
    /// - Parameter bytes: The limit in UTF-8 bytes; 4096 by default.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `bytes` is less than 1.
    @discardableResult public func withConflictTextLimit(_ bytes: Int) throws(GesApiError) -> Self {
        if bytes < 1 { throw .invalidArgument("The conflict text limit is at least 1 byte.") }
        conflictTextLimit = bytes
        return self
    }

    private var compensationWindow: Int64 = 0

    /// Sets how long subsequently built hosts keep the before-images of the change requests they apply as owner, so that a
    /// writer can have them compensated (specs/HostRuntime.md#compensation), and how long a writer remembers a request it
    /// settled as unreachable, so that a late acceptance is compensated. Returns this builder.
    ///
    /// - Parameter microseconds: The window in microseconds of the host's clock; 0 or less, the default, keeps nothing.
    @discardableResult public func withCompensationWindow(_ microseconds: Int64) -> Self {
        compensationWindow = max(0, microseconds)
        return self
    }

    private var idempotencyWindow = GesIdempotencyKeys.defaultWindow

    /// Sets how long subsequently built hosts keep the first result of a keyed transaction
    /// (specs/HostRuntime.md#idempotency-keys): a repeat of the key within the window does nothing and reports that result.
    /// Returns this builder.
    ///
    /// - Parameter microseconds: The window in microseconds of the host's clock, 60 seconds by default; 0 or less turns
    ///   keys off.
    @discardableResult public func withIdempotencyWindow(_ microseconds: Int64) -> Self {
        idempotencyWindow = max(0, microseconds)
        return self
    }

    /// Creates an independent loading host without executing initialization. Load all initial Programs, then call
    /// `start()`.
    ///
    /// - Throws: An API error for invalid host configuration.
    public func build() throws -> GameEventScriptHost {
        let host = try GameEventScriptHost(
            seed: seed,
            sequence: sequence,
            limits: limits,
            observer: observer,
            extensions: extensions,
            externalTypes: externalTypes,
            publishSink: sink,
            clock: clock,
            profiler: profiler,
            handleCacheLimit: handleCacheLimit
        )
        for binding in handleSources { host.addSource(binding) }
        if !storeListeners.isEmpty { host.storage.setListeners(storeListeners) }
        if let commitWriter { host.storage.setCommitWriter(commitWriter, keepsTexts: keepsTexts) }
        host.storage.limit = storageLimit
        host.storage.documentLimits = storeDocumentLimits
        host.modelChecks = modelChecks
        if let wallClock { host.wallClock = wallClock }
        host.storage.conflictTextLimit = conflictTextLimit
        host.storage.keys.window = idempotencyWindow
        for item in changeRoutes { host.storage.addRoute(item.type, item.route) }
        host.changeValidators = changeValidators
        host.changeParticipants = changeParticipants
        host.changeTimeout = changeTimeout
        host.compensationImages.window = compensationWindow
        host.attachLeases(leases)
        return host
    }
}

// Stands for the host's storage in a builder; each built host binds the type to its own store instead.
private struct GesHandleStoragePlaceholder: GesHandleResolver {
    func resolve(_ call: GesHandleResolveCall) throws {}
}
