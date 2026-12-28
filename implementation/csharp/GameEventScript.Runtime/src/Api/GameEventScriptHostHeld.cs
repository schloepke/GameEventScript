// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

// Messages held until the `resolved` arguments their handlers read are current (specs/HostRuntime.md#resolved-arguments).
public sealed partial class GameEventScriptHost
{
    // One held message: its captured plan with the answers received so far, the route it arrived on and the handles
    // whose answers are still pending.
    private sealed class HeldMessage(GesPendingMessage pending, long source, int route, bool routed)
    {
        internal GesPendingMessage Pending = pending;
        internal long Source { get; } = source;
        internal int Route { get; } = route;
        internal bool Routed { get; } = routed;
        internal List<GesHandle> Waiting { get; } = new();
    }

    // Marks the held messages for another ask once a resolver reports arrived answers.
    private sealed class HeldWaiter(GameEventScriptHost host) : IGesHandleWaiter
    {
        public void Arrived() => host._heldArrived = true;
    }

    // Held messages per route in arrival order; messages without a route wait on their own.
    private Dictionary<(long Source, int Route), List<HeldMessage>>? _heldRoutes;
    private List<HeldMessage>? _heldUnrouted;
    private int _heldCount;
    private bool _heldArrived;
    private HeldWaiter? _heldWaiter;
    private List<GesSubscriptionEntry>? _resolvingEntries;
    private List<(GesHandleBinding Binding, GesHandle Handle)>? _heldAsks;
    private GesHandleResolveBatch? _heldBatch;
    private GesHandleResolveCall? _heldCall;

    /// <summary>Gets the number of messages held until the state their <c>resolved</c> arguments read is current.</summary>
    /// <remarks>Held messages count towards <see cref="PendingMessageCount"/> and the queue limit.</remarks>
    public int HeldMessageCount => _heldCount;

    /// <summary>Gets the number of handler dispatches skipped because a <c>resolved</c> argument was missing or its resolver failed.</summary>
    /// <remarks>Each skip is also reported through <see cref="IGesRuntimeObserver.DispatchSkipped"/>; the count survives <see cref="Reset"/>.</remarks>
    public long SkippedDispatchCount { get; private set; }

    /// <summary>
    /// Enqueues one externally received message on an ordered route, for local dispatch only
    /// (specs/HostRuntime.md#resolved-arguments).
    /// </summary>
    /// <param name="message">The immutable message to enqueue.</param>
    /// <param name="source">The host-local number of the connection or party the message came from.</param>
    /// <param name="route">The order key within the source: messages of one route are dispatched in arrival order.</param>
    /// <param name="latestReplaces">Whether this message replaces the held messages of the same route and signature that wait for state.</param>
    /// <returns><see langword="true"/> when the host accepted the message, queued or held; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    /// A message whose captured handlers mark an argument <c>resolved</c> asks the resolvers for current state through
    /// <see cref="IGesHandleResolver.ResolveCurrent"/>; while an answer is pending, the message and every later message of
    /// its route are held outside the queue. This method never invokes the publish sink or pumps the host.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public bool Receive(GameEventScriptMessage message, long source, int route, bool latestReplaces)
    {
        _ = message ?? throw new ArgumentNullException(nameof(message));
        RejectRefs(message);
        if (!IsReady || message.Name.Length == 0 || GesSystemEndpoints.IsInitializationName(message.Name)) return false;
        _heldNextRoute = (source, route, latestReplaces);
        try { return EnqueueMessage(message) != 0; }
        finally { _heldNextRoute = null; }
    }

    /// <summary>Drops the held messages of one source, for example when its connection closes.</summary>
    /// <param name="source">The source number passed to <see cref="Receive(GameEventScriptMessage, long, int, bool)"/>.</param>
    /// <returns>The number of dropped messages; each is reported through <see cref="IGesRuntimeObserver.MessageDiscarded"/>.</returns>
    public int DiscardHeld(long source)
    {
        if (_heldRoutes is not { Count: > 0 } routes) return 0;
        List<(long, int)>? keys = null;
        foreach (var key in routes.Keys) if (key.Source == source) (keys ??= new()).Add(key);
        if (keys is null) return 0;
        var dropped = 0;
        foreach (var key in keys)
        {
            var held = routes[key];
            routes.Remove(key);
            _heldCount -= held.Count;
            dropped += held.Count;
            foreach (var message in held) _observer?.MessageDiscarded(message.Pending.Id);
        }

        return dropped;
    }

