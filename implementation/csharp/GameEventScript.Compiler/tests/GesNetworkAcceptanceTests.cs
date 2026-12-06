// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// A receiving connection reports an accepted subscription to its receiving host only once the embedding has taken the
// events received before it, and drops it when the subscription ended in the meantime (specs/Network.md#store-subscriptions);
// the Markdown network transport has no script host to observe the filtered watches.
[TestClass]
public sealed class GesNetworkAcceptanceTests
{
    private const string Source = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, twice: :Number computed by strength * 2 }
        projection :Strong of :Contact as { label, strength } where strength > 50
        handle @Target of :Contact with id :Number integer between 0 and 65535
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Game as {
          server sends :Note reliable
          server owns @Target
        }
        """;

    private const string Script = """
        module main
        on Go {
          subscribe @Target
          emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
          emit on every removal of @Target(:Strong) as left named 'leave' Left(target: left)
          emit on every change of @Target(:Strong) as changed named 'change' Changed(target: changed)
        }
        on One(target as @Target) { subscribe target }
        on Watch(target as @Target(:Strong)) { emit on every removal of target named 'gone' Out(value: 'gone') }
        on Entered(target as @Target(:Strong) resolved) { emit Out(value: 'enter ' + target.label) }
        on Left(target as @Target(:Strong)) { emit Out(value: 'leave') }
        on Changed(target as @Target(:Strong) resolved) { emit Out(value: 'change ' + target.label) }
        on Probe(target as @Target) { emit Out(value: 'twice ' + (target.twice as :Text)) }
        """;

    private static readonly GesNetworkOptions Plain = new() { ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    [TestMethod]
    public void AnAcceptanceWaitsBehindTheEventsReceivedBeforeIt()
    {
        var (loop, host, seen, objects) = Start();
        var now = 0L;
        Send(host, "Go");
        Settle(loop, ref now);
        Take(loop, host, ref now);
        Send(host, "Watch", 5);
        Assert.IsEmpty(seen, "The acceptance takes the initial state's members without firing.");

        // The owner moves the watched entry out of the filter, then an entry subscription of it arrives: the receiver gets
        // the push, the initial state and the accepted answer before the embedding takes the push's event. Taking the
        // entry watch's membership from the cache, which already holds the new state, before the change is reported
        // would swallow its leaving.
        objects.States[Target(5)] = Contact("Gamma", 10);
        loop.Server.StoreListener.StoreChanged("Target", [], [Target(5)], []);
        Settle(loop, ref now);
        Send(host, "One", 5);
        Settle(loop, ref now);
        Take(loop, host, ref now);
        CollectionAssert.AreEquivalent(new[] { "leave", "gone" }, seen, string.Join("|", seen));
    }

    // The cache keeps an entry's stored fields, so that its answer checks like the owner's, and the receiving host adds the
    // computed fields (specs/HostRuntime.md#resolvers).
    [TestMethod]
    public void AComputedFieldReadsThroughTheCache()
    {
        var (loop, host, seen, _) = Start();
        var now = 0L;
        Send(host, "Go");
        Settle(loop, ref now);
        Take(loop, host, ref now);
        Send(host, "Probe", 4);
        Take(loop, host, ref now);
        CollectionAssert.AreEqual(new[] { "twice 160" }, seen, string.Join("|", seen));
    }

    [TestMethod]
    public void AnAcceptanceOfASubscriptionEndedMeanwhileIsDropped()
    {
        var (loop, host, seen, _) = Start();
        var now = 0L;

        // The accepted answer waits behind its initial state when the embedding ends the subscription at the route.
        Send(host, "Go");
        Settle(loop, ref now);
        loop.Client.ChangeRoute.Unsubscribe(GesSubscriptionTarget.ForStore("Target"));
        Take(loop, host, ref now);
        Assert.IsEmpty(seen);

        // Without the acceptance the filtered view has no members, so the reported entry enters it.
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(4))]);
        Take(loop, host, ref now);
        CollectionAssert.AreEqual(new[] { "enter Beta" }, seen);
    }

    private static (GesNetworkSimulator Loop, GameEventScriptHost Host, List<string> Seen, Objects Objects) Start()
    {
        var set = GesSchemaSet.Parse(Source);
        var type = set.HandleTypes.Single(handle => handle.Name == "Target");
        var loop = Connected(set.Network("Game").Bind());
        var objects = new Objects();
        objects.States[Target(4)] = Contact("Beta", 80);
        objects.States[Target(5)] = Contact("Gamma", 60);
        loop.Server.Own(type, objects);

        var seen = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(type, loop.Client.Resolver(type)).WithChangeRoute(type, loop.Client.ChangeRoute).WithRuntimeObserver(new Errors(seen)).Build();
        host.Load(new GesProgramBuilder().WithHandleTypes(set.HandleTypes, GesHandleAccess.Cached).AddScript(Script).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        loop.Client.ReceivingHost = host;
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        return (loop, host, seen, objects);
    }

    private static GesNetworkSimulator Connected(GesBoundNetwork network)
    {
        var client = GesNetworkConnection.CreateClient(network, "t"u8, 0, Plain);
        var server = GesNetworkConnection.CreateServer(network, 0, Plain);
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

    // The embedding pumps, then takes the connection's events in order, reports each store update's changes and pumps again,
    // until a paused read has its answer.
    private static void Take(GesNetworkSimulator loop, GameEventScriptHost host, ref long now)
    {
        for (var round = 0; round < 4; round++)
        {
            host.RunToCompletion();
            for (var next = loop.Client.NextEvent(); next.Kind != GesNetworkEventKind.None; next = loop.Client.NextEvent())
            {
                Assert.AreNotEqual(GesNetworkEventKind.Closed, next.Kind);
                if (next.Kind == GesNetworkEventKind.StoreUpdated) host.ReportChanges(next.Changes);
            }

            host.RunToCompletion();
            Settle(loop, ref now);
        }
    }

    private static void Send(GameEventScriptHost host, string name, params long[] targets)
    {
        var arguments = targets.Select(target => new GesMessageArgument("target", GesValue.GesHandle(Target(target)))).ToArray();
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(name, arguments)));
        host.RunToCompletion();
    }

    private static GesHandle Target(long id) => GesHandle.Create("Target", GesValue.GesInteger(id));

    private static GesValue Contact(string label, long strength) => GesValue.GesRecord("Contact", ("label", GesValue.GesText(label)), ("strength", GesValue.GesInteger(strength)));

    private sealed class Objects : IGesHandleResolver
    {
        public Dictionary<GesHandle, GesValue> States { get; } = [];

        public void Resolve(GesHandleResolveCall call)
        {
            if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];
    }

    // A runtime error lands among the seen messages, so that no expectation passes over it.
    private sealed class Errors(List<string> seen) : IGesRuntimeObserver
    {
        public void RuntimeError(GesDiagnostic diagnostic) => seen.Add("error " + diagnostic.Code);
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }
}
