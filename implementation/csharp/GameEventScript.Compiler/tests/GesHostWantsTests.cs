// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Compiler;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// GameEventScriptHost.Wants and HandlerRevision (specs/HostRuntime.md#message-semantics): the answers against Receive, invalid
// input, the equivalence of both overloads, the revision changes and the allocation-free query.
[TestClass]
public sealed class GesHostWantsTests
{
    private const string Filters = """
        module filters
        on Signal(value) matching #radio, #command { }
        on Signal(value) matching #radio without #blocked { }
        on Probe(value) matching #lidar | #ultrasonic, #front | #rear without #stale { }
        on Plain(value) { }
        """;

    [TestMethod]
    public void ScriptFiltersDecideTheAnswerAsDispatchDoes()
    {
        var host = Started(Filters);

        Assert.IsTrue(Wants(host, "Signal", "radio", "command"));
        Assert.IsTrue(Wants(host, "Signal", "radio"));
        Assert.IsFalse(Wants(host, "Signal", "radio", "blocked"));
        Assert.IsTrue(Wants(host, "Signal", "radio", "blocked", "command"));
        Assert.IsFalse(Wants(host, "Signal"));
        Assert.IsTrue(Wants(host, "Probe", "ultrasonic", "rear"));
        Assert.IsFalse(Wants(host, "Probe", "ultrasonic"));
        Assert.IsFalse(Wants(host, "Probe", "lidar", "front", "stale"));
        Assert.IsTrue(Wants(host, "Plain", "anything"));
        Assert.IsTrue(Wants(host, "Plain"));
        Assert.IsFalse(Wants(host, "Unknown"));

        // Every false answer is a refused Receive, also with the arguments the handlers expect.
        Assert.IsFalse(host.Receive(Message("Signal", "radio", "blocked")));
        Assert.IsFalse(host.Receive(Message("Probe", "ultrasonic")));
        Assert.IsTrue(host.Receive(Message("Signal", "radio")));
    }

    [TestMethod]
    public void ArgumentLabelsAreNotConsidered()
    {
        var host = Started(Filters);

        Assert.IsTrue(host.Wants("Plain"));
        Assert.IsFalse(host.Receive(GameEventScriptMessage.Create("Plain", [new GesMessageArgument("other", GesValue.GesInteger(1))])));
    }

    [TestMethod]
    public void NativeSubscriptionsCountUntilTheyAreRemoved()
    {
        var host = Started(null);
        var exact = host.Subscribe(GesMessageSignature.Create("Ping", ["value"]), new Sink(), ["radio"], ["muted"]);
        var byName = host.SubscribeMessageName("Pong", new Sink());

        Assert.IsTrue(host.Wants("Ping", ["#radio"]));
        Assert.IsFalse(host.Wants("Ping", ["#radio", "#muted"]));
        Assert.IsFalse(host.Wants("Ping"));
        Assert.IsTrue(host.Wants("Pong", ["anything"]));

        Assert.IsTrue(exact.Unsubscribe());
        Assert.IsTrue(byName.Unsubscribe());
        Assert.IsFalse(host.Wants("Ping", ["radio"]));
        Assert.IsFalse(host.Wants("Pong"));
    }

    [TestMethod]
    public void UndeliverableAppliesItsOwnFilters()
    {
        var filtered = Started("module fallback\non undeliverable as rejected matching #radio | #wire without #muted { }");
        Assert.IsTrue(Wants(filtered, "Anything", "radio"));
        Assert.IsFalse(Wants(filtered, "Anything", "radio", "muted"));
        Assert.IsFalse(Wants(filtered, "Anything"));
        Assert.IsFalse(filtered.Receive(Message("Anything", "radio", "muted")));
        Assert.IsTrue(filtered.Receive(Message("Anything", "wire")));

        var unfiltered = Started("module fallback\non undeliverable as rejected { }");
        Assert.IsTrue(Wants(unfiltered, "Anything", "muted"));
        Assert.IsTrue(unfiltered.Wants("Anything"));
    }

