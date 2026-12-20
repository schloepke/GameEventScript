// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

// The checks of a change request (specs/HostRuntime.md#change-checks): the route, the overwrite rule, the replay of every
// operation with the comparison of its base, the merge-away of mismatched bases and the record rules. They stage the
// request in a storage: the owner host then commits, parks or proposes what its own storage staged, and GesChangeCheck
// reads the result from a storage over the caller's reader. Both run this one implementation.
internal sealed class GesChangeChecker(GesStorage storage, Dictionary<string, GesHandleBinding> bindings, bool modelChecks, bool proposing)
{
    private GesHandleResolveCall? _resolveCall;

    // The operations whose base mismatched the owner's committed value, with their position in the request and that value's
    // base; after the checks the conflicts the host parks, which only a host with `conflicts keep` types it stores itself
    // leaves here.
    internal List<(int Index, GesChangeOperation Operation, GesChangeBase? Current)> Conflicts { get; } = [];

    // The route of each type the request changes, in first-named order: the host owns it, through its storage or a native
    // source, and a read-only one has a participant; a check that only proposes needs no participant.
    internal void Route(GesChangeRequest request, Dictionary<string, IGesChangeParticipant>? participants)
    {
        Conflicts.Clear();
        foreach (var operation in request.Operations)
        {
            var name = operation.TypeName;
            if (storage.IsInternal(name) || storage.Store(name) is not { } store)
            {
                storage.Reject(GesTransactionReason.NotOwned);
                return;
            }

            if (!proposing && store.ReadOnly && participants?.ContainsKey(name) != true)
            {
                storage.Reject(GesTransactionReason.ReadOnly);
                return;
            }
        }
    }

    // The checks after the route and the native validators: the overwrite rule, the replay of every operation with its base
    // and the merge-away of mismatched bases. A rejection names the operations it concerns as issues
    // (specs/HostRuntime.md#answer-issues).
    internal void Check(GesChangeRequest request)
    {
        _request = request;
        CheckOverwrite(request);
        if (storage.Rejected) return;
        var operations = request.Operations;
        for (var index = 0; index < operations.Count; index++)
        {
            Replay(index, operations[index]);
            if (!storage.Rejected) continue;
            // The operation that breaks a rule of its field, its type or its list.
            if (storage.Reason is GesTransactionReason.FieldRule or GesTransactionReason.TypeMismatch or GesTransactionReason.IndexOutOfBounds)
                storage.AddIssue(operations, new GesChangeIssue(index, storage.Reason));
            break;
        }

        if (Conflicts.Count > 0) CheckConflicts();
    }

    // Replays operations on an entry that is missing, without their bases, until one fails.
    internal void Create(IReadOnlyList<GesChangeOperation> operations)
    {
        _creating = true;
        for (var index = 0; index < operations.Count && !storage.Rejected; index++) Replay(index, operations[index]);
        _creating = false;
    }

    private bool _creating;

    // The record rules of the staged entries and the one source, as a commit checks them; a state that breaks its type's
    // record rules or has no root names the first operation on its entry as the issue, and one the request does not write the
    // operation that removed its root. Returns false when the request is rejected.
    internal bool CheckProposal(GesChangeRequest request)
    {
        if (storage.CheckProposal()) return true;
        if (storage.FailedEntry is not { } entry) return false;
        var operations = request.Operations;
        for (var index = 0; index < operations.Count; index++)
        {
            if (operations[index].Entry is not { } key || !key.Equals(entry)) continue;
            storage.AddIssue(operations, new GesChangeIssue(index, storage.Reason));
            return false;
        }

        if (storage.Reason != GesTransactionReason.MissingRoot) return false;
        var root = storage.Store(entry.TypeName)!.Type.Root!.Name;
        for (var index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            if (!string.Equals(operation.TypeName, root, StringComparison.Ordinal) || operation.Verb is not (GesChangeVerb.Remove or GesChangeVerb.RemoveAll) ||
                operation.Entry is { } removed && !removed.Id.EqualsValue(entry.Id)) continue;
            storage.AddIssue(operations, new GesChangeIssue(index, storage.Reason));
            break;
        }

        return false;
    }

    // Rejects a request that may undo another writer's change of a type declared `without overwrite` without carrying a base
    // (specs/HostRuntime.md#change-requests): an overwrite request, a RemoveAll, or a Set, Remove or RemoveFirst without
    // base. Every such operation is an issue.
    private void CheckOverwrite(GesChangeRequest request)
    {
        var operations = request.Operations;
        for (var index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            if (!storage.Store(operation.TypeName)!.Type.ForbidsOverwrite) continue;
            if (request.Overwrite || operation.Verb == GesChangeVerb.RemoveAll ||
                (operation.Base is null && operation.Verb is GesChangeVerb.Set or GesChangeVerb.Remove or GesChangeVerb.RemoveFirst))
            {
                storage.Reject(GesTransactionReason.OverwriteForbidden);
                storage.AddIssue(operations, new GesChangeIssue(index, GesTransactionReason.OverwriteForbidden));
            }
        }
    }

