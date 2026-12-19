// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesSchemaLayout, GesVirtualClock } from "../../runtime/src/index.js";
import * as DeflateModule from "../src/deflate.js";
import * as Sha256Module from "../src/sha256.js";
import * as WireModule from "../src/wire.js";
import {
    GesBoundNetwork,
    GesNetworkClientEnd,
    GesNetworkCodes,
    GesNetworkConnection,
    GesNetworkMemoryTransport,
    GesNetworkMessageConnector,
    GesNetworkOptions,
    GesNetworkReconnect,
    GesNetworkWebSocketConnector,
    type GesNetworkEndEvent,
    type GesNetworkEvent,
    type GesWebSocketLike,
} from "../src/index.js";

// The internal helpers, which the declarations of the package omit.
const Wire = WireModule as unknown as {
    readVarint(source: Uint8Array, cursor: { position: number; value: number }, maximumBytes?: number): number;
    writeVarint(target: Uint8Array, position: number, value: number): number;
    varintSize(value: number): number;
};
const Deflate = DeflateModule as unknown as {
    GesNetworkDeflater: new () => { compress(data: Uint8Array, output: Uint8Array): number };
    GesNetworkInflater: new () => { inflate(input: Uint8Array, output: Uint8Array): boolean };
};
const Sha256 = Sha256Module as unknown as { sha256(data: Uint8Array, target: Uint8Array): void };

// `ges schema layout` of: client sends Commands (one message Move) reliable, server sends :Pack bulk.
const layout = JSON.stringify({
    layout: 1,
    roots: ["Files", "Commands", "Pack"],
    parameters: [],
    types: [
        { name: "Commands", kind: "messages", hash: "d320284a9207f6e3", bindingHash: "b7234dd39d87a6a1", bindingHashDepends: [], maxByteCount: 1, maxByteCountDepends: [], members: ["Move"], memberWidth: 0 },
        {
            name: "Move", kind: "message", hash: "e15a10c23551870e", bindingHash: "8d071bcf6a14ac55", bindingHashDepends: [], maxByteCount: 1, maxByteCountDepends: [],
            fields: [{ name: "x", path: "x", optional: false, key: false, unlabeled: false, encoding: { kind: "integer", type: "Number", unit: "none", range: true, wrapping: false, lower: 0, maxIndex: 255, width: 8, deltaRange: 0, deltaWidth: 0, depends: [] } }],
            tags: [],
        },
        {
            name: "Pack", kind: "schema", hash: "c84b7ca889cbae0e", bindingHash: "4c101cbe47c7cca2", bindingHashDepends: [], maxByteCount: 200003, maxByteCountDepends: [],
            fields: [{
                name: "data", path: "data", optional: false, key: false, unlabeled: false,
                encoding: {
                    kind: "list", dice: false, maxCount: 200000, width: 18, keyed: false, positionWidth: 0,
                    element: { name: "[]", path: "data[]", encoding: { kind: "integer", type: "Number", unit: "none", range: true, wrapping: false, lower: 0, maxIndex: 255, width: 8, deltaRange: 0, deltaWidth: 0, depends: [] } },
                },
            }],
        },
    ],
    networks: [{
        name: "Files", hash: "5f35b0d070227938",
        routes: [
            { index: 0, side: "client", verb: "sends", root: "Commands", class: "reliable", rateMicroseconds: 0 },
            { index: 1, side: "server", verb: "sends", root: "Pack", class: "bulk", rateMicroseconds: 0 },
        ],
    }],
});

const network = (): GesBoundNetwork => GesBoundNetwork.fromLayoutText(layout, "Files");

// A welcome as a server without limits of its own sends it: version, packet limit, baseline limit, transfer limit and
// the compressions it accepts.
function welcome(): Uint8Array {
    const packet = new Uint8Array(32);
    let position = 0;
    packet[position++] = 3;
    for (const value of [1, 16384, 65536, 1 << 20, 1]) position = Wire.writeVarint(packet, position, value);
    return packet.slice(0, position);
}

