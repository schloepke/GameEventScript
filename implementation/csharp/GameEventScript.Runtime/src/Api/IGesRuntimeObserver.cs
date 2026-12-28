// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// Observes synchronous host behavior without participating in dispatch.
/// Implementations must not throw and must not recursively pump the observed host.
/// Every queued emit, processed publish, received message, delayed send and initialization message carries a host-local
/// send ID: it starts at 1, increases by one per such send and is reported by every callback about that send, from emit,
/// publish or scheduling to each dispatch or discard. 0 reports a send without an ID.
/// Every callback has an empty default implementation, so an observer implements only the callbacks it needs.
/// </summary>
public interface IGesRuntimeObserver
{
    /// <summary>
    /// Observes a local emit attempt.
    /// </summary>
    /// <param name="message">The emitted message.</param>
    /// <param name="id">The send ID, or 0 when the emit was not queued.</param>
    /// <param name="accepted">Whether the local queue accepted it.</param>
    void MessageEmitted(GameEventScriptMessage message, long id, bool accepted)
    {
    }

    /// <summary>
    /// Observes a local-plus-outbound publish attempt.
    /// </summary>
    /// <param name="message">The published message.</param>
    /// <param name="id">The send ID, also without local recipients, or 0 when the host did not accept the publish.</param>
    /// <param name="result">The independent local and outbound outcomes.</param>
    void MessagePublished(GameEventScriptMessage message, long id, GesPublishResult result)
    {
    }

    /// <summary>
    /// Observes entry into one matching native or script handler.
    /// </summary>
    /// <param name="message">The message being dispatched.</param>
    /// <param name="id">The send ID of the dispatched message.</param>
    /// <param name="dispatchSignatureId">The stable matched signature identifier.</param>
    void DispatchStarted(GameEventScriptMessage message, long id, string dispatchSignatureId)
    {
    }

    /// <summary>
    /// Observes exit from one handler, including cleanup after a runtime failure or limit.
    /// </summary>
    /// <param name="message">The message that was dispatched.</param>
    /// <param name="id">The send ID of the dispatched message.</param>
    /// <param name="dispatchSignatureId">The stable matched signature identifier.</param>
    void DispatchCompleted(GameEventScriptMessage message, long id, string dispatchSignatureId)
    {
    }

    /// <summary>
    /// Observes a handler that did not run because one of its <c>resolved</c> arguments names a missing object or its
    /// resolver failed (specs/HostRuntime.md#resolved-arguments). No <see cref="DispatchStarted"/> or
    /// <see cref="DispatchCompleted"/> follows; a failure is reported through <see cref="RuntimeError"/> first.
    /// </summary>
    /// <param name="message">The message whose handler was skipped.</param>
    /// <param name="id">The send ID of the message.</param>
    /// <param name="dispatchSignatureId">The stable matched signature identifier.</param>
    /// <param name="argument">The zero-based position of the first missing or failed <c>resolved</c> argument.</param>
    void DispatchSkipped(GameEventScriptMessage message, long id, string dispatchSignatureId, int argument)
    {
    }

    /// <summary>
    /// Observes exhaustion of a configured runtime safety limit.
    /// </summary>
    /// <param name="limitName">The portable limit property name.</param>
    /// <param name="detail">A human-readable explanation.</param>
    /// <param name="limit">The configured limit value.</param>
    void RuntimeLimitReached(string limitName, string detail, int limit)
    {
    }

    /// <summary>
    /// Observes a structured runtime diagnostic.
    /// </summary>
    /// <param name="diagnostic">The language-neutral diagnostic.</param>
    void RuntimeError(GesDiagnostic diagnostic)
    {
    }

    /// <summary>
    /// Observes acceptance of one delayed <c>emit … after</c> or <c>publish … after</c>, once, when it is scheduled, and
    /// each arming of a repeating <c>every</c> timer: the first by its send and each later one when the previous firing
    /// completes or found no recipient.
    /// </summary>
    /// <param name="message">The scheduled message.</param>
    /// <param name="id">The send ID, which later emit, publish and dispatch callbacks of this message repeat.</param>
    /// <param name="deadline">The absolute due time in whole microseconds on the host's monotonic clock, the clock
    /// <see cref="GameEventScriptHost.NextMessageDelay"/> uses; neither a relative delay nor wall-clock time.</param>
    /// <param name="publish">Whether the send is a publish rather than an emit.</param>
    /// <param name="name">The timer name of a named send, a Text or a handle, or Nothing for an unnamed delayed send.</param>
    /// <param name="period">The repeat period of an <c>every</c> timer in whole microseconds, or 0.</param>
    void MessageScheduled(GameEventScriptMessage message, long id, long deadline, bool publish, GesValue name, long period)
    {
    }

