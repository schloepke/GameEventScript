// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Security.Cryptography;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Tests.Native.Network;

// Store pushes of an owner to many receivers (artifacts/design/subscription-hashing-draft.md, phase A): one owned store of
// 64 BotCard-like entries (12 fields), all 64 changed per push, pushed to 1, 10, 100 and 1000 in-process connections that
// subscribe to the store, in one shared push round as a server end runs it (phase C). Three stores of the same state:
// versioned by revision, by hash(#ges), and by revision with a visibility rule; every connection has party values of its own,
// so each forms a group of its own and the resolver answers once per connection, while checking, encoding, hashing and deltas
// run once per change. A fourth variant gives every connection the same party values: one group, one resolve per change. A
// fifth owns the type through a block of three views, the full state, a projection and a filtered one that every entry passes,
// all subscribed by every connection, in a network of its own: one resolve per change and group, three entries and frames per connection.
// Each row prints the owner's push and
// the delivery (transmit, the receiver's apply: delta, entry hash check and decode) per push, per connection and per entry
// and connection; the bytes per entry and connection are ratchets. Few-changed rows (artifacts/design/push-per-connection-draft.md,
// R14) change only 5 of the 64 entries per push, at 100 and 1000 connections, each with a group per connection and in one
// group, so that the fixed cost per connection and round shows. A breakdown measures the owner's steps for one
// connection's push (resolve and check, entry hash, native version, encode, delta), the receiver's steps per entry, and
// the content hash against the entry hash, SHA-256 over the encoded view bytes. Times are printed, not asserted. Mirrors the Swift tests
// (NetworkPushBenchmarkTests).
[TestClass]
[DoNotParallelize]
public sealed class GesNetworkPushBenchmarkTests
{
    private const int Entries = 64;
    private const long PushInterval = 16_667;

    private const string Source = """
        schema :BotCard as {
          bot: :Number integer between 0 and 999999
          health: :Number between 0 and 100000 step 0.1
          shieldPoints: :Number between 0 and 100000 step 0.1 optional
          batteryCharge: :Percentage between 0% and 100% step 1% optional
          generatorOutput: :Quantity(W) between 0W and 1000000W step 1W optional
          generatorLimit: :Quantity(W) between 0W and 1000000W step 1W optional
          hullTemperature: :Quantity(K) between 0K and 10000K step 0.1K
          emSignature: :Quantity(W) between 0W and 1000000W step 0.01W
          infraredSignature: :Quantity(W) between 0W and 1000000W step 0.01W
          hasScriptError: :Boolean
          damageDealt: :Number between 0 and 100000 step 0.1
          kills: :Number integer between 0 and 255
        }
        handle @BotCard of :BotCard with id :Number integer between 0 and 999999 versioned by revision
        handle @BotHash of :BotCard with id :Number integer between 0 and 999999 versioned by hash(#ges)
        handle @BotSeen of :BotCard with id :Number integer between 0 and 999999 versioned by revision
        projection :BotHealth of :BotCard as { bot, health, shieldPoints, batteryCharge }
        projection :BotWorking of :BotCard as { bot, hullTemperature, damageDealt, kills } where not hasScriptError
        handle @BotView of :BotCard with id :Number integer between 0 and 999999 versioned by revision
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Arena as {
          party viewer: :Number integer between 0 and 999999
          server sends :Note reliable
          server owns @BotCard
          server owns @BotHash
          server owns @BotSeen visible where hasScriptError = false or bot = party.viewer
          client subscribes @BotCard
          client subscribes @BotHash
          client subscribes @BotSeen
        }
        network :Views as {
          party viewer: :Number integer between 0 and 999999
          server sends :Note reliable
          server owns @BotView {
            as @BotView
            as :BotHealth
            as :BotWorking
          }
          client subscribes @BotView
          client subscribes @BotView(:BotHealth)
          client subscribes @BotView(:BotWorking)
        }
        """;

