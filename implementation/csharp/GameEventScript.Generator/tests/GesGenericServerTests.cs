// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;
using SensedModel = GameEventScript.Tests.Generator.Sensed.Model;
using SetsModel = GameEventScript.Tests.Generator.Sets.Model;

namespace GameEventScript.Tests.Generator;

// The generic server of docs/guide/Network.md#11-generic-servers: a registry of command handlers over the models' readers, the
// session steps, a party and the stores, over two networks it knows nothing about (specs/Network.md#decoded-messages). It
// uses no generated wire code. Mirrors the Swift tests (GenericServerTests).
[TestClass]
public sealed class GesGenericServerTests
{
    // The wire form of the messages of sensed.gess, whose model has no bounds.
    private const string Scan = """
        tags :SensorFamily as (#proximity, #radar, #passive, #field)
        handle @Target with id :Number integer between 0 and 2_147_483_647
        schema :SensorContact as {
          family: :SensorFamily
          class: :Tag(#ultrasonic, #lidar, #search, #tracking)
          part: :Text max 32
          time: :Quantity(s)
          bearing: :Quantity(°)
          kind: :Tag max 16
          strength: :Number
          tracked: :Boolean
          change: :Tag(#entered, #left, #moved) optional
          range: :Quantity(m) optional
          position: :Point(m) optional
          elevation: :Quantity(°) optional
          level: :Quantity(dB) optional
          revision: :Number integer optional
          label: :Text max 32 optional
          target: @Target optional
        }
        message Sensed(part: :Text max 32, contact: :SensorContact)
        wire messages SensedEvents as (Sensed)

        schema :TrackState as { name: :Text max 16, open: :Boolean }
        handle @Track of :TrackState with id :Number integer between 0 and 99

        network :Scan as {
          party operator: :Boolean
          client sends SensedEvents reliable
          server owns @Track accepting changes from client visible where open or party.operator
        }
        """;

    // Beside sets.gess: the route carries a set with parameters, whose message is the envelope.
    private const string Fleet = """
        schema :HangarState as { name: :Text max 16, open: :Boolean }
        handle @Hangar of :HangarState with id :Number integer between 0 and 99

        network :Fleet as {
          party rank: :Number integer between 0 and 9
          client sends DroneCommands reliable
          server owns @Hangar accepting changes from client visible where open or party.rank > 5
        }
        """;

    // The library: what it serves is registered, the network and the accounts come from the application.
    private sealed class GenericServer(GesNetworkServerEnd end, Func<string, GesValue?> account) : IGesNetworkValueHandler
    {
        private readonly Dictionary<string, Action<GameEventScriptMessage, int>> _commands = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (GesHandleType Type, IGesHandleResolver Source, GameEventScriptHost Host)> _parts = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _users = [];

        internal List<string> Log { get; } = [];

        internal void On<TModel>(GesMessageModelReader<TModel> reader, Action<TModel, int> handle)
            where TModel : IGesMessageModel
            => _commands.Add(reader.MessageName, (message, client) => handle(reader.Read(message), client));

        internal void Own(GesHandleType type, IGesHandleResolver source, GameEventScriptHost host) => _parts.Add(type.Name, (type, source, host));

        internal void Poll()
        {
            var handler = this;
            end.PollValues(ref handler);
        }

