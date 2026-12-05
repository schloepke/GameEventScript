// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// Store subscriptions on a connection through the embedding API (specs/Network.md#subscriptions), which the Markdown
// transport cannot drive: the limit options, the owner's holds in its host, the route's store coverage before the
// handshake and a static subscription waiting for the owner's source.
[TestClass]
public sealed class GesNetworkSubscriptionTests
{
    private const string Source = """
        schema :Contact as { label: :Text max 16 }
        handle @Unit of :Contact with id :Text max 32 versioned by hash(#ges)
        handle @Drone of :Contact with id :Number integer between 0 and 99
        handle @Target of :Contact with id :Number integer between 0 and 65535
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Game as {
          server sends :Note reliable
          server owns @Unit sending state
          server owns @Drone
          client owns @Target
          client subscribes @Unit
        }
        """;

    private static readonly GesNetworkOptions Plain = new() { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    private static readonly GesSubscriptionTarget Drones = GesSubscriptionTarget.ForStore("Drone");

    [TestMethod]
    public void TheLimitsHaveDefaultsAndRanges()
    {
        var options = new GesNetworkOptions();
        Assert.AreEqual(256, options.MaxSubscriptions);
        Assert.AreEqual(67108864, options.MaxSubscribedBytes);

        var network = GesSchemaSet.Parse(Source).Network("Game").Bind();
        foreach (var invalid in new[] { -1, 1_048_577 })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesNetworkConnection.CreateServer(network, 0, Options(o => { o.MaxSubscriptions = invalid; })));
        foreach (var invalid in new[] { -1L, (1L << 30) + 1 })
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesNetworkConnection.CreateServer(network, 0, Options(o => { o.MaxSubscribedBytes = invalid; })));
        GesNetworkConnection.CreateServer(network, 0, Options(o => { o.MaxSubscriptions = 0; o.MaxSubscribedBytes = 0; }));
    }

    [TestMethod]
    public void AnOwnerLimitOfTheEmbeddingRefusesTheSubscription()
    {
        var set = GesSchemaSet.Parse(Source);
        var loop = Connected(set.Network("Game").Bind(), Options(o => { o.MaxSubscriptions = 0; }));
        loop.Server.Own(Type(set, "Drone"), new Objects());
        var now = 0L;
        Settle(loop, ref now);
        Drain(loop.Client);

        Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(Drones));
        Settle(loop, ref now);

        CollectionAssert.AreEqual(new[] { "refused @Drone Limit" }, Drain(loop.Client));
    }

    [TestMethod]
    public void TheOwnersSubscribersAreWatchesOfItsHostUntilTheConnectionCloses()
    {
        var set = GesSchemaSet.Parse(Source);
        var drone = Type(set, "Drone");
        var objects = new Objects();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(drone, objects).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var loop = Connected(set.Network("Game").Bind());
        loop.Server.Own(drone, objects, 0, host);
        var now = 0L;

        Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(Drones));
        Settle(loop, ref now);
        Assert.IsTrue(host.IsWatched("Drone"));
        Assert.IsNull(host.WatchedHandles("Drone"));
        Assert.AreEqual(1, objects.WatchChanges);

        loop.Client.ChangeRoute.Unsubscribe(Drones);
        Settle(loop, ref now);
        Assert.IsFalse(host.IsWatched("Drone"));
        Assert.AreEqual(2, objects.WatchChanges);

        Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(Drones));
        Settle(loop, ref now);
        Assert.IsTrue(host.IsWatched("Drone"));
        loop.Server.Close("done");
        Assert.IsFalse(host.IsWatched("Drone"));
        Assert.AreEqual(4, objects.WatchChanges);
    }

    [TestMethod]
    public void TheRouteCoversAStaticallySubscribedStoreFromTheStart()
    {
        var set = GesSchemaSet.Parse(Source);
        var network = set.Network("Game").Bind();
        var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, Plain);
        Assert.IsTrue(client.ChangeRoute.SubscribesStore("Unit"));
        Assert.IsFalse(client.ChangeRoute.SubscribesStore("Drone"));

        var loop = Connected(network);
        Assert.IsTrue(loop.Client.ChangeRoute.SubscribesStore("Unit"));
        Assert.IsFalse(loop.Server.ChangeRoute.SubscribesStore("Unit"), "The owner subscribes to none of its own stores.");
        loop.Client.Close("done");
        Assert.IsFalse(loop.Client.ChangeRoute.SubscribesStore("Unit"));
    }

    [TestMethod]
    public void AStaticSubscriptionWaitsForTheOwnersSource()
    {
        var set = GesSchemaSet.Parse(Source);
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var now = 0L;
        Settle(loop, ref now);
        CollectionAssert.AreEqual(Array.Empty<string>(), Drain(loop.Client));

        var objects = new Objects();
        objects.States[GesHandle.Create("Unit", GesValue.GesText("alpha"))] = GesValue.GesRecord("Contact", ("label", GesValue.GesText("A")));
        loop.Server.Own(Type(set, "Unit"), objects);
        Settle(loop, ref now);

        CollectionAssert.AreEqual(new[] { $"store {network.FindStore("Unit")!.Index}" }, Drain(loop.Client));
        Assert.IsTrue(loop.Client.ChangeRoute.SubscribesStore("Unit"));
    }

    private static GesNetworkOptions Options(Action<GesNetworkOptions> change)
    {
        var options = new GesNetworkOptions { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };
        change(options);
        return options;
    }

    private static GesHandleType Type(GesSchemaSet set, string name) => set.HandleTypes.Single(type => type.Name == name);

    private static GesNetworkSimulator Connected(GesBoundNetwork network, GesNetworkOptions? options = null)
    {
        var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, options ?? Plain);
        var server = GesNetworkConnection.CreateServer(network, 0, options ?? Plain);
        var loop = new GesNetworkSimulator(client, server, 0, 1000, 0, 0);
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
                GesNetworkEventKind.SubscriptionRefused => $"refused {next.Subscription} {next.Refusal}",
                _ => next.Kind.ToString(),
            });
        }

        return events;
    }

    // An owner's objects by identity; counts how often its host told it that the watches changed.
    private sealed class Objects : IGesHandleResolver
    {
        public Dictionary<GesHandle, GesValue> States { get; } = [];

        public int WatchChanges { get; private set; }

        public void Resolve(GesHandleResolveCall call)
        {
            if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];

        public void WatchesChanged(GameEventScriptHost host) => WatchChanges++;
    }
}
