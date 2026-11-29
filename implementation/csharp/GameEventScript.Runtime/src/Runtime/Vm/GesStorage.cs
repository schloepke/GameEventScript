// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

// The host's own storage (specs/HostRuntime.md#storage): the internal stores of every loaded Program, shared by all
// instances and kept across detach, the storage limit and usage, the transaction ids and log, and the running block.
// A block stages its verbs as pending rows, one per entry it touches; reads see the stores before the block, and the
// commit checks the limit against the summed byte delta and writes the rows in place.
internal sealed class GesStorage
{
    private readonly Dictionary<string, GesInternalStore> _stores = new(StringComparer.Ordinal);
    private readonly List<Row> _rows = [];
    private int _rowCount;
    private GesTransactionReason _reason;
    private GesValue[] _scratch = new GesValue[8];

    internal GesStorage(int logCapacity) => Log = new GesTransactionLog(logCapacity);

    internal GesTransactionLog Log { get; }

    // The limit in logical bytes; 0 or less is no limit.
    internal long Limit { get; set; }

    internal long Bytes { get; private set; }

    internal long DroppedWrites { get; private set; }

    internal bool InBlock { get; private set; }

    internal IReadOnlyCollection<GesInternalStore> Stores => _stores.Values;

    // The entries the latest commit inserted, changed or removed in stores with watchers; the host takes them after the commit.
    internal List<GesStoreEvent> Events { get; } = [];

    internal GesInternalStore? Store(string typeName) => _stores.TryGetValue(typeName, out var store) ? store : null;

    // Whether a handle type name is one of the host's internal types, the built-in `@Transaction` included.
    internal bool IsInternal(string typeName)
        => _stores.ContainsKey(typeName) || string.Equals(typeName, GesHandleType.TransactionTypeName, StringComparison.Ordinal);

    // The store of a declaration; the same name with another declaration hash is a conflict and gives null.
    internal GesInternalStore? Declare(GesHandleType type, ulong hash, out bool created)
    {
        created = false;
        if (_stores.TryGetValue(type.Name, out var store)) return store.Hash == hash ? store : null;
        store = new GesInternalStore(type, hash);
        _stores.Add(type.Name, store);
        created = true;
        return store;
    }

    // Takes back a store that a failed Load created and no Program uses.
    internal void Forget(string typeName)
    {
        if (_stores.TryGetValue(typeName, out var store) && store.Count == 0) _stores.Remove(typeName);
    }

    internal void Clear()
    {
        foreach (var store in _stores.Values) store.Clear();
        Bytes = 0;
    }

    internal void CountDroppedWrite() => DroppedWrites++;

    internal void Begin()
    {
        InBlock = true;
        _rowCount = 0;
        _reason = GesTransactionReason.None;
    }

    internal bool Rejected => _reason != GesTransactionReason.None;

    // Rejects the running block; the first reason stays.
    internal void Reject(GesTransactionReason reason)
    {
        if (_reason == GesTransactionReason.None) _reason = reason;
    }

    // The pending row of an entry, made from its committed fields or from the defaults when it is missing or removed.
    internal int Upsert(GesInternalStore store, GesHandle key)
    {
        var row = FindRow(store, key);
        if (row >= 0)
        {
            var existing = _rows[row];
            if (!existing.Exists)
            {
                store.Defaults.CopyTo(existing.Fields);
                existing.Exists = true;
            }

            return row;
        }

        var made = NewRow(store, key);
        var slot = store.Find(key);
        made.Existed = slot >= 0;
        made.Exists = true;
        if (slot >= 0)
            for (var field = 0; field < store.FieldCount; field++) made.Fields[field] = store.Field(slot, field);
        else store.Defaults.CopyTo(made.Fields);
        return _rowCount - 1;
    }

