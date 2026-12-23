// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;

namespace GameEventScript.Tests.Native.Network;

// The states and deltas a server end encodes once for all its clients (GesNetworkStateShare): every client receives exactly
// the bytes a connection of its own encodes, which an end with sharing off and the checked-in digests of the encoder before
// sharing both show; the bounds of the kept states; the counts that return every state to the pool; no allocations. Mirrors
// the Swift tests (NetworkTopicSharingTests).
[TestClass]
public sealed class GesNetworkTopicSharingTests
{
    private const int World = TopicSimulation.World;
    private const int Sensors = TopicSimulation.Sensors;
    private const int Match = TopicSimulation.Match;

    private sealed record Scenario(
        GesNetworkTransport Transport = GesNetworkTransport.Stream,
        bool Encrypted = false,
        int Loss = 0,
        int Bytes = 3000,
        int Percent = 10,
        bool Ticks = false,
        long? Baseline = null,
        long Budget = 0,
        int Packet = 0,
        bool Direct = false,
        bool Clients = false);

    private static readonly Dictionary<string, Scenario> Scenarios = new()
    {
        ["stream"] = new(),
        ["stream end publish"] = new(Direct: true),
        ["stream ticks"] = new(Ticks: true),
        ["stream ticks end publish"] = new(Ticks: true, Direct: true),
        ["stream encrypted"] = new(Encrypted: true),
        ["message half changed"] = new(GesNetworkTransport.Message, Percent: 50),
        ["small ring"] = new(Baseline: 7000),
        ["no ring"] = new(Baseline: 0),
        ["budget"] = new(Budget: 40_000),
        ["small packets"] = new(Bytes: 9000, Percent: 40, Packet: 1200),
        ["datagram"] = new(GesNetworkTransport.Datagram),
        ["datagram loss"] = new(GesNetworkTransport.Datagram, Loss: 30),
        ["datagram loss ticks"] = new(GesNetworkTransport.Datagram, Loss: 30, Ticks: true),
        ["datagram loss encrypted"] = new(GesNetworkTransport.Datagram, true, 10),
        ["datagram loss large"] = new(GesNetworkTransport.Datagram, Loss: 10, Bytes: 12000, Percent: 50),
        ["clients publish"] = new(Packet: 1200, Clients: true),
        ["clients publish datagram"] = new(GesNetworkTransport.Datagram, Loss: 20, Packet: 1200, Clients: true),
    };

    // The digests come from the encoder of commit 9c4563295, which encoded every state per connection.
    [TestMethod]
    [DataRow("stream", "fef1b8223d64f12d")]
    [DataRow("stream end publish", "165e8f8a63c8e275")]
    [DataRow("stream ticks", "f9bc208a361c0f38")]
    [DataRow("stream ticks end publish", "868e8315912ebeca")]
    [DataRow("stream encrypted", "d9a8a82aec51101d")]
    [DataRow("message half changed", "e09422c12a5058b")]
    [DataRow("small ring", "1d00b4a934c1c915")]
    [DataRow("no ring", "26969d07cd9fd4e")]
    [DataRow("budget", "c8594e03ff432daa")]
    [DataRow("small packets", "487e8db37b409d5e")]
    [DataRow("datagram", "4a408e7edb5ee38a")]
    [DataRow("datagram loss", "b9f121069dc2f914")]
    [DataRow("datagram loss ticks", "846cf5991d6ab71f")]
    [DataRow("datagram loss encrypted", "ecb72bc16d1b3141")]
    [DataRow("datagram loss large", "dc04077b739e8526")]
    [DataRow("clients publish", "8a6f0ad7af8f0b9c")]
    [DataRow("clients publish datagram", "99cd97f57a45aff6")]
    public void EveryClientReceivesTheBytesOfAConnectionOfItsOwn(string name, string digest)
    {
        Assert.AreEqual(digest, Run(Scenarios[name], true), "shared");
        Assert.AreEqual(digest, Run(Scenarios[name], false), "not shared");
    }

