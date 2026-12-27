// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Api;

/// <summary>
/// The failure of a generated model's field whose type names details, <c>:Failure(#blocked) with :Obstacle</c>
/// (specs/Schemas.md#failures): the reason why the field has no value, and what the failure says about it. A failure without
/// details is its tag alone.
/// </summary>
/// <typeparam name="TTag">The type of the reason: the enum of the closed set, or <see cref="string"/> where any tag is allowed.</typeparam>
/// <typeparam name="TDetails">The type of the details as a type that takes null: the model of their schema.</typeparam>
public readonly struct GesModelFailure<TTag, TDetails> : IEquatable<GesModelFailure<TTag, TDetails>>
{
    /// <summary>Creates a failure.</summary>
    /// <param name="tag">The reason.</param>
    /// <param name="details">What the failure says about it, or null.</param>
    public GesModelFailure(TTag tag, TDetails details = default!)
    {
        Tag = tag;
        Details = details;
    }

    /// <summary>Gets the reason.</summary>
    public TTag Tag { get; }

    /// <summary>Gets what the failure says about its reason, or null.</summary>
    public TDetails Details { get; }

    /// <summary>Compares the reason and the details.</summary>
    /// <param name="other">The other failure.</param>
    /// <returns>Whether both are equal.</returns>
    public bool Equals(GesModelFailure<TTag, TDetails> other)
        => EqualityComparer<TTag>.Default.Equals(Tag, other.Tag) && EqualityComparer<TDetails>.Default.Equals(Details, other.Details);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GesModelFailure<TTag, TDetails> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Tag, Details);

    /// <summary>Compares two failures.</summary>
    /// <param name="left">The first failure.</param>
    /// <param name="right">The second failure.</param>
    /// <returns>Whether they are equal.</returns>
    public static bool operator ==(GesModelFailure<TTag, TDetails> left, GesModelFailure<TTag, TDetails> right) => left.Equals(right);

    /// <summary>Compares two failures.</summary>
    /// <param name="left">The first failure.</param>
    /// <param name="right">The second failure.</param>
    /// <returns>Whether they differ.</returns>
    public static bool operator !=(GesModelFailure<TTag, TDetails> left, GesModelFailure<TTag, TDetails> right) => !left.Equals(right);
}
