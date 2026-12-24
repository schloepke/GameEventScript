// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Reads the state of the objects of one handle type for a host (specs/HostRuntime.md#handles). The host calls it
/// synchronously from script execution on its serial path, at most once per object and handler invocation.
public protocol GesHandleResolver {
    /// Answers one state read with exactly one of `GesHandleResolveCall.setState(_:version:)`,
    /// `GesHandleResolveCall.setDocument(_:version:)`, `GesHandleResolveCall.setMissing()`,
    /// `GesHandleResolveCall.setNotVisible()` and `GesHandleResolveCall.setUnchanged()`. The call must not be retained after returning.
    ///
    /// - Parameter call: The reusable call holding the handle and receiving the answer.
    /// - Throws: Any error, which ends the read with `runtime.handleResolveFailed`; a `GesFatalRuntimeError` keeps its
    ///   own diagnostic.
    func resolve(_ call: GesHandleResolveCall) throws

    /// Turns the ref a handle read from a document carries into the version it names. The default implementation is
    /// for types without refs.
    ///
    /// - Parameter handle: A handle of this resolver's type that carries a ref.
    /// - Returns: The version: an integer Number, or Bytes of 20 or 32 bytes for a hash; Nothing when no such ref
    ///   exists.
    /// - Throws: Any error, which `GameEventScriptHost.resolveRef(_:)` reports as a `GesHandleError`; a
    ///   `GesFatalRuntimeError` is rethrown unchanged.
    func resolveRef(_ handle: GesHandle) throws -> GesValue

    /// Answers the state reads of several handles of one type and projection from one List of the current message, the
    /// read handle first and the others in List order. Each call follows the rules of `resolve(_:)`. The default
    /// implementation calls `resolve(_:)` for each call in order.
    ///
    /// - Parameter batch: The reusable batch of calls; valid only during this invocation.
    /// - Throws: Any error, which ends the read of the first handle with `runtime.handleResolveFailed`; the others stay
    ///   unresolved. A `GesFatalRuntimeError` keeps its own diagnostic.
    func resolveMany(_ batch: GesHandleResolveBatch) throws

    /// Lists the objects a script reads as the store `@Name`, or the parts of one root as `@Name(root)`
    /// (specs/HostRuntime.md#stores), in any order and without versions or views. The host calls it at most once per
    /// root and handler invocation and sorts the result into key order. The default implementation is for types that do
    /// not enumerate: it returns nil, and the store reads as Nothing.
    ///
    /// - Parameter root: The root handle of a type with a part, whose parts to list; nil for every object of
    ///   the type.
    /// - Returns: The handles, or nil when the type does not enumerate.
    /// - Throws: Any error, which ends the read with `runtime.handleResolveFailed`, as does a handle of another type or
    ///   root or a repeated handle; a `GesFatalRuntimeError` keeps its own diagnostic.
    func handles(root: GesHandle?) throws -> [GesHandle]?

    /// Whether the resolver keeps several views of the objects, each with entries and states of its own, as the cache of a
    /// network with several views does (specs/HostRuntime.md#several-views). The host then reads each projection through the
    /// resolver instead of deriving it from a full state, lists a store through `handles(root:projection:)` and never calls
    /// `enumerate(root:)`. The value must not change; the default is false.
    var hasViews: Bool { get }

    /// Lists the objects of one view, as `handles(root:)` does; called only when `hasViews` is true. The default
    /// implementation lists without regard to the view.
    ///
    /// - Parameters:
    ///   - root: The root handle of a type with a part, whose parts to list; nil for every object of the type.
    ///   - projection: The projection the script reads through, without `:`; empty without one.
    /// - Returns: The handles without versions or views, or nil when the view does not enumerate or is not kept.
    /// - Throws: Any error, which ends the read like an error of `handles(root:)`.
    func handles(root: GesHandle?, projection: String) throws -> [GesHandle]?

