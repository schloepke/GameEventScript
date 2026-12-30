// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// A network over a host's own storage (specs/HostRuntime.md#reading-the-storage): an owner host with a `.ges` handler and
// no native source serves two clients through its storage resolvers, decides a client's change request and pushes a block
// that changes two stored types to both, each end hearing the commit through a store listener of its own. Mirrors the Swift
// tests (NetworkOwnStorageTests).
[TestClass]
public sealed class GesNetworkOwnStorageTests
{
    private const string Source = """
        schema :Workflow as { name: :Text max 16, steps: :Number integer between 0 and 99 default 0 }
        schema :Profile as { label: :Text max 16 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by revision
        handle @Profile of :Profile with id :Number integer between 0 and 99
        wire schema :Tick as { v: :Number integer between 0 and 255 }
        network :Desk as {
          server publishes :Tick latest
          server owns @Workflow accepting changes from client
          server owns @Profile
        }
        """;

    private const string Script = """
        module desk
        on Promote(flow as @Workflow, who as @Profile) {
          transaction {
            add 1 to flow.steps
            set who.label to 'lead'
          }
        }
        export function promote(_ flow as @Workflow, who as @Profile, keep) {
          transaction { add 1 to flow.steps }
          transaction { add 1 to flow.steps; set who.label to 'boss' }
          transaction { set flow.steps to 'x' }
          if not keep { fail #no }
          return flow.steps
        }
        """;

    [TestMethod]
    public void AHostServesItsOwnStorageToTwoClients()
    {
        var set = GesSchemaSet.Parse(Source);
        var workflow = set.HandleType("Workflow");
        var profile = set.HandleType("Profile");
        using var first = GesNetworkPair.Synchronous(set.Network("Desk").Bind(), "a"u8);
        using var second = GesNetworkPair.Synchronous(set.Network("Desk").Bind(), "b"u8);
        GesNetworkPair[] pairs = [first, second];
        var builder = GameEventScriptHost.CreateBuilder().WithHandleStorage(workflow).WithHandleStorage(profile);
        foreach (var pair in pairs) builder.WithStoreListener("Workflow", pair.Server.StoreListener).WithStoreListener("Profile", pair.Server.StoreListener);
        var host = builder.Build();
        var instance = host.Load(new GesProgramBuilder().ImportHandles(set, GesHandleAccess.Writable, "Workflow", "Profile").AddScript(Script).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.IsTrue(host.LoadStores(":Store(@Workflow, @Profile)\n@Workflow {\n  1: [name: 'plan']\n}\n@Profile {\n  7: [label: 'ann']\n}\n").IsCommitted);

        var servers = new Servers(host);
        var clients = new Clients();
        Poll();
        foreach (var pair in pairs)
        {
            pair.Server.Connection(0).Own(workflow, host.StorageResolver(workflow), party: 1, host);
            pair.Server.Connection(0).Own(profile, host.StorageResolver(profile), party: 1, host);
            Assert.IsTrue(pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Workflow")));
            Assert.IsTrue(pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Profile")));
        }

        Poll();
        foreach (var pair in pairs) Assert.AreEqual("1 plan 0, 7 ann", Cache(pair));

        // The first client renames the workflow; the host decides the request and both clients see it.
        var flow = GesHandle.Create("Workflow", GesValue.GesInteger(1));
        first.Client.Connection.ChangeRoute.Send(1, default, [new GesChangeOperation(GesChangeVerb.Set, "Workflow", flow, "name", GesValue.GesText("renamed"))], false);
        Poll();
        CollectionAssert.AreEqual(new[] { "1 None" }, clients.Answers);
        foreach (var pair in pairs) Assert.AreEqual("1 renamed 0, 7 ann", Cache(pair));

        // A block of the host's script changes both types in one commit.
        host.Receive(GameEventScriptMessage.Create("Promote",
            [new("flow", GesValue.GesHandle(flow)), new("who", GesValue.GesHandle(GesHandle.Create("Profile", GesValue.GesInteger(7))))]));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
        Poll();
        foreach (var pair in pairs) Assert.AreEqual("1 renamed 1, 7 lead", Cache(pair));
        Assert.AreEqual(3L, host.StoredState(flow)!.Value.Handle.Version.AsInteger());

        // The blocks of a function call are one commit and reach each client as one update; an undone call reaches nobody.
        clients.Updates.Clear();
        var promote = instance.PrepareFunction("promote", ["_", "who", "keep"]);
        var who = GesValue.GesHandle(GesHandle.Create("Profile", GesValue.GesInteger(7)));
        Assert.AreEqual(GesFunctionStatus.Failed, promote.Call(GesValue.GesHandle(flow), who, GesValue.GesBoolean(false)).Status);
        Poll();
        Assert.IsEmpty(clients.Updates);
        Assert.AreEqual(3L, promote.Call(GesValue.GesHandle(flow), who, GesValue.GesBoolean(true)).Value.AsInteger());
        Poll();
        foreach (var pair in pairs) Assert.AreEqual("1 renamed 3, 7 boss", Cache(pair));
        clients.Updates.Sort(StringComparer.Ordinal);
        CollectionAssert.AreEqual(new[] { "@Profile:7", "@Profile:7", "@Workflow:1", "@Workflow:1" }, clients.Updates);
        Assert.AreEqual(4L, host.StoredState(flow)!.Value.Handle.Version.AsInteger());

        string Cache(GesNetworkPair pair)
        {
            var flows = pair.Client.Connection.Store(workflow).Entries.Select(held => $"{held.Id} {held.Value.AsMap()!.Get("name")!.Value.AsText()} {held.Value.AsMap()!.Get("steps")!.Value.AsInteger()}");
            var people = pair.Client.Connection.Store(profile).Entries.Select(held => $"{held.Id} {held.Value.AsMap()!.Get("label")!.Value.AsText()}");
            return string.Join(", ", flows.Concat(people));
        }

        void Poll()
        {
            for (var round = 0; round < 6; round++)
                foreach (var pair in pairs)
                {
                    pair.Client.Poll(ref clients);
                    servers.End = pair.Server;
                    pair.Server.Poll(ref servers);
                    host.ExecuteFrame(10_000);
                }
        }
    }

    // Decides the change requests of each end in the owner host.
    private sealed class Servers(GameEventScriptHost host) : IGesNetworkEndHandler
    {
        internal GesNetworkServerEnd? End { get; set; }

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeRequested)
                host.SubmitChangeRequest(networkEvent.ChangeRequest!, End!.Connection(networkEvent.Client).ChangeAnswers);
        }
    }

    private sealed class Clients : IGesNetworkEndHandler
    {
        internal List<string> Answers { get; } = [];

        internal List<string> Updates { get; } = [];

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeAnswered) Answers.Add($"{networkEvent.Transaction} {networkEvent.Reason}");
            if (networkEvent.Kind == GesNetworkEndEventKind.StoreUpdated) Updates.Add(string.Join(",", networkEvent.Changed));
        }
    }
}
