// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Runtime.Vm;

// The host's own storage (specs/HostRuntime.md#storage): the internal stores of every loaded Program, shared by all
// instances and kept across detach, the storage limit and usage, the transaction ids and log, and the running block.
// A block stages its verbs as pending rows, one per entry it touches; reads see the stores before the block, and the
// commit checks the limit against the summed byte delta and writes the rows in place.
internal sealed partial class GesStorage
{
    private readonly Dictionary<string, GesInternalStore> _stores = new(StringComparer.Ordinal);
    private readonly List<Row> _rows = [];
    // The writable native sources in registration order and the shadows that hold entries, so a commit asks only them.
    private readonly List<GesInternalStore> _writable = [];
    private readonly List<GesInternalStore> _shadowed = [];
    // The changes one source takes, reused, and the read-only view the source gets.
    private readonly List<GesHandleChange> _changes = [];
    private readonly ReadOnlyCollection<GesHandleChange> _changesView;
    private int _rowCount;
    // A block of more rows finds them by key in an open-addressed table of row numbers plus one, which the first search after a
    // new row brings up to date, and commits them with one pass per store; a smaller one is searched and applied row by row.
    internal int SearchedRows { get; set; } = 64;
    // The rows and the table that a block leaves to the next ones; what a larger one used is given back.
    private const int KeptRows = 4096;
    private int[] _index = [];
    private int _indexed;
    // Whether a store's entries need a root in this storage; without one a commit checks no root.
    private bool _rooted;
    // Whether one of them is declared `on remove restrict`, so a commit also checks the roots it removes.
    private bool _restricted;
    // The stores the running load replaces, null for every other block, and the entries it would leave without their root.
    private HashSet<GesInternalStore>? _replaced;
    private List<GesHandle>? _orphans;
    private GesTransactionReason _reason;
    private string? _detail;
    // The issues of the running change request's rejection (specs/HostRuntime.md#answer-issues), in ascending operation
    // order, and the request's operations they name.
    private readonly List<GesChangeIssue> _issues = [];
    private IReadOnlyList<GesChangeOperation>? _issueOperations;
    private GesValue[] _scratch = new GesValue[8];
    // The types another host owns, which a block changes by a change request through their route
    // (specs/HostRuntime.md#change-requests), the operations the running block records for them and the route they go to.
    private Dictionary<string, GesRoutedType>? _routes;
    private readonly List<GesChangeOperation> _operations = [];
    private GesRoutedType? _route;
    // The host of this storage, null for a change check without one, and its commit writer with the reused commit it gets
    // (specs/HostRuntime.md#commit-writer); null without a writer.
    private readonly GameEventScriptHost? _host;
    private IGesCommitWriter? _writer;
    private GesStorageCommit? _commit;
    // Whether the prints of the commit writer keep the texts of the entries in their stores.
    private bool _keepsTexts;
    // What the running block is and the party it belongs to, 0 for the host's own.
    private GesStorageCommitKind _kind;
    private int _author;

    internal GesStorage(int logCapacity, IGesClock clock, GameEventScriptHost? host = null)
    {
        _host = host;
        Keys = new GesIdempotencyKeys(clock);
        Log = new GesTransactionLog(logCapacity, Keys, this);
        _changesView = _changes.AsReadOnly();
        Conflicts = GesInternalStore.Conflicts();
        _stores.Add(GesHandleType.ConflictTypeName, Conflicts);
    }

    // The built-in `@Conflict` store of parked conflicts (specs/HostRuntime.md#parked-conflicts).
    internal GesInternalStore Conflicts { get; }

    // The most UTF-8 bytes of one printed value of a parked conflict.
    internal int ConflictTextLimit { get; set; } = DefaultConflictTextLimit;

    internal const int DefaultConflictTextLimit = 4096;

    // The conflicts the running change request parks; its commit then writes only their `@Conflict` entries.
    internal int Parked { get; private set; }

    internal GesTransactionLog Log { get; }

    // The idempotency keys of keyed blocks and requests (specs/HostRuntime.md#idempotency-keys).
    internal GesIdempotencyKeys Keys { get; }

    // The key of the running keyed block, recorded with its result at the commit.
    private GesIdempotencyKey? _key;

    // The limit in logical bytes; 0 or less is no limit.
    internal long Limit { get; set; }

    internal long Bytes { get; private set; }

    internal bool InBlock { get; private set; }

    internal IReadOnlyCollection<GesInternalStore> Stores => _stores.Values;

    // The entries the latest commit inserted, changed or removed in stores with watchers; the host takes them after the commit.
    internal List<GesStoreEvent> Events { get; } = [];

    // Adds the route of a type another host owns; the builder checks that the host owns no source for it.
    internal void AddRoute(GesHandleType type, IGesChangeRoute route)
    {
        (_routes ??= new(StringComparer.Ordinal)).Add(type.Name, new GesRoutedType(type, route, type.Resolved.State!.DeclaredNames()));
    }

    // The routed type of a name, or null when the host has no route for it.
    internal GesRoutedType? Routed(string typeName) => _routes is not null && _routes.TryGetValue(typeName, out var routed) ? routed : null;

    // Whether the running block recorded operations for a route.
    internal bool Routing => _operations.Count > 0;

    // Records one operation of the running block on a routed type; a second route rejects the block.
    internal void Record(GesRoutedType routed, GesChangeOperation operation)
    {
        if (_route is null) _route = routed;
        else if (!ReferenceEquals(_route.Route, routed.Route)) Reject(GesTransactionReason.SeveralSources);
        _operations.Add(operation);
    }

    // Whether an earlier operation of the running block replaced the place; a later one there carries no base
    // (specs/HostRuntime.md#change-bases).
    internal bool Replaced(string typeName, GesHandle entry, in GesChangePath path)
    {
        foreach (var operation in _operations)
            if (operation.Replaces(typeName, entry, path)) return true;
        return false;
    }

    // The native store listeners by type name in registration order (specs/HostRuntime.md#store-listeners); a store takes its
    // listeners when it is created.
    private Dictionary<string, IGesStoreListener[]>? _listeners;

    internal void SetListeners(Dictionary<string, IGesStoreListener[]> listeners)
    {
        _listeners = listeners;
        foreach (var store in _stores.Values) store.Listeners = Listeners(store.Type.Name);
    }

    private IGesStoreListener[]? Listeners(string typeName) => _listeners is not null && _listeners.TryGetValue(typeName, out var listeners) ? listeners : null;

    // The stores of the host's own storage that have listeners and entries, in the scalar order of their type names: those a
    // reset without the storage empties and reports (specs/HostRuntime.md#store-listeners).
    internal List<GesInternalStore>? ListenedOwnStores()
    {
        List<GesInternalStore>? stores = null;
        foreach (var store in _stores.Values)
            if (store.Source is null && store.Listeners is not null && store.Count > 0) (stores ??= []).Add(store);
        stores?.Sort(static (left, right) => GesText.ScalarComparer.Compare(left.Type.Name, right.Type.Name));
        return stores;
    }

    internal void SetCommitWriter(IGesCommitWriter writer, bool keepsTexts)
    {
        _keepsTexts = keepsTexts;
        _writer = writer;
        _commit = new GesStorageCommit(_host!);
    }

    internal GesInternalStore? Store(string typeName) => _stores.TryGetValue(typeName, out var store) ? store : null;

    // Whether a handle type name is one of the host's internal types, the built-in `@Transaction` included.
    internal bool IsInternal(string typeName)
        => (_stores.TryGetValue(typeName, out var store) && store.Type.IsInternal) || string.Equals(typeName, GesHandleType.TransactionTypeName, StringComparison.Ordinal);

    // The store of a declaration; the same name with another declaration hash or entry size is a conflict and gives null.
    internal GesInternalStore? Declare(GesHandleType type, ulong hash, long entryBytes, out bool created)
    {
        created = false;
        if (_stores.TryGetValue(type.Name, out var store)) return store.Hash == hash && store.MaxEntryBytes == entryBytes ? store : null;
        store = new GesInternalStore(type, hash, entryBytes) { Listeners = Listeners(type.Name) };
        _stores.Add(type.Name, store);
        created = true;
        return store;
    }

    // The store of an external type the host owns (specs/HostRuntime.md#sources): its own storage without a source, or
    // the shadow of a native source, writable or read-only.
    internal GesInternalStore DeclareExternal(GesHandleType type, IGesHandleResolver? source, bool writable)
    {
        var store = new GesInternalStore(type, source, writable) { Listeners = Listeners(type.Name) };
        _stores.Add(type.Name, store);
        if (source is IGesHandleSource && writable) _writable.Add(store);
        if (source is not null) return store;
        foreach (var other in _stores.Values)
        {
            LinkRoot(store, other);
            LinkRoot(other, store);
        }

        return store;
    }

