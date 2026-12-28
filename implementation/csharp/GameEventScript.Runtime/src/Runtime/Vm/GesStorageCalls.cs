// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

// The transaction of a function call (specs/HostRuntime.md#transaction-of-a-call): the rows of its accepted blocks stay staged
// until the call returns and are the state its later reads and blocks see. A block keeps what it finds of a row an earlier
// block left, so a rejected one takes back only its own changes. The stores, the log and the keys change at the commit alone.
internal sealed partial class GesStorage
{
    // Whether a function call runs, and the number and the first row of its running or last block; rows before it come from
    // earlier blocks. The number is 0 outside a call.
    private bool _inCall;
    private int _block;
    private int _blockRows;
    // The rows of earlier blocks that this one touched, with what it found of them in Row.Before.
    private readonly List<Row> _kept = [];
    // The logical bytes the accepted blocks add.
    private long _callBytes;
    // The transaction id the accepted blocks share, 0 before the first.
    private long _callId;
    private long _callDelta;
    // The transactions of the call in the order of their ids, which follow Log.LastId, and the keys whose result the host keeps.
    private readonly List<HeldTransaction> _callTransactions = [];
    private readonly List<(GesIdempotencyKey Key, long Id)> _callKeys = [];
    private readonly List<GesInternalStore> _callStores = [];
    private int _callPending;

    internal readonly struct HeldTransaction(GesTransactionReason reason, string? detail, GesLoggedIssues? issues, string? orphanType, bool pending)
    {
        internal GesTransactionReason Reason { get; } = reason;
        internal string? Detail { get; } = detail;
        internal GesLoggedIssues? Issues { get; } = issues;
        internal string? OrphanType { get; } = orphanType;
        internal bool Pending { get; } = pending;
    }

    // What a block found of a row that an earlier block of the call left.
    private sealed class Savepoint
    {
        internal GesValue[] Fields = [];
        internal bool Exists;
        internal bool Recreated;
        internal long Bytes;
        internal long Revision;
        internal GesValue Record;
        internal GesValue State;
    }

    internal bool InCall => _inCall;

    internal bool HasCallTransactions => _callTransactions.Count > 0;

    internal void BeginCall()
    {
        Debug.Assert(!InBlock && !_inCall);
        if (_rowCount > 0) ClearRows();
        if (_shadowed.Count > 0) ClearShadows();
        _inCall = true;
        _block = 1;
        _blockRows = 0;
    }

    private void BeginCallBlock()
    {
        _block++;
        _blockRows = _rowCount;
        _kept.Clear();
    }

    // Called before the running block changes a row.
    private void Keep(Row row)
    {
        if (row.Block == _block) return;
        var before = row.Before ??= new Savepoint();
        if (before.Fields.Length < row.Fields.Length) before.Fields = new GesValue[row.Fields.Length];
        row.Fields.AsSpan().CopyTo(before.Fields);
        before.Exists = row.Exists;
        before.Recreated = row.Recreated;
        before.Bytes = row.NewBytes;
        before.Revision = row.Revision;
        before.Record = row.Record;
        before.State = row.State;
        row.Recreated = false;
        row.Block = _block;
        _kept.Add(row);
    }

    private int BlockCount => _kept.Count + _rowCount - _blockRows;

    // The rows the block touched: those of earlier blocks, then its own.
    private Row BlockRow(int index) => index < _kept.Count ? _kept[index] : _rows[_blockRows + index - _kept.Count];

    // Whether the entry of a row the block touched existed before the block; a row is kept when its index says so.
    private static bool ExistedBefore(Row row, bool isKept) => isKept ? row.Before!.Exists : row.Existed;

    // Checks a block of the call and takes its changes into the call or back; returns the id its transaction has if the call
    // completes. Nothing outside the call changes.
    private long EndCallBlock(GesVirtualMachine vm)
    {
        if (_operations.Count > 0) return EndRoutedCallBlock();
        if (_reason == GesTransactionReason.None) CheckOneSource();
        if (_reason == GesTransactionReason.None) NormalizeCallBlock();
        if (_rooted && _reason == GesTransactionReason.None && CheckCallRoots()) CascadeCall();
        long delta = 0;
        if (_reason == GesTransactionReason.None)
        {
            delta = MeasureCallBlock();
            if (Limit > 0 && delta > 0 && Bytes + _callBytes + delta > Limit) _reason = GesTransactionReason.StorageLimit;
        }

        if (_reason != GesTransactionReason.None) return RejectCallBlock();
        _callBytes += delta;
        AcceptCallBlock(vm);
        if (_callId == 0) _callId = HoldTransaction(default);
        HoldKey(_callId, GesTransactionReason.None, false);
        ClearIssues();
        return _callId;
    }

