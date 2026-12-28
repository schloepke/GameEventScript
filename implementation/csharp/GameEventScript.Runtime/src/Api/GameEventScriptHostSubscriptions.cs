// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

public sealed partial class GameEventScriptHost
{
    // The targets each instance subscribed, keyed by its registration id, each with the sequence number of its subscription
    // (specs/HostRuntime.md#subscriptions).
    private Dictionary<long, Dictionary<GesSubscriptionTarget, long>>? _instanceSubscriptions;
    // The host-wide count of instances per target, with the route that accepted it and the sequence number of its first
    // subscription; the route hears only 0→1 and 1→0.
    private Dictionary<GesSubscriptionTarget, (IGesChangeRoute Route, int Count, long Order)>? _subscriptionCounts;
    // The targets of _subscriptionCounts by type name, so that a watch of a cached type looks only at its own targets.
    private Dictionary<string, List<GesSubscriptionTarget>>? _subscriptionTypes;
    // The host-wide count of holders per target of a store the host owns, apart for its instances and for network
    // connections (which a reset keeps), with the sequence number of its first hold; its native source hears 0→1 and 1→0
    // as a change of its watches.
    private Dictionary<GesSubscriptionTarget, (int Instances, int Connections, long Order)>? _ownedSubscriptions;
    // The last sequence number a subscription or hold received; detach and reset release in this order.
    private long _subscriptionSequence;

    // Runs a `subscribe` or `unsubscribe` of the running instance: a store target has no handle, an entry target names
    // its handle, and a root target (`@X(root)`) names the type and the root's handle. The type's text may name a view as
    // `X(:P)`, which a routed target keeps as written; an entry's handle names its projection only of a type with several views.
    internal bool SubscribeFromContext(string typeName, GesHandle? handle, bool root, bool subscribe)
    {
        if (HasScopeFault || Sender is not { } instance) return false;
        var entry = handle is not null && !root;
        if (!SplitView(entry ? handle!.TypeName : typeName, out var name, out var projection)) return false;
        var owned = Storage.Store(name);
        var routed = owned is null ? Storage.Routed(name) : null;
        var type = owned?.Type ?? routed?.Type;
        if (type is null) return false;
        if (root && (type.Part is null || type.Root is not { } rootType || !string.Equals(handle!.TypeName, rootType.Name, StringComparison.Ordinal)))
            return false;
        if (handle is not null && !type.TakesId(handle)) return false;
        if (projection.Length > 0 && type.FindProjection(projection) is null) return false;
        if (routed is null) projection = "";
        else if (entry && handle!.Projection.Length > 0 && HasViews(routed)) projection = handle.Projection;
        var target = handle is null ? GesSubscriptionTarget.ForStore(name, projection)
            : root ? GesSubscriptionTarget.ForHandle(type.IsKeyed ? GesHandle.CreateKeyed(name, handle) : GesHandle.CreateAttached(name, handle), true, projection)
            : GesSubscriptionTarget.ForHandle(handle, type.Part is not null && !handle.HasPart, projection);
        if (_holds) return HoldSubscription(target, routed?.Route, subscribe);
        return subscribe ? Subscribe(instance.RegistrationId, target, routed?.Route) : Unsubscribe(instance.RegistrationId, target);
    }

    // Splits a store's text `X` or `X(:P)` into the type name and the projection; false for any other text.
    private static bool SplitView(string text, out string typeName, out string projection)
    {
        typeName = text;
        projection = "";
        var open = text.IndexOf('(');
        if (open < 0) return true;
        if (open + 3 > text.Length - 1 || text[open + 1] != ':' || text[text.Length - 1] != ')') return false;
        projection = text.Substring(open + 2, text.Length - open - 3);
        typeName = text.Substring(0, open);
        return true;
    }