    /// <summary>
    /// Observes one <see cref="GameEventScriptHost.Reset"/>, after the host discarded its queued, delayed and active work
    /// without reporting those entries individually.
    /// </summary>
    void HostReset()
    {
    }

    /// <summary>
    /// Observes removal of a queued, pending-initialization or delayed message before it was dispatched, for example
    /// because an initialization failed. A dispatched or due message is not reported here; its ordinary callbacks follow.
    /// </summary>
    /// <param name="id">The send ID of the discarded message.</param>
    void MessageDiscarded(long id)
    {
    }

    /// <summary>
    /// Observes the commit of a transaction block of this host (specs/HostRuntime.md#transactions), after its writes are
    /// in the stores.
    /// </summary>
    /// <param name="id">The host-local transaction id, which the block's <c>@Transaction</c> carries as <c>@id</c>.</param>
    /// <param name="delta">The change of the logical bytes the host's storage uses; negative when the block freed bytes.</param>
    void TransactionCommitted(long id, long delta)
    {
    }

    /// <summary>
    /// Observes the rejection of a transaction block of this host, which applied none of its writes. A rejection is not a
    /// runtime error: the handler goes on.
    /// </summary>
    /// <param name="id">The host-local transaction id, which the block's <c>@Transaction</c> carries as <c>@id</c>.</param>
    /// <param name="reason">Why the block was rejected.</param>
    void TransactionRejected(long id, GesTransactionReason reason)
    {
    }

    /// <summary>
    /// Observes a compensation that did not undo a transaction of this host (specs/HostRuntime.md#compensation): the owner
    /// answered it with a reason, or no answer arrived within the change request timeout.
    /// </summary>
    /// <param name="id">This host's transaction id of the compensated block.</param>
    /// <param name="part">The part of the transaction; 0 for a single change request.</param>
    /// <param name="reason">
    /// <see cref="GesTransactionReason.Conflict"/>, <see cref="GesTransactionReason.Expired"/>,
    /// <see cref="GesTransactionReason.NotFound"/>, <see cref="GesTransactionReason.NotCompensable"/>,
    /// <see cref="GesTransactionReason.OwnerLimit"/> or <see cref="GesTransactionReason.Unreachable"/>.
    /// </param>
    void CompensationFailed(long id, int part, GesTransactionReason reason)
    {
    }

    /// <summary>
    /// Observes the refusal of a subscription this host held at a change route (specs/HostRuntime.md#subscriptions): the
    /// owner refused it, or the cache had no room for it. The refusal ended the subscription host-wide; no instance holds it
    /// any longer, and the route did not hear an unsubscription. A refusal of a target no instance held, such as a route's
    /// static subscription, is reported too when the target's type has a route.
    /// </summary>
    /// <param name="target">The refused target; its type is <see cref="GesSubscriptionTarget.TypeName"/>.</param>
    /// <param name="reason">Why the subscription was refused.</param>
    void SubscriptionRefused(GesSubscriptionTarget target, GesSubscriptionRefusal reason)
    {
    }

    /// <summary>
    /// Observes, once per type while the host starts and before any initialization runs, that the <c>on remove cascade</c> or
    /// <c>on remove restrict</c> of a keyed handle type has no effect here (specs/HostRuntime.md#entries-and-their-root): the
    /// host owns the type or its root, but its own storage does not keep both, so the types' owners must look after the
    /// entries of a removed root. It is no error, and a host that only caches both types does not hear it.
    /// </summary>
    /// <param name="typeName">The name of the keyed type, without <c>@</c>.</param>
    /// <param name="rootName">The name of its root, without <c>@</c>.</param>
    void RootRuleInactive(string typeName, string rootName)
    {
    }

    /// <summary>
    /// Observes the begin of a call of an exported function through this host (specs/HostRuntime.md#function-calls-of-a-host).
    /// Everything the host reports for the call, its messages included, stands between this and
    /// <see cref="FunctionCallCompleted"/>, also beside a paused handler. A refused call reports nothing.
    /// </summary>
    /// <param name="function">The called function.</param>
    void FunctionCallStarted(GesExportedFunction function)
    {
    }

    /// <summary>
    /// Observes the end of a call of an exported function through this host. The transactions of the call are reported before:
    /// for a completed call its commit and each rejected block with their ids, for any other the rejected blocks and a refused
    /// commit with the id 0, because they enter no log.
    /// </summary>
    /// <param name="function">The called function.</param>
    /// <param name="status">How the call ended.</param>
    /// <param name="steps">The script steps the call executed.</param>
    void FunctionCallCompleted(GesExportedFunction function, GesFunctionStatus status, int steps)
    {
    }
}
