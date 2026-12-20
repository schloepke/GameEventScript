// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Network;

// The state of one store on one connection (specs/Network.md#stores): at the owner the resolver and the version of each entry the
// receiver holds, at the receiver the cache with its pending fetches and requests.
internal sealed class GesNetworkStoreLink
{
    // The store frame kinds (specs/Network.md#store-frames).
    internal const byte IndexRequest = 0;
    internal const byte IndexAnswer = 1;
    internal const byte ResolveRequest = 2;
    internal const byte Entries = 3;
    internal const byte Forget = 4;
    internal const byte ChangeRequest = 5;
    internal const byte ChangeAnswer = 6;
    internal const byte Compensate = 7;
    internal const byte CompensationAnswer = 8;
    internal const byte Subscribe = 9;
    internal const byte Unsubscribe = 10;
    internal const byte SubscriptionAnswer = 11;
    internal const byte Pushed = 12;

    // The target kinds of a subscribe frame.
    internal const byte StoreTarget = 0;
    internal const byte RootTarget = 1;
    internal const byte EntryTarget = 2;

    // The longest module name of an index request, in UTF-8 bytes.
    internal const int MaxModuleBytes = 256;

    // The room a frame header takes besides a module name: the kind, the final flag and the count.
    internal const int HeaderBytes = 1 + 1 + 10;

    private byte[]? _deltaScratch;

    internal GesNetworkStoreLink(GesNetworkStore store, GesNetworkStore[] views, bool owner, long frameLimit)
    {
        Store = store;
        Views = views;
        Owner = owner;
        FrameLimit = (int)frameLimit;
        Projection = ReferenceEquals(store.View.Declaration, store.Type.Resolved.State) ? null : store.View;
        Asked = views.Length == 1 ? Projection : null;
        Cache = EmptyCache();
    }

    // An empty cache of the store's view.
    internal GesStore EmptyCache() => GesStore.Cache(Store.Type, Store.View.Declaration);

    internal GesNetworkStore Store { get; }

    internal GesHandleType Type => Store.Type;

    // The stores of the type, one per view the network lists, in store order; all have the same owner.
    internal GesNetworkStore[] Views { get; }

    // Whether the network lists several views of the type: each is a store of its own, while one resolver answers the full state
    // for all of them (specs/Network.md#push-work).
    internal bool Several => Views.Length > 1;

    // Whether this side owns the objects and answers the other side's requests.
    internal bool Owner { get; }

    // The largest store frame either side sends.
    internal int FrameLimit { get; }

    // The projection the store's entries show; null for the full state.
    internal GesSchema? Projection { get; }

    // The projection the owner's resolver is asked for: the store's with one view, none with several.
    internal GesSchema? Asked { get; }

    // Owner: the resolver of the type and the party it answers for; null until Own.
    internal GesHandleBinding? Binding { get; set; }

    internal int Party { get; set; }

    // Owner: the leases that are the source of a lease type's store; null for every other store.
    internal GesNetworkLeaseSession? Leases { get; set; }

    // Owner: the first view of the leased type for a lease type's store, whose entries the other side sees only with the entry
    // they stand for; null for every other store.
    internal GesNetworkStoreLink? LeaseRoot { get; set; }

    // Owner: what the receiver holds of each entry, by the number of the entry's slot in the owner entry table
    // (GesNetworkOwnerEntries): the encoding, shared with every connection that holds the same state, and the version the
    // resolver answered for it, which the next resolve of the entry passes as the held version.
    internal Dictionary<int, GesNetworkHeld> Held { get; } = [];

    // Owner: what the receiver holds of the entry of a slot, null when it holds none.
    internal GesNetworkHeld? HeldOf(GesNetworkOwnerSlot? slot)
        => slot is not null && Held.TryGetValue(slot.Number, out var held) && ReferenceEquals(held.Slot, slot) ? held : null;

    // Owner: the host that counts the subscribed targets as watches of its store; null when Own named none.
    internal GameEventScriptHost? Host { get; set; }

    // Owner: the accepted subscriptions of the receiver by their number, with the encoded bytes of their initial state.
    internal SortedDictionary<ulong, (GesSubscriptionTarget Target, long Bytes)> Subscribers { get; } = new();

    // Owner: the coverage of the subscriptions, which a push round tests each changed entry against: whether one covers the
    // whole store, else the targets of all of them. Kept up to date as subscriptions start and end without walking all of
    // them: a count of the store-wide ones, and the other targets, which an end marks stale and the next push round rebuilds
    // once, unless the ended target was the last one added.
    private readonly List<GesSubscriptionTarget> _targets = [];
    private int _storeSubscribers;
    private bool _targetsStale;

    internal bool CoversStore => _storeSubscribers > 0;

    internal List<GesSubscriptionTarget> Targets
    {
        get
        {
            if (_targetsStale)
            {
                _targets.Clear();
                foreach (var subscriber in Subscribers.Values)
                    if (subscriber.Target.Kind != GesSubscriptionKind.Store) _targets.Add(subscriber.Target);
                _targetsStale = false;
            }

            return _targets;
        }
    }

    // Owner: starts, ends or ends all subscriptions of the receiver.
    internal void AddSubscriber(ulong number, GesSubscriptionTarget target, long bytes)
    {
        if (Subscribers.TryGetValue(number, out var replaced)) Uncover(replaced.Target);
        Subscribers[number] = (target, bytes);
        if (target.Kind == GesSubscriptionKind.Store) _storeSubscribers++;
        else if (!_targetsStale) _targets.Add(target);
    }