    private static readonly int[] Counts = [1, 10, 100, 1000];

    private static readonly (string Name, string Type, bool OneGroup)[] Variants =
        [("revision", "BotCard", false), ("hash(#ges)", "BotHash", false), ("visibility", "BotSeen", false), ("one group", "BotCard", true), ("three views", "BotView", false)];

    // The bytes the owner's push allocates per entry and connection, per variant and number of connections (1, 10, 100, 1000),
    // and the delivery's, as measured (rounded up); a benchmark that allocates less lowers them in the same change. Each row's
    // bound adds 1 % and an absolute margin of 512 bytes per push (Bound), which tolerates allocations of the runtime on the
    // measuring thread but still fails, from 100 connections on, for a regression of a few dozen bytes per connection and push. Phase A: the owner's content hash of every entry for every connection (21 KB) dominated the
    // push, the receiver's content hash check the delivery (26.4 / 25.1 KB). Phase B: the entry hash over the encoded bytes
    // allocates nothing; the resolver's Record answer and its check dominate the push, the decode the delivery; a hash(#ges)
    // push also decodes its own record and hashes that state for the carried content hash (Q4). Phase C: the owner entry table
    // checks, encodes, hashes and writes each changed entry once per change, so the push's bytes per connection fall with the
    // number of connections; at one connection they stay those of one change. Phase D: the content hash of a hash(#ges)
    // push streams its JSON bytes into SHA-256 without building a value tree or text (50 175 bytes before at one connection).
    // Push per connection phase 2b: the coverage the link keeps saves the enumeration of its subscribers per connection and push.
    private static readonly Dictionary<string, (double[] Push, double Delivery)> Bounds = new()
    {
        ["revision"] = ([5_281, 528.1, 52.81, 5.281], 4_021),
        ["hash(#ges)"] = ([8_210, 821.1, 82.13, 8.213], 4_108),
        ["visibility"] = ([5_281, 528.1, 52.81, 5.281], 4_021),
        ["one group"] = ([5_281, 528.1, 52.81, 5.281], 4_021),
        ["three views"] = ([7_985, 798.5, 79.85, 7.985], 8_539),
    };

    // The few-changed rows: 5 changed entries per push, 100 and 1000 connections, a group per connection and one group.
    private const int FewChanged = 5;

    private static readonly int[] FewCounts = [100, 1000];

    private static readonly (string Name, string Type, bool OneGroup)[] FewVariants = [("group per connection", "BotCard", false), ("one group", "BotCard", true)];

    // The bytes the owner's push of the few-changed rows allocates per changed entry and connection (100, 1000 connections),
    // and the delivery's, as measured (rounded up), with the bound of Bound; lowered in the change that allocates less.
    // Phase 0 of the push-per-connection draft: 67.0 and 19.7 bytes per push, 4 453 per delivery. Phase 2: the owner slots and
    // held values by slot number allocate nothing per push; the shared encoding object of each changed entry adds 67.2 / 19.7.
    // Phase 2b: the coverage the link keeps no longer enumerates the subscribers per connection and round: 52.8 / 5.3.
    private static readonly Dictionary<string, (double[] Push, double Delivery)> FewBounds = new()
    {
        ["group per connection"] = ([52.82, 5.282], 4_453),
        ["one group"] = ([52.82, 5.282], 4_453),
    };

    // The upper bound of a measured value per entry and connection: 1 % above it, and 512 bytes per push of that many entries
    // to that many connections above that. A regression of 72 bytes per connection and push exceeds it at 100 connections.
    private static double Bound(double measured, int entries, int connections) => measured * 1.01 + 512.0 / ((double)entries * connections);

