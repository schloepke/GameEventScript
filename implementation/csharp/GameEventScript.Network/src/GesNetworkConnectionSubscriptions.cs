// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// Store subscriptions across a connection (specs/Network.md#store-subscriptions): the receiver asks the owner to keep a
// target of its cache current; the owner answers with the initial state and then pushes each change of a covered entry.
public sealed partial class GesNetworkConnection
{
    // The answers of a subscribe frame on the wire.
    private const byte SubscriptionAccepted = 0;
    private const byte SubscriptionLimit = 1;
    private const byte SubscriptionMissing = 2;
    private const byte SubscriptionNotEnumerable = 3;

    private readonly int _maxSubscriptions;
    private readonly long _maxSubscribedBytes;

    // Owner: the accepted subscriptions of the other side on every store and the bytes of their initial states.
    private int _subscriberCount;
    private long _subscribedBytes;
    // Owner: the subscriptions on every store that wait for Own; they count against the subscription limit.
    private int _pendingSubscriberCount;

    // Receiver: the number of the last subscribe frame; numbers rise across the stores of the connection.
    private ulong _subscriptionNumber;

    /// <summary>
    /// Gets the listener an owner host registers with <see cref="GesHostBuilder.WithStoreListener"/> for each store this side
    /// owns: after each commit or report it pushes the changed entries the other side's store subscriptions cover as one
    /// pushed frame (specs/Network.md#store-subscriptions). A push that does not fit the send queue or a resolver that fails
    /// closes the connection as an answer does.
    /// </summary>
    public IGesStoreListener StoreListener => _changeEnd ??= new ChangeEnd(this);

    // Both sides once connected: each store of a subscribes route is subscribed as a whole under the reserved number 0
    // (specs/Network.md#static-subscriptions). The owner serves it at once, or once Own names the resolver; its initial state
    // thus precedes every message the owner sends afterwards. The receiver's host counts nothing.
    private void StartStaticSubscriptions()
    {
        for (var index = 0; index < _storeLinks.Length && State == GesNetworkState.Connected; index++)
        {
            var link = _storeLinks[index];
            if (!link.Store.Subscribed) continue;
            if (!link.Owner) link.Subscriptions[0] = (GesSubscriptionTarget.ForStore(link.Type.Name), false);
            else if (link.Binding is null) link.StaticPending = true;
            else ServeStaticSubscription(index, link);
        }
    }

    private void ServeStaticSubscription(int index, Link link)
    {
        link.StaticPending = false;
        Serving(link, () => Subscribe(index, link, 0, GesSubscriptionTarget.ForStore(link.Type.Name)));
    }

    // Owner: once Own names the resolver, serves the static subscription and then the waiting ones in arrival order.
    private void ServeWaitingSubscriptions(int index, Link link)
    {
        if (State != GesNetworkState.Connected) return;
        if (link.StaticPending) ServeStaticSubscription(index, link);
        if (link.Pending.Count == 0) return;
        var waiting = link.Pending.ToArray();
        link.Pending.Clear();
        _pendingSubscriberCount -= waiting.Length;
        foreach (var (number, target) in waiting)
            if (State != GesNetworkState.Connected || !Serving(link, () => Subscribe(index, link, number, target))) return;
    }

    // Receiver: whether the static subscription of a store keeps it current: declared before the handshake, afterwards while
    // the owner has not refused it and the connection lasts.
    private bool SubscribesStore(string typeName)
    {
        if (Network.FindStore(typeName) is not { } store) return false;
        var link = _storeLinks[store.Index];
        if (link.Owner || !link.Store.Subscribed) return false;
        return State < GesNetworkState.Connected || link.Subscriptions.ContainsKey(0);
    }

