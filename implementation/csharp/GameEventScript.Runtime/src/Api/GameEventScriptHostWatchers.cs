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
        if (HasScopeFault || Sender is not { } sender) return false;
        var outcome = condition >= GesWatchCondition.Success;
        var transaction = string.Equals(typeName, GesHandleType.TransactionTypeName, StringComparison.Ordinal);
        if (outcome != transaction || transaction && key is null || every && (outcome || name is null)) return false;
        var projection = key?.Projection ?? "";
        var givenName = typeName;
        // The store form names a projection as `X(:P)`.
        if (!transaction && key is null && !SplitView(typeName, out typeName, out projection)) return false;

        var store = transaction ? null : Storage.Store(typeName);
        // A type the host neither owns nor caches through a route never fires, so its watch reports false and registers nothing.
        var cached = !transaction && store is null ? Storage.Routed(typeName) : null;
        if (!transaction && store is null && cached is null) return false;
        var type = store?.Type ?? cached?.Type;
        var mode = transaction ? GesWatchMode.Transaction
            : key is null ? GesWatchMode.Store
            : type!.Part is not null && !key.HasPart ? GesWatchMode.Parts
            : GesWatchMode.Entry;
        // A cached type fires only from the owner's pushes, so the host must hold a subscription that covers the watch
        // (specs/HostRuntime.md#subscriptions).
        string? shared = null;
        if (cached is not null)
        {
            // With several views the watch is of the view its projection reads, and only this view's changes fire it.
            if (HasViews(cached) && (shared = ReadView(cached, projection)) is null) return false;
            if (!SubscriptionCovers(cached, mode, key, shared) && !(_holds && HeldSubscriptionCovers(cached, mode, key, shared)) && !RouteSubscribesStore(cached.Route, typeName, shared ?? "")) return false;
        }

        // Only a filtered projection changes what fires; an unfiltered one sees every entry.
        GesSchema? view = null;
        if (projection.Length > 0)
        {
            if (transaction || mode == GesWatchMode.Parts || type!.FindProjection(projection) is not { } found) return false;
            if (found.Declaration.IsFiltered) view = found;
        }

        SortedSet<GesHandle>? members = null;
        var member = false;
        if (view is not null)
        {
            if (mode == GesWatchMode.Store)
            {
                // The members at watch start, from the entries the store lists; a store that lists none cannot be watched.
                if (StoreMembers(typeName, view) is not { } listed) return false;
                members = listed;
            }
            else member = InView(typeName, view, key!) == true;
        }

        // What already holds: a transaction's outcome, an absent entry's removal, a present entry's creation.
        var holds = false;
        if (transaction)
        {
            if (key!.Id.ValueKind != GesBytecodeTypeKind.Integer) return false;
            // A pending transaction waits for its owner's answer; a settled one fires at once or never.
            if (Storage.FindCallTransaction(key.Id.AsInteger(), out var held))
            {
                holds = !held.Pending && OutcomeHolds(condition, held.Reason, 0);
                if (!holds && !held.Pending) return false;
            }
            else if (Storage.Log.Outcome(key.Id.AsInteger()) is { } reason)
            {
                holds = OutcomeHolds(condition, reason, Storage.Log.Conflicts(key.Id.AsInteger()));
                if (!holds) return false;
            }
            else if (!Storage.Log.IsPending(key.Id.AsInteger())) return false;
        }
        else if (view is not null && mode == GesWatchMode.Entry && store is not null) holds = condition == GesWatchCondition.Removal ? !member : condition == GesWatchCondition.Creation && member;
        else if (mode == GesWatchMode.Entry && store is not null)
        {
            // A native source is asked like a read of the handler; an entry it hides holds neither condition yet.
            bool? present = store.Source is null ? Storage.HoldsEntry(store, key!) : ReadingMachine?.SourceHolds(key!);
            holds = present is { } known && (condition == GesWatchCondition.Removal ? !known : condition == GesWatchCondition.Creation && known);
        }

        if (_holds) return HoldWatch(message, publish, condition, every, name, key, givenName, boundIndex, holds, mode == GesWatchMode.Entry);
        var nameKey = name is null ? default : (sender.RegistrationId, name);
        GesNamedTimer? oldTimer = null;
        GesWatcher? oldWatcher = null;
        if (name is not null)
        {
            if (_timers?.TryGetValue(nameKey, out var timer) == true) oldTimer = timer;
            if (_namedWatchers?.TryGetValue(nameKey, out var watcher) == true) oldWatcher = watcher;
            if (oldTimer is null && oldWatcher is null && _limits.MaxNamedTimers > 0 && NamedCount >= _limits.MaxNamedTimers)
            {
                SendContext.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxNamedTimers), "Named timer limit reached.", _limits.MaxNamedTimers);
                return false;
            }
        }

        // A replaced send that still waits gives its slot to the new one.
        var freesSlot = oldTimer is { State: GesNamedTimerState.Delayed or GesNamedTimerState.Runnable } || oldWatcher is { Watching: true };
        if (!freesSlot && IsMessageQueueFull)
        {
            SendContext.RuntimeBudget.Exhaust(nameof(GesRuntimeLimits.MaxQueuedMessages), "Deferred send queue limit reached.", _limits.MaxQueuedMessages);
            return false;
        }

        if (oldTimer is not null) RemoveTimer(oldTimer, report: true);
        if (oldWatcher is not null) RemoveWatcher(oldWatcher, report: true);
        var added = new GesWatcher(sender, name, publish, message, _initializationInstance, condition, every, mode, typeName, key, boundIndex, store, view)
        {
            SharedView = shared,
            Projection = shared is null ? "" : projection,
            Watching = true,
            Member = member,
            Members = members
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

    // The keys one listener call hands over, reused, and the stores whose listener heard the latest commit.
    private readonly List<GesHandle> _listenedCreated = [];
    private readonly List<GesHandle> _listenedChanged = [];
    private readonly List<GesHandle> _listenedRemoved = [];
    private readonly List<GesInternalStore> _listenedStores = [];

    // Hands each listener the entries the latest commit or reported batch created, changed and removed in its store, in
    // application order, before any send fires (specs/HostRuntime.md#store-listeners). The listeners of one store hear the
    // same lists in registration order; one that fails is reported and the next ones still hear them.
    private void NotifyListeners(List<GesStoreEvent> events)
    {
        var stores = _listenedStores;
        for (var start = 0; start < events.Count; start++)
        {
            var store = events[start].Store;
            if (store.Listeners is not { } listeners || stores.Contains(store)) continue;
            stores.Add(store);
            for (var index = start; index < events.Count; index++)
            {
                var change = events[index];
                if (!ReferenceEquals(change.Store, store)) continue;
                (change.Kind switch { GesStoreEventKind.Insert => _listenedCreated, GesStoreEventKind.Remove => _listenedRemoved, _ => _listenedChanged }).Add(change.Key);
            }

            try
            {
                CallListeners(store, listeners);
            }
            catch (GesFatalRuntimeException)
            {
                stores.Clear();
                events.Clear();
                throw;
            }
        }

        stores.Clear();
    }

    // Calls the listeners of one store with the collected lists and clears them afterwards.
    private void CallListeners(GesInternalStore store, IGesStoreListener[] listeners)
    {
        _callbackDepth++;
        try
        {
            foreach (var listener in listeners)
            {
                try
                {
                    listener.StoreChanged(store.Type.Name, _listenedCreated, _listenedChanged, _listenedRemoved);
                }
                catch (GesFatalRuntimeException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _observer?.RuntimeError(CreateRuntimeDiagnostic(GesDiagnosticCodes.RuntimeStoreListenerFailure,
                        $"The listener of @{store.Type.Name} failed.", GesRuntimeExceptionText.Describe(exception)));
                }
            }
        }
        finally
        {
            _callbackDepth--;
            _listenedCreated.Clear();
            _listenedChanged.Clear();
            _listenedRemoved.Clear();
        }
    }

    // Reports the entries a reset without the storage emptied to the listeners of their stores as removed, one call per store
    // in type-name order (specs/HostRuntime.md#store-listeners).
    private void NotifyEmptied(List<(GesInternalStore Store, GesHandle[] Keys)> emptied)
    {
        foreach (var (store, keys) in emptied)
        {
            _listenedRemoved.AddRange(keys);
            CallListeners(store, store.Listeners!);
        }
    }

    // Fires the deferred sends that watch the entries the latest commit changed: sends in setup order, entries in key order.
    internal void FireStoreWatchers()
    {
        var events = Storage.Events;
        if (events.Count > 0)
        {
            NotifyListeners(events);
            if (_leases is not null) EndLeases(events);
        }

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
                if (watcher.View is { } view)
                {
                    FireView(watcher, store.Type.Name, view, change.Key, change.Kind == GesStoreEventKind.Remove, change.Kind == GesStoreEventKind.Insert);
                    continue;
                }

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

    // Fires the deferred sends that watch a cache with the changes the embedding reported of it: sends in setup order,
    // entries in key order, like the commits of an owned store (specs/HostRuntime.md#subscriptions).
    private void FireCacheWatchers(GesHandleChange[] changes)
    {
        if (_watchers is not { Count: > 0 } watchers) return;
        var ordered = new List<GesHandleChange>(changes.Length);
        foreach (var change in changes)
            if (Storage.Store(change.Handle.TypeName) is null) ordered.Add(change);
        if (ordered.Count > 1) ordered.Sort(static (left, right) => left.Handle.CompareTo(right.Handle));
        var snapshot = _firingWatchers;
        snapshot.Clear();
        snapshot.AddRange(watchers);
        foreach (var watcher in snapshot)
        {
            if (watcher.Store is not null || watcher.Mode == GesWatchMode.Transaction) continue;
            for (var index = 0; index < ordered.Count && watcher.Watching; index++)
            {
                var change = ordered[index];
                if (!string.Equals(change.Handle.TypeName, watcher.TypeName, StringComparison.Ordinal) || !Matches(watcher, change.Handle)) continue;
                if (watcher.SharedView is { } shared && !string.Equals(change.Projection, shared, StringComparison.Ordinal)) continue;
                var removal = change.Kind == GesHandleChangeKind.Removed;
                if (watcher.View is { } view)
                {
                    FireView(watcher, watcher.TypeName, view, change.Handle, removal, change.Kind == GesHandleChangeKind.Created);
                    continue;
                }

                var fires = watcher.Condition switch
                {
                    GesWatchCondition.Change => !removal,
                    GesWatchCondition.Creation => change.Kind == GesHandleChangeKind.Created,
                    _ => removal
                };
                if (fires) Fire(watcher, watcher.Projection.Length == 0 ? change.Handle : change.Handle.WithView(default, watcher.Projection), removal);
                else if (removal && watcher.Every && watcher.Mode == GesWatchMode.Entry && watcher.Condition == GesWatchCondition.Change) EndWatching(watcher);
            }
        }

        snapshot.Clear();
    }

    // Through a filtered projection an entry enters the view with a creation, leaves it with a removal and changes while it
    // stays a member (specs/HostRuntime.md#deferred-sends). An entry whose state the source hides keeps its membership. A
    // cache's membership follows what the cache applied; an eviction reports nothing, so a creation always enters afresh.
    private void FireView(GesWatcher watcher, string typeName, GesSchema view, GesHandle key, bool removed, bool created)
    {
        var was = !created && (watcher.Members is { } members ? members.Contains(key) : watcher.Member);
        bool now;
        if (removed) now = false;
        else if (InView(typeName, view, key) is { } known) now = known;
        else return;
        if (!was && !now) return;
        if (watcher.Members is { } kept)
        {
            if (now) kept.Add(key);
            else kept.Remove(key);
        }
        else watcher.Member = now;

        var fires = watcher.Condition switch
        {
            GesWatchCondition.Change => was && now,
            GesWatchCondition.Creation => !was,
            _ => !now
        };
        var bound = key.WithView(default, view.Name);
        if (fires) Fire(watcher, bound, !now);
        else if (!now && watcher.Every && watcher.Mode == GesWatchMode.Entry && watcher.Condition == GesWatchCondition.Change) EndWatching(watcher);
    }

    // Re-derives the membership of the filtered watches of a cached type that an accepted subscription covers, from what the
    // cache holds after the initial state arrived; it fires nothing (specs/HostRuntime.md#subscriptions).
    private void ReseedCacheViews(GesSubscriptionTarget target)
    {
        if (_watchers is not { Count: > 0 } watchers) return;
        var snapshot = _firingWatchers;
        snapshot.Clear();
        snapshot.AddRange(watchers);
        foreach (var watcher in snapshot)
        {
            if (!watcher.Watching || watcher.Store is not null || watcher.View is not { } view || !string.Equals(watcher.TypeName, target.TypeName, StringComparison.Ordinal)) continue;
            if (watcher.SharedView is { } shared && Storage.Routed(target.TypeName) is { } routed && TargetView(target, routed.Type) != shared) continue;
            if (watcher.Mode == GesWatchMode.Store)
            {
                if (target.Kind == GesSubscriptionKind.Store && StoreMembers(watcher.TypeName, view) is { } listed) watcher.Members = listed;
            }
            else if (watcher.Mode == GesWatchMode.Entry && Covers(target, watcher.Key!) && InView(watcher.TypeName, view, watcher.Key!) is { } known) watcher.Member = known;
        }

        snapshot.Clear();
    }

    // Whether an entry passes a filtered projection's rules with its current state: null when the source hides it or fails,
    // which a runtime error reports. A cache answers from what it holds; an entry it does not hold is no member and is not
    // requested. A resolver with several views answers the projection itself.
    private bool? InView(string typeName, GesSchema view, GesHandle key)
    {
        if (ReadBinding(typeName) is not { } binding) return null;
        try
        {
            var read = key.WithView(default, binding.HasViews ? view.Name : "");
            if (binding.Resolver.Authority == GesHandleAuthority.Cache && binding.Resolver.Contains(read) == false) return false;
            var state = GesHandleStates.Resolve(binding, _watchResolveCall ??= new GesHandleResolveCall(), read, binding.HasViews ? view : null, 0, ModelChecks);
            if (state.NotVisible) return null;
            return !state.State.IsNothing && (binding.HasViews || !GesSchemaValues.Project(view.Declaration, state.State).IsNothing);
        }
        catch (GesFatalRuntimeException exception) when (!RunsScript)
        {
            // Outside a handler, such as while reported changes apply, the fault reaches the observer instead of failing a read.
            RecordRuntimeError(exception.Diagnostic);
            return null;
        }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception exception)
        {
            RecordRuntimeError(CreateRuntimeDiagnostic(GesDiagnosticCodes.RuntimeHandleResolveFailed,
                $"The state of {key} could not be checked against :{view.Name}.", GesRuntimeExceptionText.Describe(exception)));
            return null;
        }
    }

    // What answers the reads of a type: for a function call that changed one of its entries the entries as it left them.
    private GesHandleBinding? ReadBinding(string typeName)
        => Storage.InCall && Storage.Store(typeName) is { StagedBinding: { } staged } ? staged : HandleResolvers.TryGetValue(typeName, out var binding) ? binding : null;

    // The entries of a store that pass a filtered projection's rules; null when the store cannot list its entries.
    private SortedSet<GesHandle>? StoreMembers(string typeName, GesSchema view)
    {
        if (ReadBinding(typeName) is not { } binding) return null;
        IReadOnlyList<GesHandle>? handles;
        try { handles = GesHandleStates.Handles(binding, null, view.Name); }
        catch (GesFatalRuntimeException exception) when (!RunsScript)
        {
            // Outside a handler the fault reaches the observer, as in InView.
            RecordRuntimeError(exception.Diagnostic);
            return null;
        }
        if (handles is null) return null;
        var members = new SortedSet<GesHandle>();
        for (var index = 0; index < handles.Count; index++)
            if (InView(typeName, view, handles[index]) == true) members.Add(handles[index].WithView(default, ""));
        return members;
    }

    private GesHandleResolveCall? _watchResolveCall;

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
        if (watcher.Every && !(removal && watcher.Mode == GesWatchMode.Entry) && IsMessageQueueFull)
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
