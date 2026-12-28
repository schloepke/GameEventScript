// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Synchronous observation hooks for host dispatch and failures. Default implementations do nothing.
///
/// Every queued emit, processed publish, received message, delayed send and initialization message carries a host-local
/// send ID: it starts at 1, increases by one per such send and is reported by every callback about that send, from emit,
/// publish or scheduling to each dispatch or discard. 0 reports a send without an ID.
public protocol GesRuntimeObserver {
    /// Observes a local emit, its send ID (0 when not queued) and whether the host accepted it; the default
    /// implementation does nothing.
    func messageEmitted(_ message: GameEventScriptMessage, id: Int64, accepted: Bool)

    /// Observes a publish, its send ID (also without local recipients; 0 when the host did not accept it) and its local
    /// and outbound outcome flags; the default implementation does nothing.
    func messagePublished(_ message: GameEventScriptMessage, id: Int64, result: GesPublishResult)

    /// Observes entry into a selected handler with the dispatched message's send ID; the default implementation does
    /// nothing.
    func dispatchStarted(_ message: GameEventScriptMessage, id: Int64, signatureID: String)

    /// Observes completion of a selected handler with the dispatched message's send ID; the default implementation does
    /// nothing.
    func dispatchCompleted(_ message: GameEventScriptMessage, id: Int64, signatureID: String)

    /// Observes a handler that did not run because one of its `resolved` arguments names a missing object or its
    /// resolver failed (specs/HostRuntime.md#resolved-arguments), with the message's send ID, the stable matched
    /// signature identifier and the zero-based position of that argument. A failure is reported through
    /// `runtimeError(_:)` first. No `dispatchStarted(_:id:signatureID:)` or `dispatchCompleted(_:id:signatureID:)`
    /// follows; the default implementation does nothing.
    func dispatchSkipped(_ message: GameEventScriptMessage, id: Int64, signatureID: String, argument: Int)

    /// Observes a named runtime limit with its configured value and explanatory detail; the default implementation does
    /// nothing.
    func runtimeLimitReached(_ limitName: String, detail: String, limit: Int)

    /// Observes a classified runtime failure; the default implementation does nothing.
    func runtimeError(_ diagnostic: GesDiagnostic)

    /// Observes acceptance of one delayed `emit … after` or `publish … after`, once, when it is scheduled, and each
    /// arming of a repeating `every` timer: the first by its send and each later one when the previous firing completes
    /// or found no recipient. `id` is the send ID that later emit, publish and dispatch callbacks of this message repeat.
    /// `deadline` is the absolute due time in whole microseconds on the host's monotonic clock, the clock
    /// `nextMessageDelay` uses; it is neither a relative delay nor wall-clock time. `publish` distinguishes a publish
    /// from an emit. `name` is the timer name of a named send, a Text or a handle, or Nothing for an unnamed delayed send; `period` is the
    /// repeat period of an `every` timer in whole microseconds, or 0. The default implementation does nothing.
    func messageScheduled(_ message: GameEventScriptMessage, id: Int64, deadline: Int64, publish: Bool, name: GesValue, period: Int64)

    /// Observes one `GameEventScriptHost.reset()`, after the host discarded its queued, delayed and active work without
    /// reporting those entries individually. The default implementation does nothing.
    func hostReset()

    /// Observes removal of a queued, pending-initialization or delayed message before it was dispatched, for example
    /// because an initialization failed, by its send ID. A dispatched or due message is not reported here; its ordinary
    /// callbacks follow. The default implementation does nothing.
    func messageDiscarded(id: Int64)

    /// Observes the commit of a transaction block of this host (specs/HostRuntime.md#transactions), after its writes are
    /// in the stores. The default implementation does nothing.
    ///
    /// - Parameters:
    ///   - id: The host-local transaction id, which the block's `@Transaction` carries as `@id`.
    ///   - delta: The change of the logical bytes the host's storage uses; negative when the block freed bytes.
    func transactionCommitted(id: Int64, delta: Int64)

    /// Observes the rejection of a transaction block of this host, which applied none of its writes. A rejection is not a
    /// runtime error: the handler goes on. The default implementation does nothing.
    ///
    /// - Parameters:
    ///   - id: The host-local transaction id, which the block's `@Transaction` carries as `@id`.
    ///   - reason: Why the block was rejected.
    func transactionRejected(id: Int64, reason: GesTransactionReason)

    /// Observes a compensation that did not undo a transaction of this host (specs/HostRuntime.md#compensation): the owner
    /// answered it with a reason, or no answer arrived within the change request timeout. The default implementation does
    /// nothing.
    ///
    /// - Parameters:
    ///   - id: This host's transaction id of the compensated block.
    ///   - part: The part of the transaction; 0 for a single change request.
    ///   - reason: `GesTransactionReason.conflict`, `.expired`, `.notFound`, `.notCompensable`, `.ownerLimit` or
    ///     `.unreachable`.
    func compensationFailed(id: Int64, part: Int, reason: GesTransactionReason)

