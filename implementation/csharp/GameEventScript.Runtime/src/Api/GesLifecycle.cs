// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// Represents one host-local loading of a reusable immutable program.
/// </summary>
public sealed class GesProgramInstance
{
    private readonly GameEventScriptHost _host;
    private readonly long _registrationId;

    internal GesProgramInstance(GameEventScriptHost host, long registrationId, GameEventScriptProgram program, GesLinkedProgram linkedProgram, long loadPosition)
    {
        LoadPosition = loadPosition;
        _host = host;
        _registrationId = registrationId;
        Program = program;
        LinkedProgram = linkedProgram;
    }

    /// <summary>
    /// Gets the immutable portable program from which this instance was linked.
    /// </summary>
    public GameEventScriptProgram Program { get; }
    /// <summary>
    /// Gets whether this instance still contributes handlers to future message snapshots.
    /// </summary>
    public bool IsAttached => _host.IsInstanceAttached(_registrationId);
    /// <summary>Gets the initialization outcome, or null until initialization completes. The result remains available after detachment.</summary>
    public GesStartResult? StartResult { get; internal set; }
    internal long RegistrationId => _registrationId;
    // The number of this load among those of the host, from 1.
    internal long LoadPosition { get; }
    internal GesLinkedProgram LinkedProgram { get; }
    internal GesProgramInstance? NextRegistration { get; set; }

    // The sorted initialization handlers, which a host reset queues again; null without an initialization handler.
    internal GesSubscriptionEntry[]? Initialization { get; set; }

    /// <summary>
    /// Idempotently removes this instance's handlers from future message snapshots.
    /// </summary>
    /// <returns><see langword="true"/> only when this call performed the detach.</returns>
    /// <remarks>Handlers already captured by queued messages continue to run.</remarks>
    public bool Detach() => _host.DetachInstance(_registrationId);

    /// <summary>
    /// Prepares a function the program exports for calls through the host, which may read and change its stores and send
    /// (specs/HostRuntime.md#function-calls-of-a-host).
    /// </summary>
    /// <param name="name">The function's name.</param>
    /// <param name="labels">The argument labels in order, <c>_</c> or <see langword="null"/> for a positional one; <see langword="null"/> for no arguments.</param>
    /// <param name="stepLimit">The positive number of steps a call may execute, or <see langword="null"/> for <see cref="GesRuntimeLimits.MaxExecutionSteps"/> of the host.</param>
    /// <param name="seed">The seed of the function's random state, or <see langword="null"/> to derive it from the host's seed, the position of this load and the signature.</param>
    /// <returns>The prepared function, which can be called while the host is ready and executes nothing.</returns>
    /// <remarks>
    /// Each call is one transaction: its changes, sends and subscriptions take effect together when it completes, or not at all.
    /// Preparing is allowed at any time. After <see cref="Detach"/> every call is refused.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesDynamicLinkException">The program exports no such function (<c>link.missingExportedFunction</c>), or it needs more registers or call depth than the limits allow.</exception>
    public GesPreparedFunction PrepareFunction(string name, IReadOnlyList<string?>? labels = null, int? stepLimit = null, long? seed = null)
        => _host.PrepareFunction(this, name, labels, stepLimit, seed);
}

/// <summary>
/// Represents one host-local native message subscription.
/// </summary>
public sealed class GesSubscription
{
    private readonly GameEventScriptHost _host;
    private readonly long _registrationId;

    internal GesSubscription(GameEventScriptHost host, long registrationId)
    {
        _host = host;
        _registrationId = registrationId;
    }

    /// <summary>
    /// Gets whether this subscription still contributes to future message snapshots.
    /// </summary>
    public bool IsSubscribed => _host.IsSubscriptionRegistered(_registrationId);

    internal long RegistrationId => _registrationId;

    /// <summary>
    /// Idempotently removes this handler from future message snapshots.
    /// </summary>
    /// <returns><see langword="true"/> only when this call performed the removal.</returns>
    /// <remarks>Handlers already captured by queued messages continue to run.</remarks>
    public bool Unsubscribe() => _host.Unsubscribe(_registrationId);
}
