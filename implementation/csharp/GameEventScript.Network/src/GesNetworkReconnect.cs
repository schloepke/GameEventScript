// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace GameEventScript.Network;

/// <summary>
/// How a client end connects again after its session lost the transport (specs/Network.md#reconnecting): the delay
/// before each attempt, how it grows, its jitter and how many attempts the end makes. Times are whole microseconds.
/// Immutable.
/// </summary>
public sealed class GesNetworkReconnect
{
    /// <summary>The largest delay of an attempt: one hour in microseconds.</summary>
    public const long MaximumDelayMicroseconds = 3_600_000_000;

    /// <summary>Creates a reconnect policy.</summary>
    /// <param name="firstDelayMicroseconds">The delay before the first attempt, 0 to one hour. The default is 500 milliseconds.</param>
    /// <param name="factorPercent">How much each further delay grows, in percent of the previous one, 100 to 1000. The default is 200.</param>
    /// <param name="maxDelayMicroseconds">The largest delay, from the first delay to one hour. The default is 30 seconds.</param>
    /// <param name="maxAttempts">The attempts after one drop before the end gives up, or 0 for no limit. The default is 0.</param>
    /// <param name="jitterPercent">The largest random addition to a delay in percent of it, 0 to 20. The default is 20.</param>
    /// <param name="resume">Whether an attempt asks the server to resume the session with the key of its last welcome (specs/Network.md#resuming). The default is true.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its range.</exception>
    public GesNetworkReconnect(
        long firstDelayMicroseconds = 500_000,
        int factorPercent = 200,
        long maxDelayMicroseconds = 30_000_000,
        int maxAttempts = 0,
        int jitterPercent = 20,
        bool resume = true)
    {
        if (firstDelayMicroseconds is < 0 or > MaximumDelayMicroseconds) throw new ArgumentOutOfRangeException(nameof(firstDelayMicroseconds));
        if (factorPercent is < 100 or > 1000) throw new ArgumentOutOfRangeException(nameof(factorPercent));
        if (maxDelayMicroseconds < firstDelayMicroseconds || maxDelayMicroseconds > MaximumDelayMicroseconds) throw new ArgumentOutOfRangeException(nameof(maxDelayMicroseconds));
        if (maxAttempts < 0) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
        if (jitterPercent is < 0 or > 20) throw new ArgumentOutOfRangeException(nameof(jitterPercent));
        FirstDelayMicroseconds = firstDelayMicroseconds;
        FactorPercent = factorPercent;
        MaxDelayMicroseconds = maxDelayMicroseconds;
        MaxAttempts = maxAttempts;
        JitterPercent = jitterPercent;
        Resume = resume;
    }

    /// <summary>Gets the delay before the first attempt in microseconds.</summary>
    public long FirstDelayMicroseconds { get; }

    /// <summary>Gets how much each further delay grows, in percent of the previous one.</summary>
    public int FactorPercent { get; }

    /// <summary>Gets the largest delay in microseconds.</summary>
    public long MaxDelayMicroseconds { get; }

    /// <summary>Gets the attempts after one drop before the end gives up; 0 for no limit.</summary>
    public int MaxAttempts { get; }

    /// <summary>Gets the largest random addition to a delay in percent of it.</summary>
    public int JitterPercent { get; }

    /// <summary>
    /// Gets whether an attempt asks the server to resume the session with the key of its last welcome; a server without a resume
    /// window, or whose host does not resume it, starts a new session (specs/Network.md#resuming).
    /// </summary>
    public bool Resume { get; }

    // The delay of an attempt, 1 or later, without jitter: the first delay, each further one the previous times the factor
    // in percent, truncated, at most the largest delay.
    internal long BaseDelay(int attempt)
    {
        var delay = FirstDelayMicroseconds;
        for (var step = 1; step < attempt && delay < MaxDelayMicroseconds; step++) delay = Math.Min(MaxDelayMicroseconds, delay * FactorPercent / 100);
        return delay;
    }

    // The delay of an attempt with its jitter: a whole number from 0 to the delay times the jitter percent, truncated. A
    // test seed draws it from SHA-256("GESR", seed, draw), each 8 bytes Little Endian, as the first 8 digest bytes Little
    // Endian modulo the span plus 1; otherwise the system's random generator draws it.
    internal long Delay(int attempt, ulong? seed, long draw)
    {
        var delay = BaseDelay(attempt);
        var span = delay * JitterPercent / 100;
        if (span == 0) return delay;
        if (seed is not { } value) return delay + RandomNumberGenerator.GetInt32(0, (int)span + 1);
        Span<byte> input = stackalloc byte[4 + 8 + 8];
        "GESR"u8.CopyTo(input);
        BinaryPrimitives.WriteUInt64LittleEndian(input.Slice(4), value);
        BinaryPrimitives.WriteUInt64LittleEndian(input.Slice(12), (ulong)draw);
        Span<byte> digest = stackalloc byte[32];
        using (var sha = SHA256.Create())
        {
            if (!sha.TryComputeHash(input, digest, out _)) throw new InvalidOperationException("SHA-256 wrote no digest.");
        }

        return delay + (long)(BinaryPrimitives.ReadUInt64LittleEndian(digest) % (ulong)(span + 1));
    }
}
