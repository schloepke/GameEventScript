// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;

namespace GameEventScript.Tests.Native.Network;

[TestClass]
public sealed class GesNetworkReconnectTests
{
    private const string Source = """
        wire schema :State as { v: :Number integer between 0 and 255 }
        wire messages Commands as (Move)
        message Move(x: :Number integer between 0 and 255)

        network :Game as {
          client sends Commands reliable
          server publishes :State reliable
        }
        """;

    private const int Commands = 0;
    private const int State = 1;

    private static GesBoundNetwork Network() => GesSchemaSet.Parse(Source).Network("Game").Bind();

    private sealed class Recorder : IGesNetworkEndHandler
    {
        internal readonly List<string> Events = [];
        internal Action<GesNetworkEndEventKind>? OnEvent;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            Events.Add(networkEvent.Kind switch
            {
                GesNetworkEndEventKind.Message => $"message {networkEvent.Route} {Convert.ToHexString(networkEvent.Payload)}",
                GesNetworkEndEventKind.Reconnecting =>
                    $"reconnecting {networkEvent.Attempt} {networkEvent.DelayMicroseconds} {networkEvent.Code} {networkEvent.Detail} {networkEvent.ByPeer}",
                GesNetworkEndEventKind.Reconnected => $"reconnected {networkEvent.Resumed} {networkEvent.Security}",
                GesNetworkEndEventKind.Disconnected or GesNetworkEndEventKind.ClientDisconnected =>
                    $"{networkEvent.Kind} {networkEvent.Client} {networkEvent.Code} {networkEvent.ByPeer}",
                GesNetworkEndEventKind.Connecting => $"connecting {Convert.ToHexString(networkEvent.Payload)}",
                _ => $"{networkEvent.Kind} {networkEvent.Client}",
            });
            OnEvent?.Invoke(networkEvent.Kind);
        }