    // Receiver: sends a subscribe frame for a target of a store this side receives. False when the owner cannot be asked.
    private bool SendSubscribe(GesSubscriptionTarget target)
    {
        if (!Live || Network.FindStore(target.TypeName) is not { } store) return false;
        var link = _storeLinks[store.Index];
        if (link.Owner) return false;
        var kind = target.Kind switch { GesSubscriptionKind.Store => Link.StoreTarget, GesSubscriptionKind.Root => Link.RootTarget, _ => Link.EntryTarget };
        // A root needs a type with a part, an entry the part its type has; the owner would close the connection otherwise.
        if (kind == Link.RootTarget && link.Type.Part is null || kind == Link.EntryTarget && target.Handle!.HasPart != link.Type.Part is not null) return false;
        var number = _subscriptionNumber + 1;
        if (!WriteSubscribe(store.Index, number, target, true)) return false;
        _subscriptionNumber = number;
        link.Subscriptions[number] = (target, false);
        return true;
    }

    // Queues a subscribe frame; strict also applies the byte limit of the send queue.
    private bool WriteSubscribe(int index, ulong number, GesSubscriptionTarget target, bool strict)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.Subscribe);
        _storeFrame.WriteVarint(number);
        _storeFrame.WriteByte(target.Kind switch { GesSubscriptionKind.Store => Link.StoreTarget, GesSubscriptionKind.Root => Link.RootTarget, _ => Link.EntryTarget });
        if (target.Handle is { } handle) GesEntryDelta.WriteIdentity(_storeFrame, handle);
        if (!HasStoreRoom(_storeFrame.Length, strict)) return false;
        EnqueueStoreFrame(index, _storeFrame.Span);
        return true;
    }

    // Receiver: ends a subscription and tells the owner, if it can still be told.
    private void SendUnsubscribe(GesSubscriptionTarget target)
    {
        if (Network.FindStore(target.TypeName) is not { } store) return;
        var link = _storeLinks[store.Index];
        foreach (var pair in link.Subscriptions)
        {
            if (!pair.Value.Target.Equals(target)) continue;
            link.Subscriptions.Remove(pair.Key);
            if (Live && !WriteUnsubscribe(store.Index, pair.Key)) Fail(GesNetworkCodes.QueueFull);
            return;
        }
    }

    private bool WriteUnsubscribe(int index, ulong number)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.Unsubscribe);
        _storeFrame.WriteVarint(number);
        if (!HasStoreRoom(_storeFrame.Length, false)) return false;
        EnqueueStoreFrame(index, _storeFrame.Span);
        return true;
    }

    // Owner: reads a subscribe frame and answers it with the initial state and the answer frame.
    private bool ServeSubscribe(int index, Link link, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var number = cursor.ReadVarint();
        if (number <= link.LastNumber) return Fail(GesNetworkCodes.Malformed);
        link.LastNumber = number;
        var target = cursor.ReadByte() switch
        {
            Link.StoreTarget => GesSubscriptionTarget.ForStore(link.Type.Name),
            Link.RootTarget => GesSubscriptionTarget.ForHandle(GesEntryDelta.ReadRoot(ref cursor, link.Type), true),
            Link.EntryTarget => GesSubscriptionTarget.ForHandle(GesEntryDelta.ReadIdentity(ref cursor, link.Type), false),
            _ => null
        };

        if (target is null || !cursor.AtEnd) return Fail(GesNetworkCodes.Malformed);
        return Serving(link, () => Subscribe(index, link, number, target));
    }

    private bool Subscribe(int index, Link link, ulong number, GesSubscriptionTarget target)
    {
        if (link.Binding is not { } binding)
        {
            // Before Own the subscription waits, as a static one does; the waiting ones count against the limit.
            if (_subscriberCount + _pendingSubscriberCount >= _maxSubscriptions) return WriteSubscriptionAnswer(index, number, SubscriptionLimit);
            link.Pending.Add((number, target));
            _pendingSubscriberCount++;
            return true;
        }

        var identities = new List<GesHandle>();
        if (target.Kind == GesSubscriptionKind.Entry) identities.Add(target.Handle!);
        else
        {
            if (ListHandles(binding) is not { } handles) return WriteSubscriptionAnswer(index, number, SubscriptionNotEnumerable);
            foreach (var handle in handles)
            {
                if (handle is null || handle.TypeName != link.Type.Name) throw GesHandleStates.InvalidHandles(link.Type, "a handle of another type");
                var identity = handle.WithView(default, "");
                if (Link.Covers(target, identity)) identities.Add(identity);
            }

            // What the receiver holds and the owner no longer lists is removed by the initial state.
            foreach (var holding in link.Held.Values)
                if (Link.Covers(target, holding.Identity)) identities.Add(holding.Identity);
            identities.Sort((left, right) => left.CompareTo(right));
            var kept = 0;
            for (var position = 0; position < identities.Count; position++)
                if (kept == 0 || identities[kept - 1].CompareTo(identities[position]) != 0) identities[kept++] = identities[position];
            identities.RemoveRange(kept, identities.Count - kept);
        }

        ResolveStates(link, binding, identities);
        if (target.Kind == GesSubscriptionKind.Entry && !_storeUnchanged[0] && _storeStates[0].State.IsNothing && !_storeStates[0].NotVisible)
        {
            // A missing entry is refused; one the receiver holds is removed first. An entry that is not visible is accepted
            // with its notVisible marker as the initial state, as a subscription holds it when its entry leaves the view.
            if (link.Held.ContainsKey(GesStore.EntryId(identities[0])) && !ServeEntries(index, link, identities, false, Link.Entries, resolved: true)) return false;
            return WriteSubscriptionAnswer(index, number, SubscriptionMissing);
        }

        if (target.Kind != GesSubscriptionKind.Entry)
        {
            // The initial state lists the visible entries and markers only for what the receiver holds.
            var kept = 0;
            for (var position = 0; position < identities.Count; position++)
            {
                if (_storeStates[position].State.IsNothing && !link.Held.ContainsKey(GesStore.EntryId(identities[position]))) continue;
                identities[kept] = identities[position];
                _storeUnchanged[kept] = _storeUnchanged[position];
                _storeStates[kept++] = _storeStates[position];
            }

            identities.RemoveRange(kept, identities.Count - kept);
            _storeStates.RemoveRange(kept, _storeStates.Count - kept);
            _storeUnchanged.RemoveRange(kept, _storeUnchanged.Count - kept);
        }

        var bytes = 0L;
        for (var position = 0; position < _storeStates.Count; position++)
        {
            var state = _storeStates[position];
            // An entry answered unchanged is the one the receiver holds, with its encoding.
            if (_storeUnchanged[position]) bytes += link.Held[GesStore.EntryId(identities[position])].Encoded.Length;
            else if (!state.State.IsNothing) bytes += GesSchemaValues.Encode(link.Store.BoundView, state.State, link.Scratch);
        }
        if (_subscriberCount + _pendingSubscriberCount >= _maxSubscriptions || _subscribedBytes + bytes > _maxSubscribedBytes) return WriteSubscriptionAnswer(index, number, SubscriptionLimit);
        if (!ServeEntries(index, link, identities, false, Link.Entries, resolved: true) || !WriteSubscriptionAnswer(index, number, SubscriptionAccepted)) return false;
        link.Subscribers[number] = (target, bytes);
        _subscriberCount++;
        _subscribedBytes += bytes;
        link.Host?.HoldOwned(target);
        return true;
    }

    private bool WriteSubscriptionAnswer(int index, ulong number, byte answer)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.SubscriptionAnswer);
        _storeFrame.WriteVarint(number);
        _storeFrame.WriteByte(answer);
        return EnqueueOwnerFrame(index);
    }

    // Owner: ends a subscription; a number without one, such as a refused subscription's, is ignored.
    private bool ServeUnsubscribe(Link link, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var number = cursor.ReadVarint();
        if (!cursor.AtEnd || number > link.LastNumber) return Fail(GesNetworkCodes.Malformed);
        if (link.Subscribers.TryGetValue(number, out var subscriber))
        {
            link.Subscribers.Remove(number);
            ReleaseSubscriber(link, subscriber);
        }
        else
        {
            for (var position = 0; position < link.Pending.Count; position++)
            {
                if (link.Pending[position].Number != number) continue;
                link.Pending.RemoveAt(position);
                _pendingSubscriberCount--;
                break;
            }
        }

        return true;
    }

    private void ReleaseSubscriber(Link link, (GesSubscriptionTarget Target, long Bytes) subscriber)
    {
        _subscriberCount--;
        _subscribedBytes -= subscriber.Bytes;
        link.Host?.ReleaseOwned(subscriber.Target);
    }

    // Owner: pushes the changed entries of a store that the receiver's subscriptions cover as one pushed frame.
    private void PushChanges(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
    {
        if (!Live || typeName is null || Network.FindStore(typeName) is not { } store) return;
        var index = store.Index;
        var link = _storeLinks[index];
        if (!link.Owner || link.Binding is null || link.Subscribers.Count == 0) return;
        var identities = new List<GesHandle>();
        AddCovered(link, created, identities);
        AddCovered(link, changed, identities);
        AddCovered(link, removed, identities);
        if (identities.Count == 0) return;
        identities.Sort((left, right) => left.CompareTo(right));
        var kept = 0;
        for (var position = 0; position < identities.Count; position++)
            if (kept == 0 || identities[kept - 1].CompareTo(identities[position]) != 0) identities[kept++] = identities[position];
        identities.RemoveRange(kept, identities.Count - kept);
        Serving(link, () => ServeEntries(index, link, identities, true, Link.Pushed));
    }

    private static void AddCovered(Link link, IReadOnlyList<GesHandle>? handles, List<GesHandle> identities)
    {
        if (handles is null) return;
        foreach (var handle in handles)
        {
            if (handle is null || handle.TypeName != link.Type.Name) continue;
            var identity = handle.WithView(default, "");
            foreach (var subscriber in link.Subscribers.Values)
            {
                if (!Link.Covers(subscriber.Target, identity)) continue;
                identities.Add(identity);
                break;
            }
        }
    }

    // Receiver: reads the owner's answer to a subscription; a refusal ends it and is reported.
    private bool ReceiveSubscriptionAnswer(int index, Link link, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var number = cursor.ReadVarint();
        var answer = cursor.ReadByte();
        if (!cursor.AtEnd || answer > SubscriptionNotEnumerable || number == 0 && !link.Store.Subscribed || number > _subscriptionNumber) return Fail(GesNetworkCodes.Malformed);
        // An answer to a subscription this side ended already is ignored.
        if (!link.Subscriptions.TryGetValue(number, out var subscription)) return true;
        // The owner answers each subscription once; a second answer to an accepted one is malformed.
        if (subscription.Accepted) return Fail(GesNetworkCodes.Malformed);
        if (answer == SubscriptionAccepted)
        {
            link.Subscriptions[number] = (subscription.Target, true);
            // The initial state arrived before the answer; the receiving host takes its filtered watches' membership from it
            // once the embedding took the events before, so that their changes still fire against the membership they changed.
            if (_eventHead == _eventCount)
            {
                ReceivingHost?.AcceptSubscription(subscription.Target);
                return true;
            }

            return ReserveEvent(GesNetworkEventKind.None, index, 0, Counter.None, string.Empty, string.Empty, false, -1, 0, 0, out _, new AcceptedSubscription(number, subscription.Target))
                || Fail(GesNetworkCodes.QueueFull);
        }

        link.Subscriptions.Remove(number);
        var refusal = answer switch { SubscriptionLimit => GesSubscriptionRefusal.Limit, SubscriptionMissing => GesSubscriptionRefusal.Missing, _ => GesSubscriptionRefusal.NotEnumerable };
        return AddSubscriptionRefused(index, subscription.Target, refusal);
    }

    // An accepted answer that waits in the event queue behind the events received before it; taking it reports it to the
    // receiving host and yields no event, unless the subscription ended in the meantime.
    private sealed class AcceptedSubscription(ulong number, GesSubscriptionTarget target)
    {
        public ulong Number { get; } = number;

        public GesSubscriptionTarget Target { get; } = target;
    }

    // Receiver: takes a waiting acceptance from the event queue and reports it when its subscription still lasts.
    private void TakeAcceptedSubscription(int index, AcceptedSubscription accepted)
    {
        if (_storeLinks[index].Subscriptions.TryGetValue(accepted.Number, out var subscription) && subscription.Accepted)
            ReceivingHost?.AcceptSubscription(accepted.Target);
    }

    // Receiver: a refusal ends the subscription in the receiving host itself; the event informs the embedding.
    private bool AddSubscriptionRefused(int index, GesSubscriptionTarget target, GesSubscriptionRefusal refusal)
    {
        ReceivingHost?.RefuseSubscription(target, refusal);
        return ReserveEvent(GesNetworkEventKind.SubscriptionRefused, index, 0, Counter.None, string.Empty, string.Empty, false, -1, 0, (long)refusal, out _, target)
            || Fail(GesNetworkCodes.QueueFull);
    }

    // Receiver: collects the pages of a pushed frame, counted against the cache bytes; the final one applies them as one state.
    private bool ReceivePushed(int index, Link link, ReadOnlySpan<byte> message)
    {
        if (message.Length < 2 || message[1] > 1) return Fail(GesNetworkCodes.Malformed);
        link.PushedPages.Add(message.ToArray());
        link.PushedBytes += message.Length;
        _storeIndexBytes += message.Length;
        if (_storeBytes + _storeIndexBytes > _maxStoreBytes && !FitPendingStoreBytes()) return false;
        if (message[1] == 0) return true;

        var pages = link.PushedPages.ToArray();
        link.PushedPages.Clear();
        _storeIndexBytes -= link.PushedBytes;
        link.PushedBytes = 0;
        var received = new ReceivedEntries();
        link.Misses.Clear();
        link.MissIds.Clear();
        foreach (var page in pages)
            if (!ReadEntries(link, page.AsSpan(2), received)) return false;
        return ApplyEntries(index, link, received, true);
    }

    // Receiver: whether a subscription covers an entry; accepted only counts the ones the owner accepted.
    private static bool Subscribed(Link link, GesHandle identity, bool accepted)
    {
        foreach (var subscription in link.Subscriptions.Values)
            if ((subscription.Accepted || !accepted) && Link.Covers(subscription.Target, identity)) return true;
        return false;
    }

    // Receiver: whether a subscription the owner has not answered yet covers an entry, whose initial state it may be.
    private static bool Unanswered(Link link, GesHandle identity)
    {
        if (link.Subscriptions.Count == 0) return false;
        foreach (var subscription in link.Subscriptions.Values)
            if (!subscription.Accepted && Link.Covers(subscription.Target, identity)) return true;
        return false;
    }

    // Receiver: when the cache cannot free enough bytes, refuses the newest subscription with limit, which makes the entries
    // it alone covered evictable. False when there is none left to refuse or the connection closed.
    private bool RefuseNewestSubscription()
    {
        var newest = 0UL;
        var found = -1;
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            if (link.Owner || link.Subscriptions.Count == 0) continue;
            foreach (var number in link.Subscriptions.Keys)
            {
                // Numbers above 0 rise across the stores; the static subscriptions share 0, the later store's counts as newer.
                if (found >= 0 && number < newest) continue;
                newest = number;
                found = index;
            }
        }

        if (found < 0) return false;
        var target = _storeLinks[found].Subscriptions[newest].Target;
        _storeLinks[found].Subscriptions.Remove(newest);
        if (!WriteUnsubscribe(found, newest)) return Fail(GesNetworkCodes.QueueFull);
        return AddSubscriptionRefused(found, target, GesSubscriptionRefusal.Limit);
    }

    // A closed connection ends every subscription: the owner releases what its host counts, the receiver forgets them.
    private void EndStoreSubscriptions()
    {
        foreach (var link in _storeLinks)
        {
            foreach (var subscriber in link.Subscribers.Values) ReleaseSubscriber(link, subscriber);
            link.Subscribers.Clear();
            link.Pending.Clear();
            link.Subscriptions.Clear();
            link.PushedPages.Clear();
            _storeIndexBytes -= link.PushedBytes;
            link.PushedBytes = 0;
        }

        _pendingSubscriberCount = 0;
    }
}