    // A block for a type another host owns: its request waits with the sends of the call.
    private long EndRoutedCallBlock()
    {
        if (_reason == GesTransactionReason.None)
            for (var index = 0; index < BlockCount; index++)
                if (WritesBlock(BlockRow(index), index < _kept.Count))
                {
                    _reason = GesTransactionReason.SeveralSources;
                    break;
                }

        if (_reason == GesTransactionReason.None && PendingLimit > 0 && Log.PendingCount + _callPending >= PendingLimit) _reason = GesTransactionReason.PendingLimit;
        if (_reason != GesTransactionReason.None)
        {
            ClearOperations();
            return RejectCallBlock();
        }

        RollBackBlock();
        _callPending++;
        var id = HoldTransaction(new HeldTransaction(GesTransactionReason.None, null, null, null, true));
        var key = _key is { } sent ? sent.Value : GesValue.GesNothing();
        HoldKey(id, GesTransactionReason.None, true);
        PendingSend = (id, _route!, key);
        return id;
    }

    private long RejectCallBlock()
    {
        RollBackBlock();
        var id = HoldTransaction(new HeldTransaction(_reason, _detail, Issues, _reason == GesTransactionReason.MissingRoot ? FailedEntry!.TypeName : null, false));
        HoldKey(id, _reason, false);
        ClearIssues();
        return id;
    }

    private long HoldTransaction(in HeldTransaction transaction)
    {
        _callTransactions.Add(transaction);
        return Log.LastId + _callTransactions.Count;
    }

    private void HoldKey(long id, GesTransactionReason reason, bool pending)
    {
        if (_key is not { } key) return;
        _key = null;
        if (pending || !GesIdempotencyKeys.Transient(reason)) _callKeys.Add((key, id));
    }

    private long FindCallKey(GesIdempotencyKey key)
    {
        if (Keys.Find(key) is var known and not 0) return known;
        foreach (var (held, id) in _callKeys)
            if (held == key) return id;
        return 0;
    }

    private void NormalizeCallBlock()
    {
        for (var index = 0; index < BlockCount; index++)
        {
            var row = BlockRow(index);
            if (!row.Exists || !row.Store.External) continue;
            row.Touch();
            if (row.Store.Normalize(row.Fields.AsSpan(0, row.Store.FieldCount), SlotOf(row))) continue;
            _reason = GesTransactionReason.FieldRule;
            FailedEntry = row.Key;
            FailedPlace = GesSchemaValueCheck.FailingPlace(RecordOf(row).AsMap()!, row.Store.Type.Resolved.State!);
            return;
        }
    }

    // Whether the block changes the entry of a row it touched.
    private static bool WritesBlock(Row row, bool isKept)
    {
        if (!isKept) return Writes(row);
        var before = row.Before!;
        if (row.Exists != before.Exists) return true;
        if (!row.Exists) return false;
        for (var field = 0; field < row.Store.FieldCount; field++)
            if (!row.Fields[field].IsIdentical(in before.Fields[field]) && !row.Fields[field].EqualsWithReasons(in before.Fields[field])) return true;
        return false;
    }

    // CheckRoots and CheckRestricted for a block that begins with what the blocks before it left.
    private bool CheckCallRoots()
    {
        for (var index = 0; index < BlockCount; index++)
        {
            var row = BlockRow(index);
            var isKept = index < _kept.Count;
            if (row.Store.RootStore is { } root && row.Exists && (row.Recreated || WritesBlock(row, isKept)) && !RootExists(root, row.Key.Id) &&
                (!ExistedBefore(row, isKept) || RootExistedBefore(root, row.Key.Id))) Orphan(row.Key);
            if (!_restricted || row.Store.Dependents is not { } dependents || row.Exists || !ExistedBefore(row, isKept)) continue;
            foreach (var store in dependents)
            {
                if (store.Type.OnRemove != GesRemovePolicy.Restrict) continue;
                for (var slot = store.FindId(row.Key.Id); store.HasId(slot, row.Key.Id); slot++)
                    if (FindRow(store, store.Key(slot)) < 0) Orphan(store.Key(slot));
                for (var known = 0; known < _rowCount; known++)
                    if (_rows[known] is { Exists: true } entry && entry.Store == store && GesHandle.KeyEquals(entry.Key.Id, row.Key.Id)) Orphan(entry.Key);
            }
        }

        return _reason == GesTransactionReason.None;
    }