    /// Enumerates the objects a script reads as the store `@Name`, or the parts of one root as `@Name(root)`, each with
    /// its full state Record, in ascending key order (specs/HostRuntime.md#stores). A handle that carries a version gives
    /// the version of its state. The host takes the entries one at a time as a lazy read reaches them, checks and caches
    /// each state like an answer of `resolve(_:)` and keeps it for later reads of the invocation; it drops the iterator
    /// when the read ends early. The default implementation returns nil, and the host lists the store through
    /// `handles(root:)` and reads each state on its own.
    ///
    /// - Parameter root: The root handle of a type with a part, whose parts to enumerate; nil for every object of the
    ///   type.
    /// - Returns: The entries in key order, or nil when the source does not enumerate natively.
    /// - Throws: Any error when the enumeration cannot be started, which ends the read with
    ///   `runtime.handleResolveFailed`; a `GesFatalRuntimeError` keeps its own diagnostic. An error of
    ///   `GesHandleEnumeration.next()`, an entry with a handle of another type or root, or a handle not after the one
    ///   before it, also ends the read with `runtime.handleResolveFailed`.
    func enumerate(root: GesHandle?) throws -> GesHandleEnumeration?

    /// Whether this resolver reads the objects themselves or a copy of another side's objects
    /// (specs/HostRuntime.md#resolver-authority). The default is `GesHandleAuthority.authoritative`. It tells whether
    /// reads are current, not who may change the objects.
    var authority: GesHandleAuthority { get }

    /// Answers `h.@cached` without reading the state and without asking another side: whether the local store holds the
    /// object, and for a handle that carries a version exactly that version. The host calls it on its serial path at most
    /// once per handle and handler invocation. The default implementation returns nil: an authoritative resolver then
    /// answers through a state read, a cache through false.
    ///
    /// - Parameter handle: A handle of this resolver's type, with the version it carries, if any.
    /// - Returns: Whether the store holds the object, or nil to let the host find out.
    /// - Throws: Any error, which ends the read with `runtime.handleResolveFailed`; a `GesFatalRuntimeError` keeps its
    ///   own diagnostic.
    func contains(_ handle: GesHandle) throws -> Bool?

    /// Answers the state reads of the `resolved` arguments of a message before its handlers run
    /// (specs/HostRuntime.md#resolved-arguments), without blocking. Each call takes an answer of `resolve(_:)` or
    /// `GesHandleResolveCall.setPending()` when the answer is not current yet; the resolver then calls
    /// `GesHandleWaiter.arrived()` of `waiter` once anything it waited for has arrived, and the host asks again for the
    /// calls still pending. The default implementation calls `resolveMany(_:)`, so every answer is current.
    ///
    /// - Parameters:
    ///   - batch: The reusable batch of calls; valid only during this invocation.
    ///   - waiter: The waiter to notify when a pending answer has arrived; it may be retained until then.
    /// - Throws: Any error, which ends the message's held state with `runtime.handleResolveFailed`; a
    ///   `GesFatalRuntimeError` keeps its own diagnostic.
    func resolveCurrent(_ batch: GesHandleResolveBatch, waiter: any GesHandleWaiter) throws

    /// Tells a native source of a host (specs/HostRuntime.md#sources) that the entries its scripts watch changed: a
    /// deferred send began or stopped watching the type. The source may ask `GameEventScriptHost.isWatched(_:)` and
    /// `GameEventScriptHost.watchedHandles(_:)` which entries to report through `GameEventScriptHost.reportChanges(_:)`.
    /// The host calls it on its serial path; the default implementation does nothing.
    ///
    /// - Parameter host: The host whose watches changed.
    /// - Throws: Any error, which the host reports to its observer as `runtime.handleResolveFailed`; a
    ///   `GesFatalRuntimeError` ends the current handler with its own diagnostic.
    func watchesChanged(_ host: GameEventScriptHost) throws
}