    private readonly record struct Sample(double PushMicroseconds, double PushBytes, double DeliveryMicroseconds, double DeliveryBytes);

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void StorePushCost()
    {
        var set = GesSchemaSet.Parse(Source);
        var arena = set.Network("Arena").Bind();
        var views = set.Network("Views").Bind();
        var states = new States(set.Schema("BotCard").Bind());
        var lines = new List<string>();
        var samples = new Dictionary<(string, int), Sample>();
        // One connection's pushes first let tiered compilation settle the code of each variant.
        foreach (var (name, type, oneGroup) in Variants) Measure(type == "BotView" ? views : arena, states, type, oneGroup, 1, 300, 1);
        foreach (var count in Counts)
        {
            // At 1000 connections one push after one warm-up push keeps the test short.
            foreach (var (name, type, oneGroup) in Variants)
            {
                var sample = Measure(type == "BotView" ? views : arena, states, type, oneGroup, count, Math.Max(1, 16 / count), Math.Max(1, 128 / count));
                samples[(name, count)] = sample;
                var perConnection = 1.0 / count;
                var perEntry = perConnection / Entries;
                lines.Add($"{name,-11} {count,5} conn: push {sample.PushMicroseconds:0.0} µs ({sample.PushMicroseconds * perConnection:0.0} µs/conn, "
                    + $"{sample.PushMicroseconds * perEntry:0.000} µs and {sample.PushBytes * perEntry:0} bytes/entry/conn); "
                    + $"delivery {sample.DeliveryMicroseconds:0.0} µs ({sample.DeliveryMicroseconds * perConnection:0.0} µs/conn, "
                    + $"{sample.DeliveryMicroseconds * perEntry:0.000} µs and {sample.DeliveryBytes * perEntry:0} bytes/entry/conn)");
            }
        }

        Console.WriteLine("Store pushes of 64 changed entries per push (C#):\n" + string.Join('\n', lines));
        foreach (var ((name, count), sample) in samples)
        {
            var perEntry = 1.0 / count / Entries;
            Assert.IsLessThanOrEqualTo(Bound(Bounds[name].Push[Array.IndexOf(Counts, count)], Entries, count), sample.PushBytes * perEntry, $"{name} {count} push");
            Assert.IsLessThanOrEqualTo(Bound(Bounds[name].Delivery, Entries, count), sample.DeliveryBytes * perEntry, $"{name} {count} delivery");
        }
    }

    // The owner's push of 5 changed of 64 entries to 100 and 1000 connections, with a group per connection and in one group.
    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void StorePushFewChanged()
    {
        var set = GesSchemaSet.Parse(Source);
        var network = set.Network("Arena").Bind();
        var states = new States(set.Schema("BotCard").Bind());
        var lines = new List<string>();
        var samples = new Dictionary<(string, int), Sample>();
        foreach (var (_, type, oneGroup) in FewVariants) Measure(network, states, type, oneGroup, 1, 300, 1, FewChanged);
        // A first pass with fewer pushes lets tiered compilation settle the code of many connections; the second is reported.
        for (var pass = 0; pass < 2; pass++)
        {
            lines.Clear();
            foreach (var count in FewCounts)
            {
                foreach (var (name, type, oneGroup) in FewVariants)
                {
                    var sample = Measure(network, states, type, oneGroup, count, 5, pass == 0 ? 5 : 40, FewChanged);
                    samples[(name, count)] = sample;
                    var perConnection = 1.0 / count;
                    var perEntry = perConnection / FewChanged;
                    lines.Add($"{name,-20} {count,5} conn: push {sample.PushMicroseconds:0.0} µs ({sample.PushMicroseconds * perConnection:0.000} µs/conn, "
                        + $"{sample.PushMicroseconds * perEntry:0.000} µs and {sample.PushBytes * perEntry:0.0} bytes/entry/conn); "
                        + $"delivery {sample.DeliveryMicroseconds:0.0} µs ({sample.DeliveryMicroseconds * perConnection:0.0} µs/conn, "
                        + $"{sample.DeliveryMicroseconds * perEntry:0.000} µs and {sample.DeliveryBytes * perEntry:0} bytes/entry/conn)");
                }
            }
        }

        Console.WriteLine($"Store pushes of {FewChanged} of {Entries} entries changed per push (C#):\n" + string.Join('\n', lines));
        foreach (var ((name, count), sample) in samples)
        {
            var perEntry = 1.0 / count / FewChanged;
            Assert.IsLessThanOrEqualTo(Bound(FewBounds[name].Push[Array.IndexOf(FewCounts, count)], FewChanged, count), sample.PushBytes * perEntry, $"{name} {count} push");
            Assert.IsLessThanOrEqualTo(Bound(FewBounds[name].Delivery, FewChanged, count), sample.DeliveryBytes * perEntry, $"{name} {count} delivery");
        }
    }

