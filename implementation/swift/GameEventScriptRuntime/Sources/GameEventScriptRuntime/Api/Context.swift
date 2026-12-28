// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Synchronous services for the currently executing native, extension, or script handler. An extension function that an exported
/// function calls without a host gets one of its ``GesFunctionCaller`` instead. The sends of a function call wait until it returns.
public final class GesContext {
    private weak var host: GameEventScriptHost?
    // Set for a function call: what it sends is held here until the function returns (specs/HostRuntime.md#sends-of-a-call).
    private let sends: GesFunctionSends?
    // Set for a function call of the host, which holds what the call sends and sets (HostHolding.swift).
    private let isCall: Bool
    /// The executing host's or function's private mutable random stream; access is serial.
    public let random: GesRandomGenerator
    /// Execution and resource limits configured on the owning host.
    public let runtimeLimits: GesRuntimeLimits
    /// The host's extension resolver; a host without one has an empty registry that resolves nothing, never nil.
    public let extensionRegistry: any GesExtensionRegistry

    func send(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64) throws(GesRuntimeError) -> Bool {
        if let sends { return try sendHeld(sends, message, publish: publish) }
        if isCall {
            if random.hasActiveScopeFault { return false }
            return try host?.holdSend(message, publish: publish, microseconds: microseconds) ?? false
        }
        return try host?.send(message, publish: publish, microseconds: microseconds) ?? false
    }

    // A send whose result the function reads. As in a host it succeeds without a recipient, and a full queue is a limit.
    private func sendHeld(_ sends: GesFunctionSends, _ message: GameEventScriptMessage, publish: Bool) throws(GesRuntimeError) -> Bool {
        if random.hasActiveScopeFault { return false }
        if sends.isFull(for: message) {
            budget.exhaust("MaxQueuedMessages", sends.queueLimit)
            return false
        }
        if publish { _ = try sends.publish(message) } else { _ = sends.emit(message) }
        return true
    }

    // What a call that sends into this context asks before it holds a message: whether someone receives it, whether the queue
    // has room beside `reserved` places the call holds already, and whether a sink takes publications. A context of a call
    // adds the places it holds itself.
    func hasRecipient(_ message: GameEventScriptMessage) -> Bool { sends?.hasRecipient(message) ?? host?.hasRecipient(message) ?? false }

    func hasRoom(_ reserved: Int) -> Bool { sends?.hasRoom(reserved) ?? host?.hasRoom(reserved) ?? false }

    var hasPublishSink: Bool { sends?.hasPublishSink ?? host?.hasPublishSink ?? false }

    var queueLimit: Int { sends?.queueLimit ?? runtimeLimits.maxQueuedMessages }

    func rejectInternal(_ message: GameEventScriptMessage) throws(GesRuntimeError) {
        if let sends { return try sends.rejectInternal(message) }
        try host?.rejectInternal(message)
    }

    // The timer name is a Text or a handle; a handle name differs from every Text name.
    func sendNamed(_ message: GameEventScriptMessage, publish: Bool, microseconds: Int64, name: GesValue, repeats: Bool) throws(GesRuntimeError) -> Bool {
        if isCall && random.hasActiveScopeFault { return false }
        return try host?.sendNamed(message, publish: publish, microseconds: microseconds, name: name, repeats: repeats) ?? false
    }

    func cancelTimers(mode: Int, name: GesValue?) -> Bool { host?.cancelTimers(mode: mode, name: name) ?? false }

    // A store, root or entry subscription of the running instance (specs/HostRuntime.md#subscriptions).
    func subscribe(typeName: String, handle: GesHandle?, root: Bool, subscribe: Bool) throws -> Bool {
        if isCall && random.hasActiveScopeFault { return false }
        return try host?.subscribeFromContext(typeName: typeName, handle: handle, root: root, subscribe: subscribe) ?? false
    }

    // A deferred send that waits for a condition on a handle (specs/HostRuntime.md#deferred-sends).
    func watch(_ message: GameEventScriptMessage, publish: Bool, condition: GesWatchCondition, every: Bool, name: GesValue?, key: GesHandle?, typeName: String, boundIndex: Int) throws(GesRuntimeError) -> Bool {
        if isCall && random.hasActiveScopeFault { return false }
        return try host?.watch(message, publish: publish, condition: condition, every: every, name: name, key: key, typeName: typeName, boundIndex: boundIndex) ?? false
    }

