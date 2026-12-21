// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// Store subscriptions on a connection through the embedding API (specs/Network.md#store-subscriptions), which the Markdown
// transport cannot drive: the limit options, the owner's holds in its host, the route's store coverage before the
// handshake, a static or script subscription waiting for the owner's source, refusals ending in the receiving host and
// the owner's holds surviving a host reset.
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

    // A type with several views beside one with an only view.
    private const string Views = """
        schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
        projection :WorkflowPublic of :Workflow as { title }
        projection :Archived of :Workflow where isArchived
        handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by hash(#ges)
        handle @Note of :Workflow with id :Number integer between 0 and 99
        wire schema :World as { tick: :Number integer between 0 and 9 }
        network :Game as {
          server publishes :World latest
          server owns @Workflow {
            as :WorkflowPublic
            as @Workflow
            as :Archived sending state
          }
          server owns @Note { as :WorkflowPublic }
          client subscribes @Workflow
          client subscribes @Workflow(:WorkflowPublic)
          client subscribes @Note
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
    public void EveryEndOfAConnectionReleasesTheOwnersWatchesOnce()
    {
        var set = GesSchemaSet.Parse(Source);
        var drone = Type(set, "Drone");
        foreach (var (name, end) in new (string, Action<GesNetworkSimulator>)[]
                 {
                     ("the client closes", loop => loop.Client.Close("done")),
                     ("the server closes", loop => loop.Server.Close("done")),
                     ("the transport ends", loop => loop.Server.TransportClosed()),
                     ("the client falls silent", loop => loop.Server.Advance(loop.Server.Now + 60_000_000)),
                 })
        {
            var objects = new Objects { States = { [GesHandle.Create("Drone", GesValue.GesInteger(1))] = GesValue.GesRecord("Contact", ("label", GesValue.GesText("one"))) } };
            var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(drone, objects).Build();
            Assert.AreEqual(GesStartState.Ready, host.Start().State);
            var loop = Connected(set.Network("Game").Bind());
            loop.Server.Own(drone, objects, 0, host);
            var now = 0L;
            Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(Drones));
            Settle(loop, ref now);
            var link = loop.Server.StoreLinkAt(loop.Server.Network.FindStore("Drone")!.Index);
            Assert.IsTrue(host.IsWatched("Drone"), name);
            Assert.HasCount(1, link.Held, name);

            end(loop);
            now = Math.Max(now, loop.Server.Now);
            Settle(loop, ref now);
            Assert.AreEqual(GesNetworkState.Closed, loop.Server.State, name);
            Assert.IsFalse(host.IsWatched("Drone"), name);
            Assert.AreEqual(2, objects.WatchChanges, name);
            Assert.IsEmpty(link.Held, name);
            loop.Server.TransportClosed();
            Assert.AreEqual(2, objects.WatchChanges, name);
        }
    }

    [TestMethod]
    public void ADisposedEndReleasesTheOwnersWatches()
    {
        var set = GesSchemaSet.Parse(Source);
        var drone = Type(set, "Drone");
        var objects = new Objects();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(drone, objects).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var pair = GesNetworkPair.Synchronous(set.Network("Game").Bind(), "t"u8);
        pair.Server.Connection(0).Own(drone, objects, 0, host);
        Assert.IsTrue(pair.Client.Connection.ChangeRoute.Subscribe(Drones));
        pair.Advance(0);
        Assert.IsTrue(host.IsWatched("Drone"));
        pair.Server.Dispose();
        Assert.IsFalse(host.IsWatched("Drone"));
        Assert.AreEqual(2, objects.WatchChanges);

        // The client's side of the same: its end owns the targets.
        var target = Type(set, "Target");
        var targets = new Objects();
        var owner = GameEventScriptHost.CreateBuilder().WithHandleResolver(target, targets).Build();
        Assert.AreEqual(GesStartState.Ready, owner.Start().State);
        pair = GesNetworkPair.Synchronous(set.Network("Game").Bind(), "t"u8);
        pair.Client.Connection.Own(target, targets, 0, owner);
        Assert.IsTrue(pair.Server.Connection(0).ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Target")));
        pair.Advance(0);
        Assert.IsTrue(owner.IsWatched("Target"));
        pair.Client.Dispose();
        Assert.IsFalse(owner.IsWatched("Target"));
    }

    [TestMethod]
    public void TheRouteCoversAStaticallySubscribedStoreFromTheStart()
    {
        var set = GesSchemaSet.Parse(Source);
        var network = set.Network("Game").Bind();
        var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, Plain);
        Assert.IsTrue(client.ChangeRoute.SubscribesStore("Unit", ""));
        Assert.IsFalse(client.ChangeRoute.SubscribesStore("Drone", ""));

        var loop = Connected(network);
        Assert.IsTrue(loop.Client.ChangeRoute.SubscribesStore("Unit", ""));
        Assert.IsFalse(loop.Server.ChangeRoute.SubscribesStore("Unit", ""), "The owner subscribes to none of its own stores.");
        loop.Client.Close("done");
        Assert.IsFalse(loop.Client.ChangeRoute.SubscribesStore("Unit", ""));
    }

    [TestMethod]
    public void StoresAreFoundByTypeAndView()
    {
        var network = GesSchemaSet.Parse(Views).Network("Game").Bind();
        Assert.AreEqual("Workflow", network.FindStore("Workflow")!.View.Name);
        Assert.IsNull(network.FindStore("Workflow")!.Projection);
        Assert.AreSame(network.FindStore("Workflow"), network.FindStore("Workflow", "Workflow"));
        Assert.AreEqual("Archived", network.FindStore("Workflow", "Archived")!.Projection!.Name);
        Assert.AreEqual(network.FindStore("Workflow")!.Index + 1, network.FindStore("Workflow", "Archived")!.Index);
        Assert.AreEqual(network.FindStore("Workflow")!.Index + 2, network.FindStore("Workflow", "WorkflowPublic")!.Index);
        Assert.AreEqual("WorkflowPublic", network.FindStore("Note")!.Projection!.Name);
        Assert.IsNull(network.FindStore("Note", "Workflow"));
        Assert.IsNull(network.FindStore("Missing"));
        Assert.IsNull(network.FindStore("Missing", "Workflow"));
        Assert.ThrowsExactly<ArgumentNullException>(() => network.FindStore(null!, "Workflow"));
        Assert.ThrowsExactly<ArgumentNullException>(() => network.FindStore("Workflow", null!));

        var unnamed = GesSchemaSet.Parse(Views.Replace("    as @Workflow\n", "").Replace("  client subscribes @Workflow\n", "")).Network("Game").Bind();
        Assert.IsNull(unnamed.FindStore("Workflow"), "Several views without the full state need a name.");
        Assert.IsNotNull(unnamed.FindStore("Workflow", "WorkflowPublic"));
    }

    [TestMethod]
    public void ASourceServesEveryViewOfItsType()
    {
        var set = GesSchemaSet.Parse(Views);
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var objects = new Objects();
        objects.States[GesHandle.Create("Workflow", GesValue.GesInteger(1))] = GesValue.GesRecord("Workflow", ("title", GesValue.GesText("A")), ("isArchived", GesValue.GesBoolean(true)));
        loop.Server.Own(Type(set, "Workflow"), objects);
        var now = 0L;
        Settle(loop, ref now);

        // One call of Own serves the static subscriptions of both views, in view order.
        CollectionAssert.AreEqual(new[] { $"store {network.FindStore("Workflow")!.Index}", $"store {network.FindStore("Workflow", "WorkflowPublic")!.Index}" }, Drain(loop.Client));
        Assert.IsTrue(loop.Client.ChangeRoute.SubscribesStore("Workflow", ""));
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
        Assert.IsTrue(loop.Client.ChangeRoute.SubscribesStore("Unit", ""));
    }

    [TestMethod]
    public void AStaticRefusalReachesTheReceivingHostsObserver()
    {
        var set = GesSchemaSet.Parse(Source);
        var loop = Connected(set.Network("Game").Bind(), Options(o => { o.MaxSubscriptions = 0; }));
        var observer = new Refusals();
        var host = GameEventScriptHost.CreateBuilder().WithChangeRoute(Type(set, "Unit"), loop.Client.ChangeRoute).WithRuntimeObserver(observer).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        loop.Client.ReceivingHost = host;
        var objects = new Objects();
        objects.States[GesHandle.Create("Unit", GesValue.GesText("alpha"))] = GesValue.GesRecord("Contact", ("label", GesValue.GesText("A")));
        loop.Server.Own(Type(set, "Unit"), objects);
        var now = 0L;
        Settle(loop, ref now);

        CollectionAssert.AreEqual(new[] { "@Unit Limit" }, observer.Seen);
        CollectionAssert.AreEqual(new[] { "refused @Unit Limit" }, Drain(loop.Client));
        Assert.IsFalse(loop.Client.ChangeRoute.SubscribesStore("Unit", ""));
        Assert.IsFalse(host.RefuseSubscription(GesSubscriptionTarget.ForStore("Unit"), GesSubscriptionRefusal.Limit), "The host counted no static subscription.");
    }

    [TestMethod]
    public void ASubscriptionBeforeTheOwnersSourceWaitsForIt()
    {
        var set = GesSchemaSet.Parse(Source);
        var drone = Type(set, "Drone");
        var network = set.Network("Game").Bind();
        var loop = Connected(network);
        var now = 0L;
        Settle(loop, ref now);
        Drain(loop.Client);

        Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(Drones));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(Array.Empty<string>(), Drain(loop.Client), "The subscription waits instead of being refused.");

        var objects = new Objects();
        objects.States[GesHandle.Create("Drone", GesValue.GesInteger(7))] = GesValue.GesRecord("Contact", ("label", GesValue.GesText("D")));
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(drone, objects).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        loop.Server.Own(drone, objects, 0, host);
        Assert.IsTrue(host.IsWatched("Drone"), "Own serves the waiting subscription.");
        Settle(loop, ref now);

        CollectionAssert.AreEqual(new[] { $"store {network.FindStore("Drone")!.Index}" }, Drain(loop.Client));
    }

    [TestMethod]
    public void AnUnsubscribeEndsAWaitingSubscription()
    {
        var set = GesSchemaSet.Parse(Source);
        var drone = Type(set, "Drone");
        var loop = Connected(set.Network("Game").Bind(), Options(o => { o.MaxSubscriptions = 1; }));
        var now = 0L;
        Settle(loop, ref now);
        Drain(loop.Client);

        Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(Drones));
        Assert.IsTrue(loop.Client.ChangeRoute.Subscribe(GesSubscriptionTarget.ForHandle(GesHandle.Create("Drone", GesValue.GesInteger(7)), false)));
        Settle(loop, ref now);
        CollectionAssert.AreEqual(new[] { "refused @Drone:7 Limit" }, Drain(loop.Client), "Waiting subscriptions count toward the limit.");

        loop.Client.ChangeRoute.Unsubscribe(Drones);
        Settle(loop, ref now);
        var objects = new Objects();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(drone, objects).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        loop.Server.Own(drone, objects, 0, host);
        Settle(loop, ref now);
        Assert.IsFalse(host.IsWatched("Drone"));
        CollectionAssert.AreEqual(Array.Empty<string>(), Drain(loop.Client));
    }

    [TestMethod]
    public void AResetKeepsTheConnectionsOwnedSubscriptions()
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

        host.Reset();
        Assert.IsTrue(host.IsWatched("Drone"), "A reset keeps the holds of the connection.");

        loop.Client.ChangeRoute.Unsubscribe(Drones);
        Settle(loop, ref now);
        Assert.IsFalse(host.IsWatched("Drone"));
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

    // Records the refusals the host's observer hears.
    private sealed class Refusals : IGesRuntimeObserver
    {
        public List<string> Seen { get; } = [];

        public void SubscriptionRefused(GesSubscriptionTarget target, GesSubscriptionRefusal reason) => Seen.Add($"{target} {reason}");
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
