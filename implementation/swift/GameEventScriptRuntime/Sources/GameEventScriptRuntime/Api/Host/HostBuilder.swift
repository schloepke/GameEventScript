// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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

    private var seed: Int64?
    private var sequence: [Double] = []
    private var limits = GesRuntimeLimits()
    private var observer: (any GesRuntimeObserver)?
    private var extensions: (any GesExtensionRegistry)?
    private var externalTypes: (any GesExternalTypeRegistry)?
    private var sink: (any GesPublishSink)?
    private var handleResolvers: [String: GesHandleBinding]?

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

    /// Registers the resolver that reads the state of one handle type's objects, replacing an earlier one for the same
    /// type name. Loading compares the type's hash with each Program that names it. Returns this builder. A type named
    /// `Transaction` belongs to the host's transaction log; `build()` then throws an invalid-argument API error.
    ///
    /// - Parameters:
    ///   - resolver: The resolver. It is shared by every host this builder builds afterwards.
    ///   - type: The handle type, from a schema set.
    @discardableResult public func withHandleResolver(_ resolver: any GesHandleResolver, for type: GesHandleType) -> Self {
        if handleResolvers == nil { handleResolvers = [:] }
        handleResolvers![type.name] = GesHandleBinding(type: type, resolver: resolver)
        return self
    }

    private var storageLimit: Int64 = 0

    /// Sets the storage limit of subsequently built hosts: the logical bytes all internal stores may hold together
    /// (specs/HostRuntime.md#storage); 0 or less means no limit, the default. Returns this builder.
    @discardableResult public func withStorageLimit(_ bytes: Int64) -> Self {
        storageLimit = bytes
        return self
    }

    /// Creates an independent loading host without executing initialization. Load all initial Programs, then call
    /// `start()`.
    ///
    /// - Throws: An API error for invalid host configuration, such as a resolver for a handle type named `Transaction`.
    public func build() throws -> GameEventScriptHost {
        if handleResolvers?[GesHandleType.transactionTypeName] != nil {
            throw GesApiError.invalidArgument("The handle type Transaction belongs to the host's transaction log.")
        }
        let host = try GameEventScriptHost(seed: seed, sequence: sequence, limits: limits, observer: observer, extensions: extensions, externalTypes: externalTypes, publishSink: sink, clock: clock, profiler: profiler)
        for (name, binding) in handleResolvers ?? [:] { host.handleResolvers[name] = binding }
        host.storage.limit = storageLimit
        return host
    }
}
