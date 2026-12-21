// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

/// <summary>
/// Supplies the wall-clock time that <c>:host.now()</c> of the <see cref="GesHostLibrary">standard host library</see> reads
/// (specs/HostRuntime.md#wall-clock). Unlike <see cref="IGesClock"/> it may jump and go back; delays, leases and deadlines never
/// read it.
/// </summary>
public interface IGesWallClock
{
    /// <summary>Gets the whole milliseconds since 1970-01-01T00:00Z, negative before it.</summary>
    long UnixMilliseconds { get; }
}

/// <summary>The system's wall clock, the default of every host. Reading allocates nothing; an instance may be shared.</summary>
public sealed class GesSystemWallClock : IGesWallClock
{
    /// <summary>Gets the system's current time in whole milliseconds since 1970-01-01T00:00Z.</summary>
    public long UnixMilliseconds => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>
/// A wall clock for deterministic simulation and tests, set by hand: its time changes only when <see cref="UnixMilliseconds"/>
/// is set, and it may go back. Not thread-safe; one caller at a time, like the host that reads it.
/// </summary>
public sealed class GesVirtualWallClock : IGesWallClock
{
    /// <summary>Creates a virtual wall clock.</summary>
    /// <param name="unixMilliseconds">The starting time in whole milliseconds since 1970-01-01T00:00Z.</param>
    public GesVirtualWallClock(long unixMilliseconds = 0) => UnixMilliseconds = unixMilliseconds;

    /// <summary>Gets or sets the current time in whole milliseconds since 1970-01-01T00:00Z. Setting reads no clock and pumps nothing.</summary>
    public long UnixMilliseconds { get; set; }
}
