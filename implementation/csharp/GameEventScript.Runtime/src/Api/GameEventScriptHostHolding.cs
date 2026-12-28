// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

// What a function call sends, sets, cancels and subscribes waits here until it completes (specs/HostRuntime.md#what-a-call-holds).
// Its answers are those the host would have given at once, so each question looks at the held steps first and then at the host.
// The release repeats the steps in their order through the ways of a handler.
public sealed partial class GameEventScriptHost
{
    private enum HeldKind : byte { Emit, Publish, Send, Timer, Watch, Cancel, Subscription, Change }

    private struct HeldEffect
    {
        internal HeldKind Kind;
        // An emit or publish that found the queue full is dropped at the release, whatever has room by then.
        internal bool IsRefused;
        internal bool IsPublish;
        // Whether a named send repeats, a deferred one goes on watching, or a subscription begins.
        internal bool Flag;
        internal GesWatchCondition Condition;
        internal int BoundIndex;
        internal int Mode;
        // The places in the queue the step takes more than it frees, and the most that the steps behind it need after it.
        internal int Places;
        internal int PlacesBehind;
        internal long Microseconds;
        internal GameEventScriptMessage? Message;
        internal object? Name;
        internal GesHandle? Key;
        internal string? TypeName;
        internal GesSubscriptionTarget? Target;
        internal IGesChangeRoute? Route;
        internal HeldChange? Change;
    }

    // A block for a type another host owns.
    private sealed class HeldChange(long id, GesRoutedType routed, GesValue key, GesChangeOperation[] operations, bool overwrite)
    {
        internal long Id { get; } = id;
        internal GesRoutedType Routed { get; } = routed;
        internal GesValue Key { get; } = key;
        internal GesChangeOperation[] Operations { get; } = operations;
        internal bool Overwrite { get; } = overwrite;
    }

    // What a name of the calling instance stands for after the held steps: nothing, or a send that holds places in the queue.
    private readonly struct HeldName(bool isLive, int places, bool freesPlace)
    {
        internal bool IsLive { get; } = isLive;
        internal int Places { get; } = places;
        // Whether a send that replaces it needs no place of its own.
        internal bool FreesPlace { get; } = freesPlace;
    }

    // Whether a function runs whose effects are held.
    private bool _holds;
    private readonly List<HeldEffect> _heldEffects = [];
    // The places in the queue that nobody but the held steps may take.
    private int _heldPlaces;
    // The places the held steps take in all, when each is taken in turn.
    private int _heldTaken;
    // The names the call has set or ended; the host's others still stand unless _heldNamesCleared.
    private readonly Dictionary<object, HeldName> _heldNames = [];
    private bool _heldNamesCleared;
    // How many named sends the call adds to those of the host.
    private int _heldNamed;
    // The unnamed delayed and deferred sends of the call, and whether it cancelled those the host had.
    private int _heldUnnamed;
    private int _heldUnnamedPlaces;
    private bool _heldUnnamedCleared;
    private readonly Dictionary<GesSubscriptionTarget, bool> _heldSubscriptions = [];

    internal int HeldCallPlaces => _heldTaken;

    private bool IsFullForHeld => !HasRoomForHeld(0);

    // Whether one more place is free beside those the held steps take and `more`.
    private bool HasRoomForHeld(int more) => _limits.MaxQueuedMessages <= 0 || PendingMessageCount + WatchingCount + _waitingRepeats + _heldTaken + more < _limits.MaxQueuedMessages;

    private void Hold(in HeldEffect effect)
    {
        _heldTaken += effect.Places;
        if (_heldTaken > _heldPlaces) _heldPlaces = _heldTaken;
        _heldEffects.Add(effect);
    }

    // A message nobody receives, or that finds the queue full, is kept too: the release reports it as a handler's.
    internal bool HoldEmit(GameEventScriptMessage message) => HoldMessage(message, false);

    internal GesPublishResult HoldPublish(GameEventScriptMessage message)
    {
        RejectInternal(message);
        return new GesPublishResult(HoldMessage(message, true), false, false, _publishSink is not null);
    }