    // Marks an entry removed; a missing one stays missing.
    internal void Remove(GesInternalStore store, GesHandle key)
    {
        var row = FindRow(store, key);
        if (row >= 0)
        {
            _rows[row].Exists = false;
            return;
        }

        if (store.Find(key) < 0) return;
        var made = NewRow(store, key);
        made.Existed = true;
        made.Exists = false;
    }

    // Removes every entry of a store, or every part of one root.
    internal void RemoveAll(GesInternalStore store, GesHandle? root)
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store == store && (root is null || GesHandle.KeyEquals(row.Key.Id, root.Id))) row.Exists = false;
        }

        for (var slot = 0; slot < store.Count; slot++)
        {
            var key = store.Key(slot);
            if (root is not null && !GesHandle.KeyEquals(key.Id, root.Id)) continue;
            if (FindRow(store, key) >= 0) continue;
            var made = NewRow(store, key);
            made.Existed = true;
            made.Exists = false;
        }
    }

    internal ref GesValue Field(int row, int field) => ref _rows[row].Fields[field];

    internal Span<GesValue> Fields(int row) => _rows[row].Fields.AsSpan(0, _rows[row].Store.FieldCount);

    // The next row of the store from the cursor on that exists, for the normalization loop; -1 when none is left.
    internal int Next(GesInternalStore store, ref int cursor)
    {
        while (cursor < _rowCount)
        {
            var row = _rows[cursor++];
            if (row.Store == store && row.Exists) return cursor - 1;
        }

        return -1;
    }

    // Commits or rejects the running block and returns its transaction id.
    internal long Commit(IGesRuntimeObserver? observer, GesVirtualMachine? vm)
    {
        InBlock = false;
        long delta = 0;
        if (_reason == GesTransactionReason.None)
        {
            for (var index = 0; index < _rowCount; index++)
            {
                var row = _rows[index];
                var slot = row.Existed ? row.Store.Find(row.Key) : -1;
                row.NewBytes = row.Exists ? GesInternalStore.EntryBytesOf(row.Key, row.Fields.AsSpan(0, row.Store.FieldCount)) : 0;
                delta += row.NewBytes - (slot >= 0 ? row.Store.EntryBytes(slot) : 0);
            }

            if (Limit > 0 && delta > 0 && Bytes + delta > Limit) _reason = GesTransactionReason.StorageLimit;
        }

        var id = Log.Add(_reason);
        if (_reason != GesTransactionReason.None)
        {
            ClearRows();
            observer?.TransactionRejected(id, _reason);
            return id;
        }

        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            var store = row.Store;
            var slot = store.Find(row.Key);
            if (!row.Exists)
            {
                if (slot < 0) continue;
                if (store.Watchers > 0) Events.Add(new(store, row.Key, GesStoreEventKind.Remove));
                vm?.ForgetHandleState(row.Key, store.Revision(slot), true);
                store.Remove(slot);
                continue;
            }

            var fields = row.Fields.AsSpan(0, store.FieldCount);
            if (slot < 0)
            {
                slot = store.Insert(~slot, row.Key);
                vm?.ForgetHandleState(row.Key, -1, true);
                store.Write(slot, fields, row.NewBytes, true);
                if (store.Watchers > 0) Events.Add(new(store, row.Key, GesStoreEventKind.Insert));
                continue;
            }

            var changed = false;
            for (var field = 0; field < fields.Length && !changed; field++) changed = !fields[field].EqualsValue(in store.Field(slot, field));
            if (changed) vm?.ForgetHandleState(row.Key, store.Revision(slot), false);
            store.Write(slot, fields, row.NewBytes, changed);
            if (changed && store.Watchers > 0) Events.Add(new(store, row.Key, GesStoreEventKind.Change));
        }

        Bytes += delta;
        ClearRows();
        observer?.TransactionCommitted(id, delta);
        return id;
    }

    // A scratch span for the fields of one record.
    internal Span<GesValue> Scratch(int length)
    {
        if (_scratch.Length < length) _scratch = new GesValue[Math.Max(length, _scratch.Length * 2)];
        return _scratch.AsSpan(0, length);
    }

    private int FindRow(GesInternalStore store, GesHandle key)
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store == store && row.Key.CompareTo(key) == 0) return index;
        }

        return -1;
    }

    private Row NewRow(GesInternalStore store, GesHandle key)
    {
        Row row;
        if (_rowCount < _rows.Count) row = _rows[_rowCount];
        else
        {
            row = new Row();
            _rows.Add(row);
        }

        _rowCount++;
        row.Store = store;
        row.Key = key;
        if (row.Fields.Length < store.FieldCount) row.Fields = new GesValue[store.FieldCount];
        return row;
    }

    private void ClearRows()
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            Array.Clear(row.Fields, 0, row.Fields.Length);
            row.Store = null!;
            row.Key = null!;
        }

        _rowCount = 0;
    }

    private sealed class Row
    {
        internal GesInternalStore Store = null!;
        internal GesHandle Key = null!;
        internal GesValue[] Fields = [];
        internal bool Existed;
        internal bool Exists;
        internal long NewBytes;
    }
}

