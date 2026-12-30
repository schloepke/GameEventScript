// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// What scripts of a host may do with the store of an external handle type (specs/Language.md#ownership), as the
/// compiler is told with <c>GesProgramBuilder.WithHandleAccess</c>.
/// </summary>
public enum GesHandleAccess
{
    /// <summary>Not known at compile time: a block that writes the type compiles, and the host decides when it runs.</summary>
    Unknown,

    /// <summary>The host owns the type through a writable source, so its blocks commit changes to it.</summary>
    Writable,

    /// <summary>
    /// Another host owns the type and accepts changes to it: this host serves it from a cache, and a block that writes it
    /// sends its owner a change request (specs/HostRuntime.md#change-requests).
    /// </summary>
    AcceptsChanges,

    /// <summary>The type is read only for scripts, its owner included; a block that writes it is a compile error.</summary>
    ReadOnly,

    /// <summary>
    /// Another host owns the type and accepts no changes to it: this host serves it from a cache that subscriptions keep
    /// current (specs/HostRuntime.md#subscriptions), and a block that writes it is a compile error.
    /// </summary>
    Cached,
}

/// <summary>How a <see cref="GesHandleChange"/> changed an entry.</summary>
public enum GesHandleChangeKind
{
    /// <summary>The entry was created.</summary>
    Created,

    /// <summary>The fields of an existing entry changed.</summary>
    Changed,

    /// <summary>The entry was removed.</summary>
    Removed,
}

/// <summary>
/// One changed entry of a native source: reported by the embedding (<see cref="GameEventScriptHost.ReportChanges"/>) or
/// committed by the host through a writable source (<see cref="IGesHandleSource.Commit"/>).
/// </summary>
public readonly struct GesHandleChange
{
    /// <summary>Creates a change without a state, as a report gives it.</summary>
    /// <param name="kind">How the entry changed.</param>
    /// <param name="handle">The entry's handle, without version, ref or projection.</param>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    public GesHandleChange(GesHandleChangeKind kind, GesHandle handle)
        : this(kind, handle, default)
    {
    }

    /// <summary>Creates a change with the entry's new state.</summary>
    /// <param name="kind">How the entry changed.</param>
    /// <param name="handle">The entry's handle, without version, ref or projection.</param>
    /// <param name="state">The new state Record; Nothing for a removal.</param>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    public GesHandleChange(GesHandleChangeKind kind, GesHandle handle, GesValue state)
        : this(kind, handle, state, "")
    {
    }

    /// <summary>Creates a change of one view of a type another host shares in several views.</summary>
    /// <param name="kind">How the entry changed in the view.</param>
    /// <param name="handle">The entry's handle, without version, ref or projection.</param>
    /// <param name="state">The new state Record; Nothing for a removal and in a report.</param>
    /// <param name="projection">The view's projection without <c>:</c>; empty for the full state.</param>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> or <paramref name="projection"/> is <see langword="null"/>.</exception>
    public GesHandleChange(GesHandleChangeKind kind, GesHandle handle, GesValue state, string projection)
    {
        Kind = kind;
        Handle = handle ?? throw new ArgumentNullException(nameof(handle));
        State = state;
        _projection = projection ?? throw new ArgumentNullException(nameof(projection));
    }

    /// <summary>Gets how the entry changed.</summary>
    public GesHandleChangeKind Kind { get; }

    /// <summary>Gets the entry's handle.</summary>
    public GesHandle Handle { get; }

    /// <summary>
    /// Gets the entry's new state Record, normalized to the state schema, in a commit; Nothing for a removal and in a
    /// report, whose states the host reads from the source.
    /// </summary>
    public GesValue State { get; }

    private readonly string? _projection;

    /// <summary>
    /// Gets the view the entry changed in, for a cached type with several views (<see cref="IGesChangeRoute.HasViews"/>): its
    /// projection without <c>:</c>, or empty for the full state. Only the sends that watch this view fire. Empty for every other type.
    /// </summary>
    public string Projection => _projection ?? "";
}

/// <summary>
/// A native source a host owns a handle type through (specs/HostRuntime.md#sources): it reads the objects as an
/// authoritative <see cref="IGesHandleResolver"/> and takes the changes the host's transaction blocks commit.
/// Register it with <see cref="GesHostBuilder.WithHandleSource"/>; a read-only native source is a plain authoritative
/// resolver registered with <see cref="GesHostBuilder.WithHandleResolver"/>.
/// </summary>
public interface IGesHandleSource : IGesHandleResolver
{
    /// <summary>
    /// Takes the changes one committed transaction block made to this source's type, in key order, each with its new
    /// state. The host calls it on its serial path after the block passed every rule and the storage limit, and before
    /// it logs the transaction. Afterwards the source reads the changes; it reports none of them again. Throwing rejects
    /// the block with <c>#sourceFailed</c>, and the host changes nothing. A block writes the types of at most one
    /// source; one that writes several is rejected with <c>#severalSources</c> before any call.
    /// </summary>
    /// <param name="changes">The changes; valid only during this invocation.</param>
    void Commit(IReadOnlyList<GesHandleChange> changes);
}