        public void Handle(GesNetworkEndEvent networkEvent, GesValue value)
        {
            var client = networkEvent.Client;
            switch (networkEvent.Kind)
            {
                case GesNetworkEndEventKind.Connecting:
                    var user = Encoding.UTF8.GetString(networkEvent.Payload);
                    if (account(user) is null) end.Refuse(client, "unknown user");
                    else if (networkEvent.Previous >= 0 && _users.GetValueOrDefault(networkEvent.Previous) == user) end.Resume(client, networkEvent.Previous);
                    else _users[client] = user;
                    break;
                case GesNetworkEndEventKind.ClientConnected:
                    end.SetParty(client, account(_users[client])!.Value);
                    foreach (var (type, source, host) in _parts.Values) end.Connection(client).Own(type, source, party: client + 1, host);
                    Log.Add($"connected {client} {_users[client]}");
                    break;
                case GesNetworkEndEventKind.ClientSuspended:
                    Log.Add($"suspended {client}");
                    break;
                case GesNetworkEndEventKind.ClientResumed:
                    Log.Add($"resumed {client}");
                    break;
                case GesNetworkEndEventKind.ClientDisconnected:
                    _users.Remove(client);
                    Log.Add($"disconnected {client} {networkEvent.Detail}");
                    break;
                case GesNetworkEndEventKind.Message when value.Message is { } message && _commands.TryGetValue(message.Name, out var command):
                    command(message, client);
                    break;
                case GesNetworkEndEventKind.ChangeRequested:
                    // The route counts views, so the operation's type finds the part.
                    var request = networkEvent.ChangeRequest!;
                    if (_parts.TryGetValue(request.Operations[0].TypeName, out var part))
                        part.Host.SubmitChangeRequest(request, end.Connection(client).ChangeAnswers);
                    break;
            }
        }
    }

    [TestMethod]
    public void OneServerServesANetworkWhoseModelsHoldAbsentOptionalFields()
    {
        var set = GesSchemaSet.Parse(Scan);
        // The second contact lacks half of its optional fields, the first one others.
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
            Serve(set, "Scan", "Track", SensedModel.Sensed.ModelReader, new SensedModel.Sensed("nose", contact),
                GesValue.GesMap(("operator", GesValue.GesBoolean(false))), GesValue.GesMap(("operator", GesValue.GesBoolean(true))));
    }

