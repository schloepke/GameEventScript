// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What scripts of a host may do with the store of an external handle type (specs/Language.md#ownership), as the
/// validation is told with `withHandleAccess(_:for:)`.
public enum GesHandleAccess: Int, Sendable {
    /// Not known at compile time: a block that writes the type compiles, and the host decides when it runs.
    case unknown

    /// The host owns the type through a writable source, so its blocks commit changes to it.
    case writable

    /// Another host owns the type and accepts changes to it: this host serves it from a cache, and a block that writes it
    /// sends its owner a change request (specs/HostRuntime.md#change-requests).
    case acceptsChanges

    /// The type is read only for scripts, its owner included; a block that writes it is a compile error.
    case readOnly

    /// Another host owns the type and accepts no changes to it: this host serves it from a cache that subscriptions keep
    /// current (specs/HostRuntime.md#subscriptions), and a block that writes it is a compile error.
    case cached
}
