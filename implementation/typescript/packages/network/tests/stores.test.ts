// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesHandle, GesSchemaLayout, GesValue } from "../../runtime/src/index.js";
import { GesLeaseView } from "../src/lease.js";
import * as Sha256Module from "../src/sha256.js";
import {
    GesBoundNetwork,
    GesNetworkCodes,
    GesNetworkConnection,
    GesNetworkOptions,
    GesSubscriptionTarget,
    type GesNetworkEvent,
    type GesStoreEvent,
} from "../src/index.js";

const Sha256 = Sha256Module as unknown as { sha256(data: Uint8Array, target: Uint8Array): void };

// `ges schema layout fleet.gess --root Game --root Unit` of:
//   schema :Unit as { hp: :Number integer between 0 and 255 }
//   handle @Unit of :Unit with id :Text max 16 versioned by hash(#ges)
//   wire messages Commands as (Move)
//   message Move(x: :Number integer between 0 and 255)
//   network :Game as { client sends Commands reliable; server owns @Unit accepting changes from client }
const layout = JSON.stringify({
    layout: 1,
    roots: ["Game", "Commands", "Unit"],
    parameters: [],
    types: [
        { name: "Commands", kind: "messages", hash: "d320284a9207f6e3", bindingHash: "b7234dd39d87a6a1", bindingHashDepends: [], maxByteCount: 1, maxByteCountDepends: [], members: ["Move"], memberWidth: 0 },
        {
            name: "Move", kind: "message", hash: "e15a10c23551870e", bindingHash: "8d071bcf6a14ac55", bindingHashDepends: [], maxByteCount: 1, maxByteCountDepends: [],
            fields: [{ name: "x", path: "x", optional: false, key: false, unlabeled: false, encoding: { kind: "integer", type: "Number", unit: "none", range: true, wrapping: false, lower: 0, maxIndex: 255, width: 8, deltaRange: 0, deltaWidth: 0, depends: [] } }],
            tags: [],
        },
        {
            name: "Unit", kind: "schema", hash: "1ec38e8a31cd0c54", bindingHash: "16e21b56040703f0", bindingHashDepends: [], maxByteCount: 2, maxByteCountDepends: [],
            fields: [{ name: "hp", path: "hp", optional: false, key: false, unlabeled: false, encoding: { kind: "integer", type: "Number", unit: "none", range: true, wrapping: false, lower: 0, maxIndex: 255, width: 8, deltaRange: 0, deltaWidth: 0, depends: [] } }],
        },
    ],
    handles: [{ name: "Unit", hash: "de6df136c72a40e0", state: "Unit", id: { kind: "text", tagName: false, maxCount: 16, width: 5 }, version: { kind: "ges" } }],
    networks: [{
        name: "Game", hash: "f7343fd430da5612",
        routes: [{ index: 0, side: "client", verb: "sends", root: "Commands", class: "reliable", rateMicroseconds: 0 }],
        owners: [{ side: "server", handle: "Unit", acceptingChanges: true }],
    }],
});

const network = (text = layout): GesBoundNetwork => GesBoundNetwork.fromLayoutText(text, "Game");
// The store channel: after the control channel and the one route.
const channel = 2;

function welcome(): Uint8Array {
    return Uint8Array.from([3, 1, 0x80, 0x80, 0x01, 0x80, 0x80, 0x04, 0x80, 0x80, 0x40, 1]);
}

function varint(value: number): number[] {
    const bytes: number[] = [];
    for (; value >= 0x80; value = Math.floor(value / 128)) bytes.push((value & 0x7f) | 0x80);
    bytes.push(value);
    return bytes;
}

function text(value: string): number[] {
    // ASCII only.
    const bytes = Array.from(value, (character) => character.charCodeAt(0));
    return [...varint(bytes.length), ...bytes];
}

// The identity of a plain Text id: tag 0, the text, and tag 2 for no part.
function identity(id: string): number[] {
    return [0, ...text(id), 2];
}