    // Whether the owner of a routed type shares it in several views; a failing route counts as false.
    internal static bool HasViews(GesRoutedType routed)
    {
        try { return routed.Route.HasViews(routed.Type.Name); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { return false; }
    }

    // The view a handle of a routed type with several views reads, empty for the full state; null when none covers it or the
    // route fails.
    private static string? ReadView(GesRoutedType routed, string projection)
    {
        try { return routed.Route.ReadView(routed.Type.Name, projection); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { return null; }
    }

    // Holds a target for an instance; a target of a store the host owns has no route and is always accepted.
    private bool Subscribe(long instance, GesSubscriptionTarget target, IGesChangeRoute? route)
    {
        var targets = (_instanceSubscriptions ??= new()).TryGetValue(instance, out var held) ? held : null;
        if (targets?.ContainsKey(target) == true) return true;
        if (route is null)
        {
            Hold(target, connection: false);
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
                entry = (route, 0, ++_subscriptionSequence);
                var types = _subscriptionTypes ??= new(StringComparer.Ordinal);
                if (!types.TryGetValue(target.TypeName, out var typed)) types[target.TypeName] = typed = [];
                typed.Add(target);
            }

            counts[target] = (entry.Route, entry.Count + 1, entry.Order);
        }

        if (targets is null) _instanceSubscriptions[instance] = targets = [];
        targets[target] = ++_subscriptionSequence;
        return true;
    }

    /// <summary>
    /// Ends a subscription the owner or the cache refused (specs/HostRuntime.md#subscriptions): every instance of this host
    /// gives it up, its count becomes 0 and the observer hears <see cref="IGesRuntimeObserver.SubscriptionRefused"/>; the
    /// change route does not hear an unsubscription. A network connection ends its refusals in its receiving host itself
    /// (<c>GesNetworkConnection.ReceivingHost</c>); its event only informs the embedding, which does not pass it on.
    /// </summary>
    /// <remarks>
    /// The observer also hears a refusal of a target no instance holds, such as a network's static subscription, when this
    /// host routes the target's type.
    /// </remarks>
    /// <param name="target">The refused target.</param>
    /// <param name="reason">Why it was refused.</param>
    /// <returns>Whether the host held the target at a change route.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not defined.</exception>
    public bool RefuseSubscription(GesSubscriptionTarget target, GesSubscriptionRefusal reason)
    {
        if (target is null) throw new ArgumentNullException(nameof(target));
        if (reason is not (GesSubscriptionRefusal.Limit or GesSubscriptionRefusal.Missing or GesSubscriptionRefusal.NotEnumerable or GesSubscriptionRefusal.NotShared))
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "The refusal reason is not defined.");
        if (_subscriptionCounts is null || !_subscriptionCounts.Remove(target))
        {
            if (Storage.Routed(target.TypeName) is null) return false;
            _observer?.SubscriptionRefused(target, reason);
            return false;
        }

        Unindex(target);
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

    /// <summary>
    /// Reports that the owner accepted a subscription after its initial state arrived (specs/HostRuntime.md#subscriptions):
    /// when the next pump starts, after the changes reported before, the filtered watches of the cached type that the target
    /// covers take their membership from what the cache then holds, without firing. A network connection reports its
    /// accepted answers to its receiving host itself, in order with its events (<c>GesNetworkConnection.ReceivingHost</c>).
    /// </summary>
    /// <param name="target">The accepted target.</param>
    /// <returns>Whether the host held the target at a change route.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is <see langword="null"/>.</exception>
    public bool AcceptSubscription(GesSubscriptionTarget target)
    {
        if (target is null) throw new ArgumentNullException(nameof(target));
        if (Storage.Routed(target.TypeName) is null) return false;
        // After the changes reported before it, so that they still fire against the membership they changed.
        if (_watchers is { Count: > 0 }) (_reports ??= []).Add((null, target));
        return _subscriptionCounts?.ContainsKey(target) == true;
    }

    // Counts one network connection more that holds a target of a store the host owns for its subscriber; a reset keeps it.
    internal void HoldOwned(GesSubscriptionTarget target) => Hold(target, connection: true);

    // Counts one network connection less that holds a target of a store the host owns.
    internal void ReleaseOwned(GesSubscriptionTarget target) => ReleaseHold(target, connection: true);

    // Counts one holder more of a target of a store the host owns; the first tells the store's native source that its
    // watches changed.
    private void Hold(GesSubscriptionTarget target, bool connection)
    {
        var counts = _ownedSubscriptions ??= new();
        var found = counts.TryGetValue(target, out var entry);
        if (!found) entry.Order = ++_subscriptionSequence;
        if (connection) entry.Connections++;
        else entry.Instances++;
        counts[target] = entry;
        if (found || Storage.Store(target.TypeName) is not { } store) return;
        store.Subscriptions++;
        NotifyWatches(store);
    }

    // Counts one holder less of a target of a store the host owns; the last tells the store's native source.
    private void ReleaseHold(GesSubscriptionTarget target, bool connection)
    {
        if (_ownedSubscriptions is null || !_ownedSubscriptions.TryGetValue(target, out var entry)) return;
        if (connection ? entry.Connections == 0 : entry.Instances == 0) return;
        if (connection) entry.Connections--;
        else entry.Instances--;
        if (entry.Instances + entry.Connections > 0)
        {
            _ownedSubscriptions[target] = entry;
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

    // Counts one instance less and ends the target at the route when none is left.
    private void Release(GesSubscriptionTarget target)
    {
        if (_subscriptionCounts is null || !_subscriptionCounts.TryGetValue(target, out var entry))
        {
            ReleaseHold(target, connection: false);
            return;
        }

        if (entry.Count > 1)
        {
            _subscriptionCounts[target] = (entry.Route, entry.Count - 1, entry.Order);
            return;
        }

        _subscriptionCounts.Remove(target);
        Unindex(target);
        EndAtRoute(entry.Route, target);
    }

    private void Unindex(GesSubscriptionTarget target)
    {
        if (_subscriptionTypes is null || !_subscriptionTypes.TryGetValue(target.TypeName, out var typed)) return;
        typed.Remove(target);
        if (typed.Count == 0) _subscriptionTypes.Remove(target.TypeName);
    }

    private static void EndAtRoute(IGesChangeRoute route, GesSubscriptionTarget target)
    {
        try { route.Unsubscribe(target); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { }
    }

    // A detached or failed instance gives up its subscriptions in the order it subscribed them; every one is released, and
    // the first fatal error of a route or a native source is thrown afterwards.
    private void DetachSubscriptions(GesProgramInstance instance)
    {
        if (_instanceSubscriptions is null || !_instanceSubscriptions.Remove(instance.RegistrationId, out var held)) return;
        var targets = new List<KeyValuePair<GesSubscriptionTarget, long>>(held);
        targets.Sort(static (left, right) => left.Value.CompareTo(right.Value));
        GesFatalRuntimeException? fault = null;
        foreach (var pair in targets)
        {
            try { Release(pair.Key); }
            catch (GesFatalRuntimeException exception) { fault ??= exception; }
        }

        if (fault is not null) throw fault;
    }

    // A reset ends the instances' subscriptions in the order they began: holds of owned stores that no network connection
    // keeps end first, each affected native source hearing once, then the targets at their routes. Every one is released,
    // and the first fatal error is thrown afterwards.
    private void ClearSubscriptions()
    {
        _instanceSubscriptions?.Clear();
        GesFatalRuntimeException? fault = null;
        if (_ownedSubscriptions is { Count: > 0 } owned)
        {
            var entries = new List<KeyValuePair<GesSubscriptionTarget, (int Instances, int Connections, long Order)>>(owned);
            entries.Sort(static (left, right) => left.Value.Order.CompareTo(right.Value.Order));
            List<GesInternalStore>? changed = null;
            foreach (var pair in entries)
            {
                if (pair.Value.Instances == 0) continue;
                if (pair.Value.Connections > 0)
                {
                    owned[pair.Key] = (0, pair.Value.Connections, pair.Value.Order);
                    continue;
                }

                owned.Remove(pair.Key);
                if (Storage.Store(pair.Key.TypeName) is not { Subscriptions: > 0 } store) continue;
                store.Subscriptions--;
                if (!(changed ??= []).Contains(store)) changed.Add(store);
            }

            if (changed is not null)
                foreach (var store in changed)
                {
                    try { NotifyWatches(store); }
                    catch (GesFatalRuntimeException exception) { fault ??= exception; }
                }
        }

        if (_subscriptionCounts is { Count: > 0 } counts)
        {
            var ended = new List<KeyValuePair<GesSubscriptionTarget, (IGesChangeRoute Route, int Count, long Order)>>(counts);
            ended.Sort(static (left, right) => left.Value.Order.CompareTo(right.Value.Order));
            counts.Clear();
            _subscriptionTypes?.Clear();
            foreach (var pair in ended)
            {
                try { EndAtRoute(pair.Value.Route, pair.Key); }
                catch (GesFatalRuntimeException exception) { fault ??= exception; }
            }
        }

        if (fault is not null) throw fault;
    }

    // Whether the route keeps the whole store of a cached type current on its own (a static subscription of a network); a
    // failing route counts as false.
    private static bool RouteSubscribesStore(IGesChangeRoute route, string typeName, string projection)
    {
        try { return route.SubscribesStore(typeName, projection); }
        catch (GesFatalRuntimeException) { throw; }
        catch (Exception) { return false; }
    }

    // Whether a subscription the host holds covers a watch of a cached type: a store subscription covers everything, a root
    // subscription the root's parts and entries, an entry subscription the entry. With several views only a subscription of the
    // watch's view counts; without (null) every one does.
    private bool SubscriptionCovers(GesRoutedType routed, GesWatchMode mode, GesHandle? key, string? view)
    {
        var typeName = routed.Type.Name;
        if (_subscriptionTypes is null || !_subscriptionTypes.TryGetValue(typeName, out var targets)) return false;
        for (var index = 0; index < targets.Count; index++)
        {
            var target = targets[index];
            // A target that only the calling instance holds is gone once a function call unsubscribed it.
            if (_holds && _heldSubscriptions.TryGetValue(target, out var held) && !held && _subscriptionCounts![target].Count == 1) continue;
            if (Covers(target, routed.Type, mode, key, view)) return true;
        }

        return false;
    }

    // The same for the subscriptions a function call holds.
    private bool HeldSubscriptionCovers(GesRoutedType routed, GesWatchMode mode, GesHandle? key, string? view)
    {
        foreach (var (target, held) in _heldSubscriptions)
            if (held && string.Equals(target.TypeName, routed.Type.Name, StringComparison.Ordinal) && Covers(target, routed.Type, mode, key, view)) return true;
        return false;
    }

    private static bool Covers(GesSubscriptionTarget target, GesHandleType type, GesWatchMode mode, GesHandle? key, string? view)
    {
        if (view is not null && TargetView(target, type) != view) return false;
        if (target.Kind == GesSubscriptionKind.Store) return true;
        if (mode == GesWatchMode.Store) return false;
        return target.Kind == GesSubscriptionKind.Root ? GesHandle.KeyEquals(target.Handle!.Id, key!.Id) : mode == GesWatchMode.Entry && target.Handle!.Equals(key);
    }

    // The view a target of a type with several views names: its projection, or empty for the full state.
    private static string TargetView(GesSubscriptionTarget target, GesHandleType type)
        => string.Equals(target.Projection, type.StateName, StringComparison.Ordinal) ? "" : target.Projection;

    // Whether a target covers one entry: a store target every entry, a root target the root's parts and entries, an entry
    // target the entry.
    private static bool Covers(GesSubscriptionTarget target, GesHandle key) => target.Kind switch
    {
        GesSubscriptionKind.Store => true,
        GesSubscriptionKind.Root => GesHandle.KeyEquals(target.Handle!.Id, key.Id),
        _ => target.Handle!.Equals(key)
    };
}
