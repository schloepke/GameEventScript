// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// The decoding poll of a server end (specs/Network.md#decoded-messages) where the corpus has only one client: several
// clients in one poll, the same events as Poll, errors of the handler and arbitrary bytes.
[TestClass]
public sealed class GesNetworkValueTests
{
    private const string Source = """
        tags :Mark as (#a, #b, #c)
        handle @Unit with id :Text max 8
        handle @Seat with id :Number integer between 0 and 99
        wire schema :Part as { v: :Number integer between 0 and 9, w: :Number computed by v * 1000000 }
        wire schema :Rich as {
          mark: :Mark optional
          free: :Tag max 4
          flags: :Flags(#x, #y)
          text: :Text max 8 optional
          bytes: :Bytes max 4
          dice: :Dice max 3 optional
          number: :Number
          count: :Number integer
          share: :Percentage between 0% and 100% step 1% optional
          unit: @Unit optional
          seats: :Map(@Seat → :Number integer between 0 and 9) max 3
          choice: :Number integer between 0 and 9 | :Part | :Text max 4
          parts: :List(:Part) max 3
          area: :Box(m) { x between 0m and 9m step 1m, y between 0m and 9m step 1m } optional
          outline: :Poly(m) max 4 { x between 0m and 9m step 1m, y between 0m and 9m step 1m } optional
          circle: :Disc(m) optional
        }
        wire schema :Level as { data: :Bytes max 5000 }
        message Move(x: :Number integer between 0 and 9, part: :Part optional)
        wire messages Commands as (Move)
        wire messages Squads(squad: :Number integer between 0 and 9) as (Move)

        network :Game as {
          client sends Commands reliable
          client sends Squads reliable
          client sends :Rich reliable
          client publishes :Part latest
          client sends :Level bulk
        }
        """;

    private static readonly GesBoundNetwork Network = GesSchemaSet.Parse(Source).Network("Game").Bind();

    private sealed class Recorder : IGesNetworkEndHandler, IGesNetworkValueHandler
    {
        internal readonly List<string> Events = [];
        internal readonly List<string> Values = [];
        internal bool Throws;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            Events.Add($"{networkEvent.Kind} {networkEvent.Client} {networkEvent.Route} {Convert.ToHexString(networkEvent.Payload)} {networkEvent.Detail} {networkEvent.TickNumber} {networkEvent.Bytes}");
            if (Throws) throw new FormatException("handler");
        }