extension GesHandleResolver {
    /// The default for types without refs: it always throws.
    ///
    /// - Parameter handle: A handle of this resolver's type that carries a ref.
    /// - Returns: Never returns.
    /// - Throws: `GesApiError.invalidOperation`, which `GameEventScriptHost.resolveRef(_:)` reports as
    ///   `runtime.handleResolveFailed`.
    public func resolveRef(_ handle: GesHandle) throws -> GesValue { throw GesApiError.invalidOperation("@\(handle.typeName) has no refs.") }

    /// The default: calls `resolve(_:)` for each call of the batch in order.
    ///
    /// - Parameter batch: The reusable batch of calls; valid only during this invocation.
    /// - Throws: The first error of `resolve(_:)`, which ends the batch.
    public func resolveMany(_ batch: GesHandleResolveBatch) throws {
        for index in 0..<batch.count { try resolve(batch[index]) }
    }

    /// The default for types that do not enumerate: their store reads as Nothing.
    ///
    /// - Parameter root: Ignored.
    /// - Returns: Always nil.
    public func handles(root: GesHandle?) throws -> [GesHandle]? { nil }

    /// The default: the resolver keeps no views of its own.
    public var hasViews: Bool { false }

    /// The default: lists through `handles(root:)`.
    ///
    /// - Parameters:
    ///   - root: The root whose parts to list, or nil.
    ///   - projection: Ignored.
    /// - Returns: The handles `handles(root:)` gives.
    /// - Throws: The error of `handles(root:)`.
    public func handles(root: GesHandle?, projection: String) throws -> [GesHandle]? { try handles(root: root) }

    /// The default for sources that do not enumerate natively: the host lists through `handles(root:)`.
    ///
    /// - Parameter root: Ignored.
    /// - Returns: Always nil.
    public func enumerate(root: GesHandle?) throws -> GesHandleEnumeration? { nil }

    /// The default: the resolver reads the objects themselves.
    public var authority: GesHandleAuthority { .authoritative }

    /// The default: lets the host find out, through a state read for an authoritative resolver and as false for a
    /// cache.
    ///
    /// - Parameter handle: Ignored.
    /// - Returns: Always nil.
    public func contains(_ handle: GesHandle) throws -> Bool? { nil }

    /// The default: calls `resolveMany(_:)`, so every answer is current.
    ///
    /// - Parameters:
    ///   - batch: The reusable batch of calls; valid only during this invocation.
    ///   - waiter: Ignored, since no answer is pending.
    /// - Throws: The error of `resolveMany(_:)`.
    public func resolveCurrent(_ batch: GesHandleResolveBatch, waiter: any GesHandleWaiter) throws { try resolveMany(batch) }

    /// The default: does nothing.
    ///
    /// - Parameter host: Ignored.
    public func watchesChanged(_ host: GameEventScriptHost) throws {}
}

/// Whether a `GesHandleResolver` reads the objects themselves or a copy of them
/// (specs/HostRuntime.md#resolver-authority).
public enum GesHandleAuthority: Sendable {
    /// The resolver reads the objects themselves: every read is current and `h.@resolved` is true.
    case authoritative

    /// The resolver reads a local copy of another side's objects, such as a network cache: only the `resolved`
    /// arguments of a message and the handles that came with it are current for its handlers.
    case cache
}

/// Notified by a `GesHandleResolver` when an answer it gave as pending in
/// `GesHandleResolver.resolveCurrent(_:waiter:)` has arrived. The host asks again at its next pump.
public protocol GesHandleWaiter: AnyObject {
    /// Reports that answers have arrived. The resolver calls it from the host's serial path, for example while the host
    /// pumps its network connection; it does nothing but mark the host's held messages for another ask.
    func arrived()
}

