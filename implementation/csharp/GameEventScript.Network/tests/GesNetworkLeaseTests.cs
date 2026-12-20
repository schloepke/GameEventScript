// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// Leases at the ends of a connection (specs/Network.md#leases) where the corpus cannot reach: callbacks that call back into the
// connection, sessions that end once, changes that come while a connection resolves entries, usage errors and allocations.
[TestClass]
public sealed class GesNetworkLeaseTests
{
    private const string Source = """
        schema :Workflow as { name: :Text max 16 }
        schema :WorkflowLease as { user: :Number integer between 0 and 99 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 99
        handle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s
        wire schema :Tick as { v: :Number integer between 0 and 255 }

        network :Desk as {
          party user: :Number integer between 0 and 99
          server sends :Tick reliable
          server owns @Workflow accepting changes from client
          server owns @WorkflowLease accepting changes from client
        }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse(Source);

    private static readonly GesBoundNetwork Network = Set.Network("Desk").Bind();

    private static readonly GesHandleType Workflow = Set.HandleType("Workflow");

    private static readonly GesHandleType WorkflowLease = Set.HandleType("WorkflowLease");

    [TestMethod]
    public void APollWithLeasesAndNothingDueAllocatesNothing()
    {
        var desk = new Desk();
        desk.Take(1, 1);
        Assert.AreEqual(GesTransactionReason.None, desk.Client.Answer);
        Assert.AreEqual(desk.Pair.Now + 10_000_000, desk.End.NextDeadline);
        var server = desk.Server;
        for (var round = 0; round < 100; round++) desk.End.Poll(ref server);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++)
        {
            desk.End.Poll(ref server);
            _ = desk.End.NextDeadline;
        }

        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [TestMethod]
    public void ThePolicyMayCallTheEnd()
    {
        // Each callback takes away what the grant needs, while the request that asked is being received.
        foreach (var (callback, reason) in new (Action<Desk>, GesTransactionReason)[]
                 {
                     (desk => desk.End.SetParty(0, User(8)), GesTransactionReason.Refused),
                     (desk => desk.End.StoreListener.StoreChanged("Workflow", [], [], [Entry(1)]), GesTransactionReason.Refused),
                     (desk => desk.Leases.Close(desk.End.LeaseSession(0, WorkflowLease)), GesTransactionReason.Refused),
                     (desk => desk.Leases.Release(Entry(2)), GesTransactionReason.None),
                     (_ => throw new FormatException("policy"), GesTransactionReason.Refused),
                 })
        {
            var desk = new Desk();
            desk.Subscribe();
            desk.Take(2, 1);
            desk.Policy.OnDecide = () => callback(desk);
            desk.Take(1, 2);
            Assert.AreEqual(reason, desk.Client.Answer);
            Assert.AreEqual(GesNetworkState.Connected, desk.End.Connection(0).State);
            Assert.AreEqual(reason == GesTransactionReason.None, desk.Leases.Holder(Entry(1)) is not null);
            Assert.AreEqual(reason == GesTransactionReason.None, desk.ClientStore["1"] is not null);
        }
    }

    [TestMethod]
    public void ThePolicyMayCloseTheClient()
    {
        var desk = new Desk();
        desk.Policy.OnDecide = () => desk.End.Close(0, "bye");
        desk.Take(1, 1);
        Assert.AreEqual(GesNetworkState.Closed, desk.Pair.Client.Connection.State);
        Assert.IsNull(desk.Leases.Holder(Entry(1)));
        Assert.IsFalse(desk.Leases.IsOpen(1));
        Assert.IsEmpty(desk.Policy.Failures);
    }

    [TestMethod]
    public void AListenerMayCallTheEnd()
    {
        var desk = new Desk();
        desk.Subscribe();
        desk.Leases.Attach(new Listener((created, _) =>
        {
            if (created.Count > 0) desk.End.Close(0, "bye");
        }));
        desk.Take(1, 1);
        Assert.AreEqual(GesNetworkState.Closed, desk.Pair.Client.Connection.State);
        Assert.IsNull(desk.Leases.Holder(Entry(1)));
        Assert.IsEmpty(desk.Policy.Failures);
    }

    [TestMethod]
    public void AChangeDuringAResolveIsPushedAfterIt()
    {
        var desk = new Desk();
        desk.Subscribe();
        desk.Pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Workflow"));
        desk.Poll();
        desk.Take(1, 1);
        desk.Client.Events.Clear();
        var other = desk.Leases.OpenSession();
        desk.Entries.OnResolve = () =>
        {
            desk.Entries.OnResolve = null;
            Assert.IsTrue(desk.Leases.Request(Request(1, 1, overwrite: true), other).Accepted);
        };
        desk.Entries.States[Entry(1)] = State("next");
        desk.End.StoreListener.StoreChanged("Workflow", [], [Entry(1)], []);
        desk.Poll();
        // The frame that was being built leaves first, then the removal and the equal lease of the other session.
        CollectionAssert.AreEqual(new[] { "StoreUpdated 0", "StoreUpdated 1", "StoreUpdated 1" }, desk.Client.Events);
        Assert.IsNotNull(desk.ClientStore["1"]);
        Assert.AreEqual(other, desk.Leases.Holder(Entry(1))!.Session);
    }

    [TestMethod]
    public void EachClientHasOneSessionUntilItLeaves()
    {
        var desk = new Desk();
        Assert.AreEqual(1, desk.End.LeaseSession(0, WorkflowLease));
        Assert.AreEqual(0, desk.End.LeaseSession(0, Workflow));
        desk.Take(1, 1);
        var server = desk.End.Connection(0);
        desk.Pair.Client.Close("bye");
        desk.Poll();
        Assert.AreEqual(0, server.LeaseSession(WorkflowLease));
        Assert.IsFalse(desk.Leases.IsOpen(1));
        Assert.IsNull(desk.Leases.Holder(Entry(1)));

        // The session that came next is another one, and disposing the end closes what is open once.
        Assert.AreEqual(2, desk.Leases.OpenSession());
        var next = new Desk();
        next.Take(1, 1);
        next.End.Dispose();
        next.End.Dispose();
        Assert.IsFalse(next.Leases.IsOpen(1));
        Assert.IsNull(next.Leases.Holder(Entry(1)));
        Assert.ThrowsExactly<ObjectDisposedException>(() => next.End.AddLeases(next.Leases));
    }

    [TestMethod]
    public void AClientThatIsNotAcceptedOpensNoSession()
    {
        var policy = new Policy();
        var leases = new GesLeases(WorkflowLease, new GesVirtualClock(), policy);
        var server = GesNetworkConnection.CreateServer(Network, 0, GesNetworkOptions.InProcess());
        var feed = new GesNetworkLeaseFeed(leases, server.StoreListener, server.OwnerShare = new GesNetworkOwnerShare());
        server.AddLeases(feed, 0);
        var client = GesNetworkConnection.CreateClient(Network, "t"u8, 0, GesNetworkOptions.InProcess());
        Move(client, server);
        Assert.AreEqual(GesNetworkState.AwaitAccept, server.State);
        server.Refuse("no");
        Assert.AreEqual(0, server.LeaseSession(WorkflowLease));
        Assert.AreEqual(1, leases.OpenSession());
    }

    [TestMethod]
    public void AConnectionWithoutAnEndEnforcesLeases()
    {
        var policy = new Policy();
        var leases = new GesLeases(WorkflowLease, new GesVirtualClock(), policy);
        var server = GesNetworkConnection.CreateServer(Network, 0, GesNetworkOptions.InProcess());
        var client = GesNetworkConnection.CreateClient(Network, "t"u8, 0, GesNetworkOptions.InProcess());
        Move(client, server);
        server.Accept();
        Move(server, client);
        Assert.ThrowsExactly<ArgumentNullException>(() => server.UseLeases(null!, 1));
        Assert.ThrowsExactly<ArgumentException>(() => server.UseLeases(leases, 1));
        Assert.ThrowsExactly<ArgumentException>(() => client.UseLeases(leases, leases.OpenSession()));
        server.UseLeases(leases, 1);
        Assert.ThrowsExactly<ArgumentException>(() => server.UseLeases(leases, 1));
        Assert.ThrowsExactly<ArgumentException>(() => server.Own(WorkflowLease, leases.Resolver, 1));
        Assert.AreEqual(1, server.LeaseSession(WorkflowLease));
        server.Own(Workflow, new Workflows(), 1);

        client.ChangeRoute.Send(1, default, Request(1, 1).Operations, false);
        Move(client, server);
        Assert.AreEqual(1, leases.Holder(Entry(1))!.Session);
        server.StoreListener.StoreChanged("Workflow", [], [], [Entry(1)]);
        Assert.IsNull(leases.Holder(Entry(1)));
        server.Close("bye");
        Assert.IsFalse(leases.IsOpen(1));

        // A connection that closed before closes the session it is given.
        var late = leases.OpenSession();
        Assert.ThrowsExactly<ArgumentException>(() => server.UseLeases(leases, late));
        var closed = GesNetworkConnection.CreateServer(Network, 0, GesNetworkOptions.InProcess());
        closed.Close("bye");
        closed.UseLeases(leases, late);
        Assert.IsFalse(leases.IsOpen(late));
    }

    [TestMethod]
    public void AnEndTakesOnlyLeasesItCanEnforce()
    {
        var desk = new Desk();
        Assert.ThrowsExactly<ArgumentNullException>(() => desk.End.AddLeases(null!));
        Assert.ThrowsExactly<ArgumentException>(() => desk.End.AddLeases(desk.Leases));
        Assert.ThrowsExactly<ArgumentException>(() => desk.End.Connection(0).Own(WorkflowLease, desk.Leases.Resolver, 1));
        Assert.ThrowsExactly<ArgumentException>(() => desk.End.LeaseSession(7, WorkflowLease));

        using var pair = GesNetworkPair.Synchronous(Network, "t"u8);
        pair.Server.Connection(0).Own(WorkflowLease, desk.Leases.Resolver, 1);
        Assert.ThrowsExactly<ArgumentException>(() => pair.Server.AddLeases(desk.Leases));
        Assert.AreEqual(long.MaxValue, pair.Server.NextDeadline);
    }

    // Random work of a client that comes and goes and of other sessions: what the client holds equals the leases whenever the
    // packets have settled, and its requests are answered as the leases decide them.
    [TestMethod]
    public void AClientsStoreFollowsTheLeases()
    {
        var (own, others) = (0, 0);
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var options = GesNetworkOptions.InProcess();
            options.ResumeWindowMicroseconds = 8_000_000;
            options.InsecureTestKeySeed = 3;
            var desk = new Desk(options, new GesNetworkReconnect(1000, 100, 1000, 0, resume: seed % 3 != 0));
            desk.Server.Resumes = desk.End;
            desk.Server.Connected = client => desk.End.Connection(client).Own(Workflow, desk.Entries, 1);
            desk.Subscribe();
            var other = desk.Leases.OpenSession();
            var state = seed;
            for (var step = 0; step < 150; step++)
            {
                state = state * 6364136223846793005UL + 1442695040888963407UL;
                var pick = (int)(state >> 40);
                var entry = pick % 2 + 1;
                switch (pick / 8 % 10)
                {
                    case 0 or 1:
                        desk.Pair.Client.Connection.ChangeRoute.Send(step + 1, default, Request(entry, step + 1).Operations, pick % 8 > 3);
                        break;
                    case 2:
                        desk.Pair.Client.Connection.ChangeRoute.Send(step + 1, default, [new GesChangeOperation(GesChangeVerb.Remove, "WorkflowLease", Request(entry, 1).Operations[0].Entry, null, 0, default)], false);
                        break;
                    case 3 or 4:
                        _ = desk.Leases.Request(Request(entry, 1, overwrite: pick % 8 > 2), other);
                        break;
                    case 5:
                        desk.Leases.Release(Entry(entry));
                        break;
                    case 6:
                        desk.End.StoreListener.StoreChanged("Workflow", [], [], [Entry(entry)]);
                        break;
                    case 7:
                        if (desk.Pair.Client.Connection.State == GesNetworkState.Connected) desk.Pair.DropTransport();
                        break;
                    case 8:
                        desk.Pair.Advance(pick % 7 * 1_000_000);
                        break;
                    default:
                        if (desk.Server.Client is { } client) desk.End.SetParty(client, User(pick % 5));
                        break;
                }

                if (pick % 3 == 0) continue;
                for (var round = 0; round < 6; round++)
                {
                    desk.Poll();
                    desk.Pair.Advance(1000);
                }

                desk.Poll();
                Assert.AreEqual(GesNetworkState.Connected, desk.Pair.Client.Connection.State, $"Seed {seed}, step {step}.");
                if (!desk.Pair.Client.Connection.ChangeRoute.SubscribesStore("WorkflowLease", "")) desk.Subscribe();
                for (var id = 1; id <= 2; id++)
                {
                    var holder = desk.Leases.Holder(Entry(id));
                    Assert.AreEqual(holder is not null, desk.ClientStore[id.ToString()] is not null, $"Seed {seed}, step {step}, entry {id}.");
                    if (holder?.Session == other) others++;
                    else if (holder is not null) own++;
                }
            }

            Assert.IsEmpty(desk.Policy.Failures);
        }

        Assert.IsGreaterThan(1000, own);
        Assert.IsGreaterThan(1000, others);
    }

    private static GesHandle Entry(int id) => GesHandle.Create("Workflow", GesValue.GesInteger(id));

    private static GesValue State(string name) => GesValue.GesRecord("Workflow", ("name", GesValue.GesText(name)));

    private static GesValue User(int user) => GesValue.GesMap(("user", GesValue.GesInteger(user)));

    private static GesChangeRequest Request(int entry, long transaction, bool overwrite = false)
        => new(1, transaction, [new GesChangeOperation(GesChangeVerb.Set, "WorkflowLease", GesHandle.Create("WorkflowLease", GesValue.GesInteger(entry)), null, 0, default)], overwrite);

    private static void Move(GesNetworkConnection from, GesNetworkConnection to)
    {
        var buffer = new byte[65536];
        for (var count = from.Transmit(buffer); count > 0; count = from.Transmit(buffer)) to.Receive(buffer.AsSpan(0, count), 0);
    }

    // A server end with workflows, their leases and one connected client.
    private sealed class Desk
    {
        internal Desk(GesNetworkOptions? options = null, GesNetworkReconnect? reconnect = null)
        {
            Pair = GesNetworkPair.Synchronous(Network, "t"u8, options, reconnect);
            Leases = new GesLeases(WorkflowLease, End.Clock, Policy);
            End.Connection(0).Own(Workflow, Entries, 1);
            End.AddLeases(Leases);
            Poll();
        }

        internal GesNetworkPair Pair { get; }

        internal GesNetworkServerEnd End => Pair.Server;

        internal GesLeases Leases { get; }

        internal Policy Policy { get; } = new();

        internal Workflows Entries { get; } = new();

        internal Recorder Client { get; } = new();

        internal Recorder Server { get; } = new();

        // The lease store as the client holds it.
        internal GesStore ClientStore => Pair.Client.Connection.Store(WorkflowLease);

        internal void Subscribe()
        {
            Pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("WorkflowLease"));
            Poll();
        }

        internal void Take(int entry, long transaction)
        {
            Pair.Client.Connection.ChangeRoute.Send(transaction, default, Request(entry, transaction).Operations, false);
            Poll();
        }

        internal void Poll()
        {
            var (client, server) = (Client, Server);
            for (var round = 0; round < 3; round++)
            {
                Pair.Client.Poll(ref client);
                Pair.Server.Poll(ref server);
            }
        }
    }

    private sealed class Recorder : IGesNetworkEndHandler
    {
        internal List<string> Events { get; } = [];

        internal GesTransactionReason? Answer { get; private set; }

        // The end that resumes a client whose hello names a previous one, and the client that connected last.
        internal GesNetworkServerEnd? Resumes { get; set; }

        internal int? Client { get; private set; }

        internal Action<int>? Connected { get; set; }

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.Connecting && networkEvent.Previous >= 0) Resumes?.Resume(networkEvent.Client, networkEvent.Previous);
            if (networkEvent.Kind == GesNetworkEndEventKind.ClientConnected)
            {
                Client = networkEvent.Client;
                Connected?.Invoke(networkEvent.Client);
            }

            if (networkEvent.Kind == GesNetworkEndEventKind.ClientDisconnected && Client == networkEvent.Client) Client = null;
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeAnswered) Answer = networkEvent.Reason;
            if (networkEvent.Kind == GesNetworkEndEventKind.StoreUpdated) Events.Add($"{networkEvent.Kind} {networkEvent.Route}");
        }
    }

    private sealed class Policy : IGesLeasePolicy
    {
        internal Action? OnDecide { get; set; }

        internal List<Exception> Failures { get; } = [];

        public GesLeaseDecision Decide(GesLeaseRequest request)
        {
            OnDecide?.Invoke();
            return GesLeaseDecision.Grant(GesValue.GesRecord("WorkflowLease", ("user", GesValue.GesInteger(7))));
        }

        public void Failed(Exception exception) => Failures.Add(exception);
    }

    private sealed class Listener(Action<IReadOnlyList<GesHandle>, IReadOnlyList<GesHandle>> heard) : IGesStoreListener
    {
        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed) => heard(created, removed);
    }

    private sealed class Workflows : IGesHandleResolver
    {
        internal Dictionary<GesHandle, GesValue> States { get; } = new() { [Entry(1)] = State("one"), [Entry(2)] = State("two") };

        internal Action? OnResolve { get; set; }

        public void Resolve(GesHandleResolveCall call)
        {
            OnResolve?.Invoke();
            if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];
    }
}