        public void Handle(GesNetworkEndEvent networkEvent, GesValue value)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.Message) Values.Add($"{networkEvent.Client} {value.ToJson()}");
            else Assert.IsTrue(value.IsNothing);
            Handle(networkEvent);
        }
    }

    private static byte[] Encode(int route, GesValue value)
    {
        var buffer = new byte[Network.Roots[route].MaxByteCount];
        return buffer[..GesSchemaValues.Encode(Network.Roots[route], value, buffer)];
    }

    private static GesValue Move(long x, GesValue part = default) =>
        GesValue.GesMessage(GameEventScriptMessage.Create("Move", [new("x", GesValue.GesInteger(x)), new("part", part)]));

    [TestMethod]
    public void ReportsTheEventsOfPollInTheirOrder()
    {
        var plain = Run(values: false);
        var decoded = Run(values: true);
        CollectionAssert.AreEqual(plain.Events, decoded.Events);
        Assert.IsEmpty(plain.Values);
        Assert.HasCount(5, decoded.Values);

        static Recorder Run(bool values)
        {
            using var pair = GesNetworkPair.Synchronous(Network, "t"u8);
            var recorder = new Recorder();
            Poll();
            var client = pair.Client;
            client.Send(0, Encode(0, Move(3, GesValue.GesRecord("Part", ("v", GesValue.GesInteger(2))))));
            client.BeginTick();
            client.Publish(3, Encode(3, GesValue.GesRecord("Part", ("v", GesValue.GesInteger(4)))));
            client.EndTick();
            client.Send(1, Encode(1, GesValue.GesMessage(GameEventScriptMessage.Create("Squads", [new("squad", GesValue.GesInteger(7)), new("message", Move(1))]))));
            client.Send(4, new byte[2002]);
            Poll();
            client.Send(0, Encode(0, Move(4)));
            Poll();
            client.Close("done");
            Poll();
            return recorder;

            void Poll()
            {
                if (values) pair.Server.PollValues(ref recorder);
                else pair.Server.Poll(ref recorder);
            }
        }
    }

    [TestMethod]
    public void UndecodableBytesEndOnlyTheirClient()
    {
        // Route 1's squad and route 0's part hold values of 0 to 9 in 4 bits; a schema root is named with its colon.
        foreach (var (route, name) in new[] { (0, "undecodable Commands"), (1, "undecodable Squads"), (2, "undecodable :Rich"), (3, "undecodable :Part") })
        {
            var acceptor = new Acceptor();
            var clock = new GesVirtualClock();
            using var end = new GesNetworkServerEnd(Network, acceptor, clock);
            var clients = Enumerable.Range(0, 3).Select(_ => acceptor.Connect()).ToArray();
            var recorder = new Recorder();
            for (var round = 0; round < 3; round++) end.PollValues(ref recorder);
            recorder.Events.Clear();

            var move = Encode(0, Move(3));
            clients[0].Send(0, move);
            if (route == 3) clients[1].Publish(route, [0xFF]);
            else
            {
                // The message after the undecodable one is skipped with the closed client.
                clients[1].Send(route, [0xFF]);
                clients[1].Send(0, move);
            }

            clients[2].Send(0, move);
            end.PollValues(ref recorder);

            CollectionAssert.AreEqual(new[] { "Message 0", "ClientDisconnected 1", "Message 2", "Received -1" },
                recorder.Events.Select(line => string.Join(' ', line.Split(' ').Take(2))).ToArray(), name);
            Assert.HasCount(2, recorder.Values, name);
            StringAssert.Contains(recorder.Events[1], name, StringComparison.Ordinal);
            Assert.AreEqual(2, end.ClientCount);
            clients[0].Send(0, move);
            end.PollValues(ref recorder);
            Assert.HasCount(3, recorder.Values, name);
            Assert.AreEqual(GesNetworkState.Closed, clients[1].State);
            var closed = clients[1].NextEvent();
            while (closed.Kind != GesNetworkEventKind.Closed) closed = clients[1].NextEvent();
            Assert.AreEqual((GesNetworkCodes.Closed, name, true), (closed.Code, closed.Detail, closed.ByPeer));
        }
    }

    [TestMethod]
    public void AnErrorOfTheHandlerLeavesThePoll()
    {
        using var pair = GesNetworkPair.Synchronous(Network, "t"u8);
        var recorder = new Recorder();
        pair.Server.PollValues(ref recorder);
        pair.Client.Send(0, Encode(0, Move(3)));
        recorder.Throws = true;
        Assert.ThrowsExactly<FormatException>(() => pair.Server.PollValues(ref recorder));
        recorder.Throws = false;
        // The end goes on, and the event that threw is not reported again.
        pair.Client.Send(0, Encode(0, Move(4)));
        pair.Server.PollValues(ref recorder);
        Assert.HasCount(2, recorder.Values);

        // A struct handler keeps what it counted.
        var counter = new Counter();
        pair.Client.Send(0, Encode(0, Move(5)));
        pair.Server.PollValues(ref counter);
        Assert.AreEqual(2, counter.Count);
    }

    [TestMethod]
    public void ArbitraryBytesReachTheHandlerOrEndTheClient()
    {
        var random = new Random(17);
        var (decoded, refused) = (0, 0);
        for (var sample = 0; sample < 20000; sample++)
        {
            var route = sample % 4;
            var bytes = new byte[random.Next(48)];
            for (var index = 0; index < bytes.Length; index++) bytes[index] = random.Next(3) == 0 ? (byte)random.Next(256) : (byte)0;
            var valid = false;
            try
            {
                GesSchemaValues.Decode(Network.Roots[route], bytes);
                valid = true;
                decoded++;
            }
            catch (GesWireException)
            {
                refused++;
            }

            // The ends see a part of the samples, each in a session of its own.
            if (bytes.Length == 0 || sample % 50 > 3) continue;
            using var pair = GesNetworkPair.Synchronous(Network, "t"u8);
            var recorder = new Recorder();
            // Bytes after the record are no error, but more than the largest record is never sent.
            if ((route == 3 ? pair.Client.Publish(route, bytes) : pair.Client.Send(route, bytes)) != GesNetworkSendStatus.Queued) continue;
            pair.Server.PollValues(ref recorder);
            Assert.HasCount(valid ? 1 : 0, recorder.Values);
            Assert.AreEqual(valid ? 1 : 0, pair.Server.ClientCount);
        }

        Assert.IsGreaterThan(1000, decoded);
        Assert.IsGreaterThan(1000, refused);
    }

    private struct Counter : IGesNetworkValueHandler
    {
        internal int Count;

        public void Handle(GesNetworkEndEvent networkEvent, GesValue value) => Count++;
    }

    // Accepts in-process clients whose packets move when the end polls.
    private sealed class Acceptor : IGesNetworkAcceptor
    {
        private readonly Queue<Link> _waiting = [];

        internal GesNetworkConnection Connect()
        {
            var client = GesNetworkConnection.CreateClient(Network, "t"u8, 0, GesNetworkOptions.InProcess());
            _waiting.Enqueue(new Link(client));
            return client;
        }

        public IGesNetworkLink? Accept(long now) => _waiting.TryDequeue(out var link) ? link : null;

        public void Dispose()
        {
        }
    }

    private sealed class Link(GesNetworkConnection client) : IGesNetworkLink
    {
        public GesNetworkConnection Connection { get; } = GesNetworkConnection.CreateServer(Network, 0, GesNetworkOptions.InProcess());

        public void Receive(long now) => Move(client, Connection, now);

        public void Transmit() => Move(Connection, client, 0);

        public void Dispose()
        {
        }

        private static void Move(GesNetworkConnection from, GesNetworkConnection to, long now)
        {
            var buffer = new byte[65536];
            for (var count = from.Transmit(buffer); count > 0; count = from.Transmit(buffer)) to.Receive(buffer.AsSpan(0, count), now);
        }
    }
}
