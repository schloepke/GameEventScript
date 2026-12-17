// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// The shared push round of an owning side (specs/Network.md#push-work), whose resolver calls the wire cannot show: one call per
// changed entry and group of connections with the same resolve inputs, and one more without a held version for a connection
// that holds another version than its group's.
[TestClass]
public sealed class GesNetworkPushRoundTests
{
    private const string Source = """
        schema :Bot as { health: :Number integer between 0 and 100 }
        handle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Arena as {
          party viewer: :Number integer between 0 and 99
          server sends :Note reliable
          server owns @Bot
          client subscribes @Bot
        }
        """;

    private static readonly GesNetworkOptions Plain = new() { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    [TestMethod]
    public void ARoundResolvesEachChangedEntryOncePerGroup()
    {
        var (network, type) = Arena();
        var bots = new Bots();
        for (var bot = 0; bot < 3; bot++) bots.Set(bot, 50);
        // Two connections per viewer: two groups.
        var (loops, servers, now) = Connect(network, type, bots, [1, 1, 2, 2]);
        bots.Calls = 0;

        var changed = new List<GesHandle>();
        for (var bot = 0; bot < 3; bot++)
        {
            bots.Set(bot, 60 + bot);
            changed.Add(GesHandle.Create("Bot", GesValue.GesInteger(bot)));
        }

        GesNetworkConnection.PushRound(servers, "Bot", [], changed, []);
        Assert.AreEqual(6, bots.Calls);
        Settle(loops, ref now);
        foreach (var loop in loops)
        {
            CollectionAssert.AreEqual(new[] { "StoreUpdated" }, Drain(loop.Client));
            for (var bot = 0; bot < 3; bot++)
                Assert.AreEqual((60 + bot).ToString(), loop.Client.Store(type)[bot.ToString()]!.Value.AsMap()!.ValueAt(0).ToString());
        }
    }

    [TestMethod]
    public void AConnectionHoldingAnotherVersionTakesTheAnswerWithoutAHeldVersion()
    {
        var (network, type) = Arena();
        var bots = new Bots();
        for (var bot = 0; bot < 3; bot++) bots.Set(bot, 50);
        var (loops, servers, now) = Connect(network, type, bots, [1, 1]);
        // The second connection holds the same state under an older version: the group's unchanged answer does not cover it.
        var held = servers[1].StoreLinkAt(0).Held;
        foreach (var id in held.Keys.ToList()) held[id] = held[id] with { Answer = GesValue.GesInteger(0) };
        bots.Calls = 0;

        GesNetworkConnection.PushRound(servers, "Bot", [], [GesHandle.Create("Bot", GesValue.GesInteger(1))], []);
        Assert.AreEqual(2, bots.Calls);
        Settle(loops, ref now);
        // The state is the one both hold: nothing is pushed.
        foreach (var loop in loops) CollectionAssert.AreEqual(Array.Empty<string>(), Drain(loop.Client));
    }

    [TestMethod]
    public void AFailingResolverClosesEveryConnectionOfItsGroup()
    {
        var (network, type) = Arena();
        var bots = new Bots();
        for (var bot = 0; bot < 3; bot++) bots.Set(bot, 50);
        var (loops, servers, now) = Connect(network, type, bots, [1, 2, 1]);
        bots.FailingViewer = 1;
        bots.Calls = 0;
        bots.Set(1, 70);

        GesNetworkConnection.PushRound(servers, "Bot", [], [GesHandle.Create("Bot", GesValue.GesInteger(1))], []);
        // One call per group: the failing one closes both of its connections with network.storeFailed, the other pushes.
        Assert.AreEqual(2, bots.Calls);
        foreach (var position in new[] { 0, 2 })
        {
            Assert.AreEqual(GesNetworkState.Closed, servers[position].State);
            var closed = servers[position].NextEvent();
            while (closed.Kind is not (GesNetworkEventKind.Closed or GesNetworkEventKind.None)) closed = servers[position].NextEvent();
            Assert.AreEqual(GesNetworkEventKind.Closed, closed.Kind);
            Assert.AreEqual(GesNetworkCodes.StoreFailed, closed.Code);
        }

        Assert.AreEqual(GesNetworkState.Connected, servers[1].State);
        Settle(loops, ref now);
        CollectionAssert.AreEqual(new[] { "StoreUpdated" }, Drain(loops[1].Client));
        Assert.AreEqual("70", loops[1].Client.Store(type)["1"]!.Value.AsMap()!.ValueAt(0).ToString());
    }

    private static (GesBoundNetwork Network, GesHandleType Type) Arena()
    {
        var set = GesSchemaSet.Parse(Source);
        return (set.Network("Arena").Bind(), set.HandleTypes.Single(type => type.Name == "Bot"));
    }

    // Connects one client per viewer, sharing the owner work as the clients of a server end, and delivers the initial states.
    private static (GesNetworkSimulator[] Loops, List<GesNetworkConnection> Servers, long Now) Connect(GesBoundNetwork network, GesHandleType type, Bots bots, int[] viewers)
    {
        var share = new GesNetworkOwnerShare();
        var loops = new GesNetworkSimulator[viewers.Length];
        var servers = new List<GesNetworkConnection>();
        var now = 0L;
        for (var position = 0; position < viewers.Length; position++)
        {
            var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, Plain);
            var server = GesNetworkConnection.CreateServer(network, 0, Plain);
            server.OwnerShare = share;
            var loop = new GesNetworkSimulator(client, server, 0, 1000, 0, 0);
            var time = 0L;
            while (server.State != GesNetworkState.AwaitAccept && time < 10_000_000) loop.Advance(time += 1_000);
            server.NextEvent();
            server.Accept();
            while (client.State != GesNetworkState.Connected && time < 10_000_000) loop.Advance(time += 1_000);
            server.SetParty(GesValue.GesMap(("viewer", GesValue.GesInteger(viewers[position]))));
            server.Own(type, bots);
            loops[position] = loop;
            servers.Add(server);
            now = Math.Max(now, time);
        }

        Settle(loops, ref now);
        foreach (var loop in loops) Drain(loop.Client);
        return (loops, servers, now);
    }