    // The route of the message Receive is enqueueing, or null for local and unrouted messages.
    private (long Source, int Route, bool Latest)? _heldNextRoute;

    // Queues the message, or holds it while an answer for its `resolved` arguments is pending or an earlier message of its
    // route is held. False when the message was dropped.
    private bool Admit(GesPendingMessage pending)
    {
        var route = _heldNextRoute;
        List<HeldMessage>? routeHeld = null;
        if (route is { } key && _heldRoutes is { } routes) routes.TryGetValue((key.Source, key.Route), out routeHeld);
        if (routeHeld is null && !pending.HasResolving())
        {
            _queue.Enqueue(pending);
            return true;
        }

        var held = new HeldMessage(pending, route?.Source ?? 0, route?.Route ?? 0, route is not null);
        _operationDepth++;
        try { Ask(held, initial: true); }
        finally { _operationDepth--; }

        if (routeHeld is null && held.Waiting.Count == 0)
        {
            _queue.Enqueue(held.Pending);
            return true;
        }

        if (route is { } routed)
        {
            routeHeld ??= (_heldRoutes ??= new())[(routed.Source, routed.Route)] = new List<HeldMessage>();
            routeHeld.Add(held);
        }
        else
        {
            (_heldUnrouted ??= new()).Add(held);
        }

        _heldCount++;
        return true;
    }

    // Drops the held messages of the route with the signature a latest-replaces message carries, before the queue limit
    // is checked, so a replacing message also finds room in a full queue.
    private void ReplaceLatest(string signatureId)
    {
        if (_heldNextRoute is not { Latest: true } route || _heldRoutes is not { } routes) return;
        if (!routes.TryGetValue((route.Source, route.Route), out var routeHeld)) return;
        for (var index = routeHeld.Count - 1; index >= 0; index--)
        {
            var message = routeHeld[index];
            if (!string.Equals(message.Pending.Message.SignatureId, signatureId, StringComparison.Ordinal)) continue;
            routeHeld.RemoveAt(index);
            _heldCount--;
            _operationDepth++;
            try { _observer?.MessageDiscarded(message.Pending.Id); }
            finally { _operationDepth--; }
        }

        // Resolved messages that waited only for a dropped one go to the queue in their order; an empty route holds nothing
        // back, so the replacing message is admitted as if the route had never held one.
        var released = 0;
        while (released < routeHeld.Count && routeHeld[released].Waiting.Count == 0)
        {
            _heldCount--;
            _queue.Enqueue(routeHeld[released].Pending);
            released++;
        }

        routeHeld.RemoveRange(0, released);
        if (routeHeld.Count == 0) routes.Remove((route.Source, route.Route));
    }

