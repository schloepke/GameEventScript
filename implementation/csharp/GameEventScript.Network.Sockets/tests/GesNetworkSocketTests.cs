// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Network.Sockets;

namespace GameEventScript.Tests.Native.Network;

[TestClass]
public sealed class GesNetworkSocketTests
{
    private const string Source = """
        wire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }
        wire messages Commands as (Move)
        message Move(x: :Number integer between 0 and 255)

        network :Game as {
          client sends Commands reliable
          server sends :Blob reliable
        }
        """;

    private const int Commands = 0;
    private const int Blob = 1;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private static long Now => Clock.Elapsed.Ticks / 10;

    private static GesBoundNetwork Game() => GesSchemaSet.Parse(Source).Network("Game").Bind();

    private static IPEndPoint Loopback => new(IPAddress.Loopback, 0);

    private static readonly GesNetworkKey ServerKey = GesNetworkKey.FromPrivateKey(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray());

    private static GesNetworkOptions Options(GesNetworkTransport transport) => new() { Transport = transport, ClientSecurity = GesNetworkClientSecurity.None, ServerSecurity = GesNetworkServerSecurity.None };

    private static GesNetworkOptions SecureServer(GesNetworkTransport transport) => new() { Transport = transport, ServerSecurity = GesNetworkServerSecurity.Key(ServerKey) };

    private static GesNetworkOptions SecureClient(GesNetworkTransport transport) => new() { Transport = transport, ClientSecurity = GesNetworkClientSecurity.Pinned(ServerKey.PublicKey) };

    private static string? Next(GesNetworkConnection connection)
    {
        var next = connection.NextEvent();
        return next.Kind switch
        {
            GesNetworkEventKind.None => null,
            GesNetworkEventKind.Connecting => "connecting " + Encoding.UTF8.GetString(next.Payload),
            GesNetworkEventKind.Connected => "connected",
            GesNetworkEventKind.Message => $"message {next.Route} {Convert.ToHexString(next.Payload)}",
            _ => $"closed {next.Code} {(next.ByPeer ? "peer" : "local")}",
        };
    }

    // Updates the sessions until the session's next event arrives.
    private static string Await(GesNetworkSocketSession session, params GesNetworkSocketSession[] others)
    {
        var deadline = Clock.Elapsed + Limit;
        while (Clock.Elapsed < deadline)
        {
            foreach (var other in others) other.Update(Now);
            session.Update(Now);
            if (Next(session.Connection) is { } next) return next;
            Thread.Sleep(1);
        }

        throw new AssertFailedException("No event arrived in time.");
    }

    // Updates the given client sessions, which a datagram handshake needs, until the listener offers a client.
    private static GesNetworkSocketSession AcceptOne(GesNetworkSocketListener listener, params GesNetworkSocketSession[] clients)
    {
        var deadline = Clock.Elapsed + Limit;
        while (Clock.Elapsed < deadline)
        {
            foreach (var client in clients) client.Update(Now);
            if (listener.Accept(Now) is { } session) return session;
            Thread.Sleep(1);
        }

        throw new AssertFailedException("No client was accepted in time.");
    }

    private static byte[] Bytes(int length)
    {
        var bytes = new byte[length];
        for (var index = 0; index < length; index++) bytes[index] = (byte)(index * 7 + 3);
        return bytes;
    }

    private static void RoundTrip(GesNetworkSocketSession client, GesNetworkSocketSession server)
    {
        Assert.AreEqual("connecting tok", Await(server, client));
        server.Connection.Accept();
        Assert.AreEqual("connected", Await(server, client));
        Assert.AreEqual("connected", Await(client, server));

        var command = new byte[] { 1 };
        Assert.AreEqual(GesNetworkSendStatus.Queued, client.Connection.Send(Commands, command));
        Assert.AreEqual("message 0 01", Await(server, client));

        // Larger than one packet, so the message arrives in fragments.
        var blob = Bytes(6000);
        Assert.AreEqual(GesNetworkSendStatus.Queued, server.Connection.Send(Blob, blob));
        Assert.AreEqual("message 1 " + Convert.ToHexString(blob), Await(client, server));

        server.Connection.Close("bye");
        Assert.AreEqual("closed network.closed local", Next(server.Connection));
        Assert.AreEqual("closed network.closed peer", Await(client, server));
    }