    private static void Settle(GesNetworkSimulator[] loops, ref long now)
    {
        for (var step = 0; step < 100; step++)
        {
            now += 10_000;
            foreach (var loop in loops) loop.Advance(now);
        }
    }

    private static List<string> Drain(GesNetworkConnection connection)
    {
        var events = new List<string>();
        for (var next = connection.NextEvent(); next.Kind != GesNetworkEventKind.None; next = connection.NextEvent())
            if (next.Kind != GesNetworkEventKind.Connected) events.Add(next.Kind.ToString());
        return events;
    }

    // The owner's bots by id with their health and revision; answers unchanged to the current revision and counts its calls.
    private sealed class Bots : IGesHandleResolver
    {
        private readonly Dictionary<GesHandle, (GesValue State, long Revision)> _states = [];
        private long _revision;

        public int Calls { get; set; }

        // The viewer whose reads throw, as a resolver that fails for one group of connections.
        public long FailingViewer { get; set; } = -1;

        public void Set(int bot, int health)
            => _states[GesHandle.Create("Bot", GesValue.GesInteger(bot))] = (GesValue.ParseLiteral($":Record(\"Bot\", [health: {health}])"), ++_revision);

        public void Resolve(GesHandleResolveCall call)
        {
            Calls++;
            if (call.PartyValues["viewer"].AsInteger() == FailingViewer) throw new InvalidOperationException("The viewer's data is gone.");
            if (!_states.TryGetValue(call.Handle, out var entry)) call.SetMissing();
            else if (!call.HeldVersion.IsNothing && call.HeldVersion.AsInteger() == entry.Revision) call.SetUnchanged();
            else call.SetState(entry.State, GesValue.GesInteger(entry.Revision));
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. _states.Keys];
    }
}