    // Late joiners, a stalled client, drops with a resumption, a declined one and none, and clients that unsubscribe and
    // subscribe again, over a latest topic for all, a latest topic with three groups and a reliable one.
    private static string Run(Scenario scenario, bool shares)
    {
        using var simulation = new TopicSimulation(scenario.Transport, scenario.Encrypted, scenario.Baseline, scenario.Budget, scenario.Packet, shares);
        var records = new TopicRecords(scenario.Bytes, scenario.Percent, 48, 3);
        var other = new TopicRecords(scenario.Bytes / 2, scenario.Percent, 48, 4);
        var clients = simulation.Clients;
        var ids = simulation.Ids;
        void Add() => simulation.Add(5000 + clients.Count * 7000, clients.Count % 3 * 9000, scenario.Loss, clients.Count % 4 != 3);
        for (var index = 0; index < 10; index++) Add();
        for (var state = 1; state <= 160; state++)
        {
            if (state is 40 or 90) Add();
            if (state == 50) clients[1].Stalled = true;
            if (state == 70) clients[1].Stalled = false;
            if (state is 60 or 130) clients[2].Drop();
            if (state == 60) clients[3].Drop();
            if (state == 130) clients[5].Drop();
            if (state == 100)
            {
                simulation.End.Unsubscribe(4, World);
                simulation.End.Unsubscribe(6, Match);
            }

            if (state == 120)
            {
                simulation.End.Subscribe(4, World);
                simulation.End.Subscribe(6, Match);
            }

            if (scenario.Ticks) simulation.End.BeginTick();
            PublishAll(World, records[state]);
            if (state % 6 == 0)
                foreach (var id in ids) simulation.Publish(Sensors, other.Own(state, id % 3), id);
            else if (scenario is { Ticks: true, Direct: true } && state > 12 && state % 2 == 0) simulation.End.Include(World);
            if (state % 20 == 0) PublishAll(Match, other[state]);
            if (scenario.Ticks) simulation.End.EndTick();
            if (scenario.Clients)
                foreach (var client in clients)
                {
                    simulation.PublishFrom(client, TopicSimulation.Aim, records[state]);
                    simulation.PublishFrom(client, TopicSimulation.Track, other[state]);
                    if (state % 7 == 0) simulation.PublishFrom(client, TopicSimulation.Log, other[state]);
                }

            simulation.Run();
        }

        Assert.AreEqual(0, simulation.Foreign);
        Assert.IsGreaterThan(1, simulation.Resumed);
        Assert.IsTrue(clients.TrueForAll(client => client.Events.States > 30));
        Assert.AreEqual(scenario.Clients, simulation.ServerStates > 1000);
        return simulation.Digest();

        void PublishAll(int route, byte[] record)
        {
            if (scenario.Direct) simulation.Publish(route, record);
            else
                foreach (var id in ids) simulation.Publish(route, record, id);
        }
    }

    [TestMethod]
    [DataRow("twice", "f421b7241ff7ecb3")]
    [DataRow("many groups", "eda85a94dcc79df2")]
    [DataRow("many groups again", "4b2538f67b70ecda")]
    [DataRow("small groups", "c334efabb479ea1c")]
    [DataRow("hidden differences", "8237be63b03a9008")]
    [DataRow("large records", "3093995ae44b21b7")]
    [DataRow("again latest", "f946b15dd0a819a")]
    [DataRow("again reliable", "7107e868d44eed3b")]
    [DataRow("again datagram", "87a219dc975a490")]
    public void SpecialStatesKeepTheBytes(string name, string digest)
    {
        Assert.AreEqual(digest, RunSpecial(name, true), "shared");
        Assert.AreEqual(digest, RunSpecial(name, false), "not shared");
    }