// The entry hash of a Unit: SHA-256 over its full record, the one byte of hp (specs/Schemas.md#entry-deltas).
function entryHash(hp: number): number[] {
    const target = new Uint8Array(32);
    Sha256.sha256(Uint8Array.of(hp), target);
    return Array.from(target);
}

// A stand-in for the content hash the owner carries as the native version of a type versioned by hash(#ges), which the
// client trusts as it trusts revisions: tag 2, 32 bytes.
function contentVersion(hp: number): number[] {
    return Array.from({ length: 32 }, (_, index) => (hp * 31 + index) & 0xff);
}

function native(hp: number): number[] {
    return [2, 32, ...contentVersion(hp)];
}

/** A server that numbers its data packets and reliable messages as the client expects them. */
class Server {
    private sequence = 0;
    private reliable = 0;

    constructor(readonly client: GesNetworkConnection) {}

    // Sends one store frame on the store channel in its own data packet that asks for acknowledgement.
    store(frame: number[]): void {
        const id = this.reliable++;
        const packet = [5, 2, this.sequence & 0xff, this.sequence >> 8, ...varint(channel), id & 0xff, id >> 8, 0, ...varint(frame.length), ...varint(frame.length), ...frame];
        this.sequence++;
        this.client.receive(Uint8Array.from(packet), this.client.now);
    }

    // Acknowledges the client's packets up to the one with the sequence in a data packet without frames.
    acknowledge(sequence: number): void {
        const packet = [5, 1, this.sequence & 0xff, this.sequence >> 8, sequence & 0xff, sequence >> 8, 0, 0, 0, 0];
        this.sequence++;
        this.client.receive(Uint8Array.from(packet), this.client.now);
    }

    // The store frames of the client's next packets: channel, then the frame (single-frame messages only).
    frames(): number[][] {
        const result: number[][] = [];
        const buffer = new Uint8Array(this.client.maxPacketBytes);
        for (let length = this.client.transmit(buffer); length > 0; length = this.client.transmit(buffer)) {
            const packet = Array.from(buffer.subarray(0, length));
            if (packet[0] !== 5) continue;
            let position = 4 + ((packet[1]! & 1) !== 0 ? 6 : 0);
            while (position < packet.length) {
                const frameChannel = packet[position++]!;
                position += 2;
                position++; // offset 0
                const total = packet[position++]!;
                const size = packet[position++]!;
                assert.equal(size, total);
                if (frameChannel === channel) result.push(packet.slice(position, position + size));
                position += size;
            }
        }
        return result;
    }
}

function connected(options = GesNetworkOptions.message(), text = layout): Server {
    const client = GesNetworkConnection.createClient(network(text), new Uint8Array(0), 0, options);
    assert.ok(client.transmit(new Uint8Array(16384)) > 0);
    client.receive(welcome(), 0);
    assert.equal(client.state, "connected");
    assert.equal(client.nextEvent().kind, "connected");
    return new Server(client);
}

function storeEvents(connection: GesNetworkConnection): GesStoreEvent[] {
    const result: GesStoreEvent[] = [];
    for (let next: GesNetworkEvent = connection.nextEvent(); next.kind !== "none"; next = connection.nextEvent()) if (next.store !== undefined) result.push(next.store);
    return result;
}

test("a network binds the stores the client receives", () => {
    const bound = network();
    assert.equal(bound.stores.length, 1);
    const store = bound.stores[0]!;
    assert.equal(store.index, 0);
    assert.equal(store.channel, channel);
    assert.equal(store.side, "server");
    assert.equal(store.type.name, "Unit");
    assert.equal(store.view.name, "Unit");
    assert.ok(store.acceptsChanges);
    assert.ok(!store.sendsState);
    assert.equal(bound.findStore("Unit"), store);
    assert.equal(bound.findStore("Move"), undefined);
    // A store whose view the layout lacks cannot bind.
    const parsed = JSON.parse(layout) as { types: { name: string }[] };
    parsed.types = parsed.types.filter((type) => type.name !== "Unit");
    assert.throws(() => GesBoundNetwork.fromLayout(GesSchemaLayout.parse(JSON.stringify(parsed)), "Game"), (error) => error instanceof GesApiError);
});

