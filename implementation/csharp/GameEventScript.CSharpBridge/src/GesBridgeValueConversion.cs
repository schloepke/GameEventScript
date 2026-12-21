// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.CSharpBridge;

/// <summary>Provides C# dictionary factories for portable immutable values.</summary>
public static class GesBridgeValueConversion
{
    /// <summary>Creates an immutable map from dictionary entries using the portable factory's canonical Unicode scalar key order.</summary>
    /// <param name="entries">The entries to snapshot. Null or an empty dictionary creates an empty map.</param>
    /// <returns>A portable map independent of subsequent changes to the dictionary.</returns>
    public static GesValue GesMap(IReadOnlyDictionary<string, GesValue>? entries)
    {
        var (keys, values) = CopyEntries(entries);
        return GesValue.GesMap(keys, values);
    }

    /// <summary>Creates an immutable record from dictionary fields using the portable factory's canonical Unicode scalar key order.</summary>
    /// <param name="typeName">The record type name.</param>
    /// <param name="fields">The fields to snapshot. Null or an empty dictionary creates a record with no fields.</param>
    /// <returns>A portable record independent of subsequent changes to the dictionary.</returns>
    public static GesValue GesRecord(string typeName, IReadOnlyDictionary<string, GesValue>? fields)
    {
        var (keys, values) = CopyEntries(fields);
        return GesValue.GesRecord(typeName, keys, values);
    }

    /// <summary>Creates an instant from a date-time offset at its UTC moment, which must lie on a whole millisecond.</summary>
    /// <param name="value">The date-time offset.</param>
    /// <returns>The instant.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value has a fraction of a millisecond or leaves years 0001 to 9999.</exception>
    public static GesInstant ToGesInstant(this DateTimeOffset value)
    {
        var ticks = value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        if (ticks % TimeSpan.TicksPerMillisecond != 0) throw new ArgumentOutOfRangeException(nameof(value), "An instant counts whole milliseconds.");
        return GesInstant.FromEpochMilliseconds(ticks / TimeSpan.TicksPerMillisecond);
    }

    /// <summary>Converts an instant to a date-time offset at offset zero.</summary>
    /// <param name="instant">The instant.</param>
    /// <returns>The date-time offset.</returns>
    public static DateTimeOffset ToDateTimeOffset(this GesInstant instant)
        => DateTimeOffset.UnixEpoch.AddTicks(instant.EpochMilliseconds * TimeSpan.TicksPerMillisecond);

    private static (string[] Keys, GesValue[] Values) CopyEntries(IReadOnlyDictionary<string, GesValue>? entries)
    {
        if (entries is null || entries.Count == 0) return ([], []);
        var keys = new string[entries.Count];
        var values = new GesValue[entries.Count];
        var index = 0;
        foreach (var entry in entries)
        {
            keys[index] = entry.Key;
            values[index] = entry.Value;
            index++;
        }

        return (keys, values);
    }
}
