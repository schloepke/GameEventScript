// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using Link = GameEventScript.Network.GesNetworkStoreLink;

namespace GameEventScript.Network;

// The stores of a connection (specs/Network.md#stores): the owner answers index and resolve requests with entries and
// sends the entries a sent value names; the receiver keeps the cache a program reads through its resolver.
public sealed partial class GesNetworkConnection
{
    private static readonly GesSourceLocation NetworkOrigin = new("network");
    private static readonly HashSet<string> NoIds = new(StringComparer.Ordinal);

    private readonly Link[] _storeLinks;
    private readonly long _maxStoreBytes;

    // The reliable serial behind the last queued store frame: a latest message set now waits until it is written.
    private long _storeBarrier;

    // The bytes of deferred owner requests and the encoded bytes all receiver caches hold.
    private long _storeDeferredBytes;
    private long _storeBytes;
    // The bytes of every unfinished index; together with the cache bytes they make the account the store limit bounds.
    private long _storeIndexBytes;

    private readonly GesWireBuffer _storeFrame = new();
    private readonly GesWireBuffer _storeBody = new();
    private readonly GesWireBuffer _storeEntry = new();
    private readonly GesHandleResolveBatch _storeBatch = new();
    private readonly List<GesHandleState> _storeStates = [];

    // Per entry of _storeStates, whether the resolver answered it unchanged, and the owner entry table's entry of a state.
    private readonly List<bool> _storeUnchanged = [];
    private readonly List<GesNetworkOwnedState?> _storeOwned = [];

    // Owner: the ids of the identities a resolver lists for an index.
    private readonly HashSet<string> _storeListed = new(StringComparer.Ordinal);
    private readonly List<GesEntryChange> _storeChanges = [];

    // The entries of the applied store that the last apply evicted, in identity order, for its update event.
    private readonly List<GesStoreRemoval> _storeEvicted = [];
    private readonly List<GesHandle> _storeIdentities = [];
    private int _storeCount;

    // While a send queues its companion state, the changes of what the receiver holds, so that a send whose message and
    // frames do not fit the send queue can take them back (SendState).
    private readonly List<(Link Link, GesNetworkHeld Holding, bool Held, GesNetworkEncoding Encoding, GesValue Answer)> _stateUndo = [];
    private bool _sendingState;

    // For tests: the store link of the store with index.
    internal Link StoreLinkAt(int index) => _storeLinks[index];

    // The use clock of the receiver caches: each read or receipt of an entry takes the next stamp.
    private long _storeClock;

    /// <summary>
    /// Registers the resolver that answers the other side's index and resolve requests for a store this side owns, and whose
    /// states a value sent on a route with <c>sending state</c> carries. One call serves every view the network lists of the type;
    /// with several, each resolve call asks for the full state, which the connection filters and projects for each view
    /// (specs/Network.md#push-work). A later call replaces the resolver.
    /// </summary>
    /// <param name="type">The handle type of a store this side owns.</param>
    /// <param name="resolver">The resolver; its <see cref="IGesHandleResolver.Handles(GesHandle?)"/> lists the store's objects.</param>
    /// <param name="party">The party passed to every resolve call.</param>
    /// <param name="host">
    /// The host that keeps the store, or <see langword="null"/>. The other side's accepted store subscriptions count as
    /// owned subscriptions of this host while they last (specs/Network.md#store-subscriptions). Pass it on the first call:
    /// a later call does not move the subscriptions already counted.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="resolver"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The network has no store of the type that this side owns, the store is served from leases (<see cref="UseLeases"/>,
    /// <see cref="GesNetworkServerEnd.AddLeases"/>), or the resolver is a cache
    /// (<see cref="GesHandleAuthority.Cache"/>), which never makes a side the owner (specs/Language.md#ownership), or the
    /// store accepts changes and the party is less than 1, since it authors the other side's change requests.
    /// </exception>
    public void Own(GesHandleType type, IGesHandleResolver resolver, int party = 0, GameEventScriptHost? host = null)
    {
        if (resolver is null) throw new ArgumentNullException(nameof(resolver));
        if (resolver.Authority != GesHandleAuthority.Authoritative)
            throw new ArgumentException("The side that owns a store reads it from an authoritative source, not a cache.", nameof(resolver));
        if (type is null) throw new ArgumentNullException(nameof(type));
        var views = Network.Views(type.Name);
        if (views.Length == 0 || !_storeLinks[views[0].Index].Owner) throw NoStore(type.Name, true);
        if (_storeLinks[views[0].Index].Leases is not null) throw new ArgumentException($"The store of '@{type.Name}' is served from its leases.", nameof(type));
        var subscribed = false;
        foreach (var view in views)
        {
            if (view.AcceptsChanges && party < 1)
                throw new ArgumentException("A store that accepts changes names the other side's party, at least 1, as their author.", nameof(party));
            subscribed |= _storeLinks[view.Index].Subscribers.Count > 0;
        }

        var binding = new GesHandleBinding(views[0].Type, resolver);
        foreach (var view in views)
        {
            var link = _storeLinks[view.Index];
            link.Binding = binding;
            link.Party = party;
            if (!subscribed) link.Host = host;
        }

        foreach (var view in views) ServeWaitingSubscriptions(view.Index, _storeLinks[view.Index]);
        // Without a source of the leased type no lease is visible, so now some may be.
        if (views[0].Type.LeaseTypeName is { } lease && Live && Network.Views(lease) is { Length: > 0 } leases) RetestStore(_storeLinks[leases[0].Index], leases[0].Index);
    }