// The store of the built-in `@Transaction`, the transaction log: a ring of the latest transactions, read only to scripts.
internal sealed class GesTransactionLog : IGesHandleResolver
{
    internal const int DefaultCapacity = 64;
    private static readonly string[] FieldNames = ["conflicts", "reason", "status"];

    private readonly GesTransactionReason[] _reasons;

    internal GesTransactionLog(int capacity) => _reasons = new GesTransactionReason[capacity > 0 ? capacity : DefaultCapacity];

    // The id of the latest transaction; ids start at 1.
    internal long LastId { get; private set; }

    internal int Capacity => _reasons.Length;

    internal long Add(GesTransactionReason reason)
    {
        LastId++;
        _reasons[(int)(LastId % _reasons.Length)] = reason;
        return LastId;
    }

    internal void Clear() => LastId = 0;

    // The outcome of a transaction the log still holds, or null.
    internal GesTransactionReason? Outcome(long id) => Holds(id) ? _reasons[(int)(id % _reasons.Length)] : null;

    private bool Holds(long id) => id >= 1 && id <= LastId && LastId - id < _reasons.Length;

    public void Resolve(GesHandleResolveCall call)
    {
        var id = call.Handle.Id;
        if (id.ValueKind != GesBytecodeTypeKind.Integer || !Holds(id.AsInteger()))
        {
            call.SetMissing();
            return;
        }

        var reason = _reasons[(int)(id.AsInteger() % _reasons.Length)];
        var values = new GesValue[3];
        values[0] = GesValue.GesInteger(0);
        if (reason != GesTransactionReason.None) values[1] = GesValue.GesTag(ReasonTag(reason));
        values[2] = GesValue.GesTag(reason == GesTransactionReason.None ? "applied" : "rejected");
        var record = new GesValue();
        record.SetRecord(GesHandleType.TransactionTypeName, new GesValueMap(FieldNames, values));
        call.SetState(record, GesValue.GesInteger(0));
    }

    public IReadOnlyList<GesHandle> Handles(GesHandle? root)
    {
        var first = Math.Max(1, LastId - _reasons.Length + 1);
        var handles = new GesHandle[LastId - first + 1];
        for (var index = 0; index < handles.Length; index++) handles[index] = GesHandle.Create(GesHandleType.TransactionTypeName, GesValue.GesInteger(first + index));
        return handles;
    }

    public bool? Contains(GesHandle handle) => handle.Id.ValueKind == GesBytecodeTypeKind.Integer && Holds(handle.Id.AsInteger());

    internal static string ReasonTag(GesTransactionReason reason) => reason switch
    {
        GesTransactionReason.StorageLimit => "storageLimit",
        GesTransactionReason.IndexOutOfBounds => "indexOutOfBounds",
        GesTransactionReason.TypeMismatch => "typeMismatch",
        GesTransactionReason.FieldRule => "fieldRule",
        _ => "notOwned",
    };
}