    // Compares an operation's base with the owner's committed value of its path; a mismatch waits for the replay's result.
    private void CheckBase(int index, GesInternalStore store, GesChangeOperation operation)
    {
        if (_creating || operation.Base is not { } written) return;
        var slot = store.Find(operation.Entry!);
        var current = PathBase(store, slot >= 0 ? store.Record(slot) : default, operation);
        if (written.Equals(current)) return;
        Conflicts.Add((index, operation, current));
    }

    // The request the checks run on, whose operations the issues name.
    private GesChangeRequest? _request;

    // Decides the mismatched bases after the replay (specs/HostRuntime.md#change-bases): a path whose replayed value equals
    // the owner's committed one is merged away. A replay that failed rejects the request with #conflict, and so do the other
    // conflicts unless every one is on a type declared `conflicts keep` that the host stores itself: those stay in Conflicts,
    // which the host parks (specs/HostRuntime.md#parked-conflicts).
    private void CheckConflicts()
    {
        var mismatches = Conflicts;
        if (storage.Rejected)
        {
            storage.Override(GesTransactionReason.Conflict);
            AddConflictIssues();
            mismatches.Clear();
            return;
        }

        var keep = !proposing;
        var count = 0;
        for (var index = 0; index < mismatches.Count; index++)
        {
            var (position, operation, current) = mismatches[index];
            var store = storage.Store(operation.TypeName)!;
            var replayed = PathBase(store, storage.StagedState(store, operation.Entry!), operation);
            if (current is not null && replayed is not null && current.Equals(replayed)) continue;
            mismatches[count++] = (position, operation, current);
            if (store.Type.Conflicts != GesConflictPolicy.Keep || store.ReadOnly) keep = false;
        }

        mismatches.RemoveRange(count, mismatches.Count - count);
        if (count == 0 || keep) return;
        storage.Override(GesTransactionReason.Conflict);
        AddConflictIssues();
        mismatches.Clear();
    }

    // Names every remaining conflicting operation as an issue of the rejection with #conflict, or of the parked request.
    internal void AddConflictIssues()
    {
        foreach (var (index, _, _) in Conflicts) storage.AddIssue(_request!.Operations, new GesChangeIssue(index, GesTransactionReason.Conflict));
    }

    // The base of an operation's path in an entry state; absent for a missing entry, null when the value cannot be encoded.
    private static GesChangeBase? PathBase(GesInternalStore store, GesValue state, GesChangeOperation operation) =>
        state.IsNothing ? GesChangeBase.Absent : GesSchemaValues.ChangeBase(store.Type, state, operation.Target);