    private bool RootExistedBefore(GesInternalStore root, in GesValue id)
    {
        for (var index = 0; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (row.Store != root || !GesHandle.KeyEquals(row.Key.Id, id)) continue;
            return row.Block == _block ? ExistedBefore(row, index < _blockRows) : row.Exists;
        }

        return root.HasId(root.FindId(id), id);
    }

    // Cascade for such a block, which also removes entries that earlier blocks created.
    private void CascadeCall()
    {
        var kept = _kept.Count;
        var made = _rowCount;
        for (var index = 0; index < kept; index++) CascadeCall(_kept[index], true);
        for (var index = _blockRows; index < made; index++) CascadeCall(_rows[index], false);
    }

    private void CascadeCall(Row root, bool isKept)
    {
        if (root.Store.Dependents is not { } dependents || root.Exists || !ExistedBefore(root, isKept)) return;
        foreach (var store in dependents)
        {
            for (var known = 0; known < _rowCount; known++)
            {
                var row = _rows[known];
                if (row.Store != store || !row.Exists || !GesHandle.KeyEquals(row.Key.Id, root.Key.Id)) continue;
                Keep(row);
                row.Touch();
                row.Exists = false;
            }

            for (var slot = store.FindId(root.Key.Id); store.HasId(slot, root.Key.Id); slot++)
            {
                if (FindRow(store, store.Key(slot)) >= 0) continue;
                var row = NewRow(store, store.Key(slot));
                row.Existed = true;
                row.Exists = false;
            }
        }
    }

    // The logical bytes of the rows the block touched, and how many more it leaves than it found.
    private long MeasureCallBlock()
    {
        long delta = 0;
        for (var index = 0; index < BlockCount; index++)
        {
            var row = BlockRow(index);
            var store = row.Store;
            // A native source's entries are its own; only the host's storage counts against the limit.
            if (store.Source is not null)
            {
                row.NewBytes = 0;
                continue;
            }

            var before = index < _kept.Count ? row.Before : null;
            var slot = before is null && row.Existed ? SlotOf(row) : -1;
            var existed = before?.Exists ?? slot >= 0;
            var bytes = before?.Bytes ?? (slot >= 0 ? store.EntryBytes(slot) : 0);
            if (!row.Exists) row.NewBytes = 0;
            else if (!existed) row.NewBytes = GesInternalStore.EntryBytesOf(row.Key, row.Fields.AsSpan(0, store.FieldCount));
            else
            {
                row.NewBytes = bytes;
                for (var field = 0; field < store.FieldCount; field++) row.NewBytes += GesInternalStore.MoreBytes(in row.Fields[field], in before is null ? ref store.Field(slot, field) : ref before.Fields[field]);
            }

            delta += row.NewBytes - bytes;
        }

        return delta;
    }

    // Leaves the rows of the block to the call, without those that leave their entry as it was, gives each changed entry the
    // revision the commit will give it, and has the machine read it from here.
    private void AcceptCallBlock(GesVirtualMachine vm)
    {
        foreach (var row in _kept)
        {
            row.Recreated |= row.Before!.Recreated;
            Stage(row, row.Before.Revision, row.Exists != row.Before.Exists, vm);
            ClearSavepoint(row);
        }

        _kept.Clear();
        var place = _blockRows;
        for (var index = _blockRows; index < _rowCount; index++)
        {
            var row = _rows[index];
            if (!Writes(row)) continue;
            var slot = SlotOf(row);
            row.Revision = 0;
            Stage(row, slot >= 0 && row.Store.Source is null ? row.Store.Revision(slot) : -1, row.Exists != slot >= 0, vm);
            if (index != place) (_rows[place], _rows[index]) = (row, _rows[place]);
            place++;
        }

        if (place < _rowCount) DropRows(place);
    }

    private void Stage(Row row, long revision, bool isStructural, GesVirtualMachine vm)
    {
        var store = row.Store;
        if (row.Revision == 0 && store.Source is null)
        {
            if (store.StagedRevision == 0)
            {
                store.StagedRevision = store.LastRevision;
                _callStores.Add(store);
            }

            row.Revision = ++store.StagedRevision;
        }

        vm.Stage(store, row.Key, revision, isStructural);
    }

    private void RollBackBlock()
    {
        foreach (var row in _kept)
        {
            var before = row.Before!;
            row.Touch();
            before.Fields.AsSpan(0, row.Fields.Length).CopyTo(row.Fields);
            row.Exists = before.Exists;
            row.Recreated = before.Recreated;
            row.NewBytes = before.Bytes;
            row.Record = before.Record;
            row.State = before.State;
            row.Block = 0;
            ClearSavepoint(row);
        }

        _kept.Clear();
        if (_rowCount > _blockRows) DropRows(_blockRows);
    }

