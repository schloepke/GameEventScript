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
    // The host-wide count of holders per target of a store the host owns; its native source hears 0→1 and 1→0 as a change
    // of its watches.
    private Dictionary<GesSubscriptionTarget, int>? _ownedSubscriptions;

    // Runs a `subscribe` or `unsubscribe` of the running instance: a store target has no handle, an entry target names
    // its handle, and a root target (`@X(root)`) names the type and the root's handle.
    internal bool SubscribeFromContext(string typeName, GesHandle? handle, bool root, bool subscribe)
    {
        if (_random.HasActiveScopeFault || _activeHandler?.Instance is not { } instance) return false;
        var name = root ? typeName : handle?.TypeName ?? typeName;
        var owned = Storage.Store(name);
        var routed = owned is null ? Storage.Routed(name) : null;
        var type = owned?.Type ?? routed?.Type;
        if (type is null) return false;
        if (root && (type.Part is null || type.Root is not { } rootType || !string.Equals(handle!.TypeName, rootType.Name, StringComparison.Ordinal)))
            return false;
        var target = handle is null ? GesSubscriptionTarget.ForStore(name)
            : root ? GesSubscriptionTarget.ForHandle(type.IsKeyed ? GesHandle.CreateKeyed(name, handle) : GesHandle.CreateAttached(name, handle), true)
            : GesSubscriptionTarget.ForHandle(handle, type.Part is not null && !handle.HasPart);
        return subscribe ? Subscribe(instance.RegistrationId, target, routed?.Route) : Unsubscribe(instance.RegistrationId, target);
    }

    // Holds a target for an instance; a target of a store the host owns has no route and is always accepted.
    private bool Subscribe(long instance, GesSubscriptionTarget target, IGesChangeRoute? route)
    {
        var targets = (_instanceSubscriptions ??= new()).TryGetValue(instance, out var held) ? held : null;
        if (targets?.Contains(target) == true) return true;
        if (route is null)
        {
            HoldOwned(target);
        }
        else
        {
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
        }

        if (targets is null) _instanceSubscriptions[instance] = targets = [];
        targets.Add(target);
        return true;
    }

    /// <summary>
    /// Ends a subscription the owner or the cache refused (specs/HostRuntime.md#subscriptions): every instance of this host
    /// gives it up, its count becomes 0 and the observer hears <see cref="IGesRuntimeObserver.SubscriptionRefused"/>; the
    /// change route does not hear an unsubscription. A network connection reports its refusals through its events, and the
    /// embedding passes them here.
    /// </summary>
    /// <param name="target">The refused target.</param>
    /// <param name="reason">Why it was refused.</param>
    /// <returns>Whether the host held the target at a change route.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not defined.</exception>
    public bool RefuseSubscription(GesSubscriptionTarget target, GesSubscriptionRefusal reason)
    {
        if (target is null) throw new ArgumentNullException(nameof(target));
        if (reason is not (GesSubscriptionRefusal.Limit or GesSubscriptionRefusal.NotVisible or GesSubscriptionRefusal.NotEnumerable))
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "The refusal reason is not defined.");
        if (_subscriptionCounts is null || !_subscriptionCounts.Remove(target)) return false;
        if (_instanceSubscriptions is { Count: > 0 } instances)
        {
            List<long>? emptied = null;
            foreach (var pair in instances)
                if (pair.Value.Remove(target) && pair.Value.Count == 0) (emptied ??= []).Add(pair.Key);
            if (emptied is not null)
                foreach (var instance in emptied) instances.Remove(instance);
        }

        _observer?.SubscriptionRefused(target, reason);
        return true;
    }

    // Counts one holder more of a target of a store the host owns; the first tells the store's native source that its
    // watches changed. Network connections hold their subscribers' targets here as well.
    internal void HoldOwned(GesSubscriptionTarget target)
    {
        var counts = _ownedSubscriptions ??= new();
        counts.TryGetValue(target, out var count);
        counts[target] = count + 1;
        if (count > 0 || Storage.Store(target.TypeName) is not { } store) return;
        store.Subscriptions++;
        NotifyWatches(store);
    }

    // Counts one holder less of a target of a store the host owns; the last tells the store's native source.
    internal void ReleaseOwned(GesSubscriptionTarget target)
    {
        if (_ownedSubscriptions is null || !_ownedSubscriptions.TryGetValue(target, out var count)) return;
        if (count > 1)
        {
            _ownedSubscriptions[target] = count - 1;
            return;
        }

        _ownedSubscriptions.Remove(target);
        if (Storage.Store(target.TypeName) is not { Subscriptions: > 0 } store) return;
        store.Subscriptions--;
        NotifyWatches(store);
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
        if (_ownedSubscriptions?.ContainsKey(target) == true)
        {
            ReleaseOwned(target);
            return;
        }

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

    // A reset ends every subscription at its route and tells the native sources of owned stores that nothing is subscribed.
    private void ClearSubscriptions()
    {
        _instanceSubscriptions?.Clear();
        if (_ownedSubscriptions is { Count: > 0 } owned)
        {
            var targets = new List<GesSubscriptionTarget>(owned.Keys);
            owned.Clear();
            foreach (var target in targets)
            {
                if (Storage.Store(target.TypeName) is not { Subscriptions: > 0 } store) continue;
                store.Subscriptions = 0;
                NotifyWatches(store);
            }
        }

        if (_subscriptionCounts is not { Count: > 0 } counts) return;
        var ended = new List<KeyValuePair<GesSubscriptionTarget, (IGesChangeRoute Route, int Count)>>(counts);
        counts.Clear();
        foreach (var pair in ended) EndAtRoute(pair.Value.Route, pair.Key);
    }

    // Whether the route keeps the whole store of a cached type current on its own (a static subscription of a network); a
    // failing route counts as false.
    private static bool RouteSubscribesStore(IGesChangeRoute route, string typeName)
    {
        try { return route.SubscribesStore(typeName); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { return false; }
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