/// The state reads a host asks a `GesHandleResolver` to answer together (`GesHandleResolver.resolveMany(_:)`). The host
/// reuses the instance and its calls; they are valid only during the synchronous invocation.
public final class GesHandleResolveBatch {
    private var calls: [GesHandleResolveCall] = []
    // The projection plans of the host that owns the batch, which its calls use (specs/HostRuntime.md#lazy-records).
    var projections: GesProjectedRecordPlans?

    /// The number of calls, at least one during an invocation.
    public private(set) var count = 0

    /// Creates an empty batch.
    @_spi(Network)
    public init() {}

    /// A call; the first is the read that started the batch.
    ///
    /// - Parameter index: The zero-based index, less than `count`; another index is a programming error and traps.
    public subscript(_ index: Int) -> GesHandleResolveCall {
        precondition(index >= 0 && index < count, "The index is outside the batch.")
        return calls[index]
    }

    /// Adds a call for a read and begins it.
    /// - Parameters:
    ///   - handle: The handle read.
    ///   - handleType: Its type.
    ///   - projection: The projection read, or nil for the full state.
    ///   - party: The reading party.
    ///   - heldVersion: The version of the answer the asker holds for this read, or Nothing.
    ///   - partyValues: The checked party values of the reading party, a Map, or Nothing for none.
    /// - Returns: The begun call.
    @_spi(Network)
    public func add(_ handle: GesHandle, _ handleType: GesHandleType, _ projection: GesSchema?, _ party: Int, heldVersion: GesValue = .nothing, partyValues: GesValue = .nothing) -> GesHandleResolveCall {
        if count == calls.count {
            let call = GesHandleResolveCall()
            call.projections = projections
            calls.append(call)
        }
        let call = calls[count]
        count += 1
        call.begin(handle, handleType, projection, party, heldVersion: heldVersion, partyValues: partyValues)
        return call
    }

    /// Ends every call and empties the batch.
    @_spi(Network)
    public func end() {
        for index in 0..<count { calls[index].end() }
        count = 0
    }
}

/// One state read a host asks a `GesHandleResolver` to answer. The host reuses the instance; it is valid only during
/// the synchronous `GesHandleResolver.resolve(_:)` call.
public final class GesHandleResolveCall {
    /// The kind of answer the resolver gave so far; network tests read it through the SPI.
    @_spi(Network)
    public enum AnswerKind: UInt8 {
        case none
        case state
        case document
        case model
        case missing
        case notVisible
        case unchanged
        case pending
        case several
    }

    // A call is used serially, by one resolver invocation at a time, so its fields need no exclusivity checks.
    @exclusivity(unchecked) private var currentHandle: GesHandle?
    // The type and projection of the current invocation, without retaining them: the host's binding, or the caller of a batch,
    // keeps them for the invocation, and a weak link of the schema set gives both a side table, whose retains are slow
    // (Doctrine-2, R7). A call that native code creates keeps them in the two owned fields below instead.
    @exclusivity(unchecked) private unowned(unsafe) var currentHandleType: GesHandleType?
    @exclusivity(unchecked) private unowned(unsafe) var currentProjection: GesSchema?
    // Whether the type has versions, so that an answer looks at the type only for an error.
    @exclusivity(unchecked) private var isVersioned = false
    private var ownedHandleType: GesHandleType?
    private var ownedProjection: GesSchema?
    @exclusivity(unchecked) private var currentParty = 0
    @exclusivity(unchecked) private var repeated = false
    @exclusivity(unchecked) private var currentHeldVersion = GesValue.nothing
    @exclusivity(unchecked) private var currentPartyValues = GesHandleResolveCall.noPartyValues
    /// The answer the resolver gave so far; network tests read it through the SPI.
    @_spi(Network)
    @exclusivity(unchecked) public private(set) var answer = AnswerKind.none
    @exclusivity(unchecked) private(set) var record = GesValue.nothing
    @exclusivity(unchecked) private(set) var text: String?
    @exclusivity(unchecked) private(set) var version = GesValue.nothing
    // Whether the answer of a versioned type comes from a store that hides its versions: the state is read without one.
    @exclusivity(unchecked) private(set) var unversioned = false
    // Whether the state answer is a committed state of a host's own storage, which the check takes as it is.
    @exclusivity(unchecked) private(set) var committed = false
    @exclusivity(unchecked) private var answeredModel: (any GesModel)?
    // The projection plans of the host that owns the call: with them, the check projects a lazy state lazily
    // (specs/HostRuntime.md#lazy-records); without them it projects eagerly.
    var projections: GesProjectedRecordPlans?

