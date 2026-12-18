// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    /// <summary>
    /// Gets or sets the storage limit: the logical bytes all internal stores of this host may hold together
    /// (specs/HostRuntime.md#storage). A transaction that would exceed it is rejected with <c>#storageLimit</c>.
    /// </summary>
    /// <remarks>0 or less means no limit. Lowering the limit below the current usage keeps the stored entries; only later
    /// transactions that grow the storage are rejected.</remarks>
    public long StorageLimit
    {
        get => Storage.Limit;
        set => Storage.Limit = value;
    }

    /// <summary>Gets the logical bytes all internal stores of this host hold now.</summary>
    public long StorageBytes => Storage.Bytes;

    /// <summary>
    /// Gets the number of writes a transaction dropped because their value could not be stored, such as an arithmetic
    /// result that is not a number; the transaction kept the field's previous value.
    /// </summary>
    public long DroppedWrites => Storage.DroppedWrites;

    /// <summary>Gets the id of the latest transaction of this host, or 0 before the first one.</summary>
    public long LastTransactionId => Storage.Log.LastId;

    /// <summary>Returns the logical bytes the internal store of one handle type holds now.</summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <returns>The bytes of the store, or 0 when no loaded Program declares the type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public long StorageBytesOf(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        return Storage.Store(typeName)?.Bytes ?? 0;
    }

    /// <summary>
    /// Returns the logical bytes of one entry of an internal handle type with full lists, as the declaring Program carries it
    /// (<see cref="GameEventScriptProgram.EntryBytesOf"/>), so that an embedding can check against <see cref="StorageLimit"/>
    /// before it starts that the entries it expects fit.
    /// </summary>
    /// <param name="typeName">The handle type name without <c>@</c>.</param>
    /// <returns>The bytes of one entry, or 0 when no loaded Program declares an internal type of that name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public long EntryBytesOf(string typeName)
    {
        if (typeName is null) throw new ArgumentNullException(nameof(typeName));
        return Storage.Store(typeName)?.MaxEntryBytes ?? 0;
    }

    /// <summary>
    /// Takes a read-only snapshot of the internal stores of this host, one table per handle type in type-name order, for
    /// tools and consoles; <c>@Conflict</c> appears only while it holds parked conflicts.
    /// </summary>
    /// <returns>The stores with their entries in key order; the snapshot does not change with later transactions.</returns>
    /// <exception cref="InvalidOperationException">The host is executing a callback.</exception>
    public IReadOnlyList<GesStoreSnapshot> SnapshotStores()
    {
        if (_callbackDepth > 0 || _pumping) throw new InvalidOperationException("A host cannot be inspected from its own callback.");
        var stores = new List<GesStoreSnapshot>();
        foreach (var store in Storage.Stores)
        {
            // A native source's entries are its own, not the host's storage.
            if (store.Source is not null) continue;
            // `@Conflict` always exists, but appears only while it holds parked conflicts.
            if (ReferenceEquals(store, Storage.Conflicts) && store.Count == 0) continue;
            var fields = new string[store.FieldCount];
            for (var field = 0; field < fields.Length; field++) fields[field] = store.FieldName(field);
            var keys = new GesHandle[store.Count];
            var records = new GesValue[store.Count];
            for (var slot = 0; slot < keys.Length; slot++)
            {
                keys[slot] = store.Key(slot);
                records[slot] = store.Record(slot);
            }

            stores.Add(new GesStoreSnapshot(store.Type.Name, fields, keys, records, store.Bytes));
        }

        stores.Sort(static (left, right) => GesText.CompareScalarOrdinal(left.TypeName, right.TypeName));
        return stores;
    }
}

/// <summary>
/// A read-only snapshot of one internal store of a host (<see cref="GameEventScriptHost.SnapshotStores"/>): its entries in
/// key order, each a handle and the Record of its fields.
/// </summary>
public sealed class GesStoreSnapshot
{
    private readonly string[] _fieldNames;
    private readonly GesHandle[] _handles;
    private readonly GesValue[] _records;

    internal GesStoreSnapshot(string typeName, string[] fieldNames, GesHandle[] handles, GesValue[] records, long bytes)
    {
        TypeName = typeName;
        _fieldNames = fieldNames;
        _handles = handles;
        _records = records;
        Bytes = bytes;
    }

    /// <summary>Gets the handle type name without <c>@</c>.</summary>
    public string TypeName { get; }

    /// <summary>Gets the logical bytes the store held when the snapshot was taken.</summary>
    public long Bytes { get; }

    /// <summary>Gets the field names in canonical field order, the columns of the table; empty before the first write.</summary>
    public IReadOnlyList<string> FieldNames => _fieldNames;

    /// <summary>Gets the number of entries.</summary>
    public int Count => _handles.Length;

    /// <summary>Gets the handle of an entry.</summary>
    /// <param name="index">The zero-based entry index in key order.</param>
    /// <returns>The entry's handle.</returns>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the entries.</exception>
    public GesHandle HandleAt(int index) => _handles[index];

    /// <summary>Gets the Record of an entry's fields.</summary>
    /// <param name="index">The zero-based entry index in key order.</param>
    /// <returns>The entry's state Record.</returns>
    /// <exception cref="IndexOutOfRangeException"><paramref name="index"/> is outside the entries.</exception>
    public GesValue RecordAt(int index) => _records[index];
}