        internal List<string> Take()
        {
            var taken = Events.ToList();
            Events.Clear();
            return taken;
        }
    }

    private static void Poll(GesNetworkPair pair, Recorder client, Recorder server)
    {
        pair.Client.Poll(ref client);
        pair.Server.Poll(ref server);
    }

    private static GesNetworkReconnect Steady(int maxAttempts = 0) =>
        new(firstDelayMicroseconds: 1000, factorPercent: 200, maxDelayMicroseconds: 5000, maxAttempts: maxAttempts, jitterPercent: 0);

    [TestMethod]
    public void PolicyChecksItsRanges()
    {
        var policy = new GesNetworkReconnect();
        Assert.AreEqual(500_000, policy.FirstDelayMicroseconds);
        Assert.AreEqual(200, policy.FactorPercent);
        Assert.AreEqual(30_000_000, policy.MaxDelayMicroseconds);
        Assert.AreEqual(0, policy.MaxAttempts);
        Assert.AreEqual(20, policy.JitterPercent);
        Assert.IsTrue(policy.Resume);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(firstDelayMicroseconds: -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(firstDelayMicroseconds: 3_600_000_001, maxDelayMicroseconds: 3_600_000_000));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(factorPercent: 99));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(factorPercent: 1001));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(firstDelayMicroseconds: 10, maxDelayMicroseconds: 9));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(maxDelayMicroseconds: 3_600_000_001));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(maxAttempts: -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(jitterPercent: 21));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkReconnect(jitterPercent: -1));
    }

    // Fixed vectors shared with the Swift and TypeScript ports: the delays grow by the factor, truncated per step, up to the
    // largest delay, and a test seed draws the jitter from SHA-256("GESR", seed, draw).
    [TestMethod]
    public void DelaysGrowAndDrawTheirJitterFromATestSeed()
    {
        var policy = new GesNetworkReconnect(firstDelayMicroseconds: 333, factorPercent: 150, maxDelayMicroseconds: 2000, jitterPercent: 0);
        CollectionAssert.AreEqual(new long[] { 333, 499, 748, 1122, 1683, 2000, 2000 }, Enumerable.Range(1, 7).Select(attempt => policy.BaseDelay(attempt)).ToArray());
        var jittered = new GesNetworkReconnect(firstDelayMicroseconds: 500_000, factorPercent: 200, maxDelayMicroseconds: 30_000_000, jitterPercent: 20);
        var delays = Enumerable.Range(1, 4).Select(attempt => jittered.Delay(attempt, 7UL, attempt - 1)).ToArray();
        CollectionAssert.AreEqual(ReconnectVectors.Seed7, delays);
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var delay = jittered.Delay(attempt, null, 0);
            var floor = jittered.BaseDelay(attempt);
            Assert.IsTrue(delay >= floor && delay <= floor + floor / 5, $"{delay} within 20 % of {floor}");
        }
    }

    [TestMethod]
    public void ADroppedTransportReconnectsWithANewSession()
    {
        using var pair = GesNetworkPair.Synchronous(Network(), "t"u8, reconnect: Steady());
        var client = new Recorder();
        var server = new Recorder();
        Poll(pair, client, server);
        client.Take();
        server.Take();

        pair.DropTransport();
        Assert.AreEqual(GesNetworkState.Suspended, pair.Client.Connection.State);
        Assert.AreEqual(pair.Now, pair.Client.NextDeadline, "The end schedules the attempt at its next poll.");
        client.OnEvent = kind =>
        {
            if (kind == GesNetworkEndEventKind.Reconnecting) pair.Client.SetToken("u"u8);
        };
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "reconnecting 1 1000 network.transportClosed  False" }, client.Take());
        CollectionAssert.AreEqual(new[] { "ClientDisconnected 0 network.transportClosed False" }, server.Take());
        Assert.IsTrue(pair.Client.IsReconnecting);
        Assert.AreEqual(1, pair.Client.ReconnectAttempt);
        Assert.AreEqual(pair.Now + 1000, pair.Client.NextDeadline);

        // Sends wait in the suspended connection and a new session drops them.
        Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(Commands, [5]));
        Assert.AreEqual(1, pair.Client.Connection.QueuedSendBytes);
        Poll(pair, client, server);
        Assert.IsEmpty(client.Take(), "No attempt before its time.");

        pair.Advance(1000);
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "connecting 75", "ClientConnected 1" }, server.Take(), "The attempt carries the token set for it.");
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "reconnected False None" }, client.Take());
        Assert.IsFalse(pair.Client.IsReconnecting);
        Assert.AreEqual(0, pair.Client.ReconnectAttempt);
        Assert.AreEqual(0, pair.Client.Connection.QueuedSendBytes, "The new session dropped the waiting send.");

        Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(Commands, [6]));
        Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Server.Publish(State, [7]));
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { $"message {State} 07", "Received -1" }, client.Take());
        CollectionAssert.AreEqual(new[] { $"message {Commands} 06", "Received -1" }, server.Take());
    }

    [TestMethod]
    public void WithoutAPolicyADropCloses()
    {
        using var pair = GesNetworkPair.Synchronous(Network(), "t"u8);
        var client = new Recorder();
        var server = new Recorder();
        Poll(pair, client, server);
        client.Take();
        pair.DropTransport();
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "Disconnected -1 network.transportClosed False" }, client.Take());
        Assert.AreEqual(GesNetworkState.Closed, pair.Client.Connection.State);
    }

    [TestMethod]
    public void ARestartingServerReconnectsAndAClosingOneDoesNot()
    {
        using var pair = GesNetworkPair.Synchronous(Network(), "t"u8, reconnect: Steady());
        var client = new Recorder();
        var server = new Recorder();
        Poll(pair, client, server);
        client.Take();
        server.Take();
        pair.Server.Close("update", reconnect: true);
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "reconnecting 1 1000 network.restarting update True" }, client.Take());
        pair.Advance(1000);
        Poll(pair, client, server);
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "reconnected False None" }, client.Take());

        server.Take();
        pair.Server.Close("bye");
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "Disconnected -1 network.closed True" }, client.Take());
        Assert.AreEqual(long.MaxValue, pair.Client.Connection.NextDeadline);
    }

    [TestMethod]
    public void TheEndGivesUpAfterItsLastAttempt()
    {
        using var pair = GesNetworkPair.Synchronous(Network(), "t"u8, reconnect: Steady(maxAttempts: 2));
        var client = new Recorder();
        var server = new Recorder();
        Poll(pair, client, server);
        client.Take();
        pair.DropTransport();
        Poll(pair, client, server);
        pair.Advance(1000);
        pair.Client.Poll(ref client);
        pair.DropTransport();
        pair.Client.Poll(ref client);
        pair.Advance(2000);
        pair.Client.Poll(ref client);
        pair.DropTransport();
        pair.Client.Poll(ref client);
        CollectionAssert.AreEqual(
            new[]
            {
                "reconnecting 1 1000 network.transportClosed  False",
                "reconnecting 2 2000 network.transportClosed  False",
                "Disconnected -1 network.transportClosed False",
            },
            client.Take());
        Assert.AreEqual(GesNetworkState.Closed, pair.Client.Connection.State);
        Assert.IsFalse(pair.Client.IsReconnecting);
    }

    [TestMethod]
    public void ClosingStopsReconnecting()
    {
        using var pair = GesNetworkPair.Synchronous(Network(), "t"u8, reconnect: Steady());
        var client = new Recorder();
        var server = new Recorder();
        Poll(pair, client, server);
        client.Take();
        pair.DropTransport();
        Poll(pair, client, server);
        client.Take();
        pair.Client.Close("done");
        Assert.AreEqual(GesNetworkState.Closed, pair.Client.Connection.State);
        Poll(pair, client, server);
        CollectionAssert.AreEqual(new[] { "Disconnected -1 network.closed False" }, client.Take());
        pair.Advance(10_000);
        Poll(pair, client, server);
        Assert.IsEmpty(client.Take());
        Assert.AreEqual(GesNetworkSendStatus.NotConnected, pair.Client.Send(Commands, [1]));
    }

    [TestMethod]
    public void ASessionThatNeverConnectedDoesNotReconnect()
    {
        var network = Network();
        var clock = new GesVirtualClock();
        using var end = new GesNetworkClientEnd(network, new Refusing(), GesNetworkOptions.InProcess(), "t"u8, clock, Steady());
        var client = new Recorder();
        end.Poll(ref client);
        CollectionAssert.AreEqual(new[] { "Disconnected -1 network.transportClosed False" }, client.Take());
    }

    // A connector whose transport ends at once.
    private sealed class Refusing : IGesNetworkConnector
    {
        public GesNetworkTransport Transport => GesNetworkTransport.Message;

        public IGesNetworkLink Connect(GesNetworkConnection connection) => new Ended(connection);

        private sealed class Ended(GesNetworkConnection connection) : IGesNetworkLink
        {
            public GesNetworkConnection Connection => connection;

            public void Receive(long now)
            {
                connection.Advance(now);
                connection.TransportClosed();
            }

            public void Transmit()
            {
            }

            public void Dispose()
            {
            }
        }
    }
}

// The jittered delays of attempts 1 to 4 with test seed 7, draws 0 to 3, of the policy 500 ms, 200 %, 30 s, 20 %.
internal static class ReconnectVectors
{
    internal static readonly long[] Seed7 = [565681, 1070138, 2133463, 4030772];
}
