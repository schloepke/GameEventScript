// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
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

    // The longest module name of an index request, in UTF-8 bytes.
    internal const int MaxModuleBytes = 256;

    // The room a frame header takes besides a module name: the kind, the final flag and the count.
    internal const int HeaderBytes = 1 + 1 + 10;

    private byte[]? _scratch;
    private byte[]? _deltaScratch;

    internal GesNetworkStoreLink(GesNetworkStore store, bool owner, long frameLimit)
    {
        Store = store;
        Owner = owner;
        FrameLimit = (int)frameLimit;
        Projection = ReferenceEquals(store.View.Declaration, store.Type.Resolved.State) ? null : store.View;
        Cache = GesStore.Cache(store.Type, store.View.Declaration);
    }

    internal GesNetworkStore Store { get; }

    internal GesHandleType Type => Store.Type;

    // Whether this side owns the objects and answers the other side's requests.
    internal bool Owner { get; }

    // The largest store frame either side sends.
    internal int FrameLimit { get; }

    // The projection the owner's resolver answers; null for the full state.
    internal GesSchema? Projection { get; }

    // Owner: the resolver of the type and the party it answers for; null until Own.
    internal GesHandleBinding? Binding { get; set; }

    internal int Party { get; set; }

    // Owner: the version and encoding of every entry the receiver holds, by entry id.
    internal Dictionary<string, (GesHash32 Version, byte[] Encoded)> Held { get; } = new(StringComparer.Ordinal);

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

    // Buffers of the view's largest encoding, at most a frame.
    internal byte[] Scratch => _scratch ??= new byte[ScratchLength];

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

    // Whether an entry id lies in a module: every id for the empty module name.
    internal static bool InModule(string id, string module)
        => module.Length == 0 || (id.Length > module.Length && id[module.Length] == '.' && id.StartsWith(module, StringComparison.Ordinal));
}
