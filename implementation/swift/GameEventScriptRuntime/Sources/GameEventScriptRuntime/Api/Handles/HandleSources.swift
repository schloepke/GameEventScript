// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What scripts of a host may do with the store of an external handle type (specs/Language.md#ownership), as the
/// compiler is told with `GesProgramBuilder.withHandleTypes(_:access:)`.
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

/// How a `GesHandleChange` changed an entry.
public enum GesHandleChangeKind: Sendable {
    /// The entry was created.
    case created

    /// The fields of an existing entry changed.
    case changed

    /// The entry was removed.
    case removed
}

/// One changed entry of a native source: reported by the embedding (`GameEventScriptHost.reportChanges(_:)`) or committed
/// by the host through a writable source (`GesHandleSource.commit(_:)`).
public struct GesHandleChange {
    /// How the entry changed.
    public let kind: GesHandleChangeKind
    /// The entry's handle.
    public let handle: GesHandle
    /// The entry's new state Record, normalized to the state schema, in a commit; Nothing for a removal and in a report,
    /// whose states the host reads from the source.
    public let state: GesValue
    /// The view the entry changed in, for a cached type with several views (`GesChangeRoute.hasViews(_:)`): its projection
    /// without `:`, or empty for the full state. Only the sends that watch this view fire. Empty for every other type.
    public let projection: String

    /// Creates a change, without a state as a report gives it or with the entry's new state.
    ///
    /// - Parameters:
    ///   - kind: How the entry changed.
    ///   - handle: The entry's handle, without version, ref or projection.
    ///   - state: The new state Record; Nothing for a removal and in a report.
    ///   - projection: The view the entry changed in, for a type another host shares in several views, without `:`; empty for
    ///     the full state.
    public init(kind: GesHandleChangeKind, handle: GesHandle, state: GesValue = .nothing, projection: String = "") {
        self.kind = kind
        self.handle = handle
        self.state = state
        self.projection = projection
    }
}

/// A native source a host owns a handle type through (specs/HostRuntime.md#sources): it reads the objects as an
/// authoritative `GesHandleResolver` and takes the changes the host's transaction blocks commit. Register it with
/// `GesHostBuilder.withHandleSource(_:for:)`; a read-only native source is a plain authoritative resolver registered
/// with `GesHostBuilder.withHandleResolver(_:for:)`.
public protocol GesHandleSource: GesHandleResolver {
    /// Takes the changes one committed transaction block made to this source's type, in key order, each with its new
    /// state. The host calls it on its serial path after the block passed every rule and the storage limit, and before it
    /// logs the transaction. Afterwards the source reads the changes; it reports none of them again.
    ///
    /// - Parameter changes: The changes; valid only during this invocation.
    /// - Throws: Any error, which rejects the block with `#sourceFailed`, and the host changes nothing. A block writes the
    ///   types of at most one source; one that writes several is rejected with `#severalSources` before any call. A
    ///   `GesFatalRuntimeError` ends the handler with its own diagnostic.
    func commit(_ changes: [GesHandleChange]) throws
}
