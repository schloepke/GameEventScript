// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

/// <summary>What a subscription covers (specs/HostRuntime.md#subscriptions).</summary>
public enum GesSubscriptionKind
{
    /// <summary>The whole store of a type: every entry, present and future.</summary>
    Store,

    /// <summary>A root's parts: every entry of a part type with the root's id.</summary>
    Root,

    /// <summary>One entry.</summary>
    Entry
}

/// <summary>Why the owner or the cache refused a subscription (specs/HostRuntime.md#subscriptions).</summary>
public enum GesSubscriptionRefusal
{
    /// <summary>The subscription would exceed a subscription limit of the owner or the byte limit of the cache.</summary>
    Limit,

    /// <summary>
    /// The owner has no object for an entry target. An entry the owner does not show is accepted with a not-visible
    /// initial state instead.
    /// </summary>
    Missing,

    /// <summary>The owner cannot list the entries of a store or root target.</summary>
    NotEnumerable
}

/// <summary>
/// The target of a store subscription that a host sends over a change route (specs/HostRuntime.md#subscriptions): a whole
/// store, a root's parts or one entry. Two targets are equal when they cover the same entries.
/// </summary>
public sealed class GesSubscriptionTarget : IEquatable<GesSubscriptionTarget>
{
    private GesSubscriptionTarget(string typeName, GesSubscriptionKind kind, GesHandle? handle)
    {
        TypeName = typeName;
        Kind = kind;
        Handle = handle;
    }

    /// <summary>Gets the handle type name, without <c>@</c>.</summary>
    public string TypeName { get; }

    /// <summary>Gets what the target covers.</summary>
    public GesSubscriptionKind Kind { get; }

    /// <summary>
    /// Gets the root's partless handle or the entry's handle, without version, reference or projection;
    /// <see langword="null"/> for a store.
    /// </summary>
    public GesHandle? Handle { get; }

    /// <summary>Creates the target of a whole store.</summary>
    /// <param name="typeName">The handle type name, without <c>@</c>.</param>
    /// <returns>The store target.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="typeName"/> is empty.</exception>
    public static GesSubscriptionTarget ForStore(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        if (typeName.Length == 0) throw new ArgumentException("The type name is empty.", nameof(typeName));
        return new(typeName, GesSubscriptionKind.Store, null);
    }

    /// <summary>Creates the target of a root's parts or of one entry.</summary>
    /// <param name="handle">The handle; its version, reference and projection are dropped.</param>
    /// <param name="root">Whether the handle names a root whose parts the target covers.</param>
    /// <returns>The root or entry target.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="root"/> is true and <paramref name="handle"/> has a part.</exception>
    public static GesSubscriptionTarget ForHandle(GesHandle handle, bool root)
    {
        if (handle is null) throw new ArgumentNullException(nameof(handle));
        if (root && handle.HasPart) throw new ArgumentException("A root target has no part.", nameof(handle));
        return new(handle.TypeName, root ? GesSubscriptionKind.Root : GesSubscriptionKind.Entry, Plain(handle));
    }

    // The handle without version, reference or projection, which a subscription ignores.
    private static GesHandle Plain(GesHandle handle)
        => handle.Version.IsNothing && handle.Ref.IsNothing && handle.Projection.Length == 0 ? handle : handle.WithView(default, "");

    /// <summary>Gets whether this target covers the same entries as another.</summary>
    /// <param name="other">The other target.</param>
    /// <returns>Whether the targets are equal.</returns>
    public bool Equals(GesSubscriptionTarget? other)
        => other is not null && Kind == other.Kind && string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) && Equals(Handle, other.Handle);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as GesSubscriptionTarget);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(StringComparer.Ordinal.GetHashCode(TypeName), Kind, Handle);

    /// <summary>Gets <c>@X</c> for a store, otherwise the handle's text.</summary>
    /// <returns>The target's text.</returns>
    public override string ToString() => Handle?.ToString() ?? "@" + TypeName;
}
