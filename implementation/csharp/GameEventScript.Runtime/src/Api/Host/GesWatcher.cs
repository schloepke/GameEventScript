// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>What a deferred send watches: one entry, the parts of one root, a whole store or one transaction.</summary>
internal enum GesWatchMode
{
    Entry,
    Parts,
    Store,
    Transaction
}

/// <summary>
/// One <c>emit|publish on … of</c> of a sending instance (specs/HostRuntime.md#deferred-sends). The host keeps it in setup
/// order while it watches; a named one stays registered under the instance and the name until its last firing starts
/// dispatch, it is cancelled or replaced, or its instance detaches.
/// </summary>
internal sealed class GesWatcher(GesProgramInstance instance, object? name, bool publish, GameEventScriptMessage message, GesProgramInstance? owner,
    GesWatchCondition condition, bool every, GesWatchMode mode, string typeName, GesHandle? key, int boundIndex, GesInternalStore? store, GesSchema? view = null)
{
    internal GesProgramInstance Instance { get; } = instance;
    // The Text name as a string, the handle name as a GesHandle, or null for an unnamed send.
    internal object? Name { get; } = name;
    internal bool Publish { get; } = publish;
    internal GameEventScriptMessage Message { get; } = message;
    /// <summary>Gets the initializing instance that set the send up, whose failure abandons its firings.</summary>
    internal GesProgramInstance? Owner { get; } = owner;
    internal GesWatchCondition Condition { get; } = condition;
    internal bool Every { get; } = every;
    internal GesWatchMode Mode { get; } = mode;
    internal string TypeName { get; } = typeName;
    /// <summary>Gets the watched handle: the entry, the root's partless handle, or the transaction; null for a whole store.</summary>
    internal GesHandle? Key { get; } = key;
    /// <summary>Gets the message argument the entry that fired replaces, or -1.</summary>
    internal int BoundIndex { get; } = boundIndex;
    /// <summary>Gets the internal store whose commits fire the send, or null for a transaction or a type the host does not store.</summary>
    internal GesInternalStore? Store { get; } = store;
    // The view of a cached type with several views whose changes fire the send, empty for the full state; null for a type
    // without several views (specs/HostRuntime.md#several-views). The bound entry then carries the watched projection.
    internal string? SharedView { get; init; }
    internal string Projection { get; init; } = "";
    // A filtered projection the send watches through: its conditions follow membership (specs/HostRuntime.md#deferred-sends).
    internal GesSchema? View { get; } = view;
    // Whether the watched entry passed the view's rules at the last look; for a store, the members at the last look.
    internal bool Member { get; set; }
    internal SortedSet<GesHandle>? Members { get; set; }
    /// <summary>Gets or sets whether the host's name registry still maps the instance and name to this send.</summary>
    internal bool Registered { get; set; }
    /// <summary>Gets or sets whether the send still waits for events.</summary>
    internal bool Watching { get; set; }
    /// <summary>Gets the queued firings that have not started dispatch, by the entry that fired them.</summary>
    internal List<(GesHandle Key, long Id)> Pending { get; } = [];
}