    [TestMethod]
    public void TheSameServerServesANetworkOfASetWithParameters()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "sets.gess");
        var set = GesSchemaSet.Parse(new GesSchemaSource("sets.gess", File.ReadAllText(fixture)), new GesSchemaSource("fleet.gess", Fleet));
        var move = new SetsModel.MoveTo(new GesPoint(1.5, -2, 3), "north", fast: true);
        Serve(set, "Fleet", "Hangar", SetsModel.DroneCommands.ModelReader, new SetsModel.DroneCommands(new SetsModel.DroneCommands.Case.MoveTo(move), [new SetsModel.DroneId(7)]),
            GesValue.GesMap(("rank", GesValue.GesInteger(1))), GesValue.GesMap(("rank", GesValue.GesInteger(6))));
    }

    // A decoded message keeps the absent optional fields of its nested records as nothing, which a model's own message leaves
    // out; both read into the same model.
    [TestMethod]
    public void ADecodedMessageWithNothingEntriesReadsIntoTheEqualModel()
    {
        var root = GesSchemaSet.Parse(Scan).Network("Scan").Bind().Roots[0];
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts())
        {
            var model = new SensedModel.Sensed("nose", contact);
            var sent = model.ToMessage();
            var decoded = GesSchemaValues.Decode(root, Encode(root, sent)).Value.Message!;
            Assert.AreEqual(16, Contact(decoded).Length);
            Assert.IsLessThan(16, Contact(sent).Length);
            Assert.IsTrue(Contact(decoded).Get(contact.Elevation is null ? "elevation" : "position")!.Value.IsNothing);
            Assert.IsTrue(model.Equals(SensedModel.Sensed.ModelReader.Read(decoded)));
            Assert.IsTrue(model.Equals(SensedModel.Sensed.ModelReader.Read(sent)));
        }

        static GesValueMap Contact(GameEventScriptMessage message) => message.Arguments[1].AsMap()!;
    }

    private static byte[] Encode(GesBoundSchema root, GameEventScriptMessage message)
    {
        var buffer = new byte[root.MaxByteCount];
        return buffer[..GesSchemaValues.Encode(root, GesValue.GesMessage(message), buffer)];
    }

    private static void Serve<TModel>(GesSchemaSet set, string name, string store, GesMessageModelReader<TModel> reader, TModel command, GesValue guest, GesValue trusted)
        where TModel : IGesMessageModel, IEquatable<TModel>
    {
        var options = GesNetworkOptions.InProcess();
        options.ResumeWindowMicroseconds = 10_000_000;
        var policy = new GesNetworkReconnect(firstDelayMicroseconds: 1000, maxDelayMicroseconds: 1000, jitterPercent: 0);
        using var pair = GesNetworkPair.Realtime(set.Network(name).Bind(), "ann"u8, options, policy);
        var type = set.HandleTypes.Single(candidate => candidate.Name == store);
        var rows = new Rows();
        foreach (var (id, title, open) in new[] { (1, "one", true), (2, "two", false) })
            rows[GesHandle.Create(store, GesValue.GesInteger(id))] = GesValue.GesRecord(store + "State", ("name", GesValue.GesText(title)), ("open", GesValue.GesBoolean(open)));
        var host = GameEventScriptHost.CreateBuilder().WithHandleSource(type, rows).WithStoreListener(store, pair.Server.StoreListener).Build();
        host.Start();

        var server = new GenericServer(pair.Server, user => user == "ann" ? guest : null);
        server.Own(type, rows, host);
        // The command shows its sender what was hidden: a party value changes.
        server.On(reader, (received, client) =>
        {
            Assert.IsTrue(command.Equals(received));
            server.Log.Add($"{reader.MessageName} {client}");
            pair.Server.SetParty(client, trusted);
        });
        var answers = new Answers();
        Until(() => server.Log.Count == 1 && pair.Client.Connection.State == GesNetworkState.Connected);
        Assert.IsTrue(pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore(store)));
        Until(() => Cache() == "1 one");

        Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(0, Encode(pair.Server.Network.Roots[0], command.ToMessage())));
        Until(() => Cache() == "1 one, 2 two");

        var entry = GesHandle.Create(store, GesValue.GesInteger(2));
        pair.Client.Connection.ChangeRoute.Send(1, default, [new GesChangeOperation(GesChangeVerb.Set, store, entry, "name", 0, GesValue.GesText("new"))], false);
        Until(() => answers.Lines.Count == 1 && Cache() == "1 one, 2 new");
        CollectionAssert.AreEqual(new[] { "1 None" }, answers.Lines);

        pair.DropTransport();
        Until(() => server.Log.Count == 4 && pair.Client.Connection.State == GesNetworkState.Connected);
        Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(0, Encode(pair.Server.Network.Roots[0], command.ToMessage())));
        Until(() => server.Log.Count == 5);
        pair.Client.Close("bye");
        Until(() => server.Log.Count == 6);
        CollectionAssert.AreEqual(
            new[] { "connected 0 ann", $"{reader.MessageName} 0", "suspended 0", "resumed 0", $"{reader.MessageName} 0", "disconnected 0 bye" },
            server.Log);

        // A synchronous pair connects without the connecting event that names the user, so the pair runs on the system clock.
        void Until(Func<bool> done)
        {
            var started = Environment.TickCount64;
            while (!done())
            {
                Assert.IsLessThan(10_000, Environment.TickCount64 - started, $"{Cache()}; {string.Join(", ", server.Log)}; {string.Join(", ", answers.Lines)}");
                pair.Client.Poll(ref answers);
                server.Poll();
                host.ExecuteFrame(10_000);
                Thread.Yield();
            }
        }

        string Cache() => string.Join(", ", pair.Client.Connection.Store(type).Entries.Select(held => $"{held.Id} {held.Value.AsMap()!.Get("name")!.Value.AsText()}"));
    }

    // The application's data: the host commits accepted changes into it and the store listener pushes them.
    private sealed class Rows : SortedDictionary<GesHandle, GesValue>, IGesHandleSource
    {
        internal Rows()
            : base(Comparer<GesHandle>.Create((left, right) => left.Id.AsInteger().CompareTo(right.Id.AsInteger())))
        {
        }

        public GesHandleAuthority Authority => GesHandleAuthority.Authoritative;

        public void Resolve(GesHandleResolveCall call)
        {
            if (TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle> Handles(GesHandle? root) => Keys.ToList();

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
            foreach (var change in changes)
            {
                if (change.Kind == GesHandleChangeKind.Removed) Remove(change.Handle);
                else this[change.Handle] = change.State;
            }
        }
    }

    private sealed class Answers : IGesNetworkEndHandler
    {
        internal List<string> Lines { get; } = [];

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.ChangeAnswered) Lines.Add($"{networkEvent.Transaction} {networkEvent.Reason}");
        }
    }
}
