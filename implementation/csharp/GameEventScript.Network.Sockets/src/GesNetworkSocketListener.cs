// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using GameEventScript.Api;

namespace GameEventScript.Network.Sockets;

/// <summary>
/// Accepts TCP, WebSocket or UDP clients for a server. A background task accepts sockets and, for WebSocket, answers
/// the HTTP upgrade, or for UDP reads the shared socket, validates unknown addresses and routes each datagram to its
/// client; the host takes each ready client with <see cref="Accept"/> on its own thread. At most 64 clients wait or
/// upgrade at once, accepting pauses while they do, and one IP address holds at most 8 of them; its further sockets
/// are closed. Behind a trusted proxy the bound of 8 counts the address of the client. As an <see cref="IGesNetworkAcceptor"/> it accepts the clients of a server end.
/// </summary>
public sealed partial class GesNetworkSocketListener : IGesNetworkAcceptor
{
    private const int MaxRequestBytes = 16384;
    private const int PendingClients = 64;
    private const int PendingPerAddress = 8;
    private const int AcceptRetryMilliseconds = 50;
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

    private readonly TcpListener? _listener;
    private readonly GesBoundNetwork _network;
    private readonly GesNetworkOptions _options;
    private readonly string? _path;
    // The origins a WebSocket upgrade must name, or null to accept any.
    private readonly HashSet<string>? _origins;
    // The proxies whose X-Forwarded-For names the client of a WebSocket upgrade.
    private readonly GesNetworkSocketProxies _proxies;
    private readonly Channel<Pending> _pending = Channel.CreateBounded<Pending>(new BoundedChannelOptions(PendingClients) { SingleReader = true });
    // The places of the clients that wait or upgrade; accepting waits for one.
    private readonly SemaphoreSlim _places = new(PendingClients);
    // The waiting and upgrading clients of each IP address, under its own lock.
    private readonly Dictionary<GesNetworkAddress, int> _addresses = [];
    private readonly CancellationTokenSource _cancel = new();
    private bool _disposed;

    private GesNetworkSocketListener(IPEndPoint endPoint, GesBoundNetwork network, GesNetworkOptions options, GesNetworkTransport transport, string? path, HashSet<string>? origins = null, IEnumerable<string>? trustedProxies = null)
    {
        ArgumentNullException.ThrowIfNull(endPoint);
        _network = network ?? throw new ArgumentNullException(nameof(network));
        ArgumentNullException.ThrowIfNull(options);
        if (options.Transport != transport) throw new ArgumentException($"The options must use the {transport} transport.", nameof(options));
        if (options.InsecureTestKeySeed.HasValue) throw new ArgumentException("A socket transport refuses insecure test keys.", nameof(options));
        // Creating a connection checks the options, so a listener never accepts clients it cannot serve.
        _ = GesNetworkConnection.CreateServer(network, 0, options);
        _options = options;
        _path = path;
        _origins = origins;
        _proxies = new GesNetworkSocketProxies(trustedProxies);
        if (transport == GesNetworkTransport.Datagram)
        {
            LocalEndPoint = StartDatagrams(endPoint);
            return;
        }

        _listener = new TcpListener(endPoint);
        _listener.Start();
        LocalEndPoint = (IPEndPoint)_listener.LocalEndpoint;
        _ = Task.Run(AcceptLoopAsync);
    }

    internal GesNetworkSocketSignal Signal { get; } = new();

    /// <summary>Gets the address and port the listener accepts on, with the port the system chose for port 0.</summary>
    public IPEndPoint LocalEndPoint { get; }

    /// <summary>Starts accepting TCP clients for server connections of the stream transport.</summary>
    /// <param name="endPoint">The local address and port; port 0 lets the system choose.</param>
    /// <param name="network">The bound network of every session.</param>
    /// <param name="options">The options of every server connection, using <see cref="GesNetworkTransport.Stream"/>.</param>
    /// <returns>The listener.</returns>
    /// <exception cref="ArgumentException">The options use another transport, name an insecure test key seed or are out of range, or set no server security.</exception>
    /// <exception cref="SocketException">The address cannot be bound.</exception>
    public static GesNetworkSocketListener ListenTcp(IPEndPoint endPoint, GesBoundNetwork network, GesNetworkOptions options) =>
        new(endPoint, network, options, GesNetworkTransport.Stream, null);

