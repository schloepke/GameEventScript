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

    [TestMethod]
    public void OnlyTheEntryOfALeaseIsAskedFor()
    {
        var desk = new Desk();
        desk.Subscribe();
        desk.Take(1, 1);
        var asked = 0;
        desk.Entries.OnResolve = () => asked++;
        desk.End.StoreListener.StoreChanged("Workflow", [], [Entry(2)], []);
        Assert.AreEqual(0, asked);
        desk.End.StoreListener.StoreChanged("Workflow", [], [Entry(1), Entry(2)], []);
        Assert.AreEqual(1, asked);
        desk.Client.Events.Clear();
        desk.Poll();
        Assert.IsEmpty(desk.Client.Events);
    }

    [TestMethod]
    public void AFailingSourceOfTheEntryClosesTheConnection()
    {
        var desk = new Desk();
        desk.Subscribe();
        desk.Entries.OnResolve = () => throw new InvalidOperationException("database");
        Assert.IsTrue(desk.Leases.Request(Request(1, 1), desk.Leases.OpenSession()).Accepted);
        desk.Poll();
        Assert.AreEqual(GesNetworkState.Closed, desk.Pair.Client.Connection.State);
        Assert.IsNull(desk.ClientStore["1"]);
    }

    // Connections of one end that see the leases through the same feed but the entries through sources or parties of their own.
    [TestMethod]
    public void EachConnectionSeesTheLeasesOfItsEntries()
    {
        var leases = new GesLeases(WorkflowLease, new GesVirtualClock(), new Policy());
        var share = new GesNetworkOwnerShare();
        var connections = new List<GesNetworkConnection>();
        var feed = new GesNetworkLeaseFeed(leases, new Listener((created, removed) => GesNetworkConnection.PushRound(connections, "WorkflowLease", created, [], removed)), share);
        var clients = new List<GesNetworkConnection>();
        var hiding = new Workflows();
        hiding.Hidden.Add(Entry(1));
        var byParty = new ByParty();
        foreach (var (entries, party) in new (IGesHandleResolver, int)[] { (new Workflows(), 1), (hiding, 1), (byParty, 1), (byParty, 2) })
        {
            var server = GesNetworkConnection.CreateServer(Network, 0, GesNetworkOptions.InProcess());
            server.OwnerShare = share;
            var client = GesNetworkConnection.CreateClient(Network, "t"u8, 0, GesNetworkOptions.InProcess());
            Move(client, server);
            server.Accept();
            server.AddLeases(feed, 0);
            server.Own(Workflow, entries, party);
            Move(server, client);
            client.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("WorkflowLease"));
            Move(client, server);
            Move(server, client);
            connections.Add(server);
            clients.Add(client);
        }

        Assert.IsTrue(leases.Request(Request(1, 1), leases.OpenSession()).Accepted);
        for (var index = 0; index < clients.Count; index++) Move(connections[index], clients[index]);
        CollectionAssert.AreEqual(new[] { true, false, false, true }, clients.ConvertAll(client => client.Store(WorkflowLease)["1"] is not null));
    }

    // Random work of a client that comes and goes and of other sessions: what the client holds equals the leases whenever the
    // packets have settled, and its requests are answered as the leases decide them.
    [TestMethod]
    public void AClientsStoreFollowsTheLeases()
    {
        var (own, others, hidden) = (0, 0, 0);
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
                switch (pick / 8 % 11)
                {
                    case 0 or 1:
                        desk.Pair.Client.Connection.ChangeRoute.Send(step + 1, default, Request(entry, step + 1).Operations, pick % 8 > 3);
                        break;
                    case 2:
                        desk.Pair.Client.Connection.ChangeRoute.Send(step + 1, default, [new GesChangeOperation(GesChangeVerb.Remove, "WorkflowLease", Request(entry, 1).Operations[0].Entry, null, default)], false);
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
                    case 9:
                        if (!desk.Entries.Hidden.Remove(Entry(entry))) desk.Entries.Hidden.Add(Entry(entry));
                        desk.End.StoreListener.StoreChanged("Workflow", [], [Entry(entry)], []);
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
                    var shown = !desk.Entries.Hidden.Contains(Entry(id));
                    Assert.AreEqual(holder is not null && shown, desk.ClientStore[id.ToString()] is not null, $"Seed {seed}, step {step}, entry {id}.");
                    if (holder is not null && !shown) hidden++;
                    if (holder?.Session == other) others++;
                    else if (holder is not null) own++;
                }
            }

            Assert.IsEmpty(desk.Policy.Failures);
        }

        Assert.IsGreaterThan(1000, own);
        Assert.IsGreaterThan(1000, others);
        Assert.IsGreaterThan(500, hidden);
    }

    // A handler of a view calls views, the connection and the end as it likes; nobody hears a change twice.
    [TestMethod]
    public void AChangeOfAViewMayCallBack()
    {
        var desk = new Desk();
        desk.Subscribe();
        var connection = desk.Pair.Client.Connection;
        var first = new GesLeaseView(connection, WorkflowLease, Entry(1));
        var second = new GesLeaseView(connection, WorkflowLease, Entry(1));
        var other = new GesLeaseView(connection, WorkflowLease, Entry(2));
        var heard = new List<string>();
        first.Changed += () =>
        {
            heard.Add("first " + first.State);
            if (first.State != GesLeaseViewState.Mine) return;
            second.Detach();
            Assert.IsTrue(other.Acquire());
            var late = new GesLeaseView(connection, WorkflowLease, Entry(1));
            Assert.AreEqual(GesLeaseViewState.Mine, late.State);
            late.Changed += () => heard.Add("late " + late.State);
        };
        second.Changed += () => heard.Add("second " + second.State);
        other.Changed += () =>
        {
            heard.Add("other " + other.State);
            if (other.State == GesLeaseViewState.Mine) connection.Close("bye");
        };
        Assert.IsTrue(first.Acquire());
        desk.Poll();
        CollectionAssert.AreEqual(new[] { "first Mine", "other Mine", "first Unknown", "late Unknown", "other Unknown" }, heard);
        Assert.AreEqual(GesLeaseLostReason.Session, first.LostReason);
        Assert.AreEqual(GesLeaseLostReason.Session, second.LostReason);
    }

    [TestMethod]
    public void AFailingHandlerReachesThePollAndHidesNoChange()
    {
        var desk = new Desk();
        desk.Subscribe();
        var connection = desk.Pair.Client.Connection;
        var first = new GesLeaseView(connection, WorkflowLease, Entry(1));
        var second = new GesLeaseView(connection, WorkflowLease, Entry(1));
        var heard = 0;
        first.Changed += () => throw new FormatException("view");
        second.Changed += () => heard++;
        Assert.IsTrue(first.Acquire());
        Assert.ThrowsExactly<FormatException>(desk.Poll);
        Assert.AreEqual(0, heard);
        desk.Poll();
        Assert.AreEqual(1, heard);
        Assert.AreEqual(GesLeaseViewState.Mine, second.State);
    }

    [TestMethod]
    [TestCategory("Allocation")]
    [DoNotParallelize]
    public void APollWithViewsAndNoEventAllocatesNothing()
    {
        var desk = new Desk();
        desk.Subscribe();
        var connection = desk.Pair.Client.Connection;
        var views = new[] { new GesLeaseView(connection, WorkflowLease, Entry(1)), new GesLeaseView(connection, WorkflowLease, Entry(2)) };
        views[0].Acquire(60_000_000);
        desk.Poll();
        var client = desk.Client;
        for (var round = 0; round < 100; round++) desk.Pair.Client.Poll(ref client);
        // Settles the thread's allocation context: a collection of another thread meanwhile would count its unused rest.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++)
        {
            desk.Pair.Client.Poll(ref client);
            Assert.IsFalse(views[0].Acted());
            Assert.IsFalse(views[1].Release());
        }

        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // Random work of two views of two entries on a client that comes and goes and of other sessions: whenever the packets have
    // settled, a view shows its lease exactly while the client's session holds it.
    [TestMethod]
    public void AViewFollowsTheLease()
    {
        var states = new int[4];
        var lost = new int[4];
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var options = GesNetworkOptions.InProcess();
            options.ResumeWindowMicroseconds = 8_000_000;
            var desk = new Desk(options, new GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 100, maxDelayMicroseconds: 1000, jitterPercent: 0, resume: seed % 3 != 0));
            desk.Server.Resumes = desk.End;
            desk.Server.Connected = client => desk.End.Connection(client).Own(Workflow, desk.Entries, 1);
            desk.Subscribe();
            var connection = desk.Pair.Client.Connection;
            GesLeaseView[] views = [new(connection, WorkflowLease, Entry(1)), new(connection, WorkflowLease, Entry(2))];
            var other = desk.Leases.OpenSession();
            var state = seed;
            for (var step = 1L; step <= 150; step++)
            {
                state = state * 6364136223846793005UL + 1442695040888963407UL;
                var pick = (int)(state >> 40);
                var entry = pick % 2 + 1;
                var view = views[entry - 1];
                switch (pick / 8 % 11)
                {
                    case 0 or 1 or 2:
                        if (pick % 8 > 3) view.TakeOver(pick % 3 == 0 ? 6_000_000 : null);
                        else view.Acquire();
                        break;
                    case 3: view.Release(); break;
                    case 4: view.Acted(); break;
                    case 5: desk.Leases.Request(Request(entry, 1, overwrite: pick % 8 > 2), other); break;
                    case 6: desk.Leases.Release(Entry(entry)); break;
                    case 7: desk.End.StoreListener.StoreChanged("Workflow", [], [], [Entry(entry)]); break;
                    case 8:
                        if (connection.State == GesNetworkState.Connected) desk.Pair.DropTransport();
                        break;
                    case 9: desk.Pair.Advance(pick % 7 * 1_000_000); break;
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
                Assert.AreEqual(GesNetworkState.Connected, connection.State);
                var session = desk.End.LeaseSession(desk.Server.Client!.Value, WorkflowLease);
                for (var id = 1; id <= 2; id++)
                {
                    var holder = desk.Leases.Holder(Entry(id));
                    var expected = holder is null ? GesLeaseViewState.Free : holder.Session == session ? GesLeaseViewState.Mine : GesLeaseViewState.Other;
                    var shown = views[id - 1];
                    Assert.AreEqual(expected, shown.State, $"Seed {seed}, step {step}, entry {id}.");
                    Assert.AreEqual(holder is null, shown.Holder.IsNothing);
                    Assert.IsFalse(shown.State == GesLeaseViewState.Mine && shown.LostReason is not null);
                    states[(int)shown.State]++;
                    if (shown.LostReason is { } reason) lost[(int)reason]++;
                }
            }
        }

        Assert.IsTrue(Array.TrueForAll(states[1..], count => count > 1000), string.Join(" ", states));
        Assert.IsTrue(Array.TrueForAll(lost[..3], count => count > 200), string.Join(" ", lost));
    }

    // The end and the owner's host enforce the same leases, registered at either first: the host checks the requests the end passed
    // on with the session the connection names, and every change of a lease reaches the client once.
    [TestMethod]
    public void AnEndAndTheOwnersHostShareLeases()
    {
        foreach (var hostFirst in new[] { true, false })
        {
            using var pair = GesNetworkPair.Synchronous(Network, "t"u8);
            var leases = new GesLeases(WorkflowLease, pair.Server.Clock, new Policy());
            GameEventScriptHost? host = null;
            if (hostFirst) host = Host();
            pair.Server.AddLeases(leases);
            host ??= Host();
            pair.Server.Connection(0).Own(Workflow, host.Storage.Store("Workflow")!, 1, host);
            var client = new Recorder();
            var server = new Owner();
            Poll();
            pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("WorkflowLease"));
            Poll();

            Send(1, Request(1, 1).Operations[0]);
            Assert.AreEqual(GesTransactionReason.None, client.Answer);
            Assert.HasCount(1, client.Events);

            // The holder's request passes both checks, since the connection names its session.
            Send(2, Rename(1));
            Assert.AreEqual(GesTransactionReason.None, client.Answer);
            Assert.AreEqual(pair.Server.LeaseSession(0, WorkflowLease), server.Last!.LeaseSession(WorkflowLease));

            // One that passed the end while the entry was free meets the lease of another session at the host.
            server.OnRequest = () => Assert.IsTrue(leases.Request(Request(2, 9), leases.OpenSession()).Accepted);
            Send(3, Rename(2));
            server.OnRequest = null;
            Assert.AreEqual(GesTransactionReason.Leased, client.Answer);
            Assert.HasCount(2, client.Events);

            // The host's own transaction removes a leased entry, which ends its lease for the client and the host once.
            Send(4, new GesChangeOperation(GesChangeVerb.Remove, "Workflow", Entry(1), null, default));
            Assert.AreEqual(GesTransactionReason.None, client.Answer);
            Assert.IsNull(leases.Holder(Entry(1)));
            Assert.HasCount(3, client.Events);
            Assert.IsNull(pair.Client.Connection.Store(WorkflowLease)["1"]);
            Assert.IsNotNull(pair.Client.Connection.Store(WorkflowLease)["2"]);

            GameEventScriptHost Host()
            {
                var built = GameEventScriptHost.CreateBuilder().WithClock(pair.Server.Clock).WithHandleStorage(Workflow).WithLeases(leases)
                    .WithStoreListener("Workflow", pair.Server.StoreListener).Build();
                built.Start();
                Assert.IsTrue(built.LoadStores(":Store(@Workflow)\n1: [name: 'one']\n2: [name: 'two']\n").IsCommitted);
                return built;
            }

            void Send(long transaction, GesChangeOperation operation)
            {
                pair.Client.Connection.ChangeRoute.Send(transaction, default, [operation], false);
                Poll();
            }

            void Poll()
            {
                for (var round = 0; round < 3; round++)
                {
                    pair.Client.Poll(ref client);
                    pair.Server.Poll(ref server);
                    if (server.Take() is { } request) host!.SubmitChangeRequest(request, pair.Server.Connection(0).ChangeAnswers);
                    while (!host!.IsIdle) host.ExecuteFrame(1_000);
                }
            }
        }

        static GesChangeOperation Rename(int id) => new(GesChangeVerb.Set, "Workflow", Entry(id), "name", GesValue.GesText("next"));
    }

    private static GesHandle Entry(int id) => GesHandle.Create("Workflow", GesValue.GesInteger(id));

    private static GesValue State(string name) => GesValue.GesRecord("Workflow", ("name", GesValue.GesText(name)));

    private static GesValue User(int user) => GesValue.GesMap(("user", GesValue.GesInteger(user)));

    private static GesChangeRequest Request(int entry, long transaction, bool overwrite = false)
        => new(1, transaction, [new GesChangeOperation(GesChangeVerb.Set, "WorkflowLease", GesHandle.Create("WorkflowLease", GesValue.GesInteger(entry)), null, default)], overwrite);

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

    // Hands the requests the end passes on to the owner's host.
    private sealed class Owner : IGesNetworkEndHandler
    {
        private GesChangeRequest? _request;

        internal Action? OnRequest { get; set; }

        internal GesChangeRequest? Last { get; private set; }

        internal GesChangeRequest? Take()
        {
            if (_request is null) return null;
            OnRequest?.Invoke();
            (Last, _request) = (_request, null);
            return Last;
        }

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeRequested) _request = networkEvent.ChangeRequest;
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

        internal HashSet<GesHandle> Hidden { get; } = [];

        internal Action? OnResolve { get; set; }

        public void Resolve(GesHandleResolveCall call)
        {
            OnResolve?.Invoke();
            if (Hidden.Contains(call.Handle)) call.SetNotVisible();
            else if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];
    }

    // Shows its entries to party 2 only.
    private sealed class ByParty : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            if (call.Party == 2) call.SetState(State("flow"));
            else call.SetNotVisible();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [Entry(1)];
    }
}