    // Links a store with its root's when the host's own storage keeps both and an entry needs its root.
    private void LinkRoot(GesInternalStore store, GesInternalStore root)
    {
        if (!store.Type.LivesWithRoot || store.Source is not null || root.Source is not null ||
            !string.Equals(store.Type.Root!.Name, root.Type.Name, StringComparison.Ordinal)) return;
        _rooted = true;
        if (store.Type.OnRemove == GesRemovePolicy.Restrict) _restricted = true;
        store.RootStore = root;
        var dependents = root.Dependents ??= [];
        var at = 0;
        while (at < dependents.Count && GesText.CompareScalarOrdinal(dependents[at].Type.Name, store.Type.Name) < 0) at++;
        dependents.Insert(at, store);
    }

    // The keyed types with `on remove cascade` or `on remove restrict`, with their roots, whose rule has no effect here: the
    // host owns the type or its root, but does not keep both in its own storage. In type order.
    internal SortedDictionary<string, string> InactiveRootRules()
    {
        var inactive = new SortedDictionary<string, string>(GesText.ScalarComparer);
        foreach (var store in _stores.Values)
        {
            if (!store.External) continue;
            if (store.Type is { IsKeyed: true, LivesWithRoot: true } && store.RootStore is null) inactive[store.Type.Name] = store.Type.Root!.Name;
            foreach (var name in store.Type.RuledTypes)
                if (Store(name) is not { RootStore: not null }) inactive[name] = store.Type.Name;
        }

        return inactive;
    }

    // Loads the committed state of a native source's entry into its shadow before a block changes it; nothing for an
    // entry the shadow holds or a missing one.
    internal void Shadow(GesInternalStore store, GesHandle key, in GesValue state)
    {
        var slot = store.Find(key);
        if (slot >= 0 || state.IsNothing) return;
        if (store.Count == 0) _shadowed.Add(store);
        slot = store.Insert(~slot, key);
        var fields = Scratch(store.FieldCount);
        store.ReadState(state, fields);
        store.Write(slot, fields, 0, false);
        fields.Clear();
    }

    // Takes back a store that a failed Load created and no Program uses.
    internal void Forget(string typeName)
    {
        if (_stores.TryGetValue(typeName, out var store) && store.Count == 0) _stores.Remove(typeName);
    }

    internal void Clear()
    {
        // Native sources keep their objects; only the host's own storage is cleared.
        foreach (var store in _stores.Values)
            if (store.Source is null)
                store.Clear();
        ClearRows();
        ClearShadows();
        ClearOperations();
        InBlock = false;
        Bytes = 0;
    }

    internal void Begin(bool overwrite = false)
    {
        // Nothing of the block before may be left, except in a function call, whose accepted blocks stay staged.
        if (_inCall) BeginCallBlock();
        else
        {
            if (_rowCount > 0) ClearRows();
            if (_shadowed.Count > 0) ClearShadows();
        }

        ClearOperations();
        InBlock = true;
        Overwrite = overwrite;
        _proposalChecked = false;
        Parked = 0;
        LimitExempt = false;
        _kind = GesStorageCommitKind.Block;
        _author = 0;
        _replaced = null;
        _orphans = null;
        _key = null;
        _reason = GesTransactionReason.None;
        _detail = null;
        ClearIssues();
        FailedEntry = null;
    }

    // Begins a keyed block: returns the transaction id of the key's first result, which the block then reports without
    // running, or 0 for a new key, which the commit records. A new key over the bounds rejects the block with OwnerLimit.
    internal long Begin(bool overwrite, GesIdempotencyKey key)
    {
        Begin(overwrite);
        if (!Keys.Enabled) return 0;
        if ((_inCall ? FindCallKey(key) : Keys.Find(key)) is var first and not 0)
        {
            InBlock = false;
            return first;
        }

        _key = key;
        if (!Keys.HasRoom(key.Author, _inCall ? _callKeys.Count : 0)) Reject(GesTransactionReason.OwnerLimit);
        return 0;
    }

    // Settles a pending transaction in the log and its key.
    internal void Settle(long id, GesTransactionReason reason, string? detail, int conflicts = 0, GesLoggedIssues? issues = null)
    {
        Log.Settle(id, reason, detail, conflicts, issues);
        Keys.Settle(id, reason, detail, conflicts, issues);
    }

    internal bool Rejected => _reason != GesTransactionReason.None;

    // The reason of the running block's rejection; None while it is not rejected.
    internal GesTransactionReason Reason => _reason;

    // Whether the running block is a compensation, which the storage limit never refuses (specs/HostRuntime.md#compensation).
    internal bool LimitExempt { get; set; }

    // Makes the running block a load, which never cascades (specs/HostRuntime.md#entries-and-their-root).
    internal void BeginLoad()
    {
        _replaced = [];
        _kind = GesStorageCommitKind.Load;
    }

    // Makes the running block a change request of a party or the compensation of one.
    internal void SetOrigin(GesStorageCommitKind kind, int author)
    {
        _kind = kind;
        _author = author;
    }

    // Replaces every entry of a store by those the load writes next.
    internal void Replace(GesInternalStore store)
    {
        _replaced!.Add(store);
        RemoveAll(store, null);
    }

    // The entries the last load would leave without their root, in handle order; null without any.
    internal List<GesHandle>? Orphans => _orphans;

    // Whether the running or last block is a `transaction overwrite` block, whose routed operations carry no base.
    internal bool Overwrite { get; private set; }

    // Rejects the running block; the first reason stays.
    internal void Reject(GesTransactionReason reason, string? detail = null)
    {
        if (_reason != GesTransactionReason.None) return;
        _reason = reason;
        _detail = detail;
    }

    // Rejects the running block with a reason that replaces an earlier one, as a conflict replaces the replay's failure; the
    // earlier rejection's issues go with it.
    internal void Override(GesTransactionReason reason)
    {
        _reason = reason;
        _detail = null;
        _issues.Clear();
        _failure = null;
    }

    // The failure that rejected the running block with #failedValue and the place a verb would have written it to; null without.
    private GesRejectedFailure? _failure;

    // Rejects the running block because a verb would write a failure (specs/Language.md#failures-in-a-transaction): the first in
    // canonical order the value holds, below the path of the verb, whose entry is null where it is not known. False when the
    // value holds none, or only those that their `:Failure` alternatives in the state schema take at the place of a `set` or an
    // `append` (specs/Schemas.md#failures).
    internal bool RejectFailure(in GesValue value, GesHandle? entry, string path, GesResolvedDeclaration? state = null, in GesChangePath place = default, bool append = false)
    {
        if (!value.HoldsFailure) return false;
        if (Rejected) return true;
        if (GesRejectedFailure.Of(in value, entry, path, state is { ReachesFailure: true } ? GesStatePlaces.Types(state, place, append) : null) is not { } failure) return false;
        _reason = GesTransactionReason.FailedValue;
        _failure = failure;
        return true;
    }

    // Rejects the running block because an arithmetic verb has no result for its present operands, at the whole place of the
    // verb or, from 0, at an element of its List. The caller then names the place.
    internal void RejectInvalidMath(int element)
    {
        if (Rejected) return;
        _reason = GesTransactionReason.FailedValue;
        _failure = new GesRejectedFailure(in GesValue.InvalidMath, null, element < 0 ? string.Empty : "[" + (element + 1).ToString(CultureInfo.InvariantCulture) + "]");
        _isUnplaced = true;
    }

    // Names the entry and the place of the verb that RejectInvalidMath rejected; nothing after any other end of the verb.
    internal void PlaceFailure(GesHandle? entry, in GesChangePath path)
    {
        if (_isUnplaced) PlaceFailure(entry, path.Text ?? string.Empty);
    }

    internal void PlaceFailure(GesHandle? entry, string path)
    {
        if (!_isUnplaced) return;
        _isUnplaced = false;
        _failure = new GesRejectedFailure(in GesValue.InvalidMath, entry, path + _failure!.Path);
    }

    private bool _isUnplaced;

    // The tag of the failure that rejected the running block.
    internal string? FailureTag => _failure?.Value.FailureTag;

    // Adds an issue of the running change request's rejection; the caller adds them in ascending operation order.
    internal void AddIssue(IReadOnlyList<GesChangeOperation> operations, GesChangeIssue issue)
    {
        _issueOperations = operations;
        _issues.Add(issue);
    }

    // Lets go of the request's operations too, whose bases hold states.
    private void ClearIssues()
    {
        _failure = null;
        if (_issueOperations is null) return;
        _issues.Clear();
        _issueOperations = null;
    }

