// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// One committed entry of a host's own storage as native code reads it (specs/HostRuntime.md#reading-the-storage), from
/// <see cref="GameEventScriptHost.StoredState"/> or <see cref="GameEventScriptHost.StoredEntries"/>.
/// </summary>
public readonly struct GesStoredEntry
{
    internal GesStoredEntry(GesHandle handle, GesValue state)
    {
        Handle = handle;
        State = state;
    }

    /// <summary>Gets the entry's handle, with its revision where the type is <c>versioned by revision</c>.</summary>
    public GesHandle Handle { get; }

    /// <summary>
    /// Gets the entry's state: the Record a script reads with <c>as :State</c>, computed fields included. It is the
    /// immutable Record the host keeps until the entry changes, so repeated reads give the same Record without copying.
    /// </summary>
    public GesValue State { get; }
}
