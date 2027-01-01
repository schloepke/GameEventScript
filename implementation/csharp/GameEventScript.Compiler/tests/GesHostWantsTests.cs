// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Runtime.CompilerServices;
using GameEventScript.Api;
using GameEventScript.Compiler;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// GameEventScriptHost.Wants and HandlerRevision (specs/HostRuntime.md#message-semantics): input normalization and invalid
// input, the equivalence of both overloads and the allocation-free query. The answers and the revision changes themselves
// belong to the conformance suite runtime/host-wants.md.
[TestClass]
public sealed class GesHostWantsTests
{
    private const string Filters = """
        module filters
        on Signal(value) matching #radio, #command { }
        on Signal(value) matching #radio without #blocked { }
        on Probe(value) matching #lidar | #ultrasonic, #front | #rear without #stale { }
        on Plain(value) { }
        on Long(value) matching #contactstatetracked { }
        """;

    [TestMethod]
    public void NamesAreNormalizedAsMessageConstructionDoes()
    {
        var host = Started("module system\non Other { }");

        Assert.IsFalse(host.Wants(""));
        Assert.IsFalse(host.Wants("  \t"));
        Assert.IsTrue(host.Wants(" Other\t"));
        Assert.IsTrue(host.Wants("Other", ["  #radio ", null!, "", "#", " "]));
        Assert.AreEqual(0L, GameEventScriptHost.CreateBuilder().Build().HandlerRevision);
    }

    [TestMethod]
    public void MalformedInputThrowsAsMessageConstructionDoes()
    {
        var host = Started(Filters);

        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants(null!, GesMessageTags.Empty));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants("Plain", (GesMessageTags)null!));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("plain"));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("plain", new GesTagName("radio")));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.Wants(null!, new GesTagName("radio")));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Bad Name"));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Bad\uD800"));
        Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Plain", ["Radio"]));
        Assert.AreEqual("tags", Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Plain", ["ok", "no tag"])).ParamName);
        Assert.AreEqual("tags", Assert.ThrowsExactly<ArgumentException>(() => host.Wants("Plain", ["#\uDC00"])).ParamName);
        Assert.ThrowsExactly<ArgumentException>(() => GesMessageTags.Create("ok", "no tag"));

        // A not yet ready host checks its input as well.
        var loading = GameEventScriptHost.CreateBuilder().Build();
        Assert.ThrowsExactly<ArgumentException>(() => loading.Wants("Plain", ["Radio"]));
        Assert.ThrowsExactly<ArgumentException>(() => loading.Wants("plain"));
    }

    [TestMethod]
    public void BothOverloadsGiveTheSameAnswers()
    {
        var host = Started(Filters + "\non undeliverable as rejected matching #wire without #muted { }");
        string[][] sets = [[], ["radio"], ["radio", "command"], ["radio", "blocked"], ["lidar", "front"], ["ultrasonic", "rear", "stale"], ["wire"], ["wire", "muted"], ["other"], ["contactstatetracked"], ["contactstatetracker"]];
        foreach (var name in new[] { "Signal", "Probe", "Plain", "Long", "Unknown" })
        {
            foreach (var set in sets)
            {
                var expected = host.Wants(name, GesMessageTags.Create(set));
                Assert.AreEqual(expected, host.Wants(name, set), $"{name} {string.Join(",", set)}");
                Assert.AreEqual(expected, host.Wants(name, set.Select(tag => " #" + tag + "\t").ToArray()), $"{name} raw {string.Join(",", set)}");
                Assert.AreEqual(expected, host.Wants(name, (IReadOnlyList<string>)GesMessageTags.Create(set)));
                if (set.Length == 1) Assert.AreEqual(expected, host.Wants(name, new GesTagName(set[0])), $"{name} name {set[0]}");
                if (!expected) Assert.IsFalse(host.Receive(Message(name, set)), $"{name} {string.Join(",", set)}");
            }
        }
    }

    // A normalized name with checked or raw tags allocates nothing once the index is built, hit or miss.
    [TestMethod]
    [TestCategory("Allocation")]
    public void WantsDoesNotAllocate()
    {
        var host = Started(Filters + "\non undeliverable as rejected matching #wire without #muted { }");
        var checkedTags = GesMessageTags.Create("radio", "command");
        var missTags = GesMessageTags.Create("radio", "blocked");
        var radio = new GesTagName("radio");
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
                if (host.Wants("Signal", radio)) answers++;
                if (host.Wants("Unknown", GesMessageTags.Empty)) answers++;
                if (host.Wants("Plain")) answers++;
            }
        }

        Ask();
        answers = 0;
        var bytes = AllocationMeasurement.MeasureBytes(Ask);
        Assert.AreEqual(0L, bytes);
        Assert.AreEqual(4_000, answers);
    }

    [TestMethod]
    public void AnUnsubscribedHandlerIsNotKeptByTheIndex()
    {
        var host = Started(null);
        var unsubscribed = SubscribeAndAsk(host, out var subscription);
        Assert.IsTrue(subscription.Unsubscribe());
        AssertCollected(unsubscribed);

        // A host that is not ready answers false without rebuilding the index.
        var reset = SubscribeAndAsk(host, out subscription);
        host.Reset();
        Assert.IsTrue(subscription.Unsubscribe());
        AssertCollected(reset);
    }

    // Subscribes a native handler with a tag filter and asks Wants, which indexes the filter.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference SubscribeAndAsk(GameEventScriptHost host, out GesSubscription subscription)
    {
        var handler = new IgnoringHandler();
        subscription = host.Subscribe(GesMessageSignature.Create("Signal", ["value"]), handler, ["radio"]);
        Assert.IsTrue(host.Wants("Signal", ["radio"]));
        return new WeakReference(handler);
    }

    private static void AssertCollected(WeakReference reference)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.IsFalse(reference.IsAlive);
    }

    private sealed class IgnoringHandler : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) { }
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
}