    // The issues of the running block's rejection with the operations they name; null without issues.
    internal GesLoggedIssues? Issues => _issues.Count > 0 ? new GesLoggedIssues(_issues.ToArray(), _issueOperations!, _failure) : _failure is { } failure ? new GesLoggedIssues(failure) : null;

    // The entry that rejected the block in the last check: its state broke its type's record rules (#fieldRule), or it has no
    // root (#missingRoot), then the first in handle order.
    internal GesHandle? FailedEntry { get; private set; }

    // The place in the failed entry's state that broke a rule, as far as a change path reaches; empty when it is not known.
    internal IReadOnlyList<GesChangePathStep> FailedPlace { get; private set; } = [];

    // Parks the running change request's conflicts (specs/HostRuntime.md#parked-conflicts): its own changes are dropped, and
    // the caller stages one `@Conflict` entry per conflict, which the commit writes while it logs the request as rejected.
    internal void Park(int conflicts)
    {
        ClearRows();
        ClearShadows();
        ClearOperations();
        Parked = conflicts;
    }

    // The state of an entry as the running block leaves it; Nothing for a missing or removed entry.
    internal GesValue StagedState(GesInternalStore store, GesHandle key)
    {
        var row = FindRow(store, key);
        if (row >= 0) return _rows[row].Exists ? RecordOf(_rows[row]) : default;
        var slot = store.Find(key);
        return slot >= 0 ? store.Record(slot) : default;
    }

