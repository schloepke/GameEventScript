// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// Stores on a connection (specs/Network.md#stores): index and resolve requests, entries in full and as deltas, the
// receiver cache, sending state and the order of store frames before latest messages.
[TestClass]
public sealed class GesNetworkStoreTests
{
    private const string Source = """
        schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 default 5, tags: :List(:Number integer between 0 and 9) max 4 }
        schema :Contact as { label: :Text max 16 }
        schema :Brain as { level: :Number integer between 0 and 9 }
        projection :UnitPublic of :Composition as { name, tags }
        handle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)
        handle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535
        handle @Target of :Contact with id :Number integer between 0 and 65535
        handle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15
        handle @Body of :Contact attached to @Drone
        handle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision
        handle @Mind of :Brain keyed by @Target
        wire schema :World as { units: :List(@Unit(:UnitPublic)) max 8, fleet: :List(:List(@Drone) max 2) max 2, slots: :List(@UnitSlot) max 4, body: @Body, stats: :Map(@Stats → :Number integer between 0 and 9) max 4, mind: @Mind }
        wire schema :Tick as { units: :List(@Unit(:UnitPublic)) max 8 }
        wire schema :Order as { unit: @Unit, drone: @Drone~ }
        network :Game as {
          server sends :World reliable
          server publishes :Tick latest
          client sends :Order reliable
          server owns @Unit as :UnitPublic sending state
          server owns @Drone sending state
          server owns @Stats sending state
          server owns @Mind
          client owns @Target
        }
        """;

    private static readonly GesNetworkOptions Plain = new() { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    private static GesSchemaSet Set => GesSchemaSet.Parse(Source);

    private static GesHandleType Type(GesSchemaSet set, string name) => set.HandleTypes.Single(type => type.Name == name);

    private static GesNetworkSimulator Connected(GesBoundNetwork network, GesNetworkOptions? options = null, int lossPerMille = 0, long seed = 0)
    {
        var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, options ?? Plain);
        var server = GesNetworkConnection.CreateServer(network, 0, options ?? Plain);
        var loop = new GesNetworkSimulator(client, server, seed, 1000, 0, lossPerMille);
        var now = 0L;
        while (server.State != GesNetworkState.AwaitAccept && now < 10_000_000) loop.Advance(now += 1_000);
        Assert.AreEqual(GesNetworkEventKind.Connecting, server.NextEvent().Kind);
        server.Accept();
        while (client.State != GesNetworkState.Connected && now < 10_000_000) loop.Advance(now += 1_000);
        Assert.AreEqual(GesNetworkEventKind.Connected, client.NextEvent().Kind);
        Assert.AreEqual(GesNetworkEventKind.Connected, server.NextEvent().Kind);
        return loop;
    }

    private static void Settle(GesNetworkSimulator loop, ref long now)
    {
        for (var step = 0; step < 400; step++) loop.Advance(now += 10_000);
    }

    private static List<string> Drain(GesNetworkConnection connection)
    {
        var events = new List<string>();
        for (var next = connection.NextEvent(); next.Kind != GesNetworkEventKind.None; next = connection.NextEvent())
        {
            events.Add(next.Kind switch
            {
                GesNetworkEventKind.StoreUpdated => $"store {next.Route}",
                GesNetworkEventKind.Message => $"message {next.Route}",
                GesNetworkEventKind.Closed => $"closed {next.Code}",
                _ => next.Kind.ToString(),
            });
        }

        return events;
    }

    private static GesValue Composition(string name, long mass, params long[] tags)
        => GesValue.GesRecord("Composition", ("name", GesValue.GesText(name)), ("mass", GesValue.GesInteger(mass)), ("tags", GesValue.GesList([.. tags.Select(tag => GesValue.GesInteger(tag))])));

    private static GesValue Brain(long level) => GesValue.GesRecord("Brain", ("level", GesValue.GesInteger(level)));

    // An owner's objects: states by identity, with a revision for revision types; counts the resolve calls. With
    // AnswersUnchanged it answers unchanged when the held version is the current revision.
    private sealed class Objects : IGesHandleResolver
    {
        public bool AnswersUnchanged { get; set; }

        public int Unchanged { get; private set; }

        public List<string> Held { get; } = [];

        public Dictionary<GesHandle, (GesValue State, long Revision)> States { get; } = [];

        public List<string> Hidden { get; } = [];

        public int Calls { get; private set; }

        public List<GesSchema?> Projections { get; } = [];