test("a cache before the handshake asks nothing", () => {
    const client = GesNetworkConnection.createClient(network(), new Uint8Array(0), 0, GesNetworkOptions.message());
    const cache = client.store("Unit");
    assert.equal(client.store("Unit"), cache);
    assert.equal(cache.typeName, "Unit");
    assert.equal(cache.entries.length, 0);
    assert.equal(cache.fetch(""), "notConnected");
    assert.equal(cache.subscribe(GesSubscriptionTarget.store("Unit")), false);
    assert.throws(() => client.store("Move"), (error) => error instanceof GesApiError);
    assert.throws(() => cache.requestChange(1, []), (error) => error instanceof GesApiError && error.reason === "invalidArgument");
    const unit = GesHandle.create("Unit", GesValue.text("a"));
    assert.throws(
        () => cache.requestChange(1, [{ verb: "set", typeName: "Unit", entry: unit, path: "hp", operand: GesValue.integer(1n) }]),
        (error) => error instanceof GesApiError && error.reason === "invalidOperation",
    );
    assert.throws(() => cache.resolve([GesHandle.create("Move", GesValue.text("a"))]), (error) => error instanceof GesApiError);
    assert.throws(() => GesSubscriptionTarget.root(GesHandle.createKeyed("Slot", GesHandle.create("Crew", GesValue.text("a")), GesValue.integer(1n))), (error) => error instanceof GesApiError);
});

test("a fetch lists the index, requests the entries and fills the cache", () => {
    const server = connected();
    const cache = server.client.store("Unit");
    const heard: GesStoreEvent[] = [];
    const stop = cache.listen((event) => heard.push(event));
    assert.equal(cache.fetch(""), "queued");
    // Index request: kind 0 and the empty module name.
    assert.deepEqual(server.frames(), [[0, 0]]);
    // The index answer lists one entry; the client then requests it.
    server.store([1, 0, 1, 1, ...identity("a.b"), ...entryHash(7)]);
    assert.deepEqual(server.frames(), [[2, 1, ...identity("a.b")]]);
    server.store([3, 1, ...identity("a.b"), 0, ...entryHash(7), ...native(7), 1, 7]);
    const events = storeEvents(server.client);
    assert.equal(events.length, 1);
    const updated = events[0]!;
    assert.equal(updated.kind, "updated");
    if (updated.kind !== "updated") return;
    assert.deepEqual(updated.added.map((handle) => handle.toString()), ["@Unit:a.b"]);
    // A fill tells the cache what it holds, but no watcher hears a change.
    assert.equal(updated.changes.length, 0);
    assert.equal(heard.length, 1);
    stop();
    const entry = cache.entry("a.b")!;
    assert.equal(entry.id, "a.b");
    assert.equal(entry.value.toJson(), GesValue.record("Unit", new Map([["hp", GesValue.integer(7n)]])).toJson());
    assert.deepEqual(Array.from(entry.encoded), [7]);
    assert.deepEqual(Array.from(entry.entryHash), entryHash(7));
    // A type versioned by hash(#ges) answers the carried content hash as the handle's version.
    assert.deepEqual(Array.from(entry.handle.version.bytesValue!), contentVersion(7));
    assert.equal(cache.module("a").length, 1);
    assert.equal(cache.module("b").length, 0);
    assert.deepEqual(cache.handles().map((handle) => handle.toString()), ["@Unit:a.b"]);
    assert.equal(cache.entry(GesHandle.create("Unit", GesValue.text("a.b"))), entry);
});