    // The pending row of an entry, made from its committed fields or from the defaults when it is missing or removed.
    internal int Upsert(GesInternalStore store, GesHandle key)
    {
        var row = FindRow(store, key);
        if (row >= 0)
        {
            var existing = _rows[row];
            if (_inCall) Keep(existing);
            if (!existing.Exists)
            {
                existing.Touch();
                store.Defaults.CopyTo(existing.Fields);
                existing.Exists = true;
                existing.Recreated = true;
            }

            return row;
        }

        var made = NewRow(store, key);
        var slot = SlotOf(made);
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
            if (_inCall) Keep(_rows[row]);
            _rows[row].Touch();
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
            if (row.Store != store || root is not null && !GesHandle.KeyEquals(row.Key.Id, root.Id)) continue;
            if (_inCall) Keep(row);
            row.Touch();
            row.Exists = false;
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

    // A pending field, and all of an entry, for a caller that changes them before it asks the storage anything else.
    internal ref GesValue Field(int row, int field)
    {
        var target = _rows[row];
        target.Touch();
        return ref target.Fields[field];
    }

    internal GesHandle KeyOf(int row) => _rows[row].Key;

    internal Span<GesValue> Fields(int row)
    {
        var target = _rows[row];
        target.Touch();
        return target.Fields.AsSpan(0, target.Store.FieldCount);
    }

    // The next row of the store from the cursor on that exists, for the normalization loop; -1 when none is left.
    internal int Next(GesInternalStore store, ref int cursor)
    {
        while (cursor < _rowCount)
        {
            var row = _rows[cursor++];
            // An entry that only earlier blocks of a function call touched is normalized already.
            if (row.Store == store && row.Exists && row.Block == _block) return cursor - 1;
        }

        return -1;
    }

    // Commits or rejects the running block and returns its transaction id.
    internal long Commit(IGesRuntimeObserver? observer, GesVirtualMachine? vm)
    {
        InBlock = false;
        if (_inCall) return EndCallBlock(vm!);
        if (_operations.Count > 0) return CommitRouted(observer);
        long delta = 0;
        // A change request's proposal was checked and normalized already, and nothing changed its rows since.
        if (_reason == GesTransactionReason.None && !_proposalChecked) CheckOneSource();
        if (_reason == GesTransactionReason.None && !_proposalChecked) NormalizeExternal();
        if (_rooted && _reason == GesTransactionReason.None)
        {
            if (_replaced is not null) CheckLoadedRoots();
            else if (CheckRoots()) Cascade();
        }

        if (_reason == GesTransactionReason.None)
        {
            for (var index = 0; index < _rowCount; index++)
            {
                var row = _rows[index];
                // A native source's entries are its own; only the host's storage counts against the limit.
                if (row.Store.Source is not null)
                {
                    row.NewBytes = 0;
                    continue;
                }

                var store = row.Store;
                var slot = row.Existed ? SlotOf(row) : -1;
                var oldBytes = slot >= 0 ? store.EntryBytes(slot) : 0;
                if (!row.Exists) row.NewBytes = 0;
                else if (slot < 0) row.NewBytes = GesInternalStore.EntryBytesOf(row.Key, row.Fields.AsSpan(0, store.FieldCount));
                else
                {
                    row.NewBytes = oldBytes;
                    for (var field = 0; field < store.FieldCount; field++) row.NewBytes += GesInternalStore.MoreBytes(in row.Fields[field], in store.Field(slot, field));
                }

                delta += row.NewBytes - oldBytes;
            }

            if (Limit > 0 && !LimitExempt && delta > 0 && Bytes + delta > Limit) _reason = GesTransactionReason.StorageLimit;
        }

        if (_reason == GesTransactionReason.None && _writable.Count > 0) CommitSources();
        if (_writer is not null && _reason == GesTransactionReason.None) WriteCommit();
        var parked = _reason == GesTransactionReason.None ? Parked : 0;
        // A parked request's issues name its conflicts; a parked request the commit rejects after all has none.
        var issues = parked > 0 || (_reason != GesTransactionReason.None && Parked == 0) ? Issues : null;
        var id = parked > 0 ? Log.Add(GesTransactionReason.Conflict, null, parked, issues) : Log.Add(_reason, _detail, 0, issues, _reason == GesTransactionReason.MissingRoot ? FailedEntry!.TypeName : null);
        RecordKey(id, parked > 0 ? GesTransactionReason.Conflict : _reason, parked > 0 ? null : _detail, parked, pending: false, issues);
        ClearIssues();
        if (_reason != GesTransactionReason.None)
        {
            ClearRows();
            ClearShadows();
            observer?.TransactionRejected(id, _reason);
            return id;
        }

        if (_rowCount > SearchedRows) ApplyMany(vm);
        else
            for (var index = 0; index < _rowCount; index++) Apply(_rows[index], vm);
        Bytes += delta;
        ClearRows();
        ClearShadows();
        if (parked > 0) observer?.TransactionRejected(id, GesTransactionReason.Conflict);
        else observer?.TransactionCommitted(id, delta);
        return id;
    }

    // Commits a block that changes a type another host owns (specs/HostRuntime.md#change-requests): it may write no other
    // source, and its transaction stays pending until the owner's answer; the host sends the operations through the route.
    private long CommitRouted(IGesRuntimeObserver? observer)
    {
        if (_reason == GesTransactionReason.None)
            for (var index = 0; index < _rowCount; index++)
                if (Writes(_rows[index]))
                {
                    _reason = GesTransactionReason.SeveralSources;
                    break;
                }

        if (_reason == GesTransactionReason.None && PendingLimit > 0 && Log.PendingCount >= PendingLimit) _reason = GesTransactionReason.PendingLimit;
        ClearRows();
        ClearShadows();
        if (_reason != GesTransactionReason.None)
        {
            ClearOperations();
            var issues = Issues;
            var rejected = Log.Add(_reason, _detail, 0, issues);
            RecordKey(rejected, _reason, _detail, 0, pending: false, issues);
            ClearIssues();
            observer?.TransactionRejected(rejected, _reason);
            return rejected;
        }

        var id = Log.AddPending();
        var key = _key is { } sent ? sent.Value : GesValue.GesNothing();
        RecordKey(id, GesTransactionReason.None, null, 0, pending: true, null);
        PendingSend = (id, _route!, key);
        return id;
    }

    // Records the key of a change request the owner proposes to a participant as pending.
    internal void RecordPendingKey(long id) => RecordKey(id, GesTransactionReason.None, null, 0, pending: true, null);

    private void RecordKey(long id, GesTransactionReason reason, string? detail, int conflicts, bool pending, GesLoggedIssues? issues)
    {
        if (_key is not { } key) return;
        _key = null;
        Keys.Record(key, id, reason, detail, conflicts, pending, issues);
    }

    // The limit of pending transactions; 0 or less is no limit.
    internal int PendingLimit { get; set; }

    // The routed block the last commit left pending, with its key or Nothing, which the caller sends with Operations.
    internal (long Id, GesRoutedType Route, GesValue Key)? PendingSend { get; set; }

    // The recorded operations of the pending send; the list is reused and cleared by ClearRoutedSend.
    internal IReadOnlyList<GesChangeOperation> Operations => _operations;

    internal void ClearRoutedSend()
    {
        PendingSend = null;
        ClearOperations();
    }

    // Checks a change request's staged rows for a participant, which applies them itself (specs/HostRuntime.md#change-requests):
    // one source and the state schema, as a commit does. Returns false when the block is rejected; the caller then commits it
    // to log the rejection, or else collects the changes and discards the block.
    internal bool CheckProposal()
    {
        FailedEntry = null;
        FailedPlace = [];
        if (_reason == GesTransactionReason.None) CheckOneSource();
        if (_reason == GesTransactionReason.None) NormalizeExternal();
        if (_rooted && _reason == GesTransactionReason.None) CheckRoots();
        _proposalChecked = _reason == GesTransactionReason.None;
        return _proposalChecked;
    }

    // Whether CheckProposal accepted the running block's rows, so that its commit neither checks nor normalizes them again.
    private bool _proposalChecked;

    // Rejects a block that leaves an entry it writes without its root (specs/HostRuntime.md#entries-and-their-root): one it
    // creates, or one whose root it removes. An entry that had no root before the block may change. The state after all
    // operations counts, so their order does not matter. A removed root with an entry declared `on remove restrict` rejects
    // the block as well.
    private bool CheckRoots()
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store.RootStore is not { } root || !row.Exists || !(row.Recreated || Writes(row)) || RootExists(root, row.Key.Id)) continue;
            if (!row.Existed || root.HasId(root.FindId(row.Key.Id), row.Key.Id)) Orphan(row.Key);
        }

        if (_restricted) CheckRestricted();
        return _reason == GesTransactionReason.None;
    }

    // Rejects a block that removes a root while an entry of it declared `on remove restrict` stays.
    private void CheckRestricted()
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store.Dependents is not { } dependents || row.Exists || !row.Existed) continue;
            foreach (var store in dependents)
            {
                if (store.Type.OnRemove != GesRemovePolicy.Restrict) continue;
                var touched = HasRows(store, _rowCount);
                for (var slot = store.FindId(row.Key.Id); store.HasId(slot, row.Key.Id); slot++)
                {
                    if (touched && FindRow(store, store.Key(slot)) is var known and >= 0 && !_rows[known].Exists) continue;
                    // The entries of one root are in handle order, so its first one decides.
                    Orphan(store.Key(slot));
                    break;
                }
            }
        }
    }

    // Rejects the block for an entry without its root; the first one in handle order stays the failed entry.
    private void Orphan(GesHandle key)
    {
        if (_reason == GesTransactionReason.None) FailedEntry = key;
        else if (key.CompareTo(FailedEntry) < 0) FailedEntry = key;
        _reason = GesTransactionReason.MissingRoot;
    }

    // Removes the entries of every root the block removes that the block does not write itself; they become rows of the
    // block, so the commit treats them like its own removals.
    internal void Cascade()
    {
        if (!_rooted) return;
        var written = _rowCount;
        for (var index = 0; index < written; index++)
        {
            var row = _rows[index];
            if (row.Store.Dependents is not { } dependents || row.Exists || !row.Existed) continue;
            foreach (var store in dependents)
            {
                var touched = HasRows(store, written);
                for (var slot = store.FindId(row.Key.Id); store.HasId(slot, row.Key.Id); slot++)
                {
                    var key = store.Key(slot);
                    // CheckRoots passed, so a row of the block that still exists leaves its entry unchanged.
                    var known = touched ? FindRow(store, key) : -1;
                    if (known >= 0)
                    {
                        _rows[known].Touch();
                        _rows[known].Exists = false;
                        continue;
                    }

                    var made = NewRow(store, key);
                    made.Existed = true;
                    made.Exists = false;
                }
            }
        }
    }

    // Rejects a load that leaves an entry without its root in a type it replaces or whose root's type it replaces, and
    // collects all of them; a load never cascades, since it would delete entries its document does not mention.
    private void CheckLoadedRoots()
    {
        foreach (var store in _stores.Values)
        {
            if (store.RootStore is not { } root || !_replaced!.Contains(store) && !_replaced.Contains(root)) continue;
            var roots = new HashSet<GesHandle>();
            Remaining(root, key => roots.Add(key));
            var typeName = root.Type.Name;
            Remaining(store, key =>
            {
                if (roots.Contains(GesHandle.Create(typeName, key.Id))) return;
                Orphan(key);
                (_orphans ??= []).Add(key);
            });
        }

        _orphans?.Sort(static (left, right) => left.CompareTo(right));
    }

    // Visits the keys a store holds after the block.
    private void Remaining(GesInternalStore store, Action<GesHandle> visit)
    {
        var rows = new HashSet<GesHandle>();
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store != store) continue;
            rows.Add(row.Key);
            if (row.Exists) visit(row.Key);
        }

        for (var slot = 0; slot < store.Count; slot++)
            if (!rows.Contains(store.Key(slot))) visit(store.Key(slot));
    }

    // Takes back what a compensation must not do to a root and its entries (specs/HostRuntime.md#compensation): the removal of
    // a root that still has entries, then the restoration of an entry without its root. Returns whether it took back any.
    internal bool KeepRoots()
    {
        if (!_rooted) return false;
        var kept = false;
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store.Dependents is null || row.Exists || !row.Existed || !HasEntries(row)) continue;
            TakeBack(row);
            kept = true;
        }

        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store.RootStore is not { } root || !row.Exists || row.Existed || RootExists(root, row.Key.Id)) continue;
            TakeBack(row);
            kept = true;
        }

        return kept;
    }

    // Whether a root of the block has committed entries that the block does not remove.
    private bool HasEntries(Row root)
    {
        foreach (var store in root.Store.Dependents!)
            for (var slot = store.FindId(root.Key.Id); store.HasId(slot, root.Key.Id); slot++)
                if (FindRow(store, store.Key(slot)) is var known && (known < 0 || _rows[known].Exists))
                    return true;
        return false;
    }

    // Makes a row leave its entry as it is.
    private static void TakeBack(Row row)
    {
        row.Touch();
        row.Exists = row.Existed;
        var slot = SlotOf(row);
        if (slot < 0) return;
        for (var field = 0; field < row.Store.FieldCount; field++) row.Fields[field] = row.Store.Field(slot, field);
    }

    // Whether a store holds the root with the id after the block.
    private bool RootExists(GesInternalStore root, in GesValue id)
    {
        if (_rowCount > SearchedRows)
        {
            var known = FindIndexed(root, GesHandle.Create(root.Type.Name, id));
            return known >= 0 ? _rows[known].Exists : root.HasId(root.FindId(id), id);
        }

        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store == root && GesHandle.KeyEquals(row.Key.Id, id)) return row.Exists;
        }

        return root.HasId(root.FindId(id), id);
    }

    // Whether one of the first rows belongs to the store; a large block, which finds a row by its key at once, does not look.
    private bool HasRows(GesInternalStore store, int count)
    {
        if (count > SearchedRows) return true;
        for (var index = 0; index < count; index++)
            if (_rows[index].Store == store) return true;
        return false;
    }

    // The entries the staged rows change, in row order, with their state before and after the block; Nothing for a missing
    // entry or a removed one.
    internal void CollectChanges(List<(GesHandle Entry, GesValue Current, GesValue Proposed)> changes)
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (!Writes(row)) continue;
            var slot = SlotOf(row);
            changes.Add((row.Key, slot >= 0 ? row.Store.Record(slot) : default, row.Exists ? RecordOf(row) : default));
        }
    }

    // The states a script reads of an entry before and after the running block (specs/Language.md#change-requests): `current` and
    // `proposed`, which CollectChanges gave, with their computed fields; the commit keeps the second one.
    internal void ReadStates(GesInternalStore store, GesHandle key, ref GesValue current, ref GesValue proposed)
    {
        var slot = store.Find(key);
        // The state of a native source may not fit its schema; its stored fields are read then.
        try
        {
            if (!current.IsNothing) current = store.State(slot);
        }
        catch (GesVmException)
        {
        }

        if (proposed.IsNothing) return;
        try
        {
            var row = _rows[FindRow(store, key)];
            if (row.State.Kind == GesBytecodeTypeKind.Nothing) row.State = store.State(RecordOf(row), slot);
            proposed = row.State;
        }
        catch (GesVmException)
        {
        }
    }

    // The state Record of the entry a row leaves.
    private static GesValue RecordOf(Row row)
    {
        var store = row.Store;
        if (!store.External) return store.StateRecord(row.Fields.AsSpan(0, store.FieldCount));
        if (row.Record.Kind == GesBytecodeTypeKind.Nothing) row.Record = store.StateRecord(row.Fields.AsSpan(0, store.FieldCount));
        return row.Record;
    }

    // The committed slot of a row's entry, or the complement of the one it would take.
    private static int SlotOf(Row row)
    {
        if (row.Layout != row.Store.Layout)
        {
            row.Slot = row.Store.Find(row.Key);
            row.Layout = row.Store.Layout;
        }

        return row.Slot;
    }

    // Ends a block without writing it.
    internal void Discard()
    {
        InBlock = false;
        ClearRows();
        ClearShadows();
        ClearOperations();
    }

    private void ClearOperations()
    {
        _operations.Clear();
        _route = null;
    }

    // Rejects a block that writes the types of more than one source (specs/HostRuntime.md#sources): the host's own
    // storage, internal stores included, is one source and the type of each native source another, so the block makes at
    // most one Commit call and stays all or nothing. A row that leaves its entry as it found it writes no source.
    private void CheckOneSource()
    {
        // Without a store of a native source, all rows write the host's own storage.
        var isOwn = true;
        for (var index = 0; index < _rowCount && isOwn; index++) isOwn = _rows[index].Store.Source is null;
        if (isOwn) return;
        object? first = null;
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (!Writes(row)) continue;
            var store = row.Store;
            var source = store.Source is null ? this : (object)store;
            if (first is null) first = source;
            else if (!ReferenceEquals(first, source))
            {
                _reason = GesTransactionReason.SeveralSources;
                return;
            }
        }
    }

    // Whether a row changes its entry: it creates, removes or changes a field of it.
    private static bool Writes(Row row) => row.Writes ??= Compare(row);

    private static bool Compare(Row row)
    {
        var store = row.Store;
        var slot = SlotOf(row);
        if (!row.Exists) return slot >= 0;
        if (slot < 0) return true;
        var fields = row.Fields.AsSpan(0, store.FieldCount);
        for (var field = 0; field < fields.Length; field++)
        {
            ref readonly var committed = ref store.Field(slot, field);
            if (!fields[field].IsIdentical(in committed) && !fields[field].EqualsWithReasons(in committed)) return true;
        }

        return false;
    }

    // Writes one committed row into its store, forgets the states read of its entry and records the store event.
    private void Apply(Row row, GesVirtualMachine? vm, bool many = false)
    {
        var store = row.Store;
        var slot = SlotOf(row);
        if (!row.Exists)
        {
            if (slot < 0) return;
            if (store.RecordsEvents) Events.Add(new(store, row.Key, GesStoreEventKind.Remove));
            vm?.ForgetHandleState(row.Key, store.Source is null ? store.Revision(slot) : -1, true);
            if (many) store.Release(slot);
            else store.Remove(slot);
            return;
        }

        var fields = row.Fields.AsSpan(0, store.FieldCount);
        if (slot < 0 || row.Inserted)
        {
            if (slot < 0)
            {
                if (store.Source is not null && store.Count == 0) _shadowed.Add(store);
                slot = store.Insert(~slot, row.Key);
            }

            row.Inserted = false;
            vm?.ForgetHandleState(row.Key, -1, true);
            store.Write(slot, fields, row.NewBytes, true, in row.Record, in row.State, in row.Text);
            if (store.RecordsEvents) Events.Add(new(store, row.Key, GesStoreEventKind.Insert));
            return;
        }

        var changed = Writes(row);
        if (changed) vm?.ForgetHandleState(row.Key, store.Source is null ? store.Revision(slot) : -1, false);
        store.Write(slot, fields, row.NewBytes, changed, in row.Record, in row.State, in row.Text);
        if (changed && store.RecordsEvents) Events.Add(new(store, row.Key, GesStoreEventKind.Change));
    }

    // Writes the rows of a large block as Apply does one by one, but moves the entries of a store only twice: once to make room for
    // all new keys, once to close the gaps of the removed ones.
    private void ApplyMany(GesVirtualMachine? vm)
    {
        List<Row>? inserted = null;
        for (var index = 0; index < _rowCount; index++)
            if (_rows[index].Exists && SlotOf(_rows[index]) < 0) (inserted ??= []).Add(_rows[index]);
        if (inserted is not null)
        {
            inserted.Sort(static (left, right) => left.Key.CompareTo(right.Key));
            for (int from = 0, to; from < inserted.Count; from = to)
            {
                var store = inserted[from].Store;
                for (to = from + 1; to < inserted.Count && inserted[to].Store == store;) to++;
                if (store.Source is not null && store.Count == 0) _shadowed.Add(store);
                var keys = new GesHandle[to - from];
                for (var index = 0; index < keys.Length; index++) keys[index] = inserted[from + index].Key;
                var slots = store.InsertAll(keys);
                for (var index = 0; index < keys.Length; index++)
                {
                    var row = inserted[from + index];
                    row.Inserted = true;
                    row.Slot = slots[index];
                    row.Layout = store.Layout;
                }
            }
        }

        for (var index = 0; index < _rowCount; index++) Apply(_rows[index], vm, many: true);
        foreach (var store in _stores.Values) store.Compact();
    }

    // Checks every entry a block leaves in an external store against the state schema and takes its normalized fields;
    // an entry that does not fit rejects the block.
    private void NormalizeExternal()
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (!row.Exists || !row.Store.External) continue;
            row.Touch();
            if (row.Store.Normalize(row.Fields.AsSpan(0, row.Store.FieldCount), SlotOf(row))) continue;
            _reason = GesTransactionReason.FieldRule;
            FailedEntry = row.Key;
            FailedPlace = GesSchemaValueCheck.FailingPlace(RecordOf(row).AsMap()!, row.Store.Type.Resolved.State!);
            return;
        }
    }

    // Hands the one writable native source the block writes its changes, in key order; a source that throws rejects it.
    private void CommitSources()
    {
        var changes = _changes;
        foreach (var store in _writable)
        {
            var source = (IGesHandleSource)store.Source!;
            changes.Clear();
            for (var index = 0; index < _rowCount; index++)
            {
                var row = _rows[index];
                if (row.Store != store) continue;
                var slot = SlotOf(row);
                GesHandleChange change;
                if (!row.Exists)
                {
                    if (slot < 0) continue;
                    change = new GesHandleChange(GesHandleChangeKind.Removed, row.Key);
                }
                else if (slot < 0) change = new GesHandleChange(GesHandleChangeKind.Created, row.Key, RecordOf(row));
                else
                {
                    if (!Writes(row)) continue;
                    change = new GesHandleChange(GesHandleChangeKind.Changed, row.Key, RecordOf(row));
                }

                changes.Add(change);
            }

            if (changes.Count == 0) continue;

            changes.Sort(static (left, right) => left.Handle.CompareTo(right.Handle));
            _host?.BeginStorageCallback();
            try
            {
                source.Commit(_changesView);
            }
            catch (Exception exception) when (exception is not GesFatalRuntimeException)
            {
                _reason = GesTransactionReason.SourceFailed;
            }
            finally
            {
                _host?.EndStorageCallback();
                // The view is valid only during the call; the reused list keeps no changes after it.
                changes.Clear();
            }

            return;
        }
    }

    // Hands the commit writer a block that changes entries of types the host stores itself; a writer that throws rejects it.
    private void WriteCommit()
    {
        var changes = false;
        for (var index = 0; index < _rowCount && !changes; index++) changes = _rows[index].Store.OwnStorage && Writes(_rows[index]);
        if (!changes) return;
        _host!.BeginStorageCallback();
        _commit!.Begin(_kind, _callId != 0 ? _callId : Log.LastId + 1, _author);
        try
        {
            _writer!.Write(_commit);
        }
        catch (Exception exception) when (exception is not GesFatalRuntimeException)
        {
            // A print the host could not load tells itself apart, because a smaller change or a higher limit helps
            // (specs/HostRuntime.md#store-document-limits).
            _reason = exception is GesDocumentException { Code: GesDocumentDiagnostic.LimitExceeded, LimitName: not null } ? GesTransactionReason.DocumentLimit : GesTransactionReason.SourceFailed;
        }
        finally
        {
            _commit.End();
            _host.EndStorageCallback();
        }
    }

    // The names of the types the commit writer hears of, in the order the block first changes them.
    internal void CollectCommitTypes(List<string> types)
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store.OwnStorage && Writes(row) && !types.Contains(row.Store.Type.Name)) types.Add(row.Store.Type.Name);
        }
    }

    // The changes the commit writer hears of, in the order Apply makes them, with the revisions it will give them.
    internal void CollectCommitChanges(List<GesCommitChange> changes)
    {
        var revisions = new List<(GesInternalStore Store, long Revision)>();
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            var store = row.Store;
            if (!store.OwnStorage || !Writes(row)) continue;
            long revision = 0;
            if (store.Type.Version == GesHandleVersionKind.Revision)
            {
                var at = 0;
                while (at < revisions.Count && revisions[at].Store != store) at++;
                if (at == revisions.Count) revisions.Add((store, store.LastRevision));
                revision = revisions[at].Revision + 1;
                revisions[at] = (store, revision);
            }

            var kind = !row.Exists ? GesHandleChangeKind.Removed : SlotOf(row) < 0 ? GesHandleChangeKind.Created : GesHandleChangeKind.Changed;
            var state = row.Exists ? RecordOf(row) : default;
            changes.Add(new GesCommitChange(kind, row.Key.WithoutVersion(), state, revision));
        }
    }

    // The entries the running block leaves in a store it touches or removes from it, in key order; the fields of a removed one
    // are null. `Row` is what RowText takes.
    internal List<(GesHandle Key, GesValue[]? Fields, int Row)> StagedEntries(GesInternalStore store)
    {
        var entries = new List<(GesHandle Key, GesValue[]? Fields, int Row)>();
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store == store) entries.Add((row.Key, row.Exists ? row.Fields : null, index));
        }

        entries.Sort(static (left, right) => left.Key.CompareTo(right.Key));
        return entries;
    }

    // Whether a print in this format, at this level and in this form takes the texts a store keeps. Only one of a commit, which `staged` says,
    // makes the store keep them, and only of the host's own storage: a native source answers anew, and what an internal type
    // writes is its Program's matter.
    internal bool TakesTexts(GesInternalStore store, GesDocumentFormat format, int level, bool utf8, bool staged)
    {
        if (store.KeepsTexts(format, level, utf8)) return true;
        if (!staged || !_keepsTexts || !store.OwnStorage) return false;
        store.KeepTexts(format, level, utf8);
        // What an earlier print of the same commit left on the rows is of another format, level or form.
        for (var index = 0; index < _rowCount; index++)
            if (_rows[index].Store == store) _rows[index].Text = default;
        return true;
    }

    // The text a commit print wrote of a staged row, which its store gets when the commit counts.
    internal ref GesEntryText RowText(int row) => ref _rows[row].Text;