    // Stages one operation as the transaction block verb of the same name does.
    private void Replay(int operationIndex, GesChangeOperation operation)
    {
        var store = storage.Store(operation.TypeName)!;
        switch (operation.Verb)
        {
            case GesChangeVerb.RemoveAll:
                if (operation.Entry is { } root &&
                    (root.HasPart || store.Type.Root is not { } rootType || !string.Equals(root.TypeName, rootType.Name, StringComparison.Ordinal)))
                {
                    storage.Reject(GesTransactionReason.TypeMismatch);
                    return;
                }

                if (!ShadowAll(store, operation.Entry)) return;
                storage.RemoveAll(store, operation.Entry);
                return;
            case GesChangeVerb.Remove:
                if (!Shadow(store, operation.Entry!)) return;
                CheckBase(operationIndex, store, operation);
                storage.Remove(store, operation.Entry!);
                return;
        }

        // The owner writes fields and their elements; a path that goes on below one breaks a rule of the operation itself.
        var path = operation.Target;
        if (path.IsNested)
        {
            storage.Reject(GesTransactionReason.FieldRule);
            return;
        }

        var key = operation.Entry!;
        if (!Shadow(store, key)) return;
        CheckBase(operationIndex, store, operation);
        var row = storage.Upsert(store, key);
        var operand = operation.Operand;
        if (path.Name is not { } name)
        {
            var fields = storage.Fields(row);
            var scratch = storage.Scratch(fields.Length);
            if (!store.ReadRecord(in operand, scratch)) storage.Reject(GesTransactionReason.TypeMismatch);
            else scratch.CopyTo(fields);
            return;
        }

        var field = store.FieldIndex(name);
        if (field < 0)
        {
            storage.Reject(GesTransactionReason.FieldRule);
            return;
        }

        ref var slot = ref storage.Field(row, field);
        var element = default(GesValue);
        if (path.Index > 0)
        {
            element.SetInteger(path.Index);
            if (GesVirtualMachine.ElementIndex(storage, in slot, in element) is not { } position) return;
            switch (operation.Verb)
            {
                case GesChangeVerb.Set:
                {
                    if (operand.IsNothing)
                    {
                        storage.Reject(GesTransactionReason.TypeMismatch);
                        return;
                    }

                    var copy = GesVirtualMachine.CopyList(in slot);
                    copy[position] = operand;
                    slot.SetList(copy);
                    return;
                }
                default:
                {
                    var item = slot.AsList()[position];
                    var status = GesVirtualMachine.Combine(Operator(operation.Verb), ref item, in operand);
                    if (status == GesVirtualMachine.ArithmeticStatus.Mismatch) storage.Reject(GesTransactionReason.TypeMismatch);
                    else if (status == GesVirtualMachine.ArithmeticStatus.NotANumber) storage.CountDroppedWrite();
                    else
                    {
                        var copy = GesVirtualMachine.CopyList(in slot);
                        copy[position] = item;
                        slot.SetList(copy);
                    }

                    return;
                }
            }
        }

        switch (operation.Verb)
        {
            case GesChangeVerb.Set:
                slot = operand.IsNothing ? store.Defaults[field] : operand;
                return;
            case GesChangeVerb.Append or GesChangeVerb.RemoveFirst:
            {
                if (slot.Kind is not (List or Nothing))
                {
                    storage.Reject(GesTransactionReason.TypeMismatch);
                    return;
                }

                var length = slot.Kind == List ? slot.AsList().Length : 0;
                if (operation.Verb == GesChangeVerb.Append)
                {
                    if (operand.IsNothing)
                    {
                        storage.Reject(GesTransactionReason.TypeMismatch);
                        return;
                    }

                    if (length >= store.ListBound(field))
                    {
                        storage.Reject(GesTransactionReason.IndexOutOfBounds);
                        return;
                    }

                    var grown = new GesValue[length + 1];
                    for (var index = 0; index < length; index++) grown[index] = slot.AsList()[index];
                    grown[length] = operand;
                    slot.SetList(grown);
                    return;
                }

                if (length == 0)
                {
                    storage.Reject(GesTransactionReason.IndexOutOfBounds);
                    return;
                }

                var shrunk = new GesValue[length - 1];
                for (var index = 1; index < length; index++) shrunk[index - 1] = slot.AsList()[index];
                slot.SetList(shrunk);
                return;
            }
        }

        var op = Operator(operation.Verb);
        if (slot.Kind == List)
        {
            var copy = GesVirtualMachine.CopyList(in slot);
            for (var index = 0; index < copy.Length; index++)
            {
                var status = GesVirtualMachine.Combine(op, ref copy[index], in operand);
                if (status == GesVirtualMachine.ArithmeticStatus.Mismatch)
                {
                    storage.Reject(GesTransactionReason.TypeMismatch);
                    return;
                }

                if (status == GesVirtualMachine.ArithmeticStatus.NotANumber) storage.CountDroppedWrite();
            }

            slot.SetList(copy);
            return;
        }

        var result = slot;
        switch (GesVirtualMachine.Combine(op, ref result, in operand))
        {
            case GesVirtualMachine.ArithmeticStatus.Mismatch:
                storage.Reject(GesTransactionReason.TypeMismatch);
                return;
            case GesVirtualMachine.ArithmeticStatus.NotANumber:
                storage.CountDroppedWrite();
                return;
            default:
                slot = result;
                return;
        }
    }

    private static GesTransactionOperator Operator(GesChangeVerb verb) => verb switch
    {
        GesChangeVerb.Add => GesTransactionOperator.Add,
        GesChangeVerb.Subtract => GesTransactionOperator.Subtract,
        GesChangeVerb.Scale => GesTransactionOperator.Scale,
        GesChangeVerb.Raise => GesTransactionOperator.Raise,
        _ => GesTransactionOperator.Lower,
    };

    // Loads a native source's committed entry into its shadow the first time the request touches it, as a block does; an
    // entry the source hides from the host, or a failing source, rejects the request.
    internal bool Shadow(GesInternalStore store, GesHandle key)
    {
        if (store.Source is null || storage.HasRow(store, key)) return true;
        if (!bindings.TryGetValue(store.Type.Name, out var binding))
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        GesHandleState state;
        try { state = GesHandleStates.Resolve(binding, _resolveCall ??= new GesHandleResolveCall(), key, null, 0, modelChecks); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception)
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        if (state.NotVisible)
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        storage.Shadow(store, key, state.State);
        return true;
    }

    private bool ShadowAll(GesInternalStore store, GesHandle? root)
    {
        if (store.Source is null) return true;
        IReadOnlyList<GesHandle>? handles = null;
        if (bindings.TryGetValue(store.Type.Name, out var binding))
        {
            try { handles = GesHandleStates.Handles(binding, root); }
            catch (GesFatalRuntimeException) { throw; }
            catch (Exception) { handles = null; }
        }

        if (handles is null)
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        for (var index = 0; index < handles.Count; index++)
            if (!Shadow(store, handles[index])) return false;
        return true;
    }

    // The fields the request's field operations name for one entry, as their paths, distinct, in request order.
    internal static IReadOnlyList<string> ChangedFields(GesChangeRequest request, GesHandle entry)
    {
        List<string>? fields = null;
        foreach (var operation in request.Operations)
        {
            if (operation.Path is not { } path || operation.Entry is not { } key || !key.Equals(entry)) continue;
            fields ??= [];
            if (!fields.Contains(path)) fields.Add(path);
        }

        return fields is null ? [] : GesReadOnlyArray<string>.FromOwnedArray(fields.ToArray());
    }
}
