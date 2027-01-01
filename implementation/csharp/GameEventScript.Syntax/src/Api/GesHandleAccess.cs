// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>
/// What scripts of a host may do with the store of an external handle type (specs/Language.md#ownership), as the
/// validation is told with <see cref="GesScriptValidator.WithHandleAccess"/>.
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