function retry(cookie: number[], key: number): Uint8Array {
    return Uint8Array.from([2, cookie.length, ...cookie, key, ...new Array<number>(key).fill(7)]);
}

function events(connection: GesNetworkConnection): GesNetworkEvent[] {
    const result: GesNetworkEvent[] = [];
    for (let next = connection.nextEvent(); next.kind !== "none"; next = connection.nextEvent()) result.push(next);
    return result;
}

function helloSent(): GesNetworkConnection {
    const connection = GesNetworkConnection.createClient(network(), new Uint8Array(0), 0, GesNetworkOptions.message());
    assert.ok(connection.transmit(new Uint8Array(16384)) > 0);
    return connection;
}

test("varints read canonically at their limits", () => {
    const read = (bytes: number[], maximum = 5): [number, number, number] => {
        const cursor = { position: 0, value: -1 };
        return [Wire.readVarint(Uint8Array.from(bytes), cursor, maximum), cursor.position, cursor.value];
    };
    assert.deepEqual(read([0]), [1, 1, 0]);
    assert.deepEqual(read([0x7f]), [1, 1, 127]);
    assert.deepEqual(read([0x80, 0x01]), [1, 2, 128]);
    assert.deepEqual(read([0xff, 0xff, 0xff, 0xff, 0x0f]), [1, 5, 2 ** 32 - 1]);
    // A fifth byte beyond 32 bits, a sixth byte, a zero continuation and missing bytes.
    assert.equal(read([0xff, 0xff, 0xff, 0xff, 0x10])[0], -1);
    assert.equal(read([0x80, 0x80, 0x80, 0x80, 0x80, 0x00])[0], -1);
    assert.equal(read([0x80, 0x00])[0], -1);
    assert.equal(read([0x80])[0], 0);
    assert.equal(read([])[0], 0);
    // 64-bit varints end with a tenth byte of at most 1.
    assert.deepEqual(read([0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x0f], 10), [1, 8, 2 ** 53 - 1]);
    assert.equal(read([0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x02], 10)[0], -1);
    for (const value of [0, 127, 128, 16383, 16384, 2 ** 31, 2 ** 32 - 1]) {
        const buffer = new Uint8Array(10);
        const end = Wire.writeVarint(buffer, 0, value);
        assert.equal(end, Wire.varintSize(value));
        assert.deepEqual(read(Array.from(buffer.subarray(0, end))), [1, end, value]);
    }
});

test("deflate round-trips and rejects a stream of another length", () => {
    const data = new Uint8Array(70000);
    for (let index = 0; index < data.length; index++) data[index] = index % 3 === 0 ? index % 251 : 42;
    const compressed = new Uint8Array(data.length + 64);
    const length = new Deflate.GesNetworkDeflater().compress(data, compressed);
    assert.ok(length > 0 && length < data.length);
    const output = new Uint8Array(data.length);
    assert.ok(new Deflate.GesNetworkInflater().inflate(compressed.subarray(0, length), output));
    assert.deepEqual(output, data);
    assert.ok(!new Deflate.GesNetworkInflater().inflate(compressed.subarray(0, length), new Uint8Array(data.length - 1)));
    assert.equal(new Deflate.GesNetworkDeflater().compress(data, new Uint8Array(8)), -1);
});

