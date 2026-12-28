// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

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

    // The checks of a request (specs/HostRuntime.md#change-checks) over the host's storage, which GesChangeCheck shares.
    private GesChangeChecker? _changeChecker;

    private GesChangeChecker ChangeChecker => _changeChecker ??= new GesChangeChecker(Storage, HandleResolvers, ModelChecks, false);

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
        if (reason is < GesTransactionReason.None or > GesTransactionReason.FailedValue) throw new ArgumentException($"The reason {reason} is not defined.", nameof(reason));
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
    /// <exception cref="ArgumentException">An issue of the decision names an operation the pending request does not have.</exception>
    public bool AnswerChangeRequest(long transactionId, GesChangeDecision decision)
    {
        if (decision is null) throw new ArgumentNullException(nameof(decision));
        if (_pendingChanges is not { } pending) return false;
        for (var index = 0; index < pending.Count; index++)
        {
            if (pending[index].Id != transactionId || pending[index].Sink is null) continue;
            var change = pending[index];
            if (!GesChangeIssue.Fit(decision.Issues, change.Request!.Operations.Count))
                throw new ArgumentException("An issue names an operation the request does not have.", nameof(decision));
            pending.RemoveAt(index);
            _operationDepth++;
            try { SettleChange(change, decision.Reason, decision.Detail, 0, GesLoggedIssues.Of(decision.Issues, change.Request.Operations)); }
            finally { _operationDepth--; }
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
    /// <param name="issues">
    /// The issues of a rejection in strictly ascending operation order, from <see cref="GesChangeAnswer.Issues"/>
    /// (specs/HostRuntime.md#answer-issues); the log keeps them with the entry and path of each operation the block sent. An
    /// issue that names an operation the block did not send is left out.
    /// </param>
    /// <returns>Whether the transaction was pending; an expired, settled or unknown one is not.</returns>
    /// <remarks>The deferred sends that wait for the transaction fire now; the route may also answer during its send.</remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="reason"/> is undefined, <paramref name="detail"/> is no tag name or comes with an application,
    /// <paramref name="conflicts"/> is negative or comes with another reason than <see cref="GesTransactionReason.Conflict"/>,
    /// or <paramref name="issues"/> come with an application or are not in strictly ascending operation order.
    /// </exception>
    public bool ReceiveChangeAnswer(long transactionId, GesTransactionReason reason, string? detail = null, int conflicts = 0, IReadOnlyList<GesChangeIssue>? issues = null)
    {
        if (!GesTransactionLog.AnswersChange(reason)) throw new ArgumentException($"The reason {reason} is not defined.", nameof(reason));
        if (detail is not null && (reason == GesTransactionReason.None || !GesText.IsTagName(detail)))
            throw new ArgumentException($"'{detail}' is no detail of this answer.", nameof(detail));
        if (conflicts < 0 || (conflicts > 0 && reason != GesTransactionReason.Conflict))
            throw new ArgumentException($"{conflicts} conflicts do not fit this answer.", nameof(conflicts));
        var named = GesChangeIssue.Copy(issues, nameof(issues));
        if (named.Length > 0 && reason == GesTransactionReason.None) throw new ArgumentException("An applied answer has no issues.", nameof(issues));
        if (_pendingChanges is not { } pending) return false;
        for (var index = 0; index < pending.Count; index++)
        {
            if (pending[index].Id != transactionId || pending[index].Sink is not null) continue;
            var change = pending[index];
            pending.RemoveAt(index);
            _operationDepth++;
            try { SettleSent(change, reason, detail, conflicts, named.Length == 0 ? null : GesLoggedIssues.Of(named, change.Operations!)); }
            finally { _operationDepth--; }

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
        if (_holds)
        {
            HoldChange();
            return;
        }

        var storage = Storage;
        var (id, routed, key) = storage.PendingSend!.Value;
        try { SendChange(id, routed, key, storage.Operations, Copy(storage.Operations), storage.Overwrite); }
        finally { storage.ClearRoutedSend(); }
    }

    // `kept` is a copy the pending transaction may keep; the route borrows `operations`.
    private void SendChange(long id, GesRoutedType routed, GesValue key, IReadOnlyList<GesChangeOperation> operations, GesChangeOperation[] kept, bool overwrite)
    {
        var change = new PendingChange(id, null, null, _changeTimeout > 0 ? SaturatingAdd(Now, _changeTimeout) : long.MaxValue)
        {
            Route = routed.Route,
            TypeName = routed.Type.Name,
            Key = key,
            Operations = kept,
        };
        (_pendingChanges ??= []).Add(change);
        try { routed.Route.Send(id, key, operations, overwrite); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception)
        {
            if (_pendingChanges.Remove(change)) SettleSent(change, GesTransactionReason.Unreachable, null);
        }
    }

    internal void SetChangeHandling(Dictionary<string, IGesChangeValidator>? validators, Dictionary<string, IGesChangeParticipant>? participants, long timeout, long compensationWindow)
    {
        _changeValidators = validators;
        _changeParticipants = participants;
        _changeTimeout = timeout;
        _compensationImages.Window = compensationWindow;
        _compensationImages.MaxImages = _limits.MaxCompensationImages;
    }

    // Decides the oldest submitted request or compensation. A fatal error on the way reaches the caller of the pump and leaves
    // neither an open block nor staged entries behind.
    private void ProcessNextChange()
    {
        var work = _changeWork!.Dequeue();
        try
        {
            if (work.Compensation is { } compensation)
            {
                var answer = Compensate(compensation);
                work.CompensationSink!.CompensationAnswered(compensation, answer);
                return;
            }

            ProcessChangeRequest(work.Request!, work.Sink!);
        }
        catch
        {
            Storage.Discard();
            _changeScratch?.Clear();
            throw;
        }
    }

    // Whether the key of a party's request already has a first result here, settled or pending, which a repeat receives.
    internal bool KnowsKey(int author, GesValue key)
        => author > 0 && GesIdempotencyKeys.KeyOf(author, key) is { } known && Storage.Keys.Find(known) != 0;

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

        storage.SetOrigin(GesStorageCommitKind.ChangeRequest, request.Author);

        // A request without the right to its changes or against another session's lease reached the host only as a repeat of a key that is free by now.
        if (request.Refused is { } refused && !storage.Rejected)
        {
            storage.Reject(request.RefusedReason);
            foreach (var issue in refused) storage.AddIssue(request.Operations, issue);
        }

        var checker = ChangeChecker;
        checker.Route(request, _changeParticipants);
        if (_leases is not null && !storage.Rejected) CheckLeases(request);
        if (!storage.Rejected) Validate(request);
        if (!storage.Rejected) checker.Check(request);
        if (checker.Conflicts.Count > 0)
        {
            Park(request, checker);
            checker.Conflicts.Clear();
        }

        // A parked request runs no handler: its commit writes only its `@Conflict` entries.
        GesCompensationImages.Image[]? images = null;
        if (!storage.Rejected && storage.Parked == 0 && checker.CheckProposal(request))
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

            if (!storage.Rejected && KeepsImages(request))
            {
                // Undoing the request restores the entries its removals of roots take along, which no check above heard of.
                storage.Cascade();
                changes.Clear();
                storage.CollectChanges(changes);
                images = CaptureImages(request, changes);
            }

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

        sink.ChangeAnswered(request, new GesChangeAnswer(id, reason, storage.Log.Detail(id), storage.Log.Conflicts(id), storage.Log.Issues(id)));
    }

    // Parks a request's conflicts: one `@Conflict` entry per conflicting base path, keyed by the owner's transaction id of the
    // request, which its commit writes instead of the request's changes. A type over its conflict limit or a value that
    // prints longer than the host's limit rejects the request with #ownerLimit. The parked conflicts are the request's issues.
    private void Park(GesChangeRequest request, GesChangeChecker checker)
    {
        var conflicts = checker.Conflicts;
        var storage = Storage;
        var parked = storage.Conflicts;
        var root = GesValue.GesInteger(storage.Log.LastId + 1);
        var entries = new List<(GesHandle Key, GesValue[] Fields)>(conflicts.Count);
        foreach (var (_, operation, _) in conflicts)
        {
            var store = storage.Store(operation.TypeName)!;
            var entry = operation.Entry!;
            var entryText = GesHandle.FromWire(entry.TypeName, entry.Id, default, entry.Part, entry.IsKeyed).ToString();
            var target = operation.Target.BasePath;
            var path = target.Text ?? string.Empty;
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
            if (!ConflictText(GesSchemaValues.BaseValue(store.Type, operation.Base, target), out fields[1]) ||
                !ConflictText(GesStatePlaces.Read(store.Type.Resolved.State!, slot >= 0 ? store.Record(slot) : default, target), out fields[2]) ||
                !ConflictText(GesStatePlaces.Read(store.Type.Resolved.State!, storage.StagedState(store, entry), target), out fields[5]))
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
        foreach (var (_, operation, _) in conflicts)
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

        checker.AddConflictIssues(request);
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

            if (decision is null || !GesChangeIssue.Fit(decision.Issues, operations.Count)) Storage.Reject(GesTransactionReason.Undecided);
            else if (!decision.Accepted)
            {
                Storage.Reject(decision.Reason, decision.Detail);
                foreach (var issue in decision.Issues) Storage.AddIssue(operations, issue);
            }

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

                    var (reason, detail, issues) = DecideChangeRequest(instance.LinkedProgram, entryAddress, requestValue, operations, name);
                    if (reason == GesTransactionReason.None) continue;
                    Storage.Reject(reason, detail);
                    foreach (var issue in issues) Storage.AddIssue(operations, issue);
                    return;
                }
            }
        }
    }

    // Runs one handler; `accept` returns true, `reject` false and `reject #detail` the tag, and with issues that `refuse` collected
    // both return the issues followed by the detail (specs/Bytecode.md#entry-tables).
    private (GesTransactionReason Reason, string? Detail, IReadOnlyList<GesChangeIssue> Issues) DecideChangeRequest(GesLinkedProgram program, ushort entryAddress, GesValue requestValue,
        IReadOnlyList<GesChangeOperation> operations, string typeName)
    {
        var context = _context;
        var boundary = context.BeginHandler();
        bool finished;
        GesValue result;
        try { finished = _vm!.Construct(program, entryAddress, [requestValue], context, out result, out _); }
        finally { context.EndRandomBoundary(boundary); }

        if (!finished) return (GesTransactionReason.Undecided, null, GesChangeIssue.Empty);
        return result.Kind switch
        {
            GesBytecodeTypeKind.Boolean => result.IsTrue ? (GesTransactionReason.None, null, GesChangeIssue.Empty) : (GesTransactionReason.Refused, null, GesChangeIssue.Empty),
            GesBytecodeTypeKind.Tag => (GesTransactionReason.Refused, result.AsText(), GesChangeIssue.Empty),
            GesBytecodeTypeKind.List => RefusedAtPlaces(result.AsList(), operations, typeName),
            _ => (GesTransactionReason.Undecided, null, GesChangeIssue.Empty),
        };
    }

    // The issues a handler collected, each `[entry, template, detail, index…]`, then the detail: mapped to the operations they
    // concern (specs/HostRuntime.md#issues-at-places). An entry that is no handle of the handler's type an operation is on, an
    // index that is no integer from 1 to 2³¹−1 or any other shape decides nothing.
    private static (GesTransactionReason Reason, string? Detail, IReadOnlyList<GesChangeIssue> Issues) RefusedAtPlaces(GesValueSlice items, IReadOnlyList<GesChangeOperation> operations,
        string typeName)
    {
        var undecided = (GesTransactionReason.Undecided, (string?)null, GesChangeIssue.Empty);
        if (items.Length < 2 || !TagOrNothing(items[items.Length - 1], out var detail)) return undecided;
        var details = new string?[operations.Count];
        var named = new bool[operations.Count];
        Span<int> indexes = stackalloc int[GesChangePath.MaxParts];
        for (var position = 0; position < items.Length - 1; position++)
        {
            var issue = items[position].AsList();
            if (items[position].Kind != GesBytecodeTypeKind.List || issue.Length < 3) return undecided;
            var entryValue = issue[0];
            var entry = entryValue.Kind == GesBytecodeTypeKind.Handle ? entryValue.Handle
                : entryValue.CustomTypeName == "Change" ? entryValue["entry"].Handle : null;
            if (entry is null || !string.Equals(entry.TypeName, typeName, StringComparison.Ordinal) || !TagOrNothing(issue[2], out var issueDetail)) return undecided;
            GesChangePath template = default;
            var count = 0;
            if (issue[1].Kind == GesBytecodeTypeKind.Text)
            {
                if (GesChangePath.ParseTemplate(issue[1].AsText(), out count) is not { } parsed) return undecided;
                template = parsed;
            }
            else if (!issue[1].IsNothing) return undecided;

            if (issue.Length != 3 + count) return undecided;
            for (var index = 0; index < count; index++)
            {
                ref readonly var value = ref issue[3 + index];
                if (value.Kind != GesBytecodeTypeKind.Integer || value.Unit != GesQuantityUnit.UnitNone || value.IntegerValue < 1 || value.IntegerValue > int.MaxValue) return undecided;
                indexes[index] = (int)value.IntegerValue;
            }

            var place = count == 0 ? template : template.With(indexes.Slice(0, count));
            if (!GesChangePlaces.Map(operations, entry, place, issueDetail, details, named)) return undecided;
        }

        return (GesTransactionReason.Refused, detail, GesChangePlaces.Issues(details, named));
    }

    private static bool TagOrNothing(in GesValue value, out string? tag)
    {
        tag = value.Kind == GesBytecodeTypeKind.Tag ? value.AsText() : null;
        return value.IsNothing || tag is not null;
    }

    // The fields of `:ChangeRequest` and `:Change` in canonical order.
    private static readonly string[] ChangeRequestFields = ["author", "changes", "key", "transaction"];
    private static readonly string[] ChangeFields = ["current", "entry", "fields", "proposed"];

    // The handler's `request`: the changes of one type, in the key order of their handles. Their states read as a script reads a
    // committed state, with the computed fields of every schema they reach (specs/Language.md#change-requests).
    private GesValue ChangeRequestValue(GesChangeRequest request, string typeName, List<(GesHandle Entry, GesValue Current, GesValue Proposed)> changes)
    {
        var computing = Storage.Store(typeName) is { HasComputed: true } store ? store : null;
        var own = new List<(GesHandle Entry, GesValue Current, GesValue Proposed)>();
        foreach (var change in changes)
            if (string.Equals(change.Entry.TypeName, typeName, StringComparison.Ordinal)) own.Add(change);
        own.Sort(static (left, right) => left.Entry.CompareTo(right.Entry));
        var items = new GesValue[own.Count];
        for (var index = 0; index < items.Length; index++)
        {
            var (entry, current, proposed) = own[index];
            var paths = GesChangeChecker.ChangedFields(request, entry);
            var fields = new GesValue[paths.Count];
            for (var field = 0; field < fields.Length; field++) fields[field] = GesValue.GesText(paths[field]);
            if (computing is not null) Storage.ReadStates(computing, entry, ref current, ref proposed);
            items[index].SetRecord("Change", new GesValueMap(ChangeFields, [current, GesValue.GesHandle(entry), GesValue.GesList(fields), proposed]));
        }

        var value = new GesValue();
        value.SetRecord("ChangeRequest", new GesValueMap(ChangeRequestFields, [GesValue.GesInteger(request.Author), GesValue.GesList(items), request.Key, GesValue.GesInteger(request.Transaction)]));
        return value;
    }

    // Logs the checked request as pending and asks the participant, which may decide now or later.
    private void Propose(GesChangeRequest request, IGesChangeAnswerSink sink, IGesChangeParticipant participant, List<(GesHandle Entry, GesValue Current, GesValue Proposed)> staged)
    {
        var entries = new GesChangeEntry[staged.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var (entry, current, proposed) = staged[index];
            entries[index] = new GesChangeEntry(entry, current, proposed, GesChangeChecker.ChangedFields(request, entry));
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
        // A decision whose issue names an operation the request does not have decides nothing.
        if (!GesChangeIssue.Fit(decision.Issues, request.Operations.Count)) decision = GesChangeDecision.Undecided;
        SettleChange(change, decision.Reason, decision.Detail, 0, GesLoggedIssues.Of(decision.Issues, request.Operations));
    }

    private static GesChangeOperation[] Copy(IReadOnlyList<GesChangeOperation> operations)
    {
        var copy = new GesChangeOperation[operations.Count];
        for (var index = 0; index < copy.Length; index++) copy[index] = operations[index];
        return copy;
    }

    private static long SaturatingAdd(long left, long right) => right > long.MaxValue - left ? long.MaxValue : left + right;

    private void SettleChange(PendingChange change, GesTransactionReason reason, string? detail, int conflicts = 0, GesLoggedIssues? issues = null)
    {
        Storage.Settle(change.Id, reason, detail, conflicts, issues);
        var named = issues?.Issues;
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
        change.Sink?.ChangeAnswered(change.Request!, new GesChangeAnswer(change.Id, reason, detail, conflicts, named));
        if (change.Repeats is { } repeats)
        {
            _waitingRepeats -= repeats.Count;
            change.Repeats = null;
            foreach (var (request, sink) in repeats) sink.ChangeAnswered(request, new GesChangeAnswer(change.Id, reason, detail, conflicts, named));
        }

        FireTransactionWatchers(change.Id, reason, conflicts);
    }

    // Settles a request this host sent, and the late requests a retry of it with the same key repeated.
    private void SettleSent(PendingChange change, GesTransactionReason reason, string? detail, int conflicts = 0, GesLoggedIssues? issues = null)
    {
        SettleChange(change, reason, detail, conflicts, issues);
        if (!change.Key.IsNothing && _lateChanges is { Count: > 0 }) SettleRetried(change, reason);
    }

    // Answers a repeated keyed request with its first result, or holds it until the pending first request settles; a held
    // repeat keeps the place in the queue its submission took, so later submissions find the queue full.
    private void AnswerRepeat(GesChangeRequest request, IGesChangeAnswerSink sink, long first)
    {
        if (Storage.Keys.Kept(first, out var reason, out var detail, out var conflicts, out var issues))
        {
            sink.ChangeAnswered(request, new GesChangeAnswer(first, reason, detail, conflicts, issues?.Issues));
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

        // The operations of a request this host sent, which map the issues of the owner's answer to entries and paths.
        internal GesChangeOperation[]? Operations { get; init; }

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