#if DEBUG
    // Hears of a kept text that is not what its entry prints now, for the test that proves such a text is found; without one the
    // print fails an assertion.
    internal Action<GesHandle>? StaleText { get; set; }
#endif

    // How many entries a store holds after the running block.
    internal int StagedCount(GesInternalStore store)
    {
        var count = store.Count;
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store == store) count += (row.Exists ? 1 : 0) - (SlotOf(row) >= 0 ? 1 : 0);
        }

        return count;
    }

    // Empties the shadows of native sources, which hold entries only while a block runs.
    private void ClearShadows()
    {
        foreach (var store in _shadowed) store.Clear();
        _shadowed.Clear();
    }

    // A scratch span for the fields of one record.
    internal Span<GesValue> Scratch(int length)
    {
        if (_scratch.Length < length) _scratch = new GesValue[Math.Max(length, _scratch.Length * 2)];
        return _scratch.AsSpan(0, length);
    }

    internal bool HasRow(GesInternalStore store, GesHandle key) => FindRow(store, key) >= 0;

    private int FindRow(GesInternalStore store, GesHandle key)
    {
        if (_rowCount > SearchedRows) return FindIndexed(store, key);
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store == store && row.Key.CompareTo(key) == 0) return index;
        }

        return -1;
    }

    private int FindIndexed(GesInternalStore store, GesHandle key)
    {
        if (_indexed < _rowCount) IndexRows();
        var mask = _index.Length - 1;
        for (var place = key.GetHashCode() & mask; _index[place] != 0; place = (place + 1) & mask)
        {
            var row = _rows[_index[place] - 1];
            if (row.Store == store && row.Key.CompareTo(key) == 0) return _index[place] - 1;
        }

        return -1;
    }

    // Adds the rows since the last search to the table, which stays at most half full.
    private void IndexRows()
    {
        if (_index.Length < _rowCount * 2L)
        {
            var length = Math.Max(_index.Length, 256);
            while (length < _rowCount * 2L) length *= 2;
            _index = new int[length];
            _indexed = 0;
        }

        var mask = _index.Length - 1;
        for (; _indexed < _rowCount; _indexed++)
        {
            var place = _rows[_indexed].Key.GetHashCode() & mask;
            while (_index[place] != 0) place = (place + 1) & mask;
            _index[place] = _indexed + 1;
        }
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
        row.Recreated = false;
        row.Block = _block;
        row.Layout = -1;
        row.Touch();
        if (row.Fields.Length < store.FieldCount) row.Fields = new GesValue[store.FieldCount];
        return row;
    }

    private void ClearRows()
    {
        for (var index = 0; index < _rowCount; index++) ClearRow(_rows[index]);
        _rowCount = 0;
        _proposalChecked = false;
        ClearIndex();
        if (_rows.Count <= KeptRows) return;
        _rows.RemoveRange(KeptRows, _rows.Count - KeptRows);
        _rows.Capacity = KeptRows;
    }

    private static void ClearRow(Row row)
    {
        Array.Clear(row.Fields, 0, row.Fields.Length);
        row.Touch();
        row.Store = null!;
        row.Key = null!;
    }

    private void ClearIndex()
    {
        if (_indexed == 0) return;
        if (_index.Length > KeptRows * 4) _index = [];
        else Array.Clear(_index, 0, _index.Length);
        _indexed = 0;
    }

    private sealed class Row
    {
        internal GesInternalStore Store = null!;
        internal GesHandle Key = null!;
        internal GesValue[] Fields = [];
        internal bool Existed;
        internal bool Exists;
        // Whether the block removed the entry and wrote it again, which counts as a write even with the same fields.
        internal bool Recreated;
        internal long NewBytes;

        // Whether the row changes its entry; null until asked and after a change of the row.
        internal bool? Writes;

        // The state Record of the fields and the state a script reads of it; Nothing until asked and after a change of the row.
        internal GesValue Record;
        internal GesValue State;

        // The text a commit print wrote of the fields, in the format, at the level and in the form its store keeps; none after a change of the row.
        internal GesEntryText Text;

        // Whether a large block made room for the entry, whose fields it still writes.
        internal bool Inserted;

        // The slot of the entry, or the complement of the one it would take, while the store keeps the layout it was found in.
        internal int Slot;
        internal int Layout = -1;

        // The block of a function call that touched the row last, 0 outside a call, and what that block found when an earlier one
        // of the call had accepted the row (GesStorageCalls.cs).
        internal int Block;
        internal Savepoint? Before;
        // The revision the entry has for the reads of the call after the block that wrote it.
        internal long Revision;

        // Called before anything the row leaves of its entry changes.
        internal void Touch()
        {
            Writes = null;
            if (Text.IsKept) Text = default;
            if (Record.Kind == GesBytecodeTypeKind.Nothing) return;
            Record = default;
            State = default;
        }
    }
}

