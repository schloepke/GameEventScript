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
    // The deferred sends that still watch, in setup order (specs/HostRuntime.md#deferred-sends).
    private List<GesWatcher>? _watchers;

    // The watchers of the current commit, copied because firing may end some; reused so a commit does not allocate.
    private readonly List<GesWatcher> _firingWatchers = [];
    // Named deferred sends, keyed like named timers; a name names either a timer or a deferred send.
    private Dictionary<(long Instance, object Name), GesWatcher>? _namedWatchers;

    private int WatchingCount => _watchers?.Count ?? 0;

    private int NamedCount => (_timers?.Count ?? 0) + (_namedWatchers?.Count ?? 0);

    internal bool WatchFromContext(GameEventScriptMessage message, bool publish, GesWatchCondition condition, bool every, object? name, GesHandle? key, string typeName, int boundIndex)
    {
        if (publish) RejectInternal(message);
        if (_random.HasActiveScopeFault || _activeHandler?.Instance is not { } sender) return false;
        var outcome = condition >= GesWatchCondition.Success;
        var transaction = string.Equals(typeName, GesHandleType.TransactionTypeName, StringComparison.Ordinal);
        if (outcome != transaction || transaction && key is null || every && (outcome || name is null)) return false;
        var store = transaction ? null : Storage.Store(typeName);
        // A type the host does not own never fires, so its watch reports false and registers nothing.
        if (!transaction && store is null) return false;
        var mode = transaction ? GesWatchMode.Transaction
            : key is null ? GesWatchMode.Store
            : store!.Type.Part is not null && !key.HasPart ? GesWatchMode.Parts
            : GesWatchMode.Entry;

        // What already holds: a transaction's outcome, an absent entry's removal, a present entry's creation.
        var holds = false;
        if (transaction)
        {
            if (key!.Id.ValueKind != GesBytecodeTypeKind.Integer) return false;
            // A pending transaction waits for its owner's answer; a settled one fires at once or never.
            if (Storage.Log.Outcome(key.Id.AsInteger()) is { } reason)
            {
                holds = OutcomeHolds(condition, reason, Storage.Log.Conflicts(key.Id.AsInteger()));
                if (!holds) return false;
            }
            else if (!Storage.Log.IsPending(key.Id.AsInteger())) return false;
        }
        else if (mode == GesWatchMode.Entry)
        {
            // A native source is asked like a read of the handler; an entry it hides holds neither condition yet.
            bool? present = store!.Source is null ? store.Find(key!) >= 0 : _vm?.SourceHolds(key!);
            holds = present is { } known && (condition == GesWatchCondition.Removal ? !known : condition == GesWatchCondition.Creation && known);
        }

        var nameKey = name is null ? default : (sender.RegistrationId, name);
        GesNamedTimer? oldTimer = null;
        GesWatcher? oldWatcher = null;
        if (name is not null)
        {
            if (_timers?.TryGetValue(nameKey, out var timer) == true) oldTimer = timer;
            if (_namedWatchers?.TryGetValue(nameKey, out var watcher) == true) oldWatcher = watcher;
            if (oldTimer is null && oldWatcher is null && _limits.MaxNamedTimers > 0 && NamedCount >= _limits.MaxNamedTimers)
            {
                _context.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxNamedTimers), "Named timer limit reached.", _limits.MaxNamedTimers);
                return false;
            }
        }

        // A replaced send that still waits gives its slot to the new one.
        var freesSlot = oldTimer is { State: GesNamedTimerState.Delayed or GesNamedTimerState.Runnable } || oldWatcher is { Watching: true };
        if (!freesSlot && IsMessageQueueFull)
        {
            _context.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxQueuedMessages), "Deferred send queue limit reached.", _limits.MaxQueuedMessages);
            return false;
        }

        if (oldTimer is not null) RemoveTimer(oldTimer, report: true);
        if (oldWatcher is not null) RemoveWatcher(oldWatcher, report: true);
        var added = new GesWatcher(sender, name, publish, message, _initializationInstance, condition, every, mode, typeName, key, boundIndex, store)
        {
            Watching = true
        };
        if (name is not null)
        {
            added.Registered = true;
            (_namedWatchers ??= new())[nameKey] = added;
        }

        (_watchers ??= new()).Add(added);
        if (store is not null)
        {
            store.Watchers++;
            NotifyWatches(store);
        }

        if (publish)
        {
            _stepPublishedMessages++;
            if (_initializationInstance is not null) _initializationPublishes++;
        }
        else
        {
            _stepEmittedMessages++;
            if (_initializationInstance is not null) _initializationEmits++;
        }

        if (holds) Fire(added, key!, condition == GesWatchCondition.Removal);

        return true;
    }

    // Fires the deferred sends that watch the entries the latest commit changed: sends in setup order, entries in key order.
    internal void FireStoreWatchers()
    {
        var events = Storage.Events;
        if (_watchers is not { Count: > 0 } watchers)
        {
            events.Clear();
            return;
        }

        if (events.Count > 1) events.Sort(static (left, right) => left.Key.CompareTo(right.Key));
        var snapshot = _firingWatchers;
        snapshot.Clear();
        snapshot.AddRange(watchers);
        foreach (var watcher in snapshot)
        {
            if (watcher.Store is not { } store) continue;
            for (var index = 0; index < events.Count && watcher.Watching; index++)
            {
                var change = events[index];
                if (!ReferenceEquals(change.Store, store) || !Matches(watcher, change.Key)) continue;
                var removal = change.Kind == GesStoreEventKind.Remove;
                var fires = watcher.Condition switch
                {
                    GesWatchCondition.Change => !removal,
                    GesWatchCondition.Creation => change.Kind == GesStoreEventKind.Insert,
                    _ => removal
                };
                // Watching one entry, `every change` ends with the entry; `every removal` fires once more and ends.
                if (fires) Fire(watcher, change.Key, removal);
                else if (removal && watcher.Every && watcher.Mode == GesWatchMode.Entry && watcher.Condition == GesWatchCondition.Change) EndWatching(watcher);
            }
        }

        snapshot.Clear();
        events.Clear();
    }

    // A parked transaction is a failure with conflicts (specs/Language.md#parked-conflicts).
    private static bool OutcomeHolds(GesWatchCondition condition, GesTransactionReason reason, int conflicts) => condition switch
    {
        GesWatchCondition.Success => reason == GesTransactionReason.None,
        GesWatchCondition.Failure => reason != GesTransactionReason.None,
        GesWatchCondition.Conflict => reason == GesTransactionReason.Conflict && conflicts > 0,
        GesWatchCondition.Result => true,
        _ => false
    };

    // Fires or ends the deferred sends that wait for a pending transaction the owner settled, in setup order.
    private void FireTransactionWatchers(long id, GesTransactionReason reason, int conflicts)
    {
        if (_watchers is not { Count: > 0 } watchers) return;
        var snapshot = _firingWatchers;
        snapshot.Clear();
        foreach (var watcher in watchers)
            if (watcher.Mode == GesWatchMode.Transaction && watcher.Key!.Id.AsInteger() == id) snapshot.Add(watcher);
        foreach (var watcher in snapshot)
        {
            if (!watcher.Watching) continue;
            if (OutcomeHolds(watcher.Condition, reason, conflicts)) Fire(watcher, watcher.Key!, false);
            else EndWatching(watcher);
        }

        snapshot.Clear();
    }

    private static bool Matches(GesWatcher watcher, GesHandle key) => watcher.Mode switch
    {
        GesWatchMode.Store => true,
        GesWatchMode.Parts => key.HasPart && GesHandle.KeyEquals(key.Id, watcher.Key!.Id),
        _ => key.CompareTo(watcher.Key!) == 0
    };

    // Queues one firing for the entry that met the condition, unless one for that entry still waits.
    private void Fire(GesWatcher watcher, GesHandle key, bool removal)
    {
        foreach (var pending in watcher.Pending)
            if (pending.Key.CompareTo(key) == 0)
            {
                EndAfterFiring(watcher, removal);
                return;
            }

        var message = watcher.Message;
        if (watcher.BoundIndex >= 0)
        {
            var arguments = message.Arguments;
            var values = new GesValue[arguments.Count];
            for (var index = 0; index < values.Length; index++) values[index] = arguments[index];
            values[watcher.BoundIndex] = GesValue.GesHandle(key);
            message = GameEventScriptMessage.CreatePrecomputed(message.Name, GesMessageArguments.CreatePrecomputed(arguments.SignatureLabels, values), message.SignatureId, message.Tags);
            if (watcher.Publish && Storage.IsInternal(key.TypeName))
            {
                // A publication would carry an internal handle out of the host: the firing is dropped and reported.
                RecordRuntimeError(CreateRuntimeDiagnostic(GesDiagnosticCodes.RuntimeInternalHandleOutbound,
                    $"{message.Name} holds a handle of an internal type, which never leaves the host.", message.Name));
                EndAfterFiring(watcher, removal);
                return;
            }
        }

        // The firing takes the slot the watching send held; a send that goes on watching needs one more.
        if (watcher.Every && !(removal && watcher.Mode == GesWatchMode.Entry) && PendingMessageCount + WatchingCount + _waitingRepeats >= _limits.MaxQueuedMessages && _limits.MaxQueuedMessages > 0)
        {
            EndWatching(watcher);
            _context.RecordRuntimeLimitReached(nameof(GesRuntimeLimits.MaxQueuedMessages),
                $"Message queue limit reached. Dropped '{message.Name}'.", _limits.MaxQueuedMessages);
            return;
        }

        var exact = Get(_exact, message.SignatureId);
        var names = Get(_byName, message.Name);
        if (!HasMatch(message, exact, names) && !GesSystemEndpoints.IsUndeliverableName(message.Name))
        {
            exact = Get(_exact, GesSystemEndpoints.UndeliverableSignatureId);
            names = Get(_byName, GesSystemEndpoints.UndeliverableName);
        }

        var id = ++_lastSendId;
        var firing = new GesPendingMessage(message, exact, names, id, initializationOutput: watcher.Owner, watcher: watcher);
        var localAccepted = firing.HasRecipients();
        EndAfterFiring(watcher, removal);
        if (localAccepted)
        {
            _queue.Enqueue(firing);
            watcher.Pending.Add((key, id));
            _idleSinceMicroseconds = null;
            if (!watcher.Publish) _observer?.MessageEmitted(message, id, false);
        }
        else if (!watcher.Watching) UnregisterWatcher(watcher);

        if (!watcher.Publish) return;
        var attempted = _publishSink is not null;
        var accepted = false;
        if (attempted)
        {
            try { accepted = _publishSink!.Publish(message); }
            catch (Exception exception)
            {
                _observer?.RuntimeError(CreateRuntimeDiagnostic(GesDiagnosticCodes.RuntimePublishSinkFailure, "Publish sink failed.", GesRuntimeExceptionText.Describe(exception)));
            }
        }

        _observer?.MessagePublished(message, id, new(localAccepted, attempted, accepted));
    }

    // A send without `every` is done once it fired; one watching an entry also ends with the entry's removal.
    private void EndAfterFiring(GesWatcher watcher, bool removal)
    {
        if (!watcher.Every || removal && watcher.Mode == GesWatchMode.Entry) EndWatching(watcher);
    }

    // Stops watching; the name stays registered while a firing waits, so that `cancel` can still take it back.
    private void EndWatching(GesWatcher watcher)
    {
        if (!watcher.Watching) return;
        watcher.Watching = false;
        _watchers!.Remove(watcher);
        if (watcher.Store is { } store)
        {
            store.Watchers--;
            NotifyWatches(store);
        }

        if (watcher.Pending.Count == 0) UnregisterWatcher(watcher);
    }

    // Ends a send and removes its waiting firings.
    private void RemoveWatcher(GesWatcher watcher, bool report)
    {
        EndWatching(watcher);
        UnregisterWatcher(watcher);
        foreach (var pending in watcher.Pending)
            if (_queue.Remove(pending.Id) && report) _observer?.MessageDiscarded(pending.Id);
        watcher.Pending.Clear();
    }

    private void UnregisterWatcher(GesWatcher watcher)
    {
        if (!watcher.Registered) return;
        watcher.Registered = false;
        _namedWatchers!.Remove((watcher.Instance.RegistrationId, watcher.Name!));
    }

    // A firing leaves the waiting list when its dispatch starts; the last one of a send that no longer watches frees the name.
    private void StartWatchDispatch(GesWatcher watcher, long id)
    {
        var pending = watcher.Pending;
        for (var index = 0; index < pending.Count; index++)
            if (pending[index].Id == id)
            {
                pending.RemoveAt(index);
                break;
            }

        if (!watcher.Watching && pending.Count == 0) UnregisterWatcher(watcher);
    }

    // The deferred sends a cancel takes: one name, every named send, or with mode 2 also the unnamed ones of the instance.
    private void CollectWatchers(int mode, object? name, GesProgramInstance sender, List<GesWatcher> into)
    {
        if (mode == 0)
        {
            if (name is not null && _namedWatchers?.TryGetValue((sender.RegistrationId, name), out var watcher) == true) into.Add(watcher);
            return;
        }

        if (_namedWatchers is { Count: > 0 })
            foreach (var watcher in _namedWatchers.Values)
                if (ReferenceEquals(watcher.Instance, sender)) into.Add(watcher);
        if (mode == 2 && _watchers is { Count: > 0 })
            foreach (var watcher in _watchers)
                if (watcher.Name is null && ReferenceEquals(watcher.Instance, sender)) into.Add(watcher);
    }

    // A detached instance's sends stop watching and lose their names; firings already queued keep their delivery.
    private void DetachWatchers(GesProgramInstance instance)
    {
        if (_watchers is { Count: > 0 } watchers)
            foreach (var watcher in watchers.ToArray())
                if (ReferenceEquals(watcher.Instance, instance)) EndWatching(watcher);
        if (_namedWatchers is not { Count: > 0 } named) return;
        List<GesWatcher>? ended = null;
        foreach (var watcher in named.Values)
            if (ReferenceEquals(watcher.Instance, instance)) (ended ??= new()).Add(watcher);
        if (ended is not null) foreach (var watcher in ended) UnregisterWatcher(watcher);
    }

    private void ClearWatchers()
    {
        if (_watchers is not null)
        {
            foreach (var watcher in _watchers)
            {
                watcher.Watching = false;
                if (watcher.Store is not { Watchers: > 0 } store) continue;
                store.Watchers = 0;
                NotifyWatches(store);
            }

            _watchers.Clear();
        }

        if (_namedWatchers is not null)
        {
            foreach (var watcher in _namedWatchers.Values) watcher.Registered = false;
            _namedWatchers.Clear();
        }

        Storage.Events.Clear();
    }
}
