// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

/// <summary>
/// The parts of a host's leases the portable suite <c>runtime.host-leases</c> cannot reach: usage errors, callbacks that call
/// back, several hosts, lifetimes and allocations.
/// </summary>
[TestClass]
public sealed class GesHostLeasesTests
{
    private static readonly GesSchemaSet Set = GesSchemaSet.Parse("""
        schema :Workflow as { name: :Text max 16 }
        schema :WorkflowLease as { holder: :Text max 8 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 99
        handle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s
        """);

    private static readonly GesHandleType Workflow = Set.HandleType("Workflow");
    private static readonly GesHandleType WorkflowLease = Set.HandleType("WorkflowLease");

    [TestMethod]
    public void TheLeasesAreTheOnlySourceOfTheirType()
    {
        var (leases, _) = Create(new GesVirtualClock());
        var builder = GameEventScriptHost.CreateBuilder();
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.WithLeases(null!));
        builder.WithLeases(leases);
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithLeases(leases));
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithHandleStorage(WorkflowLease));
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithChangeRoute(WorkflowLease, new Route()));
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithChangeValidator("WorkflowLease", new Decisions()));
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithChangeParticipant("WorkflowLease", new Decisions()));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithChangeRoute(WorkflowLease, new Route()).WithLeases(leases));
    }

    [TestMethod]
    public void ARequestNamesOneSessionPerLeaseType()
    {
        var request = Remove(1);
        Assert.AreEqual(0, request.LeaseSession(WorkflowLease));
        var named = request.WithLeaseSession(WorkflowLease, 3);
        var other = named.WithLeaseSession(WorkflowLease, 4);
        Assert.AreEqual(0, request.LeaseSession(WorkflowLease));
        Assert.AreEqual(3, named.LeaseSession(WorkflowLease));
        Assert.AreEqual(4, other.LeaseSession(WorkflowLease));
        Assert.AreSame(request.Operations, named.Operations);
        Assert.ThrowsExactly<ArgumentNullException>(() => request.WithLeaseSession(null!, 1));
        Assert.ThrowsExactly<ArgumentNullException>(() => request.LeaseSession(null!));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => request.WithLeaseSession(WorkflowLease, -1));
        Assert.ThrowsExactly<ArgumentException>(() => request.WithLeaseSession(Workflow, 1));
    }

    // The policy and the listeners run inside the leases, which the host may be calling from its pump: calls back into the leases
    // work, pumping or resetting the host from there does not, and the host applies what they caused at its next boundary.
    [TestMethod]
    public void CallbacksOfTheLeasesMayCallBackDuringAPump()
    {
        var clock = new GesVirtualClock();
        var (leases, policy) = Create(clock);
        var host = Host(leases, clock);
        var session = leases.OpenSession();
        foreach (var id in new[] { 1, 2, 3 }) Assert.IsTrue(leases.Request(Take(id), session).Accepted);
        Pump(host);
        var rejected = 0;
        policy.OnRemoved = entry =>
        {
            if (entry.Id.AsInteger() == 1) leases.Release(Entry(2));
            leases.Advance();
            try
            {
                host.ExecuteFrame(100);
            }
            catch (InvalidOperationException)
            {
                rejected++;
            }

            try
            {
                host.Reset();
            }
            catch (InvalidOperationException)
            {
                rejected++;
            }
        };

        var answers = new Answers();
        host.SubmitChangeRequest(Remove(1).WithLeaseSession(WorkflowLease, session), answers);
        Pump(host);
        Assert.AreEqual(4, rejected);
        CollectionAssert.AreEqual(new[] { GesTransactionReason.None }, answers.Reasons);
        Assert.IsNull(leases.Holder(Entry(2)));
        Assert.IsNotNull(leases.Holder(Entry(3)));

        // The deadline of the last one passes while the host is idle, which it stays, and the next frame ends the lease.
        policy.Trace.Clear();
        clock.Advance(10_000_000);
        Assert.IsTrue(host.IsIdle);
        host.ExecuteFrame(1_000);
        CollectionAssert.AreEqual(new[] { "-3" }, policy.Trace);
        Assert.AreEqual(6, rejected);
        Assert.IsEmpty(policy.Failures);
        Assert.IsTrue(host.IsIdle);
    }

    [TestMethod]
    public void SeveralHostsShareLeases()
    {
        var clock = new GesVirtualClock();
        var (leases, policy) = Create(clock);
        var (owner, reader) = (Host(leases, clock), GameEventScriptHost.CreateBuilder().WithClock(clock).WithLeases(leases).Build());
        reader.Start();
        var session = leases.OpenSession();
        Assert.IsTrue(leases.Request(Take(1), session).Accepted);
        Assert.IsFalse(owner.IsIdle);
        Assert.IsFalse(reader.IsIdle);
        Pump(owner);
        Pump(reader);
        Assert.IsTrue(owner.IsIdle && reader.IsIdle);
        // Leases are no storage of a host: it prints them only by name.
        Assert.AreEqual("", reader.PrintStores());
        StringAssert.StartsWith(reader.PrintStores(["WorkflowLease"]), ":Store(@WorkflowLease)\n1: ");

        // A host that does not own the root ends nothing with its reset; the owner does, unless it keeps its storage.
        reader.Reset();
        owner.Reset(keepStorage: true);
        Assert.IsNotNull(leases.Holder(Entry(1)));
        owner.Reset();
        Assert.IsNull(leases.Holder(Entry(1)));
        CollectionAssert.AreEqual(new[] { "+1", "-1" }, policy.Trace);
        Assert.IsTrue(owner.IsIdle);
    }

    [TestMethod]
    public void TheLeasesKeepNoHostAlive()
    {
        var clock = new GesVirtualClock();
        var (leases, policy) = Create(clock);
        var host = Dropped(leases, clock);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.IsFalse(host.IsAlive);
        Assert.IsTrue(leases.Request(Take(1), leases.OpenSession()).Accepted);
        CollectionAssert.AreEqual(new[] { "+1" }, policy.Trace);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference Dropped(GesLeases leases, IGesClock clock) => new(Host(leases, clock));
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void APumpWithoutADueLeaseAllocatesNothing()
    {
        var clock = new GesVirtualClock();
        var (leases, _) = Create(clock);
        var host = Host(leases, clock);
        var counter = new Counter();
        host.Subscribe("Ping", Array.Empty<string>(), counter);
        var session = leases.OpenSession();
        for (var id = 0; id < 8; id++) leases.Request(Take(id), session);
        var message = GameEventScriptMessage.Create("Ping", []);

        void Round()
        {
            host.Receive(message);
            host.ExecuteFrame(1_000);
        }

        for (var round = 0; round < 1000; round++) Round();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++) Round();
        Assert.AreEqual(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.AreEqual(2000, counter.Count);
    }

    private static (GesLeases Leases, Policy Policy) Create(GesVirtualClock clock)
    {
        var policy = new Policy();
        var leases = new GesLeases(WorkflowLease, clock, policy);
        leases.Attach(policy);
        return (leases, policy);
    }

    // A host with three stored workflows and the leases.
    private static GameEventScriptHost Host(GesLeases leases, IGesClock clock)
    {
        var host = GameEventScriptHost.CreateBuilder().WithClock(clock).WithHandleStorage(Workflow).WithLeases(leases).Build();
        host.Start();
        Assert.IsTrue(host.LoadStores(":Store(@Workflow)\n1: [name: 'a']\n2: [name: 'b']\n3: [name: 'c']\n").IsCommitted);
        return host;
    }

    private static void Pump(GameEventScriptHost host)
    {
        for (var frame = 0; frame < 10 && !host.IsIdle; frame++) host.ExecuteFrame(1_000);
    }

    private static GesHandle Entry(long id) => GesHandle.Create("Workflow", GesValue.GesInteger(id));

    private static GesChangeRequest Take(long id)
        => new(1, 1, [new GesChangeOperation(GesChangeVerb.Set, "WorkflowLease", GesHandle.CreateKeyed("WorkflowLease", Entry(id)), null, default)]);

    private static GesChangeRequest Remove(long id) => new(1, 1, [new GesChangeOperation(GesChangeVerb.Remove, "Workflow", Entry(id), null, default)]);

    private sealed class Policy : IGesLeasePolicy, IGesStoreListener
    {
        internal List<string> Trace { get; } = [];

        internal Action<GesHandle>? OnRemoved { get; set; }

        internal List<Exception> Failures { get; } = [];

        public GesLeaseDecision Decide(GesLeaseRequest request) => GesLeaseDecision.Grant(GesValue.GesRecord("WorkflowLease", ["holder"], [GesValue.GesText("ada")]));

        public void Failed(Exception exception) => Failures.Add(exception);

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            foreach (var entry in created) Trace.Add("+" + entry.Id.AsInteger());
            foreach (var entry in removed) Trace.Add("-" + entry.Id.AsInteger());
            foreach (var entry in removed) OnRemoved?.Invoke(entry);
        }
    }

    private sealed class Answers : IGesChangeAnswerSink
    {
        internal List<GesTransactionReason> Reasons { get; } = [];

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) => Reasons.Add(answer.Reason);
    }

    private sealed class Counter : IGesNativeMessageHandler
    {
        internal int Count { get; private set; }

        public void Handle(GameEventScriptMessage message, GesContext context) => Count++;
    }

    private sealed class Decisions : IGesChangeValidator, IGesChangeParticipant
    {
        public GesChangeDecision? Validate(string typeName, GesChangeRequest request) => GesChangeDecision.Accept;

        public GesChangeDecision? Decide(GesChangeProposal proposal) => GesChangeDecision.Accept;
    }

    private sealed class Route : IGesChangeRoute
    {
        public void Send(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite) => throw new NotSupportedException();

        public void Compensate(long transactionId, string typeName) => throw new NotSupportedException();

        public bool Subscribe(GesSubscriptionTarget target) => false;

        public void Unsubscribe(GesSubscriptionTarget target)
        {
        }

        public bool SubscribesStore(string typeName, string projection) => false;
    }
}
