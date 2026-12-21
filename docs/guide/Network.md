<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Connect a client and a server

> **Since: 0.6.0**

A `network` declaration in a [schema](Schemas.md) names which records a client and a server
exchange and how each one is delivered. A session carries those records between the two sides over
a TCP stream, a WebSocket, UDP datagrams or an in-process transport, in as few bits as their schema
allows and states only as far as they changed.

From the declaration, `ges schema generate` writes a typed client and a typed server: you send and
publish records and receive them in one handler method per route, without route numbers, buffers or
bytes. Everything runs on your thread when you poll; nothing starts a thread or reads a clock behind
your back. This guide declares a network, generates its code, connects two sides in one process and
then on two machines over TCP. [Without generated code](#8-without-generated-code) shows the layers below.
[GES network](../../specs/Network.md) defines the exact rules.

## 1. Declare a network

Add a network to a schema source, for example `game.gess`:

```gess
wire schema :World as {
  tick: :Number integer between 0 and 65535
  x: :Number between 0 and 100 step 0.5
}

wire messages Commands as (Move, Fire)
message Move(x: :Number between 0 and 100 step 0.5)
message Fire()

network :Game as {
  client sends Commands reliable
  server publishes :World latest at most every 50ms
}
```

```bash
ges schema check game.gess
```

Each line is a route. `client` routes go from the client to the server, `server` routes the other
way. `sends` delivers messages; `publishes` makes the route a topic whose state the receiver keeps.
The class says how a route is delivered:

| Class | Delivery |
| --- | --- |
| `reliable` | every message, complete and in order |
| `latest` | only the newest message; an unsent older one is replaced |
| `bulk` | every message, complete and in order, after all other traffic |

`at most every` documents how often a topic should be updated; generated code exposes it as a
constant, such as `Game.ServerPublishesWorldEveryMicroseconds`.

### Text that people type

> **Since: Unreleased**

A name typed as `"Hornet "` means `Hornet`. A network with `trim text from client` says that for every Text of its client;
`untrimmed` excepts the types where a space at the end counts, such as a chat line:

```gess
wire message Chat(text: :Text max 128 untrimmed)
wire message Rename(name: :Text max 24)

network :Lobby as {
  trim text from client
  client sends Rename reliable
  client sends Chat reliable
}
```

Let the form trim what it takes over, with the same function in every language, before it checks the length and sends:
`GesSchemaValues.TrimText(input)` in C#, `GesSchemaValues.trimText(input)` in Swift and `GesSchemaEncoder.trimText(input)` from
`@gameeventscript/runtime/encode` in TypeScript. Do not use the trim function of the platform: they differ in what they take for
white space. [Untrimmed text](../../specs/Schemas.md#untrimmed-text) has the rules.

The server trims again when it receives, so its handlers, rules and checks see `Hornet` even from a client that forgot, both in
messages and in change requests. The form trims all the same, so that it shows the name the server will hold and judges its length
as the server does. What the server sends stays as it is. [Trimmed text](../../specs/Network.md#trimmed-text) says what counts.

## 2. Generate the code

Name the network as a root:

```bash
ges schema generate game.gess --root Game --schemas GameSchemas --language csharp --namespace Net -o Game.g.cs
ges schema generate game.gess --root Game --schemas GameSchemas --language swift --namespace Net -o Game.swift
```

The generation holds the wire types of the routes (`World`, `Commands` with its cases `Move` and
`Fire`) and the network type `Game` with:

- `Game.Client` and `Game.Server`, the typed ends of both sides;
- `Game.Bound` (Swift `Game.bound`), the network bound once from the embedded sources;
- the network hash, the route indexes and the topic rates as constants.

Both sides must use the same declaration with the same parameter values. The handshake compares
the network hashes and closes the session with `network.schemaMismatch` on any difference, so an
outdated client cannot misread the server's records. `Game.Bound` throws when the embedded sources no
longer bind like the generated code. `--use-schemas Net.GameSchemas` lets a second generation, such as
the [models](Schemas.md#14-mark-roots-and-generate-models), share the embedded sources; see
[Schema sets](../../specs/Schemas.md#schema-sets).

## 3. Connect two sides in one process

A typed end wraps an end of its side. A pair connects a client end and a server end in one process
without sockets, which is how tests and single-player modes run. A synchronous pair moves packets at
once and runs on its own clock; a realtime pair uses the system clock.

```csharp
using GameEventScript.Api; // GesSystemClock, GesSchemaSet
using GameEventScript.Network;
using Net;

using var pair = GesNetworkPair.Synchronous(Game.Bound, "ticket"u8);
var client = new Game.Client(pair.Client);
var server = new Game.Server(pair.Server);

var view = new ClientView();
var rules = new ServerRules();
client.Poll(ref view);   // OnConnected
server.Poll(ref rules);  // OnClientConnected

struct ClientView : Game.IClientHandler
{
    public World World;
    public void OnWorld(in World value) => World = value;
    public void OnReceived() { /* the view is complete: draw it */ }
}

struct ServerRules : Game.IServerHandler
{
    public void OnCommands(int client, Commands.Case value)
    {
        if (value is Commands.Case.Move move) Console.WriteLine($"{client} moves to {move.Value.X}");
    }
}
```

```swift
import GameEventScriptNetwork

let pair = try GesNetworkPair.synchronous(network: Net.Game.bound, token: Array("ticket".utf8))
defer { pair.release() }
let client = try Net.Game.Client(pair.client)
let server = try Net.Game.Server(pair.server)

try client.poll { event in
    switch event {
    case .connected(let security): print("connected", security)
    case .world(let world): view.world = world
    case .received: view.draw()
    default: break
    }
}
try server.poll { event in
    if case .commands(let client, .move(let move)) = event { print(client, "moves to", move.x) }
}
```

A C# handler implements only the methods it needs; every method has an empty default, and a struct
handler is called without allocating. A Swift closure switches over the end's event enum. A received
record is borrowed until the handler returns: copy what you keep. The client token, such as a login
ticket, reaches the server's `OnConnecting` (Swift `.connecting`); the server accepts the client
after the handler unless it called `Refuse`. A synchronous pair accepts without that event.

## 4. Send, publish and receive

Each outgoing route has a method named after its verb. It encodes the record into a buffer the end
owns, allocates nothing and returns a status instead of throwing on network conditions:

```csharp
client.Send(new Commands.Case.Move(new Move { X = 12.5 })); // GesNetworkSendStatus.Queued
server.Publish(world);                                     // every subscribed client
```

```swift
var move = Net.Move()
move.x = 12.5
_ = try client.send(.move(move)) // throws only when the record does not encode
_ = try server.publish(world)
```

The status reports `queued`, `notConnected`, `queueFull` or `messageTooLarge`. A server also sends to
one client with `Send(value, client)` (Swift `send(_:client:)`). Sends made before the handshake
completes wait in the end and leave once it does.

**Topics.** `Publish` sends a state, a complete record of the topic's schema. The session sends it
as a [delta](Schemas.md#12-send-only-what-changed) against the newest state the receiver has
confirmed when that is shorter, and the receiver always reports the full record, so you never handle
baselines. A server end subscribes every client to every topic; create its end with
`subscribeAll: false` and call `Subscribe(client, Game.Server.Topic.World)` and `Unsubscribe` (Swift
`subscribe(client:topic:)`, `unsubscribe(client:topic:)`) to decide who receives what.
[Topics](../../specs/Network.md#topics) defines when a state counts as confirmed.

A topic is a state, not a stream of events: a receiver may skip states, start with the last one or
receive the last one again. The server end keeps the last state of every topic. A client whose
subscription to a `reliable` topic starts, when it connects or later, receives that state at once,
so a lobby published as `server publishes :Lobby reliable` reaches a client that connects after the
last login. When the state no longer holds, the typed end's `server.Unpublish(Game.Server.Topic.Lobby)`
(Swift `try server.unpublish(.lobby)`) forgets it, so later clients receive nothing until the next
publish; clients that hold it keep it. Send events that every client
must see exactly once, such as a chat line, as messages of a `sends` route instead. `latest` topics
reach a later client with the next tick that includes them (below). *Since: Unreleased.*

**Ticks.** A server that publishes several topics opens a tick, so a client receives them as one
consistent state. A client that joins later gets the last state of every included topic with its
first tick:

```csharp
using (var tick = server.BeginTick())
{
    tick.Publish(world);
}
```

```swift
try server.publishTick { tick in
    try tick.publish(world)
}
```

**Receiving.** A poll reports the records of every route, then `OnTick` (Swift `.tick`) per complete
tick and finally `OnReceived` (Swift `.received`) once per poll that received anything. At
`OnReceived` every state of the latest tick and every message of the poll has arrived, so commit your
view there.

**Large data.** A message on a `bulk` route is a transfer of up to 64 MiB by default, sent with its
size and SHA-256 hash and compressed when that is shorter. Both sides report `OnTransferProgress`; a
transfer that fails is cancelled with `network.transferTooLarge` or `network.transferCorrupt` and the
session continues.

**Closing.** `Close(detail)` closes the client's connection or every client's; on the server
`Close(client, detail)` closes one. The other side reports `OnDisconnected` or `OnClientDisconnected`
with a `network.*` code, such as `network.timeout`, and whether the peer closed.

## 5. Drive the loop

Call `Poll` once per frame, or whenever the end has work. One poll reads the end's clock, accepts
clients, passes received packets, reports events to your handler and transmits what is due,
including what the handler sent. Sends, publishes and ticks outside a poll leave with the next poll.
Poll no later than the end's `NextDeadline` (Swift `nextDeadline`) so acknowledgements, keepalives and
resends happen in time.

A synchronous pair moves on its own clock: `pair.Advance(microseconds)` lets timers such as keepalives
and timeouts fire in a test. `GesNetworkSimulator` adds seeded latency and jitter, and between datagram
connections loss, duplicates and reordering; equal seeds give equal packets, events and times in every
port, so a network test is reproducible.

## 6. Connect two machines over TCP

The socket packages provide the listeners and connectors that put an end on a real network, and a
wait that sleeps until the end has work:

| Port | Package | Transports |
| --- | --- | --- |
| C# | `GameEventScript.Network.Sockets` (.NET 8) | `TcpListener`, `WebSocket.CreateFromStream`, UDP `Socket` |
| Swift | `GameEventScriptNetworkSockets` | SwiftNIO |

A server end takes a listener as its acceptor, a client end a connector. The presets `Stream` (TCP),
`Message` (WebSocket) and `Datagram` (UDP) of `GesNetworkOptions` set the transport and the
[security](#7-protect-the-connection) of one side. The following two programs run on two machines:
a dedicated server and a client that connects to it by host name or IP address.

**The server.** It creates its key on the first start, keeps the private key in `server.key` and prints
the public key, which every client pins. It listens on port 7777 of every network interface, applies
the clients' moves to the world and publishes the world after each change:

```csharp
using System.Net;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Network.Sockets;
using Net;

if (!File.Exists("server.key"))
{
    var privateKey = new byte[32];
    GesNetworkKey.Generate().CopyPrivateKey(privateKey);
    File.WriteAllBytes("server.key", privateKey);
}
var serverKey = GesNetworkKey.FromPrivateKey(File.ReadAllBytes("server.key"));
Console.WriteLine($"Public key: {Convert.ToHexString(serverKey.PublicKey)}");

var listener = GesNetworkSocketListener.ListenTcp(new IPEndPoint(IPAddress.Any, 7777), Game.Bound,
    GesNetworkOptions.Stream(GesNetworkServerSecurity.Key(serverKey)));
using var end = new GesNetworkServerEnd(Game.Bound, listener, new GesSystemClock());
var server = new Game.Server(end);
var rules = new ServerRules();
while (true)
{
    await end.WaitAsync(); // until a socket has input or the next deadline passes
    server.Poll(ref rules);
    if (rules.Changed)
    {
        rules.World.Tick = (rules.World.Tick + 1) % 65536;
        using (var tick = server.BeginTick()) tick.Publish(rules.World);
        rules.Changed = false;
    }
}

struct ServerRules : Game.IServerHandler
{
    public World World;
    public bool Changed;

    public void OnClientConnected(int client, GesNetworkSecurity security) =>
        Console.WriteLine($"Client {client} joined ({security})");

    public void OnClientDisconnected(int client, string code, string detail, bool byPeer) =>
        Console.WriteLine($"Client {client} left: {code}");

    public void OnCommands(int client, Commands.Case value)
    {
        if (value is Commands.Case.Move move)
        {
            World.X = move.Value.X;
            Changed = true;
        }
    }
}
```

```swift
import Foundation
import GameEventScriptNetwork
import GameEventScriptNetworkSockets
import GameEventScriptRuntime // GesSystemClock

let keyFile = URL(fileURLWithPath: "server.key")
if !FileManager.default.fileExists(atPath: keyFile.path) {
    var privateKey = [UInt8](repeating: 0, count: 32)
    try privateKey.withUnsafeMutableBytes { try GesNetworkKey.generate().copyPrivateKey(into: $0) }
    try Data(privateKey).write(to: keyFile)
}
let serverKey = try GesNetworkKey(privateKey: [UInt8](try Data(contentsOf: keyFile)))
print("Public key:", serverKey.publicKey.map { String(format: "%02X", $0) }.joined())

let listener = try await GesNetworkSocketListener.listenTcp(host: "0.0.0.0", port: 7777,
    network: Net.Game.bound, options: .stream(server: .key(serverKey)))
let server = try Net.Game.Server(GesNetworkServerEnd(network: Net.Game.bound, acceptor: listener, clock: GesSystemClock()))
var world = Net.World()
while true {
    try await server.end.wait() // until a socket has input or the next deadline passes
    var changed = false
    try server.poll { event in
        switch event {
        case .clientConnected(let client, let security): print("Client \(client) joined (\(security))")
        case .clientDisconnected(let client, let code, _, _): print("Client \(client) left: \(code)")
        case .commands(_, .move(let move)):
            world.x = move.x
            changed = true
        default: break
        }
    }
    if changed {
        world.tick = (world.tick + 1) % 65536
        try server.publishTick { tick in try tick.publish(world) }
    }
}
```

The server publishes inside a tick, so a client that joins later receives the current world with its
first tick. `IPAddress.Any` and `"0.0.0.0"` accept IPv4 clients on every network interface; listen on
`IPAddress.IPv6Any` or `"::"` for IPv6, or on one address to restrict the interface. Open TCP port
7777 in the server's firewall, and forward it on the router when clients connect from the internet.

**The client.** It takes the server's host name or address and the printed public key as arguments,
for example `dotnet run -- 192.168.1.20 5F3A…`. A shipped game builds the public key into the client
or reads it from a signed configuration instead:

```csharp
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Network.Sockets;
using Net;

var serverPublicKey = Convert.FromHexString(args[1]);
using var end = new GesNetworkClientEnd(Game.Bound, GesNetworkSocketConnector.Tcp(args[0], 7777),
    GesNetworkOptions.Stream(GesNetworkClientSecurity.Pinned(serverPublicKey)), "ticket"u8, new GesSystemClock());
var client = new Game.Client(end);
var view = new ClientView();
client.Send(new Commands.Case.Move(new Move { X = 12.5 })); // leaves once the handshake completes
while (!view.Disconnected)
{
    await end.WaitAsync(); // a game polls once per frame instead
    client.Poll(ref view);
}

struct ClientView : Game.IClientHandler
{
    public bool Disconnected;

    public void OnConnected(GesNetworkSecurity security) => Console.WriteLine($"Connected ({security})");

    public void OnWorld(in World value) => Console.WriteLine($"Tick {value.Tick}: x = {value.X}");

    public void OnDisconnected(string code, string detail, bool byPeer)
    {
        Console.WriteLine($"Disconnected: {code}");
        Disconnected = true;
    }
}
```

```swift
import GameEventScriptNetwork
import GameEventScriptNetworkSockets
import GameEventScriptRuntime // GesSystemClock

let hex = Array(CommandLine.arguments[2])
let serverPublicKey = stride(from: 0, to: hex.count, by: 2).map { UInt8(String(hex[$0 ... $0 + 1]), radix: 16)! }
let client = try Net.Game.Client(GesNetworkClientEnd(network: Net.Game.bound,
    connector: try GesNetworkSocketConnector.tcp(host: CommandLine.arguments[1], port: 7777),
    options: .stream(client: try .pinned(serverPublicKey)), token: Array("ticket".utf8), clock: GesSystemClock()))
var move = Net.Move()
move.x = 12.5
_ = try client.send(.move(move)) // leaves once the handshake completes
var connected = true
while connected {
    try await client.end.wait() // a game polls once per frame instead
    try client.poll { event in
        switch event {
        case .connected(let security): print("Connected (\(security))")
        case .world(let world): print("Tick \(world.tick): x = \(world.x)")
        case .disconnected(let code, _, _):
            print("Disconnected: \(code)")
            connected = false
        default: break
        }
    }
}
```

The client prints `Connected (Verified)` (Swift `verified`): the server proved that it holds the key
the client pinned, and the session is encrypted. The server prints `Client 0 joined (Encrypted)`,
because only the client knows whether it pinned the key. A client that cannot reach the
server reports `OnDisconnected` (Swift `.disconnected`) with `network.timeout` or a connection error.

A game with a frame loop polls once per frame and needs no wait; a dedicated server waits between
polls (C# `WaitAsync` or the blocking `Wait`, Swift `wait()`). An end belongs to one caller at a time;
a Swift end lives inside an actor, such as a `@MainActor` view model, and its handler reads that
actor's state directly.

**WebSocket.** Browsers and many hosting providers reach a server only through WebSocket. Only the
listener, the connector and the preset change:

```csharp
var listener = GesNetworkSocketListener.ListenWebSocket(new IPEndPoint(IPAddress.Any, 7777), "/game",
    Game.Bound, GesNetworkOptions.Message(GesNetworkServerSecurity.Key(serverKey)));
var connector = GesNetworkSocketConnector.WebSocket(new Uri("wss://game.example.com/game"));
var options = GesNetworkOptions.Message(GesNetworkClientSecurity.Pinned(serverPublicKey));
```

```swift
let listener = try await GesNetworkSocketListener.listenWebSocket(host: "0.0.0.0", port: 7777, path: "/game",
    network: Net.Game.bound, options: .message(server: .key(serverKey)))
let connector = try GesNetworkSocketConnector.webSocket("wss://game.example.com/game")
let options = GesNetworkOptions.message(client: try .pinned(serverPublicKey))
```

The listener speaks plain `ws`; for `wss`, put a TLS-terminating proxy in front of it. Keep the
keepalive interval (1 s by default) below the proxy's idle timeout, or the proxy closes quiet sessions.
A listener that serves browser pages only can name their origins, so pages of other sites cannot open
sessions: pass `allowedOrigins: ["https://game.example.com"]` (C# the optional `allowedOrigins`
argument of `ListenWebSocket`), and an upgrade from any other origin, or without one, receives 403.

Behind the proxy every client seems to come from the proxy's address. Name the proxy as
`trustedProxies: ["10.0.0.5"]` (C# `trustedProxies`, the argument after it), and the listener takes the client's address
from the `X-Forwarded-For` header the proxy writes. Name only the proxies themselves, never a network
that clients share with them: every address in the list can claim any client address. The proxy must
write `X-Forwarded-For`; GES reads no other header.

**UDP.** A UDP session never waits for a lost packet before delivering newer ones, which suits fast
games:

```csharp
var listener = GesNetworkSocketListener.ListenUdp(new IPEndPoint(IPAddress.Any, 7777), Game.Bound,
    GesNetworkOptions.Datagram(GesNetworkServerSecurity.Key(serverKey)));
var connector = GesNetworkSocketConnector.Udp("game.example.com", 7777);
var options = GesNetworkOptions.Datagram(GesNetworkClientSecurity.Pinned(serverPublicKey));
```

```swift
let listener = try await GesNetworkSocketListener.listenUdp(host: "0.0.0.0", port: 7777,
    network: Net.Game.bound, options: .datagram(server: .key(serverKey)))
let connector = try GesNetworkSocketConnector.udp(host: "game.example.com", port: 7777)
let options = GesNetworkOptions.datagram(client: try .pinned(serverPublicKey))
```

It resends what was lost, restores the order of `reliable` and `bulk` messages and delivers only the
newest state of a `latest` topic. A UDP listener answers an unknown address with a cookie first and
creates a connection only for a client that returns it, so a forged source address gains nothing.
Datagrams hold at most 1200 bytes by default, which passes almost every path. A listener holds at
most 64 clients that wait for the end, at most 8 of them from one IP address. Open the port for UDP
in the firewall.

**Client addresses.** *(Since: Unreleased)* `RemoteAddress(client)` (Swift `remoteAddress(client:)`) of
the server end and of its typed end gives the address a client connects from, also inside the handler:

```csharp
public void OnClientConnected(int client, GesNetworkSecurity security)
{
    if (game.RemoteAddress(client) is { } address) joins.Count(address.IsIPv4 ? address.WithoutPort : address.Prefix(64));
}
```

```swift
case .clientConnected(let client, _):
    if let address = try game.remoteAddress(client: client) {
        joins.count(address.isIPv4 ? address.withoutPort : try address.prefix(64))
    }
```

`WithoutPort` is the key of a limit or a ban per address. An IPv6 client usually has a whole network of
64 bits for itself, so `Prefix(64)` is the better key there. An in-process pair has no address, and a
resumed client has the one of its new socket. Many players can share one address, so limit rather than
identify with it. GES never logs an address; if you do, it is personal data of your players.

`Refuse` in the `connecting` event gives a client a code, after the handshake's cryptography. To turn
an address away before it, wrap the acceptor and close the link:

```csharp
sealed class Gate(GesNetworkSocketListener listener, Bans bans) : IGesNetworkAcceptor
{
    public IGesNetworkLink? Accept(long now)
    {
        while (listener.Accept(now) is { } session)
        {
            if (session.RemoteAddress is not { } address || !bans.Contains(address.WithoutPort)) return session;
            session.Dispose();
        }

        return null;
    }

    public void Dispose() => listener.Dispose();
}

using var end = new GesNetworkServerEnd(Game.Bound, new Gate(listener, bans), new GesSystemClock());
```

```swift
final class Gate: GesNetworkAcceptor {
    private let listener: GesNetworkSocketListener
    private let bans: Bans

    init(_ listener: GesNetworkSocketListener, _ bans: Bans) {
        self.listener = listener
        self.bans = bans
    }

    func accept(now: Int64) throws -> GesNetworkSocketSession? {
        while let session = try listener.accept(now: now) {
            guard let address = session.remoteAddress, bans.contains(address.withoutPort) else { return session }
            session.close()
        }
        return nil
    }

    func close() { listener.close() }
}

let end = try GesNetworkServerEnd(network: Net.Game.bound, acceptor: Gate(listener, bans), clock: GesSystemClock())
```

A TCP or WebSocket client sees the connection close, a UDP client times out. A server that
waits between its polls passes the listener the gate wraps, because the end only knows the gate:
`await end.WaitAsync(listener)` or the blocking `end.Wait(listener)`, Swift `await end.wait(on: listener)`.

**Reconnecting.** *(Since: Unreleased)* A client end with a reconnect policy connects again when its
session loses the transport, times out or the server restarts; the connector opens a new socket for
each attempt:

```csharp
var reconnect = new GesNetworkReconnect(firstDelayMicroseconds: 500_000, maxDelayMicroseconds: 30_000_000);
using var end = new GesNetworkClientEnd(Game.Bound, connector, options, token, new GesSystemClock(), reconnect);
```

```swift
let reconnect = try GesNetworkReconnect(firstDelayMicroseconds: 500_000, maxDelayMicroseconds: 30_000_000)
let end = try GesNetworkClientEnd(network: Net.Game.bound, connector: connector, options: options, token: token,
    clock: GesSystemClock(), reconnect: reconnect)
```

The end reports `reconnecting` with the attempt and its delay, then `reconnected`. A server that
restarts closes its clients with `Close(detail, reconnect: true)` (Swift `close(_:reconnect:)`), so
they come back; any other close stays final. Whether the client continues its session or starts a new
one, and how a server decides that, is the subject of [Reconnect and resume](#10-reconnect-and-resume).

## 7. Protect the connection

A server with a key of its own encrypts its sessions with X25519, ChaCha20-Poly1305 and
HKDF-SHA256. Generate the key once, store its private key securely and give its public key to
your clients outside the protocol, for example in the client build or a signed configuration:

```csharp
var serverKey = GesNetworkKey.Generate();
var stored = new byte[32];
serverKey.CopyPrivateKey(stored); // later: GesNetworkKey.FromPrivateKey(stored)
var serverOptions = GesNetworkOptions.Message(GesNetworkServerSecurity.Key(serverKey));
var clientOptions = GesNetworkOptions.Message(GesNetworkClientSecurity.Pinned(serverKey.PublicKey));
```

```swift
let serverKey = GesNetworkKey.generate()
let serverOptions = GesNetworkOptions.message(server: .key(serverKey))
let clientOptions = GesNetworkOptions.message(client: try .pinned(serverKey.publicKey))
```

A client with the pinned key (`Pinned`, Swift `.pinned`) reaches `Verified`: the server proved
that it holds the key, and nobody else can read or change the session. A client in development
mode (`Development`) takes the key from the server's first answer instead and reaches
`Encrypted`; `OnConnected` (Swift `.connected`) reports the level the connection reached. That hides the session from attackers who only
read the network, but one who can change packets can pose as the server, so use it only during
development or on a local network. A server without a key closes a client that asks for
encryption with `network.insecure`.

An unencrypted session (`GesNetworkClientSecurity.None` and `GesNetworkServerSecurity.None`,
Swift `.unencrypted`) hides and authenticates nothing. Use it only in-process or over
a transport that protects itself, such as TLS: a browser client uses WebSocket over `wss`, for
example behind a TLS-terminating proxy in front of the listener.

## 8. Without generated code

The typed ends are a thin layer; everything below them stays public for tools, proxies and hosts that
read a schema only at run time.

**Bind at run time.** `Bind` parses the declaration and returns a `GesBoundNetwork`, a description of
the routes, their classes, the largest record sizes and the hash. It encodes nothing itself: payloads
come from the [schema writer](../../specs/Schemas.md#writer-and-reader), from
`GesSchemaValues` or from generated wire types.

```csharp
var network = GesSchemaSet.Parse(File.ReadAllText("game.gess")).Network("Game").Bind();
```

```swift
let network = try GesSchemaSet(parsing: source).network("Game").bind()
```

**Untyped ends.** `GesNetworkClientEnd` and `GesNetworkServerEnd` do everything a typed end does, with
route indexes and payload bytes instead of records. The position of a route in the declaration,
counting from 0, is its index; generated code names them, such as `Game.ClientSendsCommands`. A handler
implements `IGesNetworkEndHandler` (Swift: a closure) and receives `GesNetworkEndEvent`s whose payload
is borrowed until it returns. A typed end exposes its untyped end as `End` (Swift `end`). `PollValues` (Swift
`pollValues`) of the server end decodes each message for code that serves [any network](#11-generic-servers).

```csharp
var status = pair.Client.Send(route: 0, payload);
pair.Server.Poll(ref handler); // a message event with the route index and the payload
```

```swift
let status = pair.client.send(route: 0, payload: payload)
try pair.server.poll { event in print(event.kind, event.route) }
```

**Connections.** `GesNetworkConnection` is the synchronous state machine of one session, without
transport or clock. A typed or untyped end exposes it as `Connection` (Swift `connection`), on the server
`Connection(client)`, for example to cancel a bulk transfer:

```csharp
var connection = client.End.Connection;
connection.Send(levelRoute, level);
connection.Cancel(levelRoute, connection.LastTransferId); // the peer reports transferCancelled
```

```swift
let connection = client.end.connection
_ = connection.send(route: levelRoute, payload: level)
_ = try connection.cancel(route: levelRoute, transferId: connection.lastTransferId)
```

To drive a bare connection yourself, each iteration of your host loop:

1. passes every received packet or stream chunk to `Receive` with the current time;
2. takes events until `NextEvent` reports none, and accepts or refuses `connecting` clients;
3. calls `Advance` with the current time, at the latest at `NextDeadline`;
4. takes packets with `Transmit` into a buffer of at least 1200 bytes until it returns 0, and
   sends each one.

The connection answers with acknowledgements and keepalives by itself and closes with
`network.timeout` when the peer stays silent. `GesNetworkOptions` sets the limits and timings; a
violation by the peer closes the session with a code, never with a crash. A listener's `Accept`
hands out socket sessions with their connection for a host that drives them this way.

## 9. Share stores over a session

> **Since: Unreleased**

A record that names a [handle](Handles.md) sends only the handle's identity. The state behind it, such as a unit's name
and position, lives in a [store](Stores.md) on the side that owns the type. An `owns` route lets the session carry that
store to the other side, which keeps a read-only copy, its *cache*.

**Declare the owner.** Add a unit type and a projection of what clients may see to `game.gess`, give `:World` a list
of units and add an `owns` route:

```gess
schema :UnitState as {
  name: :Text max 32
  x: :Number between 0 and 100 step 0.5
  health: :Number integer between 0 and 100
  orders: :Text max 64 optional
}
projection :UnitPublic of :UnitState as { name, x, health }
handle @Unit of :UnitState with id :Text max 32 versioned by hash(#ges)

wire schema :World as {
  tick: :Number integer between 0 and 65535
  x: :Number between 0 and 100 step 0.5
  units: :List(@Unit(:UnitPublic)) max 16
}

network :Game as {
  client sends Commands reliable
  server publishes :World latest at most every 50ms
  server owns @Unit as :UnitPublic sending state
}
```

`server owns @Unit` makes the server the owner of every `@Unit`; the client only reads. An `owns` route sends nothing
itself and has no route index. Its clauses are optional:

- `as :UnitPublic` is the view the client reads. The server's `orders` field never leaves the server. Every `@Unit`
  in a route from the server must read `:UnitPublic` or a projection that narrows it; a plain `@Unit` in `:World` is
  `schema.invalidProjection`.
- `sending state` sends the state of every unit a message names along with the message, so the client never has to
  ask for it.
- `accepting changes from client` lets the client ask the server to change units; see
  [change requests](#change-requests) below.

**Own the store.** The server registers an authoritative resolver for the type on each client's connection, for
example the native source its game logic changes, or a `GesStore` read from files. A cache cannot own a store, so
`Own` refuses a resolver whose authority is `cache`:

```csharp
struct ServerRules : Game.IServerHandler
{
    public Game.Server Server;
    public GesHandleType Unit;          // GameSchemas.Set.HandleType("Unit")
    public IGesHandleResolver Units;    // your source of units

    public void OnClientConnected(int client, GesNetworkSecurity security) =>
        Server.End.Connection(client).Own(Unit, Units);

    // the other handler members as before
}
```

```swift
let unit = try Net.GameSchemas.set.handleType("Unit")

try server.poll { event in
    if case .clientConnected(let client, _) = event {
        try server.end.connection(client: client).own(unit, resolver: units) // units: your GesHandleResolver
    }
}
```

Publishing is unchanged: `world.Units.Add(new UnitHandle("scout"))` and `tick.Publish(world)`. Before the message, the
session resolves every unit it names in one batch and sends the entries the client lacks or holds in another version;
an entry the client already holds is not sent again. Entries travel as reliable store frames, so the client has them
before it reports the message. A `latest` message waits until the states it names are sent, and a newer one still
replaces it: a tick never arrives before its units and never waits for a superseded tick.

**Read the cache.** On the client, `Store(type)` (Swift `store(_:)`) returns the current cache, a `GesStore` with the
same read API as any store. Each change replaces it with a new store, so read it again after a poll:

```csharp
var connection = client.End.Connection;
foreach (var entry in connection.Store(unit).Entries) Console.WriteLine($"{entry.Id}: {entry.Value}");
connection.Fetch(unit, "");                       // the index of every unit; "fleet" lists only fleet.*
connection.Resolve([new UnitHandle("scout").ToHandle()]); // these entries
```

```swift
let connection = client.end.connection
for entry in try connection.store(unit).entries { print(entry.id, entry.value) }
_ = try connection.fetch(unit, module: "")
_ = try connection.resolve([try Net.UnitHandle(id: "scout").toHandle()])
```

Without `sending state` the cache fills only on request. `Fetch(type, module)` asks for the index of one module, the
part of an id before a dot, or of every entry with `""`; the client then drops entries the index no longer lists and
requests only those that are new or changed. `Resolve(handles)` requests single entries. Both return a send status,
and the connection reports `StoreUpdated` (Swift `storeUpdated`) with the store index in `Route` after each change.
The event also tells what changed in the cache: `Added` lists the entries it gained, however they came, `Changed` those
it now holds in another state, `Removed` those the owner removed and `Evicted` those the client dropped to stay
within its byte limit, each in handle order. A typed end passes the four lists to `OnStoreUpdated`.

Each removed or evicted entry is a `GesStoreRemoval` with its `Handle` and a `Reason`, so a view can tell a private
object from a deleted one ([removal reasons](../../specs/Network.md#removal-reasons)): `Missing`, `NotVisible` or
`Removed` as the owner answered or pushed it, `Unlisted` when an index no longer lists it, and `Evicted`:

```csharp
foreach (var removal in networkEvent.Removed)
    view.Hide(removal.Handle, removal.Reason == GesStoreRemovalReason.NotVisible ? "This profile is private." : "Deleted.");
```

The same reason answers a subscription to one entry that the server does not show: the subscription is accepted, and
its first `StoreUpdated` lists the entry in `Removed` with `NotVisible` although the cache never held it, so the view
can show "private" at once instead of waiting. The subscription stays and counts toward the server's limits; when the
entry becomes visible, its full state arrives in `Added`. A subscription to an entry the server has no object for is
refused with `Missing` (`SubscriptionRefused`). A server that does not want to reveal whether an object exists answers
`notVisible` for missing objects too. *Since: Unreleased.*

To let scripts read the cache, register the connection's resolver with the client's host. It answers from the cache;
a handle the cache lacks reads as missing at first and is requested, so a later read finds it:

```csharp
var host = GameEventScriptHost.CreateBuilder()
    .WithHandleResolver(unit, connection.Resolver(unit))
    .Build();
```

```swift
let host = try GameEventScriptHost.makeBuilder()
    .withHandleResolver(try connection.resolver(unit), for: unit)
    .build()
```

A handler with a `resolved` parameter waits for such entries instead of reading them as missing; see
[resolved arguments](../../specs/HostRuntime.md#resolved-arguments).

**Filtered projections.** A [filtered projection](../../specs/Schemas.md#filtered-projections) shows only the objects
that pass a rule, for example the units that are still alive:

```gess
projection :UnitAlive of :UnitPublic where health > 0
```

With `server owns @Unit as :UnitAlive` (and `@Unit(:UnitAlive)` in `:World`) the server leaves the other units out of
its index and answers them `notVisible`. When a unit the client holds leaves the view, the server sends a `notVisible`
marker and the client drops it; a unit that enters the view again arrives in full.

**Cache size.** The caches of a connection hold at most `MaxStoreBytes` (Swift `maxStoreBytes`) of encoded entries,
64 MiB by default, set in `GesNetworkOptions`. When new entries do not fit, the client evicts the least recently
received or read entries first, keeping those it is applying, has requested or a waiting message needs. It tells the
server with a forget frame, so the server sends those entries in full the next time. Only when eviction cannot free
enough room does the connection close with `network.queueFull`. A resolver that throws or answers a state that does not
encode in the view closes it with `network.storeFailed`: the client sees only the type name as the detail, while the
server's `ClientDisconnected` event (Swift `clientDisconnected`) carries the error in `Cause` (Swift `cause`). [Cache eviction](../../specs/Network.md#cache-eviction) has the
details.

### Change requests

A client host cannot change a store it does not own, but it can ask. With `accepting changes from client` on the route,
a `transaction` block in a client script that changes units becomes a change request, which the server's host decides:

```gess
  server owns @Unit as :UnitPublic sending state accepting changes from client
```

Through a projection such as `:UnitPublic` a client may write only the fields it shows, and may not create or remove units;
[rights to change](../../specs/Network.md#rights-to-change) has the rules.

- The client host registers the connection's `ChangeRoute` (Swift `changeRoute`) for the type with
  `WithChangeRoute(type, route)`. The block stays `#pending` until the answer arrives.
- The server registers the store with `Own(type, resolver, party)`, where the party, at least 1, names the client as
  the author of its requests, for example `Own(Unit, Units, party: client + 1)`. A host that keeps the units itself
  (`WithHandleStorage`) gives the resolver with `host.StorageResolver(Unit)` (Swift `storageResolver(_:)`), as the
  [next section](#an-owner-without-a-program) shows. Its connection reports
  `ChangeRequested` with the request. The server's host decides it with
  `SubmitChangeRequest(request, connection.ChangeAnswers)`, or the server answers directly with
  `AnswerChange(request, reason)`.
- The client's connection reports `ChangeAnswered` with the transaction, the reason (`None` when applied), the detail,
  the number of parked conflicts and the issues; the client passes them to its host's `ReceiveChangeAnswer`.

The typed ends report these events with the store index: the server's handler gets `OnChangeRequested` (Swift
`.changeRequested`) and the client's `OnChangeAnswered` (Swift `.changeAnswered`); compensations arrive as
`OnCompensationRequested` and `OnCompensationAnswered`, and every cache change as `OnStoreUpdated`:

```csharp
struct ServerStores(Game.Server server, GameEventScriptHost host) : Game.IServerHandler
{
    public void OnChangeRequested(int client, int store, GesChangeRequest request)
        => host.SubmitChangeRequest(request, server.Connection(client).ChangeAnswers);
}

struct ClientStores(GameEventScriptHost host) : Game.IClientHandler
{
    public void OnChangeAnswered(long transaction, GesTransactionReason reason, string detail, int conflicts,
        IReadOnlyList<GesChangeIssue> issues)
        => host.ReceiveChangeAnswer(transaction, reason, detail.Length == 0 ? null : detail, conflicts, issues);
}
```

```swift
try server.poll { event in
    if case .changeRequested(let client, _, let request) = event {
        host.submitChangeRequest(request, sink: try server.connection(client: client).changeAnswers)
    }
}
try client.poll { event in
    if case .changeAnswered(let transaction, let reason, let detail, let conflicts, let issues) = event {
        _ = try host.receiveChangeAnswer(transaction, reason: reason,
            detail: detail.isEmpty ? nil : detail, conflicts: conflicts, issues: issues)
    }
}
```

A client without a script host, such as a TypeScript client, builds the operations itself and sends them with its store's
`requestChange`. On a type declared `conflicts keep` or `without overwrite` each `set`, `removeFirst` and `remove` should
carry the base of what the client read, so that the owner finds concurrent changes; `GesChangeBase.of` from
`@gameeventscript/runtime/encode` computes it exactly as a host does (C# `GesChangeBase.Of`, Swift
`GesChangeBase(of:state:path:)`). The layout must hold the state schema as a type, so generate it with the network
and the state as roots, for example `ges schema layout game.gess --root Game --root UnitState`:

```ts
import { GesChangeBase } from "@gameeventscript/runtime/encode";

const read = units.entry("u1")!; // the entry as read, before the edit
units.requestChange(transaction, [
    { verb: "set", typeName: "Unit", entry: read.handle, path: "name", operand: GesValue.text("Scout"),
      base: GesChangeBase.of(layout, "Unit", read.value, "name") },
]);
```

The `path` names the place in the unit's state as one text: `"name"` a field, `"tags[2]"` the second element of a List,
`"card.bio"` a field inside a record and `"steps[3].name"` a field of an element. Without a `path` the operation concerns
the whole entry. Two clients that change different places of one record, such as `card.bio` and `card.avatar`, both
succeed, and a `set` below a record that is absent creates it. [Change paths](../../specs/HostRuntime.md#change-paths) defines the spelling.

A form whose fields lie in records and Lists sends one operation per field it changed:

```ts
const at = (path: string) => ({ typeName: "Unit", entry: read.handle, path, base: GesChangeBase.of(layout, "Unit", read.value, path) });
units.requestChange(transaction, [
    { verb: "set", ...at("card.bio"), operand: GesValue.text("Knows the hills") },
    { verb: "set", ...at("steps[3].name"), operand: GesValue.text("Refuel") },
]);
```

A script writes the same operations as verbs and computes the bases itself:

```ges
transaction {
  set unit.card.bio to 'Knows the hills'
  set unit.steps[3].name to 'Refuel'
}
```

Below an element the base covers the whole element, since an index names another one once somebody inserts a step before it.
Every verb there carries it, also `add` and `append`, and two clients that change the same step conflict.

Pass the state the client read, not the edited copy, and the same path for the operation and its base. An operation needs no
base when an earlier one of the same request already replaced its place, with a `set` or `removeFirst` there or above it or by
removing the entry. To add to a List, `append` without a base suits one where every insertion counts, such as a log; `set`
the whole List with its base where the elements belong together, so that a second insertion is a conflict. A client that holds only a projection (`owns ... as :P`) computes bases for the fields `:P` takes
by their bare name; it cannot compute a whole-entry base, which `GesChangeBase.of` rejects, as it rejects one of a
draft or any other Map that lacks a stored field: the base of a whole entry needs every field the owner holds. [Change
bases](../../specs/HostRuntime.md#change-bases) defines the forms.

A rejection names the operations it concerns as [issues](../../specs/HostRuntime.md#answer-issues), each the position of
an operation in the request with an optional detail tag, so that a form can mark every field at once rather than only
the first. The owner's host makes them for its own checks, a conflict on each conflicting field for example, and a
validator adds its own:

```csharp
sealed class ProfileRules : IGesChangeValidator
{
    public GesChangeDecision? Validate(string typeName, GesChangeRequest request)
    {
        var issues = new List<GesChangeIssue>();
        for (var index = 0; index < request.Operations.Count; index++)
        {
            var operation = request.Operations[index];
            if (operation.Path == "displayName" && operation.Operand.ValueKind == GesBytecodeTypeKind.Text
                && operation.Operand.AsText().Length == 0)
                issues.Add(new GesChangeIssue(index, "displayNameEmpty"));
        }

        return issues.Count == 0 ? GesChangeDecision.Accept : GesChangeDecision.Reject(GesTransactionReason.Refused, "invalid", issues);
    }
}
```

The writer's script reads them from its `@Transaction` entry, with the entry and path of each operation:

```ges
on Failed(t) {
  for issue in t.issues {
    emit MarkField(entry: issue.entry, path: issue.path, problem: issue.detail)
  }
}
```

A TypeScript client finds them in its store's `changeAnswered` event as `{ operation, detail }`, the operation being the
position in the list it passed to `requestChange`.

Without `accepting changes from` the server answers every request with `#noRight`, and so it does when the client may not
see the entry or a rule `accepting changes from client where …` protects it ([several views](#party-values-and-visibility-rules)). A request whose answer never arrives,
for example because the connection closed, is settled by the client host's timeout. [Change
requests](../../specs/Network.md#change-requests) and [Host runtime](../../specs/HostRuntime.md#change-requests) define
the rules; [Keep and change state with stores](Stores.md) shows the script side.

### An owner without a Program

> **Since: Unreleased**

A server that keeps its units in its own game logic needs no script to decide change requests. The owner's checks
(the route, `without overwrite`, the replay of every operation with its base, the field and record rules) are one
public function, [change checks](../../specs/HostRuntime.md#change-checks), which a host runs too. Choose one of two
ways.

**A host without a Program.** Build a host that owns the type and load nothing into it. It keeps everything that needs
state: idempotency keys, parked conflicts (`conflicts keep`), the transaction log, compensation and the timeout. Register
the units as a writable source, so the host commits accepted requests, and the server end's store listener, so every
commit reaches the clients that subscribe. Submit each request the end reports and pump the host beside the end:

```csharp
var host = GameEventScriptHost.CreateBuilder()
    .WithHandleSource(unit, units)                      // units: your IGesHandleSource
    .WithStoreListener("Unit", server.End.StoreListener)
    .Build();
host.Start();

struct ServerStores(Game.Server server, GameEventScriptHost host) : Game.IServerHandler
{
    public void OnChangeRequested(int client, int store, GesChangeRequest request)
        => host.SubmitChangeRequest(request, server.Connection(client).ChangeAnswers);
}

// each frame
server.Poll(ref handler);
host.ExecuteFrame(10_000);   // decides the submitted requests and answers through ChangeAnswers
```

```swift
let host = try GameEventScriptHost.makeBuilder()
    .withHandleSource(units, for: unit)                // units: your GesHandleSource
    .withStoreListener(server.end.storeListener, for: "Unit")
    .build()
_ = try host.start()

// each frame
try server.poll { event in
    if case .changeRequested(let client, _, let request) = event {
        host.submitChangeRequest(request, sink: try server.connection(client: client).changeAnswers)
    }
}
_ = try host.executeFrame(opcodeBudget: 10_000)
```

**The host keeps the units.** The simplest owner needs no source of yours at all: register the type with
`WithHandleStorage`, and the host keeps the entries, commits accepted requests, counts them against its storage limit and
prints and loads them as a store document. `StorageResolver(type)` (Swift `storageResolver(_:)`) is the resolver every
connection owns the type with; it is one object for the host's life, so the end checks, encodes and hashes each changed
entry once for all its clients. A type takes several store listeners, for example the end's and one that writes a file,
and each hears every commit, in the order they were registered:

```csharp
var host = GameEventScriptHost.CreateBuilder()
    .WithHandleStorage(unit)
    .WithStoreListener("Unit", server.End.StoreListener)
    .WithStoreListener("Unit", files)                   // files: your IGesStoreListener, writes the units' file
    .Build();
host.Start();

// when a client connects
server.Connection(client).Own(unit, host.StorageResolver(unit), party: client + 1, host);

// game code reads the committed units without a copy
foreach (var entry in host.StoredEntries(unit))
    Draw(Game.Unit.ModelReader.Read(entry.State));
```

```swift
let host = try GameEventScriptHost.makeBuilder()
    .withHandleStorage(unit)
    .withStoreListener(server.end.storeListener, for: "Unit")
    .withStoreListener(files, for: "Unit")             // files: your GesStoreListener, writes the units' file
    .build()
_ = try host.start()

// when a client connects
try server.connection(client: client).own(unit, resolver: host.storageResolver(unit), party: client + 1, host: host)

// game code reads the committed units without a copy
for entry in try host.storedEntries(unit) { draw(try Game.Unit(gesValue: entry.state)) }
```

`StoredState(handle)` (Swift `storedState(_:)`) reads one entry. Both give the committed state with its computed fields,
the Record a script reads, and the handle with its revision; a request or block that runs meanwhile counts once it
commits. Take a list of the entries (`ToList()`, `Array(...)`) to keep them across a change: an enumeration ends with the
type's next change. A `Reset()` that empties the storage tells the listeners, so the clients drop the units.
[Reading the storage](../../specs/HostRuntime.md#reading-the-storage) has the rules.

To decide each request in game code instead of committing it, register the units with `WithHandleResolver` (Swift
`withHandleResolver(_:for:)`) and a participant with `WithChangeParticipant` (Swift `withChangeParticipant(_:for:)`):
the host proposes each checked request with its proposed states and changed fields, the participant writes an accepted
one itself and reports it with `ReportChanges`. A native validator (`WithChangeValidator`) decides rights the network does
not declare, before the checks.

**The check alone.** An embedding that keeps keys, rights and its log itself calls the check directly. A reader gives
the types it owns and their resolvers; the result is the reason, or the proposed state and changed fields of each entry.
Apply an accepted proposal, tell the end's store listener, and answer:

```csharp
sealed class Owned(GesHandleType unit, IGesHandleResolver units) : IGesChangeReader
{
    public GesHandleType? HandleType(string typeName) => typeName == unit.Name ? unit : null;
    public IGesHandleResolver Resolver(GesHandleType type) => units;
}

public void OnChangeRequested(int client, int store, GesChangeRequest request)
{
    var connection = server.Connection(client);
    var result = GesChangeCheck.Check(request, owned);
    if (!result.Accepted)
    {
        connection.AnswerChange(request, result.Reason);
        return;
    }

    var changed = new List<GesHandle>();
    foreach (var change in result.Changes)
    {
        game.Apply(change.Entry, change.Proposed);   // your state
        changed.Add(change.Entry);
    }

    server.End.StoreListener.StoreChanged("Unit", [], changed, []);
    connection.AnswerChange(request, GesTransactionReason.None);
}
```

```swift
struct Owned: GesChangeReader {
    let unit: GesHandleType
    let units: any GesHandleResolver
    func handleType(_ typeName: String) -> GesHandleType? { typeName == unit.name ? unit : nil }
    func resolver(for type: GesHandleType) -> any GesHandleResolver { units }
}

try server.poll { event in
    guard case .changeRequested(let client, _, let request) = event else { return }
    let connection = try server.connection(client: client)
    let result = try GesChangeCheck.check(request, reader: owned)
    guard result.accepted else {
        _ = try connection.answerChange(request, reason: result.reason)
        return
    }
    for change in result.changes { game.apply(change.entry, change.proposed) } // your state
    try server.end.storeListener.storeChanged("Unit", created: [], changed: result.changes.map(\.entry), removed: [])
    _ = try connection.answerChange(request, reason: .none)
}
```

The check reads each entry through the resolver once and changes nothing; it parks no conflicts, since parking needs the
host's `@Conflict` store, so a stale base is always `#conflict`. Created entries belong in `created` and removed ones (a
`Proposed` of Nothing) in `removed`.

### Party values and visibility rules

A filtered projection hides the same objects from every client. When what a client may see depends on *who* it is, the
network declares *party values*, which the owner sets per connection after its own login, and a *visibility rule* on the
`owns` route that reads them:

```gess
schema :ProfileCard as {
  isPublic: :Boolean
}
schema :ProfileState as {
  name: :Text max 32
  card: :ProfileCard
}
handle @Profile of :ProfileState with id :Text max 32

wire schema :Directory as {
  profiles: :List(@Profile) max 16
}

network :Account as {
  party viewer: @Profile
  server publishes :Directory reliable
  server owns @Profile visible where card.isPublic or self = party.viewer
}
```

The rule reads the entry's full state, `self` (the entry's handle, without its version) and `party.viewer`. A client
sees every public profile and its own private one; the server leaves the others out of its index and answers them
`notVisible`, as for a filtered projection.

**Entries of an account.** A type `keyed by` or `attached to` a root shows its entries to the party that owns the root
with the [meta member](../../specs/Network.md#visibility-meta-members) `@root`, without a copy of the owner in the state:

```gess
handle @Account of :AccountState with id :Text max 32
handle @Loadout of :LoadoutState keyed by @Account with part :Number integer between 0 and 9

network :Account as {
  party account: @Account
  server publishes :Directory reliable
  server owns @Loadout visible where self.@root = party.account
}
```

`self.@part < 5` and `self.@root.@id` read parts and ids that are Numbers; a Text id or part is compared only through
the handles.

**Hiding needs false or nothing.** The rule hides an entry only when it is false or gives nothing, and `or` and `and` are
three-valued as in scripts: before the viewer is set, `party.viewer` is nothing, so `card.isPublic or self = party.viewer`
is still true for a public profile, while a private one stays hidden. An absent party value inside a subexpression
therefore does not hide what another part of the rule shows.

**Several views.** A block lists views of one type with a rule each, so staff and guests can read different fields.
Here `:ProfilePublic` is a projection of `:ProfileState`, and `party isAdmin: :Boolean` a further party value:

```gess
server owns @Profile {
  as @Profile visible where party.isAdmin
  as :ProfilePublic visible where card.isPublic
}
```

Each view is a store of its own on both sides, while the server still registers one resolver for the type, which always
answers the full state. The client names the view it wants, here through the connection's change route and cache:

```csharp
connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Profile", "ProfilePublic"));
var guests = connection.Store(profile, "ProfilePublic");
```

```swift
_ = try connection.changeRoute.subscribe(.forStore("Profile", projection: "ProfilePublic"))
let guests = try connection.store(profile, projection: "ProfilePublic")
```

```ts
const guests = connection.store("Profile", "ProfilePublic");
guests.subscribe(GesSubscriptionTarget.store("Profile"));  // the view of this cache
```

Without a name it gets the full state, or the only view. A view the network does not list is refused on the client with
`notShared`. A profile that becomes private leaves `:ProfilePublic` as `notVisible` and stays in the staff's view, and a
change of a field the public view does not show sends guests nothing; its entries carry no revision that would tell.

**Changes through a view.** Each line says for itself whether the client may change entries, and which:

```gess
server owns @Profile {
  as @Profile accepting changes from client visible where party.isAdmin
  as :ProfilePublic accepting changes from client where self = party.viewer visible where card.isPublic or self = party.viewer
}
```

Staff change every profile. A guest changes only their own, and only the fields `:ProfilePublic` shows: a projection never
lets a client create, replace or remove whole entries. An operation names the view it goes through, and its field as the
state calls it, also where the projection renames it:

```ts
guests.requestChange(transaction, [
    { verb: "set", typeName: "Profile", entry: me, field: "name", operand: GesValue.text("Ada") },
]);
```

In C# and Swift the operation's `Projection` (`projection`) names it; a TypeScript cache uses its own view. The server
checks this before your host or handler sees the request and answers `#noRight` with the operations that lack the right, without
saying whether the entry is hidden, protected or missing. Pass the deciding host to `Own` as well, so that a repeated
request with a known key receives its first answer even when the first one, such as archiving, took the right away; and give
each user a party of their own, since keys belong to a party. [Rights to
change](../../specs/Network.md#rights-to-change) has the exact rules.

Scripts name a view the same way, for a subscription, a watch and a store read, and a change goes through the view of the
handle it is written with:

```ges
on Start {
  subscribe @Workflow(:ArchivedWorkflow)
  emit on every creation of @Workflow(:ArchivedWorkflow) as entry named 'archive' Archived(workflow: entry)
}
on Rename(workflow as @Workflow(:WorkflowPublic), title) {
  transaction { set workflow.title to title }
}
```

A view the network does not list is refused: `subscribe` yields false and the transaction is `#unreachable`. Each view
is a cache of its own, so a watch fires only with a subscription of its view, and `@Workflow(:ArchivedWorkflow)[:count]`
counts the archive ([several views](../../specs/HostRuntime.md#several-views)).

**Data that belongs to an object.** Fields with other rights than the rest, such as the private part of an account, fit a
type attached to it. In a block it gets a line of its own with rights of its own, and nothing is taken over from the lines of
the root:

```gess
handle @AccountPersonal of :Personal attached to @Account

server owns @Account {
  as :AccountPublic
  attached @AccountPersonal accepting changes from client where self.@root = party.account visible where self.@root = party.account
}
```

A client builds the attached handle from the one it has, `GesHandle.createAttached("AccountPersonal", account)`
(C# `GesHandle.CreateAttached`, Swift `GesHandle(typeName:attachedTo:)`), and subscribes or resolves it; a type with parts is subscribed
for a whole root. A type attached to the root that no line names is not shared, and a subscription to it is refused
with `notShared`.

Attached entries end with their root. When the server removes an account, every client drops the personal data it holds in the
same push, whether or not it could see the account. The data itself goes with the root only when the host keeps both
with `WithHandleStorage`; there the host also rejects a personal entry without an account with `#missingRoot`. Your own
source or database must delete the attached data itself and answer `missing` for it, or a client that asks again gets it
back. A type `keyed by` the account with `on remove cascade` goes the same way, as [entries of its own](Stores.md#say-what-a-removed-root-does-to-its-entries).
Who may remove an account needs no right to its attached entries; give a line without `visible where` a thought, since everyone
reads it ([attached types](../../specs/Network.md#attached-types)).

**Set the values after login.** The generated typed end sets them with the generated `Account.Party`; values never
travel, and setting them again re-tests what the client holds and pushes what became visible and `notVisible` markers
for what no longer is:

```csharp
server.SetParty(client, new Account.Party(viewer: new ProfileHandle(login.Name)));
```

```swift
try server.setParty(Account.Party(viewer: try ProfileHandle(id: login.name)), client: client)
```

GES authenticates no one: clearing the values at logout is the host's duty, with `SetParty(client, default)` (Swift
`setParty(Account.Party(), client: client)`), or the client keeps seeing what the old values showed. The generated
`Account.IsProfileVisible(state, handle, party)` (Swift `isProfileVisible`, TypeScript `Account.isProfileVisible`) tests the
rule as the owner does, for example to check a rule in tests or to predict what a client sees; the generation holds
it when the state schema is one of its roots, as in `ges schema generate account.gess --root Account --root ProfileState`.

**What party values are for.** Party values describe rights and accounts: a profile, a role, a team, an admin flag. They
change rarely, and each change re-tests every store the side owns, since a resolver may hide entries by a party value
no rule reads. What changes every tick, such as which units a
player currently sees around its camera, belongs to the engine's interest management, not to party values. A rule that
hides an entry answers `notVisible`, which tells the client that the entry exists; a rule hides contents, not existence.
[Party values](../../specs/Network.md#party-values) and [visibility rules](../../specs/Network.md#visibility-rules) define
the rules; [generated party values](../../specs/Schemas.md#generated-party-values) the generated members.

### Let one client at a time edit an entry

> **Since: Unreleased**

Two people who edit the same workflow for half an hour overwrite each other or lose their work to a `#conflict`. A *lease*
tells everybody who works on an entry, and the server refuses changes from anyone else. The server keeps the leases in
memory, and your application decides who gets one.

**Declare it.** A lease type is a handle type that `leases` a root. Its record says who holds the lease, and you choose its
fields. `idle` ends a lease some time after the last action of its holder, `grace` some time after its client dropped out.
The network shares the lease type like any store, and the side that owns it must own the root:

```gess
handle @User with id :Text max 32
schema :Workflow as { name: :Text max 80, steps: :List(:Text max 80) max 50 }
handle @Workflow of :Workflow with id :Text max 64 versioned by revision

schema :Editor as { user: @User }
handle @WorkflowLease of :Editor leases @Workflow idle 900s grace 60s

wire schema :Notice as { text: :Text max 200 }

network :Office as {
  party user: @User
  server sends :Notice reliable
  server owns @Workflow accepting changes from client
  server owns @WorkflowLease accepting changes from client
}
```

**Grant it.** A `GesLeases` object holds the leases of one lease type. Its policy is asked whenever a lease would begin:

```csharp
sealed class Editors : IGesLeasePolicy
{
    public GesLeaseDecision Decide(GesLeaseRequest request)
    {
        var user = request.PartyValues["user"];                  // the party values of the client's end
        if (user.IsNothing) return GesLeaseDecision.Refuse("login");
        if (request.Holder is not null && !request.TakeOver) return GesLeaseDecision.Leased;
        return GesLeaseDecision.Grant(GesValue.GesRecord("Editor", ("user", user)));
    }

    public void Failed(Exception exception) => Console.Error.WriteLine(exception);
}

var leases = new GesLeases(workflowLease, end.Clock, new Editors()); // workflowLease: Set.HandleType("WorkflowLease")
end.AddLeases(leases);                                              // end: the GesNetworkServerEnd
```

```swift
final class Editors: GesLeasePolicy {
    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision {
        let user = request.partyValues["user"]                         // the party values of the client's end
        if user.isNothing { return try .refuse(detail: "login") }
        if request.holder != nil && !request.takeOver { return .leased }
        return .grant(.record(typeName: "Editor", [("user", user)]))
    }

    func failed(_ error: any Error) { print(error) }
}

let leases = try GesLeases(type: workflowLease, clock: end.clock, policy: Editors()) // workflowLease: set.handleType("WorkflowLease")
try end.addLeases(leases)                                                           // end: the GesNetworkServerEnd
```

This policy lets a client take a lease over when it asks for that. Return `Leased` there too to forbid it, or grant it to
administrators only. From now on the end decides the requests for leases itself, without an event, refuses changes against
another client's lease with `#leased` before you hear of them, and shows a lease only to clients that see the workflow. A
client has one session: two windows of one user hold leases against each other.

**Without a script host** nothing more is needed, as long as you decide each request when it arrives. A command of your own that
changes a workflow for a client asks `leases.MayChange(entry, end.LeaseSession(client, workflowLease))` first.

**With a host** that decides the requests, as in [an owner without a Program](#an-owner-without-a-program), give it the leases as well. It checks each
request once more when its turn comes, since a lease may have begun or ended meanwhile, and its scripts see the leases:

```csharp
var host = GameEventScriptHost.CreateBuilder()
    .WithClock(end.Clock)
    .WithHandleSource(workflow, workflows)          // workflows: your IGesHandleSource
    .WithLeases(leases)
    .WithStoreListener("Workflow", end.StoreListener)
    .Build();
```

```swift
let host = try GameEventScriptHost.makeBuilder()
    .withClock(end.clock)
    .withHandleSource(workflows, for: workflow)     // workflows: your GesHandleSource
    .withLeases(leases)
    .withStoreListener(end.storeListener, for: "Workflow")
    .build()
```

The store listener matters in both cases: through it the end learns that a workflow was removed, which ends its lease. A script of
that host reads the lease type like any read-only store and can watch it:

```ges
on Start {
  emit on every creation of @WorkflowLease as lease named 'taken' Taken(lease: lease)
  emit on every removal of @WorkflowLease as lease named 'ended' Ended(lease: lease)
}
on Taken(lease as @WorkflowLease) { emit Log(text: lease.user.@id, workflow: lease.@root) }
```

**Show it on the client.** The client subscribes to the lease store with a script's `subscribe @WorkflowLease`, or natively through the
connection's change route, and creates a `GesLeaseView` for the entry on the screen:

```csharp
connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("WorkflowLease"));
var view = new GesLeaseView(connection, workflowLease, entry);       // entry: the @Workflow handle
view.Changed += () =>
{
    editor.Enabled = view.State == GesLeaseViewState.Mine;
    banner.Text = view.State == GesLeaseViewState.Other ? $"{view.Holder["user"].Handle?.Id} is editing." : "";
    if (view.LostReason is { } reason) banner.Text = $"You no longer edit this workflow ({reason}).";
};
view.Acquire();   // when the user starts to edit
view.Acted();     // on every action of the user; it sends at most every 30 seconds
view.Release();   // when the user is done
```

```swift
_ = try connection.changeRoute.subscribe(.forStore("WorkflowLease"))
let view = try GesLeaseView(connection: connection, leaseType: workflowLease, entry: entry) // entry: the @Workflow handle
view.onChange = { [unowned view] in
    editor.isEnabled = view.state == .mine
    banner.text = view.state == .other ? "\(view.holder["user"].handleValue?.id.asText ?? "Somebody") is editing." : ""
    if let reason = view.lostReason { banner.text = "You no longer edit this workflow (\(reason))." }
}
_ = try view.acquire()   // when the user starts to edit
_ = view.acted()         // on every action of the user; it sends at most every 30 seconds
_ = view.release()       // when the user is done
```

A browser imports the same view from `@gameeventscript/network/lease`. Offer `TakeOver` (Swift and TypeScript `takeOver`) beside the
banner when your policy allows it; the previous holder's view then goes to `Other` with the lost reason `TakenOver`.

**What a save gets.** A client that saves and then releases may send both at once, since requests are decided in order. After a
lease was lost, a save depends on who holds the entry now:

- Somebody else holds it: the save is rejected with `#leased`, and its issues name the operations. Nothing of it was applied, and a
  key of the request is free again.
- Nobody holds it: the save is decided like any other. A lease protects the work of its holder, it is no right to
  write, so keep `without overwrite` on the workflow when a stale save must not win.

A client that resumes within `grace` still holds its lease. One that reconnects without resuming, or finds the server restarted, does not, and nothing takes
the lease again for it: call `Acquire` again when the user still wants to edit.

**Limits.** A session holds 16 leases unless you pass another `maxPerSession`. The owner's own transactions, loads and reports pass every
lease. While somebody leases an entry, a [compensation](../../specs/HostRuntime.md#compensation) leaves it alone and
answers `#conflict`. When the party values of a client change, its leases end, so that they never pass to the next user. The rules are in
[Leases](../../specs/HostRuntime.md#leases), [Leases in a host](../../specs/HostRuntime.md#leases-in-a-host) and
[Leases on a network](../../specs/Network.md#leases).

## 10. Reconnect and resume

> **Since: Unreleased**

Browsers drop WebSockets when a laptop sleeps or the network changes, and phones lose a game for a
few seconds in a tunnel. A client end with a [reconnect policy](#6-connect-two-machines-over-tcp)
connects again after such a drop. What follows depends on the server: it starts a *new session*, or it
*resumes* the old one as if the drop never happened.

**What a client sees.** Only a lost transport (`network.transportClosed`), a timeout
(`network.timeout`) and a server that closes with `network.restarting` reconnect. A kick
(`network.closed`), a refusal, an error or a session that never reached `connected` stays final, and
so does the last attempt of a limited policy: the end then reports the ordinary `disconnected`. While
it waits, the end reports `reconnecting` with the attempt, its delay and the drop's code; the
connection's state is `suspended`, and everything sent meanwhile, of every class, queues within the
usual limits. The next attempt carries the token set last with `SetToken` (Swift `setToken`,
TypeScript `setToken`), so the `reconnecting` event is the place to set a fresh one. Then the end
reports `reconnected`, whose `Resumed` (Swift and TypeScript `resumed`) tells the two cases apart:

| | New session (`resumed` false) | Resumed session (`resumed` true) |
| --- | --- | --- |
| sends made while reconnecting | dropped; only what is sent after `reconnected` arrives | delivered once, in order |
| messages under way at the drop | may or may not have arrived | every reliable message and transfer arrives exactly once |
| caches | emptied: one `storeUpdated` per cache with every entry in `removed`, reason `reset` | kept, no event |
| store subscriptions | sent again; the server answers them as for a new client | kept |
| open change requests | answered `#unreachable` at once | kept; their answers arrive |
| on the server | `connecting` and `clientConnected` under a new client id | `connecting`, then `clientResumed` under the previous client id |

**After a new session, show "loading".** The `reset` removals empty every view that reads a cache, and
the data returns only as the server answers the subscriptions sent again, so a view briefly shows its
loading state, not "deleted": treat `reset` like a cache that has not loaded yet. A resumed session
reports no removals, and its views stay as they were. Every change request that was waiting is
answered `#unreachable`, because the new session cannot tell whether the old one delivered it. A client
may repeat it with the same idempotency key: the owner recognizes the repeat when its host gives the
account the same author party in `Own` for every session
([idempotency keys](../../specs/HostRuntime.md#idempotency-keys)).

**What a server decides.** A server resumes only when its options set a resume window, 0 by default,
at most one hour. Within the window it keeps the session of a client whose transport ended or timed
out: the end reports `clientSuspended`, and the client keeps its id, its party values, the stores registered
with `Own` on its connection, its subscriptions and everything queued for it. Its `welcome` gave the client a resume key, which
the reconnecting client presents in its `hello`. The end then reports `connecting` for the new
transport as for any client, and `Previous` (Swift `previous`) names the suspended or still connected
client that holds this key, or is -1; a typed end passes it to `OnConnecting` (Swift `.connecting`) as
`previous`. GES does not decide which session a token may continue; the host
does, in `connecting`:

- `Resume(client, previous)` (Swift `resume(client:previous:)`) continues the previous client's
  session; the connecting client id disappears without an event, and the end reports
  `clientResumed` for the previous id once the client's first packet arrives;
- doing nothing accepts the client as a new session, and `Refuse` refuses it; either way a presented
  key that was not resumed ends the previous client with `network.notResumed`.

A suspended client that does not return within the window ends with `network.notResumed`, and so does
the one suspended longest when more than `maxSuspended` (256 by default, an argument of the server
end) wait. Both end with `clientDisconnected`, the place to release what the host keeps per client.

### A browser user interface against an account server

The account server issues a session token at login, for example over HTTPS, and the page keeps it in
`sessionStorage`. The session declares a message that carries the next token, beside the stores of
[party values](#party-values-and-visibility-rules):

```gess
wire schema :SessionToken as {
  token: :Text max 64
}

network :Account as {
  party viewer: @Profile
  server sends :SessionToken reliable
  server owns @Profile accepting changes from client where self = party.viewer visible where card.isPublic or self = party.viewer
}
```

The server resumes for five minutes. In `connecting` it looks the token up in its own session table; a
known token whose account owns the previous client resumes it, any other known token starts a new
session, whose party values the host sets right there. After every connection or resumption it rotates
the token, and at logout it revokes the token and closes the client. Its typed end reports the
previous client as the last argument of `OnConnecting` (Swift `.connecting`) and resumes it with
`Resume`:

```csharp
var options = GesNetworkOptions.Message(GesNetworkServerSecurity.None); // wss: a TLS proxy protects the transport
options.ResumeWindowMicroseconds = 300_000_000;                        // five minutes
var listener = GesNetworkSocketListener.ListenWebSocket(new IPEndPoint(IPAddress.Any, 7777), "/account",
    Account.Bound, options, ["https://app.example.com"]);
using var end = new GesNetworkServerEnd(Account.Bound, listener, new GesSystemClock());
var account = new Account.Server(end);
var handler = new Sessions(account, sessions); // sessions: your table of logins
while (true)
{
    await end.WaitAsync();
    account.Poll(ref handler);
}

struct Sessions(Account.Server account, SessionTable sessions) : Account.IServerHandler
{
    public void OnConnecting(int client, ReadOnlySpan<byte> token, int previous)
    {
        var login = sessions.Find(token);               // null for an unknown or revoked token
        if (login is null)
        {
            account.Refuse(client, "login");
            return;
        }

        if (previous >= 0 && previous == login.Client)
        {
            account.Resume(client, previous);           // same account, same session
            return;
        }

        if (login.Client >= 0) account.Close(login.Client, "replaced"); // a reload or a second tab
        login.Client = client;
        account.SetParty(client, new Account.Party(viewer: new ProfileHandle(login.Name)));
    }

    public void OnClientConnected(int client, GesNetworkSecurity security)
    {
        account.Connection(client).Own(profile, profiles, sessions.Author(client)); // a resumed client keeps it
        account.Send(new SessionToken { Token = sessions.Rotate(client) }, client);
    }

    public void OnClientResumed(int client, GesNetworkSecurity security) =>
        account.Send(new SessionToken { Token = sessions.Rotate(client) }, client);

    public void OnClientDisconnected(int client, string code, string detail, bool byPeer) =>
        sessions.Release(client);                       // the token stays valid until logout
}
```

```swift
var options = GesNetworkOptions.message(server: .unencrypted) // wss: a TLS proxy protects the transport
options.resumeWindowMicroseconds = 300_000_000                  // five minutes
let listener = try await GesNetworkSocketListener.listenWebSocket(host: "0.0.0.0", port: 7777, path: "/account",
    network: Net.Account.bound, options: options, allowedOrigins: ["https://app.example.com"])
let end = try GesNetworkServerEnd(network: Net.Account.bound, acceptor: listener, clock: GesSystemClock())
let account = try Net.Account.Server(end)
while true {
    try await end.wait()
    try account.poll { event in
        switch event {
        case .connecting(let client, let token, let previous):
            guard let login = sessions.find(Array(token)) else { // nil for an unknown or revoked token
                try account.refuse(client: client, detail: "login")
                return
            }
            if previous >= 0 && previous == login.client {
                try account.resume(client: client, previous: previous) // same account, same session
                return
            }
            if login.client >= 0 { try account.close(client: login.client, detail: "replaced") } // a reload or a second tab
            login.client = client
            try account.setParty(Net.Account.Party(viewer: try Net.ProfileHandle(id: login.name)), client: client)
        case .clientConnected(let client, _):
            try account.connection(client: client).own(profile, resolver: profiles, party: sessions.author(client))
            var next = Net.SessionToken()
            next.token = sessions.rotate(client)
            _ = try account.send(next, client: client)
        case .clientResumed(let client, _): // a resumed client keeps what it owned
            var next = Net.SessionToken()
            next.token = sessions.rotate(client)
            _ = try account.send(next, client: client)
        case .clientDisconnected(let client, _, _, _):
            sessions.release(client) // the token stays valid until logout
        default:
            break
        }
    }
}
```

`previous` only says which session the presented key belongs to. The check `previous == login.Client`
is what ties it to the account: without it, any valid token with someone else's key would take over
that session. A rotated token may not reach the client when the connection drops right after the
rotation and the next session is new, so keep the previous token valid until a connection presents the
new one. The author party passed to `Own` (`profile` and `profiles` as in [section 9](#9-share-stores-over-a-session))
belongs to the account, not to the connection, so that a repeated change request is recognized across
sessions. At logout, revoke the token and close the client with `Close(client, "logout")` (Swift
`close(client:detail:)`): a closed client does not reconnect, and closing forgets its party values.

The TypeScript client keeps the token current and sets it before every attempt. Its typed end reports
the reconnecting events beside the token message:

```ts
import { GesSystemClock } from "@gameeventscript/runtime";
import { GesNetworkClientEnd, GesNetworkOptions, GesNetworkReconnect, GesNetworkWebSocketConnector } from "@gameeventscript/network";
import { Account } from "./account.js"; // ges schema generate account.gess --language typescript

const token = () => new TextEncoder().encode(sessionStorage.getItem("token") ?? "");
const account = new Account.Client(new GesNetworkClientEnd(Account.bound, new GesNetworkWebSocketConnector("wss://app.example.com/account"),
    GesNetworkOptions.message(), token(), new GesSystemClock(), new GesNetworkReconnect({ maxDelayMicroseconds: 10_000_000 })));
account.profileStore.listen((event) => {
    if (event.kind === "updated" && event.removed.some((removal) => removal.reason === "reset")) view.showLoading();
});

// poll from requestAnimationFrame, or from a timer at account.end.nextDeadline
account.poll((event) => {
    switch (event.kind) {
        case "sessionToken":
            sessionStorage.setItem("token", event.value.token);
            break;
        case "reconnecting":
            view.showOffline(event.attempt);
            account.setToken(token()); // the newest token the server sent
            break;
        case "reconnected":
            view.showOnline(event.resumed); // false: views show "loading" until the subscriptions answer
            break;
        case "disconnected":
            view.showLogin(event.code); // logout, a refused token, or the last attempt failed
            break;
    }
});
```

**Reloading the page.** A reload loses the client end with its caches, queued messages, counters and
resume key, so a reloaded page never resumes. It connects as a new session with the token it kept in
`sessionStorage`; the server finds the account's previous, now suspended client in `connecting` and
closes it, as above, or that client ends with `network.notResumed` when the window passes. Plan the user
interface accordingly: a network drop keeps the page, its views and its pending changes; a reload is a
new session, logged in again by the kept token.

### A game with short drops

A game server keeps a player's place for a few seconds:

```csharp
var options = GesNetworkOptions.Datagram(GesNetworkServerSecurity.Key(serverKey));
options.ResumeWindowMicroseconds = 20_000_000;            // 20 seconds
using var end = new GesNetworkServerEnd(Game.Bound, listener, new GesSystemClock(), maxSuspended: 64);
```

```swift
var options = GesNetworkOptions.datagram(server: .key(serverKey))
options.resumeWindowMicroseconds = 20_000_000             // 20 seconds
let end = try GesNetworkServerEnd(network: Net.Game.bound, acceptor: listener, clock: GesSystemClock(), maxSuspended: 64)
```

`connecting` resumes when the player's ticket names the previous client, as above. `clientSuspended`
is the moment to freeze the player's avatar and tell the others "reconnecting"; `clientResumed`
unfreezes it, and the client receives the newest state of every `latest` topic again in full, then
continues. `clientDisconnected` with `network.notResumed` removes the player from the match.
On the client, `reconnecting` shows a short "connection lost" overlay; `reconnected` with resumed false
means the match continued without it, so the client joins again as after a fresh start.

`maxSuspended` bounds what dropped clients cost: each keeps its queues and store memory for at most the
window. Choose it near the number of players a server holds, so that a mass drop, such as a router
restart, keeps everyone's place.

### While a client is suspended

Nothing leaves for a suspended client, so everything for it waits in its send queue. Sends and
publishes count toward the queue's bytes (`MaxSendQueueBytes`, 1 MiB by default): one that does not fit
reports `queueFull` as for a slow client, and that client misses it. Store pushes and change answers
are not limited by bytes but by the 65536 messages a queue holds; when the queue is full, the next one
ends the client with `network.queueFull`, and the server end reports `clientDisconnected` with that
code. When the client comes back, its key names no session any more, so
`connecting` has no previous client and the host accepts it as a new session: the client reports
`reconnected` with resumed false, empties its caches with `reset` and answers its open change requests
`#unreachable`. With a window of minutes and busy stores that is a realistic outcome, not an error;
the client handles it like any new session. Raise `MaxSendQueueBytes` for sends that must survive a long
window, or keep the window short.

### Security

GES authenticates no party. The resume key proves only that whoever presents it read the `welcome` of
the session it names; the host's check of its own token in `connecting` decides who the client is, as
for every connection, and its comparison with the account of `Previous` decides whether that client may
continue the session. On an unencrypted session anyone who reads the transport sees the token and the
key and can take the session over, so resume only over encrypted sessions or over TLS: a browser client
uses `wss`, and a native client [encrypts](#7-protect-the-connection) with a pinned server key. Keys are
rotated with every resumption, compared in constant time and never resume an encrypted session over a
weaker one. [Resuming](../../specs/Network.md#resuming) defines the exact rules.

## 11. Generic servers

> **Since: Unreleased**

A typed end belongs to one network. A library that runs the sessions of *many* networks, such as a server kit shared by
several apps, polls the untyped server end with `PollValues` (Swift `pollValues`) instead. It reports the events of `Poll`
in the same order and decodes every message: the handler receives the event and a `GesValue`, which is the Message or Record
the client sent and Nothing for every other event. With the [model protocols](Schemas.md#14-mark-roots-and-generate-models) the library needs no
generated wire code; the application hands it the bound network, the models it handles and the stores it owns.

```csharp
public sealed class AppServer(GesNetworkServerEnd end, Func<string, string?> userOf, Func<string, GesValue> partyOf)
    : IGesNetworkValueHandler
{
    private readonly Dictionary<string, Action<GameEventScriptMessage, int>> _commands = new();
    private readonly Dictionary<string, (GesHandleType Type, IGesHandleResolver Source, GameEventScriptHost Host)> _parts = new();
    private readonly Dictionary<int, string> _users = new();

    public void On<TModel>(GesMessageModelReader<TModel> reader, Action<TModel, int> handle) where TModel : IGesMessageModel
        => _commands.Add(reader.MessageName, (message, client) => handle(reader.Read(message), client));

    public void Own(GesHandleType type, IGesHandleResolver source, GameEventScriptHost host)
        => _parts.Add(type.Name, (type, source, host));

    public void Poll()
    {
        var handler = this;
        end.PollValues(ref handler);
    }

    public void Handle(GesNetworkEndEvent networkEvent, GesValue value)
    {
        var client = networkEvent.Client;
        var previous = networkEvent.Previous;
        switch (networkEvent.Kind)
        {
            case GesNetworkEndEventKind.Connecting:
                var user = userOf(Encoding.UTF8.GetString(networkEvent.Payload)); // your check of the token
                if (user is null) end.Refuse(client, "login");
                else if (previous >= 0 && _users.GetValueOrDefault(previous) == user) end.Resume(client, previous);
                else _users[client] = user;
                break;
            case GesNetworkEndEventKind.ClientConnected:                          // a resumed client keeps all this
                end.SetParty(client, partyOf(_users[client]));
                foreach (var (type, source, host) in _parts.Values)
                    end.Connection(client).Own(type, source, party: client + 1, host);
                break;
            case GesNetworkEndEventKind.ClientDisconnected:
                _users.Remove(client);
                break;
            case GesNetworkEndEventKind.Message when value.Message is { } message:
                if (_commands.TryGetValue(message.Name, out var command)) command(message, client);
                break;
            case GesNetworkEndEventKind.ChangeRequested:
                var request = networkEvent.ChangeRequest!;
                if (_parts.TryGetValue(request.Operations[0].TypeName, out var owner))
                    owner.Host.SubmitChangeRequest(request, end.Connection(client).ChangeAnswers);
                break;
        }
    }
}

var server = new AppServer(end, logins.UserOf, user => new Account.Party(viewer: new ProfileHandle(user)).ToGesValue());
server.On(Model.Rename.ModelReader, (rename, client) => game.Rename(client, rename.Name));
server.Own(profile, host.StorageResolver(profile), host); // host keeps the profiles (WithHandleStorage), pumped beside server.Poll()
```

```swift
public final class AppServer {
    private let end: GesNetworkServerEnd
    private let userOf: (String) -> String?
    private let partyOf: (String) throws -> GesValue
    private var commands: [String: (GameEventScriptMessage, Int) throws -> Void] = [:]
    private var parts: [String: (type: GesHandleType, source: any GesHandleResolver, host: GameEventScriptHost)] = [:]
    private var users: [Int: String] = [:]

    public init(end: GesNetworkServerEnd, userOf: @escaping (String) -> String?, partyOf: @escaping (String) throws -> GesValue) {
        (self.end, self.userOf, self.partyOf) = (end, userOf, partyOf)
    }

    public func on<Model: GesMessageModel>(_: Model.Type, _ handle: @escaping (Model, Int) throws -> Void) {
        commands[Model.messageName] = { message, client in try handle(Model(message: message), client) }
    }

    public func own(_ type: GesHandleType, source: any GesHandleResolver, host: GameEventScriptHost) {
        parts[type.name] = (type, source, host)
    }

    public func poll() throws { try end.pollValues { event, value in try handle(event, value) } }

    private func handle(_ event: GesNetworkEndEvent, _ value: GesValue) throws {
        let client = event.client
        switch event.kind {
        case .connecting:
            guard let user = userOf(String(decoding: event.payload, as: UTF8.self)) else { // your check of the token
                return try end.refuse(client: client, detail: "login")
            }
            if event.previous >= 0 && users[event.previous] == user {
                try end.resume(client: client, previous: event.previous)
            } else {
                users[client] = user
            }
        case .clientConnected: // a resumed client keeps all this
            guard let user = users[client] else { return }
            try end.setParty(partyOf(user), client: client)
            for part in parts.values {
                try end.connection(client: client).own(part.type, resolver: part.source, party: client + 1, host: part.host)
            }
        case .clientDisconnected: users[client] = nil
        case .message:
            if let message = value.messageValue { try commands[message.name]?(message, client) }
        case .changeRequested:
            guard let request = event.changeRequest, let part = parts[request.operations[0].typeName] else { return }
            part.host.submitChangeRequest(request, sink: try end.connection(client: client).changeAnswers)
        default: break
        }
    }
}

let server = AppServer(end: end, userOf: logins.user, partyOf: { try Net.Account.Party(viewer: Net.ProfileHandle(id: $0)).toGesValue() })
server.on(Model.Rename.self) { rename, client in game.rename(client, rename.name) }
server.own(profile, source: try host.storageResolver(profile), host: host) // host keeps the profiles (withHandleStorage), pumped beside server.poll()
```

- **Client bytes.** A message that does not decode never reaches the handler. The end closes that client with the detail a
  typed end gives, such as `undecodable Commands`, and goes on with the others. A decoded message always reads into the model
  of the same declaration; an error your own handler throws leaves the poll, as with every end.
- **Message sets.** The message names its handler. A set with [parameters](Schemas.md#17-carry-values-with-every-message-of-a-set)
  arrives as its envelope, named after the set, so register the set's model. The payloads of a schema route are Records, and
  the event's `Route` tells them apart: `end.Network.Network.Routes[route].Root` is its schema.
- **Change requests.** Find the owner by the `TypeName` of an operation, not by the event's `Route`, which counts the
  [views](../../specs/Network.md#choosing-a-view) of a store: one resolver serves all views of its type, and the request keeps
  the view of each operation in `Projection`. A request holds at least one operation.
- **Sending.** The application can wrap the same end in its typed end and send with it while the library polls. Take events
  from one of them only, since each event goes to the poll that took it.
- **Cost.** The value belongs to you and may outlive the handler, while the event's payload is borrowed. Decoding allocates
  for every message, so a game that receives each client's input many times a second keeps its typed end.

## Next steps

- [GES network](../../specs/Network.md) defines the handshake, the limits, the wire format and
  every code; [stores](../../specs/Network.md#stores) defines how a session carries them, and
  [reconnecting](../../specs/Network.md#reconnecting) and [resuming](../../specs/Network.md#resuming) what survives a drop.
- [Describe data with schemas](Schemas.md) explains the records a route carries.
- [Refer to host objects with handles](Handles.md) and [Keep and change state with stores](Stores.md) explain the
  handles and stores a network shares.
