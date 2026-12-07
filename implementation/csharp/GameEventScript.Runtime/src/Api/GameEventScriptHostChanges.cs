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
    private Queue<ChangeWork>? _changeWork;
    private List<PendingChange>? _pendingChanges;

    // The repeats of keyed requests waiting for their pending first request; each takes a place in the queue.
    private int _waitingRepeats;
    private Dictionary<string, IGesChangeValidator>? _changeValidators;
    private Dictionary<string, IGesChangeParticipant>? _changeParticipants;
    private long _changeTimeout;
    private List<(GesHandle Entry, GesValue Current, GesValue Proposed)>? _changeScratch;

    // Compensation (specs/HostRuntime.md#compensation). The owner keeps the before-images of the requests it committed for
    // the window; the writer remembers the routed requests the timeout settled for the window, and the late-accepted ones
    // whose compensation it awaits.
    private readonly GesCompensationImages _compensationImages = new();
    private List<LateChange>? _lateChanges;
    private int _compensationDeadlines;

    private int ChangeWorkCount => _changeWork?.Count ?? 0;

    private bool HasPendingDeadline => _changeTimeout > 0 && _pendingChanges is { Count: > 0 };

    // Whether a pending request or an awaited compensation expires at a deadline, which keeps the host from being idle.
    private bool HasChangeDeadline => HasPendingDeadline || _compensationDeadlines > 0;

    private long? NextChangeDeadline
    {
        get
        {
            if (!HasChangeDeadline) return null;
            var first = long.MaxValue;
            if (HasPendingDeadline)
                foreach (var change in _pendingChanges!) first = Math.Min(first, change.Deadline);
            if (_compensationDeadlines > 0)
                foreach (var late in _lateChanges!)
                    if (late.Compensating) first = Math.Min(first, late.Deadline);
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

        (_changeWork ??= new()).Enqueue(new ChangeWork(request, sink, null, null));
    }

    /// <summary>
    /// Asks this host, as the owner, to compensate a change request it committed (specs/HostRuntime.md#compensation): the
    /// next <see cref="ExecuteFrame"/> undoes the request's changes as one new transaction, between messages, and answers the
    /// sink once.
    /// </summary>
    /// <param name="request">The author and the author's transaction id of the change request.</param>
    /// <param name="sink">The receiver of the answer.</param>
    /// <remarks>
    /// The answer is <see cref="GesTransactionReason.None"/> when every changed entry was restored,
    /// <see cref="GesTransactionReason.Conflict"/> when an entry changed since, <see cref="GesTransactionReason.Expired"/> when
    /// the host keeps no before-images of the request (compensation window 0, or passed, or dropped at
    /// <see cref="GesRuntimeLimits.MaxCompensationImages"/>), <see cref="GesTransactionReason.NotFound"/> for a request it
    /// rejected, and <see cref="GesTransactionReason.NotCompensable"/> for one a participant applied or still decides. A repeat answers the
    /// first result. The request counts as a queued message for <see cref="GesRuntimeLimits.MaxQueuedMessages"/>; when the
    /// queue is full, the sink receives <see cref="GesTransactionReason.OwnerLimit"/> before this method returns.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or <paramref name="sink"/> is <see langword="null"/>.</exception>
    public void CompensateChangeRequest(GesCompensationRequest request, IGesCompensationSink sink)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (sink is null) throw new ArgumentNullException(nameof(sink));
        if (IsMessageQueueFull)
        {
            sink.CompensationAnswered(request, GesTransactionReason.OwnerLimit);
            return;
        }

        (_changeWork ??= new()).Enqueue(new ChangeWork(null, null, request, sink));
    }

    /// <summary>
    /// Reports the owner's answer to a compensation this host sent through <see cref="IGesChangeRoute.Compensate"/>
    /// (specs/HostRuntime.md#compensation). <see cref="GesTransactionReason.None"/> marks the transaction compensated;
    /// another reason reaches <see cref="IGesRuntimeObserver.CompensationFailed"/>.
    /// </summary>
    /// <param name="transactionId">This host's transaction id, as <see cref="IGesChangeRoute.Compensate"/> named it.</param>
    /// <param name="reason">The owner's answer.</param>
    /// <returns>Whether the host awaited the compensation; a late, repeated or unknown answer is not.</returns>
    /// <exception cref="ArgumentException"><paramref name="reason"/> is undefined.</exception>
    public bool ReceiveCompensationAnswer(long transactionId, GesTransactionReason reason)
    {
        if (reason is < GesTransactionReason.None or > GesTransactionReason.NotCompensable) throw new ArgumentException($"The reason {reason} is not defined.", nameof(reason));
        if (_lateChanges is not { } late) return false;
        for (var index = 0; index < late.Count; index++)
        {
            var change = late[index];
            if (change.Id != transactionId || !change.Compensating) continue;
            RemoveLate(index);
            // An answer after the deadline is late, even when no pump expired the compensation yet.
            if (change.Deadline <= _clock.ElapsedMicroseconds)
            {
                _observer?.CompensationFailed(transactionId, 0, GesTransactionReason.Unreachable);
                return false;
            }

            if (reason == GesTransactionReason.None) Storage.Log.SetCompensated(transactionId);
            else _observer?.CompensationFailed(transactionId, 0, reason);
            return true;
        }

        return false;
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
    /// <param name="conflicts">
    /// The conflicts the owner parked for a rejection with <see cref="GesTransactionReason.Conflict"/>, from
    /// <see cref="GesChangeAnswer.Conflicts"/> (specs/HostRuntime.md#parked-conflicts); 0 otherwise.
    /// </param>
    /// <returns>Whether the transaction was pending; an expired, settled or unknown one is not.</returns>
    /// <remarks>The deferred sends that wait for the transaction fire now; the route may also answer during its send.</remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="reason"/> is undefined, <paramref name="detail"/> is no tag name or comes with an application, or
    /// <paramref name="conflicts"/> is negative or comes with another reason than <see cref="GesTransactionReason.Conflict"/>.
    /// </exception>
    public bool ReceiveChangeAnswer(long transactionId, GesTransactionReason reason, string? detail = null, int conflicts = 0)
    {
        if (reason is < GesTransactionReason.None or > GesTransactionReason.OverwriteForbidden) throw new ArgumentException($"The reason {reason} is not defined.", nameof(reason));
        if (detail is not null && (reason == GesTransactionReason.None || !GesText.IsTagName(detail)))
            throw new ArgumentException($"'{detail}' is no detail of this answer.", nameof(detail));
        if (conflicts < 0 || (conflicts > 0 && reason != GesTransactionReason.Conflict))
            throw new ArgumentException($"{conflicts} conflicts do not fit this answer.", nameof(conflicts));
        if (_pendingChanges is not { } pending) return false;
        for (var index = 0; index < pending.Count; index++)
        {
            if (pending[index].Id != transactionId || pending[index].Sink is not null) continue;
            var change = pending[index];
            pending.RemoveAt(index);
            SettleSent(change, reason, detail, conflicts);
            return true;
        }

        ReceiveLateAnswer(transactionId, reason);
        return false;
    }

    // An answer to a routed request the timeout settled as unreachable: an applied one is compensated, now that the owner
    // applied it after all (specs/HostRuntime.md#compensation); a rejected one needs nothing. The transaction stays unreachable.
    private void ReceiveLateAnswer(long transactionId, GesTransactionReason reason)
    {
        if (_lateChanges is not { } late) return;
        var now = _clock.ElapsedMicroseconds;
        for (var index = 0; index < late.Count; index++)
        {
            var change = late[index];
            if (change.Id != transactionId || change.Compensating || change.Applied) continue;
            if (reason != GesTransactionReason.None || change.Deadline <= now)
            {
                RemoveLate(index);
                return;
            }

            // A pending retry with the same key repeats this application at the owner: its answer decides (SettleChange).
            if (HasPendingRetry(change))
            {
                change.Applied = true;
                return;
            }

            Compensate(change, now);
            return;
        }
    }

    // Asks the owner to compensate a late request it applied, and awaits the answer until the timeout.
    private void Compensate(LateChange change, long now)
    {
        change.Compensating = true;
        change.Deadline = _changeTimeout > 0 ? SaturatingAdd(now, _changeTimeout) : long.MaxValue;
        change.Timed = _changeTimeout > 0;
        if (change.Timed) _compensationDeadlines++;
        try { change.Route.Compensate(change.Id, change.TypeName); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception)
        {
            var at = _lateChanges!.IndexOf(change);
            if (at < 0) return;
            RemoveLate(at);
            _observer?.CompensationFailed(change.Id, 0, GesTransactionReason.Unreachable);
        }
    }

    // Whether a later request of this host with the same key, route and type still waits for the owner's answer.
    private bool HasPendingRetry(LateChange change)
    {
        if (change.Key.IsNothing) return false;
        foreach (var pending in _pendingChanges ?? [])
            if (IsRetryOf(pending, change)) return true;
        return false;
    }

    private static bool IsRetryOf(PendingChange retry, LateChange change) =>
        retry.Id != change.Id && ReferenceEquals(retry.Route, change.Route) && string.Equals(retry.TypeName, change.TypeName, StringComparison.Ordinal) &&
        !retry.Key.IsNothing && retry.Key.EqualsValue(change.Key);

    // Settles the late requests a keyed retry repeated: an applied retry is the same application, which stays; a failed one
    // leaves an applied late request to its compensation.
    private void SettleRetried(PendingChange retry, GesTransactionReason reason)
    {
        var late = _lateChanges!;
        var now = _clock.ElapsedMicroseconds;
        for (var index = 0; index < late.Count;)
        {
            var change = late[index];
            if (change.Compensating || !IsRetryOf(retry, change))
            {
                index++;
                continue;
            }

            // After an applied retry the owner holds the key's one application; past its window a late request is forgotten.
            if (reason == GesTransactionReason.None || change.Deadline <= now)
            {
                RemoveLate(index);
                continue;
            }

            if (change.Applied)
            {
                change.Applied = false;
                Compensate(change, now);
                if (index < late.Count && late[index] == change) index++;
                continue;
            }

            index++;
        }
    }

    private void RemoveLate(int index)
    {
        var change = _lateChanges![index];
        _lateChanges.RemoveAt(index);
        if (change.Timed) _compensationDeadlines--;
    }

    // Sends the block the last commit left pending through its route, and tracks it until the owner answers; a route that
    // fails settles it as unreachable.
    internal void SendChangeFromContext()
    {
        var storage = Storage;
        var (id, routed, key) = storage.PendingSend!.Value;
        var change = new PendingChange(id, null, null, _changeTimeout > 0 ? SaturatingAdd(_clock.ElapsedMicroseconds, _changeTimeout) : long.MaxValue)
        {
            Route = routed.Route,
            TypeName = routed.Type.Name,
            Key = key,
        };
        (_pendingChanges ??= []).Add(change);
        try { routed.Route.Send(id, key, storage.Operations, storage.Overwrite); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception)
        {
            if (_pendingChanges.Remove(change)) SettleSent(change, GesTransactionReason.Unreachable, null);
        }
        finally { storage.ClearRoutedSend(); }
    }

    internal void SetChangeHandling(Dictionary<string, IGesChangeValidator>? validators, Dictionary<string, IGesChangeParticipant>? participants, long timeout, long compensationWindow)
    {
        _changeValidators = validators;
        _changeParticipants = participants;
        _changeTimeout = timeout;
        _compensationImages.Window = compensationWindow;
        _compensationImages.MaxImages = _limits.MaxCompensationImages;
    }

    // Decides the oldest submitted request or compensation.
    private void ProcessNextChange()
    {
        var work = _changeWork!.Dequeue();
        if (work.Compensation is { } compensation)
        {
            var answer = Compensate(compensation);
            work.CompensationSink!.CompensationAnswered(compensation, answer);
            return;
        }

        ProcessChangeRequest(work.Request!, work.Sink!);
    }

    // Whether the owner keeps the before-images of a request: a party's request, with a compensation window.
    private bool KeepsImages(GesChangeRequest request) => request.Author != 0 && _compensationImages.Enabled;

    // Checks and decides one submitted request.
    private void ProcessChangeRequest(GesChangeRequest request, IGesChangeAnswerSink sink)
    {
        var storage = Storage;
        if (request.IdempotencyKey is { } key)
        {
            // A repeat of the author's key runs no check: it receives the first answer, now or when the first one settles.
            var first = storage.Begin(false, key);
            if (first != 0)
            {
                if (KeepsImages(request)) _compensationImages.Alias(request.Author, request.Transaction, first, _clock.ElapsedMicroseconds);
                AnswerRepeat(request, sink, first);
                return;
            }
        }
        else
        {
            storage.Begin();
        }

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

            if (_changeMismatches is { Count: > 0 } mismatches) CheckConflicts(request, mismatches);
        }

        // A parked request runs no handler: its commit writes only its `@Conflict` entries.
        GesCompensationImages.Image[]? images = null;
        if (!storage.Rejected && storage.Parked == 0 && storage.CheckProposal())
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

            if (!storage.Rejected && KeepsImages(request)) images = CaptureImages(request, changes);
            changes.Clear();
        }

        var id = storage.Commit(_observer, _vm);
        if (storage.Events.Count > 0) FireStoreWatchers();
        var reason = storage.Log.Outcome(id) ?? GesTransactionReason.None;
        if (KeepsImages(request))
        {
            if (reason == GesTransactionReason.None) StampRevisions(images ??= []);
            _compensationImages.Add(request.Author, request.Transaction, id, reason == GesTransactionReason.None ? GesTransactionReason.None : GesTransactionReason.NotFound,
                reason == GesTransactionReason.None ? images! : [], _clock.ElapsedMicroseconds);
        }

        sink.ChangeAnswered(request, new GesChangeAnswer(id, reason, storage.Log.Detail(id), storage.Log.Conflicts(id)));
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
    // the owner's committed one is merged away. A replay that failed rejects the request with #conflict, and so do the other
    // conflicts unless every one is on a type declared `conflicts keep` that the host stores itself: those park the request
    // (specs/HostRuntime.md#parked-conflicts).
    private void CheckConflicts(GesChangeRequest request, List<(GesChangeOperation Operation, GesChangeBase? Current)> mismatches)
    {
        var storage = Storage;
        if (storage.Rejected)
        {
            mismatches.Clear();
            storage.Override(GesTransactionReason.Conflict);
            return;
        }

        var keep = true;
        var count = 0;
        for (var index = 0; index < mismatches.Count; index++)
        {
            var (operation, current) = mismatches[index];
            var store = storage.Store(operation.TypeName)!;
            var replayed = PathBase(store, storage.StagedState(store, operation.Entry!), operation);
            if (current is not null && replayed is not null && current.Equals(replayed)) continue;
            mismatches[count++] = (operation, current);
            if (store.Type.Conflicts != GesConflictPolicy.Keep || store.ReadOnly) keep = false;
        }

        mismatches.RemoveRange(count, mismatches.Count - count);
        if (count == 0) return;
        if (!keep) storage.Override(GesTransactionReason.Conflict);
        else Park(request, mismatches);
        mismatches.Clear();
    }

    // Parks a request's conflicts: one `@Conflict` entry per conflicting path, keyed by the owner's transaction id of the
    // request, which its commit writes instead of the request's changes. A type over its conflict limit or a value that
    // prints longer than the host's limit rejects the request with #ownerLimit.
    private void Park(GesChangeRequest request, List<(GesChangeOperation Operation, GesChangeBase? Current)> conflicts)
    {
        var storage = Storage;
        var parked = storage.Conflicts;
        var root = GesValue.GesInteger(storage.Log.LastId + 1);
        var entries = new List<(GesHandle Key, GesValue[] Fields)>(conflicts.Count);
        foreach (var (operation, _) in conflicts)
        {
            var store = storage.Store(operation.TypeName)!;
            var entry = operation.Entry!;
            var entryText = GesHandle.FromWire(entry.TypeName, entry.Id, default, entry.Part, entry.IsKeyed).ToString();
            var path = operation.Field is not { } field ? string.Empty : operation.Index > 0 ? $"{field}[{operation.Index}]" : field;
            var part = entryText.Substring(1) + "/" + path;
            if (System.Text.Encoding.UTF8.GetByteCount(part) > GesHandleType.ConflictPartLength)
            {
                storage.Reject(GesTransactionReason.OwnerLimit);
                return;
            }

            var key = GesHandle.FromWire(GesHandleType.ConflictTypeName, root, default, GesValue.GesText(part), true);
            if (entries.Exists(item => item.Key.Equals(key))) continue;
            var slot = store.Find(entry);
            var fields = new GesValue[GesInternalStore.ConflictFields.Length];
            fields[0] = GesValue.GesInteger(request.Author);
            if (!ConflictText(GesSchemaValues.BaseValue(store.Type, operation.Base, operation.Field, operation.Index), out fields[1]) ||
                !ConflictText(PathValue(slot >= 0 ? store.Record(slot) : default, operation), out fields[2]) ||
                !ConflictText(PathValue(storage.StagedState(store, entry), operation), out fields[5]))
            {
                storage.Reject(GesTransactionReason.OwnerLimit);
                return;
            }

            fields[3] = GesValue.GesText(entryText);
            fields[4] = GesValue.GesText(path);
            fields[6] = GesValue.GesInteger(request.Transaction);
            entries.Add((key, fields));
        }

        // A type keeps at most its limit of parked conflicts, those of earlier requests included.
        foreach (var (operation, _) in conflicts)
        {
            var type = storage.Store(operation.TypeName)!.Type;
            var prefix = type.Name + ":";
            var held = 0;
            for (var slot = 0; slot < parked.Count; slot++)
                if (parked.Key(slot).Part.AsText().StartsWith(prefix, StringComparison.Ordinal)) held++;
            foreach (var (key, _) in entries)
                if (key.Part.AsText().StartsWith(prefix, StringComparison.Ordinal)) held++;
            if (held <= type.MaxConflicts) continue;
            storage.Reject(GesTransactionReason.OwnerLimit);
            return;
        }

        storage.Park(entries.Count);
        foreach (var (key, fields) in entries)
        {
            var row = storage.Upsert(parked, key);
            fields.CopyTo(storage.Fields(row));
        }
    }

    // The value of an operation's path in an entry state: the state, a field or one list element; Nothing when it is absent.
    private static GesValue PathValue(in GesValue state, GesChangeOperation operation)
    {
        if (state.IsNothing || operation.Field is not { } field) return state;
        var value = state.AsMap()?.Get(field) ?? default;
        if (operation.Index == 0) return value;
        if (value.ValueKind != GesBytecodeTypeKind.List) return default;
        var list = value.AsList();
        return operation.Index <= list.Length ? list[operation.Index - 1] : default;
    }

    // The printed text of a parked value, Nothing for an absent one; false when it prints longer than the host's limit.
    private bool ConflictText(in GesValue value, out GesValue text)
    {
        text = default;
        if (value.IsNothing || !GesDocumentFormatter.IsPrintable(in value, true)) return true;
        var printed = GesDocumentFormatter.Format(in value, ConflictFormat, true);
        if (System.Text.Encoding.UTF8.GetByteCount(printed) > Storage.ConflictTextLimit) return false;
        text = GesValue.GesText(printed);
        return true;
    }

    // One line, so a parked value's text does not depend on a layout.
    private static readonly GesDocumentFormat ConflictFormat = new() { LineWidth = int.MaxValue };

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
            [GesValue.GesInteger(request.Author), GesValue.GesInteger(request.Transaction), request.Key, GesValue.GesList(items)]);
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
        try { state = GesHandleStates.Resolve(binding, _changeResolveCall ??= new GesHandleResolveCall(), key, null, 0, ModelChecks); }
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
        Storage.RecordPendingKey(id);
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

    private void SettleChange(PendingChange change, GesTransactionReason reason, string? detail, int conflicts = 0)
    {
        Storage.Settle(change.Id, reason, detail, conflicts);
        // The participant applies the request itself, so the owner keeps no before-images of it; the window starts now.
        if (change.Sink is not null && change.Request is { } proposed && KeepsImages(proposed))
        {
            var now = _clock.ElapsedMicroseconds;
            var record = _compensationImages.Add(proposed.Author, proposed.Transaction, change.Id, reason == GesTransactionReason.None ? GesTransactionReason.NotCompensable : GesTransactionReason.NotFound, [], now);
            if (change.CompensationAnswered) record.Result = GesTransactionReason.NotCompensable;
            foreach (var (repeat, _) in change.Repeats ?? []) _compensationImages.Alias(repeat.Author, repeat.Transaction, change.Id, now);
        }

        if (reason == GesTransactionReason.None) _observer?.TransactionCommitted(change.Id, 0);
        else _observer?.TransactionRejected(change.Id, reason);
        change.Sink?.ChangeAnswered(change.Request!, new GesChangeAnswer(change.Id, reason, detail, conflicts));
        if (change.Repeats is { } repeats)
        {
            _waitingRepeats -= repeats.Count;
            change.Repeats = null;
            foreach (var (request, sink) in repeats) sink.ChangeAnswered(request, new GesChangeAnswer(change.Id, reason, detail, conflicts));
        }

        FireTransactionWatchers(change.Id, reason, conflicts);
    }

    // Settles a request this host sent, and the late requests a retry of it with the same key repeated.
    private void SettleSent(PendingChange change, GesTransactionReason reason, string? detail, int conflicts = 0)
    {
        SettleChange(change, reason, detail, conflicts);
        if (!change.Key.IsNothing && _lateChanges is { Count: > 0 }) SettleRetried(change, reason);
    }

    // Answers a repeated keyed request with its first result, or holds it until the pending first request settles; a held
    // repeat keeps the place in the queue its submission took, so later submissions find the queue full.
    private void AnswerRepeat(GesChangeRequest request, IGesChangeAnswerSink sink, long first)
    {
        if (Storage.Keys.Kept(first, out var reason, out var detail, out var conflicts))
        {
            sink.ChangeAnswered(request, new GesChangeAnswer(first, reason, detail, conflicts));
            return;
        }

        foreach (var change in _pendingChanges ?? [])
        {
            if (change.Id != first) continue;
            (change.Repeats ??= []).Add((request, sink));
            _waitingRepeats++;
            return;
        }

        // Unreachable: a pending owner key belongs to a proposed request.
        sink.ChangeAnswered(request, new GesChangeAnswer(0, GesTransactionReason.Unreachable, null));
    }

    // Answers the pending requests whose deadline passed with Unreachable.
    private void ExpireChanges()
    {
        if (_lateChanges is { Count: > 0 }) ExpireLateChanges();
        if (!HasPendingDeadline) return;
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
            // A routed request the owner may still apply is remembered for the compensation window.
            if (change.Route is not null && _compensationImages.Window > 0) RememberLate(change, now);
            SettleSent(change, GesTransactionReason.Unreachable, null);
        }
    }

    // Remembers a routed request the timeout settled, bounded like the owner's images: beyond the bound the oldest is
    // forgotten, and an awaited compensation of it fails as unreachable.
    private void RememberLate(PendingChange change, long now)
    {
        var late = _lateChanges ??= [];
        var bound = _compensationImages.MaxImages;
        while (bound > 0 && late.Count >= bound)
        {
            var oldest = late[0];
            RemoveLate(0);
            if (oldest.Compensating) _observer?.CompensationFailed(oldest.Id, 0, GesTransactionReason.Unreachable);
        }

        late.Add(new LateChange(change.Id, change.Route!, change.TypeName!, change.Key, SaturatingAdd(now, _compensationImages.Window)));
    }

    // Forgets the late requests whose window passed, and reports the compensations the owner did not answer in time.
    private void ExpireLateChanges()
    {
        var now = _clock.ElapsedMicroseconds;
        var late = _lateChanges!;
        for (var index = 0; index < late.Count;)
        {
            var change = late[index];
            if (change.Deadline > now)
            {
                index++;
                continue;
            }

            RemoveLate(index);
            if (change.Compensating) _observer?.CompensationFailed(change.Id, 0, GesTransactionReason.Unreachable);
        }
    }

    // A reset answers every queued and pending request with Unreachable.
    private void AbandonChanges()
    {
        if (_changeWork is { Count: > 0 } work)
        {
            var items = work.ToArray();
            work.Clear();
            foreach (var item in items)
            {
                if (item.Compensation is { } compensation) item.CompensationSink!.CompensationAnswered(compensation, GesTransactionReason.Unreachable);
                else item.Sink!.ChangeAnswered(item.Request!, new GesChangeAnswer(0, GesTransactionReason.Unreachable, null));
            }
        }

        _compensationImages.Clear();
        if (_lateChanges is { Count: > 0 } late)
        {
            var changes = late.ToArray();
            late.Clear();
            _compensationDeadlines = 0;
            foreach (var change in changes)
                if (change.Compensating) _observer?.CompensationFailed(change.Id, 0, GesTransactionReason.Unreachable);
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

        // The route and type of a request this host sent, which a late acceptance compensates through.
        internal IGesChangeRoute? Route { get; init; }
        internal string? TypeName { get; init; }

        // The idempotency key of a request this host sent, Nothing without one.
        internal GesValue Key { get; init; } = GesValue.GesNothing();

        // The repeated keyed requests that wait for this one's answer.
        internal List<(GesChangeRequest Request, IGesChangeAnswerSink Sink)>? Repeats { get; set; }

        // Whether a compensation of this proposed request was already answered as not compensable, which its record keeps.
        internal bool CompensationAnswered { get; set; }
    }

    // One queued owner work item: a change request or a compensation.
    private readonly record struct ChangeWork(GesChangeRequest? Request, IGesChangeAnswerSink? Sink, GesCompensationRequest? Compensation, IGesCompensationSink? CompensationSink);

    // A routed request settled as unreachable, remembered for the compensation window; Compensating once its late acceptance
    // was compensated and the owner's answer is awaited until Deadline.
    private sealed class LateChange(long id, IGesChangeRoute route, string typeName, GesValue key, long deadline)
    {
        internal long Id { get; } = id;
        internal IGesChangeRoute Route { get; } = route;
        internal string TypeName { get; } = typeName;
        internal GesValue Key { get; } = key;

        // Whether the owner applied it late while a retry with its key was pending, whose answer decides its compensation.
        internal bool Applied { get; set; }
        internal long Deadline { get; set; } = deadline;
        internal bool Compensating { get; set; }

        // Whether the awaited compensation has a timeout and counts in _compensationDeadlines.
        internal bool Timed { get; set; }
    }
}
