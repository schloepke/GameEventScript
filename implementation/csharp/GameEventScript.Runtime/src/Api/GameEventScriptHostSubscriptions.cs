// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The targets each instance subscribed, keyed by its registration id (specs/HostRuntime.md#subscriptions).
    private Dictionary<long, HashSet<GesSubscriptionTarget>>? _instanceSubscriptions;
    // The host-wide count of instances per target, with the route that accepted it; the route hears only 0→1 and 1→0.
    private Dictionary<GesSubscriptionTarget, (IGesChangeRoute Route, int Count)>? _subscriptionCounts;

    // Runs a `subscribe` or `unsubscribe` of the running instance: a store target has no handle, an entry target names
    // its handle, and a root target (`@X(root)`) names the type and the root's handle.
    internal bool SubscribeFromContext(string typeName, GesHandle? handle, bool root, bool subscribe)
    {
        if (_random.HasActiveScopeFault || _activeHandler?.Instance is not { } instance) return false;
        var name = root ? typeName : handle?.TypeName ?? typeName;
        var type = Storage.Store(name)?.Type ?? Storage.Routed(name)?.Type;
        if (type is null) return false;
        if (root && (type.Part is null || type.Root is not { } rootType || !string.Equals(handle!.TypeName, rootType.Name, StringComparison.Ordinal)))
            return false;
        // The owner's own store is always current: subscribing to it does nothing.
        if (Storage.Store(name) is not null) return true;
        var routed = Storage.Routed(name)!;
        var target = handle is null ? GesSubscriptionTarget.ForStore(name)
            : root ? GesSubscriptionTarget.ForHandle(type.IsKeyed ? GesHandle.CreateKeyed(name, handle) : GesHandle.CreateAttached(name, handle), true)
            : GesSubscriptionTarget.ForHandle(handle, type.Part is not null && !handle.HasPart);
        return subscribe ? Subscribe(instance.RegistrationId, target, routed.Route) : Unsubscribe(instance.RegistrationId, target);
    }

    private bool Subscribe(long instance, GesSubscriptionTarget target, IGesChangeRoute route)
    {
        var targets = (_instanceSubscriptions ??= new()).TryGetValue(instance, out var held) ? held : null;
        if (targets?.Contains(target) == true) return true;
        var counts = _subscriptionCounts ??= new();
        if (!counts.TryGetValue(target, out var entry))
        {
            bool accepted;
            try { accepted = route.Subscribe(target); }
            catch (GesFatalRuntimeException) { throw; }
            catch (Exception) { accepted = false; }
            if (!accepted) return false;
            entry = (route, 0);
        }

        counts[target] = (entry.Route, entry.Count + 1);
        if (targets is null) _instanceSubscriptions[instance] = targets = [];
        targets.Add(target);
        return true;
    }

    private bool Unsubscribe(long instance, GesSubscriptionTarget target)
    {
        if (_instanceSubscriptions is null || !_instanceSubscriptions.TryGetValue(instance, out var targets) || !targets.Remove(target)) return false;
        if (targets.Count == 0) _instanceSubscriptions.Remove(instance);
        Release(target);
        return true;
    }

    // Counts one holder less and ends the target at the route when none is left.
    private void Release(GesSubscriptionTarget target)
    {
        var counts = _subscriptionCounts!;
        var entry = counts[target];
        if (entry.Count > 1)
        {
            counts[target] = (entry.Route, entry.Count - 1);
            return;
        }

        counts.Remove(target);
        EndAtRoute(entry.Route, target);
    }

    private static void EndAtRoute(IGesChangeRoute route, GesSubscriptionTarget target)
    {
        try { route.Unsubscribe(target); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { }
    }

    // A detached or failed instance gives up its subscriptions.
    private void DetachSubscriptions(GesProgramInstance instance)
    {
        if (_instanceSubscriptions is null || !_instanceSubscriptions.Remove(instance.RegistrationId, out var targets)) return;
        foreach (var target in targets) Release(target);
    }

    // A reset ends every subscription at its route.
    private void ClearSubscriptions()
    {
        _instanceSubscriptions?.Clear();
        if (_subscriptionCounts is not { Count: > 0 } counts) return;
        var ended = new List<KeyValuePair<GesSubscriptionTarget, (IGesChangeRoute Route, int Count)>>(counts);
        counts.Clear();
        foreach (var pair in ended) EndAtRoute(pair.Value.Route, pair.Key);
    }

    // Whether a subscription the host holds covers a watch of a cached type: a store subscription covers everything, a root
    // subscription the root's parts and entries, an entry subscription the entry.
    private bool SubscriptionCovers(string typeName, GesWatchMode mode, GesHandle? key)
    {
        if (_subscriptionCounts is not { Count: > 0 } counts) return false;
        foreach (var target in counts.Keys)
        {
            if (!string.Equals(target.TypeName, typeName, StringComparison.Ordinal)) continue;
            if (target.Kind == GesSubscriptionKind.Store) return true;
            if (mode == GesWatchMode.Store) continue;
            if (target.Kind == GesSubscriptionKind.Root ? GesHandle.KeyEquals(target.Handle!.Id, key!.Id) : mode == GesWatchMode.Entry && target.Handle!.Equals(key)) return true;
        }

        return false;
    }
}