    func fireStoreWatchers() { host?.fireStoreWatchers() }

    func sendChange() throws { try host?.sendChangeFromContext() }

    let observer: (any GesRuntimeObserver)?

    // The host's internal stores and transactions; only an executing handler asks, while its host exists.
    // Unowned, since a context native code keeps does not keep the host; a weak link to the host per verb would cost more.
    // A function called without a host has none and is refused before it runs when it needs them.
    unowned private let hostStorage: GesStorage?
    var storage: GesStorage { hostStorage.unsafelyUnwrapped }

    // The host's wall clock reading of the running logical message in milliseconds since 1970-01-01T00:00Z (specs/HostRuntime.md#wall-clock).
    var wallMilliseconds: Int64 { host!.readWallClock() }

    var runtimeObserver: (any GesRuntimeObserver)? { observer }
    // Created with the context, which it refers to without retaining it. Set once, so a read needs no exclusivity check.
    @exclusivity(unchecked) private(set) var budget: GesRuntimeBudget!

    init(host: GameEventScriptHost, random: GesRandomGenerator, limits: GesRuntimeLimits, extensions: (any GesExtensionRegistry)?, observer: (any GesRuntimeObserver)?, isCall: Bool = false) {
        self.host = host
        self.isCall = isCall
        sends = nil
        hostStorage = host.storage
        self.random = random
        runtimeLimits = limits
        extensionRegistry = extensions ?? GesEmptyExtensionRegistry()
        self.observer = observer
        budget = GesRuntimeBudget(context: self)
    }

    // The context of a prepared function of a host, with its own random state and budget.
    convenience init(host: GameEventScriptHost, handlers: GesContext, random: GesRandomGenerator) {
        self.init(host: host, random: random, limits: handlers.runtimeLimits, extensions: handlers.extensionRegistry, observer: handlers.observer, isCall: true)
        budget.hostBudget = handlers.budget
    }

    // The context of an exported function called without a host.
    init(sends: GesFunctionSends, random: GesRandomGenerator, limits: GesRuntimeLimits, extensions: (any GesExtensionRegistry)?) {
        self.sends = sends
        isCall = false
        hostStorage = nil
        self.random = random
        runtimeLimits = limits
        extensionRegistry = extensions ?? GesEmptyExtensionRegistry()
        observer = nil
        budget = GesRuntimeBudget(context: self)
    }

    /// Number of queued messages, or zero if the owning host no longer exists; for a function call of the host with the places
    /// its sends will take, for a function called without a host the sends it holds.
    public var pendingMessageCount: Int { sends?.count ?? host.map { $0.pendingMessageCount + (isCall ? $0.held.taken : 0) } ?? 0 }
    /// Whether the owning host has no queued or active work; never for a function call.
    public var isIdle: Bool { sends == nil && !isCall && host?.isIdle ?? true }

    /// Enqueues local delivery without pumping. Returns false if the host no longer exists or rejects the message. The
    /// name overload validates message arguments and may throw.
    ///
    /// - Throws: `GesWireError` with `wire.unresolvedRef` when an argument contains a handle that carries a ref.
    @discardableResult public func emit(_ message: GameEventScriptMessage) throws(GesWireError) -> Bool {
        try GameEventScriptHost.rejectRefs(message)
        return emitUnchecked(message)
    }

    // Script sends: the VM never holds a ref, so they skip the check.
    func emitUnchecked(_ message: GameEventScriptMessage) -> Bool {
        if let sends { return !random.hasActiveScopeFault && sends.emit(message) }
        if isCall { return !random.hasActiveScopeFault && host?.holdMessage(message, publish: false) ?? false }
        return host?.emit(message) ?? false
    }

