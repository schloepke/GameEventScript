// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>What the owner of a handle type does with a change request whose base no longer matches (specs/Schemas.md#handles).</summary>
public enum GesConflictPolicy : byte
{
    /// <summary>The owner rejects the request whole, written <c>conflicts reject</c> or without a <c>conflicts</c> clause.</summary>
    Reject,

    /// <summary>The owner parks the request and records each conflict in <c>@Conflict</c>, written <c>conflicts keep [max n]</c>.</summary>
    Keep
}