    private bool HoldMessage(GameEventScriptMessage message, bool publish)
    {
        var isReceived = HasRecipient(message);
        var isRefused = isReceived && IsFullForHeld;
        var isAccepted = isReceived && !isRefused;
        Hold(new HeldEffect { Kind = publish ? HeldKind.Publish : HeldKind.Emit, Message = message, IsRefused = isRefused, Places = isAccepted ? 1 : 0 });
        return isAccepted;
    }

    // A send whose result the function reads.
    internal bool HoldSend(GameEventScriptMessage message, bool publish, long microseconds)
    {
        if (microseconds < 0) return false;
        if (microseconds == 0)
        {
            if (IsFullForHeld && HasRecipient(message)) return Exhausted(nameof(GesRuntimeLimits.MaxQueuedMessages), "Message queue limit reached.", _limits.MaxQueuedMessages);
            if (publish) HoldPublish(message);
            else HoldEmit(message);
            return true;
        }

        if (publish) RejectInternal(message);
        var now = Now;
        if (now < 0 || microseconds > long.MaxValue - now) return false;
        if (!publish && !HasRecipient(message)) return HoldUnreceived(message);
        if (IsFullForHeld) return Exhausted(nameof(GesRuntimeLimits.MaxQueuedMessages), "Delayed message queue limit reached.", _limits.MaxQueuedMessages);
        Hold(new HeldEffect { Kind = HeldKind.Send, Message = message, IsPublish = publish, Microseconds = microseconds, Places = 1 });
        _heldUnnamed++;
        _heldUnnamedPlaces++;
        return true;
    }

    // An emit without a recipient is never queued, but observed.
    private bool HoldUnreceived(GameEventScriptMessage message)
    {
        Hold(new HeldEffect { Kind = HeldKind.Emit, Message = message });
        return true;
    }

    private bool Exhausted(string limitName, string detail, int limit)
    {
        SendContext.RuntimeBudget.Exhaust(limitName, detail, limit);
        return false;
    }

    private bool HoldTimer(GameEventScriptMessage message, bool publish, long microseconds, object name, bool repeat)
    {
        var old = FindName(name);
        if (!TakesName(old, "Delayed message queue limit reached.")) return false;
        var isSet = repeat || publish || HasRecipient(message);
        Hold(new HeldEffect
        {
            Kind = HeldKind.Timer,
            Message = message,
            IsPublish = publish,
            Microseconds = microseconds,
            Name = name,
            Flag = repeat,
            Places = (isSet ? 1 : 0) - old.Places
        });
        SetName(name, old, isSet ? new HeldName(true, 1, true) : default);
        return true;
    }

    // Holds a deferred send that WatchFromContext found valid. It begins to watch when it is released, so changes of the call
    // itself fire it only where the condition holds then.
    private bool HoldWatch(GameEventScriptMessage message, bool publish, GesWatchCondition condition, bool every, object? name, GesHandle? key, string typeName, int boundIndex, bool holds, bool isEntry)
    {
        var old = name is null ? default : FindName(name);
        if (name is null ? IsFullForHeld : !TakesName(old, "Deferred send queue limit reached."))
            return name is not null ? false : Exhausted(nameof(GesRuntimeLimits.MaxQueuedMessages), "Deferred send queue limit reached.", _limits.MaxQueuedMessages);
        // One whose condition holds already fires at once: its message takes the place, or one more while it goes on watching.
        var watches = !holds || every && !(condition == GesWatchCondition.Removal && isEntry);
        var places = watches ? 1 : 0;
        // Without a place for its first firing the send ends, as it does for a handler.
        if (holds && watches && !HasRoomForHeld(places - old.Places)) (watches, places) = (false, 0);
        else if (holds && HasRecipient(message)) places++;
        Hold(new HeldEffect
        {
            Kind = HeldKind.Watch,
            Message = message,
            IsPublish = publish,
            Condition = condition,
            Flag = every,
            Name = name,
            Key = key,
            TypeName = typeName,
            BoundIndex = boundIndex,
            Places = places - old.Places
        });
        if (name is not null) SetName(name, old, new HeldName(places > 0, places, watches));
        else if (places > 0)
        {
            // A firing that waits in the queue is out of the reach of a cancel.
            _heldUnnamed += watches ? 1 : 0;
            _heldUnnamedPlaces += watches ? places : 0;
        }

        return true;
    }

