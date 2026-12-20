// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Network;

// What the lease views of one entry on a connection share. Mine is the fact the taken events prove; State, Entry, Lost and
// Refusal are what the views show, which follows once no event waits and no request to take or return the lease is open.
internal sealed class GesNetworkLeaseRecord(GesHandle lease, int store)
{
    internal GesHandle Lease { get; } = lease;

    // The key of the lease in its store.
    internal string Key { get; } = GesStore.EntryId(lease);

    internal int Store { get; } = store;

    internal List<GesLeaseView> Views { get; } = [];

    internal bool Mine { get; set; }

    internal GesLeaseLostReason? LostFact { get; set; }

    internal GesTransactionReason RefusalFact { get; set; }

    internal string? DetailFact { get; set; }

    // The unanswered requests to take and to return the lease.
    internal int Taking { get; set; }

    internal int Returning { get; set; }

    // When the last action was sent, and the shortest time to the next.
    internal long ActedAt { get; set; }

    internal long Interval { get; set; }

    internal GesLeaseViewState State { get; set; }

    internal GesStoreEntry? Entry { get; set; }

    internal GesLeaseLostReason? Lost { get; set; }

    internal GesTransactionReason Refusal { get; set; }

    internal string? RefusalDetail { get; set; }

    // Counts the changes of what the views show.
    internal int Changes { get; set; }

    // Whether a view has not reported the last change.
    internal bool HasNews
    {
        get
        {
            foreach (var view in Views)
                if (view.Seen != Changes) return true;
            return false;
        }
    }
}

// The lease views of a connection (specs/Network.md#lease-views): the connection passes each store event it yields, and Settle
// once none waits, so that the views never show a state between the events of one poll.
internal sealed class GesNetworkLeaseViews(GesNetworkConnection connection)
{
    // The transaction ids of the views' requests start here, beyond those of a host or an application.
    internal const long FirstTransaction = 1L << 62;

    // The most often a view tells the owner that its holder is active.
    private const long ActedInterval = 30_000_000;

    private enum Request
    {
        Take,
        Act,
        Return,
    }

    private readonly List<GesNetworkLeaseRecord> _records = [];
    private readonly Dictionary<long, (GesNetworkLeaseRecord Record, Request Kind)> _open = new();
    private long _transaction = FirstTransaction;
    private bool _settling;

    internal GesNetworkLeaseRecord Add(GesHandleType type, GesHandle lease, GesLeaseView view)
    {
        var store = connection.LeaseViewStore(type);
        var record = _records.Find(candidate => candidate.Lease.Equals(lease));
        if (record is null)
        {
            record = new GesNetworkLeaseRecord(lease, store);
            _records.Add(record);
            Show(record);
        }

        record.Views.Add(view);
        return record;
    }

    internal bool Take(GesNetworkLeaseRecord record, long? idle, bool overwrite)
    {
        var operand = idle is { } time ? GesLeases.IdleOperand(time) : default;
        if (!connection.IsSubscribed(record, false) || !Send(record, Request.Take, operand, overwrite)) return false;
        var interval = idle is { } asked ? Math.Min(ActedInterval, Math.Max(1, asked / 3)) : ActedInterval;
        // A request of the holder only keeps its lease, with the idle time that has.
        record.Interval = record.Mine || record.Taking > 0 ? Math.Min(record.Interval, interval) : interval;
        record.ActedAt = connection.Now;
        record.Taking++;
        return true;
    }

    internal bool Act(GesNetworkLeaseRecord record)
    {
        if (record.State != GesLeaseViewState.Mine || !record.Mine || record.Returning > 0 || connection.State != GesNetworkState.Connected
            || connection.Now - record.ActedAt < record.Interval || !Send(record, Request.Act, GesValue.GesTag("acted"), false)) return false;
        record.ActedAt = connection.Now;
        return true;
    }

    internal bool Return(GesNetworkLeaseRecord record)
    {
        if (record.Taking == 0 && (!record.Mine || record.Returning > 0) || !Send(record, Request.Return, default, false)) return false;
        record.Returning++;
        return true;
    }

    private bool Send(GesNetworkLeaseRecord record, Request kind, GesValue operand, bool overwrite)
    {
        var operation = new GesChangeOperation(kind == Request.Return ? GesChangeVerb.Remove : GesChangeVerb.Set, record.Lease.TypeName, record.Lease, null, 0, operand);
        if (!connection.SendLeaseRequest(_transaction, operation, overwrite)) return false;
        _open.Add(_transaction++, (record, kind));
        return true;
    }