        public void Resolve(GesHandleResolveCall call)
        {
            Calls++;
            Projections.Add(call.Projection);
            var identity = call.Handle;
            Held.Add(call.HeldVersion.IsNothing ? "-" : call.HeldVersion.ToString());
            if (Hidden.Contains(identity.ToString())) call.SetNotVisible();
            else if (AnswersUnchanged && !call.HeldVersion.IsNothing && States.TryGetValue(identity, out var current) && call.HeldVersion.IntegerValue == current.Revision)
            {
                call.SetUnchanged();
                Unchanged++;
            }
            else if (!States.TryGetValue(identity, out var entry)) call.SetMissing();
            else if (call.HandleType.Name is "Drone" or "Stats") call.SetState(entry.State, GesValue.GesInteger(entry.Revision));
            else call.SetState(entry.State);
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];
    }

    private static GesHandle Unit(string id) => GesHandle.Create("Unit", GesValue.GesText(id));

    private static GesHandle Drone(long id) => GesHandle.Create("Drone", GesValue.GesInteger(id));

    private static GesHandle Target(long id) => GesHandle.Create("Target", GesValue.GesInteger(id));

    [TestMethod]
    public void FetchSyncsTheIndexAndLoadsOnlyNewOrChangedEntries()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var objects = new Objects();
        objects.States[Drone(1)] = (Composition("alpha", 10, 1, 2), 1);
        objects.States[Drone(2)] = (Composition("beta", 20), 1);
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, objects);
        var now = 0L;

        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
        Settle(loop, ref now);
        var index = network.FindStore("Drone")!.Index;
        CollectionAssert.AreEqual(new[] { $"store {index}" }, Drain(loop.Client));
        var store = loop.Client.Store(drone);
        Assert.HasCount(2, store.Entries);
        StringAssert.Contains(store[GesStore.EntryId(Drone(1))]!.Value.ToString(), "alpha");

        // A second fetch with one entry changed, one removed and one added requests only the changed and the new one.
        objects.States[Drone(1)] = (Composition("alpha", 11, 1, 2), 2);
        objects.States.Remove(Drone(2));
        objects.States[Drone(3)] = (Composition("gamma", 30, 3), 1);
        var calls = objects.Calls;
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
        Settle(loop, ref now);
        // The index answer drops the removed entry at once; the requested entries follow.
        CollectionAssert.AreEqual(new[] { $"store {index}", $"store {index}" }, Drain(loop.Client));
        store = loop.Client.Store(drone);
        CollectionAssert.AreEqual(new[] { GesStore.EntryId(Drone(1)), GesStore.EntryId(Drone(3)) }, store.Entries.Select(entry => entry.Id).ToArray());
        StringAssert.Contains(store[GesStore.EntryId(Drone(1))]!.Value.ToString(), "11");
        // The index resolves both, the resolve request both again.
        Assert.AreEqual(calls + 4, objects.Calls);
        Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
    }

    [TestMethod]
    public void TheOwnerEntryTableKeepsOnlyTheEntriesAReceiverHolds()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var objects = new Objects();
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, objects);
        var store = network.FindStore("Drone")!;
        var now = 0L;
        int TableCount() => loop.Server.OwnerShare!.Entries(store, int.MaxValue).Count;

        // Entries removed one after another: the fetch after each removal lists none, and the table forgets it.
        for (var id = 0; id < 4; id++)
        {
            objects.States[Drone(id)] = (Composition($"drone {id}", id), 1);
            Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
            Settle(loop, ref now);
            Assert.HasCount(1, loop.Client.Store(drone).Entries);
            Assert.AreEqual(1, TableCount());
            objects.States.Remove(Drone(id));
            Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
            Settle(loop, ref now);
            Assert.IsEmpty(loop.Client.Store(drone).Entries);
            Assert.AreEqual(0, TableCount());
        }

        // A receiver that resolves an entry holds it until its connection closes.
        objects.States[Drone(7)] = (Composition("drone 7", 7), 1);
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(7)]));
        Settle(loop, ref now);
        Assert.AreEqual(1, TableCount());
        loop.Server.Close("");
        Assert.AreEqual(0, TableCount());
    }

    [TestMethod]
    public void FetchListsOneModuleAndTheCacheHoldsTheProjection()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var objects = new Objects();
        objects.States[Unit("fleet.alpha")] = (Composition("alpha", 10, 1), 0);
        objects.States[Unit("fleet.beta")] = (Composition("beta", 20), 0);
        objects.States[Unit("base.home")] = (Composition("home", 30), 0);
        var unit = Type(set, "Unit");
        loop.Server.Own(unit, objects);
        var now = 0L;

        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(unit, "fleet"));
        Settle(loop, ref now);
        var store = loop.Client.Store(unit);
        CollectionAssert.AreEqual(new[] { GesStore.EntryId(Unit("fleet.alpha")), GesStore.EntryId(Unit("fleet.beta")) }, store.Entries.Select(entry => entry.Id).ToArray());
        // The owner resolves the projection the route names; the cache holds it without the hidden field.
        Assert.IsTrue(objects.Projections.All(projection => projection?.Name == "UnitPublic"));
        var alpha = store[GesStore.EntryId(Unit("fleet.alpha"))]!;
        StringAssert.Contains(alpha.Value.ToString(), "alpha");
        Assert.DoesNotContain("mass", alpha.Value.ToString());
        Assert.IsTrue(store.Contains(Unit("fleet.alpha")));
        Assert.IsFalse(store.Contains(Unit("base.home")));
        Assert.ThrowsExactly<ArgumentException>(() => loop.Client.Fetch(unit, new string('m', 257)));
        Assert.ThrowsExactly<ArgumentException>(() => loop.Server.Fetch(unit, ""));
        Assert.ThrowsExactly<ArgumentException>(() => loop.Client.Own(unit, objects));
    }

    [TestMethod]
    public void TheReceiverResolverAnswersMissingAndRequestsTheEntry()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var objects = new Objects();
        objects.States[Drone(7)] = (GesValue.GesRecord("Composition", ("name", GesValue.GesText("seven")), ("tags", GesValue.GesList([]))), 3);
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, objects);
        var resolver = loop.Client.Resolver(drone);
        Assert.AreSame(resolver, loop.Client.Resolver(drone));
        var binding = new GameEventScript.Runtime.Vm.GesHandleBinding(drone, resolver);
        var now = 0L;

        Assert.IsTrue(Read(binding, drone, Drone(7)).State.IsNothing);
        Settle(loop, ref now);
        var state = Read(binding, drone, Drone(7));
        StringAssert.Contains(state.State.ToString(), "seven");
        // The default of a field the owner left out is part of the state.
        StringAssert.Contains(state.State.ToString(), "5");
        Assert.AreEqual(3L, state.Version.IntegerValue);

        // An object the owner no longer shows leaves the cache.
        objects.Hidden.Add(Drone(7).ToString());
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(7)]));
        Settle(loop, ref now);
        Assert.IsEmpty(loop.Client.Store(drone).Entries);
        Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
    }

    [TestMethod]
    public void TheOwnerPassesTheHeldVersionAndAnswersUnchangedWithoutResolving()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var objects = new Objects { AnswersUnchanged = true };
        objects.States[Drone(1)] = (Composition("alpha", 10, 1, 2), 1);
        objects.States[Drone(2)] = (Composition("beta", 20), 1);
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, objects);
        var now = 0L;

        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { "-", "-", "-", "-" }, objects.Held);
        Assert.AreEqual(0, objects.Unchanged);

        // The owner passes the version of what the receiver holds; unchanged entries list the held content hash, and the
        // receiver requests only the changed one.
        objects.States[Drone(2)] = (Composition("beta", 21), 2);
        objects.Held.Clear();
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { "1", "1", "1" }, objects.Held);
        Assert.AreEqual(1, objects.Unchanged);
        var store = loop.Client.Store(drone);
        StringAssert.Contains(store[GesStore.EntryId(Drone(2))]!.Value.ToString(), "21");

        // A resolve request of an unchanged entry answers it unchanged; the receiver keeps its entry.
        Drain(loop.Client);
        objects.Held.Clear();
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(1), Drone(2)]));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { "1", "2" }, objects.Held);
        Assert.AreEqual(3, objects.Unchanged);
        Assert.IsEmpty(Drain(loop.Client));
        StringAssert.Contains(loop.Client.Store(drone)[GesStore.EntryId(Drone(1))]!.Value.ToString(), "alpha");
        Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
    }

    // The owner's cost of answering resolve requests of entries the receiver holds unchanged, with a resolver that answers
    // its state and one that answers unchanged; prints both per entry.
    [TestMethod]
    [TestCategory("Performance")]
    public void OwnerUnchangedAnswerCost()
    {
        foreach (var unchanged in new[] { false, true, false, true })
        {
            var set = Set;
            var network = set.Network("Game").Bind();
            var loop = Connected(network);
            var objects = new Objects { AnswersUnchanged = unchanged };
            var identities = new List<GesHandle>();
            for (var id = 0; id < 32; id++)
            {
                objects.States[Drone(id)] = (Composition("drone" + id, id, 1, 2, 3), 1);
                identities.Add(Drone(id));
            }

            loop.Server.Own(Type(set, "Drone"), objects);
            var now = 0L;
            loop.Client.Resolve(identities);
            Settle(loop, ref now);
            const int Rounds = 2000;
            for (var round = 0; round < 200; round++)
            {
                objects.Held.Clear();
                objects.Projections.Clear();
                loop.Client.Resolve(identities);
                for (var step = 0; step < 4; step++) loop.Advance(now += 10_000);
            }

            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var round = 0; round < Rounds; round++)
            {
                objects.Held.Clear();
                objects.Projections.Clear();
                loop.Client.Resolve(identities);
                for (var step = 0; step < 4; step++) loop.Advance(now += 10_000);
            }

            watch.Stop();
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
            Console.WriteLine($"{(unchanged ? "unchanged" : "state")}: {watch.Elapsed.TotalMicroseconds / Rounds / identities.Count:F2} µs, {(double)bytes / Rounds / identities.Count:F0} B per entry");
        }
    }

    [TestMethod]
    public void TheCacheResolverAnswersUnchangedForTheVersionItHolds()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var drones = new Objects();
        drones.States[Drone(4)] = (Composition("four", 4), 6);
        var units = new Objects();
        units.States[Unit("u")] = (Composition("unit", 1, 2), 0);
        var drone = Type(set, "Drone");
        var unit = Type(set, "Unit");
        loop.Server.Own(drone, drones);
        loop.Server.Own(unit, units);
        var now = 0L;
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(4), Unit("u")]));
        Settle(loop, ref now);
        var droneBinding = new GameEventScript.Runtime.Vm.GesHandleBinding(drone, loop.Client.Resolver(drone));
        var unitBinding = new GameEventScript.Runtime.Vm.GesHandleBinding(unit, loop.Client.Resolver(unit));

        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Unchanged, Answer(droneBinding, drone, Drone(4), GesValue.GesInteger(6)));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Answer(droneBinding, drone, Drone(4), GesValue.GesInteger(5)));
        // A hash type holds its content hash, the version its answer carries.
        var view = set.Schemas.Single(schema => schema.Name == "UnitPublic");
        var unitState = Read(unitBinding, unit, Unit("u"), view);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Unchanged, Answer(unitBinding, unit, Unit("u"), unitState.Version, view));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Answer(unitBinding, unit, Unit("u"), GesValue.GesBytes(new byte[32]), view));
    }

    private static GesHandleResolveCall.AnswerKind Answer(GameEventScript.Runtime.Vm.GesHandleBinding binding, GesHandleType type, GesHandle handle, GesValue held, GesSchema? projection = null)
    {
        var batch = new GesHandleResolveBatch();
        try
        {
            batch.Add(handle, type, projection, 0, held);
            GameEventScript.Runtime.Vm.GesHandleStates.ResolveMany(binding, batch);
            return batch[0].Answer;
        }
        finally
        {
            batch.End();
        }
    }

    private static GameEventScript.Runtime.Vm.GesHandleState Read(GameEventScript.Runtime.Vm.GesHandleBinding binding, GesHandleType type, GesHandle handle, GesSchema? projection = null)
    {
        var batch = new GesHandleResolveBatch();
        try
        {
            batch.Add(handle, type, projection, 0);
            GameEventScript.Runtime.Vm.GesHandleStates.ResolveMany(binding, batch);
            return GameEventScript.Runtime.Vm.GesHandleStates.Check(type, batch[0], false);
        }
        finally
        {
            batch.End();
        }
    }

    private static GesValue World(GesHandle body, params long[] drones)
        => GesValue.GesRecord(
            "World",
            ("units", GesValue.GesList([GesValue.GesHandle(Unit("fleet.alpha"))])),
            ("fleet", GesValue.GesList([GesValue.GesList([.. drones.Select(id => GesValue.GesHandle(Drone(id)))]), GesValue.GesList([])])),
            ("slots", GesValue.GesList([GesValue.GesHandle(GesHandle.CreateAttached("UnitSlot", Unit("fleet.alpha"), GesValue.GesInteger(2)))])),
            ("body", GesValue.GesHandle(body)),
            ("stats", GesValue.GesMapOfKeys([GesValue.GesHandle(GesHandle.CreateKeyed("Stats", Target(4), GesValue.GesInteger(1)))], [GesValue.GesInteger(3)])),
            ("mind", GesValue.GesHandle(GesHandle.CreateKeyed("Mind", Target(4)))));

    private static byte[] Encode(GesBoundSchema schema, GesValue value)
    {
        var buffer = new byte[4096];
        return buffer.AsSpan(0, GesSchemaValues.Encode(schema, value, buffer)).ToArray();
    }

    [TestMethod]
    public void SendingStateSendsTheEntriesTheReceiverLacksBeforeTheMessage()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var units = new Objects();
        units.States[Unit("fleet.alpha")] = (Composition("alpha", 10, 1), 0);
        var drones = new Objects();
        drones.States[Drone(1)] = (Composition("one", 1), 1);
        drones.States[Drone(2)] = (Composition("two", 2), 1);
        var stats = new Objects();
        stats.States[GesHandle.CreateKeyed("Stats", Target(4), GesValue.GesInteger(1))] = (Brain(6), 2);
        var minds = new Objects();
        minds.States[GesHandle.CreateKeyed("Mind", Target(4))] = (Brain(1), 0);
        loop.Server.Own(Type(set, "Unit"), units);
        loop.Server.Own(Type(set, "Drone"), drones);
        loop.Server.Own(Type(set, "Stats"), stats);
        loop.Server.Own(Type(set, "Mind"), minds);
        var root = network.Roots[0];
        var now = 0L;

        // Attached and keyed handles with and without a part, nested bounded lists and a handle-keyed Map travel.
        var world = World(GesHandle.CreateAttached("Body", Drone(1)), 1, 2);
        var payload = Encode(root, world);
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Server.Send(0, payload));
        Settle(loop, ref now);
        var events = Drain(loop.Client);
        string Store(string name) => $"store {network.FindStore(name)!.Index}";
        // Every store event comes before the message; @Mind does not send state.
        CollectionAssert.AreEquivalent(new[] { Store("Unit"), Store("Drone"), Store("Stats"), "message 0" }, events);
        Assert.AreEqual("message 0", events[^1]);
        Assert.HasCount(2, loop.Client.Store(Type(set, "Drone")).Entries);
        Assert.HasCount(1, loop.Client.Store(Type(set, "Stats")).Entries);
        Assert.IsEmpty(loop.Client.Store(Type(set, "Mind")).Entries);

        // The same value again sends no entries; a changed object sends its entry alone.
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Server.Send(0, payload));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { "message 0" }, Drain(loop.Client));
        drones.States[Drone(2)] = (Composition("two", 22), 2);
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Server.Send(0, payload));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { Store("Drone"), "message 0" }, Drain(loop.Client));
        StringAssert.Contains(loop.Client.Store(Type(set, "Drone"))[GesStore.EntryId(Drone(2))]!.Value.ToString(), "22");
    }

    [TestMethod]
    public void TheDerivedSendQueueHoldsTheLargestMessageWithTheStateOfOneEntry()
    {
        // Message and store frame each exceed half the default send queue; the derived limit holds both together.
        var set = GesSchemaSet.Parse("""
            schema :Big as { text: :Text max 600000 }
            handle @Item of :Big with id :Number integer between 0 and 99
            wire schema :Carry as { text: :Text max 600000, item: @Item }
            network :Large as {
              server sends :Carry reliable
              server owns @Item sending state
            }
            """);
        var network = set.Network("Large").Bind();
        var loop = Connected(network);
        var items = new Objects();
        var text = new string('x', 600000);
        var item = GesHandle.Create("Item", GesValue.GesInteger(1));
        items.States[item] = (GesValue.GesRecord("Big", ("text", GesValue.GesText(text))), 0);
        loop.Server.Own(Type(set, "Item"), items);
        var buffer = new byte[700000];
        var value = GesValue.GesRecord("Carry", ("text", GesValue.GesText(text)), ("item", GesValue.GesHandle(item)));
        var payload = buffer.AsSpan(0, GesSchemaValues.Encode(network.Roots[0], value, buffer)).ToArray();
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Server.Send(0, payload));
        var now = 0L;
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { $"store {network.FindStore("Item")!.Index}", "message 0" }, Drain(loop.Client));
    }

    [TestMethod]
    public void TheWireCarriesEveryHandleFormUnchanged()
    {
        var network = Set.Network("Game").Bind();
        var root = network.Roots[0];
        foreach (var world in new[] { World(GesHandle.CreateAttached("Body", Drone(1)), 1, 2), World(GesHandle.CreateAttached("Body", Drone(99))) })
        {
            var payload = Encode(root, world);
            var decoded = GesSchemaValues.Decode(root, payload).Value;
            Assert.AreEqual(world.ToString(), decoded.ToString());
            CollectionAssert.AreEqual(payload, Encode(root, decoded));
        }
    }

    [TestMethod]
    public void AStateNeverArrivesAfterTheLatestMessageThatNamesIt()
    {
        for (var seed = 1L; seed <= 8; seed++)
        {
            var set = Set;
            var network = set.Network("Game").Bind();
            var datagram = new GesNetworkOptions { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None, Transport = GesNetworkTransport.Datagram };
            var loop = Connected(network, datagram, lossPerMille: 300, seed: seed);
            var units = new Objects();
            loop.Server.Own(Type(set, "Unit"), units);
            loop.Server.Subscribe(1);
            var seen = new HashSet<string>();
            var now = 10_000_000L;
            var checkedMessages = 0;
            for (var round = 0; round < 20; round++)
            {
                var id = $"fleet.u{round}";
                units.States[Unit(id)] = (Composition(id, round), 0);
                var tick = GesValue.GesRecord("Tick", ("units", GesValue.GesList([GesValue.GesHandle(Unit(id))])));
                Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Server.Publish(1, Encode(network.Roots[1], tick)));
                for (var step = 0; step < 20; step++) loop.Advance(now += 5_000);
                for (var next = loop.Client.NextEvent(); next.Kind != GesNetworkEventKind.None; next = loop.Client.NextEvent())
                {
                    if (next.Kind != GesNetworkEventKind.Message) continue;
                    checkedMessages++;
                    var named = GesSchemaValues.Decode(network.Roots[1], next.Payload).Value.ToString();
                    foreach (var entry in loop.Client.Store(Type(set, "Unit")).Entries) seen.Add(entry.Id);
                    Assert.IsTrue(seen.Any(entryId => named.Contains(entryId[(entryId.IndexOf('.') + 1)..], StringComparison.Ordinal)), $"seed {seed}: {named}");
                }
            }

            Assert.AreEqual(GesNetworkState.Connected, loop.Client.State, $"seed {seed}");
            Assert.IsGreaterThan(0, checkedMessages, $"seed {seed}");
        }
    }

    [TestMethod]
    public void AReceiverStoreBeyondItsLimitClosesTheConnection()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var options = new GesNetworkOptions { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None, MaxStoreBytes = 64 };
        var loop = Connected(network, options);
        var drones = new Objects();
        for (var id = 0; id < 20; id++) drones.States[Drone(id)] = (Composition($"drone number {id}", id), 1);
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, drones);
        var now = 0L;
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
        Settle(loop, ref now);
        CollectionAssert.Contains(Drain(loop.Client), "closed network.queueFull");
    }

    private sealed class Waiter : IGesHandleWaiter
    {
        public int Arrivals { get; private set; }

        public void Arrived() => Arrivals++;
    }

    // Asks the resolver for the current answer of one handle, as a host does for a resolved parameter.
    private static GesHandleResolveCall.AnswerKind Current(IGesHandleResolver resolver, GesHandleType type, GesHandle handle, IGesHandleWaiter waiter, bool repeated)
    {
        var batch = new GesHandleResolveBatch();
        try
        {
            var call = batch.Add(handle, type, null, 0);
            if (repeated) call.MarkRepeated();
            resolver.ResolveCurrent(batch, waiter);
            return call.Answer;
        }
        finally
        {
            batch.End();
        }
    }

    [TestMethod]
    public void TheCacheResolverWaitsForWhatIsNotCurrentAndAnswersFromTheCacheOtherwise()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var minds = new Objects();
        minds.States[GesHandle.CreateKeyed("Mind", Target(4))] = (Brain(3), 0);
        var drones = new Objects();
        drones.States[Drone(2)] = (Composition("two", 2), 4);
        var mind = Type(set, "Mind");
        var drone = Type(set, "Drone");
        loop.Server.Own(mind, minds);
        loop.Server.Own(drone, drones);
        var mindResolver = loop.Client.Resolver(mind);
        var droneResolver = loop.Client.Resolver(drone);
        Assert.AreEqual(GesHandleAuthority.Cache, mindResolver.Authority);
        var waiter = new Waiter();
        var now = 0L;

        // A store without sending state is asked; the waiter hears of the answer, and the repeated ask takes it.
        var handle = GesHandle.CreateKeyed("Mind", Target(4));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(mindResolver, mind, handle, waiter, false));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(mindResolver, mind, handle, waiter, false));
        Settle(loop, ref now);
        Assert.AreEqual(1, waiter.Arrivals);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Current(mindResolver, mind, handle, waiter, true));
        Assert.IsTrue(mindResolver.Contains(handle));

        // A later message asks again even though the cache holds the entry.
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(mindResolver, mind, handle, waiter, false));
        Settle(loop, ref now);
        Assert.AreEqual(2, waiter.Arrivals);

        // A store with sending state already sent what the message names: its cache answers at once, missing included.
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Missing, Current(droneResolver, drone, Drone(2), waiter, false));
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(2)]));
        Settle(loop, ref now);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Current(droneResolver, drone, Drone(2), waiter, false));
        Assert.IsTrue(droneResolver.Contains(GesHandle.Create("Drone", GesValue.GesInteger(2), GesValue.GesInteger(4))));
        Assert.IsFalse(droneResolver.Contains(GesHandle.Create("Drone", GesValue.GesInteger(2), GesValue.GesInteger(5))));

        // A closed connection answers from the cache and wakes every waiter.
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(mindResolver, mind, handle, waiter, false));
        loop.Client.Close("");
        Assert.AreEqual(3, waiter.Arrivals);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Current(mindResolver, mind, handle, waiter, true));
    }

    [TestMethod]
    public void AConnectionThePeerClosesWakesEveryWaiter()
    {
        var set = Set;
        var loop = Connected(set.Network("Game").Bind());
        var mind = Type(set, "Mind");
        loop.Server.Own(mind, new Objects());
        var resolver = loop.Client.Resolver(mind);
        var waiter = new Waiter();
        var now = 0L;
        var handle = GesHandle.CreateKeyed("Mind", Target(4));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(resolver, mind, handle, waiter, false));
        loop.Server.Close("done");
        Settle(loop, ref now);
        Assert.AreEqual(GesNetworkState.Closed, loop.Client.State);
        Assert.AreEqual(1, waiter.Arrivals);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Missing, Current(resolver, mind, handle, waiter, true));
    }

    [TestMethod]
    public void AResolvedArgumentWaitsForItsRequestWhileTheSendQueueIsFull()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var options = new GesNetworkOptions { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None, MaxFramesPerSecond = 1_000_000 };
        var loop = Connected(network, options);
        var minds = new Objects();
        var handle = GesHandle.CreateKeyed("Mind", Target(4));
        minds.States[handle] = (Brain(2), 0);
        var mind = Type(set, "Mind");
        loop.Server.Own(mind, minds);
        var resolver = loop.Client.Resolver(mind);
        var waiter = new Waiter();
        var now = 0L;
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(resolver, mind, handle, waiter, false));
        Settle(loop, ref now);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Current(resolver, mind, handle, waiter, true));

        // The owner changes the entry while the client's send queue holds its largest number of messages: the request
        // cannot be sent, so the cached state is not current and the call waits.
        minds.States[handle] = (Brain(3), 0);
        while (loop.Client.Send(2, [0]) == GesNetworkSendStatus.Queued)
        {
        }

        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(resolver, mind, handle, waiter, false));
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Pending, Current(resolver, mind, handle, waiter, true));
        Assert.AreEqual(1, waiter.Arrivals);

        // Once the queue has room the request goes out, and the answer that arrives is the current one.
        for (var step = 0; step < 2000 && waiter.Arrivals == 1; step++)
        {
            loop.Advance(now += 10_000);
            while (loop.Server.NextEvent().Kind != GesNetworkEventKind.None)
            {
            }
        }

        Assert.AreEqual(2, waiter.Arrivals);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, Current(resolver, mind, handle, waiter, true));
        StringAssert.Contains(loop.Client.Store(mind)[GesStore.EntryId(handle)]!.Value.ToString(), "level: 3");
    }

    [TestMethod]
    public void AFullCacheEvictsTheLeastRecentlyUsedEntriesAndTheOwnerForgetsThem()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var options = new GesNetworkOptions { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None, MaxStoreBytes = 25 };
        var loop = Connected(network, options);
        var drones = new Objects();
        for (var id = 0; id < 3; id++) drones.States[Drone(id)] = (Composition($"drone {id}", id), 1);
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, drones);
        var resolver = loop.Client.Resolver(drone);
        var binding = new GameEventScript.Runtime.Vm.GesHandleBinding(drone, resolver);
        var now = 0L;
        var link = loop.Server.StoreLinkAt(network.FindStore("Drone")!.Index);

        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(0)]));
        Settle(loop, ref now);
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(1)]));
        Settle(loop, ref now);
        Assert.HasCount(2, loop.Client.Store(drone).Entries);
        // Each entry takes 10 bytes, so a third exceeds the limit. Reading drone 0 makes drone 1 the least recently used entry.
        Assert.IsFalse(Read(binding, drone, Drone(0)).State.IsNothing);
        Assert.HasCount(2, link.Held);

        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(2)]));
        Settle(loop, ref now);
        Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
        CollectionAssert.AreEquivalent(new[] { Drone(0), Drone(2) }, loop.Client.Store(drone).Entries.Select(entry => entry.Handle.WithView(default, "")).ToArray());
        Assert.HasCount(2, link.Held);
        Assert.IsFalse(link.Held.Values.Any(held => held.Slot.Id == GesStore.EntryId(Drone(1))));
        // The owner entry table forgets the evicted entry with the last connection that held it.
        Assert.AreEqual(2, loop.Server.OwnerShare!.Entries(network.FindStore("Drone")!, int.MaxValue).Count);

        // The owner sends a forgotten entry in full again.
        Assert.IsTrue(Read(binding, drone, Drone(1)).State.IsNothing);
        Settle(loop, ref now);
        Assert.AreEqual(GesNetworkState.Connected, loop.Client.State);
        StringAssert.Contains(Read(binding, drone, Drone(1)).State.ToString(), "drone 1");
    }

    [TestMethod]
    public void AnOwnerWithoutAResolverAnswersAnEmptyIndex()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var drone = Type(set, "Drone");
        var now = 0L;
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Fetch(drone, ""));
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(1)]));
        Settle(loop, ref now);
        var events = Drain(loop.Client);
        Assert.IsTrue(events.Count > 0 && events.TrueForAll(text => text == $"store {network.FindStore("Drone")!.Index}"), string.Join(", ", events));
        Assert.IsEmpty(loop.Client.Store(drone).Entries);
    }

    [TestMethod]
    public void AFailingOwnerResolverClosesWithStoreFailed()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var drone = Type(set, "Drone");
        loop.Server.Own(drone, new Failing());
        var now = 0L;
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([Drone(1)]));
        Settle(loop, ref now);
        // The owner keeps the resolver's error as its local cause; the peer receives only the type name.
        var serverCloses = Closes(loop.Server);
        CollectionAssert.Contains(serverCloses, "network.storeFailed local \"Drone\" runtime.handleResolveFailed: The resolver of @Drone failed. broken", string.Join(" / ", serverCloses));
        CollectionAssert.Contains(Closes(loop.Client), "network.storeFailed peer \"Drone\" ");
    }

    [TestMethod]
    public void AVersionForATypeWithoutVersionsFailsTheStoreWithItsCause()
    {
        var set = Set;
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        loop.Server.Own(Type(set, "Mind"), new Versioning());
        var now = 0L;
        Assert.AreEqual(GesNetworkSendStatus.Queued, loop.Client.Resolve([GesHandle.CreateKeyed("Mind", Target(4))]));
        Settle(loop, ref now);
        CollectionAssert.Contains(Closes(loop.Server), "network.storeFailed local \"Mind\" runtime.handleResolveFailed: The resolver of @Mind failed. @Mind has no version. (Parameter 'version')");
        CollectionAssert.Contains(Closes(loop.Client), "network.storeFailed peer \"Mind\" ");
    }

    // The closed events of a connection as code, side, detail and cause.
    private static List<string> Closes(GesNetworkConnection connection)
    {
        var closes = new List<string>();
        for (var next = connection.NextEvent(); next.Kind != GesNetworkEventKind.None; next = connection.NextEvent())
            if (next.Kind == GesNetworkEventKind.Closed) closes.Add($"{next.Code} {(next.ByPeer ? "peer" : "local")} \"{next.Detail}\" {next.Cause}");
        return closes;
    }

    [TestMethod]
    public void TheOwningSideNeedsAnAuthoritativeSource()
    {
        var set = Set;
        var loop = Connected(set.Network("Game").Bind());
        var drone = Type(set, "Drone");
        Assert.ThrowsExactly<ArgumentException>(() => loop.Server.Own(drone, new Cached()));
        loop.Server.Own(drone, new Failing());
    }

    private sealed class Cached : IGesHandleResolver
    {
        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public void Resolve(GesHandleResolveCall call) => call.SetMissing();
    }

    private sealed class Failing : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => throw new InvalidOperationException("broken");
    }

    // Answers a type without versions with a revision, which the call rejects.
    private sealed class Versioning : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetState(Brain(1), GesValue.GesInteger(1));
    }
}
