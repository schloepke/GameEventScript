// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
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

    /// <summary>
    /// Gets or sets how large a store document this host loads and prints (specs/HostRuntime.md#store-document-limits).
    /// </summary>
    /// <remarks>
    /// A change applies from the next load or print on, also to the next print of a commit writer that makes it during its call.
    /// Set <see cref="GesDocumentLimits.Default"/> before loading a text of a party you do not trust.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
    public GesDocumentLimits StoreDocumentLimits
    {
        get => _storeDocumentLimits;
        set => _storeDocumentLimits = value ?? throw new ArgumentNullException(nameof(value));
    }

    private GesDocumentLimits _storeDocumentLimits = GesDocumentLimits.Stores;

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
    /// Returns the resolver of a handle type whose source is this host's own storage (<see cref="GesHostBuilder.WithHandleStorage"/>),
    /// for a network connection or another reader that serves its entries (specs/HostRuntime.md#reading-the-storage). It is
    /// authoritative, answers each entry with its committed state and revision, lists handles in key order and the parts of
    /// one root, and is the same object for the life of the host.
    /// </summary>
    /// <param name="type">The handle type registered with <see cref="GesHostBuilder.WithHandleStorage"/>.</param>
    /// <returns>The resolver; it is used from the host's serial path, like the host itself.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type's source in this host is not its own storage.</exception>
    public IGesHandleResolver StorageResolver(GesHandleType type)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        return OwnStore(type.Name, nameof(type));
    }

    /// <summary>
    /// Reads one committed entry of this host's own storage without copying it (specs/HostRuntime.md#reading-the-storage). A
    /// running transaction block is not seen: its changes count once it commits.
    /// </summary>
    /// <param name="handle">The entry's handle; a version, ref or projection it carries is ignored.</param>
    /// <returns>The entry, or <see langword="null"/> when the storage holds none of that handle.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The handle's type has another source in this host than its own storage.</exception>
    public GesStoredEntry? StoredState(GesHandle handle)
    {
        if (handle is null) throw new ArgumentNullException(nameof(handle));
        var store = OwnStore(handle.TypeName, nameof(handle));
        // An id of several values that is not spelled canonically names no entry.
        if (!store.Type.TakesId(handle)) return null;
        var key = handle.HasVersion || !handle.Ref.IsNothing || handle.Projection.Length > 0 ? handle.WithView(default, "") : handle;
        var slot = store.Find(key);
        return slot < 0 ? null : store.StoredEntry(slot);
    }

    /// <summary>
    /// Enumerates the committed entries of a handle type of this host's own storage in key order, or the parts of one root,
    /// without copying them (specs/HostRuntime.md#reading-the-storage). The enumeration ends before the type's next change:
    /// going on with it after a commit, store load or reset that changed the type's entries throws, so take a list first to
    /// keep the entries across a change.
    /// </summary>
    /// <param name="type">The handle type registered with <see cref="GesHostBuilder.WithHandleStorage"/>.</param>
    /// <param name="root">The root whose parts are read, or <see langword="null"/> for every entry.</param>
    /// <returns>The entries, lazily.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The type's source in this host is not its own storage.</exception>
    /// <exception cref="InvalidOperationException">Thrown while enumerating after the type's entries changed.</exception>
    public IEnumerable<GesStoredEntry> StoredEntries(GesHandleType type, GesHandle? root = null)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        var store = OwnStore(type.Name, nameof(type));
        return root is not null && !store.Type.TakesId(root) ? [] : Entries(store, root);
    }

    private static IEnumerable<GesStoredEntry> Entries(GesInternalStore store, GesHandle? root)
    {
        var stamp = store.Stamp;
        var slot = root is null ? 0 : store.FindId(root.Id);
        while (true)
        {
            if (store.Stamp != stamp) throw new InvalidOperationException($"The storage of @{store.Type.Name} changed during the enumeration.");
            if (slot >= store.Count || (root is not null && !store.HasId(slot, root.Id))) yield break;
            yield return store.StoredEntry(slot++);
        }
    }

    // The store of a type whose source is the host's own storage.
    private GesInternalStore OwnStore(string typeName, string parameter)
    {
        if (!HandleResolvers.TryGetValue(typeName, out var binding) || binding.Kind != GesHandleSourceKind.Storage)
            throw new ArgumentException($"The source of @{typeName} in this host is not its own storage.", parameter);
        return (GesInternalStore)binding.Resolver;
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