    private static void ClearSavepoint(Row row)
    {
        var before = row.Before!;
        Array.Clear(before.Fields, 0, before.Fields.Length);
        before.Record = default;
        before.State = default;
    }

    // Takes back the rows from a place on.
    private void DropRows(int from)
    {
        for (var index = from; index < _rowCount; index++) ClearRow(_rows[index]);
        _rowCount = from;
        ClearIndex();
    }

    // The state of an entry as the accepted blocks of the call left it, for a read of the call; false when they did not change
    // it, so its source answers. A running block does not see its own changes.
    internal bool ReadStaged(GesInternalStore store, GesHandle key, out bool exists, out GesValue state, out long revision)
    {
        exists = false;
        state = default;
        revision = 0;
        if (FindStaged(store, key) is not { } row) return false;
        var before = InBlock && row.Block == _block ? row.Before : null;
        exists = before?.Exists ?? row.Exists;
        if (!exists) return true;
        revision = row.Revision;
        ref var record = ref before is null ? ref row.Record : ref before.Record;
        ref var read = ref before is null ? ref row.State : ref before.State;
        if (record.Kind == GesBytecodeTypeKind.Nothing) record = store.StateRecord((before?.Fields ?? row.Fields).AsSpan(0, store.FieldCount));
        if (read.Kind == GesBytecodeTypeKind.Nothing) read = store.OwnStorage ? store.State(in record, SlotOf(row)) : record;
        state = read;
        return true;
    }

    // Whether a store of the host's own holds an entry, for a function call as its blocks left it.
    internal bool HoldsEntry(GesInternalStore store, GesHandle key) => (_inCall ? StagedExists(store, key) : null) ?? store.Find(key) >= 0;

    internal bool? StagedExists(GesInternalStore store, GesHandle key)
        => FindStaged(store, key) is not { } row ? null : InBlock && row.Block == _block ? row.Before!.Exists : row.Exists;

    private Row? FindStaged(GesInternalStore store, GesHandle key)
    {
        var index = FindRow(store, key);
        return index < 0 || InBlock && index >= _blockRows ? null : _rows[index];
    }

    // The keys a store or the parts of a root hold for a read of the call, from those its source lists.
    internal IReadOnlyList<GesHandle> StagedHandles(GesInternalStore store, GesHandle? root, IReadOnlyList<GesHandle> listed)
    {
        var changed = new HashSet<GesHandle>();
        var added = new List<GesHandle>();
        for (var index = 0; index < (InBlock ? _blockRows : _rowCount); index++)
        {
            var row = _rows[index];
            if (row.Store != store || root is not null && !GesHandle.KeyEquals(row.Key.Id, root.Id)) continue;
            changed.Add(row.Key);
            if (InBlock && row.Block == _block ? row.Before!.Exists : row.Exists) added.Add(row.Key);
        }

        if (changed.Count == 0) return listed;
        foreach (var handle in listed)
            if (handle is null || !changed.Contains(handle)) added.Add(handle!);
        added.Sort(static (left, right) => left is null ? right is null ? 0 : -1 : left.CompareTo(right));
        return added;
    }

    // The logical bytes of a store as a script reads them.
    internal long BytesOf(string typeName)
    {
        if (Store(typeName) is not { } store) return 0;
        var bytes = store.Bytes;
        if (!_inCall || store.Source is not null) return bytes;
        for (var index = 0; index < (InBlock ? _blockRows : _rowCount); index++)
        {
            var row = _rows[index];
            if (row.Store != store) continue;
            var slot = SlotOf(row);
            bytes += (InBlock && row.Block == _block ? row.Before!.Bytes : row.NewBytes) - (slot >= 0 ? store.EntryBytes(slot) : 0);
        }

        return bytes;
    }

    // The transactions of the call and the id before the first; the log reads those a script asks for.
    internal IReadOnlyList<HeldTransaction> CallTransactions => _callTransactions;

    // Whether the call has a transaction with the id, whose result it reads.
    internal bool FindCallTransaction(long id, out HeldTransaction transaction)
    {
        var index = id - Log.LastId - 1;
        if (!_inCall || index < 0 || index >= _callTransactions.Count)
        {
            transaction = default;
            return false;
        }

        transaction = _callTransactions[(int)index];
        return true;
    }

