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
sessions: pass `allowedOrigins: ["https://game.example.com"]` (C# as the last argument of
`ListenWebSocket`), and an upgrade from any other origin, or without one, receives 403.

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

The end reports `reconnecting` with the attempt and its delay, which may set a fresh token with
`SetToken` (Swift `setToken`), then `reconnected`. Each attempt starts a new session: sends made
meanwhile are dropped, every open change request is answered `#unreachable`, each cache is emptied
with the removal reason `reset` and the store subscriptions are sent again, so a client refreshes its
view from `reconnected` on. A server that restarts closes its clients with `Close(detail, reconnect: true)`
(Swift `close(_:reconnect:)`), so they come back; any other close stays final.

**Resuming.** *(Since: Unreleased)* A server whose options set a resume window keeps a dropped
client's session for that long, and a reconnecting client end continues it instead of starting anew:
nothing it queued is lost, every message arrives once and its caches stay. The server end reports
`clientSuspended`, then a `connecting` event for the new transport that names the previous client;
check the token as always and resume:

```csharp
serverOptions.ResumeWindowMicroseconds = 30_000_000;
// In the server end's handler:
if (e.Kind == GesNetworkEndEventKind.Connecting && e.Previous >= 0 && TokenIsValid(e.Payload))
    server.Resume(e.Client, e.Previous);
```

```swift
serverOptions.resumeWindowMicroseconds = 30_000_000
// In the server end's handler:
if event.kind == .connecting && event.previous >= 0 && tokenIsValid(event.payload) {
    try server.resume(client: event.client, previous: event.previous)
}
```

The end then reports `clientResumed` for the previous client id, and the client end `reconnected`
with resumed set. A client that does not come back within the window ends with
`network.notResumed`. The resume key in `welcome` proves only that the client read that `welcome`,
so resume over encrypted sessions or TLS.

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
is borrowed until it returns. A typed end exposes its untyped end as `End` (Swift `end`).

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
it now holds at another content hash, `Removed` those the owner removed and `Evicted` those the client dropped to stay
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

- The client host registers the connection's `ChangeRoute` (Swift `changeRoute`) for the type with
  `WithChangeRoute(type, route)`. The block stays `#pending` until the answer arrives.
- The server registers the store with `Own(type, resolver, party)`, where the party, at least 1, names the client as
  the author of its requests, for example `Own(Unit, Units, party: client + 1)`. Its connection reports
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
`GesChangeBase(of:state:field:index:)`). The layout must hold the state schema as a type, so generate it with the network
and the state as roots, for example `ges schema layout game.gess --root Game --root UnitState`:

```ts
import { GesChangeBase } from "@gameeventscript/runtime/encode";

const read = units.entry("u1")!; // the entry as read, before the edit
units.requestChange(transaction, [
    { verb: "set", typeName: "Unit", entry: read.handle, field: "name", operand: GesValue.text("Scout"),
      base: GesChangeBase.of(layout, "Unit", read.value, { field: "name" }) },
]);
```

Pass the state the client read, not the edited copy. Only the first operation on a path carries a base: none after a
`removeAll` of the type, after an operation on the same entry without a field, on the same field without an index or on
the same element. A client that holds only a projection (`owns ... as :P`) computes field bases for the fields `:P` takes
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
            if (operation.Field == "displayName" && operation.Operand.ValueKind == GesBytecodeTypeKind.Text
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

Without `accepting changes from` the server answers every request with `#noRight`. A request whose answer never arrives,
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

To decide each request in game code instead of committing it, register the units with `WithHandleResolver` (Swift
`withHandleResolver(_:for:)`) and a participant with `WithChangeParticipant` (Swift `withChangeParticipant(_:for:)`):
the host proposes each checked request with its proposed states and changed fields, the participant writes an accepted
one itself and reports it with `ReportChanges`. A native validator (`WithChangeValidator`) decides rights before the
checks.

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

**Hiding needs false or nothing.** The rule hides an entry only when it is false or gives nothing, and `or` and `and` are
three-valued as in scripts: before the viewer is set, `party.viewer` is nothing, so `card.isPublic or self = party.viewer`
is still true for a public profile, while a private one stays hidden. An absent party value inside a subexpression
therefore does not hide what another part of the rule shows.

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

## Next steps

- [GES network](../../specs/Network.md) defines the handshake, the limits, the wire format and
  every code; [stores](../../specs/Network.md#stores) defines how a session carries them.
- [Describe data with schemas](Schemas.md) explains the records a route carries.
- [Refer to host objects with handles](Handles.md) and [Keep and change state with stores](Stores.md) explain the
  handles and stores a network shares.
