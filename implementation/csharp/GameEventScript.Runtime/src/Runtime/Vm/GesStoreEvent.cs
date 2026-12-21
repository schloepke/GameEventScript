// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Runtime.Vm;

/// <summary>What a commit did to one entry of a watched store.</summary>
internal enum GesStoreEventKind : byte
{
    Insert,
    Change,
    Remove
}

/// <summary>One entry a commit inserted, changed or removed in a store with watchers.</summary>
internal readonly struct GesStoreEvent(GesInternalStore store, GesHandle key, GesStoreEventKind kind)
{
    internal GesInternalStore Store { get; } = store;
    internal GesHandle Key { get; } = key;
    internal GesStoreEventKind Kind { get; } = kind;
}
