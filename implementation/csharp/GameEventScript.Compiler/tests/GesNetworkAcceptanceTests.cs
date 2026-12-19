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

    private const string Views = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        projection :Named of :Contact as { label }
        projection :Short of :Named as { label }
        projection :Strong of :Contact as { label, strength } where strength > 50
        handle @Target of :Contact with id :Number integer between 0 and 65535
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Game as {
          server sends :Note reliable
          server owns @Target {
            as :Named accepting changes from client
            as :Strong
          }
          client subscribes @Target(:Strong)
        }
        """;

    private const string ViewScript = """
        module main
        on Go {
          let early be emit on change of @Target(:Named) Changed(target: nothing)
          let strong be emit on every change of @Target(:Strong) as entry named 'strong' StrongChanged(target: entry)
          let left be emit on every removal of @Target(:Strong) as entry named 'left' Left(target: entry)
          let named be subscribe @Target(:Named)
          let unlisted be subscribe @Target(:Short)
          let unnamed be subscribe @Target
          let short be emit on every change of @Target(:Short) as entry named 'short' Changed(target: entry)
          emit Out(value: [early, strong, left, named, unlisted, unnamed, short] as :Text)
        }
        on Count { emit Out(value: [@Target(:Named)[:count], @Target(:Short)[:count], @Target(:Strong)[:count], @Target[:count] default -1] as :Text) }
        on Changed(target as @Target(:Short)) { emit Out(value: 'short ' + target.label) }
        on StrongChanged(target as @Target(:Strong)) { emit Out(value: 'strong ' + (target.strength as :Text)) }
        on Left(target) { emit Out(value: 'left') }
        on Rename(target as @Target(:Named)) { transaction { set target.label to 'Omega' } }
        on Shorten(target as @Target(:Short)) {
          let t be transaction { set target.label to 'Omega' }
          emit Out(value: t.reason as :Text)
        }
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
    // computed fields (specs/HostRuntime.md#handles).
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

    // Two views of one type on one script host (specs/HostRuntime.md#several-views): each is subscribed, watched, listed and
    // changed for itself, :Strong by the network's static subscription. A handle through :Short, which is not listed, reads
    // :Named, but neither subscribes nor changes through it.
    [TestMethod]
    public void ScriptsOfAClientHostReadSubscribeAndChangeEachView()
    {
        var (loop, host, seen, objects) = Start(Views, ViewScript, GesHandleAccess.AcceptsChanges);
        var now = 0L;
        Send(host, "Go");
        Settle(loop, ref now);
        Take(loop, host, ref now);
        CollectionAssert.AreEqual(new[] { "refused @Target(:Short) NotShared", "refused @Target NotShared", "[false, true, true, true, false, false, true]" }, seen, string.Join("|", seen));
        seen.Clear();
        Send(host, "Count");
        CollectionAssert.AreEqual(new[] { "[2, 2, 2, -1]" }, seen, string.Join("|", seen));
        seen.Clear();

        // A change that only :Strong shows, then one that takes the entry out of :Strong and renames it in :Named.
        objects.States[Target(4)] = Contact("Beta", 90);
        loop.Server.StoreListener.StoreChanged("Target", [], [Target(4)], []);
        Settle(loop, ref now);
        Take(loop, host, ref now);
        objects.States[Target(5)] = Contact("Delta", 10);
        loop.Server.StoreListener.StoreChanged("Target", [], [Target(5)], []);
        Settle(loop, ref now);
        Take(loop, host, ref now);
        CollectionAssert.AreEquivalent(new[] { "strong 90", "short Delta", "left" }, seen, string.Join("|", seen));
        seen.Clear();
        Send(host, "Count");
        CollectionAssert.AreEqual(new[] { "[2, 2, 1, -1]" }, seen, string.Join("|", seen));
        seen.Clear();

        Send(host, "Rename", 5);
        Send(host, "Shorten", 5);
        CollectionAssert.AreEqual(new[] { "#unreachable" }, seen, string.Join("|", seen));
        Settle(loop, ref now);
        var requests = new List<GesChangeRequest>();
        for (var next = loop.Server.NextEvent(); next.Kind != GesNetworkEventKind.None; next = loop.Server.NextEvent())
            if (next.Kind == GesNetworkEventKind.ChangeRequested) requests.Add(next.ChangeRequest!);
        Assert.HasCount(1, requests);
        Assert.AreEqual("Named", requests[0].Operations[0].Projection);
        Assert.AreEqual("label", requests[0].Operations[0].Field);
    }

    private static (GesNetworkSimulator Loop, GameEventScriptHost Host, List<string> Seen, Objects Objects) Start(
        string source = Source, string script = Script, GesHandleAccess access = GesHandleAccess.Cached)
    {
        var set = GesSchemaSet.Parse(source);
        var type = set.HandleTypes.Single(handle => handle.Name == "Target");
        var loop = Connected(set.Network("Game").Bind());
        var objects = new Objects();
        objects.States[Target(4)] = Contact("Beta", 80);
        objects.States[Target(5)] = Contact("Gamma", 60);
        loop.Server.Own(type, objects, 1);

        var seen = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(type, loop.Client.Resolver(type)).WithChangeRoute(type, loop.Client.ChangeRoute).WithRuntimeObserver(new Errors(seen)).Build();
        host.Load(new GesProgramBuilder().WithHandleTypes(set.HandleTypes, access).AddScript(script).Compile());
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

        public void SubscriptionRefused(GesSubscriptionTarget target, GesSubscriptionRefusal reason) => seen.Add($"refused {target} {reason}");
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }
}