    // Asks the cache resolvers for the current state of the message's `resolved` arguments, first all of them, later
    // those still pending. A resolver that fails, or answers invalidly, fails its handles in the message's snapshot, so
    // the handlers that mark them are skipped with the failure when the message is dispatched; nothing escapes Receive.
    private void Ask(HeldMessage held, bool initial)
    {
        var asks = _heldAsks ??= new();
        asks.Clear();
        if (initial)
        {
            var entries = _resolvingEntries ??= new();
            entries.Clear();
            if (!held.Pending.CollectResolving(entries)) return;
            var arguments = held.Pending.Message.Arguments;
            foreach (var entry in entries)
            {
                foreach (var position in entry.ResolvedArguments!)
                {
                    if (position >= arguments.Count || arguments.ValueAt(position).ObjectValue is not GesHandle handle) continue;
                    if (HeldBinding(handle) is not { } binding || binding.Resolver.Authority != GesHandleAuthority.Cache || !binding.Type.HasState) continue;
                    if (Contains(asks, handle)) continue;
                    if (binding.Type.TakesId(handle)) asks.Add((binding, handle));
                    else (held.Pending.Snapshot ??= new GesHeldSnapshot()).Add(binding, handle, default);
                }
            }

            entries.Clear();
        }
        else
        {
            foreach (var handle in held.Waiting)
                if (HeldBinding(handle) is { } binding) asks.Add((binding, handle));
            held.Waiting.Clear();
        }

        if (asks.Count == 0) return;
        var snapshot = held.Pending.Snapshot ??= new GesHeldSnapshot();
        var batch = _heldBatch ??= new GesHandleResolveBatch();
        var waiter = _heldWaiter ??= new HeldWaiter(this);
        try
        {
            for (var start = 0; start < asks.Count; start++)
            {
                var binding = asks[start].Binding;
                if (start > 0 && Asked(asks, start, binding)) continue;
                try
                {
                    for (var index = start; index < asks.Count; index++)
                    {
                        if (!ReferenceEquals(asks[index].Binding, binding)) continue;
                        var handle = asks[index].Handle;
                        var holding = HandleCache.Find(binding.Type, handle, 0);
                        var call = batch.Add(handle, binding.Type, Projection(binding, handle), 0, holding is null ? default : holding.AnswerVersion);
                        if (!initial) call.MarkRepeated();
                    }

                    GesDiagnostic? failure = null;
                    try
                    {
                        binding.Resolver.ResolveCurrent(batch, waiter);
                    }
                    catch (GesFatalRuntimeException exception)
                    {
                        failure = exception.Diagnostic;
                    }
                    catch (Exception exception)
                    {
                        var first = batch[0].Handle;
                        failure = GesHandleStates.Fault(GesDiagnosticCodes.RuntimeHandleResolveFailed, $"The resolver of @{first.TypeName} failed.", first.ToString(), exception).Diagnostic;
                    }

                    for (var index = 0; index < batch.Count; index++)
                    {
                        var call = batch[index];
                        if (failure is not null)
                        {
                            snapshot.Fail(binding, call.Handle, failure);
                            continue;
                        }

                        if (call.Answer == GesHandleResolveCall.AnswerKind.Pending)
                        {
                            held.Waiting.Add(call.Handle);
                            continue;
                        }

                        try
                        {
                            var holding = HandleCache.Find(binding.Type, call.Handle, 0);
                            var state = holding is null ? GesHandleStates.Check(binding.Type, call, ModelChecks) : GesHandleStates.Check(binding.Type, call, ModelChecks, holding.State);
                            HandleCache.Store(binding.Type, call.Handle, 0, state, holding);
                            if (state.NotVisible) _context.RecordHandleNotVisible(call.Handle.ToString());
                            snapshot.Add(binding, call.Handle, state);
                        }
                        catch (GesVmException exception)
                        {
                            snapshot.Fail(binding, call.Handle, exception.Diagnostic);
                        }
                    }
                }
                finally
                {
                    batch.End();
                }
            }
        }
        finally
        {
            asks.Clear();
        }
    }

    private static bool Contains(List<(GesHandleBinding Binding, GesHandle Handle)> asks, GesHandle handle)
    {
        foreach (var ask in asks) if (GesHandleStateComparer.Instance.Equals(ask.Handle, handle)) return true;
        return false;
    }

    // Whether an earlier ask of the list used the binding, so its batch already ran.
    private static bool Asked(List<(GesHandleBinding Binding, GesHandle Handle)> asks, int end, GesHandleBinding binding)
    {
        for (var index = 0; index < end; index++) if (ReferenceEquals(asks[index].Binding, binding)) return true;
        return false;
    }

    private static GesSchema? Projection(GesHandleBinding binding, GesHandle handle)
        => handle.Projection.Length == 0 ? null : binding.Type.FindProjection(handle.Projection);