    private static string RunSpecial(string name, bool shares)
    {
        using var simulation = new TopicSimulation(name == "again datagram" ? GesNetworkTransport.Datagram : GesNetworkTransport.Stream, shares: shares);
        var count = name switch { "many groups" or "many groups again" => 140, "small groups" => 80, "hidden differences" => 20, "large records" => 30, _ => 8 };
        // Different delays let the clients confirm different states.
        for (var index = 0; index < count; index++) simulation.Add(index % 5 * 14_000);
        while (simulation.Ids.Count < count) simulation.Run();
        var records = new TopicRecords(name switch { "small groups" => 27, "large records" => 45_000, "many groups" or "many groups again" => 100, _ => 1000 }, 20, 12, 5);
        // The numbers of the states in turn: each comes back while clients confirmed it or an older one.
        int[] again = [0, 1, 0, 1, 1, 0, 2, 0, 0, 3, 2, 1, 0, 4, 4, 0, 5, 1, 6, 0, 1, 0, 7, 6, 7, 6, 5, 6, 0, 0, 0, 1];
        var states = name switch { "large records" => 4, "many groups" or "many groups again" or "small groups" => 12, _ => 32 };
        for (var state = 1; state <= states; state++)
        {
            foreach (var id in simulation.Ids)
            {
                switch (name)
                {
                    case "twice":
                        simulation.Publish(World, records[state], id);
                        simulation.Publish(World, records[state], id);
                        simulation.Publish(Match, records[state], id);
                        simulation.Publish(Match, records[state], id);
                        break;
                    case "many groups" or "large records":
                        simulation.Publish(World, records.Own(state, id), id);
                        break;
                    case "many groups again":
                        // More different states than the end keeps, and some that come back a round later.
                        simulation.Publish(World, records.Own(state / 2, id), id);
                        break;
                    case "small groups":
                        simulation.Publish(World, records.Own(state, id % 40), id);
                        simulation.Publish(Match, records.Own(state, id % 40), id);
                        break;
                    case "hidden differences":
                        simulation.Publish(World, records.Own(state, id % 10, true), id);
                        break;
                    default:
                        simulation.Publish(name == "again reliable" ? Match : World, records[again[state - 1]], id);
                        break;
                }
            }

            simulation.Run();
        }

        simulation.Run(200);
        Assert.AreEqual(0, simulation.Foreign);
        Assert.IsTrue(simulation.Clients.TrueForAll(client => client.Events.States >= Math.Min(states, 10)));
        return simulation.Digest();
    }

    // One encoding per state and base, whoever publishes: 64 clients confirm the same states, or four different ones.
    [TestMethod]
    [DataRow(true, 1, 1)]
    [DataRow(false, 1, 1)]
    [DataRow(false, 4, 1)]
    [DataRow(false, 1, 40)]
    public void AStateIsEncodedOncePerBase(bool direct, int bases, int groups)
    {
        using var session = new TopicSession(64, bases);
        var records = new TopicRecords(200, 20, 48, 1);
        for (var round = 0; round < 20; round++)
        {
            var state = session.Next();
            var before = session.End.States.EncodedDeltas;
            if (direct) session.End.Publish(World, records[state]);
            else
                for (var client = 0; client < 64; client++) session.End.Connection(client).Publish(World, records.Own(state, client % groups));
            session.Poll();
            session.Deliver();
            if (round >= 8) Assert.AreEqual((long)bases * groups, session.End.States.EncodedDeltas - before);
        }
    }

    // Two topics of 9000 bytes over packets of 1200 bytes: the second one's first fragment waits for a packet with room, and
    // its state is encoded only then, on a connection without a server end too.
    [TestMethod]
    [DataRow(GesNetworkTransport.Stream)]
    [DataRow(GesNetworkTransport.Datagram)]
    public void AFullPacketEncodesNothing(GesNetworkTransport transport)
    {
        using var simulation = new TopicSimulation(transport, packet: 1200, shares: false);
        simulation.Add();
        while (simulation.Ids.Count == 0) simulation.Run();
        var records = new TopicRecords(9000, 50, 16, 1);
        for (var state = 1; state <= 20; state++)
        {
            var before = simulation.End.States.EncodedDeltas;
            simulation.Publish(World, records[state]);
            simulation.Publish(Sensors, records[state]);
            simulation.Run();
            if (state > 2) Assert.AreEqual(2, simulation.End.States.EncodedDeltas - before);
        }
    }

    [TestMethod]
    public void TheKeptStatesStayWithinTheirBounds()
    {
        var share = new GesNetworkStateShare(true);
        byte[] Record(int number, int length)
        {
            var record = new byte[length];
            BitConverter.TryWriteBytes(record.AsSpan(length - 8), (long)number);
            return record;
        }

        GesNetworkTopicState Take(int route, byte[] record)
        {
            var state = share.Take(route, record);
            share.Release(state);
            return state;
        }

        // 128 states per route; one found again counts as the newest, so that it outlives those published after it.
        var first = Take(0, Record(0, 100));
        for (var number = 1; number < 128; number++) Take(0, Record(number, 100));
        Assert.AreSame(first, Take(0, Record(0, 100)));
        Assert.AreEqual(1L, first.Serial);
        Assert.AreEqual(128, share.Kept(0)!.Count);
        Take(0, Record(128, 100));
        Assert.AreEqual(128, share.HeldStates);
        Assert.AreSame(first, Take(0, Record(0, 100)));
        Assert.AreEqual(130L, Take(0, Record(1, 100)).Serial);

        // Another route keeps states of its own.
        Assert.AreEqual(131L, Take(1, Record(0, 100)).Serial);

        // One MiB per route; the newest stays whatever its size.
        for (var number = 0; number < 5; number++) Take(1, Record(number, 300_000));
        Assert.AreEqual(3, share.Kept(1)!.Count);
        Assert.AreEqual(900_000L, share.Kept(1)!.Bytes);
        var large = Take(1, Record(0, 3_000_000));
        Assert.AreEqual(1, share.Kept(1)!.Count);
        Assert.AreSame(large, Take(1, Record(0, 3_000_000)));
        share.Clear();
        Assert.AreEqual(0, share.HeldStates);
    }

