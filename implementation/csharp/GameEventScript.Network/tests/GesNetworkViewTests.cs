// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// What the wire cannot show of a handle type with several views (specs/Network.md#owns-blocks): the calls the one resolver
// answers for all of them, and how the receiver's API and its one resolver choose a view. The frames themselves belong to the
// conformance suite network/views.
[TestClass]
public sealed class GesNetworkViewTests
{
    private const string Source = """
        schema :Flow as { title: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }
        projection :FlowPublic of :Flow as { title }
        projection :FlowTitle of :FlowPublic as { title }
        projection :OldFlow of :Flow as { title, owner } where archived
        projection :NewFlow of :Flow as { title } where not archived
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Hidden of :Flow with id :Number integer between 0 and 999 versioned by revision
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Desk as {
          party viewer: :Number integer between 0 and 99
          server sends :Note reliable
          server owns @Flow {
            as @Flow visible where owner = party.viewer
            as :FlowPublic
            as :OldFlow
          }
          server owns @Hidden {
            as :FlowPublic
            as :OldFlow
          }
        }
        """;

    private static readonly GesNetworkOptions Plain = new() { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    [TestMethod]
    public void OneResolveAnswersEveryViewOfAGroup()
    {
        var desk = new Desk([1, 1, 2]);
        for (var flow = 0; flow < 3; flow++) desk.Flows.Set(flow, owner: 1, archived: flow == 0);
        foreach (var client in desk.Clients)
        {
            Assert.IsTrue(client.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Flow")));
            Assert.IsTrue(client.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Flow", "FlowPublic")));
            Assert.IsTrue(client.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Flow", "OldFlow")));
        }

        desk.Settle();
        CollectionAssert.AreEqual(new[] { "3", "3", "1" }, Counts(desk, desk.Clients[0]));
        CollectionAssert.AreEqual(new[] { "0", "3", "1" }, Counts(desk, desk.Clients[2]));
        foreach (var client in desk.Clients) Drain(client);

        // Flow 1 enters the filtered view: two groups, one call each for the full state, without a held version.
        desk.Flows.Calls.Clear();
        desk.Flows.Set(1, owner: 1, archived: true);
        desk.Push(1);
        CollectionAssert.AreEqual(new[] { "full", "full" }, desk.Flows.Calls);
        desk.Settle();
        CollectionAssert.AreEqual(new[] { "StoreUpdated 0", "StoreUpdated 2" }, Drain(desk.Clients[0]));
        CollectionAssert.AreEqual(new[] { "StoreUpdated 2" }, Drain(desk.Clients[2]));
        CollectionAssert.AreEqual(new[] { "3", "3", "2" }, Counts(desk, desk.Clients[1]));

        // A party change resolves each entry once for the three views.
        desk.Flows.Calls.Clear();
        desk.Servers[2].SetParty(GesValue.GesMap(("viewer", GesValue.GesInteger(1))));
        Assert.HasCount(3, desk.Flows.Calls);
        desk.Settle();
        CollectionAssert.AreEqual(new[] { "StoreUpdated 0" }, Drain(desk.Clients[2]));
        CollectionAssert.AreEqual(new[] { "3", "3", "2" }, Counts(desk, desk.Clients[2]));
    }

    [TestMethod]
    public void APushedViewWithoutChangesOfItsFieldsSendsNothing()
    {
        var desk = new Desk([1]);
        desk.Flows.Set(1, owner: 1, archived: false);
        desk.Clients[0].ChangeRoute.Subscribe(GesSubscriptionTarget.ForHandle(Flow(1), false, "FlowPublic"));
        desk.Settle();
        Drain(desk.Clients[0]);
        var table = desk.Servers[0].OwnerShare!.Entries(desk.Network.FindStore("Flow", "OldFlow")!, int.MaxValue);

        desk.Flows.Set(1, owner: 2, archived: false);
        desk.Push(1);
        desk.Settle();
        CollectionAssert.AreEqual(Array.Empty<string>(), Drain(desk.Clients[0]));
        Assert.IsTrue(desk.Clients[0].Store(desk.Type, "FlowPublic")["1"]!.Handle.Version.IsNothing);
        Assert.AreEqual(0, table.Count, "A view nobody subscribes to keeps no entry.");
    }

    [TestMethod]
    public void TheResolverReadsTheViewTheHandleReads()
    {
        var desk = new Desk([1]);
        desk.Flows.Set(1, owner: 1, archived: true);
        var client = desk.Clients[0];
        client.Resolve([Flow(1)], "FlowPublic");
        desk.Settle();
        var resolver = client.Resolver(desk.Type);
        Assert.AreSame(resolver, client.Resolver(desk.Type));

        // The narrower unfiltered projection reads the public view; the full state and the filtered view have caches of their own.
        Assert.AreEqual("state", Ask("FlowPublic"));
        Assert.AreEqual("state", Ask("FlowTitle"));
        Assert.AreEqual("missing", Ask(""));
        Assert.AreEqual("missing", Ask("OldFlow"));
        Assert.AreEqual("notVisible", Ask("NewFlow"));
        Assert.IsTrue(resolver.Contains(Flow(1).WithProjection("FlowTitle")));
        Assert.IsFalse(resolver.Contains(Flow(1)));
        Assert.IsFalse(resolver.Contains(Flow(1).WithProjection("NewFlow")));
        // The misses were requested in their own views.
        desk.Settle();
        Assert.AreEqual("state", Ask(""));
        Assert.AreEqual("state", Ask("OldFlow"));

        string Ask(string projection)
        {
            var call = new GesHandleResolveCall(Flow(1), desk.Type, projection.Length == 0 ? null : desk.Set.Schema(projection));
            resolver.Resolve(call);
            return call.Answer switch
            {
                GesHandleResolveCall.AnswerKind.State => "state",
                GesHandleResolveCall.AnswerKind.Missing => "missing",
                GesHandleResolveCall.AnswerKind.NotVisible => "notVisible",
                _ => call.Answer.ToString()
            };
        }
    }

    [TestMethod]
    public void AHeldMessageWaitsForTheViewsItsHandlesRead()
    {
        var desk = new Desk([1]);
        desk.Flows.Set(1, owner: 1, archived: true);
        var resolver = desk.Clients[0].Resolver(desk.Type);
        var waiter = new Waiter();
        var batch = new GesHandleResolveBatch();
        Assert.AreEqual("Pending Pending NotVisible", Ask());
        desk.Settle();
        Assert.AreEqual(2, waiter.Arrivals);
        Assert.AreEqual("State State NotVisible", Ask(repeated: true));

        string Ask(bool repeated = false)
        {
            foreach (var projection in new[] { "FlowTitle", "OldFlow", "NewFlow" })
            {
                var call = batch.Add(Flow(1), desk.Type, desk.Set.Schema(projection), 0);
                if (repeated) call.MarkRepeated();
            }

            resolver.ResolveCurrent(batch, waiter);
            var answers = string.Join(' ', Enumerable.Range(0, batch.Count).Select(index => batch[index].Answer));
            batch.End();
            return answers;
        }
    }

    [TestMethod]
    public void AViewTheNetworkDoesNotListIsRefusedWithoutAFrame()
    {
        var desk = new Desk([1]);
        var client = desk.Clients[0];
        var hidden = desk.Set.HandleTypes.Single(type => type.Name == "Hidden");
        var queued = client.QueuedSendBytes;
        var targets = new[]
        {
            GesSubscriptionTarget.ForStore("Flow", "NewFlow"),
            GesSubscriptionTarget.ForHandle(Flow(1), false, "FlowTitle"),
            GesSubscriptionTarget.ForStore("Hidden"),
            GesSubscriptionTarget.ForStore("Hidden", "Flow")
        };
        foreach (var target in targets)
        {
            Assert.IsFalse(client.ChangeRoute.Subscribe(target));
            var refused = client.NextEvent();
            Assert.AreEqual(GesNetworkEventKind.SubscriptionRefused, refused.Kind);
            Assert.AreEqual(target, refused.Subscription);
            Assert.AreEqual(GesSubscriptionRefusal.NotShared, refused.Refusal);
            Assert.AreEqual(-1, refused.Route);
            client.ChangeRoute.Unsubscribe(target);
        }

        Assert.AreEqual(queued, client.QueuedSendBytes);
        Assert.ThrowsExactly<ArgumentException>(() => client.Store(desk.Type, "NewFlow"));
        Assert.ThrowsExactly<ArgumentException>(() => client.Store(hidden));
        Assert.ThrowsExactly<ArgumentException>(() => client.Fetch(hidden, ""));
        Assert.ThrowsExactly<ArgumentException>(() => client.Resolve([Flow(1)], "NewFlow"));
        Assert.AreEqual("OldFlow", client.Store(hidden, "OldFlow").View!.Name);
        Assert.AreSame(client.Store(desk.Type), client.Store(desk.Type, "Flow"));
        // The state schema names the full state; an owner has no cache of either.
        Assert.ThrowsExactly<ArgumentException>(() => desk.Servers[0].Store(desk.Type, "Flow"));
        Assert.ThrowsExactly<ArgumentException>(() => client.Own(hidden, desk.Flows));
        Assert.IsNull(client.Resolver(hidden).Handles(null));
    }

    private static GesHandle Flow(int id) => GesHandle.Create("Flow", GesValue.GesInteger(id));

    private static string[] Counts(Desk desk, GesNetworkConnection client)
        => [.. new[] { "", "FlowPublic", "OldFlow" }.Select(view => client.Store(desk.Type, view).Entries.Count.ToString())];

    private static List<string> Drain(GesNetworkConnection connection)
    {
        var events = new List<string>();
        for (var next = connection.NextEvent(); next.Kind != GesNetworkEventKind.None; next = connection.NextEvent()) events.Add($"{next.Kind} {next.Route}");
        return events;
    }

    private sealed class Waiter : IGesHandleWaiter
    {
        public int Arrivals { get; private set; }

        public void Arrived() => Arrivals++;
    }

    // One server end's connections over their clients, one per viewer, with one resolver for every view of @Flow.
    private sealed class Desk
    {
        private readonly List<GesNetworkSimulator> _loops = [];
        private long _now;

        public Desk(int[] viewers)
        {
            Set = GesSchemaSet.Parse(Source);
            Network = Set.Network("Desk").Bind();
            Type = Set.HandleTypes.Single(type => type.Name == "Flow");
            var share = new GesNetworkOwnerShare();
            foreach (var viewer in viewers)
            {
                var client = GesNetworkConnection.CreateClient(Network, "t"u8, 0, Plain);
                var server = GesNetworkConnection.CreateServer(Network, 0, Plain);
                server.OwnerShare = share;
                var loop = new GesNetworkSimulator(client, server, 0, 1000, 0, 0);
                var time = 0L;
                while (server.State != GesNetworkState.AwaitAccept && time < 10_000_000) loop.Advance(time += 1_000);
                server.NextEvent();
                server.Accept();
                while (client.State != GesNetworkState.Connected && time < 10_000_000) loop.Advance(time += 1_000);
                server.SetParty(GesValue.GesMap(("viewer", GesValue.GesInteger(viewer))));
                server.Own(Type, Flows);
                _loops.Add(loop);
                Servers.Add(server);
                Clients.Add(client);
                _now = Math.Max(_now, time);
            }

            Settle();
            foreach (var client in Clients) Drain(client);
        }

        public GesSchemaSet Set { get; }

        public GesBoundNetwork Network { get; }

        public GesHandleType Type { get; }

        public Flows Flows { get; } = new();

        public List<GesNetworkConnection> Servers { get; } = [];

        public List<GesNetworkConnection> Clients { get; } = [];

        public void Push(int flow) => GesNetworkConnection.PushRound(Servers, "Flow", [], [Flow(flow)], []);

        public void Settle()
        {
            for (var step = 0; step < 100; step++)
            {
                _now += 10_000;
                foreach (var loop in _loops) loop.Advance(_now);
            }
        }
    }

    // The owner's flows by id with their revision; notes the projection and a held version of each call.
    private sealed class Flows : IGesHandleResolver
    {
        private readonly Dictionary<GesHandle, (GesValue State, long Revision)> _states = [];
        private long _revision;

        public List<string> Calls { get; } = [];

        public void Set(int flow, int owner, bool archived)
            => _states[Flow(flow)] = (GesValue.ParseLiteral($":Record(\"Flow\", [title: \"flow {flow}\", owner: {owner}, archived: {(archived ? "true" : "false")}])"), ++_revision);

        public void Resolve(GesHandleResolveCall call)
        {
            Calls.Add((call.Projection?.Name ?? "full") + (call.HeldVersion.IsNothing ? "" : " held"));
            if (_states.TryGetValue(call.Handle, out var entry)) call.SetState(entry.State, GesValue.GesInteger(entry.Revision));
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. _states.Keys];
    }
}
