// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>What happens to the entries of a handle type with a root when their root is removed (specs/Schemas.md#handles).</summary>
public enum GesRemovePolicy : byte
{
    /// <summary>The entries stay, written <c>on remove keep</c> or without an <c>on remove</c> clause.</summary>
    Keep,

    /// <summary>The entries are removed with their root, written <c>on remove cascade</c>; a type attached to a root always does so.</summary>
    Cascade,

    /// <summary>A root with entries cannot be removed, written <c>on remove restrict</c>.</summary>
    Restrict
}
