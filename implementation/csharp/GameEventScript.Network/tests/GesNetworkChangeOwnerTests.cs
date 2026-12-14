// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// The two recipes of docs/guide/Network.md#an-owner-without-a-program: a server that owns its units without a Program
// decides the change requests of its clients with an owner host it pumps beside the server end, or with the public check
// it calls itself (specs/HostRuntime.md#change-checks).
[TestClass]
public sealed class GesNetworkChangeOwnerTests
{
    private const string Source = """
        schema :UnitState as { name: :Text max 32, health: :Number integer between 0 and 100 }
        handle @Unit of :UnitState with id :Text max 32 conflicts keep max 8
        wire schema :Tick as { v: :Number integer between 0 and 255 }

        network :Game as {
          server publishes :Tick latest
          server owns @Unit accepting changes from client
        }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse(Source);

    private static GesHandleType Unit => Set.HandleTypes.Single(type => type.Name == "Unit");

    private static GesHandle Scout => GesHandle.Create("Unit", GesValue.GesText("scout"));

    private static GesValue State(string name, long health) => GesValue.GesRecord("UnitState", ("name", GesValue.GesText(name)), ("health", GesValue.GesInteger(health)));

    // A client without a host sends a field write based on what it read.
    private static void SendHealth(GesNetworkPair pair, long transaction, long health, GesValue read)
        => pair.Client.Connection.ChangeRoute.Send(transaction, default, [new GesChangeOperation(GesChangeVerb.Set, "Unit", Scout, "health", 0, GesValue.GesInteger(health),
            GesChangeBase.Of(Unit, read, "health"))], false);

    [TestMethod]
    public void AnOwnerHostWithoutAProgramDecidesBesideTheServerEnd()
    {
        using var pair = GesNetworkPair.Synchronous(Set.Network("Game").Bind(), "t"u8);
        var units = new Units { [Scout] = State("Scout", 80) };
        // The recipe: a writable source commits, the store listener pushes the commits to subscribed clients.
        var host = GameEventScriptHost.CreateBuilder()
            .WithHandleSource(Unit, units)
            .WithStoreListener("Unit", pair.Server.StoreListener)
            .Build();
        host.Start();
        var server = new Requests();
        var client = new Requests();
        Pump(pair, host, server, client);
        pair.Server.Connection(0).Own(Unit, units, party: 1);

        SendHealth(pair, 1, 60, State("Scout", 80));
        Pump(pair, host, server, client);
        SendHealth(pair, 2, 40, State("Scout", 80));
        Pump(pair, host, server, client);

        CollectionAssert.AreEqual(new[] { "1 None", "2 Conflict 1" }, client.Answers);
        Assert.IsTrue(units[Scout].EqualsValue(State("Scout", 60)));
        Assert.AreEqual(1, units.Commits);

        void Pump(GesNetworkPair pair, GameEventScriptHost host, Requests server, Requests client)
        {
            pair.Client.Poll(ref client);
            pair.Server.Poll(ref server);
            foreach (var (index, request) in server.Taken())
                host.SubmitChangeRequest(request, pair.Server.Connection(index).ChangeAnswers);
            host.ExecuteFrame(10_000);
            pair.Server.Poll(ref server);
            pair.Client.Poll(ref client);
        }
    }

    [TestMethod]
    public void TheCheckDecidesWithoutAHost()
    {
        using var pair = GesNetworkPair.Synchronous(Set.Network("Game").Bind(), "t"u8);
        var units = new Units { [Scout] = State("Scout", 80) };
        var reader = new Owned(units);
        var server = new Requests();
        var client = new Requests();
        Pump();
        pair.Server.Connection(0).Own(Unit, units, party: 1);

        SendHealth(pair, 1, 60, State("Scout", 80));
        Pump();
        SendHealth(pair, 2, 40, State("Scout", 80));
        Pump();

        // The check neither parks nor keeps a log: the stale write is a plain conflict.
        CollectionAssert.AreEqual(new[] { "1 None", "2 Conflict 0" }, client.Answers);
        Assert.IsTrue(units[Scout].EqualsValue(State("Scout", 60)));

        void Pump()
        {
            pair.Client.Poll(ref client);
            pair.Server.Poll(ref server);
            foreach (var (index, request) in server.Taken())
            {
                // The recipe: rights first, then the check; the embedding applies an accepted proposal itself.
                var connection = pair.Server.Connection(index);
                var result = GesChangeCheck.Check(request, reader);
                if (!result.Accepted)
                {
                    connection.AnswerChange(request, result.Reason);
                    continue;
                }

                var changed = new List<GesHandle>();
                foreach (var change in result.Changes)
                {
                    units[change.Entry] = change.Proposed;
                    changed.Add(change.Entry);
                }

                pair.Server.StoreListener.StoreChanged("Unit", [], changed, []);
                connection.AnswerChange(request, GesTransactionReason.None);
            }

            pair.Server.Poll(ref server);
            pair.Client.Poll(ref client);
        }
    }

    // The server's own units: an authoritative resolver, and a writable source for the host.
    private sealed class Units : Dictionary<GesHandle, GesValue>, IGesHandleSource
    {
        internal int Commits { get; private set; }

        public GesHandleAuthority Authority => GesHandleAuthority.Authoritative;

        public void Resolve(GesHandleResolveCall call)
        {
            if (TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
            Commits++;
            foreach (var change in changes)
            {
                if (change.Kind == GesHandleChangeKind.Removed) Remove(change.Handle);
                else this[change.Handle] = change.State;
            }
        }
    }

    private sealed class Owned(Units units) : IGesChangeReader
    {
        public GesHandleType? HandleType(string typeName) => typeName == "Unit" ? Unit : null;

        public IGesHandleResolver Resolver(GesHandleType type) => units;
    }

    private sealed class Requests : IGesNetworkEndHandler
    {
        private readonly List<(int Client, GesChangeRequest Request)> _requests = [];

        internal List<string> Answers { get; } = [];

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeRequested) _requests.Add((networkEvent.Client, networkEvent.ChangeRequest!));
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeAnswered)
                Answers.Add($"{networkEvent.Transaction} {networkEvent.Reason}{(networkEvent.Reason == GesTransactionReason.Conflict ? " " + networkEvent.Conflicts : "")}");
        }

        internal List<(int Client, GesChangeRequest Request)> Taken()
        {
            var taken = _requests.ToList();
            _requests.Clear();
            return taken;
        }
    }
}
