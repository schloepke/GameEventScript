// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Network.Sockets;

namespace GameEventScript.Tests.Native.Network;

[TestClass]
public sealed class GesNetworkSocketAddressTests
{
    private const string Source = """
        wire schema :State as { v: :Number integer between 0 and 255 }
        network :Game as { server publishes :State reliable }
        """;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static IPEndPoint Loopback => new(IPAddress.Loopback, 0);

    private static GesBoundNetwork Game() => GesSchemaSet.Parse(Source).Network("Game").Bind();

    private static GesNetworkOptions Options(GesNetworkTransport transport) =>
        new() { Transport = transport, ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    private static GesNetworkSocketListener WebSocketListener(params string[]? trustedProxies) =>
        GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", Game(), Options(GesNetworkTransport.Message), trustedProxies: trustedProxies);

    private static GesNetworkSocketSession AcceptOne(GesNetworkSocketListener listener)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < Limit)
        {
            if (listener.Accept(0) is { } session) return session;
            Thread.Sleep(1);
        }

        throw new AssertFailedException("No client was accepted in time.");
    }

    private static async Task<TcpClient> Connect(GesNetworkSocketListener listener)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, listener.LocalEndPoint.Port);
        return client;
    }

    // Sends an upgrade request with the header lines and returns the status code of the answer; the socket stays open.
    private static async Task<string> Upgrade(TcpClient client, string headers = "", string path = "/game")
    {
        var head = $"GET {path} HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
            + $"Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n{headers}\r\n";
        using var cancel = new CancellationTokenSource(Limit);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(head), cancel.Token);
        var answer = new byte[12];
        await client.GetStream().ReadExactlyAsync(answer, cancel.Token);
        return Encoding.ASCII.GetString(answer)[9..];
    }

    [TestMethod]
    public async Task ATcpSessionHasTheAddressOfItsClient()
    {
        using var listener = GesNetworkSocketListener.ListenTcp(Loopback, Game(), Options(GesNetworkTransport.Stream));
        using var client = await Connect(listener);
        using var session = AcceptOne(listener);
        Assert.AreEqual($"127.0.0.1:{((IPEndPoint)client.Client.LocalEndPoint!).Port}", session.RemoteAddress.ToString());
        var connection = GesNetworkConnection.CreateClient(Game(), default, 0, Options(GesNetworkTransport.Stream));
        using var connected = await GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        Assert.IsNull(connected.RemoteAddress);
    }

    [TestMethod]
    [DataRow("", "198.51.100.1")]
    [DataRow("X-Forwarded-For: 203.0.113.7", "203.0.113.7")]
    [DataRow("x-forwarded-for:\t203.0.113.7:4711 ", "203.0.113.7:4711")]
    [DataRow("X-Forwarded-For: \"203.0.113.7\"", "198.51.100.1")]
    [DataRow("X-Forwarded-For: 2001:db8::7", "2001:db8::7")]
    [DataRow("X-Forwarded-For: [2001:db8::7]", "2001:db8::7")]
    [DataRow("X-Forwarded-For: [2001:db8::7]:4711", "[2001:db8::7]:4711")]
    [DataRow("X-Forwarded-For: ::ffff:203.0.113.7", "203.0.113.7")]
    // A client's own entries lie left of the one its proxy appended.
    [DataRow("X-Forwarded-For: 192.0.2.66, 203.0.113.7", "203.0.113.7")]
    [DataRow("X-Forwarded-For: 198.51.100.2, 203.0.113.7", "203.0.113.7")]
    [DataRow("X-Forwarded-For: 192.0.2.66\r\nX-Forwarded-For: 203.0.113.7", "203.0.113.7")]
    // Several trusted proxies, also in several lines.
    [DataRow("X-Forwarded-For: 192.0.2.66, 203.0.113.7, 198.51.100.2", "203.0.113.7")]
    [DataRow("X-Forwarded-For: 192.0.2.66, 203.0.113.7\r\nOther: 1.2.3.4\r\nX-Forwarded-For: 198.51.100.2 , 2001:db8:f::5", "203.0.113.7")]
    [DataRow("X-Forwarded-For: 198.51.100.3, 198.51.100.2", "198.51.100.3")]
    // Reading stops at an entry that is no address; the last address reached counts.
    [DataRow("X-Forwarded-For: 203.0.113.7, unknown", "198.51.100.1")]
    [DataRow("X-Forwarded-For: 203.0.113.7, ", "198.51.100.1")]
    [DataRow("X-Forwarded-For:", "198.51.100.1")]
    [DataRow("X-Forwarded-For: 203.0.113.7, _hidden, 198.51.100.2", "198.51.100.2")]
    [DataRow("X-Forwarded-For: 203.0.113.7 198.51.100.2", "198.51.100.1")]
    // Other names are other headers.
    [DataRow("X-Forwarded-For : 203.0.113.7", "198.51.100.1")]
    [DataRow("X-Forwarded-Host: 203.0.113.7\r\nForwarded: for=203.0.113.7\r\nX-Real-IP: 203.0.113.7", "198.51.100.1")]
    public void ATrustedProxyNamesItsClient(string headers, string expected)
    {
        var proxies = new GesNetworkSocketProxies(["198.51.100.0/24", "2001:db8:f::/48"]);
        var request = $"GET /game HTTP/1.1\r\nHost: x\r\n{headers}\r\n\r\n";
        Assert.AreEqual(expected, proxies.Client(GesNetworkAddress.Parse("198.51.100.1"), request).ToString());
        // The header of any other peer changes nothing, also with a trusted address in it.
        var peer = GesNetworkAddress.Parse("192.0.2.1:99");
        Assert.AreEqual(peer, proxies.Client(peer, request));
        Assert.AreEqual(peer, new GesNetworkSocketProxies(null).Client(peer, request));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("10.0.0.0/")]
    [DataRow("10.0.0.0/08")]
    [DataRow("10.0.0.0/33")]
    [DataRow("10.0.0.0/-1")]
    [DataRow("10.0.0.0/+8")]
    [DataRow("10.0.0.0/8/8")]
    [DataRow("10.0.0.1/8")]
    [DataRow("10.0.0.0:80")]
    [DataRow("10.0.0.0:0")]
    [DataRow("10.0.0.0/8 ")]
    [DataRow("[2001:db8::1]")]
    [DataRow("2001:db8::/129")]
    [DataRow("2001:db8::1/64")]
    [DataRow("::ffff:10.0.0.0/104")]
    [DataRow("proxy.example")]
    [DataRow(null)]
    public void ATrustedProxyIsAnAddressOrNetwork(string? text) => Assert.ThrowsExactly<ArgumentException>(() => WebSocketListener(text!));

    [TestMethod]
    public void TrustedNetworksHoldTheirAddresses()
    {
        var proxies = new GesNetworkSocketProxies(["10.0.0.5", "::ffff:10.0.0.6", "172.16.0.0/12", "2001:db8::/32", "::1"]);
        foreach (var text in new[] { "10.0.0.5", "10.0.0.5:80", "10.0.0.6", "172.31.255.255", "::ffff:172.16.0.1", "2001:db8:ffff::1", "::1" })
            Assert.IsTrue(proxies.Trusts(GesNetworkAddress.Parse(text)), text);
        foreach (var text in new[] { "10.0.0.7", "172.32.0.0", "2001:db9::", "::2", "0.0.0.1" })
            Assert.IsFalse(proxies.Trusts(GesNetworkAddress.Parse(text)), text);
        Assert.IsFalse(new GesNetworkSocketProxies([]).Trusts(GesNetworkAddress.Parse("127.0.0.1")));
    }

    [TestMethod]
    public async Task AWebSocketListenerReadsTheHeaderOfATrustedPeerOnly()
    {
        using (var trusting = WebSocketListener("127.0.0.0/8"))
        {
            using var client = await Connect(trusting);
            Assert.AreEqual("101", await Upgrade(client, "X-Forwarded-For: 192.0.2.66, 203.0.113.7\r\n"));
            using var session = AcceptOne(trusting);
            Assert.AreEqual("203.0.113.7", session.RemoteAddress.ToString());
        }

        foreach (var proxies in new[] { null, Array.Empty<string>(), ["203.0.113.7"] })
        {
            using var listener = WebSocketListener(proxies);
            using var client = await Connect(listener);
            Assert.AreEqual("101", await Upgrade(client, "X-Forwarded-For: 203.0.113.7\r\n"));
            using var session = AcceptOne(listener);
            Assert.AreEqual($"127.0.0.1:{((IPEndPoint)client.Client.LocalEndPoint!).Port}", session.RemoteAddress.ToString());
        }
    }

    [TestMethod]
    public async Task ClientsOfATrustedProxyCountForTheirOwnAddress()
    {
        using var listener = WebSocketListener("127.0.0.1");
        var clients = new List<TcpClient>();
        async Task<string> Status(string address, string path = "/game")
        {
            clients.Add(await Connect(listener));
            return await Upgrade(clients[^1], $"X-Forwarded-For: {address}\r\n", path);
        }

        try
        {
            // More sockets than one address may hold wait in their upgrade without a request.
            for (var index = 0; index < 9; index++) clients.Add(await Connect(listener));
            for (var round = 0; round < 3; round++)
            {
                // Refused upgrades hold no place, whatever their count.
                for (var index = 0; index < 9; index++) Assert.AreEqual("404", await Status("203.0.113.7", "/other"));
                for (var index = 0; index < 8; index++) Assert.AreEqual("101", await Status($"203.0.113.7:{index + 1}"));
                Assert.AreEqual("429", await Status("203.0.113.7"));
                Assert.AreEqual("429", await Status("203.0.113.7:99"));
                Assert.AreEqual("101", await Status("203.0.113.8"));
                // Taking the clients gives the places back.
                for (var index = 0; index < 9; index++) AcceptOne(listener).Dispose();
            }

            // The silent sockets were kept: they still get an answer.
            for (var index = 0; index < 8; index++) Assert.AreEqual("101", await Upgrade(clients[index], "X-Forwarded-For: 203.0.113.9\r\n"));
            Assert.AreEqual("429", await Upgrade(clients[8], "X-Forwarded-For: 203.0.113.9\r\n"));
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    // Closes the transport of refused addresses before the server end sees it, the recipe of docs/guide/Network.md.
    private sealed class Refusing(IGesNetworkAcceptor inner, Func<GesNetworkAddress, bool> refuses) : IGesNetworkAcceptor
    {
        internal int Refused;

        public IGesNetworkLink? Accept(long now)
        {
            while (inner.Accept(now) is { } link)
            {
                if (link.RemoteAddress is not { } address || !refuses(address)) return link;
                link.Dispose();
                Refused++;
            }

            return null;
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class Recorder : IGesNetworkEndHandler
    {
        internal readonly List<string> Events = [];
        internal GesNetworkServerEnd? End;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind == GesNetworkEndEventKind.Received) return;
            Events.Add(End is { } end ? $"{networkEvent.Kind} {networkEvent.RemoteAddress?.WithoutPort} {end.RemoteAddress(networkEvent.Client)?.WithoutPort}" : $"{networkEvent.Kind} {networkEvent.RemoteAddress}");
        }
    }

    private static void Run(GesNetworkClientEnd client, Recorder clientEvents, GesNetworkServerEnd server, Recorder serverEvents, Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < Limit)
        {
            client.Poll(ref clientEvents);
            server.Poll(ref serverEvents);
            if (done()) return;
            Thread.Sleep(1);
        }

        Assert.Fail($"Not done in time: client {string.Join(", ", clientEvents.Events)}; server {string.Join(", ", serverEvents.Events)}.");
    }

    private static (GesNetworkSocketListener Listener, GesNetworkSocketConnector Connector) Transport(GesNetworkTransport transport)
    {
        var listener = transport switch
        {
            GesNetworkTransport.Stream => GesNetworkSocketListener.ListenTcp(Loopback, Game(), Options(transport)),
            GesNetworkTransport.Message => WebSocketListener(null),
            _ => GesNetworkSocketListener.ListenUdp(Loopback, Game(), Options(transport)),
        };
        var port = listener.LocalEndPoint.Port;
        var connector = transport switch
        {
            GesNetworkTransport.Stream => GesNetworkSocketConnector.Tcp("127.0.0.1", port),
            GesNetworkTransport.Message => GesNetworkSocketConnector.WebSocket(new Uri($"ws://127.0.0.1:{port}/game")),
            _ => GesNetworkSocketConnector.Udp("127.0.0.1", port),
        };
        return (listener, connector);
    }

    [TestMethod]
    [DataRow(GesNetworkTransport.Stream)]
    [DataRow(GesNetworkTransport.Message)]
    [DataRow(GesNetworkTransport.Datagram)]
    public void AServerEndKnowsTheAddressOfASocketClient(GesNetworkTransport transport)
    {
        var (listener, connector) = Transport(transport);
        var clock = new GesSystemClock();
        using var server = new GesNetworkServerEnd(Game(), listener, clock);
        using var client = new GesNetworkClientEnd(Game(), connector, Options(transport), default, clock);
        var clientEvents = new Recorder();
        var serverEvents = new Recorder { End = server };
        Run(client, clientEvents, server, serverEvents, () => serverEvents.Events.Count == 2 && clientEvents.Events.Count == 1);
        Assert.AreNotEqual(0, server.RemoteAddress(0)!.Value.Port);
        client.Close("bye");
        Run(client, clientEvents, server, serverEvents, () => server.ClientCount == 0);
        CollectionAssert.AreEqual(new[] { "Connecting 127.0.0.1 127.0.0.1", "ClientConnected 127.0.0.1 127.0.0.1", "ClientDisconnected  127.0.0.1" }, serverEvents.Events);
        CollectionAssert.AreEqual(new[] { "Connected ", "Disconnected " }, clientEvents.Events);
    }

    [TestMethod]
    [DataRow(GesNetworkTransport.Stream)]
    [DataRow(GesNetworkTransport.Message)]
    public void AWrappedAcceptorRefusesAnAddressBeforeTheHandshake(GesNetworkTransport transport)
    {
        var (listener, connector) = Transport(transport);
        var clock = new GesSystemClock();
        var refuses = true;
        var acceptor = new Refusing(listener, address => refuses && address.IsIn(GesNetworkAddress.Parse("127.0.0.0"), 8));
        using var server = new GesNetworkServerEnd(Game(), acceptor, clock);
        var serverEvents = new Recorder { End = server };
        using (var client = new GesNetworkClientEnd(Game(), connector, Options(transport), default, clock))
        {
            var clientEvents = new Recorder();
            Run(client, clientEvents, server, serverEvents, () => clientEvents.Events.Count == 1);
            CollectionAssert.AreEqual(new[] { "Disconnected " }, clientEvents.Events);
        }

        Assert.AreEqual(1, acceptor.Refused);
        Assert.IsEmpty(serverEvents.Events);
        Assert.AreEqual(0, server.ClientCount);

        refuses = false;
        using var allowed = new GesNetworkClientEnd(Game(), connector, Options(transport), default, clock);
        Run(allowed, new Recorder(), server, serverEvents, () => serverEvents.Events.Count == 2);
    }

    [TestMethod]
    [DataRow(GesNetworkTransport.Stream)]
    [DataRow(GesNetworkTransport.Message)]
    public void ClientsThatResetAtOnceDoNotStopTheListener(GesNetworkTransport transport)
    {
        var (listener, connector) = Transport(transport);
        var clock = new GesSystemClock();
        using var server = new GesNetworkServerEnd(Game(), listener, clock);
        var events = new Recorder();
        for (var index = 0; index < 200; index++)
        {
            server.Poll(ref events);
            using var reset = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                reset.Connect(IPAddress.Loopback, listener.LocalEndPoint.Port);
                reset.LingerState = new LingerOption(true, 0);
            }
            catch (SocketException)
            {
                // A full backlog may refuse the connection itself; the listener has to go on all the same.
            }
        }

        // Lets the listener meet every reset client before the next one comes.
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 300)
        {
            server.Poll(ref events);
            Thread.Sleep(1);
        }

        using var client = new GesNetworkClientEnd(Game(), connector, Options(transport), default, clock);
        var clientEvents = new Recorder();
        Run(client, clientEvents, server, new Recorder(), () => clientEvents.Events.Contains("Connected "));
    }

    private sealed class ManualClock : IGesClock
    {
        public long ElapsedMicroseconds { get; set; }
    }

    [TestMethod]
    public async Task AServerEndWithAWrappedAcceptorWaitsOnItsListener()
    {
        using var listener = WebSocketListener("127.0.0.1");
        var acceptor = new Refusing(listener, address => address.IsIn(GesNetworkAddress.Parse("203.0.113.0"), 24));
        // The server's time stands still, so before the last step only its sockets can end a wait.
        var clock = new ManualClock();
        using var server = new GesNetworkServerEnd(Game(), acceptor, clock);
        Assert.ThrowsExactly<ArgumentException>(() => server.Wait());
        Assert.ThrowsExactly<ArgumentNullException>(() => server.Wait(null!));
        var serverEvents = new Recorder();
        using var limit = new CancellationTokenSource(Limit);
        async Task WaitUntil(Func<bool> done)
        {
            while (!done())
            {
                await server.WaitAsync(listener, limit.Token);
                server.Poll(ref serverEvents);
            }
        }

        // A client of the refused address wakes the end, which never sees it.
        using var refused = await Connect(listener);
        Assert.AreEqual("101", await Upgrade(refused, "X-Forwarded-For: 203.0.113.7\r\n"));
        await WaitUntil(() => acceptor.Refused == 1);
        Assert.IsEmpty(serverEvents.Events);

        // The bytes of an accepted client wake it.
        var connector = GesNetworkSocketConnector.WebSocket(new Uri($"ws://127.0.0.1:{listener.LocalEndPoint.Port}/game"));
        using var client = new GesNetworkClientEnd(Game(), connector, Options(GesNetworkTransport.Message), default, new GesSystemClock());
        var clientEvents = new Recorder();
        Run(client, clientEvents, server, serverEvents, () => serverEvents.Events.Count == 2 && clientEvents.Events.Count == 1);
        client.Close("bye");
        client.Poll(ref clientEvents);
        await WaitUntil(() => server.ClientCount == 0);

        // Without further bytes the deadline ends it. A signal left over can end the first wait only.
        using var second = new GesNetworkClientEnd(Game(), connector, Options(GesNetworkTransport.Message), default, new GesSystemClock());
        var secondEvents = new Recorder();
        Run(second, secondEvents, server, serverEvents, () => server.ClientCount == 1 && secondEvents.Events.Count == 1);
        Assert.AreNotEqual(long.MaxValue, server.NextDeadline);
        clock.ElapsedMicroseconds = server.NextDeadline - 20_000;
        await server.WaitAsync(listener, limit.Token);
        await server.WaitAsync(listener, limit.Token);
        server.Wait(listener);
    }
}