    // The owner's steps for one connection's push of 64 changed entries, the receiver's steps per entry, and the content
    // hash against SHA-256 over the encoded view bytes of one state.
    [TestMethod]
    [TestCategory("Performance")]
    public void StorePushBreakdown()
    {
        var set = GesSchemaSet.Parse(Source);
        var network = set.Network("Arena").Bind();
        var bound = set.Schema("BotCard").Bind();
        var states = new States(bound);
        var lines = new List<string>();
        using var sha256 = SHA256.Create();
        for (var pass = 0; pass < 2; pass++)
        {
            lines.Clear();
            foreach (var (name, typeName, _) in Variants)
            {
                if (name is "visibility" or "one group" or "three views") continue;
                var type = network.FindStore(typeName)!.Type;
                var view = network.FindStore(typeName)!.View.Declaration;
                var binding = new GesHandleBinding(type, new Owner(states, typeName));
                var batch = new GesHandleResolveBatch();
                var checkedStates = new GesHandleState[Entries];
                lines.Add($"{name}: resolve + check {Time(() =>
                {
                    states.Advance();
                    for (var entry = 0; entry < Entries; entry++) batch.Add(states.Handles[typeName][entry], type, null, 0);
                    GesHandleStates.ResolveMany(binding, batch);
                    for (var entry = 0; entry < Entries; entry++) checkedStates[entry] = GesHandleStates.Check(type, batch[entry], false);
                    batch.End();
                }, 1_000, Entries)}");
                var store = network.FindStore(typeName)!.BoundView;
                var hashScratch = new byte[4096];
                lines.Add($"{name}: entry hash (encode + SHA-256) {Time(() =>
                {
                    for (var entry = 0; entry < Entries; entry++)
                        _ = GesEntryDelta.EntryHash(sha256, hashScratch.AsSpan(0, GesSchemaValues.Encode(store, checkedStates[entry].State, hashScratch)));
                }, 1_000, Entries)}");
                var encodedStates = new byte[Entries][];
                for (var entry = 0; entry < Entries; entry++) encodedStates[entry] = Encode(store, checkedStates[entry].State, hashScratch);
                lines.Add($"{name}: native version {Time(() =>
                {
                    for (var entry = 0; entry < Entries; entry++) _ = GesEntryDelta.NativeVersion(type, store, view, checkedStates[entry].Version, encodedStates[entry]);
                }, 1_000, Entries)}");
            }

            var scratch = new byte[4096];
            var deltaScratch = new byte[4096];
            var buffer = new GesWireBuffer();
            var current = new byte[Entries][];
            var previous = new byte[Entries][];
            for (var entry = 0; entry < Entries; entry++)
            {
                previous[entry] = Encode(bound, states.Value(entry, 0), scratch);
                current[entry] = Encode(bound, states.Value(entry, 1), scratch);
            }

            var revision = network.FindStore("BotCard")!.Type;
            var revisionView = network.FindStore("BotCard")!.View.Declaration;
            lines.Add($"encode + copy {Time(() =>
            {
                for (var entry = 0; entry < Entries; entry++)
                {
                    var length = GesSchemaValues.Encode(bound, states.Value(entry, 1), scratch);
                    _ = scratch.AsSpan(0, length).ToArray();
                }
            }, 1_000, Entries)}");
            var hashes = new GesHash32[Entries];
            for (var entry = 0; entry < Entries; entry++) hashes[entry] = GesEntryDelta.EntryHash(sha256, current[entry]);
            lines.Add($"write entry (delta) {Time(() =>
            {
                buffer.Clear();
                for (var entry = 0; entry < Entries; entry++)
                {
                    var item = new GesEntryItem(states.Handles["BotCard"][entry], hashes[entry], GesValue.GesInteger(2), current[entry]);
                    GesEntryDelta.WriteEntry(buffer, bound, in item, previous[entry], deltaScratch);
                }
            }, 1_000, Entries)}");

            // The receiver's steps for one entry: reading it, the delta applied to the held encoding, the entry hash check over
            // the rebuilt bytes, the decode; and for comparison the content hash it checked before phase B.
            var written = buffer.Span.ToArray();
            lines.Add($"receiver: read + apply delta {Time(() =>
            {
                var cursor = new GesWireCursor(written);
                for (var entry = 0; entry < Entries; entry++)
                {
                    var read = GesEntryDelta.ReadEntry(ref cursor, revision, 4096);
                    _ = GesEntryDelta.Encoding(bound, in read, previous[entry], deltaScratch);
                }
            }, 1_000, Entries)}");
            lines.Add($"receiver: decode {Time(() =>
            {
                for (var entry = 0; entry < Entries; entry++) _ = GesEntryDelta.Decode(bound, current[entry]);
            }, 1_000, Entries)}");
            var decoded = new GesValue[Entries];
            for (var entry = 0; entry < Entries; entry++) decoded[entry] = GesEntryDelta.Decode(bound, current[entry]);
            lines.Add($"receiver: content hash {Time(() =>
            {
                for (var entry = 0; entry < Entries; entry++) _ = GesSchemaValues.ProjectedHash(revision, revisionView, decoded[entry]);
            }, 1_000, Entries)}");
            lines.Add($"receiver: entry hash {Time(() =>
            {
                for (var entry = 0; entry < Entries; entry++) _ = GesEntryDelta.EntryHash(sha256, current[entry]);
            }, 1_000, Entries)}");
            lines.Add($"receiver: read + apply + entry hash + decode {Time(() =>
            {
                var cursor = new GesWireCursor(written);
                for (var entry = 0; entry < Entries; entry++)
                {
                    var read = GesEntryDelta.ReadEntry(ref cursor, revision, 4096);
                    var encoded = GesEntryDelta.Encoding(bound, in read, previous[entry], deltaScratch);
                    if (GesEntryDelta.EntryHash(sha256, encoded) != read.Version) throw new InvalidOperationException("The entry hash differs.");
                    _ = GesEntryDelta.Decode(bound, encoded);
                }
            }, 1_000, Entries)}");

            // The hash of one state: today's content hash, against SHA-256 over the encoded view bytes the store writes anyway.
            var state = states.Value(7, 1);
            var digest = new byte[32];
            var encodedLength = GesSchemaValues.Encode(bound, state, scratch);
            lines.Add($"hash: content hash (streaming writer) {Time(() => GesSchemaValues.ContentHash(revision, state), 100_000, 1)}");
            lines.Add($"hash: encode view bytes ({encodedLength} bytes) {Time(() => GesSchemaValues.Encode(bound, state, scratch), 100_000, 1)}");
            lines.Add($"hash: SHA-256 over the encoded bytes (static TryHashData) {Time(() => SHA256.TryHashData(scratch.AsSpan(0, encodedLength), digest, out _), 100_000, 1)}");
            lines.Add($"hash: entry hash (reused SHA256 instance) {Time(() => GesEntryDelta.EntryHash(sha256, scratch.AsSpan(0, encodedLength)), 100_000, 1)}");
            lines.Add($"hash: encode + entry hash {Time(() =>
            {
                var length = GesSchemaValues.Encode(bound, state, scratch);
                GesEntryDelta.EntryHash(sha256, scratch.AsSpan(0, length));
            }, 100_000, 1)}");
        }

        Console.WriteLine("Store push steps (C#), per entry:\n" + string.Join('\n', lines));
    }

    // The time and bytes per item of an action that handles `items` items, after a tenth of the rounds as warm-up.
    private static string Time(Action action, int rounds, int items)
    {
        for (var round = 0; round < rounds / 10; round++) action();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var round = 0; round < rounds; round++) action();
        var end = Stopwatch.GetTimestamp();
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        var count = (double)rounds * items;
        return $"{(end - start) * 1_000_000.0 / Stopwatch.Frequency / count:0.000} µs, {bytes / count:0} bytes";
    }

    private static byte[] Encode(GesBoundSchema bound, GesValue state, byte[] scratch) => scratch.AsSpan(0, GesSchemaValues.Encode(bound, state, scratch)).ToArray();

    // Pushes the first `changedCount` entries of one store to `count` connections `warmup + measured` times; returns the measured
    // push and delivery per push.
    private static Sample Measure(GesBoundNetwork network, States states, string typeName, bool oneGroup, int count, int warmup, int measured, int changedCount = Entries)
    {
        var type = network.FindStore(typeName)!.Type;
        var owner = new Owner(states, typeName);
        var loops = new GesNetworkSimulator[count];
        var servers = new List<GesNetworkConnection>(count);
        // The connections share the owner work as the clients of one server end do (phase C).
        var share = new GesNetworkOwnerShare();
        var now = 0L;
        for (var position = 0; position < count; position++)
        {
            var loop = Connected(network);
            loop.Server.OwnerShare = share;
            loop.Server.SetParty(GesValue.GesMap(("viewer", GesValue.GesInteger(oneGroup ? 1000 : 1000 + position))));
            loop.Server.Own(type, owner);
            loops[position] = loop;
            servers.Add(loop.Server);
        }

        // The static subscriptions take the initial state.
        now = Math.Max(now, loops.Max(loop => loop.Now));
        var views = network.Views(typeName).Length;
        Deliver(loops, ref now, typeName, views);
        var changed = states.Handles[typeName][..changedCount];
        var empty = Array.Empty<GesHandle>();
        double pushTicks = 0, pushBytes = 0, deliveryTicks = 0, deliveryBytes = 0;
        for (var push = 0; push < warmup + measured; push++)
        {
            states.Advance();
            if (push == warmup)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            GesNetworkConnection.PushRound(servers, typeName, empty, changed, empty);
            var pushed = Stopwatch.GetTimestamp();
            var afterPush = GC.GetAllocatedBytesForCurrentThread();
            Deliver(loops, ref now, typeName, views);
            var delivered = Stopwatch.GetTimestamp();
            var afterDelivery = GC.GetAllocatedBytesForCurrentThread();
            if (push < warmup) continue;
            pushTicks += pushed - start;
            pushBytes += afterPush - before;
            deliveryTicks += delivered - pushed;
            deliveryBytes += afterDelivery - afterPush;
        }

        // Every receiver holds the last pushed state.
        var expected = states.Current(0);
        foreach (var loop in loops)
        {
            Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
            Assert.AreEqual(expected.ToString(), loop.Client.Store(type)[GesStore.EntryId(changed[0])]!.Value.ToString());
        }

        var toMicroseconds = 1_000_000.0 / Stopwatch.Frequency / measured;
        return new Sample(pushTicks * toMicroseconds, pushBytes / measured, deliveryTicks * toMicroseconds, deliveryBytes / measured);
    }

    // Runs every connection to the next push time and checks that each receiver reported one store update per view.
    private static void Deliver(GesNetworkSimulator[] loops, ref long now, string typeName, int views)
    {
        now += PushInterval;
        foreach (var loop in loops)
        {
            loop.Advance(now);
            var updates = 0;
            for (var next = loop.Client.NextEvent(); next.Kind != GesNetworkEventKind.None; next = loop.Client.NextEvent())
            {
                if (next.Kind == GesNetworkEventKind.StoreUpdated) updates++;
                else if (next.Kind == GesNetworkEventKind.Closed) Assert.Fail($"closed {next.Code} {next.Detail} {next.Cause}");
            }

            Assert.AreEqual(views, updates, typeName);
        }
    }

    private static GesNetworkSimulator Connected(GesBoundNetwork network)
    {
        var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, GesNetworkOptions.InProcess());
        var server = GesNetworkConnection.CreateServer(network, 0, GesNetworkOptions.InProcess());
        var loop = new GesNetworkSimulator(client, server, 0, 0, 0);
        var now = 0L;
        while (server.State != GesNetworkState.AwaitAccept && now < 10_000_000) loop.Advance(now += 1_000);
        Assert.AreEqual(GesNetworkEventKind.Connecting, server.NextEvent().Kind);
        server.Accept();
        while (client.State != GesNetworkState.Connected && now < 10_000_000) loop.Advance(now += 1_000);
        Assert.AreEqual(GesNetworkEventKind.Connected, client.NextEvent().Kind);
        Assert.AreEqual(GesNetworkEventKind.Connected, server.NextEvent().Kind);
        return loop;
    }

    // The owner's 64 bots: two prebuilt states per bot that alternate with every push, so that every push changes every
    // entry, and the revision of the push. The states round-trip through the view encoding once, so that the receiver's
    // decoded state has the owner's content hash.
    private sealed class States
    {
        private readonly GesValue[][] _values = [new GesValue[Entries], new GesValue[Entries]];
        private long _revision = 1;

        public States(GesBoundSchema bound)
        {
            var scratch = new byte[4096];
            foreach (var typeName in new[] { "BotCard", "BotHash", "BotSeen", "BotView" })
                Handles[typeName] = [.. Enumerable.Range(0, Entries).Select(bot => GesHandle.Create(typeName, GesValue.GesInteger(bot)))];
            for (var phase = 0; phase < 2; phase++)
            {
                for (var bot = 0; bot < Entries; bot++)
                {
                    var tick = phase * 7 + bot;
                    var literal = $":Record(\"BotCard\", [bot: {bot}, health: {50 + tick % 50}.{tick % 10}, shieldPoints: {tick % 20}.5, batteryCharge: {tick % 100}%, "
                        + $"generatorOutput: {1200 + tick}W, generatorLimit: 1500W, hullTemperature: {300 + tick % 40}.4K, emSignature: {800 + tick}.25W, "
                        + $"infraredSignature: {400 + tick}.75W, hasScriptError: false, damageDealt: {tick * 3}.2, kills: {tick % 8}])";
                    var state = GesValue.ParseLiteral(literal);
                    var length = GesSchemaValues.Encode(bound, state, scratch);
                    _values[phase][bot] = GesSchemaValues.Decode(bound, scratch.AsSpan(0, length)).Value;
                }
            }
        }

        public Dictionary<string, GesHandle[]> Handles { get; } = [];

        public GesValue Value(int bot, int phase) => _values[phase][bot];

        public GesValue Current(int bot) => _values[(int)(_revision & 1)][bot];

        public long Revision => _revision;

        public void Advance() => _revision++;
    }

    // The owner's resolver of one store: lists the 64 bots and answers each with its current state, with the push's revision
    // for a revision type.
    private sealed class Owner(States states, string typeName) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            var state = states.Current((int)call.Handle.Id.AsInteger());
            if (typeName == "BotHash") call.SetState(state);
            else call.SetState(state, GesValue.GesInteger(states.Revision));
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => states.Handles[typeName];
    }
}
