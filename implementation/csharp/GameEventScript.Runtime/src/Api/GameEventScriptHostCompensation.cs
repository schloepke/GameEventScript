// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The before-images of a request the owner is about to commit: per written entry its state before and after, and the
    // request's operations on it; the revisions follow the commit.
    private static GesCompensationImages.Image[] CaptureImages(GesChangeRequest request, List<(GesHandle Entry, GesValue Current, GesValue Proposed)> changes)
    {
        var images = new GesCompensationImages.Image[changes.Count];
        for (var index = 0; index < images.Length; index++)
        {
            var (entry, current, proposed) = changes[index];
            List<GesChangeOperation>? operations = null;
            foreach (var operation in request.Operations)
            {
                if (!string.Equals(operation.TypeName, entry.TypeName, StringComparison.Ordinal)) continue;
                if (operation.Entry is { } key && operation.Verb != GesChangeVerb.RemoveAll && !key.Equals(entry)) continue;
                (operations ??= []).Add(operation);
            }

            images[index] = new GesCompensationImages.Image(entry, current, proposed, -1, operations?.ToArray() ?? []);
        }

        return images;
    }

    // Replaces each image of an entry the host stores itself by one with the revision the commit left it at; a native source
    // compares states instead.
    private void StampRevisions(GesCompensationImages.Image[] images)
    {
        for (var index = 0; index < images.Length; index++)
        {
            var image = images[index];
            if (Storage.Store(image.Entry.TypeName) is not { Source: null } store) continue;
            var slot = store.Find(image.Entry);
            images[index] = new GesCompensationImages.Image(image.Entry, image.Before, image.After, slot >= 0 ? store.Revision(slot) : -1, image.Operations);
        }
    }

    // Compensates one committed request as a new transaction (specs/HostRuntime.md#compensation), exempt from the storage
    // limit: per entry the inverse of its Int64 add and subtract operations, else its before-image when the entry is still
    // as the request left it. An entry that moved is a conflict; the others are still compensated.
    private GesTransactionReason Compensate(GesCompensationRequest request)
    {
        if (_compensationImages.Find(request.Author, request.Transaction, _clock.ElapsedMicroseconds) is not { } record)
        {
            if (!_compensationImages.Enabled || Proposed(request.Author, request.Transaction) is not { } proposed) return GesTransactionReason.Expired;
            // The record the decision creates keeps this first answer for a repeated compensation.
            proposed.CompensationAnswered = true;
            return GesTransactionReason.NotCompensable;
        }

        if (record.Result is { } first) return first;
        if (record.Kind != GesTransactionReason.None) return record.Kind;
        var storage = Storage;
        storage.Begin();
        storage.LimitExempt = true;
        storage.SetOrigin(GesStorageCommitKind.Compensation, request.Author);
        var conflict = false;
        foreach (var image in record.Images)
        {
            // An entry that a client leases is not undone under its holder.
            if (IsLeased(image.Entry))
            {
                conflict = true;
                continue;
            }

            if (storage.Store(image.Entry.TypeName) is not { } store || !ChangeChecker.Shadow(store, image.Entry))
            {
                conflict = true;
                if (storage.Rejected) break;
                continue;
            }

            var inverted = Invert(store, image);
            if (inverted == false || (inverted is null && !Restore(store, image))) conflict = true;
        }

        // A root with entries of its own stays, and no entry returns without its root.
        if (storage.KeepRoots()) conflict = true;
        GesTransactionReason result;
        if (storage.Rejected)
        {
            storage.Discard();
            result = GesTransactionReason.Conflict;
        }
        else
        {
            var id = storage.Commit(_observer, _vm);
            if (storage.Events.Count > 0) FireStoreWatchers();
            result = (storage.Log.Outcome(id) ?? GesTransactionReason.None) != GesTransactionReason.None || conflict ? GesTransactionReason.Conflict : GesTransactionReason.None;
        }

        record.Result = result;
        return result;
    }

    // The change a participant still decides for the party's request, or for the first request of a keyed repeat; it applies
    // the request itself, so the owner cannot undo it. Null when there is none.
    private PendingChange? Proposed(int author, long transaction)
    {
        foreach (var change in _pendingChanges ?? [])
        {
            if (change.Sink is null) continue;
            if (change.Request is { } request && request.Author == author && request.Transaction == transaction) return change;
            foreach (var (repeat, _) in change.Repeats ?? [])
                if (repeat.Author == author && repeat.Transaction == transaction) return change;
        }

        return null;
    }

    // Applies the inverse of an entry's operations when every one is an Int64 add or subtract of a whole field that applied
    // exactly, without a clamp or a dropped write. Null when they are not; false for a conflict, when the entry no longer
    // holds such values.
    private bool? Invert(GesInternalStore store, GesCompensationImages.Image image)
    {
        if (image.Before.IsNothing || image.After.IsNothing || image.Operations.Length == 0) return null;
        var deltas = _compensationDeltas ??= [];
        deltas.Clear();
        foreach (var operation in image.Operations)
        {
            if (operation.Verb is not (GesChangeVerb.Add or GesChangeVerb.Subtract) || operation.Target is not { Name: { } name, Index: 0, IsNested: false } ||
                operation.Entry is null || operation.Operand.Kind != GesBytecodeTypeKind.Integer) return null;
            var amount = operation.Operand.IntegerValue;
            if (operation.Verb == GesChangeVerb.Subtract)
            {
                if (amount == long.MinValue) return null;
                amount = -amount;
            }

            var at = deltas.FindIndex(item => string.Equals(item.Field, name, StringComparison.Ordinal));
            if (at < 0)
            {
                deltas.Add((name, amount, operation.Operand.Unit));
                continue;
            }

            if (deltas[at].Unit != operation.Operand.Unit || GesNumber.AddExact(deltas[at].Delta, amount) is not { } sum) return null;
            deltas[at] = (name, sum, deltas[at].Unit);
        }

        var before = image.Before.AsMap();
        var after = image.After.AsMap();
        foreach (var (name, delta, unit) in deltas)
        {
            var old = before?.Get(name) ?? default;
            var applied = after?.Get(name) ?? default;
            if (old.Kind != GesBytecodeTypeKind.Integer || applied.Kind != GesBytecodeTypeKind.Integer || old.Unit != unit || applied.Unit != unit ||
                GesNumber.SubtractExact(applied.IntegerValue, old.IntegerValue) != delta) return null;
        }

        // The inverse: the entry must still exist and hold Int64 values of the same unit, which it can take the delta from.
        var storage = Storage;
        if (storage.StagedState(store, image.Entry).IsNothing) return false;

        var row = storage.Upsert(store, image.Entry);
        var fields = storage.Fields(row);
        var values = _compensationValues ??= [];
        values.Clear();
        foreach (var (name, delta, unit) in deltas)
        {
            var field = store.FieldIndex(name);
            if (field < 0 || fields[field].Kind != GesBytecodeTypeKind.Integer || fields[field].Unit != unit ||
                GesNumber.SubtractExact(fields[field].IntegerValue, delta) is not { } restored) return false;

            values.Add((field, restored));
        }

        // An inverse that breaks a field rule of the schema is a conflict of this entry alone, not of the whole commit.
        if (store.External)
        {
            var scratch = storage.Scratch(fields.Length);
            fields.CopyTo(scratch);
            foreach (var (field, restored) in values) scratch[field].SetInteger(restored, fields[field].Unit);
            if (GesHandleStates.Normalized(store.Type, store.StateRecord(scratch)) is null) return false;
        }

        foreach (var (field, restored) in values) storage.Field(row, field).SetInteger(restored, fields[field].Unit);
        return true;
    }

    // Restores an entry's before-image when the entry is still as the request left it: the same revision in the host's own
    // storage, the same state in a native source. False for an entry that moved.
    private bool Restore(GesInternalStore store, GesCompensationImages.Image image)
    {
        var storage = Storage;
        bool unchanged;
        if (store.Source is null)
        {
            var slot = store.Find(image.Entry);
            unchanged = (slot >= 0 ? store.Revision(slot) : -1) == image.Revision;
        }
        else
        {
            var state = storage.StagedState(store, image.Entry);
            unchanged = state.IsNothing ? image.After.IsNothing : !image.After.IsNothing && state.EqualsValue(image.After);
        }

        if (!unchanged) return false;
        if (image.Before.IsNothing)
        {
            storage.Remove(store, image.Entry);
            return true;
        }

        var row = storage.Upsert(store, image.Entry);
        store.ReadState(image.Before, storage.Fields(row));
        return true;
    }

    private List<(string Field, long Delta, GesQuantityUnit Unit)>? _compensationDeltas;
    private List<(int Field, long Value)>? _compensationValues;
}