// A handle type another host owns, with its route and the names of its state's declared fields in canonical order, which field operands count.
internal sealed class GesRoutedType(GesHandleType type, IGesChangeRoute route, string[] fieldNames)
{
    internal GesHandleType Type { get; } = type;

    internal IGesChangeRoute Route { get; } = route;

    internal string[] FieldNames { get; } = fieldNames;
}

// The store of the built-in `@Transaction`, the transaction log: a ring of the latest transactions, read only to scripts.
// A change request that waits for a participant's answer stays readable as pending beyond the ring until it is settled.
internal sealed class GesTransactionLog : IGesHandleResolver
{
    internal const int DefaultCapacity = 64;
    private static readonly string[] FieldNames = ["compensated", "conflicts", "detail", "failure", "issues", "orphanType", "reason", "status"];

    // The rings of the latest results, by id. They are created with the first transaction, because many hosts run none; until then
    // no id is in them.
    private GesTransactionReason[] _reasons = [];
    private string?[] _details = [];
    // The issues of a rejected change request (specs/HostRuntime.md#answer-issues), null without.
    private GesLoggedIssues?[] _issues = [];
    // The conflicts the owner parked for a request it rejected with `#conflict`.
    private int[] _conflicts = [];
    // The type of the entry that would have no root, of a `#missingRoot` rejection this host decided; null without. Such a
    // result frees its key, so only the ring holds it, and a change request's answer does not carry it.
    private string?[] _orphanTypes = [];
    // Whether the owner confirmed the compensation of a transaction (specs/HostRuntime.md#compensation).
    private bool[] _compensated = [];
    private readonly SortedSet<long> _pending = [];
    // Keyed transactions keep their result readable while their key lives, beyond the ring.
    private readonly GesIdempotencyKeys _keys;