    // The party values of a read without any: an empty Map, made once and immutable, so sharing it is safe.
    nonisolated(unsafe) private static let noPartyValues = GesValue.map(keys: [], values: [])

    init() {}

    /// Creates a call that native code passes to a resolver itself (`GesHandleResolver.resolve(_:)`), to read its answer,
    /// such as `model(as:)`, afterwards. The call stays valid until it is passed to a host.
    ///
    /// - Parameters:
    ///   - handle: The handle whose state is read, with the version it carries, if any.
    ///   - handleType: The handle type registered with the resolver.
    ///   - projection: The projection to read through, or nil for the full view.
    ///   - party: The party the read is for: 0 for the host itself.
    ///   - heldVersion: The version of the answer the caller holds for this read, so the resolver may answer
    ///     `setUnchanged()`; Nothing when it holds none.
    ///   - partyValues: The party values of the reading party, a Map from name to value
    ///     ([party values](https://gameeventscript.org/docs/reference/network/#party-values)); Nothing passes an empty Map.
    public init(handle: GesHandle, handleType: GesHandleType, projection: GesSchema? = nil, party: Int = 0, heldVersion: GesValue = .nothing, partyValues: GesValue = .nothing) {
        ownedHandleType = handleType
        ownedProjection = projection
        begin(handle, handleType, projection, party, heldVersion: heldVersion, partyValues: partyValues)
    }

    /// The model the resolver answered with `setState(_:version:)` as the given model type, or nil for any other answer or
    /// model type. Native code that passed its own call to a resolver reads the answer here.
    ///
    /// - Parameter type: The generated model type.
    /// - Returns: The model, or nil.
    public func model<Model: GesModel>(as type: Model.Type) -> Model? { answeredModel as? Model }

    /// The model the resolver answered, of any model type.
    var anyModel: (any GesModel)? { answeredModel }

    /// The object a state or model answer is made of, which identifies the answer while the caller keeps a reference to it;
    /// nil for other answers and for a model that is no class. The network's owner entry table reuses the check of an answer
    /// by it (specs/Network.md#push-work).
    @_spi(Network) public var answerObject: AnyObject? {
        switch answer {
        case .state: record.payloadObject
        case .model: answeredModel.flatMap { type(of: $0) is AnyClass ? $0 as AnyObject : nil }
        default: nil
        }
    }

    /// The document text of a document answer, else nil; the network's owner entry table compares it.
    @_spi(Network) public var answerText: String? { answer == .document ? text : nil }

    /// The version the resolver passed with its answer, or Nothing.
    @_spi(Network) public var passedVersion: GesValue { version }

