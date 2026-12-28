// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// Configures and creates independent serial <see cref="GameEventScriptHost"/> instances.
/// </summary>
public sealed class GesHostBuilder
{
    private long? _randomSeed;
    private long? _randomEntropySeed;
    private double[]? _randomSequence;
    private long? _randomSequenceFallbackSeed;
    private IGesRuntimeObserver? _observer;
    private IGesProfiler? _profiler;

    /// <summary>Configures optional synchronous opcode instrumentation for subsequently built hosts.</summary>
    /// <param name="profiler">Factory for independent per-instance instrumentation. Callbacks must not throw or reenter a host.</param>
    /// <returns>This builder. The factory is shared; access across hosts must be serialized by the caller.</returns>
    public GesHostBuilder WithProfiler(IGesProfiler profiler)
    {
        _profiler = profiler ?? throw new ArgumentNullException(nameof(profiler));
        return this;
    }

    private IGesExtensionRegistry _extensionRegistry = GesEmptyExtensionRegistry.Instance;
    private IGesExternalTypeRegistry _externalTypeRegistry = GesEmptyExternalTypeRegistry.Instance;
    private GesRuntimeLimits _limits = GesRuntimeLimits.Default;
    private IGesPublishSink? _publishSink;

    private IGesClock? _clock;