    private bool TakesName(HeldName old, string detail)
    {
        if (!old.IsLive && _limits.MaxNamedTimers > 0 && NamedCount + _heldNamed >= _limits.MaxNamedTimers)
            return Exhausted(nameof(GesRuntimeLimits.MaxNamedTimers), "Named timer limit reached.", _limits.MaxNamedTimers);
        return old.FreesPlace || !IsFullForHeld || Exhausted(nameof(GesRuntimeLimits.MaxQueuedMessages), detail, _limits.MaxQueuedMessages);
    }

    private void SetName(object name, HeldName old, HeldName now)
    {
        _heldNamed += (now.IsLive ? 1 : 0) - (old.IsLive ? 1 : 0);
        _heldNames[name] = now;
    }

    private HeldName FindName(object name)
    {
        if (_heldNames.TryGetValue(name, out var held)) return held;
        if (_heldNamesCleared) return default;
        var key = (_call!.Instance.RegistrationId, name);
        if (_timers?.TryGetValue(key, out var timer) == true) return NameOf(timer);
        return _namedWatchers?.TryGetValue(key, out var watcher) == true ? NameOf(watcher) : default;
    }

    private static HeldName NameOf(GesNamedTimer timer)
    {
        var waits = timer.State is GesNamedTimerState.Delayed or GesNamedTimerState.Runnable;
        return new HeldName(true, waits ? 1 : 0, waits);
    }

    private static HeldName NameOf(GesWatcher watcher) => new(true, PlacesOf(watcher), watcher.Watching);

    private static int PlacesOf(GesWatcher watcher) => (watcher.Watching ? 1 : 0) + watcher.Pending.Count;

    private bool HoldCancel(int mode, object? name)
    {
        var places = 0;
        if (mode == 0)
        {
            if (name is null || FindName(name) is not { IsLive: true } old) return false;
            places = old.Places;
            SetName(name, old, default);
        }
        else
        {
            var isFound = false;
            foreach (var held in _heldNames.Values)
            {
                if (!held.IsLive) continue;
                isFound = true;
                places += held.Places;
                _heldNamed--;
            }

            var instance = _call!.Instance;
            if (!_heldNamesCleared)
            {
                if (_timers is not null)
                    foreach (var timer in _timers.Values)
                        if (timer.Instance == instance && !_heldNames.ContainsKey(timer.Name)) End(NameOf(timer));
                if (_namedWatchers is not null)
                    foreach (var watcher in _namedWatchers.Values)
                        if (watcher.Instance == instance && !_heldNames.ContainsKey(watcher.Name!)) End(NameOf(watcher));
            }

            _heldNames.Clear();
            _heldNamesCleared = true;
            if (mode == 2)
            {
                isFound |= _heldUnnamed > 0;
                places += _heldUnnamedPlaces;
                if (!_heldUnnamedCleared)
                {
                    if (_delayed is not null)
                        foreach (var entry in _delayed.InOrder())
                            if (entry.Timer is null && entry.Sender == instance) (isFound, places) = (true, places + 1);
                    if (_watchers is not null)
                        foreach (var watcher in _watchers)
                            if (watcher.Name is null && watcher.Instance == instance) (isFound, places) = (true, places + PlacesOf(watcher));
                }

                _heldUnnamed = 0;
                _heldUnnamedPlaces = 0;
                _heldUnnamedCleared = true;
            }

            if (!isFound) return false;

            void End(HeldName ended)
            {
                isFound = true;
                places += ended.Places;
                _heldNamed--;
            }
        }

        Hold(new HeldEffect { Kind = HeldKind.Cancel, Mode = mode, Name = name, Places = -places });
        return true;
    }

