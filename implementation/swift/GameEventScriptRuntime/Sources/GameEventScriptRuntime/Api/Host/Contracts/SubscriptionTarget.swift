// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What a subscription covers (specs/HostRuntime.md#subscriptions).
public enum GesSubscriptionKind: Sendable {
    /// The whole store of a type: every entry, present and future.
    case store

    /// A root's parts: every entry of a part type with the root's id.
    case root

    /// One entry.
    case entry
}

/// Why the owner or the cache refused a subscription (specs/HostRuntime.md#subscriptions).
public enum GesSubscriptionRefusal: Sendable {
    /// The subscription would exceed a subscription limit of the owner or the byte limit of the cache.
    case limit

    /// The owner has no object for an entry target. An entry the owner does not show is accepted with a not-visible
    /// initial state instead.
    case missing

    /// The owner cannot list the entries of a store or root target.
    case notEnumerable
}

/// The target of a store subscription that a host sends over a change route (specs/HostRuntime.md#subscriptions): a whole
/// store, a root's parts or one entry. Two targets are equal when they cover the same entries.
public struct GesSubscriptionTarget: Hashable, Sendable, CustomStringConvertible {
    /// The handle type name, without `@`.
    public let typeName: String

    /// What the target covers.
    public let kind: GesSubscriptionKind

    /// The root's partless handle or the entry's handle, without version, reference or projection; nil for a store.
    public let handle: GesHandle?

    private init(typeName: String, kind: GesSubscriptionKind, handle: GesHandle?) {
        self.typeName = typeName
        self.kind = kind
        self.handle = handle
    }

    /// Creates the target of a whole store.
    ///
    /// - Parameter typeName: The handle type name, without `@`.
    /// - Returns: The store target.
    /// - Throws: `GesApiError` when the type name is empty.
    public static func forStore(_ typeName: String) throws(GesApiError) -> GesSubscriptionTarget {
        if typeName.isEmpty { throw GesApiError.invalidArgument("The type name is empty.") }
        return GesSubscriptionTarget(typeName: typeName, kind: .store, handle: nil)
    }

    /// Creates the target of a root's parts or of one entry.
    ///
    /// - Parameters:
    ///   - handle: The handle; its version, reference and projection are dropped.
    ///   - root: Whether the handle names a root whose parts the target covers.
    /// - Returns: The root or entry target.
    /// - Throws: `GesApiError` when `root` is true and the handle has a part.
    public static func forHandle(_ handle: GesHandle, root: Bool) throws(GesApiError) -> GesSubscriptionTarget {
        if root && handle.hasPart { throw GesApiError.invalidArgument("A root target has no part.") }
        return make(handle, root: root)
    }

    // A target whose handle the host already checked.
    static func make(_ handle: GesHandle, root: Bool) -> GesSubscriptionTarget {
        let plain = handle.version.isNothing && handle.ref.isNothing && handle.projection.isEmpty ? handle : handle.withView(.nothing, "")
        return GesSubscriptionTarget(typeName: handle.typeName, kind: root ? .root : .entry, handle: plain)
    }

    static func store(_ typeName: String) -> GesSubscriptionTarget { GesSubscriptionTarget(typeName: typeName, kind: .store, handle: nil) }

    /// `@X` for a store, otherwise the handle's text.
    public var description: String { handle?.description ?? "@" + typeName }
}