    /// Observes the refusal of a subscription this host held at a change route (specs/HostRuntime.md#subscriptions): the
    /// owner refused it, or the cache had no room for it. The refusal ended the subscription host-wide; no instance holds it
    /// any longer, and the route did not hear an unsubscription. A refusal of a target no instance held, such as a route's
    /// static subscription, is reported too when the target's type has a route. The default implementation does nothing.
    ///
    /// - Parameters:
    ///   - target: The refused target; its type is `GesSubscriptionTarget.typeName`.
    ///   - reason: Why the subscription was refused.
    func subscriptionRefused(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal)

    /// Observes, once per type while the host starts and before any initialization runs, that the `on remove cascade` or `on
    /// remove restrict` of a keyed handle type has no effect here (specs/HostRuntime.md#entries-and-their-root): the host owns
    /// the type or its root, but its own storage does not keep both, so the types' owners must look after the entries of a
    /// removed root. It is no error, and a host that only caches both types does not hear it. The default implementation does
    /// nothing.
    ///
    /// - Parameters:
    ///   - typeName: The name of the keyed type, without `@`.
    ///   - rootName: The name of its root, without `@`.
    func rootRuleInactive(_ typeName: String, rootName: String)

    /// Observes the begin of a call of an exported function through this host (specs/HostRuntime.md#function-calls-of-a-host).
    /// Everything the host reports for the call, its messages included, stands between this and
    /// ``functionCallCompleted(_:status:steps:)``, also beside a paused handler. A refused call reports nothing. The default
    /// implementation does nothing.
    ///
    /// - Parameter function: The called function.
    func functionCallStarted(_ function: GesExportedFunction)

    /// Observes the end of a call of an exported function through this host. The transactions of the call are reported before:
    /// for a completed call its commit and each rejected block with their ids, for any other the rejected blocks and a refused
    /// commit with the id 0, because they enter no log. The default implementation does nothing.
    ///
    /// - Parameters:
    ///   - function: The called function.
    ///   - status: How the call ended.
    ///   - steps: The script steps the call executed.
    func functionCallCompleted(_ function: GesExportedFunction, status: GesFunctionStatus, steps: Int)
}

extension GesRuntimeObserver {
    /// Observes a local emit and its send ID; the default implementation does nothing.
    public func messageEmitted(_ message: GameEventScriptMessage, id: Int64, accepted: Bool) {}

    /// Observes a publish, its send ID and its outcome flags; the default implementation does nothing.
    public func messagePublished(_ message: GameEventScriptMessage, id: Int64, result: GesPublishResult) {}

    /// Observes entry into a selected handler; the default implementation does nothing.
    public func dispatchStarted(_ message: GameEventScriptMessage, id: Int64, signatureID: String) {}

    /// Observes completion of a selected handler; the default implementation does nothing.
    public func dispatchCompleted(_ message: GameEventScriptMessage, id: Int64, signatureID: String) {}

    /// Observes a handler skipped for a missing or failed `resolved` argument; the default implementation does nothing.
    public func dispatchSkipped(_ message: GameEventScriptMessage, id: Int64, signatureID: String, argument: Int) {}

    /// Observes a named runtime limit with its configured value and explanatory detail; the default implementation does
    /// nothing.
    public func runtimeLimitReached(_ limitName: String, detail: String, limit: Int) {}

    /// Observes a classified runtime failure; the default implementation does nothing.
    public func runtimeError(_ diagnostic: GesDiagnostic) {}

    /// Observes acceptance of one delayed send or arming of an `every` timer; the default implementation does nothing.
    public func messageScheduled(_ message: GameEventScriptMessage, id: Int64, deadline: Int64, publish: Bool, name: GesValue, period: Int64) {}

    /// Observes one host reset; the default implementation does nothing.
    public func hostReset() {}

    /// Observes removal of a message before it was dispatched; the default implementation does nothing.
    public func messageDiscarded(id: Int64) {}

    /// Observes the commit of a transaction block; the default implementation does nothing.
    public func transactionCommitted(id: Int64, delta: Int64) {}

    /// Observes the rejection of a transaction block; the default implementation does nothing.
    public func transactionRejected(id: Int64, reason: GesTransactionReason) {}

    /// Observes a compensation that did not undo a transaction; the default implementation does nothing.
    public func compensationFailed(id: Int64, part: Int, reason: GesTransactionReason) {}

    /// Observes the refusal of a subscription; the default implementation does nothing.
    public func subscriptionRefused(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal) {}

    /// Observes an `on remove` rule without effect; the default implementation does nothing.
    public func rootRuleInactive(_ typeName: String, rootName: String) {}

    /// Observes the begin of a function call; the default implementation does nothing.
    public func functionCallStarted(_ function: GesExportedFunction) {}

    /// Observes the end of a function call; the default implementation does nothing.
    public func functionCallCompleted(_ function: GesExportedFunction, status: GesFunctionStatus, steps: Int) {}
}