    // Commits what the call left staged, once (specs/HostRuntime.md#transaction-of-a-call). When its source or the commit writer
    // refuses, nothing has changed and the reason comes back; the caller then ends the call. The machine of the handlers forgets
    // the states it read of the changed entries.
    internal GesTransactionReason CommitCall(GesVirtualMachine? vm)
    {
        _reason = GesTransactionReason.None;
        if (_rowCount > 0)
        {
            if (_writable.Count > 0) CommitSources();
            if (_writer is not null && _reason == GesTransactionReason.None) WriteCommit();
            if (_reason != GesTransactionReason.None) return _reason;
        }

        var first = Log.LastId + 1;
        foreach (var held in _callTransactions)
        {
            if (held.Pending) Log.AddPending();
            else Log.Add(held.Reason, held.Detail, 0, held.Issues, held.OrphanType);
        }

        foreach (var (key, id) in _callKeys)
        {
            var held = _callTransactions[(int)(id - first)];
            Keys.Record(key, id, held.Reason, held.Detail, 0, held.Pending, held.Issues);
        }

        if (_rowCount > SearchedRows) ApplyMany(vm);
        else
            for (var index = 0; index < _rowCount; index++) Apply(_rows[index], vm);
        Bytes += _callBytes;
        _callDelta = _callBytes;
        _inCall = false;
        ClearRows();
        ClearShadows();
        return GesTransactionReason.None;
    }

    // Tells the observer the transactions of the call in the order of their ids: of a completed call with those ids and the
    // commit, of an undone one the rejected ones with the id 0.
    internal void ReportCall(IGesRuntimeObserver observer, bool isCompleted)
    {
        var id = Log.LastId - _callTransactions.Count;
        foreach (var held in _callTransactions)
        {
            id++;
            if (held.Reason != GesTransactionReason.None) observer.TransactionRejected(isCompleted ? id : 0, held.Reason);
            else if (isCompleted && !held.Pending) observer.TransactionCommitted(id, _callDelta);
        }
    }

    // Ends the call; what it did not commit is gone.
    internal void EndCall()
    {
        InBlock = false;
        _inCall = false;
        _block = 0;
        if (_kept.Count > 0) RollBackBlock();
        _blockRows = 0;
        if (_rowCount > 0) ClearRows();
        if (_shadowed.Count > 0) ClearShadows();
        if (_operations.Count > 0) ClearRoutedSend();
        if (_callStores.Count > 0)
        {
            foreach (var store in _callStores) store.StagedRevision = 0;
            _callStores.Clear();
        }

        _callTransactions.Clear();
        _callKeys.Clear();
        _callPending = 0;
        _callBytes = 0;
        _callDelta = 0;
        _callId = 0;
        _key = null;
        ClearIssues();
    }
}

// What a type's source answers to the reads of a function call after a block of it changed an entry of the type: the staged
// entries as the call left them, everything else as the source has it.
internal sealed class GesStagedSource(GesStorage storage, GesInternalStore store, IGesHandleResolver source) : IGesHandleResolver
{
    public GesHandleAuthority Authority => source.Authority;

    public bool HasViews => source.HasViews;

    public GesValue ResolveRef(GesHandle handle) => source.ResolveRef(handle);

    public void Resolve(GesHandleResolveCall call)
    {
        // Only the source knows a version it gave before the call.
        if (store.Source is not null && call.Handle.HasVersion || !storage.ReadStaged(store, call.Handle, out var exists, out var state, out var revision))
        {
            source.Resolve(call);
            return;
        }

        var isRevised = store.Type.IsInternal || store.Type.Version == GesHandleVersionKind.Revision;
        if (!exists) call.SetMissing();
        else if (store.OwnStorage) call.SetCommitted(state, isRevised ? GesValue.GesInteger(revision) : default);
        else if (store.Source is null) call.SetState(state, GesValue.GesInteger(revision));
        // A native source gives the version at the commit.
        else call.SetUnversioned(state);
    }

    public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => Staged(root, source.Handles(root));

    public IReadOnlyList<GesHandle>? Handles(GesHandle? root, string projection) => Staged(root, source.Handles(root, projection));

    private IReadOnlyList<GesHandle>? Staged(GesHandle? root, IReadOnlyList<GesHandle>? listed)
    {
        if (listed is null && !source.HasViews && source.Enumerate(root) is { } entries)
        {
            var handles = new List<GesHandle>();
            foreach (var (handle, _) in entries) handles.Add(handle);
            listed = handles;
        }

        return listed is null ? null : storage.StagedHandles(store, root, listed);
    }

    public bool? Contains(GesHandle handle) => storage.StagedExists(store, handle) ?? source.Contains(handle);
}
