// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Runtime.Values;

/// <summary>
/// An immutable handler set: distinct message signatures in their order, as a <c>:HandlerSet</c> value holds them.
/// Generated models hold <c>:HandlerSet</c> fields in it. Equality and hashing compare the signatures in order. The default
/// value is the empty set.
/// </summary>
public readonly struct GesHandlerSet : IEquatable<GesHandlerSet>, IReadOnlyList<GesMessageSignature>
{
    private readonly GesHandlerSetValue? _set;

    /// <summary>
    /// Creates a handler set from distinct signatures in the given order.
    /// </summary>
    /// <param name="signatures">The signatures; their order is part of the set.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="signatures"/> or one of its items is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when a signature repeats.</exception>
    public GesHandlerSet(IEnumerable<GesMessageSignature> signatures)
    {
        if (signatures is null) throw new ArgumentNullException(nameof(signatures));
        var copy = new List<GesMessageSignature>(signatures);
        foreach (var signature in copy)
            if (signature is null) throw new ArgumentNullException(nameof(signatures));
        _set = GesHandlerSetValue.FromOwned(copy.ToArray()) ?? throw new ArgumentException("A handler set holds each signature once.", nameof(signatures));
    }

    private GesHandlerSet(GesHandlerSetValue set) => _set = set;

    /// <summary>
    /// Creates a handler set from distinct signatures in the given order, or returns <see langword="null"/> when a signature
    /// repeats or is <see langword="null"/>, without throwing.
    /// </summary>
    /// <param name="signatures">The signatures; their order is part of the set.</param>
    /// <returns>The handler set, or <see langword="null"/>.</returns>
    public static GesHandlerSet? TryCreate(IEnumerable<GesMessageSignature>? signatures)
    {
        if (signatures is null) return null;
        var copy = new List<GesMessageSignature>(signatures);
        foreach (var signature in copy)
            if (signature is null) return null;
        return GesHandlerSetValue.FromOwned(copy.ToArray()) is { } set ? new GesHandlerSet(set) : null;
    }

    /// <summary>
    /// Gets the set without signatures, equal to the default value.
    /// </summary>
    public static GesHandlerSet Empty => default;

    /// <summary>
    /// Gets the number of signatures.
    /// </summary>
    public int Length => _set?.Count ?? 0;

    int IReadOnlyCollection<GesMessageSignature>.Count => Length;

    /// <summary>
    /// Gets the signature at a zero-based index.
    /// </summary>
    /// <param name="index">The index.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index"/> is outside the signatures.</exception>
    public GesMessageSignature this[int index] => _set is { } set && (uint)index < (uint)set.Count ? set[index] : throw new ArgumentOutOfRangeException(nameof(index));

    private GesHandlerSetValue Set => _set ?? GesHandlerSetValue.Empty;

    /// <summary>
    /// Returns the handler set of a <c>:HandlerSet</c> value, sharing its signatures; every other kind gives
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="value">The value to read.</param>
    /// <returns>The handler set, or <see langword="null"/>.</returns>
    public static GesHandlerSet? FromValue(in GesValue value) => value.ObjectValue is GesHandlerSetValue set ? new GesHandlerSet(set) : null;

    /// <summary>
    /// Returns whether the set holds a signature.
    /// </summary>
    /// <param name="signature">The signature.</param>
    /// <returns><see langword="true"/> when the set holds it.</returns>
    public bool Contains(GesMessageSignature signature) => signature is not null && Set.Contains(signature);

    /// <summary>
    /// Returns the <c>:HandlerSet</c> value, without copying the signatures.
    /// </summary>
    /// <returns>The value.</returns>
    public GesValue ToValue()
    {
        var value = new GesValue();
        value.SetHandlerSet(Set);
        return value;
    }

    /// <summary>
    /// Returns an enumerator over the signatures in order.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator<GesMessageSignature> GetEnumerator() => Set.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Compares the signatures in order.
    /// </summary>
    /// <param name="other">The other set.</param>
    /// <returns><see langword="true"/> when both hold equal signatures in the same order.</returns>
    public bool Equals(GesHandlerSet other) => Set.Equals(other.Set);

    /// <summary>
    /// Compares with another object.
    /// </summary>
    /// <param name="obj">The other object.</param>
    /// <returns><see langword="true"/> when <paramref name="obj"/> is an equal handler set.</returns>
    public override bool Equals(object? obj) => obj is GesHandlerSet other && Equals(other);

    /// <summary>
    /// Hashes the signatures in order.
    /// </summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => Set.GetHashCode();

    /// <summary>
    /// Returns the GES text, such as <c>:HandlerSet(SetLevel(level), Stop())</c>.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => Set.Text;

    /// <summary>
    /// Compares two handler sets for equal signatures in the same order.
    /// </summary>
    /// <param name="left">The left set.</param>
    /// <param name="right">The right set.</param>
    /// <returns><see langword="true"/> when both are equal.</returns>
    public static bool operator ==(GesHandlerSet left, GesHandlerSet right) => left.Equals(right);

    /// <summary>
    /// Compares two handler sets for different signatures or order.
    /// </summary>
    /// <param name="left">The left set.</param>
    /// <param name="right">The right set.</param>
    /// <returns><see langword="true"/> when they differ.</returns>
    public static bool operator !=(GesHandlerSet left, GesHandlerSet right) => !left.Equals(right);
}