    /// <summary>
    /// Starts accepting WebSocket clients for server connections of the message transport. The upgrade request head
    /// may be at most 16384 bytes long including its empty line; a longer one receives 400.
    /// </summary>
    /// <param name="endPoint">The local address and port; port 0 lets the system choose.</param>
    /// <param name="path">The request path clients upgrade on, starting with <c>/</c>; other paths receive 404.</param>
    /// <param name="network">The bound network of every session.</param>
    /// <param name="options">The options of every server connection, using <see cref="GesNetworkTransport.Message"/>.</param>
    /// <param name="allowedOrigins">
    /// The origins browsers may upgrade from, such as <c>https://game.example</c>, compared without regard to ASCII
    /// case; an upgrade without exactly one <c>Origin</c> header naming one of them receives 403 and is closed. Null, the
    /// default, accepts every origin, as clients outside a browser send none.
    /// </param>
    /// <param name="trustedProxies">
    /// The addresses, such as <c>10.0.0.5</c>, and networks, such as <c>10.0.0.0/8</c>, of the proxies in front of this listener.
    /// For an upgrade from one of them the address of the client is the one it forwards in <c>X-Forwarded-For</c>, through
    /// several trusted proxies if need be. Every address in the list can claim any client address, so name only the proxies
    /// themselves, never a network that clients share. Null, the default, reads no header.
    /// </param>
    /// <returns>The listener. It speaks plain <c>ws</c>; a browser client needs <c>wss</c> through a TLS-terminating proxy.</returns>
    /// <exception cref="ArgumentException">The path does not start with <c>/</c>; the allowed origins are empty or hold an empty origin or one with characters other than visible ASCII; a trusted proxy is no address or network; or the options use another transport, name an insecure test key seed or are out of range, or set no server security.</exception>
    /// <exception cref="SocketException">The address cannot be bound.</exception>
    public static GesNetworkSocketListener ListenWebSocket(IPEndPoint endPoint, string path, GesBoundNetwork network, GesNetworkOptions options, IEnumerable<string>? allowedOrigins = null, IEnumerable<string>? trustedProxies = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!path.StartsWith('/')) throw new ArgumentException("The path starts with '/'.", nameof(path));
        return new(endPoint, network, options, GesNetworkTransport.Message, path, Origins(allowedOrigins), trustedProxies);
    }

    // The checked allowlist of origins in ASCII lowercase, or null without one.
    internal static HashSet<string>? Origins(IEnumerable<string>? allowedOrigins)
    {
        if (allowedOrigins == null) return null;
        var origins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var origin in allowedOrigins)
        {
            if (!VisibleAscii(origin)) throw new ArgumentException("An allowed origin is a nonempty text of visible ASCII characters.", nameof(allowedOrigins));
            origins.Add(origin.ToLowerInvariant());
        }

        if (origins.Count == 0) throw new ArgumentException("The allowed origins name at least one origin; pass null to accept every origin.", nameof(allowedOrigins));
        return origins;
    }

    /// <summary>
    /// Takes the next client that is ready, without blocking, and creates its server connection at
    /// <paramref name="now"/>. Call <see cref="GesNetworkSocketSession.Update"/> to run it.
    /// </summary>
    /// <param name="now">The current time in microseconds, from which the connection's timeout runs.</param>
    /// <returns>The session of the client, or null when no client is ready.</returns>
    /// <exception cref="ObjectDisposedException">The listener is disposed.</exception>
    public GesNetworkSocketSession? Accept(long now)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_pending.Reader.TryRead(out var pending)) return null;
        Leave(pending.Address);
        var connection = GesNetworkConnection.CreateServer(_network, now, _options);
        if (pending.Peer != null) return GesNetworkSocketSession.FromPeer(connection, pending.Peer, Signal, pending.Address);
        return pending.WebSocket != null
            ? GesNetworkSocketSession.FromWebSocket(connection, pending.WebSocket, pending.Owner!, Signal, pending.Address)
            : GesNetworkSocketSession.FromStream(connection, pending.Stream!, pending.Owner!, Signal, pending.Address);
    }

    IGesNetworkLink? IGesNetworkAcceptor.Accept(long now) => Accept(now);

    /// <summary>
    /// Stops accepting and closes every client not yet taken. TCP and WebSocket sessions already taken stay open; UDP
    /// sessions share the listener's socket, so they stop carrying packets and their connections time out.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cancel.Cancel();
        _listener?.Stop();
        StopDatagrams();
        _pending.Writer.TryComplete();
        while (_pending.Reader.TryRead(out var pending)) pending.Dispose();
        _cancel.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (true)
            {
                await _places.WaitAsync(_cancel.Token).ConfigureAwait(false);
                TcpClient client;
                try
                {
                    client = await _listener!.AcceptTcpClientAsync(_cancel.Token).ConfigureAwait(false);
                }
                catch (SocketException) when (!_cancel.IsCancellationRequested)
                {
                    // A client that left before it was accepted, or no free socket: the listener goes on after a moment.
                    _places.Release();
                    await Task.Delay(AcceptRetryMilliseconds, _cancel.Token).ConfigureAwait(false);
                    continue;
                }
                catch
                {
                    _places.Release();
                    throw;
                }

                // A client that has reset its connection already fails here; it must not stop the listener.
                if (!TryPrepare(client, out var stream, out var address))
                {
                    _places.Release();
                    client.Dispose();
                    continue;
                }

                // All clients of a trusted proxy share its address, so they count for their own once the request names it.
                var proxied = address is { } peer && _proxies.Trusts(peer);
                if (!Enter(proxied ? null : address))
                {
                    _places.Release();
                    client.Dispose();
                    continue;
                }

                if (_path == null) Offer(new Pending(client, stream, null, null, address));
                else _ = UpgradeAsync(client, stream, address, proxied);
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The listener stopped.
        }
    }

    // Takes the stream and the address of an accepted client; false when its connection has ended by now.
    private static bool TryPrepare(TcpClient client, out NetworkStream stream, out GesNetworkAddress? address)
    {
        stream = null!;
        address = null;
        try
        {
            client.NoDelay = true;
            address = GesNetworkSocketProxies.Address(client.Client.RemoteEndPoint);
            stream = client.GetStream();
            return true;
        }
        catch (Exception exception) when (exception is SocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            return false;
        }
    }

    // Queues a client that holds a place; a disposed listener closes it.
    private void Offer(Pending pending)
    {
        if (_pending.Writer.TryWrite(pending))
        {
            Signal.Set();
            return;
        }

        Leave(pending.Address);
        pending.Dispose();
    }

    // Counts a client of the address; false when the address already holds its limit or the listener is disposed.
    private bool Enter(GesNetworkAddress? client)
    {
        if (client is not { WithoutPort: var address }) return !_disposed;
        lock (_addresses)
        {
            if (_disposed) return false;
            _addresses.TryGetValue(address, out var count);
            if (count >= PendingPerAddress) return false;
            _addresses[address] = count + 1;
            return true;
        }
    }

    // Gives back the place of a client that no longer waits or upgrades.
    private void Leave(GesNetworkAddress? client)
    {
        if (client is { WithoutPort: var address })
        {
            lock (_addresses)
            {
                if (_addresses.TryGetValue(address, out var count))
                {
                    if (count <= 1) _addresses.Remove(address);
                    else _addresses[address] = count - 1;
                }
            }
        }

        _places.Release();
    }

    // Answers the upgrade of a client. One behind a trusted proxy counts for no address until its request head names its own.
    private async Task UpgradeAsync(TcpClient client, NetworkStream stream, GesNetworkAddress? address, bool proxied)
    {
        var counted = proxied ? null : address;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token);
            timeout.CancelAfter(GesNetworkSocketTimeouts.Upgrade);
            var request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
            var response = request == null ? Status(400, "Bad Request") : Answer(request, _path!, _origins);
            if (response.Upgrade && proxied)
            {
                address = _proxies.Client(address!.Value, request!);
                if (Enter(address)) counted = address;
                else response = Status(429, "Too Many Requests");
            }

            await stream.WriteAsync(Encoding.ASCII.GetBytes(response.Text), timeout.Token).ConfigureAwait(false);
            if (!response.Upgrade)
            {
                Leave(counted);
                client.Dispose();
                return;
            }

            var socket = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.Zero);
            Offer(new Pending(client, stream, socket, null, address));
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            Leave(counted);
            client.Dispose();
        }
    }

    // Reads the request head byte by byte, so no WebSocket byte after it is consumed; null when it is too long or
    // the stream ends first.
    private static async Task<string?> ReadRequestAsync(Stream stream, CancellationToken cancellationToken)
    {
        var bytes = new byte[MaxRequestBytes];
        var length = 0;
        while (length < MaxRequestBytes)
        {
            if (await stream.ReadAsync(bytes.AsMemory(length, 1), cancellationToken).ConfigureAwait(false) == 0) return null;
            length++;
            if (length >= 4 && bytes[length - 4] == '\r' && bytes[length - 3] == '\n' && bytes[length - 2] == '\r' && bytes[length - 1] == '\n')
                return Encoding.ASCII.GetString(bytes, 0, length);
        }

        return null;
    }

    internal static (string Text, bool Upgrade) Answer(string request, string path, HashSet<string>? origins = null)
    {
        var lines = request.Split("\r\n");
        var start = lines[0].Split(' ');
        if (start.Length != 3 || start[0] != "GET" || !start[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return Status(400, "Bad Request");
        var target = start[1];
        var query = target.IndexOf('?');
        if ((query < 0 ? target : target[..query]) != path) return Status(404, "Not Found");
        string? upgrade = null, connection = null, version = null, key = null, origin = null;
        var originCount = 0;
        foreach (var line in lines.AsSpan(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase)) upgrade = value;
            else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase)) connection = value;
            else if (name.Equals("Sec-WebSocket-Version", StringComparison.OrdinalIgnoreCase)) version = value;
            else if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase)) key = value;
            else if (name.Equals("Origin", StringComparison.OrdinalIgnoreCase))
            {
                origin = value;
                originCount++;
            }
        }

        if (!"websocket".Equals(upgrade, StringComparison.OrdinalIgnoreCase)
            || connection == null
            || !connection.Split(',').Any(token => token.Trim().Equals("Upgrade", StringComparison.OrdinalIgnoreCase))
            || key == null)
            return Status(400, "Bad Request");
        // Only visible ASCII compares, without regard to ASCII case, so no other case folding can match an origin.
        if (origins != null && (originCount != 1 || !VisibleAscii(origin) || !origins.Contains(origin!.ToLowerInvariant()))) return Status(403, "Forbidden");
        if (version != "13") return ("HTTP/1.1 426 Upgrade Required\r\nSec-WebSocket-Version: 13\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", false);
        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + WebSocketGuid)));
        return ($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n", true);
    }

    private static bool VisibleAscii(string? text) => !string.IsNullOrEmpty(text) && text.All(character => character is >= '!' and <= '~');

    private static (string Text, bool Upgrade) Status(int code, string reason) =>
        ($"HTTP/1.1 {code} {reason}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", false);

    // A client that waits for the host, holding a place of its address.
    private readonly record struct Pending(TcpClient? Owner, NetworkStream? Stream, WebSocket? WebSocket, GesNetworkDatagramPeer? Peer, GesNetworkAddress? Address) : IDisposable
    {
        public void Dispose()
        {
            WebSocket?.Dispose();
            Owner?.Dispose();
            Peer?.Discard();
        }
    }
}