    // A script publish: the VM never holds a ref, and a message with an internal handle is a fault.
    func publishUnchecked(_ message: GameEventScriptMessage) throws(GesRuntimeError) -> GesPublishResult {
        if let sends, !random.hasActiveScopeFault { return try sends.publish(message) }
        guard let host else { return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false) }
        if isCall && random.hasActiveScopeFault { return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false) }
        try host.rejectInternal(message)
        return isCall ? host.holdPublish(message) : host.publish(message)
    }

    /// Enqueues local delivery and attempts outbound delivery, or stages publication during initialization. Returns
    /// separate acceptance flags. The name overload validates the message and may throw.
    ///
    /// A message holding a handle of one of the host's internal types is not published; the running handler then fails with
    /// `runtime.internalHandleOutbound` once it returns, and the result reports no acceptance.
    ///
    /// - Throws: `GesWireError` with `wire.unresolvedRef` when an argument contains a handle that carries a ref.
    @discardableResult public func publish(_ message: GameEventScriptMessage) throws(GesWireError) -> GesPublishResult {
        try GameEventScriptHost.rejectRefs(message)
        if let sends {
            // As in a host, a message with an internal handle ends the running code once the extension returns.
            do { return try publishUnchecked(message) } catch { if sends.pendingFault == nil { sends.pendingFault = error } }
        }
        if isCall {
            do { return try publishUnchecked(message) } catch { if let host, host.pendingFault == nil { host.pendingFault = error } }
            return .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false)
        }
        return host?.publishFromNative(message) ?? .init(localAccepted: false, outboundAttempted: false, outboundAccepted: false)
    }

    /// Enqueues local delivery without pumping. Returns false if the host no longer exists or rejects the message. The
    /// name overload validates message arguments and may throw.
    @discardableResult public func emit(_ name: String, arguments: [GesMessageArgument] = []) throws -> Bool { try emit(try .init(name: name, arguments: arguments)) }

    /// Enqueues local delivery and attempts outbound delivery, or stages publication during initialization. Returns
    /// separate acceptance flags. The name overload validates the message and may throw.
    @discardableResult public func publish(_ name: String, arguments: [GesMessageArgument] = []) throws -> GesPublishResult { try publish(try .init(name: name, arguments: arguments)) }

    func beginHandler() -> Int {
        budget.reset()
        return random.markBoundary()
    }

    // A function call, with its own step limit; 0 is no limit.
    func beginCall(stepLimit: Int) -> Int {
        budget.reset(stepLimit: stepLimit)
        return random.markBoundary()
    }

    func endBoundary(_ token: Int) -> GesRandomGenerator.BoundaryFault {
        let fault = random.releaseBoundary(token)
        if fault == .limitExceeded { budget.exhaust("MaxRandomScopeDepth", runtimeLimits.maxRandomScopeDepth) }
        return fault
    }

    func reportLimit(_ name: String, _ limit: Int) { observer?.runtimeLimitReached(name, detail: Self.limitDetail(name), limit: limit) }

    // A resolver's not-visible answer, which only the observer learns of (specs/HostRuntime.md#handles).
    func recordHandleNotVisible(_ symbol: String) {
        observer?.runtimeError(.init(phase: .runtime, code: GesDiagnosticCodes.runtimeHandleNotVisible, message: "\(symbol) is not visible to the asking party.", symbol: symbol))
    }

    // What a limit stops, as the C# Runtime words it, so that both CLIs explain a reached limit.
    static func limitDetail(_ name: String) -> String {
        switch name {
        case "MaxProcessedMessagesPerRun": "Message processing limit reached before the host became idle."
        case "MaxQueuedMessages": "Message queue limit reached."
        case "MaxExecutionSteps": "Execution exceeds the configured step limit."
        case "MaxLoopIterations": "Loop iterations exceed the configured limit."
        case "MaxRangeItems": "Range exceeds the configured item limit."
        case "MaxGeneratedCollectionItems": "Generated collection exceeds the configured item limit."
        case "MaxDiceCount": "Dice count exceeds the configured limit."
        case "MaxDiceSides": "Dice side count exceeds the configured limit."
        case "MaxRandomScopeDepth": "Random scopes nest deeper than the configured limit."
        case "MaxValueDepth": "Value nesting exceeds the configured depth."
        case "MaxLiteralInputScalars": "Literal input exceeds the scalar limit."
        case "MaxNamedTimers": "Named timer limit reached."
        default: "Literal parsing exceeds the resource limit."
        }
    }
}