    /// <summary>Configures the monotonic time source borrowed by subsequently built hosts.</summary>
    /// <param name="clock">A serially accessed clock which never moves backwards.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithClock(IGesClock clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        return this;
    }

    private IGesWallClock? _wallClock;

    /// <summary>Configures the wall clock that <c>:host.now()</c> reads in subsequently built hosts, instead of the system's.</summary>
    /// <param name="clock">A serially accessed clock; it may jump and go back, and each host reads it at most once per logical message.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithWallClock(IGesWallClock clock)
    {
        _wallClock = clock ?? throw new ArgumentNullException(nameof(clock));
        return this;
    }

    /// <summary>Configures the deterministic seed used to create this host's private random generator.</summary>
    /// <param name="seed">The complete signed 64-bit seed.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithRandomSeed(long seed)
    {
        _randomSeed = seed;
        _randomEntropySeed = null;
        _randomSequence = null;
        _randomSequenceFallbackSeed = null;
        return this;
    }

    /// <summary>Configures this host's deterministic seed by folding <paramref name="entropy"/> through the portable entropy-mixing function, and clears any prior seed or sequence.</summary>
    /// <param name="entropy">A non-empty read-only span of entropy bytes. Supply at least eight bytes for a full-entropy seed.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentException"><paramref name="entropy"/> is empty.</exception>
    public GesHostBuilder WithRandomEntropy(ReadOnlySpan<byte> entropy)
    {
        _randomEntropySeed = GesRandomGenerator.SeedFromEntropy(entropy);
        _randomSeed = null;
        _randomSequence = null;
        _randomSequenceFallbackSeed = null;
        return this;
    }

    /// <summary>Configures a copied start sequence followed by a non-deterministically seeded private generator.</summary>
    /// <param name="values">Values consumed before the private fallback generator is used.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithRandomSequence(IReadOnlyList<double> values)
        => WithRandomSequence(values, null);

    /// <summary>Configures a copied start sequence followed by a deterministically seeded private generator.</summary>
    /// <param name="values">Values consumed before the private fallback generator is used.</param>
    /// <param name="fallbackSeed">The fallback generator seed.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithRandomSequence(IReadOnlyList<double> values, long fallbackSeed)
        => WithRandomSequence(values, (long?)fallbackSeed);

    private GesHostBuilder WithRandomSequence(IReadOnlyList<double> values, long? fallbackSeed)
    {
        _ = values ?? throw new ArgumentNullException(nameof(values));
        _randomSequence = new double[values.Count];
        for (var index = 0; index < values.Count; index++) _randomSequence[index] = values[index];
        _randomSequenceFallbackSeed = fallbackSeed;
        _randomSeed = null;
        _randomEntropySeed = null;
        return this;
    }

    /// <summary>
    /// Configures the synchronous observer used for runtime events and diagnostics.
    /// </summary>
    /// <param name="observer">The observer. Its callbacks must not throw and must not recursively pump the host.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithRuntimeObserver(IGesRuntimeObserver observer)
    {
        _observer = observer ?? throw new ArgumentNullException(nameof(observer));
        return this;
    }

    /// <summary>
    /// Configures the single synchronous outbound sink used by <c>Publish</c>.
    /// </summary>
    /// <param name="publishSink">The outbound handoff point. Network and asynchronous delivery remain outside the portable Core.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithPublishSink(IGesPublishSink publishSink)
    {
        _publishSink = publishSink ?? throw new ArgumentNullException(nameof(publishSink));
        return this;
    }

    /// <summary>
    /// Configures the extension functions resolved while programs are linked by <see cref="GameEventScriptHost.Load"/>.
    /// </summary>
    /// <param name="registry">The host runtime extension registry.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithExtensionRegistry(IGesExtensionRegistry registry)
    {
        _extensionRegistry = registry ?? throw new ArgumentNullException(nameof(registry));
        return this;
    }

    /// <summary>
    /// Configures the external-type constructors resolved while programs are linked.
    /// </summary>
    /// <param name="registry">The host runtime external-type registry.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithExternalTypeRegistry(IGesExternalTypeRegistry registry)
    {
        _externalTypeRegistry = registry ?? throw new ArgumentNullException(nameof(registry));
        return this;
    }

    private Dictionary<string, GesHandleBinding>? _handleResolvers;

    /// <summary>
    /// Registers the resolver that reads the state of one handle type's objects (specs/HostRuntime.md#sources). An
    /// authoritative resolver, such as store files read through <see cref="GesStore"/> or an engine's state, is a
    /// read-only source: the host owns the type, and scripts read it but cannot change it. A cache resolver reads another
    /// side's objects (<see cref="IGesHandleResolver.Authority"/>). Loading compares the type's hash with each Program
    /// that names it.
    /// </summary>
    /// <param name="type">The handle type, from a schema set.</param>
    /// <param name="resolver">The resolver. It is shared by every host this builder builds afterwards.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="resolver"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type is named <c>Transaction</c> or <c>Conflict</c>, which the host owns, or
    /// already has a source: a resolver, the host's storage or a native source; or the resolver is a cache of a type with a
    /// store listener.</exception>
    public GesHostBuilder WithHandleResolver(GesHandleType type, IGesHandleResolver resolver)
    {
        if (resolver is null) throw new ArgumentNullException(nameof(resolver));
        return AddSource(type, new GesHandleBinding(type ?? throw new ArgumentNullException(nameof(type)), resolver));
    }

    /// <summary>
    /// Makes the host's own storage the source of an external handle type (specs/HostRuntime.md#sources): the host owns
    /// the type, its transaction blocks change it as they change internal stores, its entries count against the storage
    /// limit and <see cref="GameEventScriptHost.Reset"/> clears them. When it also keeps the root of an attached type or
    /// of a keyed type with an <c>on remove</c> rule, the entries follow their root (specs/HostRuntime.md#entries-and-their-root).
    /// </summary>
    /// <param name="type">The external handle type, from a schema set.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type is internal, named <c>Transaction</c> or <c>Conflict</c>, or already has a source.</exception>
    public GesHostBuilder WithHandleStorage(GesHandleType type)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (type.IsInternal) throw new ArgumentException("An internal handle type is stored by the Programs that declare it.", nameof(type));
        if (!type.HasState) throw new ArgumentException("The host stores only handle types with a state.", nameof(type));
        if (type.Version is GesHandleVersionKind.Sha1 or GesHandleVersionKind.Sha256)
            throw new ArgumentException("The host's storage keeps revisions or content hashes, not external digests.", nameof(type));
        return AddSource(type, new GesHandleBinding(type, null!, GesHandleSourceKind.Storage));
    }

    /// <summary>
    /// Registers a writable native source of an external handle type (specs/HostRuntime.md#sources): the host owns the
    /// type, reads it through the source and passes it what its transaction blocks commit.
    /// </summary>
    /// <param name="type">The external handle type, from a schema set.</param>
    /// <param name="source">The source. It is shared by every host this builder builds afterwards.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type is internal, named <c>Transaction</c> or <c>Conflict</c>, or already has a source, or the
    /// source is not authoritative.</exception>
    public GesHostBuilder WithHandleSource(GesHandleType type, IGesHandleSource source)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (source is null) throw new ArgumentNullException(nameof(source));
        if (type.IsInternal) throw new ArgumentException("An internal handle type is stored by the Programs that declare it.", nameof(type));
        if (!type.HasState) throw new ArgumentException("A writable source needs a handle type with a state.", nameof(type));
        if (source.Authority != GesHandleAuthority.Authoritative) throw new ArgumentException("A writable source reads the objects themselves.", nameof(source));
        return AddSource(type, new GesHandleBinding(type, source, GesHandleSourceKind.Writable));
    }

    private List<GesLeases>? _leases;

    /// <summary>
    /// Registers leases at the host that owns the leased type (specs/HostRuntime.md#leases-in-a-host): their
    /// <see cref="GesLeases.Type"/> becomes a read-only source that scripts read and watch, the host rejects a change request
    /// against another session's lease with <see cref="GesTransactionReason.Leased"/> before its validators, compensates no entry
    /// under a lease, and ends the leases on entries it removes. A server end or connection may share them, in any order.
    /// </summary>
    /// <param name="leases">
    /// The leases. They are shared by every host this builder builds afterwards and used from the host's serial path.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="leases"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The lease type already has a source, or a change route in this builder.</exception>
    public GesHostBuilder WithLeases(GesLeases leases)
    {
        if (leases is null) throw new ArgumentNullException(nameof(leases));
        AddSource(leases.Type, new GesHandleBinding(leases.Type, leases.HostResolver));
        (_leases ??= []).Add(leases);
        return this;
    }

    private bool HasLeases(string typeName) => _leases?.Exists(leases => string.Equals(leases.Type.Name, typeName, StringComparison.Ordinal)) == true;

    private GesHostBuilder AddSource(GesHandleType type, GesHandleBinding binding)
    {
        if (string.Equals(type.Name, GesHandleType.TransactionTypeName, StringComparison.Ordinal))
            throw new ArgumentException("The handle type Transaction belongs to the host's transaction log.", nameof(type));
        if (string.Equals(type.Name, GesHandleType.ConflictTypeName, StringComparison.Ordinal))
            throw new ArgumentException("The handle type Conflict belongs to the host's parked conflicts.", nameof(type));
        _handleResolvers ??= new Dictionary<string, GesHandleBinding>(StringComparer.Ordinal);
        if (_handleResolvers.ContainsKey(type.Name)) throw new ArgumentException($"The handle type {type.Name} already has a source.", nameof(type));
        if (_changeRoutes?.ContainsKey(type.Name) == true && Owned(binding))
            throw new ArgumentException($"The handle type {type.Name} has a change route, so another host owns it.", nameof(type));
        if (_storeListeners?.ContainsKey(type.Name) == true && !Owned(binding))
            throw new ArgumentException($"The handle type {type.Name} has a store listener, so this host owns it.", nameof(type));
        _handleResolvers.Add(type.Name, binding);
        return this;
    }

    // Whether a binding makes this host the type's owner: its storage, a writable source or an authoritative resolver.
    private static bool Owned(GesHandleBinding binding)
        => binding.Kind != GesHandleSourceKind.Resolver || binding.Resolver.Authority == GesHandleAuthority.Authoritative;

    private Dictionary<string, (GesHandleType Type, IGesChangeRoute Route)>? _changeRoutes;

    /// <summary>
    /// Registers the route to the owner of an external handle type that another host owns (specs/HostRuntime.md#change-requests):
    /// a transaction block that changes the type sends its operations through the route as one change request instead of
    /// being rejected with <see cref="GesTransactionReason.NotOwned"/>.
    /// </summary>
    /// <param name="type">The external handle type with a state, from a schema set.</param>
    /// <param name="route">The route. It is shared by every host this builder builds afterwards.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="route"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The type is internal, named <c>Transaction</c> or <c>Conflict</c> or has no state, this builder already gave it an owned source (its
    /// storage, a writable source or an authoritative resolver; a cache resolver may serve it), it has a store listener, or it already has a route.
    /// </exception>
    public GesHostBuilder WithChangeRoute(GesHandleType type, IGesChangeRoute route)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (route is null) throw new ArgumentNullException(nameof(route));
        if (type.IsInternal) throw new ArgumentException("An internal handle type is stored by the Programs that declare it.", nameof(type));
        if (string.Equals(type.Name, GesHandleType.TransactionTypeName, StringComparison.Ordinal))
            throw new ArgumentException("The handle type Transaction belongs to the host's transaction log.", nameof(type));
        if (string.Equals(type.Name, GesHandleType.ConflictTypeName, StringComparison.Ordinal))
            throw new ArgumentException("The handle type Conflict belongs to the host's parked conflicts.", nameof(type));
        if (!type.HasState) throw new ArgumentException("A change route needs a handle type with a state.", nameof(type));
        if (_handleResolvers?.TryGetValue(type.Name, out var binding) == true && Owned(binding!))
            throw new ArgumentException($"The handle type {type.Name} has an owned source in this builder.", nameof(type));
        if (_storeListeners?.ContainsKey(type.Name) == true)
            throw new ArgumentException($"The handle type {type.Name} has a store listener, so this host owns it.", nameof(type));
        _changeRoutes ??= new Dictionary<string, (GesHandleType, IGesChangeRoute)>(StringComparer.Ordinal);
        if (_changeRoutes.ContainsKey(type.Name)) throw new ArgumentException($"The handle type {type.Name} already has a change route.", nameof(type));
        _changeRoutes.Add(type.Name, (type, route));
        return this;
    }

    private Dictionary<string, List<IGesStoreListener>>? _storeListeners;

    /// <summary>
    /// Registers a native listener of a handle type the hosts this builder builds own (specs/HostRuntime.md#store-listeners):
    /// it hears the entries each commit that changed the type and each batch its native source reports created, changed and
    /// removed, and a reset without the storage reports the entries it empties as removed. A type may have several listeners,
    /// which the host calls in registration order with the same lists. An internal type has no source here yet; its Programs
    /// declare it when they load.
    /// </summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <param name="listener">The listener. It is shared by every host this builder builds afterwards.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> or <paramref name="listener"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The type is named <c>Transaction</c> or has a change route or a cache resolver in this builder, or the listener is already
    /// registered for the type.
    /// </exception>
    public GesHostBuilder WithStoreListener(string typeName, IGesStoreListener listener)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (listener is null) throw new ArgumentNullException(nameof(listener));
        if (string.Equals(typeName, GesHandleType.TransactionTypeName, StringComparison.Ordinal))
            throw new ArgumentException("The handle type Transaction belongs to the host's transaction log.", nameof(typeName));
        if (_changeRoutes?.ContainsKey(typeName) == true || _handleResolvers?.TryGetValue(typeName, out var binding) == true && !Owned(binding!))
            throw new ArgumentException($"The handle type {typeName} is owned by another host.", nameof(typeName));
        _storeListeners ??= new Dictionary<string, List<IGesStoreListener>>(StringComparer.Ordinal);
        if (!_storeListeners.TryGetValue(typeName, out var listeners)) _storeListeners.Add(typeName, listeners = []);
        if (listeners.Exists(known => ReferenceEquals(known, listener)))
            throw new ArgumentException($"The listener is already registered for the handle type {typeName}.", nameof(listener));
        listeners.Add(listener);
        return this;
    }

    private IGesCommitWriter? _commitWriter;
    private bool _keepsTexts;

    /// <summary>
    /// Registers the native code that writes each commit of a host's own storage before it counts
    /// (specs/HostRuntime.md#commit-writer): the host calls it once per transaction that changes entries of
    /// <see cref="WithHandleStorage"/> types, after every check, and a throw rejects the transaction. A host without such a type
    /// never calls it.
    /// </summary>
    /// <param name="writer">The writer. It is shared by every host this builder builds afterwards.</param>
    /// <param name="keepsTexts">
    /// Whether <see cref="GesStorageCommit.PrintStores"/> and <see cref="GesStorageCommit.PrintStoresUtf8"/> keep the printed text
    /// of each entry, so that the next print formats only the entries changed since. The texts take about the memory of the
    /// document, and none without a print. With <see langword="false"/> each print formats every entry; the printed text is the same.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">This builder already has a commit writer.</exception>
    public GesHostBuilder WithCommitWriter(IGesCommitWriter writer, bool keepsTexts = true)
    {
        if (writer is null) throw new ArgumentNullException(nameof(writer));
        if (_commitWriter is not null) throw new ArgumentException("The builder already has a commit writer.", nameof(writer));
        _commitWriter = writer;
        _keepsTexts = keepsTexts;
        return this;
    }

    private Dictionary<string, IGesChangeValidator>? _changeValidators;
    private Dictionary<string, IGesChangeParticipant>? _changeParticipants;
    private long _changeTimeout;

    /// <summary>
    /// Registers the native check of change requests for a handle type this builder already gave an owned source: its
    /// storage, a writable source or an authoritative resolver (specs/HostRuntime.md#change-requests).
    /// </summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <param name="validator">The validator. It is shared by every host this builder builds afterwards.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> or <paramref name="validator"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type has no owned source in this builder, is served by leases or already has a validator.</exception>
    public GesHostBuilder WithChangeValidator(string typeName, IGesChangeValidator validator)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (validator is null) throw new ArgumentNullException(nameof(validator));
        if (_handleResolvers?.TryGetValue(typeName, out var binding) != true || !binding!.Type.HasState ||
            binding.Kind == GesHandleSourceKind.Resolver && binding.Resolver.Authority != GesHandleAuthority.Authoritative)
            throw new ArgumentException($"The handle type {typeName} has no owned source in this builder.", nameof(typeName));
        if (HasLeases(typeName)) throw new ArgumentException($"The leases of {typeName} decide its requests themselves.", nameof(typeName));
        _changeValidators ??= new Dictionary<string, IGesChangeValidator>(StringComparer.Ordinal);
        if (_changeValidators.ContainsKey(typeName)) throw new ArgumentException($"The handle type {typeName} already has a change validator.", nameof(typeName));
        _changeValidators.Add(typeName, validator);
        return this;
    }

    /// <summary>
    /// Registers the participant that decides the change requests for a handle type this builder already reads through a
    /// read-only authoritative resolver (specs/HostRuntime.md#change-requests).
    /// </summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <param name="participant">The participant. It is shared by every host this builder builds afterwards.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> or <paramref name="participant"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The type has no read-only authoritative resolver with a state in this builder, is served by leases or already has a participant.
    /// </exception>
    public GesHostBuilder WithChangeParticipant(string typeName, IGesChangeParticipant participant)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (participant is null) throw new ArgumentNullException(nameof(participant));
        if (_handleResolvers?.TryGetValue(typeName, out var binding) != true || binding!.Kind != GesHandleSourceKind.Resolver ||
            !binding.Type.HasState || binding.Resolver.Authority != GesHandleAuthority.Authoritative)
            throw new ArgumentException($"The handle type {typeName} has no read-only authoritative resolver in this builder.", nameof(typeName));
        if (HasLeases(typeName)) throw new ArgumentException($"The leases of {typeName} decide its requests themselves.", nameof(typeName));
        _changeParticipants ??= new Dictionary<string, IGesChangeParticipant>(StringComparer.Ordinal);
        if (_changeParticipants.ContainsKey(typeName)) throw new ArgumentException($"The handle type {typeName} already has a change participant.", nameof(typeName));
        _changeParticipants.Add(typeName, participant);
        return this;
    }

    /// <summary>
    /// Configures how long a change request may wait for its participant's answer before it is rejected with
    /// <see cref="GesTransactionReason.Unreachable"/> (specs/HostRuntime.md#change-requests).
    /// </summary>
    /// <param name="microseconds">The time in microseconds of the host's clock; 0 or less waits without a deadline, the default.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithChangeRequestTimeout(long microseconds)
    {
        _changeTimeout = Math.Max(0, microseconds);
        return this;
    }

    private long _compensationWindow;

    /// <summary>
    /// Configures how long subsequently built hosts keep the before-images of the change requests they apply as owner, so
    /// that a writer can have them compensated (specs/HostRuntime.md#compensation), and how long a writer remembers a
    /// request it settled as unreachable, so that a late acceptance is compensated.
    /// </summary>
    /// <param name="microseconds">The window in microseconds of the host's clock; 0 or less, the default, keeps nothing.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithCompensationWindow(long microseconds)
    {
        _compensationWindow = Math.Max(0, microseconds);
        return this;
    }

    private long _idempotencyWindow = GesIdempotencyKeys.DefaultWindow;

    /// <summary>
    /// Configures how long subsequently built hosts keep the first result of a keyed transaction
    /// (specs/HostRuntime.md#idempotency-keys): a repeat of the key within the window does nothing and reports that result.
    /// </summary>
    /// <param name="microseconds">The window in microseconds of the host's clock, 60 seconds by default; 0 or less turns keys off.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithIdempotencyWindow(long microseconds)
    {
        _idempotencyWindow = Math.Max(0, microseconds);
        return this;
    }

    private long _storageLimit;
    private bool _modelChecks;
    private int _handleCacheLimit = GesHandleCache.DefaultLimit;

    /// <summary>
    /// Configures how many handle states subsequently built hosts hold across handlers (specs/HostRuntime.md#state-cache):
    /// the first read of an object in a handler passes the version of a held state to its resolver, which may answer that it
    /// is unchanged. Beyond the limit the least recently used states go; a running or paused handler keeps the ones it read.
    /// </summary>
    /// <param name="entries">The most states, 1024 by default; 0 holds none.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="entries"/> is negative.</exception>
    public GesHostBuilder WithHandleCacheLimit(int entries)
    {
        if (entries < 0) throw new ArgumentOutOfRangeException(nameof(entries), "The handle cache limit is not negative.");
        _handleCacheLimit = entries;
        return this;
    }

    /// <summary>
    /// Configures whether subsequently built hosts check the model answers of resolvers
    /// (<see cref="GesHandleResolveCall.SetState(IGesModel)"/>) like Record answers, against the schema rules, instead of
    /// trusting them (specs/HostRuntime.md#model-answers). Off by default; turn it on while testing a resolver.
    /// </summary>
    /// <param name="enabled">Whether to check model answers.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithModelChecks(bool enabled = true)
    {
        _modelChecks = enabled;
        return this;
    }

    /// <summary>
    /// Configures the storage limit of subsequently built hosts: the logical bytes all internal stores may hold together
    /// (specs/HostRuntime.md#storage).
    /// </summary>
    /// <param name="bytes">The limit in logical bytes; 0 or less means no limit, the default.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithStorageLimit(long bytes)
    {
        _storageLimit = bytes;
        return this;
    }

    private GesDocumentLimits _storeDocumentLimits = GesDocumentLimits.Stores;

    /// <summary>
    /// Configures how large a store document subsequently built hosts load and print
    /// (specs/HostRuntime.md#store-document-limits): a print the host could not load back is refused.
    /// </summary>
    /// <param name="limits">The limits; <see cref="GesDocumentLimits.Stores"/> by default.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="limits"/> is <see langword="null"/>.</exception>
    public GesHostBuilder WithStoreDocumentLimits(GesDocumentLimits limits)
    {
        _storeDocumentLimits = limits ?? throw new ArgumentNullException(nameof(limits));
        return this;
    }

    private int _conflictTextLimit = GesStorage.DefaultConflictTextLimit;

    /// <summary>
    /// Configures the most UTF-8 bytes of one printed value of a parked conflict in subsequently built hosts
    /// (specs/HostRuntime.md#parked-conflicts): a conflict whose current, proposed or base value prints longer rejects
    /// its change request with <see cref="GesTransactionReason.OwnerLimit"/> instead of parking it.
    /// </summary>
    /// <param name="bytes">The limit in UTF-8 bytes; 4096 by default.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> is less than 1.</exception>
    public GesHostBuilder WithConflictTextLimit(int bytes)
    {
        if (bytes < 1) throw new ArgumentOutOfRangeException(nameof(bytes), "The conflict text limit is at least 1 byte.");
        _conflictTextLimit = bytes;
        return this;
    }

    /// <summary>
    /// Configures the immutable safety limits copied into subsequently built hosts.
    /// </summary>
    /// <param name="limits">The portable runtime limits.</param>
    /// <returns>This builder.</returns>
    public GesHostBuilder WithRuntimeLimits(GesRuntimeLimits limits)
    {
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        return this;
    }

    /// <summary>
    /// Creates a host with its own queue, context, random state, and lazily allocated VM state.
    /// </summary>
    /// <returns>A new independent host. Configured registries, sink, and observer references are shared.</returns>
    public GameEventScriptHost Build()
    {
        var maxRandomScopeDepth = _limits.MaxRandomScopeDepth;
        GesRandomGenerator random;
        if (_randomSequence is { } sequence)
            random = GesRandomGenerator.FromSequenceForHost(sequence, _randomSequenceFallbackSeed, maxRandomScopeDepth);
        else if ((_randomSeed ?? _randomEntropySeed) is { } seed)
            random = GesRandomGenerator.FromSeedForHost(seed, maxRandomScopeDepth);
        else
            random = GesRandomGenerator.CreateForHost(maxRandomScopeDepth);

        var host = new GameEventScriptHost(random, _observer, _extensionRegistry, _externalTypeRegistry, _limits, _publishSink, _clock, _profiler, _handleCacheLimit) { ModelChecks = _modelChecks, WallClock = _wallClock ?? GameEventScriptHost.SystemWallClock, FunctionSeed = _randomSequence is null ? _randomSeed ?? _randomEntropySeed : _randomSequenceFallbackSeed };
        if (_handleResolvers is { } resolvers)
            foreach (var binding in resolvers)
                host.AddSource(binding.Value);
        if (_storeListeners is { } listeners)
        {
            var copied = new Dictionary<string, IGesStoreListener[]>(StringComparer.Ordinal);
            foreach (var pair in listeners) copied.Add(pair.Key, pair.Value.ToArray());
            host.Storage.SetListeners(copied);
        }

        if (_commitWriter is { } writer) host.Storage.SetCommitWriter(writer, _keepsTexts);
        host.Storage.Limit = _storageLimit;
        host.StoreDocumentLimits = _storeDocumentLimits;
        host.Storage.ConflictTextLimit = _conflictTextLimit;
        host.Storage.Keys.Window = _idempotencyWindow;
        if (_changeRoutes is { } routes)
            foreach (var route in routes.Values)
                host.Storage.AddRoute(route.Type, route.Route);
        host.SetChangeHandling(
            _changeValidators is null ? null : new(_changeValidators, StringComparer.Ordinal),
            _changeParticipants is null ? null : new(_changeParticipants, StringComparer.Ordinal),
            _changeTimeout,
            _compensationWindow);
        if (_leases is { } leases) host.AttachLeases(leases);
        return host;
    }
}
