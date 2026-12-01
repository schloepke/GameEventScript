// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // Change requests (specs/HostRuntime.md#change-requests). The owner side: the requests waiting for the next message
    // boundary, the native checks by type and the requests a participant has yet to answer. The writer side shares the
    // pending list: a block sent through a route waits there, without request or sink, for the owner's answer.
    private Queue<(GesChangeRequest Request, IGesChangeAnswerSink Sink)>? _changeWork;
    private List<PendingChange>? _pendingChanges;
    private Dictionary<string, IGesChangeValidator>? _changeValidators;
    private Dictionary<string, IGesChangeParticipant>? _changeParticipants;
    private long _changeTimeout;
    private List<(GesHandle Entry, GesValue Current, GesValue Proposed)>? _changeScratch;

    private int ChangeWorkCount => _changeWork?.Count ?? 0;

    // Whether a pending request expires at a deadline, which keeps the host from being idle.
    private bool HasChangeDeadline => _changeTimeout > 0 && _pendingChanges is { Count: > 0 };

    private long? NextChangeDeadline
    {
        get
        {
            if (!HasChangeDeadline) return null;
            var first = long.MaxValue;
            foreach (var change in _pendingChanges!) first = Math.Min(first, change.Deadline);
            return first;
        }
    }

    /// <summary>
    /// Submits a change request to this host as the owner of the types it changes (specs/HostRuntime.md#change-requests).
    /// The next <see cref="ExecuteFrame"/> checks it between messages, before the next queued message: route, native
    /// validators, replay, field rules. It commits the request as one transaction or proposes it to the type's
    /// participant, and answers the sink once.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="sink">The receiver of the answer.</param>
    /// <remarks>
    /// The request counts as a queued message for <see cref="GesRuntimeLimits.MaxQueuedMessages"/>; when the queue is full,
    /// the sink receives a rejection with <see cref="GesTransactionReason.OwnerLimit"/> and transaction id 0 before this
    /// method returns.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="sink"/> is <see langword="null"/>.</exception>
    public void SubmitChangeRequest(GesChangeRequest request, IGesChangeAnswerSink sink)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (sink is null) throw new ArgumentNullException(nameof(sink));
        if (IsMessageQueueFull)
        {
            sink.ChangeAnswered(request, new GesChangeAnswer(0, GesTransactionReason.OwnerLimit, null));
            return;
        }

        (_changeWork ??= new()).Enqueue((request, sink));
    }

    /// <summary>
    /// Answers a change request that the participant of its type left pending (specs/HostRuntime.md#change-requests). An
    /// accepted request counts as applied: the participant writes it itself and reports it through
    /// <see cref="ReportChanges"/>.
    /// </summary>
    /// <param name="transactionId">The owner's transaction id of the request, from <see cref="GesChangeProposal.TransactionId"/>.</param>
    /// <param name="decision">The decision.</param>
    /// <returns>Whether the request was pending; an expired, answered or unknown one is not.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decision"/> is <see langword="null"/>.</exception>
    public bool AnswerChangeRequest(long transactionId, GesChangeDecision decision)
    {
        if (decision is null) throw new ArgumentNullException(nameof(decision));
        if (_pendingChanges is not { } pending) return false;
        for (var index = 0; index < pending.Count; index++)
        {
            if (pending[index].Id != transactionId || pending[index].Sink is null) continue;
            var change = pending[index];
            pending.RemoveAt(index);
            SettleChange(change, decision.Reason, decision.Detail);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Settles a transaction that a block left pending by sending a change request through an
    /// <see cref="IGesChangeRoute"/> (specs/HostRuntime.md#change-requests), with the owner's answer to it.
    /// </summary>
    /// <param name="transactionId">This host's transaction id of the block, as <see cref="IGesChangeRoute.Send"/> named it.</param>
    /// <param name="reason">
    /// <see cref="GesTransactionReason.None"/> when the owner applied the request, otherwise the reason it rejected it with.
    /// </param>
    /// <param name="detail">The detail tag name of a rejection, without <c>#</c>, or <see langword="null"/>.</param>
    /// <returns>Whether the transaction was pending; an expired, settled or unknown one is not.</returns>
    /// <remarks>The deferred sends that wait for the transaction fire now; the route may also answer during its send.</remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="reason"/> is undefined, or <paramref name="detail"/> is no tag name or comes with an application.
    /// </exception>
    public bool ReceiveChangeAnswer(long transactionId, GesTransactionReason reason, string? detail = null)
    {
        if (reason is < GesTransactionReason.None or > GesTransactionReason.OverwriteForbidden) throw new ArgumentException($"The reason {reason} is not defined.", nameof(reason));
        if (detail is not null && (reason == GesTransactionReason.None || !GesText.IsTagName(detail)))
            throw new ArgumentException($"'{detail}' is no detail of this answer.", nameof(detail));
        if (_pendingChanges is not { } pending) return false;
        for (var index = 0; index < pending.Count; index++)
        {
            if (pending[index].Id != transactionId || pending[index].Sink is not null) continue;
            var change = pending[index];
            pending.RemoveAt(index);
            SettleChange(change, reason, detail);
            return true;
        }

        return false;
    }

    // Sends the block the last commit left pending through its route, and tracks it until the owner answers; a route that
    // fails settles it as unreachable.
    internal void SendChangeFromContext()
    {
        var storage = Storage;
        var (id, routed) = storage.PendingSend!.Value;
        var change = new PendingChange(id, null, null, _changeTimeout > 0 ? SaturatingAdd(_clock.ElapsedMicroseconds, _changeTimeout) : long.MaxValue);
        (_pendingChanges ??= []).Add(change);
        try { routed.Route.Send(id, storage.Operations, storage.Overwrite); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception)
        {
            if (_pendingChanges.Remove(change)) SettleChange(change, GesTransactionReason.Unreachable, null);
        }
        finally { storage.ClearRoutedSend(); }
    }

    internal void SetChangeHandling(Dictionary<string, IGesChangeValidator>? validators, Dictionary<string, IGesChangeParticipant>? participants, long timeout)
    {
        _changeValidators = validators;
        _changeParticipants = participants;
        _changeTimeout = timeout;
    }

    // Checks and decides the oldest submitted request.
    private void ProcessNextChange()
    {
        var (request, sink) = _changeWork!.Dequeue();
        var storage = Storage;
        storage.Begin();
        _changeMismatches?.Clear();
        Route(request);
        if (!storage.Rejected) Validate(request);
        if (!storage.Rejected) CheckOverwrite(request);
        if (!storage.Rejected)
        {
            foreach (var operation in request.Operations)
            {
                Replay(operation);
                if (storage.Rejected) break;
            }

            if (_changeMismatches is { Count: > 0 } mismatches) CheckConflicts(mismatches);
        }

        if (!storage.Rejected && storage.CheckProposal())
        {
            var changes = _changeScratch ??= [];
            changes.Clear();
            storage.CollectChanges(changes);
            if (changes.Count > 0) RunChangeRequestHandlers(request, changes);
            if (!storage.Rejected && changes.Count > 0 && Storage.Store(changes[0].Entry.TypeName) is { ReadOnly: true } store &&
                _changeParticipants?.TryGetValue(store.Type.Name, out var participant) == true)
            {
                if (_limits.MaxPendingTransactions > 0 && storage.Log.PendingCount >= _limits.MaxPendingTransactions)
                {
                    changes.Clear();
                    storage.Reject(GesTransactionReason.PendingLimit);
                }
                else
                {
                    Propose(request, sink, participant, changes);
                    return;
                }
            }

            changes.Clear();
        }

        var id = storage.Commit(_observer, _vm);
        if (storage.Events.Count > 0) FireStoreWatchers();
        var reason = storage.Log.Outcome(id) ?? GesTransactionReason.None;
        sink.ChangeAnswered(request, new GesChangeAnswer(id, reason, storage.Log.Detail(id)));
    }

    // The route of each type the request changes, in first-named order: the host owns it, through its storage or a native
    // source, and a read-only one has a participant.
    private void Route(GesChangeRequest request)
    {
        var storage = Storage;
        foreach (var operation in request.Operations)
        {
            var name = operation.TypeName;
            if (storage.IsInternal(name) || storage.Store(name) is not { } store)
            {
                storage.Reject(GesTransactionReason.NotOwned);
                return;
            }

            if (store.ReadOnly && _changeParticipants?.ContainsKey(name) != true)
            {
                storage.Reject(GesTransactionReason.ReadOnly);
                return;
            }
        }
    }

    // Rejects a request that may undo another writer's change of a type declared `without overwrite` without carrying a base
    // (specs/HostRuntime.md#change-requests): an overwrite request, a RemoveAll, or a Set, Remove or RemoveFirst without base.
    private void CheckOverwrite(GesChangeRequest request)
    {
        foreach (var operation in request.Operations)
        {
            if (!Storage.Store(operation.TypeName)!.Type.ForbidsOverwrite) continue;
            if (request.Overwrite || operation.Verb == GesChangeVerb.RemoveAll ||
                (operation.Base is null && operation.Verb is GesChangeVerb.Set or GesChangeVerb.Remove or GesChangeVerb.RemoveFirst))
            {
                Storage.Reject(GesTransactionReason.OverwriteForbidden);
                return;
            }
        }
    }

    // Compares an operation's base with the owner's committed value of its path; a mismatch waits for the replay's result.
    private void CheckBase(GesInternalStore store, GesChangeOperation operation)
    {
        if (operation.Base is not { } written) return;
        var slot = store.Find(operation.Entry!);
        var current = PathBase(store, slot >= 0 ? store.Record(slot) : default, operation);
        if (written.Equals(current)) return;
        (_changeMismatches ??= []).Add((operation, current));
    }

    // Decides the mismatched bases after the replay (specs/HostRuntime.md#change-bases): a path whose replayed value equals
    // the owner's committed one is merged away; any other, or a replay that failed, rejects the request with #conflict.
    private void CheckConflicts(List<(GesChangeOperation Operation, GesChangeBase? Current)> mismatches)
    {
        var storage = Storage;
        var conflict = storage.Rejected;
        foreach (var (operation, current) in mismatches)
        {
            if (conflict) break;
            var store = storage.Store(operation.TypeName)!;
            var replayed = PathBase(store, storage.StagedState(store, operation.Entry!), operation);
            conflict = current is null || replayed is null || !current.Equals(replayed);
        }

        mismatches.Clear();
        if (conflict) storage.Override(GesTransactionReason.Conflict);
    }

    // The base of an operation's path in an entry state; absent for a missing entry, null when the value cannot be encoded.
    private static GesChangeBase? PathBase(GesInternalStore store, GesValue state, GesChangeOperation operation) =>
        state.IsNothing ? GesChangeBase.Absent : GesSchemaValues.ChangeBase(store.Type, state, operation.Field, operation.Index);

    private List<(GesChangeOperation Operation, GesChangeBase? Current)>? _changeMismatches;

    // The native validators of the types the request changes, once per type in first-named order; the first rejection decides.
    private void Validate(GesChangeRequest request)
    {
        if (_changeValidators is not { } validators) return;
        var operations = request.Operations;
        for (var index = 0; index < operations.Count; index++)
        {
            var name = operations[index].TypeName;
            var seen = false;
            for (var earlier = 0; earlier < index && !seen; earlier++) seen = string.Equals(operations[earlier].TypeName, name, StringComparison.Ordinal);
            if (seen || !validators.TryGetValue(name, out var validator)) continue;
            GesChangeDecision? decision;
            try { decision = validator.Validate(name, request); }
            catch (GesFatalRuntimeException) { throw; }
            catch (Exception) { decision = null; }

            if (decision is null) Storage.Reject(GesTransactionReason.Undecided);
            else if (!decision.Accepted) Storage.Reject(decision.Reason, decision.Detail);
            if (Storage.Rejected) return;
        }
    }

    // The change request handlers of the types the request changes (specs/Language.md#change-requests): per type in
    // first-named order, the Programs in load order; the first rejection decides.
    private void RunChangeRequestHandlers(GesChangeRequest request, List<(GesHandle Entry, GesValue Current, GesValue Proposed)> changes)
    {
        List<GesProgramInstance>? ordered = null;
        for (var instance = _instances; instance is not null; instance = instance.NextRegistration)
            if (instance.LinkedProgram.ChangeRequestHandlers.Length > 0) (ordered ??= []).Add(instance);
        if (ordered is null) return;
        // Instances are linked newest first.
        ordered.Reverse();
        var operations = request.Operations;
        for (var index = 0; index < operations.Count; index++)
        {
            var name = operations[index].TypeName;
            var seen = false;
            for (var earlier = 0; earlier < index && !seen; earlier++) seen = string.Equals(operations[earlier].TypeName, name, StringComparison.Ordinal);
            if (seen) continue;
            GesValue requestValue = default;
            var built = false;
            foreach (var instance in ordered)
            {
                foreach (var (typeName, entryAddress) in instance.LinkedProgram.ChangeRequestHandlers)
                {
                    if (!string.Equals(typeName, name, StringComparison.Ordinal)) continue;
                    if (!built)
                    {
                        requestValue = ChangeRequestValue(request, name, changes);
                        built = true;
                    }

                    var (reason, detail) = DecideChangeRequest(instance.LinkedProgram, entryAddress, requestValue);
                    if (reason == GesTransactionReason.None) continue;
                    Storage.Reject(reason, detail);
                    return;
                }
            }
        }
    }

    // Runs one handler; `accept` returns true, `reject` false and `reject #detail` the tag.
    private (GesTransactionReason Reason, string? Detail) DecideChangeRequest(GesLinkedProgram program, ushort entryAddress, GesValue requestValue)
    {
        var context = _context;
        var boundary = context.BeginHandler();
        bool finished;
        GesValue result;
        try { finished = _vm!.Construct(program, entryAddress, [requestValue], context, out result, out _); }
        finally { context.EndRandomBoundary(boundary); }

        if (!finished) return (GesTransactionReason.Undecided, null);
        return result.Kind switch
        {
            GesBytecodeTypeKind.Boolean => result.IsTrue ? (GesTransactionReason.None, null) : (GesTransactionReason.Refused, null),
            GesBytecodeTypeKind.Tag => (GesTransactionReason.Refused, result.AsText()),
            _ => (GesTransactionReason.Undecided, null),
        };
    }

    private static readonly string[] ChangeRequestFields = ["author", "transaction", "key", "changes"];
    private static readonly string[] ChangeFields = ["entry", "current", "proposed", "fields"];

    // The handler's `request`: the changes of one type, in the key order of their handles.
    private static GesValue ChangeRequestValue(GesChangeRequest request, string typeName, List<(GesHandle Entry, GesValue Current, GesValue Proposed)> changes)
    {
        var own = new List<(GesHandle Entry, GesValue Current, GesValue Proposed)>();
        foreach (var change in changes)
            if (string.Equals(change.Entry.TypeName, typeName, StringComparison.Ordinal)) own.Add(change);
        own.Sort(static (left, right) => left.Entry.CompareTo(right.Entry));
        var items = new GesValue[own.Count];
        for (var index = 0; index < items.Length; index++)
        {
            var (entry, current, proposed) = own[index];
            var paths = ChangedFields(request, entry);
            var fields = new GesValue[paths.Count];
            for (var field = 0; field < fields.Length; field++) fields[field] = GesValue.GesText(paths[field]);
            items[index] = GesValue.GesRecord("Change", ChangeFields, [GesValue.GesHandle(entry), current, proposed, GesValue.GesList(fields)]);
        }

        return GesValue.GesRecord("ChangeRequest", ChangeRequestFields,
            [GesValue.GesInteger(request.Author), GesValue.GesInteger(request.Transaction), GesValue.GesNothing(), GesValue.GesList(items)]);
    }

    // Stages one operation as the transaction block verb of the same name does.
    private void Replay(GesChangeOperation operation)
    {
        var storage = Storage;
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

                if (!ShadowAllForChange(store, operation.Entry)) return;
                storage.RemoveAll(store, operation.Entry);
                return;
            case GesChangeVerb.Remove:
                if (!ShadowForChange(store, operation.Entry!)) return;
                CheckBase(store, operation);
                storage.Remove(store, operation.Entry!);
                return;
        }

        var key = operation.Entry!;
        if (!ShadowForChange(store, key)) return;
        CheckBase(store, operation);
        var row = storage.Upsert(store, key);
        var operand = operation.Operand;
        if (operation.Field is not { } name)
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
        if (operation.Index > 0)
        {
            element.SetInteger(operation.Index);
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
    private bool ShadowForChange(GesInternalStore store, GesHandle key)
    {
        var storage = Storage;
        if (store.Source is null || storage.HasRow(store, key)) return true;
        if (!HandleResolvers.TryGetValue(store.Type.Name, out var binding))
        {
            storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        GesHandleState state;
        try { state = GesHandleStates.Resolve(binding, _changeResolveCall ??= new GesHandleResolveCall(), key, null, 0); }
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

    private GesHandleResolveCall? _changeResolveCall;

    private bool ShadowAllForChange(GesInternalStore store, GesHandle? root)
    {
        if (store.Source is null) return true;
        IReadOnlyList<GesHandle>? handles = null;
        if (HandleResolvers.TryGetValue(store.Type.Name, out var binding))
        {
            try { handles = GesHandleStates.Handles(binding, root); }
            catch (GesFatalRuntimeException) { throw; }
            catch (Exception) { handles = null; }
        }

        if (handles is null)
        {
            Storage.Reject(GesTransactionReason.SourceFailed);
            return false;
        }

        for (var index = 0; index < handles.Count; index++)
            if (!ShadowForChange(store, handles[index])) return false;
        return true;
    }

    // Logs the checked request as pending and asks the participant, which may decide now or later.
    private void Propose(GesChangeRequest request, IGesChangeAnswerSink sink, IGesChangeParticipant participant, List<(GesHandle Entry, GesValue Current, GesValue Proposed)> staged)
    {
        var entries = new GesChangeEntry[staged.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var (entry, current, proposed) = staged[index];
            entries[index] = new GesChangeEntry(entry, current, proposed, ChangedFields(request, entry));
        }

        staged.Clear();
        Storage.Discard();
        var id = Storage.Log.AddPending();
        var change = new PendingChange(id, request, sink, _changeTimeout > 0 ? SaturatingAdd(_clock.ElapsedMicroseconds, _changeTimeout) : long.MaxValue);
        (_pendingChanges ??= []).Add(change);
        GesChangeDecision? decision;
        try { decision = participant.Decide(new GesChangeProposal(id, request, GesReadOnlyArray<GesChangeEntry>.FromOwnedArray(entries))); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { decision = GesChangeDecision.Undecided; }

        // The participant may have answered through AnswerChangeRequest already.
        if (decision is null || !_pendingChanges.Remove(change)) return;
        SettleChange(change, decision.Reason, decision.Detail);
    }

    private static long SaturatingAdd(long left, long right) => right > long.MaxValue - left ? long.MaxValue : left + right;

    // The fields the request's field operations name for one entry, as `field` or `field[index]`, distinct, in request order.
    private static IReadOnlyList<string> ChangedFields(GesChangeRequest request, GesHandle entry)
    {
        List<string>? fields = null;
        foreach (var operation in request.Operations)
        {
            if (operation.Field is not { } field || operation.Entry is not { } key || !key.Equals(entry)) continue;
            var path = operation.Index > 0 ? $"{field}[{operation.Index}]" : field;
            fields ??= [];
            if (!fields.Contains(path)) fields.Add(path);
        }

        return fields is null ? [] : GesReadOnlyArray<string>.FromOwnedArray(fields.ToArray());
    }

    private void SettleChange(PendingChange change, GesTransactionReason reason, string? detail)
    {
        Storage.Log.Settle(change.Id, reason, detail);
        if (reason == GesTransactionReason.None) _observer?.TransactionCommitted(change.Id, 0);
        else _observer?.TransactionRejected(change.Id, reason);
        change.Sink?.ChangeAnswered(change.Request!, new GesChangeAnswer(change.Id, reason, detail));
        FireTransactionWatchers(change.Id, reason);
    }

    // Answers the pending requests whose deadline passed with Unreachable.
    private void ExpireChanges()
    {
        if (!HasChangeDeadline) return;
        var now = _clock.ElapsedMicroseconds;
        var pending = _pendingChanges!;
        for (var index = 0; index < pending.Count;)
        {
            var change = pending[index];
            if (change.Deadline > now)
            {
                index++;
                continue;
            }

            pending.RemoveAt(index);
            SettleChange(change, GesTransactionReason.Unreachable, null);
        }
    }

    // A reset answers every queued and pending request with Unreachable.
    private void AbandonChanges()
    {
        if (_changeWork is { Count: > 0 } work)
        {
            var requests = work.ToArray();
            work.Clear();
            foreach (var (request, sink) in requests) sink.ChangeAnswered(request, new GesChangeAnswer(0, GesTransactionReason.Unreachable, null));
        }

        if (_pendingChanges is { Count: > 0 } pending)
        {
            var changes = pending.ToArray();
            pending.Clear();
            foreach (var change in changes) SettleChange(change, GesTransactionReason.Unreachable, null);
        }
    }

    private sealed class PendingChange(long id, GesChangeRequest? request, IGesChangeAnswerSink? sink, long deadline)
    {
        internal long Id { get; } = id;
        internal GesChangeRequest? Request { get; } = request;
        internal IGesChangeAnswerSink? Sink { get; } = sink;
        internal long Deadline { get; } = deadline;
    }
}