    // The kept states follow the number of clients: eight or 128 KiB per client, one per client whatever its size up to the
    // bound of the route, and only the newest for a single client.
    [TestMethod]
    public void TheKeptStatesFollowTheClients()
    {
        var share = new GesNetworkStateShare(true);
        void Fill(int count)
        {
            for (var number = 0; number < count; number++) share.Release(share.Take(0, BitConverter.GetBytes((long)number)));
        }

        foreach (var (clients, kept) in new[] { (1, 1), (2, 16), (15, 120), (16, 128), (1000, 128) })
        {
            share.Fit(clients, false);
            Fill(200);
            Assert.AreEqual(kept, share.Kept(0)!.Count);
        }

        foreach (var (clients, kept) in new[] { (3, 24), (1, 1), (0, 0) })
        {
            share.Fit(clients, true);
            Assert.AreEqual(kept, share.Kept(0)!.Count);
            Assert.AreEqual(kept, share.HeldStates);
        }

        foreach (var (length, kept) in new[] { (50_000, 7), (200_000, 3), (500_000, 2) })
        {
            share.Fit(3, false);
            for (var number = 0; number < 30; number++)
            {
                var record = new byte[length];
                BitConverter.TryWriteBytes(record, number);
                share.Release(share.Take(0, record));
            }

            Assert.AreEqual(kept, share.Kept(0)!.Count);
            share.Fit(1, true);
            Assert.AreEqual(1, share.HeldStates);
        }

        using var session = new TopicSession(1, 1);
        var records = new TopicRecords(200, 20, 48, 1);
        for (var round = 0; round < 20; round++)
        {
            session.End.Publish(World, records[session.Next()]);
            session.Poll();
            session.Deliver();
        }

        Assert.AreEqual(1, session.End.States.Kept(World)!.Count);
    }

    [TestMethod]
    public void LookingForAStateComparesAtMostFourWholeRecords()
    {
        var share = new GesNetworkStateShare(true);
        // The records differ only where no sampled word lies, so that all of them look equal.
        byte[] Record(int number, int length)
        {
            var record = new byte[length];
            record[20] = (byte)number;
            return record;
        }

        long Serial(byte[] record)
        {
            var state = share.Take(0, record);
            share.Release(state);
            return state.Serial;
        }

        for (var number = 0; number < 5; number++) Assert.AreEqual(number + 1L, Serial(Record(number, 1000)));
        Assert.AreEqual(2L, Serial(Record(1, 1000)));
        Assert.AreEqual(6L, Serial(Record(0, 1000)));

        // A record below 64 bytes is covered by its key and found among any number of its length.
        for (var number = 0; number < 100; number++) Assert.AreEqual(number + 7L, Serial(Record(number, 63)));
        for (var number = 0; number < 100; number++) Assert.AreEqual(number + 7L, Serial(Record(number, 63)));
        for (var length = 0; length < 64; length++)
        {
            var record = new byte[length];
            var serial = Serial(record);
            Assert.AreEqual(serial, Serial(record));
            for (var at = 0; at < length; at++)
            {
                record[at] = 1;
                Assert.AreNotEqual(serial, Serial(record));
                record[at] = 0;
            }
        }
    }

