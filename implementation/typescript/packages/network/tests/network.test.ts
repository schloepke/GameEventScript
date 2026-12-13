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