test("sent frames stay queued until acknowledged and received frames are counted", () => {
    const server = connected();
    const client = server.client as unknown as GesNetworkConnection & { receivedReliableCount: number };
    const cache = client.store("Unit");
    assert.equal(cache.fetch(""), "queued");
    assert.equal(client.queuedSendBytes, 2);
    // Written in the client's first data packet, the request stays queued until the server acknowledges that packet.
    assert.deepEqual(server.frames(), [[0, 0]]);
    assert.equal(client.queuedSendBytes, 2);
    assert.equal(client.receivedReliableCount, 0);
    server.store([1, 0, 1, 0]);
    assert.equal(client.receivedReliableCount, 1);
    assert.equal(client.queuedSendBytes, 2);
    server.acknowledge(0);
    assert.equal(client.state, "connected");
    assert.equal(client.queuedSendBytes, 0);
});

test("cached entries hold the computed fields of their state, which the encoding leaves out", () => {
    // The layout above with `hurt: :Boolean computed by hp < 50` in :Unit; the full record and its entry hash cover only hp.
    const parsed = JSON.parse(layout) as { types: { name: string; computed?: unknown }[] };
    parsed.types.find((type) => type.name === "Unit")!.computed = [{
        name: "hurt", type: "Boolean", unit: "none", optional: false, canonical: "(less (field hp) (number 5e1))",
        expression: { op: "less", type: "Boolean", unit: "none", children: [{ op: "field", type: "Number", unit: "none", path: ["hp"] }, { op: "literal", type: "Number", unit: "none", value: "5e1", integer: true }] },
    }];
    const server = connected(GesNetworkOptions.message(), JSON.stringify(parsed));
    const cache = server.client.store("Unit");
    assert.equal(cache.fetch(""), "queued");
    server.frames();
    server.store([1, 0, 1, 1, ...identity("a"), ...entryHash(7)]);
    server.frames();
    server.store([3, 1, ...identity("a"), 0, ...entryHash(7), ...native(7), 1, 7]);
    storeEvents(server.client);
    const entry = cache.entry("a")!;
    assert.equal(entry.value.get("hurt").asBoolean, true);
    assert.equal(entry.value.get("hp").integerValue, 7n);
    assert.deepEqual(Array.from(entry.entryHash), entryHash(7));
});

test("an entry whose entry hash differs from its rebuilt bytes closes the connection", () => {
    const server = connected();
    assert.equal(server.client.resolve([GesHandle.create("Unit", GesValue.text("x"))]), "queued");
    assert.deepEqual(server.frames(), [[2, 1, ...identity("x")]]);
    server.store([3, 1, ...identity("x"), 0, ...entryHash(8), ...native(7), 1, 7]);
    assert.notEqual(server.client.state, "connected");
    const closed = server.client.nextEvent();
    assert.equal(closed.kind, "closed");
    assert.equal(closed.code, GesNetworkCodes.malformed);
    assert.equal(closed.detail, "An entry's hash differs.");
});

test("an entry of a type versioned by hash(#ges) without its content hash closes the connection", () => {
    const server = connected();
    assert.equal(server.client.resolve([GesHandle.create("Unit", GesValue.text("x"))]), "queued");
    server.frames();
    // Native version tag 0: none, which such a type no longer leaves out.
    server.store([3, 1, ...identity("x"), 0, ...entryHash(7), 0, 1, 7]);
    assert.notEqual(server.client.state, "connected");
    const closed = server.client.nextEvent();
    assert.equal(closed.kind, "closed");
    assert.equal(closed.code, GesNetworkCodes.malformed);
});