    private bool HoldSubscription(GesSubscriptionTarget target, IGesChangeRoute? route, bool subscribe)
    {
        if (HasSubscription(target) == subscribe) return subscribe;
        // The route is asked again at the release, so that a refusal has the effects it has for a handler.
        var isTaken = !subscribe || route is null || _subscriptionCounts?.ContainsKey(target) == true || CanSubscribe(route, target);
        Hold(new HeldEffect { Kind = HeldKind.Subscription, Target = target, Route = route, Flag = subscribe });
        if (isTaken) _heldSubscriptions[target] = subscribe;
        return isTaken;
    }

    private static bool CanSubscribe(IGesChangeRoute route, GesSubscriptionTarget target)
    {
        try { return route.CanSubscribe(target); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { return false; }
    }

    // Whether the calling instance holds a target after the held steps.
    private bool HasSubscription(GesSubscriptionTarget target)
        => _heldSubscriptions.TryGetValue(target, out var held) ? held
            : _instanceSubscriptions?.TryGetValue(_call!.Instance.RegistrationId, out var targets) == true && targets.ContainsKey(target);

    private void HoldChange()
    {
        var storage = Storage;
        var (id, routed, key) = storage.PendingSend!.Value;
        Hold(new HeldEffect { Kind = HeldKind.Change, Change = new HeldChange(id, routed, key, Copy(storage.Operations), storage.Overwrite) });
        storage.ClearRoutedSend();
    }

    // Gives each held step the places the steps behind it still need, and returns what all need.
    private int MeasureHeldPlaces()
    {
        var needed = 0;
        for (var index = _heldEffects.Count - 1; index >= 0; index--)
        {
            var effect = _heldEffects[index];
            effect.PlacesBehind = needed;
            _heldEffects[index] = effect;
            needed = Math.Max(0, needed + effect.Places);
        }

        return needed;
    }

    private void ReleaseHeldEffects()
    {
        MeasureHeldPlaces();
        _heldTaken = 0;
        for (var index = 0; index < _heldEffects.Count; index++)
        {
            var effect = _heldEffects[index];
            // A refused message meets the limit it met in the function.
            _heldPlaces = effect.IsRefused ? _limits.MaxQueuedMessages : effect.PlacesBehind;
            try { Release(in effect); }
            catch (GesFatalRuntimeException exception) { RecordRuntimeError(exception.Diagnostic); }
        }
    }

    private void Release(in HeldEffect effect)
    {
        switch (effect.Kind)
        {
            case HeldKind.Emit:
                EmitFromContext(effect.Message!);
                return;
            case HeldKind.Publish:
                PublishFromContext(effect.Message!);
                return;
            case HeldKind.Send:
                SendFromContext(effect.Message!, effect.IsPublish, effect.Microseconds);
                return;
            case HeldKind.Change:
                var change = effect.Change!;
                SendChange(change.Id, change.Routed, change.Key, change.Operations, change.Operations, change.Overwrite);
                return;
        }

        // What belongs to an instance ends with it, also when an extension detached it during the call.
        var instance = _call!.Instance;
        if (!IsInstanceAttached(instance.RegistrationId)) return;
        switch (effect.Kind)
        {
            case HeldKind.Timer:
                SendNamedFromContext(effect.Message!, effect.IsPublish, effect.Microseconds, effect.Name!, effect.Flag);
                break;
            case HeldKind.Watch:
                WatchFromContext(effect.Message!, effect.IsPublish, effect.Condition, effect.Flag, effect.Name, effect.Key, effect.TypeName!, effect.BoundIndex);
                break;
            case HeldKind.Cancel:
                CancelFromContext(effect.Mode, effect.Name);
                break;
            case HeldKind.Subscription:
                if (effect.Flag) Subscribe(instance.RegistrationId, effect.Target!, effect.Route);
                else Unsubscribe(instance.RegistrationId, effect.Target!);
                break;
        }
    }

    private void ClearHeldEffects()
    {
        _heldEffects.Clear();
        _heldPlaces = 0;
        _heldTaken = 0;
        if (_heldNames.Count > 0) _heldNames.Clear();
        _heldNamesCleared = false;
        _heldNamed = 0;
        _heldUnnamed = 0;
        _heldUnnamedPlaces = 0;
        _heldUnnamedCleared = false;
        if (_heldSubscriptions.Count > 0) _heldSubscriptions.Clear();
    }
}
