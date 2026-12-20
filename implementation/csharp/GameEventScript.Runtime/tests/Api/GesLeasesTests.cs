// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

/// <summary>
/// The parts of the leases the portable suite <c>api.leases</c> cannot reach: callbacks that call back, clocks near their end,
/// allocations and long random runs against a model.
/// </summary>
[TestClass]
public sealed class GesLeasesTests
{
    private const string Source = """
        schema :Workflow as { name: :Text max 16 }
        schema :WorkflowLease as { holder: :Text max 8 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 99
        handle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s
        """;

    private static readonly GesHandleType Type = GesSchemaSet.Parse([new GesSchemaSource("leases.gess", Source)]).HandleType("WorkflowLease");

    [TestMethod]
    public void OnlyALeaseTypeHasLeasesAndOnlyOpenSessionsAsk()
    {
        var (leases, clock, policy) = Create();
        Assert.AreEqual("WorkflowLease", Type.Root!.LeaseTypeName);
        Assert.IsNull(Type.LeaseTypeName);
        Assert.ThrowsExactly<ArgumentException>(() => new GesLeases(Type.Root!, clock, policy));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesLeases(Type, clock, policy, 0));
        Assert.ThrowsExactly<ArgumentException>(() => leases.Request(Set(1), 1));
        var session = leases.OpenSession();
        var other = new GesChangeRequest(1, 1, [new GesChangeOperation(GesChangeVerb.Remove, "Workflow", Entry(1), null, 0, default)]);
        Assert.ThrowsExactly<ArgumentException>(() => leases.Request(other, session));
        leases.Close(session);
        Assert.ThrowsExactly<ArgumentException>(() => leases.Request(Set(1), session));
        Assert.IsEmpty(policy.Trace);
    }

    [TestMethod]
    public void ThePolicyReceivesThePartyValuesAndReadersTheRecord()
    {
        var (leases, _, policy) = Create();
        var session = leases.OpenSession();
        Assert.IsTrue(leases.Request(Set(1), session, GesValue.GesMap(["user"], [GesValue.GesText("ada")])).Accepted);
        Assert.AreEqual("[user: \"ada\"]", policy.Last!.PartyValues.ToString());
        Assert.IsTrue(leases.Request(Set(2), session).Accepted);
        Assert.AreEqual(GesValue.GesMap([], []), policy.Last!.PartyValues);

        var call = new GesHandleResolveCall(Lease(1), Type);
        leases.Resolver.Resolve(call);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, call.Answer);
        CollectionAssert.AreEqual(new[] { Lease(1), Lease(2) }, leases.Resolver.Handles(null)!.ToArray());
        CollectionAssert.AreEqual(new[] { Lease(2) }, leases.Resolver.Handles(Entry(2))!.ToArray());
        Assert.IsEmpty(leases.Resolver.Handles(Entry(3))!);
        var missing = new GesHandleResolveCall(Lease(3), Type);
        leases.Resolver.Resolve(missing);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.Missing, missing.Answer);
    }

    [TestMethod]
    public void ARequestOfThePolicyIsAnErrorThatRefusesTheLease()
    {
        var (leases, _, policy) = Create();
        var session = leases.OpenSession();
        policy.OnDecide = _ => leases.Request(Set(2), session);
        Assert.AreEqual(GesTransactionReason.Refused, leases.Request(Set(1), session).Reason);
        Assert.IsInstanceOfType<InvalidOperationException>(policy.Failures.Single());
        Assert.IsNull(leases.Holder(Entry(1)));
        policy.OnDecide = null;
        Assert.IsTrue(leases.Request(Set(1), session).Accepted);
    }

    [TestMethod]
    public void ThePolicyMayEndLeasesAndCallOffItsOwnGrant()
    {
        var (leases, clock, policy) = Create();
        var (first, second) = (leases.OpenSession(), leases.OpenSession());
        leases.Request(Set(1), first);

        // It ends the lease in the way itself: one removed and one created change.
        policy.OnDecide = _ => Assert.IsTrue(leases.Release(Entry(1)));
        Assert.IsTrue(leases.Request(Set(1, overwrite: true), second).Accepted);
        CollectionAssert.AreEqual(new[] { "+1", "-1", "+1" }, policy.Trace);
        Assert.AreEqual(second, leases.Holder(Entry(1))!.Session);

        // Whatever ends the right to the lease refuses it, and the old holder keeps its own.
        Action[] callOffs = [() => leases.Removed([Entry(2)]), () => leases.ReleaseSession(first), () => leases.Suspend(first)];
        foreach (var callOff in callOffs)
        {
            policy.OnDecide = _ => callOff();
            Assert.AreEqual(GesTransactionReason.Refused, leases.Request(Set(2), first).Reason);
            leases.Resume(first);
            Assert.IsNull(leases.Holder(Entry(2)));
        }

        policy.OnDecide = _ => leases.Close(first);
        Assert.AreEqual(GesTransactionReason.Refused, leases.Request(Set(1, overwrite: true), first).Reason);
        Assert.AreEqual(second, leases.Holder(Entry(1))!.Session);

        // Time that passes in the policy ends the old lease and counts for nobody else.
        var third = leases.OpenSession();
        policy.OnDecide = _ => clock.Advance(20_000_000);
        Assert.IsTrue(leases.Request(Set(1, overwrite: true), third).Accepted);
        Assert.AreEqual(30_000_000L, leases.NextDeadline);
        Assert.IsEmpty(policy.Failures);
    }

    [TestMethod]
    public void AListenerThatCallsBackIsHeardByEverybodyInOrder()
    {
        var (leases, _, policy) = Create();
        var session = leases.OpenSession();
        var later = new Recorder();
        var ending = new Recorder { OnChange = created => { if (created) leases.Release(Entry(1)); } };
        leases.Attach(ending);
        leases.Attach(later);
        leases.Attach(later);

        // The lease began and ended before the answer.
        Assert.AreEqual(GesTransactionReason.Refused, leases.Request(Set(1), session).Reason);
        CollectionAssert.AreEqual(new[] { "+1", "-1" }, later.Trace);
        CollectionAssert.AreEqual(new[] { "+1", "-1" }, ending.Trace);

        // A request of a listener is an error, which the others do not notice.
        ending.OnChange = _ => leases.Request(Set(2), session);
        Assert.IsTrue(leases.Request(Set(1), session).Accepted);
        Assert.IsInstanceOfType<InvalidOperationException>(policy.Failures.Single());
        CollectionAssert.AreEqual(new[] { "+1", "-1", "+1" }, later.Trace);

        // One that is detached during a change hears nothing more of it.
        ending.OnChange = _ => leases.Detach(later);
        Assert.IsTrue(leases.Release(Entry(1)));
        Assert.HasCount(3, later.Trace);
        Assert.HasCount(4, ending.Trace);
    }

    [TestMethod]
    public void AListenerOfTheEndedLeaseMayCallOffTheNextOne()
    {
        var (leases, _, policy) = Create();
        var (first, second) = (leases.OpenSession(), leases.OpenSession());
        leases.Request(Set(1), first);
        var listener = new Recorder { OnChange = created => { if (!created) leases.Close(second); } };
        leases.Attach(listener);
        Assert.AreEqual(GesTransactionReason.Refused, leases.Request(Set(1, overwrite: true), second).Reason);
        Assert.IsNull(leases.Holder(Entry(1)));
        CollectionAssert.AreEqual(new[] { "+1", "-1" }, policy.Trace);
        Assert.AreEqual(long.MaxValue, leases.NextDeadline);
    }

    [TestMethod]
    public void AConditionEndsTheLeasesItNamesOrNone()
    {
        var (leases, _, policy) = Create();
        var (first, second) = (leases.OpenSession(), leases.OpenSession());
        leases.Request(Set(1), first);
        leases.Request(Set(2), second);
        leases.Request(Set(3), first);
        Assert.ThrowsExactly<FormatException>(() => leases.Release(holder => holder.Entry.Id.AsInteger() == 3 ? throw new FormatException() : true));
        Assert.HasCount(3, leases.Resolver.Handles(null)!);
        Assert.AreEqual(2, leases.Release(holder => holder.Session == first));
        Assert.AreEqual(second, leases.Holder(Entry(2))!.Session);
        Assert.AreEqual("-1-3", policy.Trace[^1]);
    }

    [TestMethod]
    public void DeadlinesNeverOverflow()
    {
        var (leases, clock, _) = Create();
        clock.Advance(long.MaxValue - 1_000_000);
        var session = leases.OpenSession();
        Assert.IsTrue(leases.Request(Set(1), session).Accepted);
        Assert.AreEqual(long.MaxValue, leases.NextDeadline);
        leases.Suspend(session);
        clock.Advance(999_999);
        Assert.AreEqual(session, leases.Holder(Entry(1))!.Session);
        clock.Advance(1);
        Assert.IsNull(leases.Holder(Entry(1)));
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void QuestionsWithoutADueLeaseAllocateNothing()
    {
        var (leases, _, _) = Create();
        var session = leases.OpenSession();
        for (var id = 0; id < 8; id++) leases.Request(Set(id), session);
        var entry = Entry(3);
        var request = new GesChangeRequest(1, 1, [new GesChangeOperation(GesChangeVerb.Remove, "Workflow", entry, null, 0, default)]);

        void Round()
        {
            leases.Advance();
            if (leases.Check(request, session).Count != 0 || !leases.MayChange(entry, session) || leases.MayChange(entry, 0)) throw new InvalidOperationException();
        }

        for (var round = 0; round < 1000; round++) Round();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++) Round();
        Assert.AreEqual(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [TestMethod]
    public void RandomRunsFollowTheModel()
    {
        for (var seed = 1; seed <= 40; seed++) new Model((ulong)seed).Run(600);
    }

    private static (GesLeases Leases, GesVirtualClock Clock, Policy Policy) Create()
    {
        var clock = new GesVirtualClock();
        var policy = new Policy();
        var leases = new GesLeases(Type, clock, policy);
        leases.Attach(policy);
        return (leases, clock, policy);
    }

    private static GesHandle Entry(long id) => GesHandle.Create("Workflow", GesValue.GesInteger(id));

    private static GesHandle Lease(long id) => GesHandle.CreateKeyed("WorkflowLease", Entry(id));

    private static GesValue Record(string holder) => GesValue.GesRecord("WorkflowLease", ["holder"], [GesValue.GesText(holder)]);

    private static GesChangeRequest Set(long id, GesValue operand = default, bool overwrite = false)
        => new(1, 1, [new GesChangeOperation(GesChangeVerb.Set, "WorkflowLease", Lease(id), null, 0, operand)], overwrite);

    private static GesChangeRequest Remove(long id) => new(1, 1, [new GesChangeOperation(GesChangeVerb.Remove, "WorkflowLease", Lease(id), null, 0, default)]);

    private class Recorder : IGesStoreListener
    {
        internal List<string> Trace { get; } = [];

        internal Action<bool>? OnChange { get; set; }

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            Assert.IsEmpty(changed);
            Assert.AreEqual(1, Math.Min(created.Count, 1) + Math.Min(removed.Count, 1));
            Trace.Add(string.Concat(created.Select(entry => "+" + entry.Id.AsInteger()).Concat(removed.Select(entry => "-" + entry.Id.AsInteger()))));
            OnChange?.Invoke(created.Count > 0);
        }
    }

    private sealed class Policy : Recorder, IGesLeasePolicy
    {
        internal Action<GesLeaseRequest>? OnDecide { get; set; }

        internal GesLeaseRequest? Last { get; private set; }

        internal List<Exception> Failures { get; } = [];

        public GesLeaseDecision Decide(GesLeaseRequest request)
        {
            Last = request;
            OnDecide?.Invoke(request);
            return GesLeaseDecision.Grant(Record("ada"));
        }

        public void Failed(Exception exception) => Failures.Add(exception);
    }

    // Random calls against the rules written down directly: a lease is a session, two times and the moment of the last action.
    private sealed class Model : IGesLeasePolicy, IGesStoreListener
    {
        private const int Limit = 3;
        private const int Entries = 6;
        private readonly ulong _seed;
        private readonly GesVirtualClock _clock = new();
        private readonly GesLeases _leases;
        private readonly Dictionary<long, long?> _sessions = [];
        private readonly Dictionary<long, Held> _held = [];

        // What a reader of the store that only hears the changes holds.
        private readonly HashSet<long> _reader = [];
        private ulong _state;
        private long _last;
        private Held? _granted;
        private GesTransactionReason _answer;

        internal Model(ulong seed)
        {
            _seed = _state = seed;
            _leases = new GesLeases(Type, _clock, this, Limit);
            _leases.Attach(this);
        }

        private sealed record Held(long Session, long Idle, long Grace, long ActedAt);

        internal void Run(int steps)
        {
            for (var step = 0; step < steps; step++)
            {
                Step();
                Compare($"seed {_seed} step {step}");
            }
        }

        public GesLeaseDecision Decide(GesLeaseRequest request)
        {
            Assert.AreEqual(_held.TryGetValue(request.Entry.Id.AsInteger(), out var held) ? held.Session : null, request.Holder?.Session);
            Assert.AreNotEqual(request.Session, request.Holder?.Session);
            switch (Next(8))
            {
                case 0: _answer = GesTransactionReason.Leased; return GesLeaseDecision.Leased;
                case 1: _answer = GesTransactionReason.Refused; return GesLeaseDecision.Refuse();
                case 2: _answer = GesTransactionReason.Refused; throw new InvalidOperationException();
                case 3: _answer = GesTransactionReason.Refused; return GesLeaseDecision.Grant(GesValue.GesInteger(1));
                default:
                    var (idle, grace) = (Next(15_000_000) + 1, Next(8_000_000));
                    _answer = GesTransactionReason.None;
                    _granted = new Held(request.Session, Math.Min(idle, request.IdleMicroseconds), Math.Min(grace, 5_000_000), _clock.ElapsedMicroseconds);
                    return GesLeaseDecision.Grant(Record(request.Session.ToString(System.Globalization.CultureInfo.InvariantCulture)), idle, grace);
            }
        }

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            Assert.IsEmpty(changed);
            foreach (var entry in removed) Assert.IsTrue(_reader.Remove(entry.Id.AsInteger()));
            foreach (var entry in created) Assert.IsTrue(_reader.Add(entry.Id.AsInteger()));
        }

        private void Step()
        {
            var session = Next((int)_last + 2);
            var entry = Next(Entries);
            switch (Next(16))
            {
                case 0:
                    Assert.AreEqual(++_last, _leases.OpenSession());
                    _sessions.Add(_last, null);
                    break;
                case 1:
                    _leases.Suspend(session);
                    Expire();
                    if (_sessions.TryGetValue(session, out var suspended) && suspended is null) _sessions[session] = _clock.ElapsedMicroseconds;
                    break;
                case 2 or 3:
                    _leases.Resume(session);
                    Expire();
                    if (_sessions.ContainsKey(session)) _sessions[session] = null;
                    break;
                case 4:
                    if (Next(4) != 0) break;
                    _leases.Close(session);
                    Expire();
                    _sessions.Remove(session);
                    Drop((_, held) => held.Session == session);
                    break;
                case 5:
                    Expire();
                    Assert.AreEqual(_held.Remove(entry), _leases.Release(Entry(entry)));
                    break;
                case 6:
                    Expire();
                    Assert.AreEqual(Drop((_, held) => held.Session == session), _leases.ReleaseSession(session));
                    break;
                case 7:
                    _leases.Removed([Entry(entry), Entry((entry + 1) % Entries)]);
                    Expire();
                    Drop((id, _) => id == entry || id == (entry + 1) % Entries);
                    break;
                case 8 or 9 or 10:
                    _clock.Advance(Next(4_000_000));
                    if (Next(2) == 0) _leases.Advance();
                    break;
                default:
                    if (_sessions.ContainsKey(session)) Ask(session, entry);
                    break;
            }

            Expire();
        }

        private void Ask(long session, long entry)
        {
            Expire();
            var holder = _held.GetValueOrDefault(entry);
            var kind = Next(6);
            var idle = Next(20) + 1;
            var request = kind switch
            {
                0 => Remove(entry),
                1 or 2 => Set(entry, GesValue.GesTag("acted"), Next(2) == 0),
                3 => Set(entry, GesValue.GesInteger(idle, GesQuantityUnit.UnitSecond), Next(2) == 0),
                _ => Set(entry, default, Next(2) == 0)
            };
            (_granted, _answer) = (null, GesTransactionReason.None);
            var reason = _leases.Request(request, session).Reason;
            GesTransactionReason expected;
            if (kind == 0)
            {
                expected = GesTransactionReason.None;
                if (holder?.Session == session) _held.Remove(entry);
            }
            else if (kind is 1 or 2 && holder?.Session != session) expected = holder is null ? GesTransactionReason.IndexOutOfBounds : GesTransactionReason.Leased;
            else if (_sessions[session] is not null) expected = GesTransactionReason.Refused;
            else if (holder?.Session == session)
            {
                expected = GesTransactionReason.None;
                _held[entry] = holder with { ActedAt = _clock.ElapsedMicroseconds };
            }
            else if (_held.Values.Count(held => held.Session == session) >= Limit) expected = GesTransactionReason.OwnerLimit;
            else
            {
                expected = _answer;
                if (_granted is not null) _held[entry] = kind == 3 ? _granted with { Idle = Math.Min(_granted.Idle, idle * 1_000_000) } : _granted;
            }

            Assert.AreEqual(expected, reason);
        }

        private void Compare(string at)
        {
            foreach (var entry in Enumerable.Range(0, Entries))
            {
                var expected = _held.GetValueOrDefault(entry);
                var holder = _leases.Holder(Entry(entry));
                Assert.AreEqual(expected?.Session, holder?.Session, at);
                Assert.AreEqual(expected is not null && _sessions[expected.Session] is not null, holder?.Suspended ?? false, at);
                for (var session = 0L; session <= _last; session++)
                {
                    Assert.AreEqual(expected is null || expected.Session == session, _leases.MayChange(Entry(entry), session), at);
                    var request = new GesChangeRequest(1, 1, [new GesChangeOperation(GesChangeVerb.Remove, "Workflow", Entry(entry), null, 0, default)]);
                    Assert.HasCount(expected is null || expected.Session == session ? 0 : 1, _leases.Check(request, session), at);
                }
            }

            Assert.IsTrue(_reader.SetEquals(_held.Keys), at);
            Assert.AreEqual(_held.Count == 0 ? long.MaxValue : _held.Values.Min(Deadline), _leases.NextDeadline, at);
            foreach (var session in _sessions.Keys) Assert.IsLessThanOrEqualTo(Limit, _held.Values.Count(held => held.Session == session), at);
        }

        private void Expire() => Drop((_, held) => _clock.ElapsedMicroseconds >= Deadline(held));

        private long Deadline(Held held)
            => _sessions[held.Session] is { } suspended ? Math.Min(held.ActedAt + held.Idle, suspended + held.Grace) : held.ActedAt + held.Idle;

        private int Drop(Func<long, Held, bool> where)
        {
            var ended = _held.Where(pair => where(pair.Key, pair.Value)).Select(pair => pair.Key).ToArray();
            foreach (var entry in ended) _held.Remove(entry);
            return ended.Length;
        }

        private long Next(int bound)
        {
            _state = _state * 6364136223846793005 + 1442695040888963407;
            return (long)((_state >> 33) % (ulong)bound);
        }
    }
}
