// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

// The owner's before-image log (specs/HostRuntime.md#compensation): per change request of a party, the entries its commit
// wrote with their state before and after it, kept for the compensation window from its decision and bounded by a number
// of images, of which each keyed repeat takes one. Expiry is lazy; the oldest records drop first. Never printed or loaded;
// a reset clears it.
internal sealed class GesCompensationImages
{
    private readonly Dictionary<(int Author, long Transaction), Record> _byWriter = [];
    private readonly Dictionary<long, Record> _byOwner = [];
    private readonly Queue<Record> _order = new();
    private int _images;

    internal long Window { get; set; }

    internal int MaxImages { get; set; } = 4096;

    // A nonpositive bound disables it.
    internal bool Enabled => Window > 0;

    // Keeps a record of the request (author, transaction), which the owner logged as ownerId.
    internal Record Add(int author, long transaction, long ownerId, GesTransactionReason kind, Image[] images, long now)
    {
        Prune(now);
        // A request with more images than the bound keeps none of them, and its compensation answers Expired.
        if (MaxImages > 0 && images.Length > MaxImages)
        {
            kind = GesTransactionReason.Expired;
            images = [];
        }

        var weight = images.Length > 0 ? images.Length : 1;
        while (MaxImages > 0 && _order.Count > 0 && _images + weight > MaxImages) Drop(_order.Dequeue());
        var record = new Record(author, transaction, ownerId, kind, images, now > long.MaxValue - Window ? long.MaxValue : now + Window) { Weight = weight };
        if (_byWriter.TryGetValue((author, transaction), out var old)) Drop(old);
        _byWriter[(author, transaction)] = record;
        if (ownerId != 0) _byOwner[ownerId] = record;
        _order.Enqueue(record);
        _images += weight;
        return record;
    }

    // Lets a repeated keyed request of the same author find the record of the first one, while it is kept. An alias takes one
    // image of the bound; when even dropping every older record leaves no room, the repeat gets none.
    internal void Alias(int author, long transaction, long ownerId, long now)
    {
        Prune(now);
        if (!_byOwner.TryGetValue(ownerId, out var record) || record.Dropped) return;
        if (_byWriter.TryGetValue((author, transaction), out var held) && !held.Dropped) return;
        while (MaxImages > 0 && _order.Count > 0 && _images + 1 > MaxImages && _order.Peek() != record) Drop(_order.Dequeue());
        if (MaxImages > 0 && _images + 1 > MaxImages) return;
        (record.Aliases ??= []).Add(transaction);
        record.Weight++;
        _images++;
        _byWriter[(author, transaction)] = record;
    }

    internal Record? Find(int author, long transaction, long now)
    {
        Prune(now);
        return _byWriter.TryGetValue((author, transaction), out var record) && !record.Dropped ? record : null;
    }

    internal void Clear()
    {
        _byWriter.Clear();
        _byOwner.Clear();
        _order.Clear();
        _images = 0;
    }

    private void Prune(long now)
    {
        while (_order.Count > 0 && _order.Peek().Deadline <= now) Drop(_order.Dequeue());
    }

    private void Drop(Record record)
    {
        if (record.Dropped) return;
        record.Dropped = true;
        _images -= record.Weight;
        if (_byWriter.TryGetValue((record.Author, record.Transaction), out var held) && held == record) _byWriter.Remove((record.Author, record.Transaction));
        if (record.Aliases is { } aliases)
            foreach (var alias in aliases)
                if (_byWriter.TryGetValue((record.Author, alias), out var aliased) && aliased == record) _byWriter.Remove((record.Author, alias));
        if (_byOwner.TryGetValue(record.OwnerId, out var owned) && owned == record) _byOwner.Remove(record.OwnerId);
    }

    // One request: Kind None for a compensable commit, NotFound for a rejected or parked one, NotCompensable for one a
    // participant applies itself. Result holds the first compensation's answer, which a repeat reports.
    internal sealed class Record(int author, long transaction, long ownerId, GesTransactionReason kind, Image[] images, long deadline)
    {
        internal int Author { get; } = author;
        internal long Transaction { get; } = transaction;
        internal long OwnerId { get; } = ownerId;
        internal GesTransactionReason Kind { get; set; } = kind;
        internal Image[] Images { get; } = images;
        internal long Deadline { get; } = deadline;
        internal GesTransactionReason? Result { get; set; }
        internal bool Dropped { get; set; }
        internal List<long>? Aliases { get; set; }

        // The images the record takes of the bound: its images, at least one, and one per alias.
        internal int Weight { get; set; }
    }

    // One written entry: its state before and after the commit (Nothing when absent), the store revision after it (-1 when
    // absent; unused for a native source, which compares the state) and the request's operations on it.
    internal sealed class Image(GesHandle entry, GesValue before, GesValue after, long revision, GesChangeOperation[] operations)
    {
        internal GesHandle Entry { get; } = entry;
        internal GesValue Before { get; } = before;
        internal GesValue After { get; } = after;
        internal long Revision { get; } = revision;
        internal GesChangeOperation[] Operations { get; } = operations;
    }
}