    private GesHandleBinding? HeldBinding(GesHandle handle)
        => HandleResolvers is { } resolvers && resolvers.TryGetValue(handle.TypeName, out var binding) ? binding : null;

    // Asks again for the answers still pending once a resolver reported arrivals, and queues every held message whose
    // answers are complete and that no earlier message of its route waits ahead of.
    private void ReleaseHeld()
    {
        _heldArrived = false;
        if (_heldCount == 0) return;
        if (_heldRoutes is { Count: > 0 } routes)
        {
            List<(long, int)>? empty = null;
            foreach (var route in routes)
            {
                Release(route.Value, ordered: true);
                if (route.Value.Count == 0) (empty ??= new()).Add(route.Key);
            }

            if (empty is not null) foreach (var key in empty) routes.Remove(key);
        }

        if (_heldUnrouted is { Count: > 0 } unrouted) Release(unrouted, ordered: false);
    }

    private void Release(List<HeldMessage> held, bool ordered)
    {
        var kept = 0;
        for (var index = 0; index < held.Count; index++)
        {
            var message = held[index];
            var blocked = ordered && kept > 0;
            if (!blocked && message.Waiting.Count > 0) Ask(message, initial: false);

            if (!blocked && message.Waiting.Count == 0)
            {
                _heldCount--;
                _queue.Enqueue(message.Pending);
                continue;
            }

            held[kept++] = message;
        }

        held.RemoveRange(kept, held.Count - kept);
    }

    private void ClearHeld()
    {
        _heldRoutes?.Clear();
        _heldUnrouted?.Clear();
        _heldCount = 0;
        _heldArrived = false;
    }

    // The position of the handler's first `resolved` argument that is missing or failed, so the dispatch is skipped, with
    // the failure; -1 when every one is present. Authoritative resolvers answer here, once per message: the answers and
    // failures join the message's snapshot, so every handler of the message sees the same.
    private (int Argument, GesDiagnostic? Failure) SkippedArgument(GesSubscriptionEntry handler)
    {
        if (handler.ResolvedArguments is not { } positions) return (-1, null);
        var arguments = _activeMessage.Message.Arguments;
        foreach (var position in positions)
        {
            if (position >= arguments.Count || arguments.ValueAt(position).ObjectValue is not GesHandle handle) continue;
            var snapshot = _activeMessage.Snapshot ??= new GesHeldSnapshot();
            if (snapshot.Find(handle, out var failure) is { } missing)
            {
                if (missing) return (position, failure);
                continue;
            }

            if (HeldBinding(handle) is not { } binding) return (position, null);
            if (!binding.Type.HasState) continue;
            GesHandleState state;
            try
            {
                var held = HandleCache.Find(binding.Type, handle, 0);
                state = GesHandleStates.Resolve(binding, _heldCall ??= new GesHandleResolveCall(), handle, Projection(binding, handle), 0, ModelChecks, held);
                HandleCache.Store(binding.Type, handle, 0, state, held);
            }
            catch (GesVmException exception)
            {
                snapshot.Fail(binding, handle, exception.Diagnostic);
                return (position, exception.Diagnostic);
            }
            catch (GesFatalRuntimeException exception)
            {
                snapshot.Fail(binding, handle, exception.Diagnostic);
                return (position, exception.Diagnostic);
            }

            if (state.NotVisible) _context.RecordHandleNotVisible(handle.ToString());
            snapshot.Add(binding, handle, state);
            if (state.State.IsNothing) return (position, null);
        }

        return (-1, null);
    }

    // Skips the handler: a failed `resolved` argument records its failure for the handler first.
    private void SkipDispatch(GesSubscriptionEntry handler, int argument, GesDiagnostic? failure)
    {
        if (failure is not null) RecordRuntimeError(failure with { ProgramName = handler.Instance?.Program.ModuleName, HandlerName = handler.DispatchSignatureId });
        SkippedDispatchCount++;
        _observer?.DispatchSkipped(_activeMessage.Message, _activeMessage.Id, handler.DispatchSignatureId, argument);
    }
}