    // A state keeps the deltas to its 32 newest bases, and a delta counts towards the kept bytes until its state leaves.
    [TestMethod]
    public void AStateKeepsItsNewestDeltas()
    {
        var schema = GesSchemaSet.Parse(TopicSimulation.Source).Schema("World").Bind();
        var records = new TopicRecords(500, 20, 48, 1);
        var share = new GesNetworkStateShare(true);
        var bases = Enumerable.Range(1, 40).Select(number => share.Take(0, records[number])).ToArray();
        var state = share.Take(0, records[0]);
        void Encode(int number, bool encodes)
        {
            var before = share.EncodedDeltas;
            var message = share.Encode(schema, state, bases[number], 1, 0);
            Assert.AreEqual(1, message.Mode);
            Assert.AreEqual(encodes ? 1 : 0, share.EncodedDeltas - before);
            share.Release(ref message);
        }

        for (var number = 0; number < 40; number++) Encode(number, true);
        for (var number = 39; number >= 8; number--) Encode(number, false);
        Encode(0, true);
        Encode(8, true);
        Assert.AreEqual(32, share.HeldDeltas);
        Assert.IsGreaterThan(41L * records[0].Length, share.Kept(0)!.Bytes);
        share.Clear();
        Assert.AreEqual(0, share.HeldDeltas);
        Assert.AreEqual(41, share.HeldStates);
        Assert.AreEqual(0L, share.Kept(0)!.Bytes);
        CollectionAssert.AreEqual(records[40], bases[39].Record.ToArray());
        foreach (var held in bases) share.Release(held);
        share.Release(state);
        Assert.AreEqual(0, share.HeldStates);
    }

    [TestMethod]
    [DataRow(GesNetworkTransport.Stream, false)]
    [DataRow(GesNetworkTransport.Datagram, false)]
    [DataRow(GesNetworkTransport.Stream, true)]
    public void EveryStateReturnsAfterTheLastClientLeft(GesNetworkTransport transport, bool drops)
    {
        using var simulation = new TopicSimulation(transport, packet: 1200);
        for (var index = 0; index < 8; index++) simulation.Add(index * 9000, resume: index % 2 == 0);
        while (simulation.Ids.Count < 8) simulation.Run();
        var records = new TopicRecords(5000, 20, 16, 1);
        for (var state = 1; state <= 40; state++)
        {
            simulation.End.BeginTick();
            foreach (var id in simulation.Ids) simulation.Publish(World, records.Own(state, id % 3), id);
            simulation.Publish(Sensors, records[state]);
            simulation.End.EndTick();
            simulation.Publish(World, records[state + 1]);
            simulation.Publish(Match, records[state]);
            if (state == 20) simulation.End.Unsubscribe(simulation.Ids[2], World);
            if (state == 30 && drops)
                foreach (var client in simulation.Clients) client.Drop();
            simulation.Run(state % 5);
        }

        Assert.IsGreaterThan(0, simulation.End.States.HeldStates);
        Assert.IsGreaterThan(0, simulation.End.States.HeldDeltas);
        // The states of the clients that left go back; the others keep theirs.
        foreach (var id in simulation.Ids.Skip(1).ToArray()) simulation.End.Close(id, "");
        simulation.Run(2);
        Assert.IsGreaterThan(0, simulation.End.States.HeldStates);
        simulation.End.Close("");
        simulation.Run(2);
        Assert.AreEqual(0, simulation.End.ClientCount);
        Assert.AreEqual(0, simulation.End.States.HeldStates);
        Assert.AreEqual(0, simulation.End.States.HeldDeltas);
    }

    [TestMethod]
    [TestCategory("Allocation")]
    [DoNotParallelize]
    [DataRow(1, 1)]
    [DataRow(4, 1)]
    [DataRow(1, 64)]
    public void AWarmedEndWith64ClientsAllocatesNothing(int bases, int groups)
    {
        using var session = new TopicSession(64, bases);
        var records = new TopicRecords(2000, 10, 16, 1);
        var own = Enumerable.Range(0, 30).Select(state => Enumerable.Range(0, groups).Select(group => records.Own(state, group)).ToArray()).ToArray();
        long allocated = 0;
        for (var round = 0; round < 300; round++)
        {
            var state = session.Next();
            void Publish()
            {
                for (var client = 0; client < 64; client++) session.End.Connection(client).Publish(World, own[state % 30][client % groups]);
                session.End.Publish(Match, own[state % 30][0]);
                session.Poll();
            }

            // The measurement collects before each round, so only some rounds are measured.
            if (round >= 150 && round % 10 == 0) allocated += AllocationMeasurement.MeasureBytes(Publish);
            else Publish();
            session.Deliver();
        }

        Assert.AreEqual(0L, allocated);
        Assert.IsGreaterThan(0L, session.Sent);
    }
}