    [TestMethod]
    public void OnlyAReadyHostWantsMessages()
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(Compile(Filters));
        Assert.IsFalse(host.Wants("Plain"));
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.IsTrue(host.Wants("Plain"));
        host.Reset();
        Assert.IsFalse(host.Wants("Plain"));
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.IsTrue(host.Wants("Plain"));
    }

    [TestMethod]
    public void SystemEndpointsAndEmptyNamesAreNeverWanted()
    {
        var host = Started("module system\non initialization { }\non undeliverable as rejected { }");

        Assert.IsFalse(host.Wants("initialization"));
        Assert.IsFalse(host.Wants("undeliverable"));
        Assert.IsFalse(host.Wants(""));
        Assert.IsFalse(host.Wants("  \t"));
        Assert.IsTrue(host.Wants(" Other\t"));

        var initOnly = Started("module init\non initialization { }");
        Assert.IsFalse(initOnly.Wants("initialization"));
        Assert.IsFalse(initOnly.Wants("Anything"));
    }

    [TestMethod]
    public void MalformedInputThrowsAsMessageConstructionDoes()
    {
        var host = Started(Filters);

        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants(null!, GesMessageTags.Empty));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants("Plain", (GesMessageTags)null!));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("plain"));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Bad Name"));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Bad\uD800"));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Plain", ["Radio"]));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Plain", ["#\uDC00"]));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Plain", ["ok", "no tag"]));
        Assert.ThrowsExactly<ArgumentException>(() => GesMessageTags.Create("ok", "no tag"));

        // A not yet ready host checks its input as well.
        var loading = GameEventScriptHost.CreateBuilder().Build();
        Assert.ThrowsExactly<ArgumentException>(() => loading.Wants("Plain", ["Radio"]));
        Assert.ThrowsExactly<ArgumentException>(() => loading.Wants("plain"));

        // Skipped tags are no tags.
        Assert.IsTrue(host.Wants("Signal", ["  #radio ", null!, "", "#", " "]));
    }

    [TestMethod]
    public void BothOverloadsGiveTheSameAnswers()
    {
        var host = Started(Filters + "\non undeliverable as rejected matching #wire without #muted { }");
        string[][] sets = [[], ["radio"], ["radio", "command"], ["radio", "blocked"], ["lidar", "front"], ["ultrasonic", "rear", "stale"], ["wire"], ["wire", "muted"], ["other"]];
        foreach (var name in new[] { "Signal", "Probe", "Plain", "Unknown" })
        {
            foreach (var set in sets)
            {
                var expected = host.Wants(name, GesMessageTags.Create(set));
                Assert.AreEqual(expected, host.Wants(name, set), $"{name} {string.Join(",", set)}");
                Assert.AreEqual(expected, host.Wants(name, set.Select(tag => " #" + tag + "\t").ToArray()), $"{name} raw {string.Join(",", set)}");
                Assert.AreEqual(expected, host.Wants(name, (IReadOnlyList<string>)GesMessageTags.Create(set)));
                if (!expected) Assert.IsFalse(host.Receive(Message(name, set)), $"{name} {string.Join(",", set)}");
            }
        }
    }

    [TestMethod]
    public void PendingAndFailedLaterInitializationsChangeTheAnswer()
    {
        var host = GameEventScriptHost.CreateBuilder().WithRuntimeLimits(new GesRuntimeLimits { MaxQueuedMessages = 2 }).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var revision = host.HandlerRevision;
        var instance = host.Load(Compile("module late\non initialization { emit Late(); emit Late(); emit Late(); emit Late() }\non Late { }"));
        Assert.AreNotEqual(revision, host.HandlerRevision);
        Assert.IsNull(instance.StartResult);
        Assert.IsTrue(host.Wants("Late"));

        revision = host.HandlerRevision;
        host.RunToCompletion();
        Assert.AreEqual(GesStartState.RuntimeLimitReached, instance.StartResult!.Value.State);
        Assert.AreNotEqual(revision, host.HandlerRevision);
        Assert.IsFalse(host.Wants("Late"));
    }

    [TestMethod]
    public void TheRevisionChangesOnlyWithRegistrationsAndReadiness()
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        var revision = host.HandlerRevision;
        Assert.AreEqual(0L, revision);

        void Changed(Action action, bool expected)
        {
            var before = host.HandlerRevision;
            action();
            Assert.AreEqual(expected, before != host.HandlerRevision);
        }

        GesProgramInstance? initOnly = null;
        GesProgramInstance? filters = null;
        Changed(() => initOnly = host.Load(Compile("module init\non initialization { }")), true);
        Changed(() => filters = host.Load(Compile(Filters)), true);
        Changed(() => host.Start(), true);
        Changed(() => host.Start(), false);
        GesSubscription? subscription = null;
        Changed(() => subscription = host.SubscribeMessageName("Plain", new Sink()), true);
        Changed(() => host.Receive(Message("Plain")), false);
        Changed(() => host.RunToCompletion(), false);
        Changed(() => host.Wants("Plain"), false);
        Changed(() => subscription!.Unsubscribe(), true);
        Changed(() => subscription!.Unsubscribe(), false);
        Changed(() => initOnly!.Detach(), true);
        Changed(() => filters!.Detach(), true);
        Changed(() => filters!.Detach(), false);
        Changed(() => host.Reset(), true);
    }

    [TestMethod]
    public void ADetachedInstanceStillRunsItsCapturedDeliveryWhileItIsNoLongerWanted()
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        var instance = host.Load(Compile("module detach\non Plain(value) { emit Ran(value: value) }"));
        var ran = new Sink();
        host.Subscribe(GesMessageSignature.Create("Ran", ["value"]), ran);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.IsTrue(host.Receive(Message("Plain")));
        Assert.IsTrue(instance.Detach());

        Assert.IsFalse(host.Wants("Plain"));
        host.RunToCompletion();
        Assert.AreEqual(1, ran.Count);
    }

    [TestMethod]
    public void AFailedStartWantsNothing()
    {
        var host = GameEventScriptHost.CreateBuilder().WithRuntimeLimits(new GesRuntimeLimits { MaxQueuedMessages = 2 }).Build();
        host.Load(Compile("module late\non initialization { emit Late(); emit Late(); emit Late(); emit Late() }\non Late { }"));
        var revision = host.HandlerRevision;
        Assert.AreEqual(GesStartState.RuntimeLimitReached, host.Start().State);
        Assert.AreNotEqual(revision, host.HandlerRevision);
        Assert.IsFalse(host.Wants("Late"));
    }

    // A normalized name with checked or raw tags allocates nothing once the index is built, hit or miss.
    [TestMethod]
    [TestCategory("Allocation")]
    public void WantsDoesNotAllocate()
    {
        var host = Started(Filters + "\non undeliverable as rejected matching #wire without #muted { }");
        var checkedTags = GesMessageTags.Create("radio", "command");
        var missTags = GesMessageTags.Create("radio", "blocked");
        string[] rawTags = ["#radio", "command"];
        string[] rawMiss = ["#lidar", " front ", "#stale"];
        var answers = 0;

        void Ask()
        {
            for (var round = 0; round < 1_000; round++)
            {
                if (host.Wants("Signal", checkedTags)) answers++;
                if (host.Wants("Signal", missTags)) answers++;
                if (host.Wants("Signal", rawTags)) answers++;
                if (host.Wants("Probe", rawMiss)) answers++;
                if (host.Wants("Unknown", GesMessageTags.Empty)) answers++;
                if (host.Wants("Plain")) answers++;
            }
        }

        Ask();
        answers = 0;
        var bytes = AllocationMeasurement.MeasureBytes(Ask);
        Assert.AreEqual(0L, bytes);
        Assert.AreEqual(3_000, answers);
    }

    private static bool Wants(GameEventScriptHost host, string name, params string[] tags)
    {
        var answer = host.Wants(name, GesMessageTags.Create(tags));
        Assert.AreEqual(answer, host.Wants(name, tags));
        return answer;
    }

    private static GameEventScriptMessage Message(string name, params string[] tags)
        => GameEventScriptMessage.Create(name, [new GesMessageArgument("value", GesValue.GesInteger(1))], tags);

    private static GameEventScriptProgram Compile(string source) => new GesProgramBuilder().AddScript(source).Compile();

    private static GameEventScriptHost Started(string? source)
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        if (source is not null) host.Load(Compile(source));
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    private sealed class Sink : IGesNativeMessageHandler
    {
        public int Count { get; private set; }

        public void Handle(GameEventScriptMessage message, GesContext context) => Count++;
    }
}