    internal void RemoveSubscriber(ulong number)
    {
        if (!Subscribers.TryGetValue(number, out var removed)) return;
        Subscribers.Remove(number);
        Uncover(removed.Target);
    }

    internal void ClearSubscribers()
    {
        Subscribers.Clear();
        _targets.Clear();
        _storeSubscribers = 0;
        _targetsStale = false;
    }

    private void Uncover(GesSubscriptionTarget target)
    {
        if (target.Kind == GesSubscriptionKind.Store) _storeSubscribers--;
        else if (!_targetsStale && _targets.Count > 0 && _targets[_targets.Count - 1].Equals(target)) _targets.RemoveAt(_targets.Count - 1);
        else _targetsStale = true;
    }

    // Owner: whether the static subscription of the store waits for Own to name a resolver.
    internal bool StaticPending { get; set; }

    // Owner: the receiver's subscriptions that arrived before Own named a resolver, in arrival order; Own serves them.
    internal List<(ulong Number, GesSubscriptionTarget Target)> Pending { get; } = [];

    // Owner: the highest subscription number the receiver used; each subscribe frame names a higher one.
    internal ulong LastNumber { get; set; }

    // Receiver: the subscriptions sent to the owner by number, accepted or still unanswered.
    internal SortedList<ulong, (GesSubscriptionTarget Target, bool Accepted)> Subscriptions { get; } = new();

    // Receiver: the pages of a pushed frame received so far, and their bytes.
    internal List<byte[]> PushedPages { get; } = [];

    internal long PushedBytes { get; set; }

    // Owner: requests that wait for room in the send queue, in arrival order.
    internal Queue<byte[]> Deferred { get; } = new();

    // Receiver: the cache, replaced by a new store on each change.
    internal GesStore Cache { get; set; }

    // Receiver: the modules of the index requests not yet answered completely, in request order.
    internal Queue<string> Fetches { get; } = new();

    // Receiver: the items of the index answer being received.
    internal List<GesEntryItem> IndexItems { get; } = [];

    // Receiver: the ids of the entries requested and not yet answered.
    internal HashSet<string> Requested { get; } = new(StringComparer.Ordinal);

    // Receiver: the identities a held message waits for whose resolve request found no room in the send queue; they are
    // requested once it has room.
    internal List<GesHandle> Unsent { get; } = [];

    internal HashSet<string> UnsentIds { get; } = new(StringComparer.Ordinal);

    // Receiver: the bytes of the index answer pages received so far.
    internal long IndexBytes { get; set; }

    // The identities collected for one request or one sent value, without repeats.
    internal List<GesHandle> Misses { get; } = [];

    internal HashSet<string> MissIds { get; } = new(StringComparer.Ordinal);

    // Receiver: the encoded bytes the cache holds.
    internal long Bytes { get; set; }

    // Receiver: the resolver programs read the cache through.
    internal IGesHandleResolver? Resolver { get; set; }

    // Receiver: the ids a held message waits for, answered pending until a repeated ask reads them; never evicted.
    internal HashSet<string> Awaited { get; } = new(StringComparer.Ordinal);

    // Receiver: the waiters to notify once a requested entry arrives.
    internal List<IGesHandleWaiter> Waiters { get; } = [];

    // Receiver: the use stamp of each cached entry, the last read or receipt; the lowest is evicted first.
    internal Dictionary<string, long> Uses { get; } = new(StringComparer.Ordinal);

    // Receiver: the ids evicted and forgotten towards the owner until a full entry or a marker answers them again.
    internal HashSet<string> Forgotten { get; } = new(StringComparer.Ordinal);

    // Receiver: a buffer of the view's largest encoding, at most a frame.
    internal byte[] DeltaScratch => _deltaScratch ??= new byte[ScratchLength];

    private int ScratchLength => (int)Math.Min(Store.BoundView.MaxByteCount, FrameLimit);

    // The largest store frame of a network: room for its largest entry and a header, at least 64 KiB; 0 without stores.
    internal static long FrameLimitOf(GesBoundNetwork network)
    {
        if (network.Stores.Count == 0) return 0;
        long limit = 65536;
        foreach (var store in network.Stores)
        {
            var id = GesEntryDelta.IdForm(store.Type);
            var longest = Math.Max(id.IsText ? id.MaxLength : 0, store.Type.Part is { IsText: true } part ? part.MaxLength : 0);
            var key = 1 + Math.Max(10, 5 + Math.Min(longest, GesNetworkOptions.MaximumBytes));
            // An identity of two keys, the form, the content hash, a native version and the payload with its length.
            var entry = 2 * key + 1 + 32 + 34 + 10 + Math.Min(store.BoundView.MaxByteCount, GesNetworkOptions.MaximumBytes);
            limit = Math.Max(limit, entry + 512);
        }

        return Math.Min(limit, GesNetworkOptions.MaximumBytes);
    }

    // Whether a subscription target covers an entry: a store target every entry, a root target the parts with its id, an
    // entry target its own entry.
    internal static bool Covers(GesSubscriptionTarget target, GesHandle identity) => target.Kind switch
    {
        GesSubscriptionKind.Store => true,
        GesSubscriptionKind.Root => GesHandle.KeyEquals(target.Handle!.Id, identity.Id),
        _ => target.Handle!.Equals(identity)
    };

    // Whether an entry id lies in a module: every id for the empty module name.
    internal static bool InModule(string id, string module)
        => module.Length == 0 || (id.Length > module.Length && id[module.Length] == '.' && id.StartsWith(module, StringComparison.Ordinal));
}