    // Holds the transactions of a running function call, which its reads see.
    private readonly GesStorage _storage;

    internal GesTransactionLog(int capacity, GesIdempotencyKeys keys, GesStorage storage)
    {
        _storage = storage;
        _keys = keys;
        Capacity = capacity > 0 ? capacity : DefaultCapacity;
    }

    private void CreateRings()
    {
        _reasons = new GesTransactionReason[Capacity];
        _details = new string?[Capacity];
        _issues = new GesLoggedIssues?[Capacity];
        _orphanTypes = new string?[Capacity];
        _conflicts = new int[Capacity];
        _compensated = new bool[Capacity];
    }

    // The id of the latest transaction; ids start at 1.
    internal long LastId { get; private set; }

    internal int Capacity { get; }

    internal int PendingCount => _pending.Count;

    internal bool IsPending(long id) => _pending.Contains(id);

    internal long Add(GesTransactionReason reason, string? detail = null, int conflicts = 0, GesLoggedIssues? issues = null, string? orphanType = null)
    {
        if (_reasons.Length == 0) CreateRings();
        LastId++;
        var slot = (int)(LastId % _reasons.Length);
        _reasons[slot] = reason;
        _details[slot] = detail;
        _issues[slot] = issues;
        _conflicts[slot] = conflicts;
        _orphanTypes[slot] = orphanType;
        _compensated[slot] = false;
        return LastId;
    }

    // Logs a transaction that waits for its owner's later answer.
    internal long AddPending()
    {
        var id = Add(GesTransactionReason.None);
        _pending.Add(id);
        return id;
    }

    // Settles a pending transaction; one the ring no longer holds is forgotten.
    internal void Settle(long id, GesTransactionReason reason, string? detail, int conflicts = 0, GesLoggedIssues? issues = null)
    {
        if (!_pending.Remove(id) || !InRing(id)) return;
        var slot = (int)(id % _reasons.Length);
        _reasons[slot] = reason;
        _details[slot] = detail;
        _issues[slot] = issues;
        _conflicts[slot] = conflicts;
    }

    // Marks a settled transaction the ring still holds as compensated.
    internal void SetCompensated(long id)
    {
        if (InRing(id) && !_pending.Contains(id)) _compensated[(int)(id % _reasons.Length)] = true;
    }

    internal bool IsCompensated(long id) => InRing(id) && _compensated[(int)(id % _reasons.Length)];

    internal void Clear()
    {
        LastId = 0;
        _pending.Clear();
        _keys.Clear();
        Array.Clear(_details, 0, _details.Length);
        Array.Clear(_issues, 0, _issues.Length);
        Array.Clear(_orphanTypes, 0, _orphanTypes.Length);
    }

    // The outcome of a settled transaction the log or a live key still holds, or null, also while it is pending.
    internal GesTransactionReason? Outcome(long id) => Settled(id, out var reason, out _, out _, out _) ? reason : null;

    // The detail tag of a settled rejection the log or a live key still holds.
    internal string? Detail(long id) => Settled(id, out var reason, out var detail, out _, out _) && reason != GesTransactionReason.None ? detail : null;

    // The conflicts the owner parked for a settled rejection the log or a live key still holds; 0 otherwise.
    internal int Conflicts(long id) => Settled(id, out var reason, out _, out var conflicts, out _) && reason == GesTransactionReason.Conflict ? conflicts : 0;

    // The issues of a settled rejection the log or a live key still holds; empty otherwise.
    internal IReadOnlyList<GesChangeIssue> Issues(long id)
        => Settled(id, out var reason, out _, out _, out var issues) && reason != GesTransactionReason.None && issues is not null ? issues.Issues : GesChangeIssue.Empty;

    private bool Settled(long id, out GesTransactionReason reason, out string? detail, out int conflicts, out GesLoggedIssues? issues)
    {
        if (_pending.Contains(id))
        {
            reason = GesTransactionReason.None;
            detail = null;
            conflicts = 0;
            issues = null;
            return false;
        }

        if (InRing(id))
        {
            var slot = (int)(id % _reasons.Length);
            reason = _reasons[slot];
            detail = _details[slot];
            conflicts = _conflicts[slot];
            issues = _issues[slot];
            return true;
        }

        return _keys.Kept(id, out reason, out detail, out conflicts, out issues);
    }

    private bool InRing(long id) => id >= 1 && id <= LastId && LastId - id < Capacity;

    private bool Holds(long id) => InRing(id) || _pending.Contains(id) || _keys.Kept(id, out _, out _, out _, out _);

    public void Resolve(GesHandleResolveCall call)
    {
        var id = call.Handle.Id;
        GesStorage.HeldTransaction held = default;
        var isHeld = id.ValueKind == GesBytecodeTypeKind.Integer && _storage.FindCallTransaction(id.AsInteger(), out held);
        if (id.ValueKind != GesBytecodeTypeKind.Integer || !isHeld && !Holds(id.AsInteger()))
        {
            call.SetMissing();
            return;
        }

        var (reason, detail, conflicts, issues) = (held.Reason, held.Detail, 0, held.Issues);
        var pending = isHeld ? held.Pending : !Settled(id.AsInteger(), out reason, out detail, out conflicts, out issues);
        var values = new GesValue[8];
        values[0] = GesValue.GesBoolean(!pending && !isHeld && IsCompensated(id.AsInteger()));
        values[1] = GesValue.GesInteger(reason == GesTransactionReason.Conflict ? conflicts : 0);
        if (reason != GesTransactionReason.None && detail is not null) values[2] = GesValue.GesTag(detail);
        if (reason == GesTransactionReason.FailedValue && issues is not null) values[3] = issues.Failure;
        values[4] = reason != GesTransactionReason.None && issues is not null ? issues.Value() : GesValue.GesList([]);
        if ((isHeld ? held.OrphanType : InRing(id.AsInteger()) ? _orphanTypes[(int)(id.AsInteger() % _reasons.Length)] : null) is { } orphanType) values[5] = GesValue.GesText(orphanType);
        if (reason != GesTransactionReason.None) values[6] = GesValue.GesTag(ReasonTag(reason));
        values[7] = GesValue.GesTag(pending ? "pending" : reason == GesTransactionReason.None ? "applied" : "rejected");
        var record = new GesValue();
        record.SetRecord(GesHandleType.TransactionTypeName, new GesValueMap(FieldNames, values));
        call.SetState(record, GesValue.GesInteger(0));
    }

    public IReadOnlyList<GesHandle> Handles(GesHandle? root)
    {
        var first = Math.Max(1, LastId - Capacity + 1);
        var older = new SortedSet<long>();
        // Pending transactions and kept keyed results older than the ring come first, in id order.
        foreach (var id in _pending)
            if (id < first) older.Add(id);
        foreach (var id in _keys.KeptIds)
            if (id < first) older.Add(id);
        var handles = new List<GesHandle>((int)(LastId - first + 1) + older.Count);
        foreach (var id in older) handles.Add(GesHandle.Create(GesHandleType.TransactionTypeName, GesValue.GesInteger(id)));
        for (var id = first; id <= LastId; id++) handles.Add(GesHandle.Create(GesHandleType.TransactionTypeName, GesValue.GesInteger(id)));
        // A running function call reads its own transactions behind them.
        for (var id = LastId + 1; _storage.FindCallTransaction(id, out _); id++) handles.Add(GesHandle.Create(GesHandleType.TransactionTypeName, GesValue.GesInteger(id)));

        return handles;
    }

    public bool? Contains(GesHandle handle) => handle.Id.ValueKind == GesBytecodeTypeKind.Integer && (_storage.FindCallTransaction(handle.Id.AsInteger(), out _) || Holds(handle.Id.AsInteger()));

    // Whether an owner answers a change request with a reason; the others answer only a compensation.
    internal static bool AnswersChange(GesTransactionReason reason)
        => reason is >= GesTransactionReason.None and <= GesTransactionReason.MissingRoot or GesTransactionReason.Leased or GesTransactionReason.DocumentLimit or GesTransactionReason.FailedValue;

