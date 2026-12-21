// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// Host-owned context shared by native and GameEventScript handlers.
/// </summary>
public sealed class GesContext
{
    private readonly GameEventScriptHost _host;
    private readonly IGesRuntimeObserver? _runtimeObserver;

    internal GesContext(GameEventScriptHost host, GesRandomGenerator random, GesRuntimeLimits runtimeLimits, IGesExtensionRegistry extensionRegistry, IGesRuntimeObserver? runtimeObserver)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        Random = random ?? throw new ArgumentNullException(nameof(random));
        RuntimeLimits = runtimeLimits ?? throw new ArgumentNullException(nameof(runtimeLimits));
        ExtensionRegistry = extensionRegistry ?? GesEmptyExtensionRegistry.Instance;
        _runtimeObserver = runtimeObserver;
        RuntimeBudget = new GesRuntimeBudget(this, RuntimeLimits);
    }

    /// <summary>
    /// Gets the host-owned random generator currently scoped to this callback.
    /// </summary>
    public GesRandomGenerator Random { get; }
    /// <summary>
    /// Gets the immutable runtime limits configured for the owning host.
    /// </summary>
    public GesRuntimeLimits RuntimeLimits { get; }
    /// <summary>
    /// Gets the extension registry used when programs are linked into the owning host.
    /// </summary>
    public IGesExtensionRegistry ExtensionRegistry { get; }
    /// <summary>
    /// Gets the number of logical messages waiting in the host queue.
    /// </summary>
    public int PendingMessageCount => _host.PendingMessageCount;

    // The host's internal stores and transactions.
    internal GesStorage Storage => _host.Storage;

    // The host's wall clock reading of the running logical message in milliseconds since 1970-01-01T00:00Z (specs/HostRuntime.md#wall-clock).
    internal long WallMilliseconds => _host.ReadWallClock();

    internal IGesRuntimeObserver? RuntimeObserver => _runtimeObserver;
    /// <summary>
    /// Gets a value indicating whether the host has neither active nor queued work.
    /// </summary>
    public bool IsIdle => _host.IsIdle;

    internal GesRuntimeBudget RuntimeBudget { get; }
    internal bool Send(GameEventScriptMessage message, bool publish, long microseconds) => _host.SendFromContext(message, publish, microseconds);

    // The timer name is a string or a GesHandle; a handle name differs from every Text name.
    internal bool SendNamed(GameEventScriptMessage message, bool publish, long microseconds, object name, bool repeat)
        => _host.SendNamedFromContext(message, publish, microseconds, name, repeat);

    internal bool CancelTimers(int mode, object? name) => _host.CancelFromContext(mode, name);

    // A subscription of the running instance to a store (handle null) or a handle's target (specs/HostRuntime.md#subscriptions).
    internal bool Subscribe(string typeName, GesHandle? handle, bool root) => _host.SubscribeFromContext(typeName, handle, root, true);

    internal bool Unsubscribe(string typeName, GesHandle? handle, bool root) => _host.SubscribeFromContext(typeName, handle, root, false);

    // A deferred send that waits for a condition on a handle (specs/HostRuntime.md#deferred-sends).
    internal bool Watch(GameEventScriptMessage message, bool publish, GesWatchCondition condition, bool every, object? name, GesHandle? key, string typeName, int boundIndex)
        => _host.WatchFromContext(message, publish, condition, every, name, key, typeName, boundIndex);

    internal void FireStoreWatchers() => _host.FireStoreWatchers();

    internal void SendChange() => _host.SendChangeFromContext();

    // Script sends hold no refs, so they skip the check of the public entry points.
    internal bool EmitUnchecked(GameEventScriptMessage message) => !string.IsNullOrWhiteSpace(message.Name) && _host.EmitFromContext(message);

    internal GesPublishResult PublishUnchecked(GameEventScriptMessage message) => string.IsNullOrWhiteSpace(message.Name) ? default : _host.PublishFromContext(message);

    /// <summary>
    /// Enqueues a message for local host dispatch without invoking the publish sink.
    /// </summary>
    /// <param name="message">The immutable message to enqueue.</param>
    /// <returns><see langword="true"/> when the local queue accepted the message; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public bool Emit(GameEventScriptMessage message)
    {
        _ = message ?? throw new ArgumentNullException(nameof(message));
        GameEventScriptHost.RejectRefs(message);
        return EmitUnchecked(message);
    }

    /// <summary>
    /// Creates and locally enqueues an argumentless message.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <returns><see langword="true"/> when the local queue accepted the message; otherwise <see langword="false"/>.</returns>
    public bool Emit(string message) => Emit(GameEventScriptMessage.Create(message));
    /// <summary>
    /// Creates and locally enqueues a message with ordered arguments.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <param name="arguments">The ordered argument pairs; their order is part of the message signature.</param>
    /// <returns><see langword="true"/> when the local queue accepted the message; otherwise <see langword="false"/>.</returns>
    public bool Emit(string message, IReadOnlyList<GesMessageArgument> arguments) => Emit(GameEventScriptMessage.Create(message, arguments));

    /// <summary>
    /// Enqueues a message locally and then offers it to the configured synchronous publish sink.
    /// </summary>
    /// <param name="message">The immutable message to publish.</param>
    /// <returns>The independent local and outbound acceptance result.</returns>
    /// <remarks>A sink rejection or exception never rolls back successful local enqueue.</remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is <see langword="null"/>.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesPublishResult Publish(GameEventScriptMessage message)
    {
        _ = message ?? throw new ArgumentNullException(nameof(message));
        GameEventScriptHost.RejectRefs(message);
        return PublishUnchecked(message);
    }

    /// <summary>
    /// Creates and publishes an argumentless message.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <returns>The independent local and outbound acceptance result.</returns>
    public GesPublishResult Publish(string message) => Publish(GameEventScriptMessage.Create(message));
    /// <summary>
    /// Creates and publishes a message with ordered arguments.
    /// </summary>
    /// <param name="message">The portable message name.</param>
    /// <param name="arguments">The ordered argument pairs; their order is part of the message signature.</param>
    /// <returns>The independent local and outbound acceptance result.</returns>
    public GesPublishResult Publish(string message, IReadOnlyList<GesMessageArgument> arguments) => Publish(GameEventScriptMessage.Create(message, arguments));

    internal GesRandomGenerator.ScopeBoundary BeginHandler()
    {
        RuntimeBudget.Reset();
        return Random.MarkScopeBoundary();
    }

    internal GesRandomGenerator.ScopeBoundary BeginRandomBoundary()
        => Random.MarkScopeBoundary();

    internal GesRandomGenerator.ScopeBoundaryFault EndRandomBoundary(GesRandomGenerator.ScopeBoundary boundary)
    {
        var fault = Random.ReleaseScopeBoundary(boundary);
        if (fault == GesRandomGenerator.ScopeBoundaryFault.LimitExceeded)
        {
            RuntimeBudget.Exhaust(
                nameof(GesRuntimeLimits.MaxRandomScopeDepth),
                "Random scope depth exceeds the configured limit.",
                RuntimeLimits.MaxRandomScopeDepth);
        }
        return fault;
    }

    internal void RecordRandomScopeLimitReached()
        => RuntimeBudget.Exhaust(
            nameof(GesRuntimeLimits.MaxRandomScopeDepth),
            "Random scope depth exceeds the configured limit.",
            RuntimeLimits.MaxRandomScopeDepth);

    internal void RecordRuntimeLimitReached(string limitName, string detail, int limit)
        => _runtimeObserver?.RuntimeLimitReached(limitName, detail, limit);

    // A resolver's not-visible answer, which only the observer learns of (specs/HostRuntime.md#handles).
    internal void RecordHandleNotVisible(string symbol)
        => _runtimeObserver?.RuntimeError(new GesDiagnostic(GesDiagnosticPhase.Runtime, GesDiagnosticCodes.RuntimeHandleNotVisible,
            $"{symbol} is not visible to the asking party.", Symbol: symbol));
}