    internal void StoreUpdated(int store, GesNetworkStoreUpdate update)
    {
        foreach (var record in _records)
        {
            if (record.Store != store) continue;
            foreach (var removal in update.Removed)
            {
                if (!record.Mine || !removal.Handle.Equals(record.Lease)) continue;
                record.Mine = false;
                // A lease that ends while its return is under way is not lost.
                if (record.Returning == 0) record.LostFact = removal.Reason == GesStoreRemovalReason.Reset ? GesLeaseLostReason.Session : GesLeaseLostReason.Ended;
            }

            if (Names(update.Added, record) && record.LostFact == GesLeaseLostReason.Ended) record.LostFact = GesLeaseLostReason.TakenOver;
            // Without a subscription the cache may drop the entry, after which nothing tells whether a lease is the same one.
            foreach (var removal in update.Evicted)
                if (removal.Handle.Equals(record.Lease)) record.Mine = false;
            // A lease never changes, so another one took its place while nobody told this client.
            if (record.Mine && Names(update.Changed, record))
            {
                record.Mine = false;
                record.LostFact = GesLeaseLostReason.TakenOver;
            }
        }
    }

    private static bool Names(GesHandle[] handles, GesNetworkLeaseRecord record)
    {
        foreach (var handle in handles)
            if (handle.Equals(record.Lease)) return true;
        return false;
    }

    internal void ChangeAnswered(long transaction, GesTransactionReason reason, string detail)
    {
        if (!_open.Remove(transaction, out var request)) return;
        var record = request.Record;
        if (request.Kind == Request.Return)
        {
            record.Returning--;
            record.Mine = false;
            return;
        }

        if (record.Mine && (reason is GesTransactionReason.Leased or GesTransactionReason.IndexOutOfBounds))
        {
            record.Mine = false;
            record.LostFact = GesLeaseLostReason.Refused;
        }

        if (request.Kind == Request.Act) return;
        record.Taking--;
        record.RefusalFact = reason;
        record.DetailFact = detail.Length == 0 ? null : detail;
        if (reason != GesTransactionReason.None) return;
        record.Mine = true;
        record.LostFact = null;
    }

    // No event waits: the cache is at the state of the last taken event, so the views show it.
    internal void Settle()
    {
        if (_settling) return;
        _settling = true;
        try
        {
            if (connection.State == GesNetworkState.Closed) Close();
            _records.RemoveAll(static record => record.Views.Count == 0 && !record.Mine && record.Taking + record.Returning == 0);
            for (var position = 0; position < _records.Count; position++)
            {
                var record = _records[position];
                Show(record);
                if (!record.HasNews) continue;
                foreach (var view in record.Views.ToArray())
                {
                    if (view.Seen == record.Changes || !record.Views.Contains(view)) continue;
                    view.Seen = record.Changes;
                    view.Report();
                }
            }
        }
        finally
        {
            _settling = false;
        }
    }

    // A closed connection answers nothing and holds no lease.
    private void Close()
    {
        _open.Clear();
        foreach (var record in _records)
        {
            if (record.Taking > 0) (record.RefusalFact, record.DetailFact) = (GesTransactionReason.Unreachable, null);
            if (record.Mine && record.Returning == 0) record.LostFact = GesLeaseLostReason.Session;
            record.Mine = false;
            record.Taking = record.Returning = 0;
        }
    }

    private void Show(GesNetworkLeaseRecord record)
    {
        var known = connection.State == GesNetworkState.Connected && connection.IsSubscribed(record, true);
        if (known && record.Taking + record.Returning > 0) return;
        var entry = known ? connection.LeaseViewEntry(record.Store, record.Key) : null;
        var state = !known ? GesLeaseViewState.Unknown : record.Mine ? GesLeaseViewState.Mine : entry is null ? GesLeaseViewState.Free : GesLeaseViewState.Other;
        if (state == record.State && entry?.EntryHash == record.Entry?.EntryHash && record.Lost == record.LostFact && record.Refusal == record.RefusalFact && record.RefusalDetail == record.DetailFact) return;
        record.State = state;
        record.Entry = entry;
        record.Lost = record.LostFact;
        record.Refusal = record.RefusalFact;
        record.RefusalDetail = record.DetailFact;
        record.Changes++;
    }
}

public sealed partial class GesNetworkConnection
{
    private GesNetworkLeaseViews? _leaseViews;

    internal GesNetworkLeaseViews LeaseViews => _leaseViews ??= new GesNetworkLeaseViews(this);

    internal int LeaseViewStore(GesHandleType type) => StoreIndex(type.Name, false);

    internal GesStoreEntry? LeaseViewEntry(int store, string key) => _storeLinks[store].Cache[key];

    internal bool IsSubscribed(GesNetworkLeaseRecord record, bool accepted) => Subscribed(_storeLinks[record.Store], record.Lease, accepted);

    internal bool SendLeaseRequest(long transaction, GesChangeOperation operation, bool overwrite)
    {
        if (!Live) return false;
        try
        {
            SendChangeRequest(transaction, default, [operation], overwrite);
            return true;
        }
        catch (InvalidOperationException)
        {
            // The send queue has no room.
            return false;
        }
    }
}