    [TestMethod]
    public async Task TcpCarriesASession()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenTcp(Loopback, network, Options(GesNetworkTransport.Stream));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Stream));
        using var client = await GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        using var server = AcceptOne(listener);
        RoundTrip(client, server);
    }

    [TestMethod]
    public async Task WebSocketCarriesASession()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, Options(GesNetworkTransport.Message));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Message));
        var uri = new Uri($"ws://127.0.0.1:{listener.LocalEndPoint.Port}/game?room=1");
        using var client = await GesNetworkSocketSession.ConnectWebSocketAsync(uri, connection);
        using var server = AcceptOne(listener);
        RoundTrip(client, server);
    }

    [TestMethod]
    public async Task UdpCarriesASession()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenUdp(Loopback, network, Options(GesNetworkTransport.Datagram));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Datagram));
        using var client = await GesNetworkSocketSession.ConnectUdpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        using var server = AcceptOne(listener, client);
        RoundTrip(client, server);
    }

    [TestMethod]
    public async Task TcpCarriesAnEncryptedSession()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenTcp(Loopback, network, SecureServer(GesNetworkTransport.Stream));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, SecureClient(GesNetworkTransport.Stream));
        using var client = await GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        using var server = AcceptOne(listener);
        RoundTrip(client, server);
        Assert.AreEqual(GesNetworkSecurity.Verified, connection.Security);
    }

    [TestMethod]
    public async Task UdpCarriesAnEncryptedSession()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenUdp(Loopback, network, SecureServer(GesNetworkTransport.Datagram));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, SecureClient(GesNetworkTransport.Datagram));
        using var client = await GesNetworkSocketSession.ConnectUdpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        using var server = AcceptOne(listener, client);
        RoundTrip(client, server);
        Assert.AreEqual(GesNetworkSecurity.Verified, connection.Security);
    }

    [TestMethod]
    public void AListenerNeedsAServerSecurity()
    {
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenTcp(Loopback, Game(), new GesNetworkOptions { Transport = GesNetworkTransport.Stream }));
    }

    [TestMethod]
    public async Task SocketTransportsRefuseInsecureTestKeys()
    {
        var network = Game();
        var server = new GesNetworkOptions { Transport = GesNetworkTransport.Stream, ServerSecurity = GesNetworkServerSecurity.Key(ServerKey), InsecureTestKeySeed = 1 };
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenTcp(Loopback, network, server));
        server.Transport = GesNetworkTransport.Datagram;
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenUdp(Loopback, network, server));
        foreach (var transport in new[] { GesNetworkTransport.Stream, GesNetworkTransport.Message, GesNetworkTransport.Datagram })
        {
            var options = SecureClient(transport);
            options.InsecureTestKeySeed = 1;
            var connection = GesNetworkConnection.CreateClient(network, default, Now, options);
            Assert.IsTrue(connection.UsesInsecureTestKeys);
            await Assert.ThrowsExactlyAsync<ArgumentException>(() => transport switch
            {
                GesNetworkTransport.Stream => GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", 1, connection),
                GesNetworkTransport.Message => GesNetworkSocketSession.ConnectWebSocketAsync(new Uri("ws://127.0.0.1:1/game"), connection),
                _ => GesNetworkSocketSession.ConnectUdpAsync("127.0.0.1", 1, connection),
            });
        }
    }

    [TestMethod]
    public async Task UdpValidatesAnUnknownAddressWithoutState()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenUdp(Loopback, network, Options(GesNetworkTransport.Datagram));
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        await socket.ConnectAsync(listener.LocalEndPoint);
        var buffer = new byte[2048];

        // Anything but a full-size hello is dropped without an answer.
        await socket.SendAsync(new byte[] { 3, 0, 0, 0 }, SocketFlags.None);
        var hello = new byte[2048];
        var length = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Datagram)).Transmit(hello);
        Assert.AreEqual(1200, length);
        await socket.SendAsync(hello.AsMemory(0, length), SocketFlags.None);
        using var timeout = new CancellationTokenSource(Limit);
        var received = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
        Assert.AreEqual(GesNetworkCookies.RetryBytes, received);
        Assert.AreEqual(2, buffer[0]);
        Assert.AreEqual(24, buffer[1]);
        Assert.IsNull(listener.Accept(Now));
    }

    [TestMethod]
    public async Task AClosedUdpSessionReleasesItsAddress()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenUdp(Loopback, network, Options(GesNetworkTransport.Datagram));
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(Loopback);
        await socket.ConnectAsync(listener.LocalEndPoint);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Datagram));
            using var server = await Handshake(socket, connection, listener);
            server.Connection.Refuse("full");
            server.Update(Now);
            Assert.AreEqual(GesNetworkState.Closed, server.Connection.State);
            var deadline = Clock.Elapsed + Limit;
            var buffer = new byte[2048];
            while (connection.State != GesNetworkState.Closed && Clock.Elapsed < deadline)
            {
                using var timeout = new CancellationTokenSource(Limit);
                var length = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
                connection.Receive(buffer.AsSpan(0, length), Now);
            }

            Assert.AreEqual(GesNetworkState.Closed, connection.State);
        }
    }

    // Runs the client side of a datagram handshake by hand on a socket until the listener offers the server session.
    private static async Task<GesNetworkSocketSession> Handshake(Socket socket, GesNetworkConnection connection, GesNetworkSocketListener listener)
    {
        var buffer = new byte[2048];
        var deadline = Clock.Elapsed + Limit;
        while (Clock.Elapsed < deadline)
        {
            int length;
            while ((length = connection.Transmit(buffer)) > 0) await socket.SendAsync(buffer.AsMemory(0, length), SocketFlags.None);
            if (listener.Accept(Now) is { } session)
            {
                Assert.AreEqual("connecting tok", Await(session));
                return session;
            }

            if (socket.Available > 0)
            {
                length = await socket.ReceiveAsync(buffer, SocketFlags.None);
                connection.Receive(buffer.AsSpan(0, length), Now);
            }

            connection.Advance(Now);
            Thread.Sleep(1);
        }

        throw new AssertFailedException("No client was accepted in time.");
    }

    [TestMethod]
    public async Task AnAddressHoldsAtMostEightWaitingClients()
    {
        using var listener = GesNetworkSocketListener.ListenTcp(Loopback, Game(), Options(GesNetworkTransport.Stream));
        var clients = new List<TcpClient>();
        try
        {
            for (var index = 0; index < 10; index++)
            {
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, listener.LocalEndPoint.Port);
                clients.Add(client);
            }

            // The listener closes the ninth and tenth socket and keeps eight for the host.
            Assert.AreEqual(0, await ReadEnd(clients[8]));
            Assert.AreEqual(0, await ReadEnd(clients[9]));
            var sessions = new List<GesNetworkSocketSession>();
            var deadline = Stopwatch.StartNew();
            while (sessions.Count < 8 && deadline.Elapsed < Limit)
            {
                if (listener.Accept(Now) is { } session) sessions.Add(session);
                else Thread.Sleep(1);
            }

            Assert.HasCount(8, sessions);
            Assert.IsNull(listener.Accept(Now));
            foreach (var session in sessions) session.Dispose();

            // Taken clients give their places back.
            using var another = new TcpClient();
            await another.ConnectAsync(IPAddress.Loopback, listener.LocalEndPoint.Port);
            AcceptOne(listener).Dispose();
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    [TestMethod]
    public async Task UpgradingClientsCountForTheirAddress()
    {
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", Game(), Options(GesNetworkTransport.Message));
        var clients = new List<TcpClient>();
        try
        {
            for (var index = 0; index < 9; index++)
            {
                var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, listener.LocalEndPoint.Port);
                clients.Add(client);
            }

            // Eight sockets wait in their upgrade without sending a request; the ninth is closed.
            Assert.AreEqual(0, await ReadEnd(clients[8]));
            Assert.IsNull(listener.Accept(Now));
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
        }
    }

    // Reads until the server ends the socket and returns the number of bytes read.
    private static async Task<int> ReadEnd(TcpClient client)
    {
        using var timeout = new CancellationTokenSource(Limit);
        var buffer = new byte[64];
        var total = 0;
        try
        {
            int read;
            while ((read = await client.GetStream().ReadAsync(buffer, timeout.Token)) > 0) total += read;
        }
        catch (IOException)
        {
            // A reset ends the socket too.
        }

        return total;
    }

    [TestMethod]
    public async Task ASlowPeerFillsTheSendQueue()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenTcp(Loopback, network, Options(GesNetworkTransport.Stream));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Stream));
        using var client = await GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        using var server = AcceptOne(listener);
        Assert.AreEqual("connecting tok", Await(server, client));
        server.Connection.Accept();
        Assert.AreEqual("connected", Await(server, client));
        Assert.AreEqual("connected", Await(client, server));

        // The client stops reading, so the socket fills and the session must leave further packets in the connection.
        var blob = Bytes(1000);
        var deadline = Clock.Elapsed + Limit;
        for (long sent = 0; sent < 64L << 20 && Clock.Elapsed < deadline; sent += blob.Length)
        {
            server.Update(Now);
            var status = server.Connection.Send(Blob, blob);
            if (status == GesNetworkSendStatus.QueueFull)
            {
                // The close packet leaves past the full socket's bound and reaches the client behind every queued message.
                // Large socket buffers, as on Linux, hold more messages than the frame limit lets in at once; the
                // client's session leaves them unread until its frame bucket refills.
                server.Connection.Close("done");
                server.Transmit();
                var last = "";
                while (!last.StartsWith("closed", StringComparison.Ordinal) && Clock.Elapsed < deadline + Limit) last = Await(client, server);
                Assert.AreEqual("closed network.closed peer", last);
                return;
            }

            Assert.AreEqual(GesNetworkSendStatus.Queued, status);
        }

        Assert.Fail("The send queue never filled.");
    }

    [TestMethod]
    public async Task TheEndOfTheTransportClosesTheConnection()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenTcp(Loopback, network, Options(GesNetworkTransport.Stream));
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Stream));
        var client = await GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", listener.LocalEndPoint.Port, connection);
        using var server = AcceptOne(listener);
        Assert.AreEqual("connecting tok", Await(server, client));
        client.Dispose();
        Assert.AreEqual("closed network.transportClosed local", Await(server));
    }

    [TestMethod]
    public async Task AWebSocketTextMessageIsMalformed()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, Options(GesNetworkTransport.Message));
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{listener.LocalEndPoint.Port}/game"), CancellationToken.None);
        using var server = AcceptOne(listener);
        await socket.SendAsync("hello"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
        Assert.AreEqual("closed network.malformed local", Await(server));
    }

    [TestMethod]
    public async Task AnOversizedWebSocketMessageIsTooLarge()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, Options(GesNetworkTransport.Message));
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{listener.LocalEndPoint.Port}/game"), CancellationToken.None);
        using var server = AcceptOne(listener);
        await socket.SendAsync(new byte[16385], WebSocketMessageType.Binary, true, CancellationToken.None);
        Assert.AreEqual("closed network.packetTooLarge local", Await(server));
    }

    [TestMethod]
    public async Task AnOversizedDatagramIsTooLarge()
    {
        var network = Game();
        using var listener = GesNetworkSocketListener.ListenUdp(Loopback, network, Options(GesNetworkTransport.Datagram));
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(Loopback);
        await socket.ConnectAsync(listener.LocalEndPoint);
        var connection = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Datagram));
        using var server = await Handshake(socket, connection, listener);
        await socket.SendAsync(new byte[server.Connection.MaxPacketBytes + 100], SocketFlags.None);
        Assert.AreEqual("closed network.packetTooLarge local", Await(server));
    }

    [TestMethod]
    public async Task AWebSocketUpgradeWithoutAnAnswerTimesOut()
    {
        // The server accepts the connection but never answers the upgrade.
        var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        try
        {
            var port = ((IPEndPoint)silent.LocalEndpoint).Port;
            using var socket = new ClientWebSocket();
            var connect = GesNetworkSocketSession.ConnectWebSocketAsync(socket, new Uri($"ws://127.0.0.1:{port}/game"), TimeSpan.FromMilliseconds(200), CancellationToken.None);
            using var accepted = await silent.AcceptTcpClientAsync();
            await Assert.ThrowsExactlyAsync<WebSocketException>(() => connect);
        }
        finally
        {
            silent.Stop();
        }
    }

    [TestMethod]
    public async Task ATcpConnectOutOfTimeTimesOut()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;

            // A limit that has run out ends connecting as a timeout.
            using var late = new TcpClient();
            var error = await Assert.ThrowsExactlyAsync<SocketException>(() => GesNetworkSocketSession.ConnectTcpAsync(late, "127.0.0.1", port, TimeSpan.Zero, CancellationToken.None));
            Assert.AreEqual(SocketError.TimedOut, error.SocketErrorCode);

            // A cancellation by the caller stays one.
            using var cancelled = new TcpClient();
            using var cancel = new CancellationTokenSource();
            await cancel.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => GesNetworkSocketSession.ConnectTcpAsync(cancelled, "127.0.0.1", port, Limit, cancel.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [TestMethod]
    public async Task AnotherPathIsNotFound()
    {
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", Game(), Options(GesNetworkTransport.Message));
        using var socket = new ClientWebSocket();
        var failure = await Assert.ThrowsExactlyAsync<WebSocketException>(
            () => socket.ConnectAsync(new Uri($"ws://127.0.0.1:{listener.LocalEndPoint.Port}/other"), CancellationToken.None));
        StringAssert.Contains(failure.Message, "404");
        Assert.IsNull(listener.Accept(Now));
    }

    [TestMethod]
    public void TheUpgradeAnswerFollowsRfc6455()
    {
        const string request = "GET /game HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: keep-alive, Upgrade\r\n"
            + "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n";
        var (text, upgrade) = GesNetworkSocketListener.Answer(request, "/game");
        Assert.IsTrue(upgrade);
        StringAssert.Contains(text, "Sec-WebSocket-Accept: s3pPLMBiTxaQ9kYGzzhZRbK+xOo=\r\n");
        Assert.IsFalse(GesNetworkSocketListener.Answer(request.Replace("Version: 13", "Version: 8"), "/game").Upgrade);
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(request.Replace("Version: 13", "Version: 8"), "/game").Text, "HTTP/1.1 426");
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(request.Replace("Upgrade: websocket\r\n", ""), "/game").Text, "HTTP/1.1 400");
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(request.Replace("GET", "POST"), "/game").Text, "HTTP/1.1 400");
    }

    [TestMethod]
    public void TheOriginAllowlistRefusesOtherOrigins()
    {
        const string request = "GET /game HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
            + "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\r\n";
        var origins = GesNetworkSocketListener.Origins(["https://Game.example"]);
        string With(string headers) => request.Replace("Host: x\r\n", "Host: x\r\n" + headers);
        Assert.IsTrue(GesNetworkSocketListener.Answer(With("Origin: https://game.example\r\n"), "/game", origins).Upgrade);
        Assert.IsTrue(GesNetworkSocketListener.Answer(With("origin:  HTTPS://Game.Example \r\n"), "/game", origins).Upgrade);
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(request, "/game", origins).Text, "HTTP/1.1 403 Forbidden\r\n");
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(With("Origin: https://other.example\r\n"), "/game", origins).Text, "HTTP/1.1 403");
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(With("Origin: https://game.example:8443\r\n"), "/game", origins).Text, "HTTP/1.1 403");
        // U+017F folds to `S` in invariant upper case; only ASCII compares without regard to case.
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(With("Origin: https://game.example\u017f\r\n"), "/game", GesNetworkSocketListener.Origins(["https://game.examples"])).Text, "HTTP/1.1 403");
        StringAssert.StartsWith(
            GesNetworkSocketListener.Answer(With("Origin: https://game.example\r\nOrigin: https://game.example\r\n"), "/game", origins).Text, "HTTP/1.1 403");
        // The path and the request itself are checked first; without an allowlist every origin upgrades.
        StringAssert.StartsWith(GesNetworkSocketListener.Answer(request, "/other", origins).Text, "HTTP/1.1 404");
        Assert.IsTrue(GesNetworkSocketListener.Answer(With("Origin: https://other.example\r\n"), "/game").Upgrade);
    }

    [TestMethod]
    public async Task AWebSocketListenerChecksTheOriginOfAnUpgrade()
    {
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", Game(), Options(GesNetworkTransport.Message), ["https://game.example"]);
        var uri = new Uri($"ws://127.0.0.1:{listener.LocalEndPoint.Port}/game");
        using (var refused = new ClientWebSocket())
        {
            refused.Options.SetRequestHeader("Origin", "https://other.example");
            var failure = await Assert.ThrowsExactlyAsync<WebSocketException>(() => refused.ConnectAsync(uri, CancellationToken.None));
            StringAssert.Contains(failure.Message, "403");
        }

        using (var missing = new ClientWebSocket())
        {
            var failure = await Assert.ThrowsExactlyAsync<WebSocketException>(() => missing.ConnectAsync(uri, CancellationToken.None));
            StringAssert.Contains(failure.Message, "403");
        }

        using var allowed = new ClientWebSocket();
        allowed.Options.SetRequestHeader("Origin", "https://game.example");
        using var cancel = new CancellationTokenSource(Limit);
        await allowed.ConnectAsync(uri, cancel.Token);
        Assert.AreEqual(WebSocketState.Open, allowed.State);
    }

    [TestMethod]
    public void TheAllowedOriginsMustBeVisibleAscii()
    {
        var network = Game();
        var options = Options(GesNetworkTransport.Message);
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, options, []));
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, options, [""]));
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, options, ["https://a.example b"]));
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", network, options, ["https://ä.example"]));
    }

    [TestMethod]
    public async Task AnUpgradeHeadMayBeSixteenKibibytesLong()
    {
        using var listener = GesNetworkSocketListener.ListenWebSocket(Loopback, "/game", Game(), Options(GesNetworkTransport.Message));
        const string start = "GET /game HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
            + "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\nCookie: ";
        async Task<string> StatusOf(int length)
        {
            var head = start + new string('a', length - start.Length - 4) + "\r\n\r\n";
            Assert.AreEqual(length, head.Length);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, listener.LocalEndPoint.Port);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
            var answer = new byte[64];
            var read = 0;
            using var cancel = new CancellationTokenSource(Limit);
            while (read < 12)
            {
                var count = await stream.ReadAsync(answer.AsMemory(read), cancel.Token);
                if (count == 0) break;
                read += count;
            }

            return Encoding.ASCII.GetString(answer, 0, read)[..12];
        }

        Assert.AreEqual("HTTP/1.1 101", await StatusOf(16384));
        Assert.AreEqual("HTTP/1.1 400", await StatusOf(16385));
    }

    [TestMethod]
    public async Task TheTransportMustMatch()
    {
        var network = Game();
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenTcp(Loopback, network, Options(GesNetworkTransport.Message)));
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenWebSocket(Loopback, "game", network, Options(GesNetworkTransport.Message)));
        var message = GesNetworkConnection.CreateClient(network, "tok"u8, Now, Options(GesNetworkTransport.Message));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => GesNetworkSocketSession.ConnectTcpAsync("127.0.0.1", 1, message));
        var server = GesNetworkConnection.CreateServer(network, Now, Options(GesNetworkTransport.Message));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => GesNetworkSocketSession.ConnectWebSocketAsync(new Uri("ws://127.0.0.1:1/"), server));
        Assert.ThrowsExactly<ArgumentException>(() => GesNetworkSocketListener.ListenUdp(Loopback, network, Options(GesNetworkTransport.Stream)));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => GesNetworkSocketSession.ConnectUdpAsync("127.0.0.1", 1, message));
    }
}