    internal static string ReasonTag(GesTransactionReason reason) => reason switch
    {
        GesTransactionReason.StorageLimit => "storageLimit",
        GesTransactionReason.IndexOutOfBounds => "indexOutOfBounds",
        GesTransactionReason.TypeMismatch => "typeMismatch",
        GesTransactionReason.FieldRule => "fieldRule",
        GesTransactionReason.ReadOnly => "readOnly",
        GesTransactionReason.SourceFailed => "sourceFailed",
        GesTransactionReason.SeveralSources => "severalSources",
        GesTransactionReason.NoRight => "noRight",
        GesTransactionReason.Refused => "refused",
        GesTransactionReason.Undecided => "undecided",
        GesTransactionReason.OwnerLimit => "ownerLimit",
        GesTransactionReason.Unreachable => "unreachable",
        GesTransactionReason.PendingLimit => "pendingLimit",
        GesTransactionReason.Conflict => "conflict",
        GesTransactionReason.OverwriteForbidden => "overwriteForbidden",
        GesTransactionReason.MissingRoot => "missingRoot",
        GesTransactionReason.Expired => "expired",
        GesTransactionReason.NotFound => "notFound",
        GesTransactionReason.NotCompensable => "notCompensable",
        GesTransactionReason.Leased => "leased",
        GesTransactionReason.DocumentLimit => "documentLimit",
        GesTransactionReason.FailedValue => "failedValue",
        _ => "notOwned",
    };
}

// The issues of a rejected change request (specs/HostRuntime.md#answer-issues) with the entry and the path of the operation each
// names, which `@Transaction.issues` reads. The log keeps them long, so not the operations, whose operands and bases hold states.
internal sealed class GesLoggedIssues
{
    private readonly (GesHandle? Entry, GesChangePath Path)[] _places;
    private readonly GesRejectedFailure? _failure;

    internal GesLoggedIssues(GesChangeIssue[] issues, IReadOnlyList<GesChangeOperation> operations, GesRejectedFailure? failure = null)
    {
        Issues = GesChangeIssue.View(issues);
        _places = Array.ConvertAll(issues, issue => (operations[issue.Operation].Entry, operations[issue.Operation].Target));
        _failure = failure;
    }

    // The one issue of a block that a failure rejected, whose place may lie deeper than a change path reaches.
    internal GesLoggedIssues(GesRejectedFailure failure)
    {
        Issues = GesChangeIssue.View([new GesChangeIssue(0, failure.Value.FailureTag)]);
        _places = [(failure.Entry, default)];
        _failure = failure;
    }

    // The failure of a rejection with #failedValue: the one that rejected the block, or what the owner's answer to a change
    // request tells of it, whose issue names its tag.
    internal GesValue Failure => _failure is { } failure ? failure.Value : Issues[0].Detail is { } tag ? GesValue.Failure(tag) : default;

    private static readonly string[] FieldNames = ["detail", "entry", "path"];

    internal IReadOnlyList<GesChangeIssue> Issues { get; }

    // The issues of a request that name one of its operations; null without any.
    internal static GesLoggedIssues? Of(IReadOnlyList<GesChangeIssue> issues, IReadOnlyList<GesChangeOperation> operations)
    {
        var count = 0;
        while (count < issues.Count && issues[count].Operation < operations.Count) count++;
        if (count == 0) return null;
        var kept = new GesChangeIssue[count];
        for (var index = 0; index < count; index++) kept[index] = issues[index];
        return new GesLoggedIssues(kept, operations);
    }

    // The `@Transaction` field: a List of `ChangeIssue` Records with the operation's entry, Nothing for a `removeAll` of the
    // whole store, its path or the empty Text for the whole entry, and the detail tag or Nothing.
    internal GesValue Value()
    {
        var items = new GesValue[Issues.Count];
        for (var index = 0; index < items.Length; index++)
        {
            var issue = Issues[index];
            var (place, path) = _places[index];
            var values = new GesValue[3];
            if (issue.Detail is { } detail) values[0] = GesValue.GesTag(detail);
            if (place is { } entry) values[1] = GesValue.GesHandle(entry);
            values[2] = GesValue.GesText(_failure is { } failure && index == Issues.Count - 1 ? failure.Path : path.Text ?? string.Empty);
            var record = new GesValue();
            record.SetRecord("ChangeIssue", new GesValueMap(FieldNames, values));
            items[index] = record;
        }

        return GesValue.GesList(items);
    }
}

// A failure a verb would have written (specs/Language.md#failures-in-a-transaction), with the entry, null where it is not known, and
// the path of its place in the entry's state as far as it is known.
internal sealed class GesRejectedFailure
{
    internal GesRejectedFailure(in GesValue value, GesHandle? entry, string path)
    {
        Value = value;
        Entry = entry;
        Path = path;
    }

    internal GesValue Value { get; }

    internal GesHandle? Entry { get; }

    internal string Path { get; }

    // The first failure in canonical order of a value that its place does not take: List elements in their order, Map entries and
    // Record fields in the order of their keys, the arguments of a Message in theirs. `types` are the alternatives of the place, null
    // for one that takes none. Null when each has its place.
    internal static GesRejectedFailure? Of(in GesValue value, GesHandle? entry, string path, GesResolvedType[]? types)
    {
        var place = new StringBuilder(path);
        return First(in value, types, place, out var found) ? new GesRejectedFailure(in found, entry, place.ToString()) : null;
    }

    private static bool First(in GesValue value, GesResolvedType[]? types, StringBuilder place, out GesValue found)
    {
        found = value;
        if (!value.HoldsFailure) return false;
        var length = place.Length;
        switch (value.Kind)
        {
            case GesBytecodeTypeKind.Nothing:
            {
                var details = value.FailureDetails;
                if (types is null || GesSchemaRules.FailureType(types) is not { } reasons || GesSchemaRules.Failure(reasons, value.FailureTag!, !details.IsNothing) is not null) return true;
                if (!details.HoldsFailure) return false;
                AppendKey(place, "details");
                if (First(in details, reasons.Details, place, out found)) return true;
                break;
            }
            case GesBytecodeTypeKind.List:
            {
                var items = value.AsList();
                var element = types is null ? null : Array.Find(types, type => type.Kind == GesSchemaTypeKind.List)?.Element;
                for (var index = 0; index < items.Length; index++)
                {
                    if (!items[index].HoldsFailure) continue;
                    AppendIndex(place, index);
                    if (First(items[index], element, place, out found)) return true;
                    place.Length = length;
                }

                break;
            }
            case GesBytecodeTypeKind.Message:
            {
                var arguments = value.Message!.Arguments;
                for (var index = 0; index < arguments.Count; index++)
                {
                    if (!arguments.ValueAt(index).HoldsFailure) continue;
                    if (arguments.NameAt(index) == "_") AppendIndex(place, index);
                    else AppendKey(place, arguments.NameAt(index));
                    return First(arguments.ValueAt(index), null, place, out found);
                }

                break;
            }
            default:
            {
                // A Map takes the first alternative that takes all its failures; else the last one's failure counts.
                var map = value.AsMap()!;
                var isTried = false;
                foreach (var type in types ?? [])
                {
                    var isRecord = type.Kind == GesSchemaTypeKind.Reference && (value.CustomTypeName is not { } name || name == type.ReferenceName);
                    if (!isRecord && !(type.Kind == GesSchemaTypeKind.Map && type.Element is not null && value.Kind == GesBytecodeTypeKind.Map)) continue;
                    isTried = true;
                    place.Length = length;
                    if (!FirstEntry(map, isRecord ? type.Reference : null, type.Element, place, out found)) return false;
                }

                if (isTried || FirstEntry(map, null, null, place, out found)) return true;
                break;
            }
        }

        place.Length = length;
        return false;
    }

    // The first entry of a Map, of the fields of a schema or of elements of one type, that holds such a failure.
    private static bool FirstEntry(GesValueMap map, GesResolvedDeclaration? schema, GesResolvedType[]? element, StringBuilder place, out GesValue found)
    {
        var length = place.Length;
        for (var index = 0; index < map.Length; index++)
        {
            if (!map.ValueAt(index).HoldsFailure) continue;
            var key = map.KeyAt(index);
            AppendKey(place, key);
            if (First(map.ValueAt(index), schema is null ? element : Array.Find(schema.Fields, field => field.Name == key)?.Alternatives, place, out found)) return true;
            place.Length = length;
        }

        found = default;
        return false;
    }

    private static void AppendIndex(StringBuilder place, int index) => place.Append('[').Append((index + 1).ToString(CultureInfo.InvariantCulture)).Append(']');

    // A key that is no field name stands quoted in brackets, as a script reads it.
    private static void AppendKey(StringBuilder place, string key)
    {
        if (GesText.IsFieldName(key))
        {
            if (place.Length > 0) place.Append('.');
            place.Append(key);
            return;
        }

        place.Append('[');
        GesTextLiteralReader.AppendQuoted(place, key);
        place.Append(']');
    }
}