test("subscriptions are numbered, answered and pushed", () => {
    const server = connected();
    const cache = server.client.store("Unit");
    const target = GesSubscriptionTarget.store("Unit");
    assert.equal(cache.subscribe(target), true);
    assert.equal(cache.subscription(target), "waiting");
    // Subscribe: kind 9, number 1, target kind 0 (the store).
    assert.deepEqual(server.frames(), [[9, 1, 0]]);
    // The answer accepts it (refusal 0) and the owner pushes the initial state as created entries.
    server.store([11, 1, 0]);
    assert.equal(cache.subscription(target), "accepted");
    // Pushed: kind 12, final page, one entry.
    server.store([12, 1, 1, ...identity("u"), 0, ...entryHash(3), ...native(3), 1, 3]);
    const events = storeEvents(server.client);
    const updated = events.at(-1)!;
    assert.equal(updated.kind, "updated");
    if (updated.kind === "updated") assert.deepEqual(updated.changes.map((change) => change.kind + " " + change.handle.toString()), ["created @Unit:u"]);
    cache.unsubscribe(target);
    assert.equal(cache.subscription(target), "none");
    assert.deepEqual(server.frames(), [[10, 1]]);
});

test("a change request reaches the owner and its answer arrives as an event", () => {
    const server = connected();
    const cache = server.client.store("Unit");
    const unit = GesHandle.create("Unit", GesValue.text("a"));
    cache.requestChange(4, [{ verb: "set", typeName: "Unit", entry: unit, path: "hp", operand: GesValue.integer(9n) }]);
    const frames = server.frames();
    assert.equal(frames.length, 1);
    assert.equal(frames[0]![0], 5);
    assert.equal(frames[0]![1], 4);
    // Change answer: kind 6, transaction 4, reason `refused` with a detail, no conflicts, two issues: operation 0 with the
    // detail `hpLow` and operation 2 without one.
    server.store([6, 4, ...text("refused"), ...text("busy"), 0, 2, 0, ...text("hpLow"), 2, 0]);
    const answered = storeEvents(server.client);
    assert.deepEqual(answered, [
        {
            kind: "changeAnswered",
            typeName: "Unit",
            transaction: 4n,
            reason: "refused",
            detail: "busy",
            conflicts: 0,
            issues: [
                { operation: 0, detail: "hpLow" },
                { operation: 2, detail: "" },
            ],
        },
    ]);
    cache.compensate(4);
    assert.equal(server.frames()[0]![0], 7);
    server.store([8, 4, 0]);
    assert.deepEqual(storeEvents(server.client), [{ kind: "compensationAnswered", typeName: "Unit", transaction: 4n, reason: "none" }]);
});

test("every reason of a rejected change request arrives, and an unknown one closes the session", () => {
    const received = (reason: string) => {
        const server = connected();
        server.store([6, 4, ...text(reason), 0, 0, 0]);
        return { events: storeEvents(server.client), state: server.client.state };
    };
    for (const reason of ["storageLimit", "sourceFailed", "missingRoot", "leased", "documentLimit", "failedValue"]) {
        assert.deepEqual(received(reason).events, [{ kind: "changeAnswered", typeName: "Unit", transaction: 4n, reason, detail: "", conflicts: 0, issues: [] }]);
    }
    for (const reason of ["diskFull", "notCompensable"]) {
        const { events, state } = received(reason);
        assert.deepEqual(events, []);
        assert.equal(state, "closed");
    }
});

test("a cache over its limit evicts the least recently used entry and forgets it towards the owner", () => {
    const options = GesNetworkOptions.message();
    options.maxStoreBytes = 1;
    const server = connected(options);
    const cache = server.client.store("Unit");
    assert.equal(server.client.resolve([GesHandle.create("Unit", GesValue.text("a"))]), "queued");
    server.frames();
    server.store([3, 1, ...identity("a"), 0, ...entryHash(1), ...native(1), 1, 1]);
    storeEvents(server.client);
    assert.equal(server.client.resolve([GesHandle.create("Unit", GesValue.text("b"))]), "queued");
    server.frames();
    server.store([3, 1, ...identity("b"), 0, ...entryHash(2), ...native(2), 1, 2]);
    const updated = storeEvents(server.client).at(-1)!;
    assert.equal(updated.kind, "updated");
    if (updated.kind === "updated") {
        assert.deepEqual(updated.added.map(String), ["@Unit:b"]);
        assert.deepEqual(
            updated.evicted.map((removal) => String(removal.handle) + " " + removal.reason),
            ["@Unit:a evicted"],
        );
    }
    assert.deepEqual(cache.entries.map((entry) => entry.id), ["b"]);
    // Forget: kind 4 with the evicted identity.
    assert.deepEqual(server.frames(), [[4, 1, ...identity("a")]]);
});

