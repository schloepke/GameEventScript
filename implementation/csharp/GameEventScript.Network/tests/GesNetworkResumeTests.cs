// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;

namespace GameEventScript.Tests.Native.Network;

[TestClass]
public sealed class GesNetworkResumeTests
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

    private static GesNetworkOptions Options(GesNetworkTransport transport = GesNetworkTransport.Message, long window = 10_000_000)
    {
        var options = GesNetworkOptions.InProcess();
        options.Transport = transport;
        options.ResumeWindowMicroseconds = window;
        options.InsecureTestKeySeed = 3;
        return options;
    }

    private static GesNetworkReconnect Steady(bool resume = true) =>
        new(firstDelayMicroseconds: 1000, factorPercent: 200, maxDelayMicroseconds: 5000, jitterPercent: 0, resume: resume);

    // Records the events; on a connecting event whose hello presented a key it resumes the previous client when asked to.
    private sealed class Recorder : IGesNetworkEndHandler
    {
        internal readonly List<string> Events = [];
        internal GesNetworkServerEnd? Resumes;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            Events.Add(networkEvent.Kind switch
            {
                GesNetworkEndEventKind.Message => $"message {networkEvent.Route} {Convert.ToHexString(networkEvent.Payload)}",
                GesNetworkEndEventKind.Reconnecting => $"reconnecting {networkEvent.Attempt}",
                GesNetworkEndEventKind.Reconnected => $"reconnected {networkEvent.Resumed}",
                GesNetworkEndEventKind.Disconnected or GesNetworkEndEventKind.ClientDisconnected or GesNetworkEndEventKind.ClientSuspended =>
                    $"{networkEvent.Kind} {networkEvent.Client} {networkEvent.Code}",
                GesNetworkEndEventKind.Connecting => $"connecting {networkEvent.Client} previous {networkEvent.Previous}",
                _ => $"{networkEvent.Kind} {networkEvent.Client}",
            });
            if (networkEvent.Kind == GesNetworkEndEventKind.Connecting && networkEvent.Previous >= 0 && Resumes is { } end)
                end.Resume(networkEvent.Client, networkEvent.Previous);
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

    private static (GesNetworkPair Pair, Recorder Client, Recorder Server) Connected(GesNetworkTransport transport = GesNetworkTransport.Message, bool resume = true, long window = 10_000_000)
    {
        var pair = GesNetworkPair.Synchronous(Network(), "t"u8, Options(transport, window), Steady(resume));
        var client = new Recorder();
        var server = new Recorder { Resumes = pair.Server };
        Poll(pair, client, server);
        client.Take();
        server.Take();
        return (pair, client, server);
    }

    // Reconnects after a drop: the attempt's hello, the server's connecting event and the client's first data packet.
    private static void Reconnect(GesNetworkPair pair, Recorder client, Recorder server)
    {
        Poll(pair, client, server);
        pair.Advance(1000);
        for (var round = 0; round < 4; round++) Poll(pair, client, server);
    }

    [TestMethod]
    public void OptionsCheckTheResumeWindow()
    {
        var options = GesNetworkOptions.InProcess();
        options.ResumeWindowMicroseconds = -1;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesNetworkConnection.CreateServer(Network(), 0, options));
        options.ResumeWindowMicroseconds = 3_600_000_001;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesNetworkConnection.CreateServer(Network(), 0, options));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkServerEnd(Network(), new NoClients(), new GesVirtualClock(), maxSuspended: -1));
    }

    [TestMethod]
    public void UnacknowledgedMessagesArriveExactlyOnceAfterAResume()
    {
        foreach (var transport in new[] { GesNetworkTransport.Message, GesNetworkTransport.Stream, GesNetworkTransport.Datagram })
        {
            var (pair, client, server) = Connected(transport);
            using var disposing = pair;
            var serverConnection = pair.Server.Connection(0);

            // Messages in both directions that the drop catches unacknowledged, and some sent while suspended.
            Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(Commands, [1]));
            Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Server.Publish(State, [2]));
            Poll(pair, client, server);
            CollectionAssert.AreEqual(new[] { $"message {State} 02", "Received -1" }, client.Take(), transport.ToString());
            CollectionAssert.AreEqual(new[] { $"message {Commands} 01", "Received -1" }, server.Take(), transport.ToString());

            pair.DropTransport();
            Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(Commands, [3]));
            Poll(pair, client, server);
            CollectionAssert.AreEqual(new[] { "reconnecting 1" }, client.Take(), transport.ToString());
            CollectionAssert.AreEqual(new[] { "ClientSuspended 0 network.transportClosed" }, server.Take(), transport.ToString());
            Assert.AreEqual(GesNetworkState.Suspended, serverConnection.State);
            Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Server.Publish(State, [4]));

            pair.Advance(1000);
            for (var round = 0; round < 4; round++) Poll(pair, client, server);
            CollectionAssert.AreEqual(new[] { "reconnected True", $"message {State} 04", "Received -1" }, client.Take(), transport.ToString());
            CollectionAssert.AreEqual(new[] { "connecting 1 previous 0", "ClientResumed 0", $"message {Commands} 03", "Received -1" }, server.Take(), transport.ToString());
            Assert.AreEqual(1, pair.Server.ClientCount, "The connecting client left silently.");
            Assert.AreSame(serverConnection, pair.Server.Connection(0));
            Assert.AreEqual(GesNetworkState.Connected, serverConnection.State);

            // The resumed session continues, and a second drop resumes again with the rotated key.
            Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Send(Commands, [5]));
            Poll(pair, client, server);
            CollectionAssert.AreEqual(new[] { $"message {Commands} 05", "Received -1" }, server.Take(), transport.ToString());
            pair.DropTransport();
            Reconnect(pair, client, server);
            CollectionAssert.AreEqual(new[] { "reconnecting 1", "reconnected True" }, client.Take(), transport.ToString());
            CollectionAssert.AreEqual(new[] { "ClientSuspended 0 network.transportClosed", "connecting 2 previous 0", "ClientResumed 0" }, server.Take(), transport.ToString());
        }
    }

    [TestMethod]
    public void AHostThatDoesNotResumeStartsANewSessionAndEndsThePrevious()
    {
        var (pair, client, server) = Connected();
        using var disposing = pair;
        server.Resumes = null;
        pair.DropTransport();
        Reconnect(pair, client, server);
        CollectionAssert.AreEqual(new[] { "reconnecting 1", "reconnected False" }, client.Take());
        CollectionAssert.AreEqual(
            new[] { "ClientSuspended 0 network.transportClosed", "connecting 1 previous 0", "ClientConnected 1", "ClientDisconnected 0 network.notResumed" },
            server.Take());
    }

    [TestMethod]
    public void APolicyWithoutResumeStartsANewSession()
    {
        var (pair, client, server) = Connected(resume: false);
        using var disposing = pair;
        pair.DropTransport();
        Reconnect(pair, client, server);
        CollectionAssert.AreEqual(new[] { "reconnecting 1", "reconnected False" }, client.Take());
        CollectionAssert.AreEqual(new[] { "ClientSuspended 0 network.transportClosed", "connecting 1 previous -1", "ClientConnected 1" }, server.Take());
    }

    [TestMethod]
    public void TheWindowEndsASuspendedClient()
    {
        var (pair, client, server) = Connected(window: 5000);
        using var disposing = pair;
        pair.DropTransport();
        pair.Server.Poll(ref server);
        CollectionAssert.AreEqual(new[] { "ClientSuspended 0 network.transportClosed" }, server.Take());
        Assert.AreEqual(pair.Now + 5000, pair.Server.NextDeadline);
        pair.Advance(4999);
        pair.Server.Poll(ref server);
        Assert.IsEmpty(server.Take());
        pair.Advance(1);
        pair.Server.Poll(ref server);
        CollectionAssert.AreEqual(new[] { "ClientDisconnected 0 network.notResumed" }, server.Take());
        Assert.AreEqual(0, pair.Server.ClientCount);
    }

    [TestMethod]
    public void ResumeChecksItsArguments()
    {
        var (pair, client, server) = Connected();
        using var disposing = pair;
        Assert.ThrowsExactly<InvalidOperationException>(() => pair.Server.Resume(0, 0));
        Assert.ThrowsExactly<ArgumentException>(() => pair.Server.Resume(7, 0));
        server.Resumes = null;
        var wrong = new WrongPrevious(pair.Server);
        pair.DropTransport();
        Poll(pair, client, server);
        pair.Advance(1000);
        pair.Client.Poll(ref client);
        pair.Server.Poll(ref wrong);
        Assert.IsTrue(wrong.Threw);
    }

    private sealed class WrongPrevious(GesNetworkServerEnd end) : IGesNetworkEndHandler
    {
        internal bool Threw;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind != GesNetworkEndEventKind.Connecting) return;
            try
            {
                end.Resume(networkEvent.Client, networkEvent.Client);
            }
            catch (ArgumentException)
            {
                Threw = true;
            }
        }
    }

    private sealed class NoClients : IGesNetworkAcceptor
    {
        public IGesNetworkLink? Accept(long now) => null;

        public void Dispose()
        {
        }
    }
}