    /// <summary>
    /// Asks the owner for the index of a module of a store this side receives: the identity and version of each object. The
    /// receiver then requests the entries that are new or changed and drops those no longer listed; a
    /// <see cref="GesNetworkEventKind.StoreUpdated"/> event follows. Never throws for the connection's state.
    /// </summary>
    /// <param name="type">The handle type of a store the other side owns.</param>
    /// <param name="module">The module whose entries are listed, such as <c>drone</c>; empty for every entry.</param>
    /// <param name="projection">The view's name without <c>:</c>: a projection, or the state schema for the full state; empty for
    /// the full state or else the only view (specs/Network.md#choosing-a-view).</param>
    /// <returns>The send status.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The network has no such store that this side receives, or the module name is longer than 256 UTF-8 bytes.</exception>
    public GesNetworkSendStatus Fetch(GesHandleType type, string module, string projection = "")
    {
        if (module is null) throw new ArgumentNullException(nameof(module));
        var link = StoreLink(type, projection, out var index);
        if (Encoding.UTF8.GetByteCount(module) > Link.MaxModuleBytes) throw new ArgumentException("The module name is longer than 256 UTF-8 bytes.", nameof(module));
        if (!Live) return GesNetworkSendStatus.NotConnected;
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.IndexRequest);
        _storeFrame.WriteText(module);
        if (!HasStoreRoom(_storeFrame.Length, true)) return GesNetworkSendStatus.QueueFull;
        EnqueueStoreFrame(index, _storeFrame.Span);
        link.Fetches.Enqueue(module);
        return GesNetworkSendStatus.Queued;
    }

    /// <summary>
    /// Requests the entries of handles of stores this side receives, as a program's miss does; handles already requested are
    /// skipped. Never throws for the connection's state.
    /// </summary>
    /// <param name="handles">The handles; versions and projections are ignored.</param>
    /// <param name="projection">The view's name without <c>:</c>: a projection, or the state schema for the full state; empty for
    /// the full state or else the only view (specs/Network.md#choosing-a-view).</param>
    /// <returns>The send status.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handles"/>, one of its handles or <paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A handle's type has no such store this side receives.</exception>
    public GesNetworkSendStatus Resolve(IReadOnlyList<GesHandle> handles, string projection = "")
    {
        if (handles is null) throw new ArgumentNullException(nameof(handles));
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        var links = new int[handles.Count];
        for (var position = 0; position < handles.Count; position++)
        {
            if (handles[position] is not { } handle) throw new ArgumentNullException(nameof(handles));
            links[position] = StoreIndex(handle.TypeName, false, projection);
        }

        if (!Live) return GesNetworkSendStatus.NotConnected;
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            link.Misses.Clear();
            link.MissIds.Clear();
            for (var position = 0; position < handles.Count; position++)
                if (links[position] == index) AddMiss(link, handles[position]);
            var status = RequestEntries(index, link, true);
            if (status != GesNetworkSendStatus.Queued) return status;
        }

        return GesNetworkSendStatus.Queued;
    }

    /// <summary>Gets the current cache of a store this side receives; each change replaces it by a new store.</summary>
    /// <param name="type">The handle type of a store the other side owns.</param>
    /// <param name="projection">The view's name without <c>:</c>: a projection, or the state schema for the full state; empty for
    /// the full state or else the only view (specs/Network.md#choosing-a-view).</param>
    /// <returns>The cache.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> or <paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The network has no such store that this side receives.</exception>
    public GesStore Store(GesHandleType type, string projection = "") => StoreLink(type, projection, out _).Cache;

    /// <summary>
    /// Gets the resolver a host registers for a handle type this side receives, one for all its views. It answers from the cache of
    /// the view the read handle reads (specs/Network.md#reading-handles); a miss answers missing and requests the entry, so a later
    /// read finds it. A handle that no listed view covers is answered as not visible.
    /// </summary>
    /// <param name="type">The handle type of a store the other side owns.</param>
    /// <returns>The resolver, the same on each call.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The network has no store of the type that this side receives.</exception>
    public IGesHandleResolver Resolver(GesHandleType type)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        var views = Network.Views(type.Name);
        if (views.Length == 0 || _storeLinks[views[0].Index].Owner) throw NoStore(type.Name, false);
        return _storeLinks[views[0].Index].Resolver ??= new StoreResolver(this, views);
    }

    // The store of a view of a type this side receives.
    private Link StoreLink(GesHandleType type, string projection, out int index)
    {
        if (type is null) throw new ArgumentNullException(nameof(type));
        if (projection is null) throw new ArgumentNullException(nameof(projection));
        index = StoreIndex(type.Name, false, projection);
        return _storeLinks[index];
    }

    private int StoreIndex(string typeName, bool owner, string projection = "")
        => FindView(typeName, projection) is { } store && _storeLinks[store.Index].Owner == owner ? store.Index : throw NoStore(typeName, owner, projection);

    // The store of exactly the named view, or without a name the full state's, else the only one; null without it
    // (specs/Network.md#choosing-a-view).
    private GesNetworkStore? FindView(string typeName, string projection)
        => projection.Length == 0 ? Network.FindStore(typeName) : Network.FindStore(typeName, projection);

    private static ArgumentException NoStore(string typeName, bool owner, string projection = "")
        => new($"The network has no store of @{typeName}{(projection.Length == 0 ? "" : "(:" + projection + ")")} that this side {(owner ? "owns" : "receives")}.");

    // Whether a latest slot's message waits for store frames queued before it (specs/Network.md#store-frames).
    private bool Barred(GesNetworkLatestSlot slot) => !slot.Started && slot.Barrier > _sendReliable.WrittenSerial;

    // Handles a complete store frame. False when it closed the connection.
    private bool ReceiveStoreFrame(int index, ReadOnlySpan<byte> message)
    {
        var link = _storeLinks[index];
        if (message.Length == 0) return Fail(GesNetworkCodes.Malformed);
        var kind = message[0];
        if (kind == Link.Forget)
        {
            if (!link.Owner) return Fail(GesNetworkCodes.Malformed);
            try
            {
                return ReceiveForget(link, message);
            }
            catch (Exception exception) when (exception is GesWireException or GesVmException or ArgumentException or InvalidOperationException)
            {
                return Fail(GesNetworkCodes.Malformed);
            }
        }

        if (kind is Link.ChangeRequest or Link.ChangeAnswer or Link.Compensate or Link.CompensationAnswer) return ReceiveChangeFrame(index, link, message);
        // Subscribe and unsubscribe frames wait behind deferred requests like them, so the owner keeps their order.
        var request = kind is Link.IndexRequest or Link.ResolveRequest or Link.Subscribe or Link.Unsubscribe;
        var answer = kind is Link.IndexAnswer or Link.Entries or Link.SubscriptionAnswer or Link.Pushed;
        if (!(request && link.Owner) && !(answer && !link.Owner)) return Fail(GesNetworkCodes.Malformed);
        if (request && (link.Deferred.Count > 0 || _sendReliable.Bytes >= _maxSendQueue))
        {
            // The send queue is full: the request waits, counted against the pending receive bytes.
            _storeDeferredBytes += message.Length;
            if (_storeDeferredBytes > _maxPending) return Fail(GesNetworkCodes.QueueFull);
            link.Deferred.Enqueue(message.ToArray());
            return true;
        }

        try
        {
            return request ? ServeRequest(index, link, message) : kind switch
            {
                Link.IndexAnswer => ReceiveIndex(index, link, message),
                Link.SubscriptionAnswer => ReceiveSubscriptionAnswer(index, link, message),
                Link.Pushed => ReceivePushed(index, link, message),
                _ => ReceiveEntries(index, link, message)
            };
        }
        catch (GesWireException exception)
        {
            return Fail(GesNetworkCodes.Malformed, exception.Message);
        }
        catch (Exception exception) when (exception is GesVmException or ArgumentException or InvalidOperationException)
        {
            // A frame that is well formed on the wire but names no valid content closes the connection as well.
            return Fail(GesNetworkCodes.Malformed);
        }
    }

    // Serves deferred requests while the send queue has room and sends the resolve requests a full queue left unsent; called
    // before a connected packet is written.
    private void ServeDeferred()
    {
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            if (link.Unsent.Count > 0 && _sendReliable.Count < GesNetworkSendQueue.MaximumReliable) RequestUnsent(index, link);
            while (link.Deferred.Count > 0 && _sendReliable.Bytes < _maxSendQueue && State == GesNetworkState.Connected)
            {
                var message = link.Deferred.Dequeue();
                _storeDeferredBytes -= message.Length;
                try
                {
                    if (!ServeRequest(index, link, message)) return;
                }
                catch (GesWireException exception)
                {
                    Fail(GesNetworkCodes.Malformed, exception.Message);
                    return;
                }
                catch (Exception exception) when (exception is GesVmException or ArgumentException or InvalidOperationException)
                {
                    Fail(GesNetworkCodes.Malformed);
                    return;
                }
            }
        }
    }

    // Owner: reads a request and answers it.
    private bool ServeRequest(int index, Link link, ReadOnlySpan<byte> message)
    {
        if (message[0] == Link.Subscribe) return ServeSubscribe(index, link, message);
        if (message[0] == Link.Unsubscribe) return ServeUnsubscribe(link, message);
        var cursor = new GesWireCursor(message.Slice(1));
        if (message[0] == Link.IndexRequest)
        {
            var module = cursor.ReadText(Link.MaxModuleBytes);
            if (!cursor.AtEnd) return Fail(GesNetworkCodes.Malformed);
            return Serving(link, () => ServeIndex(index, link, module));
        }

        var count = cursor.ReadCount(message.Length);
        _storeIdentities.Clear();
        for (var position = 0; position < count; position++) _storeIdentities.Add(GesEntryDelta.ReadIdentity(ref cursor, link.Type));
        if (!cursor.AtEnd) return Fail(GesNetworkCodes.Malformed);
        return Serving(link, () => ServeEntries(index, link, _storeIdentities, false));
    }

    // Owner: forgets the entries the receiver evicted from its cache, so later answers send them in full. A forget frame
    // sends nothing, so it never waits for room in the send queue.
    private bool ReceiveForget(Link link, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var count = cursor.ReadCount(message.Length);
        if (count == 0) return Fail(GesNetworkCodes.Malformed);
        _storeIdentities.Clear();
        for (var position = 0; position < count; position++) _storeIdentities.Add(GesEntryDelta.ReadIdentity(ref cursor, link.Type));
        if (!cursor.AtEnd) return Fail(GesNetworkCodes.Malformed);
        var entries = OwnerEntries(link);
        foreach (var identity in _storeIdentities)
            if (link.HeldOf(entries.Find(GesStore.EntryId(identity))) is { } held) Unhold(link, held);
        _storeIdentities.Clear();
        return true;
    }

    // Runs an owner answer: a failing resolver or an entry that fits no frame closes the connection. The detail the peer
    // receives names the type; the error's message stays on this side as the closed event's cause.
    private bool Serving(GesNetworkStoreLink link, Func<bool> serve)
    {
        var share = OwnerShare;
        if (share is not null) share.Depth++;
        try
        {
            return serve();
        }
        catch (Exception exception) when (exception is GesVmException or GesWireException or ArgumentException or InvalidOperationException)
        {
            return FailStore(link, exception);
        }
        finally
        {
            share?.Leave();
        }
    }

    // The description of an error that failed a store: a runtime failure's code and message, followed by the message of
    // the error that caused it, such as the resolver's own; any other error's message.
    private static string Cause(Exception exception) => exception is GesFatalRuntimeException fatal
        ? fatal.Diagnostic.Code + ": " + fatal.Diagnostic.Message + (exception.InnerException is { } inner ? " " + inner.Message : "")
        : exception.Message;

    // Owner: answers an index request with pages of the identities and versions of the module's visible objects.
    private bool ServeIndex(int index, Link link, string module)
    {
        _storeIdentities.Clear();
        if (link.Binding is { } binding)
        {
            foreach (var handle in ListHandles(binding) ?? [])
            {
                if (handle is null || handle.TypeName != link.Type.Name) throw GesHandleStates.InvalidHandles(link.Type, "a handle of another type");
                var identity = handle.WithView(default, "");
                if (Link.InModule(GesStore.EntryId(identity), module)) _storeIdentities.Add(identity);
            }

            _storeIdentities.Sort((left, right) => left.CompareTo(right));
            var kept = 0;
            for (var position = 0; position < _storeIdentities.Count; position++)
                if (kept == 0 || _storeIdentities[kept - 1].CompareTo(_storeIdentities[position]) != 0) _storeIdentities[kept++] = _storeIdentities[position];
            _storeIdentities.RemoveRange(kept, _storeIdentities.Count - kept);
            ResolveStates(link, binding, _storeIdentities);
            // Entries no connection holds of objects the resolver no longer lists leave the owner entry table.
            _storeListed.Clear();
            foreach (var identity in _storeIdentities) _storeListed.Add(GesStore.EntryId(identity));
            OwnerEntries(link).Prune(module, _storeListed);
            _storeListed.Clear();
        }

        var listed = new HashSet<string>(StringComparer.Ordinal);
        var entries = OwnerEntries(link);
        _storeBody.Clear();
        _storeCount = 0;
        for (var position = 0; position < _storeIdentities.Count; position++)
        {
            var unchanged = _storeUnchanged[position];
            if (_storeOwned[position] is null && !unchanged) continue;
            var identity = _storeIdentities[position];
            var id = GesStore.EntryId(identity);
            listed.Add(id);
            _storeEntry.Clear();
            // An entry the resolver answered unchanged has the entry hash the receiver holds; the table hashes each state once.
            var version = unchanged ? link.HeldOf(entries.Find(id))!.Encoding.Hash : entries.Encode(_storeOwned[position]!).Hash;
            GesEntryDelta.WriteIndexItem(_storeEntry, identity, version);
            if (_storeBody.Length + _storeEntry.Length + Link.HeaderBytes + Link.MaxModuleBytes + 2 > link.FrameLimit && !WriteIndexPage(index, link, module, false)) return false;
            _storeBody.WriteBytes(_storeEntry.Span);
            _storeCount++;
        }

        // The receiver drops what the index no longer lists, so the owner forgets it too.
        List<GesNetworkHeld>? forgotten = null;
        foreach (var held in link.Held.Values)
            if (Link.InModule(held.Slot.Id, module) && !listed.Contains(held.Slot.Id)) (forgotten ??= []).Add(held);
        if (forgotten is not null)
            foreach (var held in forgotten) Unhold(link, held);
        return WriteIndexPage(index, link, module, true);
    }

    private bool WriteIndexPage(int index, Link link, string module, bool final)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.IndexAnswer);
        _storeFrame.WriteText(module);
        _storeFrame.WriteByte(final ? (byte)1 : (byte)0);
        _storeFrame.WriteVarint((ulong)_storeCount);
        _storeFrame.WriteBytes(_storeBody.Span);
        _storeBody.Clear();
        _storeCount = 0;
        return EnqueueOwnerFrame(index);
    }

    // Owner: answers identities with entries: their states in full or as deltas against what the receiver holds, or markers.
    // Sending state and pushes write only entries the receiver lacks or holds at another version, and markers only for entries
    // it holds. A push writes pushed pages (kind 12), whose last is final; resolved tells that _storeStates holds the states.
    private bool ServeEntries(int index, Link link, List<GesHandle> identities, bool changedOnly, byte kind = Link.Entries, bool resolved = false)
    {
        if (identities.Count == 0) return true;
        if (!resolved && link.Binding is { } binding) ResolveStates(link, binding, identities);
        else if (!resolved)
        {
            _storeStates.Clear();
            _storeUnchanged.Clear();
            _storeOwned.Clear();
            for (var position = 0; position < identities.Count; position++)
            {
                _storeStates.Add(default);
                _storeUnchanged.Add(false);
                _storeOwned.Add(null);
            }
        }

        var entries = OwnerEntries(link);
        _storeBody.Clear();
        _storeCount = 0;
        var written = false;
        for (var position = 0; position < identities.Count; position++)
        {
            var identity = identities[position];
            var state = _storeStates[position];
            var id = GesStore.EntryId(identity);
            var slot = entries.Find(id);
            var entry = PutEntry(
                link, entries, identity, id, ref slot, link.HeldOf(slot), state.NotVisible, state.AnswerVersion, _storeUnchanged[position], _storeOwned[position], changedOnly,
                null, out var write);
            if (!write) continue;
            if (entry.Length + Link.HeaderBytes > link.FrameLimit) return Fail(GesNetworkCodes.StoreFailed, link.Type.Name);
            if (_storeBody.Length + entry.Length + Link.HeaderBytes > link.FrameLimit && !WriteEntriesPage(index, kind, false)) return false;
            _storeBody.WriteBytes(entry);
            _storeCount++;
            written = true;
        }

        return _storeCount == 0 && (kind == Link.Entries || !written) || WriteEntriesPage(index, kind, true);
    }

    // The answer for one identity, which the held map then records: a marker written into _storeEntry, or the entry record the
    // owner entry table wrote once for the base the receiver holds (specs/Network.md#push-work). Nothing, with write false, when
    // a changed-only answer leaves the entry as the receiver holds it. The slot is the identity's in the table, null when no
    // connection holds it, and held what the receiver holds of it; an entry the receiver takes takes the slot. A push passes
    // its group's entry, whose record of the last base written answers the members that hold the same base.
    private ReadOnlySpan<byte> PutEntry(
        Link link, GesNetworkOwnerEntries entries, GesHandle identity, string id, ref GesNetworkOwnerSlot? slot, GesNetworkHeld? held, bool notVisible,
        GesValue answerVersion, bool unchanged, GesNetworkOwnedState? owned, bool changedOnly, GesNetworkPushEntry? pushed, out bool write)
    {
        write = true;
        _storeEntry.Clear();
        if (unchanged)
        {
            // The resolver answered unchanged against the version the receiver's entry carries: nothing to hash or encode.
            write = !changedOnly;
            if (write) GesEntryDelta.WriteMarker(_storeEntry, identity, GesEntryForm.Unchanged);
            return _storeEntry.Span;
        }

        if (owned is null)
        {
            if (held is not null)
            {
                if (_sendingState) _stateUndo.Add((link, held, true, held.Encoding, held.Answer));
                Unhold(link, held);
            }
            else if (changedOnly)
            {
                write = false;
                return default;
            }

            GesEntryDelta.WriteMarker(_storeEntry, identity, notVisible ? GesEntryForm.NotVisible : GesEntryForm.Missing);
            return _storeEntry.Span;
        }

        var encoding = entries.Encode(owned);
        if (held is not null && (ReferenceEquals(held.Encoding, encoding) || held.Encoding.Hash == encoding.Hash))
        {
            // A party change resolved without the held version: the entry keeps the version answered now.
            if (_retesting) held.Answer = answerVersion;
            // Equal bytes under another encoding object: the held map takes the table's current one, so the reference fast
            // path and the group memo hit for this connection and the older bytes can go. A send taken back needs no undo
            // record for it, because both encodings describe the bytes the receiver holds.
            held.Encoding = encoding;
            write = !changedOnly;
            if (write) GesEntryDelta.WriteMarker(_storeEntry, identity, GesEntryForm.Unchanged);
            return _storeEntry.Span;
        }

        var @base = held?.Encoding;
        byte[] bytes;
        if (pushed?.MemoRecord is { } memo && ReferenceEquals(pushed.MemoOwned, owned) && ReferenceEquals(pushed.MemoBase, @base)) bytes = memo;
        else
        {
            bytes = entries.Written(owned, @base);
            if (pushed is not null)
            {
                pushed.MemoOwned = owned;
                pushed.MemoBase = @base;
                pushed.MemoRecord = bytes;
            }
        }

        // The held map references the table's encoding, which lives on while some connection holds it.
        if (held is null)
        {
            if (slot is null || slot.Removed) slot = entries.Take(id, identity);
            held = new GesNetworkHeld(slot, encoding, answerVersion);
            GesNetworkOwnerEntries.Hold(slot);
            link.Held[slot.Number] = held;
            if (_sendingState) _stateUndo.Add((link, held, false, encoding, answerVersion));
            return bytes;
        }

        if (_sendingState) _stateUndo.Add((link, held, true, held.Encoding, held.Answer));
        held.Encoding = encoding;
        held.Answer = answerVersion;
        return bytes;
    }

    // The owner entry table of a store this side owns.
    private GesNetworkOwnerEntries OwnerEntries(Link link) => (OwnerShare ??= new GesNetworkOwnerShare()).Entries(link.Store, link.FrameLimit);

    // Owner: what the receiver holds of an entry, by entry id; null when it holds none.
    private GesNetworkHeld? HeldOf(Link link, string id) => link.HeldOf(OwnerEntries(link).Find(id));

    // Owner: forgets an entry the receiver no longer holds, and counts it off in the owner entry table.
    private void Unhold(Link link, GesNetworkHeld held)
    {
        if (link.Held.Remove(held.Slot.Number)) OwnerEntries(link).Release(held.Slot);
    }

    // Owner: forgets every entry the receiver holds, when the session that held them ends.
    private void UnholdAll()
    {
        foreach (var link in _storeLinks)
        {
            if (link.Held.Count == 0) continue;
            var entries = OwnerEntries(link);
            foreach (var held in link.Held.Values) entries.Release(held.Slot);
            link.Held.Clear();
        }
    }

    private bool WriteEntriesPage(int index, byte kind, bool final)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(kind);
        if (kind == Link.Pushed) _storeFrame.WriteByte(final ? (byte)1 : (byte)0);
        _storeFrame.WriteVarint((ulong)_storeCount);
        _storeFrame.WriteBytes(_storeBody.Span);
        _storeBody.Clear();
        _storeCount = 0;
        return EnqueueOwnerFrame(index);
    }

    // Asks the resolver for the handles it lists, null when it cannot list them; a party change from inside it is a usage error.
    private IReadOnlyList<GesHandle>? ListHandles(GesHandleBinding binding)
    {
        _resolverDepth++;
        try
        {
            return GesHandleStates.Handles(binding, null);
        }
        finally
        {
            _resolverDepth--;
        }
    }

    // Asks the resolver for the states of the identities at once and checks each answer into _storeStates. Each call passes
    // the version the resolver answered for the entry the receiver holds, unless withoutHeld, and the connection's party
    // values; an unchanged answer marks it in _storeUnchanged. A store with a visibility rule tests it on each state the
    // resolver answered (specs/Network.md#visibility-rules): an entry the rule does not show is not visible.
    private void ResolveStates(Link link, GesHandleBinding binding, List<GesHandle> identities, bool withoutHeld = false)
    {
        _storeStates.Clear();
        _storeUnchanged.Clear();
        _storeOwned.Clear();
        if (identities.Count == 0) return;
        var entries = OwnerEntries(link);
        var modelChecks = link.Host?.ModelChecks ?? false;
        try
        {
            foreach (var identity in identities)
            {
                var held = withoutHeld ? default : link.HeldOf(entries.Find(GesStore.EntryId(identity)))?.Answer ?? default;
                _storeBatch.Add(identity, link.Type, link.Asked, link.Party, held, _partyValues);
            }

            _resolverDepth++;
            try
            {
                GesHandleStates.ResolveMany(binding, _storeBatch);
            }
            finally
            {
                _resolverDepth--;
            }

            var rule = link.Store.Visibility;
            for (var position = 0; position < _storeBatch.Count; position++)
            {
                var call = _storeBatch[position];
                GesHandleState? full = null;
                var state = Checked(link, entries, call, GesStore.EntryId(call.Handle), modelChecks, rule, ref full, out var owned);
                _storeUnchanged.Add(call.Answer == GesHandleResolveCall.AnswerKind.Unchanged);
                _storeStates.Add(state);
                _storeOwned.Add(owned);
            }
        }
        finally
        {
            _storeBatch.End();
        }

        if (link.LeaseRoot is not null) HideLeases(link, identities);
    }

    // Checks a resolver's answer through the owner entry table and applies the visibility rule with this connection's party
    // values: an object outside the rule of a filtered projection exists but is not part of the view, and an entry the rule does
    // not show is not visible; both travel as notVisible, without an owned state. The views of a type share the full check of one
    // answer through `full`.
    private GesHandleState Checked(
        Link link, GesNetworkOwnerEntries entries, GesHandleResolveCall call, string id, bool modelChecks, GesResolvedComputed? rule, ref GesHandleState? full,
        out GesNetworkOwnedState? owned)
    {
        var state = entries.Check(call, id, modelChecks, ref full, out owned);
        if (state.State.IsNothing && call.Answer is GesHandleResolveCall.AnswerKind.State or GesHandleResolveCall.AnswerKind.Document or GesHandleResolveCall.AnswerKind.Model) state = new GesHandleState(default, default, true);
        else if (rule is not null && !state.State.IsNothing && !Shown(link, rule, call.Handle, in state)) state = new GesHandleState(default, default, true);
        else return state;
        owned = null;
        return state;
    }

    // Whether the visibility rule of an owned store shows an entry to the connection's party, or its rule for changes lets the
    // party change it: it reads the full state, which a
    // resolver that answered with the view's Record did not give.
    private bool Shown(Link link, GesResolvedComputed rule, GesHandle handle, in GesHandleState state)
    {
        var full = link.Projection is null ? state.State : state.Full;
        if (full.IsNothing)
        {
            var symbol = handle.ToString();
            throw GesHandleStates.Fault(GesDiagnosticCodes.RuntimeInvalidHandleState,
                $"The resolver of @{link.Type.Name} answered with :{link.Store.View.Name}; a store with a rule needs the full state.", symbol);
        }

        return GesSchemaValues.Visible(rule, link.Type.Resolved.State!, full, handle, _partyMap, _ruleScope);
    }

    // Owner: queues an answer frame; only the count of reliable messages limits it, since the request was let in. The frames
    // of a send's companion state are checked together with the send (SendState).
    private bool EnqueueOwnerFrame(int index)
    {
        if (!_sendingState && _sendReliable.Count >= GesNetworkSendQueue.MaximumReliable) return Fail(GesNetworkCodes.QueueFull);
        EnqueueStoreFrame(index, _storeFrame.Span);
        return true;
    }

    private void EnqueueStoreFrame(int index, ReadOnlySpan<byte> frame)
    {
        _sendReliable.Enqueue(_routeCount + index, frame);
        _storeBarrier = _sendReliable.NextSerial;
    }

    // Whether the reliable queue takes another message of the length; strict also applies the byte limit.
    private bool HasStoreRoom(int length, bool strict)
        => _sendReliable.Count < GesNetworkSendQueue.MaximumReliable && (!strict || _sendReliable.Bytes + length <= _maxSendQueue);

    // Receiver: collects a page of an index answer; the final page compares the index with the cache.
    private bool ReceiveIndex(int index, Link link, ReadOnlySpan<byte> message)
    {
        var cursor = new GesWireCursor(message.Slice(1));
        var module = cursor.ReadText(Link.MaxModuleBytes);
        var final = cursor.ReadByte();
        if (final > 1 || link.Fetches.Count == 0 || link.Fetches.Peek() != module) return Fail(GesNetworkCodes.Malformed);
        var count = cursor.ReadCount(message.Length);
        for (var position = 0; position < count; position++)
        {
            var item = GesEntryDelta.ReadIndexItem(ref cursor, link.Type);
            if (!Link.InModule(GesStore.EntryId(item.Identity), module)) return Fail(GesNetworkCodes.Malformed);
            if (link.IndexItems.Count > 0 && link.IndexItems[^1].Identity.CompareTo(item.Identity) >= 0) return Fail(GesNetworkCodes.Malformed);
            link.IndexItems.Add(item);
        }

        if (!cursor.AtEnd) return Fail(GesNetworkCodes.Malformed);
        // The items of an unfinished index count against the cache bytes.
        link.IndexBytes += message.Length;
        _storeIndexBytes += message.Length;
        if (_storeBytes + _storeIndexBytes > _maxStoreBytes) return Fail(GesNetworkCodes.QueueFull);
        if (final == 0) return true;

        link.Fetches.Dequeue();
        _storeIndexBytes -= link.IndexBytes;
        link.IndexBytes = 0;
        var entries = module.Length == 0 ? link.Cache.Entries : link.Cache.Module(module);
        var cached = new List<GesEntryItem>(entries.Count);
        foreach (var entry in entries) cached.Add(new GesEntryItem(entry.Handle.WithView(default, ""), entry.EntryHash, default, null));
        cached.Sort((left, right) => left.Identity.CompareTo(right.Identity));
        _storeChanges.Clear();
        GesEntryDelta.Diff(cached, link.IndexItems, _storeChanges);
        link.IndexItems.Clear();

        var removes = new HashSet<string>(StringComparer.Ordinal);
        List<GesStoreRemoval>? removed = null;
        link.Misses.Clear();
        foreach (var change in _storeChanges)
        {
            if (change.Kind != GesEntryChangeKind.Removed) AddMiss(link, change.Current.Identity);
            else if (removes.Add(GesStore.EntryId(change.Baseline.Identity))) (removed ??= []).Add(new GesStoreRemoval(change.Baseline.Identity, GesStoreRemovalReason.Unlisted));
        }

        var requested = link.Misses.Count;
        if (RequestEntries(index, link, false) != GesNetworkSendStatus.Queued) return Fail(GesNetworkCodes.QueueFull);
        if (removes.Count > 0 && !ApplyCache(link, [], removes)) return false;
        if (removes.Count == 0 && requested > 0) return true;
        removed?.Sort(static (left, right) => left.Handle.CompareTo(right.Handle));
        return AddStoreUpdated(index, null, null, null, removed);
    }

    // Receiver: applies a page of entries to the cache.
    private bool ReceiveEntries(int index, Link link, ReadOnlySpan<byte> message)
    {
        var received = new ReceivedEntries();
        link.Misses.Clear();
        link.MissIds.Clear();
        return ReadEntries(link, message.Slice(1), received) && ApplyEntries(index, link, received, false);
    }

    // The entries of one entries frame or of the pages of one pushed frame, applied to the cache at once.
    private sealed class ReceivedEntries
    {
        internal Dictionary<string, GesStoreEntry> Puts { get; } = new(StringComparer.Ordinal);

        internal Dictionary<string, GesStoreRemoval> Removes { get; } = new(StringComparer.Ordinal);

        internal bool Arrived { get; set; }
    }

    // Receiver: reads the count and the entries of a page into the received entries. False when it closed the connection.
    private bool ReadEntries(Link link, ReadOnlySpan<byte> body, ReceivedEntries received)
    {
        var cursor = new GesWireCursor(body);
        var count = cursor.ReadCount(body.Length);
        var puts = received.Puts;
        var removes = received.Removes;
        for (var position = 0; position < count; position++)
        {
            var entry = GesEntryDelta.ReadEntry(ref cursor, link.Type, link.FrameLimit, link.Store.HidesVersion);
            var id = GesStore.EntryId(entry.Identity);
            link.Requested.Remove(id);
            received.Arrived |= link.Awaited.Contains(id);
            switch (entry.Form)
            {
                case GesEntryForm.Unchanged:
                    // The owner sent it before it read a forget frame: the receiver requests the entry again.
                    if (!puts.ContainsKey(id) && (removes.ContainsKey(id) || link.Cache[id] is null)) AddMiss(link, entry.Identity);
                    break;
                case GesEntryForm.Removed or GesEntryForm.Missing or GesEntryForm.NotVisible:
                    puts.Remove(id);
                    removes[id] = new GesStoreRemoval(entry.Identity, entry.Form switch
                    {
                        GesEntryForm.Missing => GesStoreRemovalReason.Missing,
                        GesEntryForm.NotVisible => GesStoreRemovalReason.NotVisible,
                        _ => GesStoreRemovalReason.Removed,
                    });
                    link.Forgotten.Remove(id);
                    break;
                default:
                {
                    var baseline = puts.TryGetValue(id, out var put) ? put.Encoded : removes.ContainsKey(id) ? null : link.Cache[id]?.Encoded;
                    if (entry.Form == GesEntryForm.Delta && baseline is null && link.Forgotten.Contains(id))
                    {
                        // A delta against an evicted entry, sent before the owner read the forget frame: requested again.
                        AddMiss(link, entry.Identity);
                        break;
                    }

                    link.Forgotten.Remove(id);
                    // The entry hash covers the bytes the receiver rebuilt, checked before they are decoded.
                    var encoded = GesEntryDelta.Encoding(link.Store.BoundView, in entry, baseline, link.DeltaScratch);
                    if (GesEntryDelta.EntryHash(_sha256 ??= SHA256.Create(), encoded) != entry.Version) return Fail(GesNetworkCodes.Malformed, "An entry's hash differs.");
                    var value = GesEntryDelta.Decode(link.Store.BoundView, encoded);
                    var handle = entry.Identity.WithView(entry.Native, "");
                    puts[id] = new GesStoreEntry(id, handle, value, NetworkOrigin, entry.Version, entry.Native, encoded);
                    removes.Remove(id);
                    break;
                }
            }
        }

        return cursor.AtEnd || Fail(GesNetworkCodes.Malformed);
    }

    // Receiver: requests what the entries left missing, applies them to the cache and reports the update with the changes
    // the cache watchers hear (specs/Network.md#store-subscriptions): a pushed frame creates, changes and removes entries, a
    // fill only changes entries whose content hash differs and that no unanswered subscription covers, whose acceptance
    // takes the watches' membership from the initial state instead.
    private bool ApplyEntries(int index, Link link, ReceivedEntries received, bool pushed)
    {
        if (link.Misses.Count > 0 && RequestEntries(index, link, false) != GesNetworkSendStatus.Queued) return Fail(GesNetworkCodes.QueueFull);
        if (received.Arrived) NotifyWaiters(link);
        if (received.Puts.Count == 0 && received.Removes.Count == 0) return true;
        List<GesHandleChange>? changes = null;
        // A change names its view only where the type has several, so a host tells them apart.
        var projection = Network.Views(link.Type.Name).Length > 1 ? link.Store.Projection?.Name ?? "" : "";
        List<GesHandle>? added = null;
        List<GesHandle>? changed = null;
        List<GesStoreRemoval>? removed = null;
        foreach (var put in received.Puts.Values)
        {
            var cached = link.Cache[put.Id];
            var identity = put.Handle.WithView(default, "");
            if (cached is null) (added ??= []).Add(identity);
            else if (cached.EntryHash != put.EntryHash) (changed ??= []).Add(identity);
            if (cached is not null ? cached.EntryHash != put.EntryHash && (pushed || !Unanswered(link, identity)) : pushed)
                (changes ??= []).Add(new GesHandleChange(cached is null ? GesHandleChangeKind.Created : GesHandleChangeKind.Changed, identity, default, projection));
        }

        foreach (var pair in received.Removes)
        {
            // An entry the cache lacks is reported only when the owner answered it notVisible for an unanswered
            // subscription, such as the initial state of an entry subscription to an entry that is not visible.
            if (link.Cache[pair.Key] is null && (pushed || pair.Value.Reason != GesStoreRemovalReason.NotVisible || !Unanswered(link, pair.Value.Handle))) continue;
            (removed ??= []).Add(pair.Value);
            if (pushed) (changes ??= []).Add(new GesHandleChange(GesHandleChangeKind.Removed, pair.Value.Handle, default, projection));
        }

        changes?.Sort(static (left, right) => left.Handle.CompareTo(right.Handle));
        added?.Sort(static (left, right) => left.CompareTo(right));
        changed?.Sort(static (left, right) => left.CompareTo(right));
        removed?.Sort(static (left, right) => left.Handle.CompareTo(right.Handle));
        return ApplyCache(link, [.. received.Puts.Values], [.. received.Removes.Keys]) && AddStoreUpdated(index, changes, added, changed, removed);
    }

    // Reports a receiver store's update with the changes its watchers hear and the cache view
    // (specs/Network.md#cache-updates), whose evicted entries the last apply left in _storeEvicted.
    private bool AddStoreUpdated(int index, List<GesHandleChange>? changes, List<GesHandle>? added, List<GesHandle>? changed, List<GesStoreRemoval>? removed)
    {
        var update = changes is null && added is null && changed is null && removed is null && _storeEvicted.Count == 0
            ? null
            : new GesNetworkStoreUpdate([.. changes ?? []], [.. added ?? []], [.. changed ?? []], [.. removed ?? []], [.. _storeEvicted]);
        _storeEvicted.Clear();
        return ReserveEvent(GesNetworkEventKind.StoreUpdated, index, 0, Counter.None, string.Empty, string.Empty, false, -1, 0, 0, out _, update) || Fail(GesNetworkCodes.QueueFull);
    }

    // Receiver: tells the waiters of held messages that answers have arrived; each asks again at its host's next frame.
    private static void NotifyWaiters(Link link)
    {
        if (link.Waiters.Count == 0) return;
        var waiters = link.Waiters.ToArray();
        link.Waiters.Clear();
        foreach (var waiter in waiters) waiter.Arrived();
    }

    // Receiver: a closed connection answers from the cache, so every held message is asked again.
    private void NotifyStoreWaiters()
    {
        foreach (var link in _storeLinks)
        {
            link.Awaited.Clear();
            link.Unsent.Clear();
            link.UnsentIds.Clear();
            NotifyWaiters(link);
        }
    }

    // Replaces the cache by one with the entries put and removed, within the limit of the cache bytes.
    private bool ApplyCache(Link link, IReadOnlyList<GesStoreEntry> puts, IReadOnlyCollection<string> removes)
    {
        var bytes = 0L;
        foreach (var put in puts) bytes += put.Encoded!.Length - (link.Cache[put.Id]?.Encoded?.Length ?? 0);
        foreach (var id in removes) bytes -= link.Cache[id]?.Encoded?.Length ?? 0;
        var removed = removes as HashSet<string> ?? new HashSet<string>(removes, StringComparer.Ordinal);
        _storeEvicted.Clear();
        // When only subscribed entries could free the bytes, the newest subscription is refused with limit and eviction tried again.
        for (var excess = _storeBytes + _storeIndexBytes + bytes - _maxStoreBytes; excess > 0 && !Evict(link, puts, removed, excess);
             excess = _storeBytes + _storeIndexBytes + bytes - _maxStoreBytes)
        {
            if (State != GesNetworkState.Connected) return false;
            if (!RefuseNewestSubscription()) return State == GesNetworkState.Connected && Fail(GesNetworkCodes.QueueFull, "The store caches exceed their limit.");
        }

        _storeBytes += bytes;
        link.Bytes += bytes;
        link.Cache = link.Cache.Apply(puts, removes);
        foreach (var id in removes) link.Uses.Remove(id);
        foreach (var put in puts) link.Uses[put.Id] = ++_storeClock;
        return true;
    }

    // Receiver: makes room for the pending pages counted against the cache bytes, as an apply does: evicts entries and, when
    // only subscribed entries could free the bytes, refuses the newest subscription with limit. False when the connection closed.
    private bool FitPendingStoreBytes()
    {
        for (var excess = _storeBytes + _storeIndexBytes - _maxStoreBytes; excess > 0 && !Evict(null, [], NoIds, excess);
             excess = _storeBytes + _storeIndexBytes - _maxStoreBytes)
        {
            if (State != GesNetworkState.Connected) return false;
            if (!RefuseNewestSubscription()) return State == GesNetworkState.Connected && Fail(GesNetworkCodes.QueueFull, "The store caches exceed their limit.");
        }

        return true;
    }

    // Receiver: evicts the least recently read or received cache entries until the bytes fit the limit again
    // (specs/Network.md#cache-eviction) and forgets them towards the owner. Entries a held message waits for, entries
    // requested and not yet answered, entries a subscription covers and the entries being put are kept. False when that
    // does not free enough.
    private bool Evict(Link? current, IReadOnlyList<GesStoreEntry> puts, HashSet<string> removes, long excess)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (var put in puts) kept.Add(put.Id);
        var candidates = new List<(long Use, int Index, GesStoreEntry Entry)>();
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            if (link.Owner) continue;
            foreach (var entry in link.Cache.Entries)
            {
                if (link.Awaited.Contains(entry.Id) || link.Requested.Contains(entry.Id)) continue;
                if (link.Subscriptions.Count > 0 && Subscribed(link, entry.Handle.WithView(default, ""), false)) continue;
                if (ReferenceEquals(link, current) && (kept.Contains(entry.Id) || removes.Contains(entry.Id))) continue;
                candidates.Add((link.Uses.TryGetValue(entry.Id, out var use) ? use : 0, index, entry));
            }
        }

        candidates.Sort((left, right) =>
        {
            var order = left.Use.CompareTo(right.Use);
            if (order == 0) order = left.Index.CompareTo(right.Index);
            return order != 0 ? order : GesStore.CompareIds(left.Entry.Id, right.Entry.Id);
        });

        var freed = 0L;
        var chosen = 0;
        while (freed < excess && chosen < candidates.Count) freed += candidates[chosen++].Entry.Encoded?.Length ?? 0;
        if (freed < excess) return false;

        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            var evicted = new HashSet<string>(StringComparer.Ordinal);
            _storeIdentities.Clear();
            for (var position = 0; position < chosen; position++)
            {
                if (candidates[position].Index != index) continue;
                var entry = candidates[position].Entry;
                evicted.Add(entry.Id);
                _storeIdentities.Add(entry.Handle.WithView(default, ""));
            }

            if (evicted.Count == 0) continue;
            _storeIdentities.Sort((left, right) => left.CompareTo(right));
            var identities = new GesStoreRemoval[_storeIdentities.Count];
            for (var position = 0; position < identities.Length; position++) identities[position] = new GesStoreRemoval(_storeIdentities[position], GesStoreRemovalReason.Evicted);
            if (!WriteForget(index, link)) return false;
            var bytes = 0L;
            foreach (var id in evicted)
            {
                bytes += link.Cache[id]?.Encoded?.Length ?? 0;
                link.Uses.Remove(id);
                link.Forgotten.Add(id);
            }

            _storeBytes -= bytes;
            link.Bytes -= bytes;
            link.Cache = link.Cache.Apply([], evicted);
            if (ReferenceEquals(link, current))
                _storeEvicted.AddRange(identities);
            else if (!ReserveEvent(GesNetworkEventKind.StoreUpdated, index, 0, Counter.None, string.Empty, string.Empty, false, -1, 0, 0, out _, new GesNetworkStoreUpdate([], [], [], [], identities)))
                return false;
        }

        return true;
    }

    // Receiver: queues forget frames for the identities in _storeIdentities, in pages; only the count of reliable messages
    // limits them.
    private bool WriteForget(int index, Link link)
    {
        _storeBody.Clear();
        _storeCount = 0;
        foreach (var identity in _storeIdentities)
        {
            _storeEntry.Clear();
            GesEntryDelta.WriteIdentity(_storeEntry, identity);
            if (_storeBody.Length + _storeEntry.Length + Link.HeaderBytes > link.FrameLimit && !WriteForgetPage(index)) return false;
            _storeBody.WriteBytes(_storeEntry.Span);
            _storeCount++;
        }

        _storeIdentities.Clear();
        return _storeCount == 0 || WriteForgetPage(index);
    }

    private bool WriteForgetPage(int index)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.Forget);
        _storeFrame.WriteVarint((ulong)_storeCount);
        _storeFrame.WriteBytes(_storeBody.Span);
        _storeBody.Clear();
        _storeCount = 0;
        if (!HasStoreRoom(_storeFrame.Length, false)) return false;
        EnqueueStoreFrame(index, _storeFrame.Span);
        return true;
    }

    // Receiver: requests the identities a full send queue left unsent; those that still find no room keep waiting.
    private void RequestUnsent(int index, Link link)
    {
        link.Misses.Clear();
        link.MissIds.Clear();
        foreach (var identity in link.Unsent) AddMiss(link, identity);
        link.Unsent.Clear();
        link.UnsentIds.Clear();
        if (link.Misses.Count > 0) RequestEntries(index, link, false, true);
    }

    // Receiver: notes an identity to request unless it is requested already.
    private static void AddMiss(Link link, GesHandle handle)
    {
        // The owner would refuse an id of several values that is not spelled canonically; it names no entry.
        if (!link.Type.TakesId(handle)) return;
        var identity = handle.WithView(default, "");
        var id = GesStore.EntryId(identity);
        if (link.Requested.Contains(id) || !link.MissIds.Add(id)) return;
        link.Misses.Add(identity);
    }

    // Receiver: sends resolve requests for the noted misses in pages and marks them requested; strict applies the byte limit
    // of the send queue. Misses that find no room stay unrequested, or with keepUnsent wait in the link's unsent identities.
    private GesNetworkSendStatus RequestEntries(int index, Link link, bool strict, bool keepUnsent = false)
    {
        var first = 0;
        var status = GesNetworkSendStatus.QueueFull;
        try
        {
            _storeBody.Clear();
            _storeCount = 0;
            for (var position = 0; position < link.Misses.Count; position++)
            {
                _storeEntry.Clear();
                GesEntryDelta.WriteIdentity(_storeEntry, link.Misses[position]);
                if (_storeBody.Length + _storeEntry.Length + Link.HeaderBytes > link.FrameLimit)
                {
                    if (!WriteRequestPage(index, link, first, position, strict)) return status;
                    first = position;
                }

                _storeBody.WriteBytes(_storeEntry.Span);
                _storeCount++;
            }

            if (_storeCount > 0 && !WriteRequestPage(index, link, first, link.Misses.Count, strict)) return status;
            return status = GesNetworkSendStatus.Queued;
        }
        finally
        {
            if (status != GesNetworkSendStatus.Queued && keepUnsent)
            {
                for (var position = first; position < link.Misses.Count; position++)
                    if (link.UnsentIds.Add(GesStore.EntryId(link.Misses[position]))) link.Unsent.Add(link.Misses[position]);
            }

            link.Misses.Clear();
            link.MissIds.Clear();
        }
    }

    private bool WriteRequestPage(int index, Link link, int first, int end, bool strict)
    {
        _storeFrame.Clear();
        _storeFrame.WriteByte(Link.ResolveRequest);
        _storeFrame.WriteVarint((ulong)_storeCount);
        _storeFrame.WriteBytes(_storeBody.Span);
        _storeBody.Clear();
        _storeCount = 0;
        if (!HasStoreRoom(_storeFrame.Length, strict)) return false;
        EnqueueStoreFrame(index, _storeFrame.Span);
        for (var position = first; position < end; position++) link.Requested.Add(GesStore.EntryId(link.Misses[position]));
        return true;
    }

    // Sending state (specs/Network.md#sending-state): before a value on a route that carries state is queued, the owner queues
    // the entries of the handles it names that the receiver lacks or holds at another version. The frames and the reliable
    // messages and bytes the send adds after them must fit the send queue; otherwise the frames are taken back and the send
    // is refused. Queued, QueueFull, or NotConnected when it closed the connection.
    private GesNetworkSendStatus SendState(int route, ReadOnlySpan<byte> payload, int messages, long bytes)
    {
        if (_storeLinks.Length == 0 || !Network.CarriesState(route)) return GesNetworkSendStatus.Queued;
        GesValue value;
        try
        {
            value = GesSchemaValues.Decode(Network.Roots[route], payload, payload.Length, Network.SeveralViews).Value;
        }
        catch (GesWireException)
        {
            // A payload that does not decode carries no state; the receiver rejects it.
            return GesNetworkSendStatus.Queued;
        }

        var pending = new Stack<GesValue>();
        pending.Push(value);
        while (pending.TryPop(out var current))
        {
            switch (current.ValueKind)
            {
                case GesBytecodeTypeKind.Handle when current.Handle is { } handle:
                    NoteSent(handle);
                    break;
                case GesBytecodeTypeKind.List:
                {
                    var items = current.AsList();
                    for (var position = 0; position < items.Length; position++)
                        if (items[position].MayHoldHandle) pending.Push(items[position]);
                    break;
                }
                case GesBytecodeTypeKind.Message when current.ObjectValue is GameEventScriptMessage message:
                    for (var position = 0; position < message.Arguments.Count; position++)
                        if (message.Arguments.ValueAt(position) is { MayHoldHandle: true } argument) pending.Push(argument);
                    break;
                case GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom when current.AsMap() is { } map:
                    for (var position = 0; position < map.Length; position++)
                    {
                        if (map.HandleKey(position) is { } key) NoteSent(key);
                        if (map.ValueAt(position).MayHoldHandle) pending.Push(map.ValueAt(position));
                    }

                    break;
            }
        }

        var count = _sendReliable.Count;
        var barrier = _storeBarrier;
        _sendingState = true;
        var share = OwnerShare;
        if (share is not null) share.Depth++;
        try
        {
            if (!SendMisses()) return GesNetworkSendStatus.NotConnected;
            if (_sendReliable.Count == count) return GesNetworkSendStatus.Queued;
            if (_sendReliable.Count + messages <= GesNetworkSendQueue.MaximumReliable && _sendReliable.Bytes + bytes <= _maxSendQueue) return GesNetworkSendStatus.Queued;
            _sendReliable.Truncate(count);
            _storeBarrier = barrier;
            for (var position = _stateUndo.Count - 1; position >= 0; position--)
            {
                var (link, holding, held, encoding, answer) = _stateUndo[position];
                if (!held) Unhold(link, holding);
                else if (link.HeldOf(holding.Slot) is { } current)
                {
                    current.Encoding = encoding;
                    current.Answer = answer;
                }
                else
                {
                    // The send took the entry back; the slot it held may have left the table with it.
                    var slot = holding.Slot.Removed ? OwnerEntries(link).Take(holding.Slot.Id, holding.Slot.Identity) : holding.Slot;
                    GesNetworkOwnerEntries.Hold(slot);
                    link.Held[slot.Number] = new GesNetworkHeld(slot, encoding, answer);
                }
            }

            return GesNetworkSendStatus.QueueFull;
        }
        finally
        {
            _sendingState = false;
            _stateUndo.Clear();
            share?.Leave();
        }
    }

    // Owner: sends the entries the sent handles named that the parties do not hold yet. Separate from SendState, whose
    // payloads without handles must not allocate the closure the served entries capture.
    private bool SendMisses()
    {
        for (var index = 0; index < _storeLinks.Length; index++)
        {
            var link = _storeLinks[index];
            if (link.Misses.Count == 0) continue;
            link.Misses.Sort((left, right) => left.CompareTo(right));
            var identities = new List<GesHandle>(link.Misses);
            link.Misses.Clear();
            link.MissIds.Clear();
            if (!Serving(link, () => ServeEntries(index, link, identities, true))) return false;
        }

        return true;
    }

    // Notes a sent handle when this side owns the view it reads (specs/Network.md#reading-handles) with sending state.
    private void NoteSent(GesHandle handle)
    {
        if (Network.ReadStore(handle.TypeName, handle.Projection) is not { } store) return;
        var link = _storeLinks[store.Index];
        if (!link.Owner || !store.SendsState || link.Binding is null) return;
        var identity = handle.WithView(default, "");
        if (link.MissIds.Add(GesStore.EntryId(identity))) link.Misses.Add(identity);
    }

    // The resolver a host registers for a type this side receives: it answers each call from the cache of the view the call's
    // projection reads and requests there what it misses.
    private sealed class StoreResolver(GesNetworkConnection connection, GesNetworkStore[] views) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            Answer(call);
            Request();
        }

        public void ResolveMany(GesHandleResolveBatch batch)
        {
            for (var position = 0; position < batch.Count; position++) Answer(batch[position]);
            Request();
        }

        // Without a projection the unnamed view lists; without the full state among several views nothing is listed.
        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => Handles(root, "");

        public bool HasViews => views.Length > 1;

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root, string projection)
            => connection.Network.ReadStore(views[0].Type.Name, projection) is { } store ? connection._storeLinks[store.Index].Cache.Handles(root) : null;

        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public bool? Contains(GesHandle handle)
        {
            if (handle is null) throw new ArgumentNullException(nameof(handle));
            return (views.Length == 1 ? views[0] : connection.Network.ReadStore(handle.TypeName, handle.Projection)) is { } store && Holds(connection._storeLinks[store.Index], handle);
        }

        private static bool Holds(Link link, GesHandle handle)
            => link.Cache[GesStore.EntryId(handle)] is { } entry && (handle.Version.IsNothing || GesHandleStates.VersionEquals(handle.Version, entry.Handle.Version));

        // The view a call reads; null when the network lists none for its projection.
        private Link? Read(GesHandleResolveCall call)
        {
            var store = views.Length == 1 ? views[0] : connection.Network.ReadStore(views[0].Type.Resolved, call.Projection?.Declaration);
            return store is null ? null : connection._storeLinks[store.Index];
        }

        // Answers from the cache what is current: everything once the connection is not connected, a pinned handle the
        // cache holds in exactly its version, an entry of a store that sends state, which came before the message, and a
        // repeated ask whose request was answered. Everything else is requested and answered pending; a request that finds
        // no room in the send queue waits in the unsent identities until it has room, its identities still pending.
        public void ResolveCurrent(GesHandleResolveBatch batch, IGesHandleWaiter waiter)
        {
            if (batch is null) throw new ArgumentNullException(nameof(batch));
            if (waiter is null) throw new ArgumentNullException(nameof(waiter));
            if (!connection.Live)
            {
                ResolveMany(batch);
                return;
            }

            foreach (var view in views)
            {
                connection._storeLinks[view.Index].Misses.Clear();
                connection._storeLinks[view.Index].MissIds.Clear();
            }

            for (var position = 0; position < batch.Count; position++)
            {
                var call = batch[position];
                if (Read(call) is not { } link) continue;
                var id = GesStore.EntryId(call.Handle);
                if (link.Requested.Contains(id) || link.UnsentIds.Contains(id) || call.Repeated || Holds(link, call.Handle) && !call.Handle.Version.IsNothing) continue;
                if (link.Store.SendsState && !link.Forgotten.Contains(id)) continue;
                // An accepted subscription keeps the entry current: the owner pushes each change before later messages.
                if (link.Subscriptions.Count > 0 && !link.Forgotten.Contains(id) && Subscribed(link, call.Handle.WithView(default, ""), true)) continue;
                AddMiss(link, call.Handle);
            }

            foreach (var view in views)
                if (connection._storeLinks[view.Index] is { Misses.Count: > 0 } link) connection.RequestEntries(view.Index, link, false, true);
            Link? awaited = null;
            for (var position = 0; position < batch.Count; position++)
            {
                var call = batch[position];
                if (Read(call) is not { } link)
                {
                    call.SetNotVisible();
                    continue;
                }

                var id = GesStore.EntryId(call.Handle);
                if (link.Requested.Contains(id) || link.UnsentIds.Contains(id))
                {
                    call.SetPending();
                    link.Awaited.Add(id);
                    if (ReferenceEquals(awaited, link)) continue;
                    awaited = link;
                    if (!link.Waiters.Contains(waiter)) link.Waiters.Add(waiter);
                    continue;
                }

                // Current from the cache: a missing entry is missing, not a miss to request.
                link.Awaited.Remove(id);
                if (link.Cache[id] is not null) link.Uses[id] = ++connection._storeClock;
                link.Cache.Resolve(call);
            }
        }

        private void Answer(GesHandleResolveCall call)
        {
            if (Read(call) is not { } link)
            {
                call.SetNotVisible();
                return;
            }

            var id = GesStore.EntryId(call.Handle);
            if (link.Cache[id] is not null) link.Uses[id] = ++connection._storeClock;
            else if (connection.Live) AddMiss(link, call.Handle);
            link.Cache.Resolve(call);
        }

        // A full queue leaves the misses unrequested, so a later read asks again.
        private void Request()
        {
            foreach (var view in views)
                if (connection._storeLinks[view.Index] is { Misses.Count: > 0 } link) connection.RequestEntries(view.Index, link, true);
        }
    }
}