test("a store event taken without notifying reaches no listener", () => {
    const server = connected();
    const cache = server.client.store("Unit");
    const heard: string[] = [];
    const stop = cache.listen((event) => heard.push(event.kind));
    cache.requestChange(4, [{ verb: "set", typeName: "Unit", entry: GesHandle.create("Unit", GesValue.text("a")), path: "hp", operand: GesValue.integer(9n) }]);
    server.frames();
    server.store([6, 4, ...text("refused"), ...text("busy"), 0, 0]);
    // A client end that skips the events after its handler closed the session takes them like this.
    const skipped = (server.client as unknown as { takeEvent(notify: boolean): GesNetworkEvent }).takeEvent(false);
    assert.equal(skipped.store?.kind, "changeAnswered");
    assert.deepEqual(heard, []);
    cache.compensate(4);
    server.frames();
    server.store([8, 4, 0]);
    assert.equal(server.client.nextEvent().store?.kind, "compensationAnswered");
    assert.deepEqual(heard, ["compensationAnswered"]);
    stop();
});

test("lease views share the session's lease, report once events are taken and keep their change from a failing handler", () => {
    // The layout's store as a type keyed by @Unit without a part and a version, as a lease type is.
    const leases = JSON.parse(layout) as { handles: object[]; networks: { owners: object[] }[] };
    leases.handles = [...leases.handles, { name: "UnitLease", hash: "de6df136c72a40e0", state: "Unit", form: "keyed", root: "Unit", id: { kind: "text", tagName: false, maxCount: 16, width: 5 }, version: { kind: "none" } }];
    leases.networks[0]!.owners = [{ side: "server", handle: "UnitLease", acceptingChanges: true }];
    const server = connected(GesNetworkOptions.message(), JSON.stringify(leases));
    const unit = GesHandle.create("Unit", GesValue.text("a"));
    const first = new GesLeaseView(server.client, "UnitLease", unit);
    const second = new GesLeaseView(server.client, "UnitLease", first.lease);
    const heard: string[] = [];
    second.onChange = () => heard.push(second.state);
    assert.throws(() => new GesLeaseView(server.client, "UnitLease", GesHandle.create("Other", GesValue.text("a"))), GesApiError);
    assert.throws(() => first.acquire(0), GesApiError);
    assert.equal(first.acquire(), false);

    server.client.store("UnitLease").subscribe(GesSubscriptionTarget.entry(first.lease));
    assert.equal(first.acquire(), true);
    assert.deepEqual(server.frames().map((frame) => frame[0]), [9, 5]);
    server.store([11, 1, 0]);
    // The answer to the request: the transaction 2^62 as a varint, an empty reason for none, no detail, conflicts and issues.
    server.store([6, ...Array.from({ length: 8 }, () => 0x80), 0x40, ...text(""), ...text(""), 0, 0]);
    assert.equal(first.state, "unknown");
    first.onChange = () => {
        throw new RangeError("view");
    };
    assert.throws(() => storeEvents(server.client), RangeError);
    assert.deepEqual(heard, []);
    storeEvents(server.client);
    assert.deepEqual(heard, ["mine"]);
    assert.equal(first.state, "mine");
    assert.equal(first.acted(), false);

    second.detach();
    first.onChange = undefined;
    server.client.close("bye");
    storeEvents(server.client);
    assert.deepEqual(heard, ["mine"]);
    assert.equal(first.state, "unknown");
    assert.equal(first.lostReason, "session");
    assert.equal(first.release(), false);
});