    /// The handle whose state is read, with the version it carries, if any.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var handle: GesHandle {
        guard let currentHandle else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return currentHandle
    }

    /// The handle type registered with the resolver, whose state schema the answer must fit.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var handleType: GesHandleType {
        guard let currentHandleType else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return currentHandleType
    }

    /// The projection the script reads through, or nil for the full view. The answer may be the full state or the state
    /// of this projection or of a projection between them; the host narrows it.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var projection: GesSchema? {
        guard currentHandle != nil else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return currentProjection
    }

    /// The party the read is for: 0 for the host itself, otherwise the host-local number of a network party.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var party: Int {
        guard currentHandle != nil else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return currentParty
    }

    /// The [party values](https://gameeventscript.org/docs/reference/network/#party-values) the embedding set on the network
    /// connection the read is for, a Map from each set value's name to its value, with handles without version; an empty
    /// Map for a read of the host itself or a connection without values. A resolver may grant rights by them, such as the
    /// account of the viewer; a store's visibility rule reads the same values after the resolver answered.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var partyValues: GesValue {
        guard currentHandle != nil else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return currentPartyValues
    }

    /// Whether `GesHandleResolver.resolveCurrent(_:waiter:)` asks again for a call it answered pending, after the waiter
    /// reported an arrival: an answer that arrived since then is current. False for every other call.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var isRepeated: Bool {
        guard currentHandle != nil else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return repeated
    }

    /// The version of the answer the asker holds for exactly this read (handle, projection and party), or Nothing when it
    /// holds none or the type has no versions (specs/HostRuntime.md#unchanged-answers). While the object has not changed
    /// since that version for this read, the resolver may answer `setUnchanged()`.
    ///
    /// Reading it outside the resolver invocation is a programming error and traps.
    public var heldVersion: GesValue {
        guard currentHandle != nil else { preconditionFailure("The resolve call is only valid during its resolver invocation.") }
        return currentHeldVersion
    }

    /// Whether the resolver answered `setUnchanged()`. Native code that passed its own call to a resolver reads the answer
    /// here.
    public var isUnchanged: Bool { answer == .unchanged }

    /// Answers with the state as a Record of the state schema and, optionally, the version of the object it describes.
    ///
    /// - Parameters:
    ///   - record: The state Record.
    ///   - version: The version: an integer Number for a revision, Bytes for a hash, or Nothing for none.
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation; `GesApiError.invalidArgument` for a version
    ///   other than Nothing when the type has no `versioned by`.
    public func setState(_ record: GesValue, version: GesValue = .nothing) throws(GesApiError) { try set(.state, record, nil, version) }

    /// Answers with the state as a generated model of the state schema, or of the read projection or one between them, and,
    /// optionally, the version of the object it describes (specs/HostRuntime.md#model-answers). The host keeps the model's
    /// `toGesValue()` without checking it, unless the host checks models (`GesHostBuilder.withModelChecks(_:)`).
    ///
    /// - Parameters:
    ///   - model: The model.
    ///   - version: The version: an integer Number for a revision, Bytes for a hash, or Nothing for none.
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation; `GesApiError.invalidArgument` for a version
    ///   other than Nothing when the type has no `versioned by`.
    public func setState(_ model: some GesModel, version: GesValue = .nothing) throws(GesApiError) {
        try set(.model, .nothing, nil, version)
        answeredModel = model
    }

    /// Answers with the state as `.gesd` document text whose schema header names the state schema and, optionally, the
    /// version of the object it describes.
    ///
    /// - Parameters:
    ///   - text: The document text.
    ///   - version: The version: an integer Number for a revision, Bytes for a hash, or Nothing for none.
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation; `GesApiError.invalidArgument` for a version
    ///   other than Nothing when the type has no `versioned by`.
    public func setDocument(_ text: String, version: GesValue = .nothing) throws(GesApiError) { try set(.document, .nothing, text, version) }

    /// Answers that the object does not exist: its state reads give `nothing`.
    ///
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation.
    public func setMissing() throws(GesApiError) { try set(.missing, .nothing, nil, .nothing) }

    /// Answers that the asking party may not see the object: its state reads give `nothing`, as for a missing object,
    /// and the host reports `runtime.handleNotVisible` to its observer.
    ///
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation.
    public func setNotVisible() throws(GesApiError) { try set(.notVisible, .nothing, nil, .nothing) }

    /// Answers that the answer the asker holds, the one of `heldVersion`, is still current for this read, so the host keeps
    /// it without a new state (specs/HostRuntime.md#unchanged-answers). The version must cover everything the answer depends
    /// on. Without a held version, or for a type without versions, the read fails with `runtime.invalidHandleState`.
    ///
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation.
    public func setUnchanged() throws(GesApiError) { try set(.unchanged, .nothing, nil, .nothing) }

    /// Answers that the state is not current yet, only from `GesHandleResolver.resolveCurrent(_:waiter:)`: the resolver
    /// notifies the waiter once it arrives. Any other resolver method that answers pending fails with
    /// `runtime.invalidHandleState`.
    ///
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation.
    public func setPending() throws(GesApiError) { try set(.pending, .nothing, nil, .nothing) }

    func begin(_ handle: GesHandle, _ handleType: GesHandleType, _ projection: GesSchema?, _ party: Int, heldVersion: GesValue = .nothing, partyValues: GesValue = .nothing) {
        currentPartyValues = partyValues.isNothing ? Self.noPartyValues : partyValues
        currentHandle = handle
        currentHandleType = handleType
        currentProjection = projection
        currentParty = party
        repeated = false
        isVersioned = handleType.version != .none
        currentHeldVersion = isVersioned ? heldVersion : .nothing
        answer = .none
        record = .nothing
        answeredModel = nil
        text = nil
        version = .nothing
        unversioned = false
        committed = false
    }

    // Drops the references the call holds, so that it keeps no state, model or text alive between invocations. Scalars stay:
    // `begin` sets every one of them, and a public member read outside the invocation traps on the absent handle (Doctrine-2,
    // R9). Held version and version may hold Bytes; type and projection are unowned and cost nothing to clear.
    func end() {
        currentHandle = nil
        currentHandleType = nil
        currentProjection = nil
        currentHeldVersion = .nothing
        currentPartyValues = .nothing
        record = .nothing
        answeredModel = nil
        text = nil
        version = .nothing
    }

    /// Marks the call as a repeated ask after an arrival, as a host does for a held message; network tests use it
    /// through the SPI.
    @_spi(Network)
    public func markRepeated() { repeated = true }

    // Answers with a state whose version the store it comes from hides (specs/Network.md#reading-handles).
    func setUnversioned(_ record: GesValue) throws(GesApiError) {
        try set(.state, record, nil, .nothing)
        unversioned = true
    }

    // Answers with a committed state of a host's own storage (specs/HostRuntime.md#reading-the-storage).
    func setCommitted(_ state: GesValue, version: GesValue) throws(GesApiError) {
        try set(.state, state, nil, version)
        committed = answer == .state
    }

    private func set(_ answer: AnswerKind, _ record: GesValue, _ text: String?, _ version: GesValue) throws(GesApiError) {
        guard currentHandle != nil else { throw .invalidOperation("The resolve call is only valid during its resolver invocation.") }
        if !version.isNothing, !isVersioned, let type = currentHandleType { throw .invalidArgument("@\(type.name) has no version.") }
        self.answer = self.answer == .none ? answer : .several
        self.record = record
        answeredModel = nil
        self.text = text
        self.version = version
        committed = false
    }
}

/// Thrown by `GameEventScriptHost.resolveRef(_:)` when a ref cannot be turned into a version.
public struct GesHandleError: Error, CustomStringConvertible {
    /// The stable code, `runtime.handleResolveFailed`.
    public let code: String
    /// The handle's text form.
    public let symbol: String
    /// An explanation for people; informative text.
    public let message: String
    /// The resolver's error, if any.
    public let underlyingError: (any Error)?

    /// Creates the error.
    ///
    /// - Parameters:
    ///   - code: The stable code, such as `runtime.handleResolveFailed`.
    ///   - symbol: The handle's text form.
    ///   - message: An explanation for people; informative text.
    ///   - underlyingError: The resolver's error, if any.
    public init(code: String, symbol: String, message: String, underlyingError: (any Error)? = nil) {
        self.code = code
        self.symbol = symbol
        self.message = message
        self.underlyingError = underlyingError
    }

    /// The code and message.
    public var description: String { code + ": " + message }
}