test("sha256 matches the standard vectors", () => {
    const hex = (bytes: Uint8Array): string => Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
    const digest = new Uint8Array(32);
    Sha256.sha256(new Uint8Array(0), digest);
    assert.equal(hex(digest), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    Sha256.sha256(Uint8Array.from([0x61, 0x62, 0x63]), digest);
    assert.equal(hex(digest), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
});

test("a retry with a key closes a client without GES encryption with network.insecure", () => {
    const connection = helloSent();
    connection.receive(retry([], 32), 0);
    const closed = events(connection).at(-1)!;
    assert.equal(connection.state, "closed");
    assert.equal(closed.kind, "closed");
    assert.equal(closed.code, GesNetworkCodes.insecure);
    assert.equal(closed.byPeer, false);
});

test("an invalid retry stays malformed", () => {
    for (const packet of [retry([1, 2], 32), retry([1], 0), retry([], 0), retry([], 16), Uint8Array.from([2, 0, 32, 1])]) {
        const connection = helloSent();
        connection.receive(packet, 0);
        assert.equal(events(connection).at(-1)!.code, GesNetworkCodes.malformed);
    }
});

test("the layout reader reads party values and visibility rules, which the client does not apply", () => {
    const parsed = JSON.parse(layout) as { networks: { owners?: unknown[]; parties?: unknown[] }[] };
    assert.deepEqual(new GesSchemaLayout(parsed).network("Files").parties, []);
    parsed.networks[0]!.parties = [{ name: "viewer", type: "@Pack" }, { name: "admin", type: "Boolean" }];
    const rule = { op: "or", type: "Boolean", unit: "none", children: [{ op: "party", type: "Boolean", unit: "none", path: ["admin"] }, { op: "literal", type: "Boolean", unit: "none", value: "false" }] };
    parsed.networks[0]!.owners = [{ side: "server", handle: "Pack", visible: { canonical: "(or (party admin) false)", rule } }, { side: "client", handle: "Note" }];
    const read = new GesSchemaLayout(parsed).network("Files");
    assert.deepEqual(read.parties, [{ name: "viewer", type: "@Pack" }, { name: "admin", type: "Boolean" }]);
    assert.equal(read.owners[0]!.visible, "(or (party admin) false)");
    assert.equal(read.owners[1]!.visible, "");
});

test("a network that lists its stores by view is refused until the client reads views", () => {
    const parsed = JSON.parse(layout) as { networks: { stores?: unknown[] }[] };
    parsed.networks[0]!.stores = [{ handle: "Pack", side: "server", view: "Pack" }, { handle: "Pack", side: "server", view: "PackPublic", withoutVersion: true }];
    assert.throws(() => GesBoundNetwork.fromLayout(parsed, "Files"), (error) => error instanceof GesApiError && error.message.includes("'Files'"));
});

test("an owner of a handle type the layout lacks is rejected", () => {
    const parsed = JSON.parse(layout) as { networks: { owners?: unknown[] }[] };
    parsed.networks[0]!.owners = [{ side: "server", handle: "Pack" }];
    assert.throws(() => GesBoundNetwork.fromLayout(parsed, "Files"), (error) => error instanceof GesApiError);
});

// An end over one side of a memory pair whose other side a test plays as the server.
function end(): { end: GesNetworkClientEnd; server: GesNetworkMemoryTransport; clock: GesVirtualClock } {
    const [client, server] = GesNetworkMemoryTransport.pair();
    const clock = new GesVirtualClock();
    return { end: new GesNetworkClientEnd(network(), new GesNetworkMessageConnector(() => client), GesNetworkOptions.message(), new Uint8Array(0), clock), server, clock };
}

test("sends before the handshake wait in the end and pass on connect", () => {
    const { end: client, server } = end();
    assert.equal(client.send(0, Uint8Array.from([5])), "queued");
    assert.equal(client.send(9, Uint8Array.from([5])), "invalidRoute");
    const seen: GesNetworkEndEvent[] = [];
    client.poll((event) => seen.push(event));
    const hello = server.receive()!;
    assert.equal(hello[0], 1);
    assert.equal(server.receive(), undefined);
    server.send(welcome());
    client.poll((event) => seen.push(event));
    assert.deepEqual(seen.map((event) => event.kind), ["connected"]);
    assert.equal(seen[0]!.security, "none");
    // The queued message leaves in a data packet after the handshake.
    const data = server.receive()!;
    assert.equal(data[0], 5);
});

test("a welcome with a resume key connects, a resumed one without a resume hello is malformed", () => {
    for (const [field, kinds] of [[[1, ...new Array<number>(16).fill(9)], ["connected"]], [[2, ...new Array<number>(32).fill(0)], ["disconnected"]], [[1, 9], ["disconnected"]]] as const) {
        const { end: client, server } = end();
        client.poll(() => {});
        server.receive();
        server.send(Uint8Array.from([...welcome(), ...field]));
        const seen: GesNetworkEndEvent[] = [];
        client.poll((event) => seen.push(event));
        assert.deepEqual(seen.map((event) => event.kind), kinds);
        if (kinds[0] === "disconnected") assert.equal(seen[0]!.code, GesNetworkCodes.malformed);
    }
});

test("a poll from the handler and a poll after release fail", () => {
    const { end: client, server } = end();
    client.poll(() => {});
    server.receive();
    server.send(welcome());
    let inner: unknown;
    client.poll(() => {
        try {
            client.poll(() => {});
        } catch (error) {
            inner = error;
        }
    });
    assert.ok(inner instanceof GesApiError && inner.reason === "invalidOperation");
    client.release();
    client.release();
    assert.throws(() => client.poll(() => {}), (error) => error instanceof GesApiError && error.reason === "invalidOperation");
});

test("closing in the handler skips the events up to the disconnect", () => {
    const { end: client, server } = end();
    client.poll(() => {});
    server.receive();
    // The handler closes on connected; the poll still reports the local disconnect.
    server.send(welcome());
    const seen: string[] = [];
    client.poll((event) => {
        seen.push(event.kind + (event.kind === "disconnected" ? " " + event.code + " " + event.byPeer : ""));
        if (event.kind === "connected") client.close("bye");
    });
    assert.deepEqual(seen, ["connected", "disconnected network.closed false"]);
    assert.equal(client.connection.state, "closed");
    // The close packet leaves with that poll.
    let last: Uint8Array | undefined;
    for (let packet = server.receive(); packet !== undefined; packet = server.receive()) last = packet;
    assert.equal(last?.[0], 4);
});

test("an ended transport closes the session with network.transportClosed", () => {
    const { end: client, server } = end();
    client.poll(() => {});
    server.close();
    const seen: GesNetworkEndEvent[] = [];
    client.poll((event) => seen.push(event));
    assert.deepEqual(seen.map((event) => [event.kind, event.code]), [["disconnected", GesNetworkCodes.transportClosed]]);
});

// A fake WebSocket that records what the transport does with it.
class FakeSocket implements GesWebSocketLike {
    binaryType = "blob";
    readyState = 0;
    readonly sent: Uint8Array[] = [];
    closedWith: number | undefined;
    onopen: ((event: unknown) => void) | null = null;
    onmessage: ((event: { readonly data: unknown }) => void) | null = null;
    onclose: ((event: unknown) => void) | null = null;
    onerror: ((event: unknown) => void) | null = null;

    send(data: Uint8Array): void {
        this.sent.push(data.slice());
    }

    close(code?: number): void {
        this.closedWith = code;
        this.readyState = 2;
    }

    open(): void {
        this.readyState = 1;
        this.onopen?.({});
    }

    message(data: unknown): void {
        this.onmessage?.({ data });
    }

    end(): void {
        this.readyState = 3;
        this.onclose?.({});
    }
}

function webSocketEnd(): { end: GesNetworkClientEnd; socket: FakeSocket; urls: string[] } {
    const socket = new FakeSocket();
    const urls: string[] = [];
    const connector = new GesNetworkWebSocketConnector("wss://example.test/game", (url) => {
        urls.push(url);
        return socket;
    });
    return { end: new GesNetworkClientEnd(network(), connector, GesNetworkOptions.message(), new Uint8Array(0), new GesVirtualClock()), socket, urls };
}

test("the WebSocket connector sends one binary message per packet once open", () => {
    const { end: client, socket, urls } = webSocketEnd();
    client.poll(() => {});
    assert.deepEqual(urls, ["wss://example.test/game"]);
    assert.equal(socket.binaryType, "arraybuffer");
    // Nothing leaves while the socket connects; the hello waits in the connection.
    assert.equal(socket.sent.length, 0);
    socket.open();
    client.poll(() => {});
    assert.equal(socket.sent.length, 1);
    assert.equal(socket.sent[0]![0], 1);
    const packet = welcome();
    socket.message(packet.buffer.slice(packet.byteOffset, packet.byteOffset + packet.byteLength));
    const seen: string[] = [];
    client.poll((event) => seen.push(event.kind));
    assert.deepEqual(seen, ["connected"]);
    client.release();
    assert.equal(socket.closedWith, 1000);
});

test("a text message closes the session with network.malformed", () => {
    const { end: client, socket } = webSocketEnd();
    socket.open();
    client.poll(() => {});
    socket.message("hello");
    const seen: GesNetworkEndEvent[] = [];
    client.poll((event) => seen.push(event));
    assert.deepEqual(seen.map((event) => [event.kind, event.code]), [["disconnected", GesNetworkCodes.malformed]]);
});

test("a socket that closes ends the session with network.transportClosed", () => {
    const { end: client, socket } = webSocketEnd();
    socket.open();
    client.poll(() => {});
    socket.end();
    const seen: GesNetworkEndEvent[] = [];
    client.poll((event) => seen.push(event));
    assert.deepEqual(seen.map((event) => [event.kind, event.code]), [["disconnected", GesNetworkCodes.transportClosed]]);
});

test("the connector requires the message transport", () => {
    const [client] = GesNetworkMemoryTransport.pair();
    assert.throws(
        () => new GesNetworkClientEnd(network(), new GesNetworkMessageConnector(() => client), GesNetworkOptions.stream()),
        (error) => error instanceof GesApiError,
    );
});

// Fixed vectors shared with the C# and Swift ports: the delays grow by the factor, truncated per step, up to the largest
// delay, and a test seed draws the jitter from SHA-256("GESR", seed, draw).
// The internal delay members of a reconnect policy, which the declarations of the package omit.
type Delays = { baseDelay(attempt: number): number; delay(attempt: number, seed: bigint | undefined, draw: number): number };

test("reconnect delays grow and draw their jitter from a test seed", () => {
    const policy = new GesNetworkReconnect({ firstDelayMicroseconds: 333, factorPercent: 150, maxDelayMicroseconds: 2000, jitterPercent: 0 }) as unknown as Delays;
    assert.deepEqual([1, 2, 3, 4, 5, 6, 7].map((attempt) => policy.baseDelay(attempt)), [333, 499, 748, 1122, 1683, 2000, 2000]);
    const jittered = new GesNetworkReconnect({ firstDelayMicroseconds: 500_000, factorPercent: 200, maxDelayMicroseconds: 30_000_000, jitterPercent: 20 }) as unknown as Delays;
    assert.deepEqual([1, 2, 3, 4].map((attempt) => jittered.delay(attempt, 7n, attempt - 1)), [565681, 1070138, 2133463, 4030772]);
    for (let attempt = 1; attempt <= 4; attempt++) {
        const delay = jittered.delay(attempt, undefined, 0);
        const floor = jittered.baseDelay(attempt);
        assert.ok(delay >= floor && delay <= floor + Math.trunc(floor / 5), `${delay} within 20 % of ${floor}`);
    }
});

test("a reconnect policy checks its ranges", () => {
    const policy = new GesNetworkReconnect();
    assert.deepEqual(
        [policy.firstDelayMicroseconds, policy.factorPercent, policy.maxDelayMicroseconds, policy.maxAttempts, policy.jitterPercent, policy.resume],
        [500_000, 200, 30_000_000, 0, 20, true],
    );
    const invalid = (error: unknown) => error instanceof GesApiError && error.reason === "invalidArgument";
    assert.throws(() => new GesNetworkReconnect({ firstDelayMicroseconds: -1 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ factorPercent: 99 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ factorPercent: 1001 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ firstDelayMicroseconds: 10, maxDelayMicroseconds: 9 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ maxDelayMicroseconds: 3_600_000_001 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ maxAttempts: -1 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ jitterPercent: 21 }), invalid);
    assert.throws(() => new GesNetworkReconnect({ factorPercent: 1.5 }), invalid);
});

test("a dropped transport reconnects with a new session over a new transport", () => {
    const servers: GesNetworkMemoryTransport[] = [];
    const connector = new GesNetworkMessageConnector(() => {
        const [client, server] = GesNetworkMemoryTransport.pair();
        servers.push(server);
        return client;
    });
    const clock = new GesVirtualClock();
    const reconnect = new GesNetworkReconnect({ firstDelayMicroseconds: 1000, factorPercent: 200, maxDelayMicroseconds: 5000, jitterPercent: 0 });
    const client = new GesNetworkClientEnd(network(), connector, GesNetworkOptions.message(), new Uint8Array(0), clock, reconnect);
    const seen: string[] = [];
    const record = (event: GesNetworkEndEvent) => {
        seen.push(event.kind === "reconnecting" ? `reconnecting ${event.attempt} ${event.delayMicroseconds} ${event.code}` : event.kind === "reconnected" ? `reconnected ${event.resumed} ${event.security}` : event.kind);
        if (event.kind === "reconnecting") client.setToken(Uint8Array.from([0x75]));
    };
    client.poll(record);
    const firstHello = servers[0]!.receive()!;
    servers[0]!.send(welcome());
    client.poll(record);
    assert.deepEqual(seen.splice(0), ["connected"]);

    servers[0]!.close();
    client.poll(record);
    assert.deepEqual(seen.splice(0), [`reconnecting 1 1000 ${GesNetworkCodes.transportClosed}`]);
    assert.equal(client.connection.state, "suspended");
    assert.ok(client.isReconnecting);
    assert.equal(client.reconnectAttempt, 1);
    assert.equal(client.nextDeadline, clock.elapsedMicroseconds + 1000);
    // A send waits in the suspended connection; the new session drops it.
    assert.equal(client.send(0, Uint8Array.from([5])), "queued");
    assert.equal(client.connection.queuedSendBytes, 1);
    client.poll(record);
    assert.equal(servers.length, 1, "No attempt before its time.");

    clock.advance(1000);
    client.poll(record);
    assert.equal(servers.length, 2);
    const secondHello = servers[1]!.receive()!;
    assert.equal(secondHello[0], 1);
    assert.equal(secondHello.length, firstHello.length + 1, "The attempt carries the token set for it.");
    servers[1]!.send(welcome());
    client.poll(record);
    assert.deepEqual(seen.splice(0), ["reconnected false none"]);
    assert.ok(!client.isReconnecting);
    assert.equal(client.connection.queuedSendBytes, 0, "The new session dropped the waiting send.");
    assert.equal(client.send(0, Uint8Array.from([6])), "queued");
    client.poll(record);
    const data = servers[1]!.receive()!;
    assert.equal(data[0], 5);
});

test("a resumed session presents its key and counts and sends again what the server lacks", () => {
    const servers: GesNetworkMemoryTransport[] = [];
    const connector = new GesNetworkMessageConnector(() => {
        const [client, server] = GesNetworkMemoryTransport.pair();
        servers.push(server);
        return client;
    });
    const clock = new GesVirtualClock();
    const reconnect = new GesNetworkReconnect({ firstDelayMicroseconds: 1000, jitterPercent: 0 });
    const client = new GesNetworkClientEnd(network(), connector, GesNetworkOptions.message(), new Uint8Array(0), clock, reconnect);
    const seen: string[] = [];
    const record = (event: GesNetworkEndEvent) => seen.push(event.kind === "reconnected" ? `reconnected ${event.resumed}` : event.kind + (event.code === "" ? "" : " " + event.code));
    const key = new Array<number>(16).fill(9);
    client.poll(record);
    const firstHello = servers[0]!.receive()!;
    servers[0]!.send(Uint8Array.from([...welcome(), 1, ...key]));
    // A complete transfer of three bytes from the server: the client counts it.
    const data = Uint8Array.from([1, 2, 3]);
    const hash = new Uint8Array(32);
    Sha256.sha256(data, hash);
    const transfer = [0, 3, ...hash, ...data];
    servers[0]!.send(Uint8Array.from([5, 2, 0, 0, 2, 0, 0, 0, transfer.length, transfer.length, ...transfer]));
    client.poll(record);
    assert.deepEqual(seen.splice(0), ["connected", "transferProgress", "message", "received"]);
    assert.equal(client.send(0, Uint8Array.from([5])), "queued");
    client.poll(record);
    assert.ok(servers[0]!.receive() !== undefined, "The first send left, unacknowledged.");

    servers[0]!.close();
    client.poll(record);
    assert.equal(client.send(0, Uint8Array.from([6])), "queued");
    clock.advance(1000);
    client.poll(record);
    // The hello's security byte 3, then the empty token, the key and the received counts: no reliable message, one transfer.
    const hello = servers[1]!.receive()!;
    assert.equal(hello.length, firstHello.length + 32);
    assert.deepEqual(Array.from(hello.subarray(firstHello.length - 2, firstHello.length)), [3, 0]);
    assert.deepEqual(Array.from(hello.subarray(firstHello.length)), [...key, ...[0, 0, 0, 0, 0, 0, 0, 0], ...[1, 0, 0, 0, 0, 0, 0, 0]]);

    // The resuming welcome: a new key and the server's counts, which received nothing. The client keeps both sends and
    // writes them again with their first ids in its first data packet, which leaves at once and commits the resumption.
    servers[1]!.send(Uint8Array.from([...welcome(), 2, ...new Array<number>(16).fill(4), ...new Array<number>(16).fill(0)]));
    client.poll(record);
    assert.deepEqual(seen.splice(0), [`reconnecting ${GesNetworkCodes.transportClosed}`, "reconnected true"]);
    assert.equal(client.connection.queuedSendBytes, 2);
    assert.deepEqual(Array.from(servers[1]!.receive()!), [5, 2, 0, 0, 1, 0, 0, 0, 1, 1, 5, 1, 1, 0, 0, 1, 1, 6]);

    // Counts beyond what the client sent close the session as malformed.
    servers[1]!.close();
    client.poll(record);
    clock.advance(1000);
    client.poll(record);
    assert.equal(servers[2]!.receive()![firstHello.length - 2], 3);
    servers[2]!.send(Uint8Array.from([...welcome(), 2, ...new Array<number>(16).fill(4), 3, ...new Array<number>(15).fill(0)]));
    client.poll(record);
    assert.deepEqual(seen.splice(0), [`reconnecting ${GesNetworkCodes.transportClosed}`, `disconnected ${GesNetworkCodes.malformed}`]);
});

test("a session that never connected does not reconnect", () => {
    const [transport, server] = GesNetworkMemoryTransport.pair();
    const reconnect = new GesNetworkReconnect({ firstDelayMicroseconds: 1000, jitterPercent: 0 });
    const client = new GesNetworkClientEnd(network(), new GesNetworkMessageConnector(() => transport), GesNetworkOptions.message(), new Uint8Array(0), new GesVirtualClock(), reconnect);
    client.poll(() => {});
    server.close();
    const seen: string[] = [];
    client.poll((event) => seen.push(event.kind + " " + event.code));
    assert.deepEqual(seen, [`disconnected ${GesNetworkCodes.transportClosed}`]);
});
