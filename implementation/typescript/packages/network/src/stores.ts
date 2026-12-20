// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The stores of a client connection (specs/Network.md#stores), a port of the receiver side of C# GesNetworkConnectionStore,
// GesNetworkConnectionSubscriptions and GesNetworkConnectionChanges: the cache of each store the server owns, filled by
// index and resolve requests, pushed subscriptions and sent state, and change requests with their answers. A store the
// client owns has no source in this port: the client answers its requests as an owner without objects.

import {
    GesApiError,
    GesBytecodeTypeKind,
    GesError,
    GesHandle,
    GesSchemaDelta,
    GesSchemaValues,
    GesValue,
    GesWireError,
    GesWireRules,
    type GesLayoutHandleKey,
    type GesLayoutHandleType,
} from "@gameeventscript/runtime";
import type { GesBoundNetwork, GesNetworkStore } from "./bound-network.js";
import { maximumReliable } from "./buffers.js";
import { sha256 } from "./sha256.js";
import {
    GesStoreEntry,
    GesSubscriptionTarget,
    changeVerbs,
    entryId,
    sameKey,
    transactionReasons,
    type GesChangeIssue,
    type GesChangeOperation,
    type GesStoreChange,
    type GesStoreEvent,
    type GesStoreRemoval,
    type GesStoreListener,
    type GesStoreSource,
    type GesSubscriptionRefusal,
    type GesTransactionReason,
} from "./store-types.js";
import { GesNetworkCodes, type GesNetworkSendStatus } from "./types.js";
import * as Wire from "./wire.js";

// The frame kinds of a store channel.
const indexRequest = 0;
const indexAnswer = 1;
const resolveRequest = 2;
const entriesFrame = 3;
const forgetFrame = 4;
const changeRequestFrame = 5;
const changeAnswerFrame = 6;
const compensateFrame = 7;
const compensationAnswerFrame = 8;
const subscribeFrame = 9;
const unsubscribeFrame = 10;
const subscriptionAnswerFrame = 11;
const pushedFrame = 12;

const headerBytes = 12;
const maxModuleBytes = 256;
const maxKeyBytes = 128;
const hashBytes = 32;
const int64Max = (1n << 63n) - 1n;

// The entry forms.
const fullForm = 0;
const deltaForm = 1;
const unchangedForm = 2;
const missingForm = 4;

const subscriptionAccepted = 0;
const subscriptionLimit = 1;
const refusals: readonly GesSubscriptionRefusal[] = ["limit", "missing", "notEnumerable"];
const compensationReasons: readonly GesTransactionReason[] = ["none", "conflict", "expired", "notFound", "notCompensable", "ownerLimit", "unreachable"];

// A growable byte buffer of a store frame.
class Writer {
    bytes = new Uint8Array(256);
    length = 0;

    clear(): void {
        this.length = 0;
    }

    get span(): Uint8Array {
        return this.bytes.subarray(0, this.length);
    }

    private ensure(count: number): void {
        if (this.bytes.length - this.length >= count) return;
        const grown = new Uint8Array(Math.max(this.bytes.length * 2, this.length + count));
        grown.set(this.span);
        this.bytes = grown;
    }

    byte(value: number): void {
        this.ensure(1);
        this.bytes[this.length++] = value;
    }

    varint(value: bigint | number): void {
        let rest = BigInt(value);
        this.ensure(10);
        while (rest >= 0x80n) {
            this.bytes[this.length++] = Number(rest & 0x7fn) | 0x80;
            rest >>= 7n;
        }
        this.bytes[this.length++] = Number(rest);
    }

    zigzag(value: bigint): void {
        this.varint(BigInt.asUintN(64, (value << 1n) ^ (value >> 63n)));
    }

    write(bytes: Uint8Array): void {
        this.ensure(bytes.length);
        this.bytes.set(bytes, this.length);
        this.length += bytes.length;
    }

    text(text: string): void {
        const bytes = Wire.utf8(text);
        this.varint(bytes.length);
        this.write(bytes);
    }
}

// Reads a store frame; every error is a GesWireError at the empty path.
class Cursor {
    position = 0;

    constructor(private readonly data: Uint8Array) {}

    get atEnd(): boolean {
        return this.position === this.data.length;
    }

    byte(): number {
        if (this.position >= this.data.length) throw new GesWireError(GesWireError.truncated, "");
        return this.data[this.position++]!;
    }

    // The shortest form only, at most 64 bits.
    varint(): bigint {
        let value = 0n;
        for (let shift = 0n; shift < 64n; shift += 7n) {
            const next = this.byte();
            if (shift === 63n && next > 1) break;
            value |= BigInt(next & 0x7f) << shift;
            if (next < 0x80) {
                if (next === 0 && shift > 0n) throw new GesWireError(GesWireError.invalidNumber, "");
                return value;
            }
        }
        throw new GesWireError(GesWireError.invalidNumber, "");
    }

    zigzag(): bigint {
        const value = this.varint();
        return BigInt.asIntN(64, (value >> 1n) ^ -(value & 1n));
    }

    count(maximum: number): number {
        const value = this.varint();
        if (value > BigInt(Math.min(maximum, 0x7fffffff))) throw new GesWireError(GesWireError.invalidCount, "");
        return Number(value);
    }

    bytes(count: number): Uint8Array {
        if (count < 0 || this.data.length - this.position < count) throw new GesWireError(GesWireError.truncated, "");
        const bytes = this.data.subarray(this.position, this.position + count);
        this.position += count;
        return bytes;
    }

    text(maxBytes: number): string {
        const bytes = this.bytes(this.count(maxBytes));
        if (!Wire.isValidUtf8(bytes)) throw new GesWireError(GesWireError.invalidText, "");
        return Wire.fromUtf8(bytes);
    }

    // A transaction id: a varint that fits an Int64.
    transaction(): bigint {
        const value = this.varint();
        if (value > int64Max) throw new GesApiError("A transaction id exceeds Int64.");
        return value;
    }
}

// ---- Identities and entries (specs/Schemas.md#entry-deltas) ----

function writeKey(writer: Writer, key: GesValue): void {
    if (key.integerValue !== undefined) {
        writer.byte(1);
        writer.zigzag(key.integerValue);
    } else {
        writer.byte(0);
        writer.text(key.textValue ?? "");
    }
}

function writeIdentity(writer: Writer, handle: GesHandle): void {
    writeKey(writer, handle.id);
    if (handle.hasPart) writeKey(writer, handle.part);
    else writer.byte(2);
}

function readKey(cursor: Cursor, tag: number, form: GesLayoutHandleKey): GesValue {
    if (tag === 0 && form.isText) return GesValue.text(cursor.text(form.maxLength));
    if (tag === 1 && !form.isText) {
        const value = cursor.zigzag();
        if (value < form.minimum || value > form.maximum) throw new GesWireError(GesWireError.outOfRange, "");
        return GesValue.integer(value);
    }
    throw new GesWireError(tag <= 1 ? GesWireError.typeMismatch : GesWireError.invalidTag, "");
}

function readIdentity(cursor: Cursor, type: GesLayoutHandleType): GesHandle {
    const id = readKey(cursor, cursor.byte(), type.id);
    const tag = cursor.byte();
    let part = GesValue.nothing;
    if (tag !== 2) {
        if (type.part === undefined) throw new GesWireError(GesWireError.typeMismatch, "part");
        part = readKey(cursor, tag, type.part);
    } else if (type.part !== undefined) throw new GesWireError(GesWireError.typeMismatch, "part");
    return handleOf(type, id, part);
}

function handleOf(type: GesLayoutHandleType, id: GesValue, part: GesValue): GesHandle {
    if (type.form === "plain") return GesHandle.create(type.name, id);
    const root = GesHandle.create(type.root, id);
    return type.form === "keyed" ? GesHandle.createKeyed(type.name, root, part) : GesHandle.createAttached(type.name, root, part);
}

// The identity of a root of a type with a part: the root's id and no part.
function readRoot(cursor: Cursor, type: GesLayoutHandleType): GesHandle {
    if (type.part === undefined) throw new GesWireError(GesWireError.typeMismatch, "part");
    const id = readKey(cursor, cursor.byte(), type.id);
    if (cursor.byte() !== 2) throw new GesWireError(GesWireError.typeMismatch, "part");
    return handleOf(type, id, GesValue.nothing);
}

// A native version, which every versioned type requires and an unversioned one or a store that hides it leaves out: the
// content hash for a type versioned by hash(#ges).
function readNative(cursor: Cursor, store: GesNetworkStore): GesValue {
    const version = store.hidesVersion ? "none" : store.type.version;
    const tag = cursor.byte();
    const native = tag === 0 ? GesValue.nothing : tag === 1 ? GesValue.integer(cursor.zigzag()) : tag === 2 ? GesValue.bytes(cursor.bytes(cursor.count(hashBytes))) : undefined;
    if (native === undefined) throw new GesWireError(GesWireError.invalidTag, "");
    const valid =
        version === "revision"
            ? native.integerValue !== undefined
            : version === "sha1"
              ? native.bytesValue?.length === 20
              : version === "sha256" || version === "ges"
                ? native.bytesValue?.length === 32
                : native.isNothing;
    if (!valid) throw new GesWireError(GesWireError.missingVersion, "");
    return native;
}

function inModule(id: string, module: string): boolean {
    return module.length === 0 || (id.length > module.length && id[module.length] === "." && id.startsWith(module));
}

// Entry ids order by Unicode scalar value (specs/Semantics/Determinism.md#text-order), not by UTF-16 code units.
function compareIds(left: string, right: string): number {
    return GesWireRules.compareText(left, right);
}

function sortHandles(handles: GesHandle[]): GesHandle[] {
    return handles.sort(GesHandle.compare);
}

function sortRemovals(removals: GesStoreRemoval[]): GesStoreRemoval[] {
    return removals.sort((left, right) => GesHandle.compare(left.handle, right.handle));
}

function equalBytes(left: Uint8Array, right: Uint8Array): boolean {
    if (left.length !== right.length) return false;
    for (let index = 0; index < left.length; index++) if (left[index] !== right[index]) return false;
    return true;
}

interface Subscription {
    readonly target: GesSubscriptionTarget;
    accepted: boolean;
}

interface IndexItem {
    readonly identity: GesHandle;
    readonly id: string;
    readonly version: Uint8Array;
}

// The entries of one entries frame or of the pages of one pushed frame, applied to the cache at once.
interface Received {
    readonly puts: Map<string, GesStoreEntry>;
    readonly removes: Map<string, GesStoreRemoval>;
}

// One store of a connection.
class Link {
    readonly store: GesNetworkStore;
    readonly type: GesLayoutHandleType;
    readonly owner: boolean;
    readonly frameLimit: number;
    // Receiver: the cache sorted by id, the use stamp of each entry and the encoded bytes it holds.
    entries: GesStoreEntry[] = [];
    readonly byId = new Map<string, GesStoreEntry>();
    readonly uses = new Map<string, number>();
    bytes = 0;
    readonly fetches: string[] = [];
    indexItems: IndexItem[] = [];
    indexBytes = 0;
    readonly requested = new Set<string>();
    readonly forgotten = new Set<string>();
    misses: GesHandle[] = [];
    readonly missIds = new Set<string>();
    readonly subscriptions = new Map<bigint, Subscription>();
    pushedPages: Uint8Array[] = [];
    pushedBytes = 0;
    readonly listeners = new Set<GesStoreListener>();
    // Owner without objects: the last subscription number, the subscriptions that wait and the requests deferred while
    // the send queue is full.
    lastNumber = 0n;
    pending: bigint[] = [];
    deferred: Uint8Array[] = [];

    constructor(store: GesNetworkStore, owner: boolean, frameLimit: number) {
        this.store = store;
        this.type = store.type;
        this.owner = owner;
        this.frameLimit = frameLimit;
    }

    // Replaces entries by id and removes ids, keeping the id order.
    apply(puts: readonly GesStoreEntry[], removes: Iterable<string>): void {
        for (const id of removes) this.byId.delete(id);
        for (const put of puts) this.byId.set(put.id, put);
        this.entries = [...this.byId.values()].sort((left, right) => compareIds(left.id, right.id));
    }
}

/** @internal What the stores need of their connection. */
export interface StoreConnection {
    connected(): boolean;
    readonly maxSendQueue: number;
    readonly maxPending: number;
    sendQueueCount(): number;
    sendQueueBytes(): number;
    enqueue(index: number, frame: Uint8Array): void;
    fail(code: string, detail?: string): boolean;
    reserve(kind: "storeUpdated" | "changeAnswered" | "compensationAnswered" | "subscriptionRefused", index: number, event: GesStoreEvent): boolean;
}

/** @internal The stores of one client connection. */
export class StoreLinks {
    readonly links: Link[];
    readonly caches: GesNetworkCache[] = [];
    private readonly connection: StoreConnection;
    private readonly maxStoreBytes: number;
    private readonly maxSubscriptions: number;
    private storeBytes = 0;
    private storeIndexBytes = 0;
    private deferredBytes = 0;
    private clock = 0;
    private subscriptionNumber = 0n;
    private pendingSubscribers = 0;
    private evicted: GesStoreRemoval[] = [];
    private readonly frame = new Writer();
    private readonly body = new Writer();
    private readonly entry = new Writer();
    private count = 0;
    private scratch = new Uint8Array(0);
    private readonly hash = new Uint8Array(hashBytes);
    // The change requests sent and not yet answered, by the store index of their first operation, in send order. A new
    // session after a reconnect answers them #unreachable (specs/Network.md#reconnecting).
    private openChanges: { index: number; transaction: bigint }[] = [];

    constructor(private readonly network: GesBoundNetwork, frameLimit: number, connection: StoreConnection, maxStoreBytes: number, maxSubscriptions: number) {
        this.connection = connection;
        this.maxStoreBytes = maxStoreBytes;
        this.maxSubscriptions = maxSubscriptions;
        this.links = network.stores.map((store) => new Link(store, store.side === "client", frameLimit));
        for (const link of this.links) if (!link.owner) this.caches[link.store.index] = new GesNetworkCache(this, link.store.index);
    }

    /** @internal The link of the store of a type's view this side receives; a GesApiError otherwise. */
    receiver(typeName: string, projection = ""): Link {
        const store = this.network.findStore(typeName, projection);
        if (store?.side !== "server") throw new GesApiError("The network has no store of @" + typeName + (projection === "" ? "" : "(:" + projection + ")") + " that this side receives.");
        return this.links[store.index]!;
    }

    private get connected(): boolean {
        return this.connection.connected();
    }

    private room(length: number, strict: boolean): boolean {
        return this.connection.sendQueueCount() < maximumReliable && (!strict || this.connection.sendQueueBytes() + length <= this.connection.maxSendQueue);
    }

    private send(index: number, frame: Writer = this.frame): void {
        this.connection.enqueue(index, frame.span.slice());
    }

    private fail(code: string, detail = ""): boolean {
        return this.connection.fail(code, detail);
    }

    // ---- Lifecycle ----

    /** Once connected: every store of a `subscribes` route this side receives is subscribed under the number 0. */
    startStaticSubscriptions(): void {
        for (const link of this.links)
            if (link.store.subscribed && !link.owner) link.subscriptions.set(0n, { target: this.named(link, GesSubscriptionTarget.store(link.type.name)), accepted: false });
    }

    /** A closed connection ends every subscription and forgets what waits. */
    close(): void {
        for (const link of this.links) {
            link.subscriptions.clear();
            link.pushedPages = [];
            this.storeIndexBytes -= link.pushedBytes;
            link.pushedBytes = 0;
            link.pending = [];
            link.deferred = [];
        }
        this.pendingSubscribers = 0;
        this.deferredBytes = 0;
    }

    /**
     * A new session after a reconnect: what waited for the previous one is forgotten; subscriptions, caches and open change
     * requests stay for {@link reportReset} and {@link resubscribe}.
     */
    resetSession(): void {
        for (const link of this.links) {
            link.lastNumber = 0n;
            link.pending = [];
            link.deferred = [];
            link.fetches.length = 0;
            link.indexItems = [];
            link.requested.clear();
            link.misses = [];
            link.missIds.clear();
            link.forgotten.clear();
            link.pushedPages = [];
            this.storeIndexBytes -= link.indexBytes + link.pushedBytes;
            link.indexBytes = link.pushedBytes = 0;
        }
        this.pendingSubscribers = 0;
        this.deferredBytes = 0;
    }

    /**
     * After the connected event of a new session: every open change request is answered #unreachable, then every cache is
     * emptied with reason reset. False when the events exceed their limit.
     */
    reportReset(): boolean {
        for (const open of this.openChanges) {
            const event: GesStoreEvent = { kind: "changeAnswered", typeName: this.links[open.index]!.type.name, transaction: open.transaction, reason: "unreachable", detail: "", conflicts: 0, issues: [] };
            if (!this.connection.reserve("changeAnswered", open.index, event)) return false;
        }
        this.openChanges = [];
        for (let index = 0; index < this.links.length; index++) {
            const link = this.links[index]!;
            if (link.owner) continue;
            this.storeBytes -= link.bytes;
            link.bytes = 0;
            link.uses.clear();
            if (link.entries.length === 0) continue;
            const removed = sortRemovals(link.entries.map((entry): GesStoreRemoval => ({ handle: entry.handle.identity, reason: "reset" })));
            link.entries = [];
            link.byId.clear();
            this.evicted = [];
            if (!this.connection.reserve("storeUpdated", index, { kind: "updated", typeName: link.type.name, changes: [], added: [], changed: [], removed, evicted: [] })) return false;
        }
        return true;
    }

    /**
     * After the static subscriptions of a new session: the other subscriptions are sent again under their numbers, in
     * ascending order, each waiting for its answer. False when the send queue cannot take them.
     */
    resubscribe(): boolean {
        const live: { number: bigint; index: number; subscription: Subscription }[] = [];
        this.links.forEach((link, index) => {
            if (link.owner) return;
            for (const [number, subscription] of link.subscriptions) if (number > 0n) live.push({ number, index, subscription });
        });
        live.sort((left, right) => (left.number < right.number ? -1 : left.number > right.number ? 1 : 0));
        for (const { number, index, subscription } of live) {
            subscription.accepted = false;
            if (!this.writeSubscribe(index, number, subscription.target, false)) return false;
        }
        return true;
    }

    /** Calls the listeners of a store event the embedding takes; a refusal as notShared has no store. */
    notify(index: number, event: GesStoreEvent): void {
        for (const listener of [...(this.links[index]?.listeners ?? [])]) listener(event);
    }

    // ---- Receiving ----

    /** Handles a complete store frame. False when it closed the connection. */
    receive(index: number, message: Uint8Array): boolean {
        const link = this.links[index]!;
        if (message.length === 0) return this.fail(GesNetworkCodes.malformed);
        const kind = message[0]!;
        if (kind === forgetFrame) {
            if (!link.owner) return this.fail(GesNetworkCodes.malformed);
            return this.guard(() => this.receiveForget(link, message), false);
        }
        if (kind >= changeRequestFrame && kind <= compensationAnswerFrame) {
            if ((kind === changeRequestFrame || kind === compensateFrame) !== link.owner) return this.fail(GesNetworkCodes.malformed);
            return this.guard(() =>
                kind === changeRequestFrame
                    ? this.receiveChangeRequest(index, message)
                    : kind === changeAnswerFrame
                      ? this.receiveChangeAnswer(index, message)
                      : kind === compensateFrame
                        ? this.receiveCompensation(index, message)
                        : this.receiveCompensationAnswer(index, message),
            );
        }
        const request = kind === indexRequest || kind === resolveRequest || kind === subscribeFrame || kind === unsubscribeFrame;
        const answer = kind === indexAnswer || kind === entriesFrame || kind === subscriptionAnswerFrame || kind === pushedFrame;
        if (!(request && link.owner) && !(answer && !link.owner)) return this.fail(GesNetworkCodes.malformed);
        if (request && (link.deferred.length > 0 || this.connection.sendQueueBytes() >= this.connection.maxSendQueue)) {
            // The send queue is full: the request waits, counted against the pending receive bytes.
            this.deferredBytes += message.length;
            if (this.deferredBytes > this.connection.maxPending) return this.fail(GesNetworkCodes.queueFull);
            link.deferred.push(message.slice());
            return true;
        }
        return this.guard(() =>
            request
                ? this.serve(index, link, message)
                : kind === indexAnswer
                  ? this.receiveIndex(index, link, message)
                  : kind === subscriptionAnswerFrame
                    ? this.receiveSubscriptionAnswer(index, link, message)
                    : kind === pushedFrame
                      ? this.receivePushed(index, link, message)
                      : this.receiveEntries(index, link, message),
        );
    }

    // Runs a frame handler: a wire error closes the connection as malformed with its message, other content that names
    // no valid request without a detail.
    private guard(handle: () => boolean, detailed = true): boolean {
        try {
            return handle();
        } catch (error) {
            if (!(error instanceof GesError)) throw error;
            return this.fail(GesNetworkCodes.malformed, detailed && error instanceof GesWireError ? error.message : "");
        }
    }

    /** Serves deferred requests while the send queue has room; called before a connected packet is written. */
    serveDeferred(): void {
        for (let index = 0; index < this.links.length; index++) {
            const link = this.links[index]!;
            while (link.deferred.length > 0 && this.connection.sendQueueBytes() < this.connection.maxSendQueue && this.connected) {
                const message = link.deferred.shift()!;
                this.deferredBytes -= message.length;
                if (!this.guard(() => this.serve(index, link, message))) return;
            }
        }
    }

    // ---- The owner without objects ----

    // Answers a request as an owner that has no objects: an empty index, missing entries, waiting subscriptions.
    private serve(index: number, link: Link, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        switch (message[0]) {
            case subscribeFrame: {
                const number = cursor.varint();
                if (number <= link.lastNumber) return this.fail(GesNetworkCodes.malformed);
                link.lastNumber = number;
                const target = cursor.byte();
                if (target === 1) readRoot(cursor, link.type);
                else if (target === 2) readIdentity(cursor, link.type);
                if (target > 2 || !cursor.atEnd) return this.fail(GesNetworkCodes.malformed);
                // Without objects the subscription waits, as before Own; the waiting ones count against the limit.
                if (this.pendingSubscribers >= this.maxSubscriptions) {
                    this.frame.clear();
                    this.frame.byte(subscriptionAnswerFrame);
                    this.frame.varint(number);
                    this.frame.byte(subscriptionLimit);
                    return this.ownerFrame(index);
                }
                link.pending.push(number);
                this.pendingSubscribers++;
                return true;
            }
            case unsubscribeFrame: {
                const number = cursor.varint();
                if (!cursor.atEnd || number > link.lastNumber) return this.fail(GesNetworkCodes.malformed);
                const position = link.pending.indexOf(number);
                if (position >= 0) {
                    link.pending.splice(position, 1);
                    this.pendingSubscribers--;
                }
                return true;
            }
            case indexRequest: {
                const module = cursor.text(maxModuleBytes);
                if (!cursor.atEnd) return this.fail(GesNetworkCodes.malformed);
                this.frame.clear();
                this.frame.byte(indexAnswer);
                this.frame.text(module);
                this.frame.byte(1);
                this.frame.varint(0);
                return this.ownerFrame(index);
            }
            default: {
                const count = cursor.count(message.length);
                const identities: GesHandle[] = [];
                for (let position = 0; position < count; position++) identities.push(readIdentity(cursor, link.type));
                if (!cursor.atEnd) return this.fail(GesNetworkCodes.malformed);
                this.body.clear();
                this.count = 0;
                for (const identity of identities) {
                    this.entry.clear();
                    writeIdentity(this.entry, identity);
                    this.entry.byte(missingForm);
                    if (this.body.length + this.entry.length + headerBytes > link.frameLimit && !this.entriesPage(index)) return false;
                    this.body.write(this.entry.span);
                    this.count++;
                }
                return this.count === 0 || this.entriesPage(index);
            }
        }
    }

    private entriesPage(index: number): boolean {
        this.frame.clear();
        this.frame.byte(entriesFrame);
        this.frame.varint(this.count);
        this.frame.write(this.body.span);
        this.body.clear();
        this.count = 0;
        return this.ownerFrame(index);
    }

    // Queues an owner's answer; only the count of reliable messages limits it, since the request was let in.
    private ownerFrame(index: number): boolean {
        if (this.connection.sendQueueCount() >= maximumReliable) return this.fail(GesNetworkCodes.queueFull);
        this.send(index);
        return true;
    }

    private receiveForget(link: Link, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const count = cursor.count(message.length);
        if (count === 0) return this.fail(GesNetworkCodes.malformed);
        for (let position = 0; position < count; position++) readIdentity(cursor, link.type);
        return cursor.atEnd || this.fail(GesNetworkCodes.malformed);
    }

    // Reads a change request. Stores that do not accept changes answer noRight, and since this side owns no objects
    // every other request is answered notOwned.
    private receiveChangeRequest(index: number, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const transaction = cursor.transaction();
        const flags = cursor.byte();
        if ((flags & ~3) !== 0) return this.fail(GesNetworkCodes.malformed);
        if ((flags & 2) !== 0) {
            const kind = cursor.byte();
            if (kind === 0) {
                if (cursor.text(maxKeyBytes).length === 0) throw new GesWireError(GesWireError.typeMismatch, "key");
            } else if (kind === 1) {
                if (cursor.varint() !== 8n) throw new GesWireError(GesWireError.typeMismatch, "key");
                cursor.bytes(8);
            } else throw new GesWireError(GesWireError.typeMismatch, "key");
        }
        const count = cursor.count(message.length);
        if (count === 0) return this.fail(GesNetworkCodes.malformed);
        const refused: number[] = [];
        for (let position = 0; position < count; position++) {
            const store = cursor.varint();
            const link = store < BigInt(this.links.length) ? this.links[Number(store)]! : undefined;
            if (link === undefined || !link.owner || (position === 0 && Number(store) !== index)) return this.fail(GesNetworkCodes.malformed);
            if (!link.store.acceptsChanges) refused.push(position);
            const verb = cursor.byte();
            if (verb > 9) return this.fail(GesNetworkCodes.malformed);
            const entry = cursor.byte();
            if (entry === 1) readIdentity(cursor, link.type);
            else if (entry === 2 && verb === 9 && link.type.form !== "plain") {
                // A root of the type: the root's id, which is the type's id form, and no part.
                readKey(cursor, cursor.byte(), link.type.id);
                if (cursor.byte() !== 2) throw new GesWireError(GesWireError.typeMismatch, "part");
            } else if (entry !== 0) throw new GesWireError(GesWireError.typeMismatch, "entry");
            const path = cursor.text(link.frameLimit) || undefined;
            GesValue.fromJson(cursor.text(link.frameLimit));
            const base = cursor.byte();
            if (base === 2) cursor.bytes(cursor.count(8));
            else if (base === 3) cursor.bytes(8);
            else if (base > 3) throw new GesWireError(GesWireError.typeMismatch, "base");
            checkOperation(changeVerbs[verb]!, entry !== 0, path, base !== 0);
        }
        if (!cursor.atEnd || transaction < 1n) return this.fail(GesNetworkCodes.malformed);
        this.frame.clear();
        this.frame.byte(changeAnswerFrame);
        this.frame.varint(transaction);
        this.frame.text(refused.length > 0 ? "noRight" : "notOwned");
        this.frame.text("");
        this.frame.varint(0);
        this.frame.varint(refused.length);
        for (const position of refused) {
            this.frame.varint(position);
            this.frame.text("noRight");
        }
        if (!this.room(this.frame.length, false)) return this.fail(GesNetworkCodes.queueFull);
        this.send(index);
        return true;
    }

    // A compensation: this side never applied a request, so it answers notFound.
    private receiveCompensation(index: number, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const transaction = cursor.transaction();
        if (!cursor.atEnd || transaction < 1n) return this.fail(GesNetworkCodes.malformed);
        this.frame.clear();
        this.frame.byte(compensationAnswerFrame);
        this.frame.varint(transaction);
        this.frame.text("notFound");
        if (!this.room(this.frame.length, false)) return this.fail(GesNetworkCodes.queueFull);
        this.send(index);
        return true;
    }

    // ---- The receiver ----

    private event(kind: "storeUpdated" | "changeAnswered" | "compensationAnswered" | "subscriptionRefused", index: number, event: GesStoreEvent): boolean {
        return this.connection.reserve(kind, index, event) || this.fail(GesNetworkCodes.queueFull);
    }

    private receiveChangeAnswer(index: number, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const transaction = cursor.transaction();
        const tag = cursor.text(maxModuleBytes);
        const detail = cursor.text(maxModuleBytes);
        const conflicts = cursor.varint();
        const count = cursor.count(message.length);
        const reason = tag.length === 0 ? "none" : transactionReasons.find((candidate, position) => position > 0 && candidate === tag);
        if (reason === undefined || ["expired", "notFound", "notCompensable"].includes(reason)) return this.fail(GesNetworkCodes.malformed);
        // Issues name the operations of a rejection in strictly ascending order, each with a detail tag or none.
        if (count > 0 && reason === "none") return this.fail(GesNetworkCodes.malformed);
        const issues: GesChangeIssue[] = [];
        for (let item = 0; item < count; item++) {
            const operation = cursor.varint();
            const text = cursor.text(maxModuleBytes);
            if (operation > 0x7fffffffn || (item > 0 && Number(operation) <= issues[item - 1]!.operation) || (text.length > 0 && !isDetail(text))) {
                return this.fail(GesNetworkCodes.malformed);
            }
            issues.push({ operation: Number(operation), detail: text });
        }
        if (!cursor.atEnd || transaction < 1n || conflicts > 0x7fffffffn) return this.fail(GesNetworkCodes.malformed);
        if (detail.length > 0 && (reason === "none" || !isDetail(detail))) return this.fail(GesNetworkCodes.malformed);
        if (conflicts > 0n && reason !== "conflict") return this.fail(GesNetworkCodes.malformed);
        const open = this.openChanges.findIndex((candidate) => candidate.transaction === transaction);
        if (open >= 0) this.openChanges.splice(open, 1);
        return this.event("changeAnswered", index, {
            kind: "changeAnswered",
            typeName: this.links[index]!.type.name,
            transaction,
            reason,
            detail,
            conflicts: Number(conflicts),
            issues,
        });
    }

    private receiveCompensationAnswer(index: number, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const transaction = cursor.transaction();
        const tag = cursor.text(maxModuleBytes);
        if (!cursor.atEnd || transaction < 1n) return this.fail(GesNetworkCodes.malformed);
        const reason = tag.length === 0 ? "none" : compensationReasons.find((candidate, position) => position > 0 && candidate === tag);
        if (reason === undefined) return this.fail(GesNetworkCodes.malformed);
        return this.event("compensationAnswered", index, { kind: "compensationAnswered", typeName: this.links[index]!.type.name, transaction, reason });
    }

    // Collects a page of an index answer; the final page compares the index with the cache.
    private receiveIndex(index: number, link: Link, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const module = cursor.text(maxModuleBytes);
        const final = cursor.byte();
        if (final > 1 || link.fetches.length === 0 || link.fetches[0] !== module) return this.fail(GesNetworkCodes.malformed);
        const count = cursor.count(message.length);
        for (let position = 0; position < count; position++) {
            const identity = readIdentity(cursor, link.type);
            const version = cursor.bytes(hashBytes).slice();
            const id = entryId(identity);
            if (!inModule(id, module)) return this.fail(GesNetworkCodes.malformed);
            const last = link.indexItems[link.indexItems.length - 1];
            if (last !== undefined && GesHandle.compare(last.identity, identity) >= 0) return this.fail(GesNetworkCodes.malformed);
            link.indexItems.push({ identity, id, version });
        }
        if (!cursor.atEnd) return this.fail(GesNetworkCodes.malformed);
        // The items of an unfinished index count against the cache bytes.
        link.indexBytes += message.length;
        this.storeIndexBytes += message.length;
        if (this.storeBytes + this.storeIndexBytes > this.maxStoreBytes) return this.fail(GesNetworkCodes.queueFull);
        if (final === 0) return true;

        link.fetches.shift();
        this.storeIndexBytes -= link.indexBytes;
        link.indexBytes = 0;
        const cached = link.entries
            .filter((entry) => inModule(entry.id, module))
            .map((entry) => ({ identity: entry.handle.identity, id: entry.id, version: entry.entryHash }))
            .sort((left, right) => GesHandle.compare(left.identity, right.identity));
        const items = link.indexItems;
        link.indexItems = [];
        const removes = new Set<string>();
        const removed: GesStoreRemoval[] = [];
        link.misses = [];
        link.missIds.clear();
        let left = 0;
        let right = 0;
        while (left < cached.length || right < items.length) {
            const order = left === cached.length ? 1 : right === items.length ? -1 : GesHandle.compare(cached[left]!.identity, items[right]!.identity);
            if (order < 0) {
                const gone = cached[left++]!;
                if (!removes.has(gone.id)) {
                    removes.add(gone.id);
                    removed.push({ handle: gone.identity, reason: "unlisted" });
                }
            } else if (order > 0) this.addMiss(link, items[right++]!.identity);
            else {
                if (!equalBytes(cached[left]!.version, items[right]!.version)) this.addMiss(link, items[right]!.identity);
                left++;
                right++;
            }
        }
        const requested = link.misses.length;
        if (this.requestEntries(index, link, false) !== "queued") return this.fail(GesNetworkCodes.queueFull);
        if (removes.size > 0 && !this.applyCache(link, [], removes)) return false;
        if (removes.size === 0 && requested > 0) return true;
        return this.storeUpdated(index, [], [], [], sortRemovals(removed));
    }

    private receiveEntries(index: number, link: Link, message: Uint8Array): boolean {
        const received: Received = { puts: new Map(), removes: new Map() };
        link.misses = [];
        link.missIds.clear();
        return this.readEntries(link, message.subarray(1), received) && this.applyEntries(index, link, received, false);
    }

    // Reads the count and the entries of a page into the received entries. False when it closed the connection.
    private readEntries(link: Link, body: Uint8Array, received: Received): boolean {
        const cursor = new Cursor(body);
        const count = cursor.count(body.length);
        const view = link.store.view;
        const { puts, removes } = received;
        for (let position = 0; position < count; position++) {
            const identity = readIdentity(cursor, link.type);
            const form = cursor.byte();
            if (form > 5) throw new GesWireError(GesWireError.invalidTag, "");
            const id = entryId(identity);
            link.requested.delete(id);
            if (form === unchangedForm) {
                // The owner sent it before it read a forget frame: the receiver requests the entry again.
                if (!puts.has(id) && (removes.has(id) || !link.byId.has(id))) this.addMiss(link, identity);
                continue;
            }
            if (form > unchangedForm) {
                puts.delete(id);
                removes.set(id, { handle: identity, reason: form === missingForm ? "missing" : form > missingForm ? "notVisible" : "removed" });
                link.forgotten.delete(id);
                continue;
            }
            const version = cursor.bytes(hashBytes).slice();
            const native = readNative(cursor, link.store);
            const payload = cursor.bytes(cursor.count(link.frameLimit));
            const baseline = puts.get(id)?.encoded ?? (removes.has(id) ? undefined : link.byId.get(id)?.encoded);
            if (form === deltaForm && baseline === undefined && link.forgotten.has(id)) {
                // A delta against an evicted entry, sent before the owner read the forget frame: requested again.
                this.addMiss(link, identity);
                continue;
            }
            link.forgotten.delete(id);
            let encoded: Uint8Array;
            if (form === fullForm) encoded = payload.slice();
            else {
                if (baseline === undefined) throw new GesWireError(GesWireError.invalidDelta, "");
                if (this.scratch.length < view.maxByteCount) this.scratch = new Uint8Array(view.maxByteCount);
                const decoded = GesSchemaDelta.decode(view, payload, baseline, this.scratch, this.scratch.length);
                if (decoded.deltaByteCount !== payload.length) throw new GesWireError(GesWireError.invalidDelta, "");
                encoded = this.scratch.slice(0, decoded.byteCount);
            }
            // The entry hash covers the bytes the client rebuilt (specs/Schemas.md#entry-deltas), checked before they are decoded.
            sha256(encoded, this.hash);
            if (!equalBytes(this.hash, version)) return this.fail(GesNetworkCodes.malformed, "An entry's hash differs.");
            const value = GesSchemaValues.decodeState(view, encoded);
            // The state a view reads also holds the computed fields, which the encoding leaves out.
            puts.set(id, new GesStoreEntry(id, identity.withVersion(native), GesSchemaValues.withComputed(view, value), version, native, encoded));
            removes.delete(id);
        }
        return cursor.atEnd || this.fail(GesNetworkCodes.malformed);
    }

    // Requests what the entries left missing, applies them to the cache and reports the update with the changes the
    // watchers hear: a pushed frame creates, changes and removes entries, a fill only changes entries whose content hash
    // differs and that no unanswered subscription covers.
    private applyEntries(index: number, link: Link, received: Received, pushed: boolean): boolean {
        if (link.misses.length > 0 && this.requestEntries(index, link, false) !== "queued") return this.fail(GesNetworkCodes.queueFull);
        if (received.puts.size === 0 && received.removes.size === 0) return true;
        const changes: GesStoreChange[] = [];
        const added: GesHandle[] = [];
        const changed: GesHandle[] = [];
        const removed: GesStoreRemoval[] = [];
        for (const put of received.puts.values()) {
            const cached = link.byId.get(put.id);
            const identity = put.handle.identity;
            const differs = cached !== undefined && !equalBytes(cached.entryHash, put.entryHash);
            if (cached === undefined) added.push(identity);
            else if (differs) changed.push(identity);
            if (cached !== undefined ? differs && (pushed || !this.unanswered(link, identity)) : pushed)
                changes.push({ kind: cached === undefined ? "created" : "changed", handle: identity });
        }
        for (const [id, removal] of received.removes) {
            // An entry the cache lacks counts only when answered notVisible for an unanswered subscription (its initial state).
            if (!link.byId.has(id) && (pushed || removal.reason !== "notVisible" || !this.unanswered(link, removal.handle))) continue;
            removed.push(removal);
            if (pushed) changes.push({ kind: "removed", handle: removal.handle });
        }
        changes.sort((left, right) => GesHandle.compare(left.handle, right.handle));
        return (
            this.applyCache(link, [...received.puts.values()], new Set(received.removes.keys())) &&
            this.storeUpdated(index, changes, sortHandles(added), sortHandles(changed), sortRemovals(removed))
        );
    }

    private storeUpdated(index: number, changes: GesStoreChange[], added: GesHandle[], changed: GesHandle[], removed: GesStoreRemoval[]): boolean {
        const evicted = this.evicted;
        this.evicted = [];
        return this.event("storeUpdated", index, { kind: "updated", typeName: this.links[index]!.type.name, changes, added, changed, removed, evicted });
    }

    // Replaces the cache entries put and removed, within the limit of the cache bytes.
    private applyCache(link: Link, puts: readonly GesStoreEntry[], removes: Set<string>): boolean {
        let bytes = 0;
        for (const put of puts) bytes += put.encoded.length - (link.byId.get(put.id)?.encoded.length ?? 0);
        for (const id of removes) bytes -= link.byId.get(id)?.encoded.length ?? 0;
        this.evicted = [];
        // When only subscribed entries could free the bytes, the newest subscription is refused with limit and eviction
        // tried again.
        for (let excess = this.storeBytes + this.storeIndexBytes + bytes - this.maxStoreBytes; excess > 0 && !this.evict(link, puts, removes, excess); excess = this.storeBytes + this.storeIndexBytes + bytes - this.maxStoreBytes) {
            if (!this.connected) return false;
            if (!this.refuseNewestSubscription()) return this.connected && this.fail(GesNetworkCodes.queueFull, "The store caches exceed their limit.");
        }
        this.storeBytes += bytes;
        link.bytes += bytes;
        link.apply(puts, removes);
        for (const id of removes) link.uses.delete(id);
        for (const put of puts) link.uses.set(put.id, ++this.clock);
        return true;
    }

    // Makes room for the pending pages counted against the cache bytes, as an apply does.
    private fitPending(): boolean {
        for (let excess = this.storeBytes + this.storeIndexBytes - this.maxStoreBytes; excess > 0 && !this.evict(undefined, [], new Set(), excess); excess = this.storeBytes + this.storeIndexBytes - this.maxStoreBytes) {
            if (!this.connected) return false;
            if (!this.refuseNewestSubscription()) return this.connected && this.fail(GesNetworkCodes.queueFull, "The store caches exceed their limit.");
        }
        return true;
    }

    // Evicts the least recently read or received cache entries until the bytes fit the limit again
    // (specs/Network.md#cache-eviction) and forgets them towards the owner. Requested entries, entries a subscription
    // covers and the entries being put are kept. False when that does not free enough.
    private evict(current: Link | undefined, puts: readonly GesStoreEntry[], removes: Set<string>, excess: number): boolean {
        const kept = new Set(puts.map((put) => put.id));
        const candidates: { use: number; index: number; entry: GesStoreEntry }[] = [];
        this.links.forEach((link, index) => {
            if (link.owner) return;
            for (const entry of link.entries) {
                if (link.requested.has(entry.id)) continue;
                if (link.subscriptions.size > 0 && this.subscribed(link, entry.handle.identity, false)) continue;
                if (link === current && (kept.has(entry.id) || removes.has(entry.id))) continue;
                candidates.push({ use: link.uses.get(entry.id) ?? 0, index, entry });
            }
        });
        candidates.sort((left, right) => left.use - right.use || left.index - right.index || compareIds(left.entry.id, right.entry.id));
        let freed = 0;
        let chosen = 0;
        while (freed < excess && chosen < candidates.length) freed += candidates[chosen++]!.entry.encoded.length;
        if (freed < excess) return false;
        for (let index = 0; index < this.links.length; index++) {
            const link = this.links[index]!;
            const evicted = new Set<string>();
            const identities: GesHandle[] = [];
            for (let position = 0; position < chosen; position++) {
                if (candidates[position]!.index !== index) continue;
                const entry = candidates[position]!.entry;
                evicted.add(entry.id);
                identities.push(entry.handle.identity);
            }
            if (evicted.size === 0) continue;
            sortHandles(identities);
            if (!this.writeForget(index, link, identities)) return false;
            let bytes = 0;
            for (const id of evicted) {
                bytes += link.byId.get(id)?.encoded.length ?? 0;
                link.uses.delete(id);
                link.forgotten.add(id);
            }
            this.storeBytes -= bytes;
            link.bytes -= bytes;
            link.apply([], evicted);
            const removals = identities.map((handle): GesStoreRemoval => ({ handle, reason: "evicted" }));
            if (link === current) this.evicted.push(...removals);
            else if (!this.connection.reserve("storeUpdated", index, { kind: "updated", typeName: link.type.name, changes: [], added: [], changed: [], removed: [], evicted: removals }))
                return false;
        }
        return true;
    }

    // Queues forget frames for the identities, in pages; only the count of reliable messages limits them.
    private writeForget(index: number, link: Link, identities: readonly GesHandle[]): boolean {
        this.body.clear();
        this.count = 0;
        for (const identity of identities) {
            this.entry.clear();
            writeIdentity(this.entry, identity);
            if (this.body.length + this.entry.length + headerBytes > link.frameLimit && !this.forgetPage(index)) return false;
            this.body.write(this.entry.span);
            this.count++;
        }
        return this.count === 0 || this.forgetPage(index);
    }

    private forgetPage(index: number): boolean {
        this.frame.clear();
        this.frame.byte(forgetFrame);
        this.frame.varint(this.count);
        this.frame.write(this.body.span);
        this.body.clear();
        this.count = 0;
        if (!this.room(this.frame.length, false)) return false;
        this.send(index);
        return true;
    }

    // Notes an identity to request unless it is requested already.
    private addMiss(link: Link, handle: GesHandle): void {
        const identity = handle.identity;
        const id = entryId(identity);
        if (link.requested.has(id) || link.missIds.has(id)) return;
        link.missIds.add(id);
        link.misses.push(identity);
    }

    // Sends resolve requests for the noted misses in pages and marks them requested; strict applies the byte limit of the
    // send queue. Misses that find no room stay unrequested.
    private requestEntries(index: number, link: Link, strict: boolean): GesNetworkSendStatus {
        try {
            this.body.clear();
            this.count = 0;
            let first = 0;
            for (let position = 0; position < link.misses.length; position++) {
                this.entry.clear();
                writeIdentity(this.entry, link.misses[position]!);
                if (this.body.length + this.entry.length + headerBytes > link.frameLimit) {
                    if (!this.requestPage(index, link, first, position, strict)) return "queueFull";
                    first = position;
                }
                this.body.write(this.entry.span);
                this.count++;
            }
            if (this.count > 0 && !this.requestPage(index, link, first, link.misses.length, strict)) return "queueFull";
            return "queued";
        } finally {
            link.misses = [];
            link.missIds.clear();
        }
    }

    private requestPage(index: number, link: Link, first: number, end: number, strict: boolean): boolean {
        this.frame.clear();
        this.frame.byte(resolveRequest);
        this.frame.varint(this.count);
        this.frame.write(this.body.span);
        this.body.clear();
        this.count = 0;
        if (!this.room(this.frame.length, strict)) return false;
        this.send(index);
        for (let position = first; position < end; position++) link.requested.add(entryId(link.misses[position]!));
        return true;
    }

    private receiveSubscriptionAnswer(index: number, link: Link, message: Uint8Array): boolean {
        const cursor = new Cursor(message.subarray(1));
        const number = cursor.varint();
        const answer = cursor.byte();
        if (!cursor.atEnd || answer > 3 || (number === 0n && !link.store.subscribed) || number > this.subscriptionNumber) return this.fail(GesNetworkCodes.malformed);
        // An answer to a subscription this side ended already is ignored.
        const subscription = link.subscriptions.get(number);
        if (subscription === undefined) return true;
        // The owner answers each subscription once; a second answer to an accepted one is malformed.
        if (subscription.accepted) return this.fail(GesNetworkCodes.malformed);
        if (answer === subscriptionAccepted) {
            subscription.accepted = true;
            return true;
        }
        link.subscriptions.delete(number);
        return this.event("subscriptionRefused", index, { kind: "subscriptionRefused", typeName: link.type.name, target: subscription.target, refusal: refusals[answer - 1]! });
    }

    private receivePushed(index: number, link: Link, message: Uint8Array): boolean {
        if (message.length < 2 || message[1]! > 1) return this.fail(GesNetworkCodes.malformed);
        link.pushedPages.push(message.slice());
        link.pushedBytes += message.length;
        this.storeIndexBytes += message.length;
        if (this.storeBytes + this.storeIndexBytes > this.maxStoreBytes && !this.fitPending()) return false;
        if (message[1] === 0) return true;
        const pages = link.pushedPages;
        link.pushedPages = [];
        this.storeIndexBytes -= link.pushedBytes;
        link.pushedBytes = 0;
        const received: Received = { puts: new Map(), removes: new Map() };
        link.misses = [];
        link.missIds.clear();
        for (const page of pages) if (!this.readEntries(link, page.subarray(2), received)) return false;
        return this.applyEntries(index, link, received, true);
    }

    // Whether an unanswered subscription covers the entry: its acceptance takes the watches' membership from the
    // initial state instead.
    private unanswered(link: Link, identity: GesHandle): boolean {
        for (const subscription of link.subscriptions.values()) if (!subscription.accepted && subscription.target.covers(identity)) return true;
        return false;
    }

    private subscribed(link: Link, identity: GesHandle, accepted: boolean): boolean {
        for (const subscription of link.subscriptions.values()) if ((subscription.accepted || !accepted) && subscription.target.covers(identity)) return true;
        return false;
    }

    // Refuses the newest subscription with limit when only subscribed entries could free cache bytes.
    private refuseNewestSubscription(): boolean {
        let newest = 0n;
        let found = -1;
        this.links.forEach((link, index) => {
            if (link.owner) return;
            for (const number of link.subscriptions.keys()) {
                // Numbers above 0 rise across the stores; the static subscriptions share 0, the later store's is newer.
                if (found >= 0 && number < newest) continue;
                newest = number;
                found = index;
            }
        });
        if (found < 0) return false;
        const link = this.links[found]!;
        const target = link.subscriptions.get(newest)!.target;
        link.subscriptions.delete(newest);
        if (!this.writeUnsubscribe(found, newest)) return this.fail(GesNetworkCodes.queueFull);
        return this.event("subscriptionRefused", found, { kind: "subscriptionRefused", typeName: link.type.name, target, refusal: "limit" });
    }

    private writeUnsubscribe(index: number, number: bigint): boolean {
        this.frame.clear();
        this.frame.byte(unsubscribeFrame);
        this.frame.varint(number);
        if (!this.room(this.frame.length, false)) return false;
        this.send(index);
        return true;
    }

    // ---- Requests of the embedding ----

    /** @internal */
    fetch(index: number, module: string): GesNetworkSendStatus {
        if (Wire.utf8(module).length > maxModuleBytes) throw new GesApiError("The module name is longer than 256 UTF-8 bytes.");
        if (!this.connected) return "notConnected";
        this.frame.clear();
        this.frame.byte(indexRequest);
        this.frame.text(module);
        if (!this.room(this.frame.length, true)) return "queueFull";
        this.send(index);
        this.links[index]!.fetches.push(module);
        return "queued";
    }

    /** @internal */
    resolve(handles: readonly GesHandle[], projection: string): GesNetworkSendStatus {
        const links = handles.map((handle) => this.receiver(handle.typeName, projection));
        if (!this.connected) return "notConnected";
        for (let index = 0; index < this.links.length; index++) {
            const link = this.links[index]!;
            link.misses = [];
            link.missIds.clear();
            handles.forEach((handle, position) => {
                if (links[position] === link) this.addMiss(link, handle);
            });
            const status = this.requestEntries(index, link, true);
            if (status !== "queued") return status;
        }
        return "queued";
    }

    /** @internal Reads an entry: the read marks it recently used, which keeps it from eviction longest. */
    read(index: number, key: GesHandle | string): GesStoreEntry | undefined {
        const link = this.links[index]!;
        const id = typeof key === "string" ? key : entryId(key);
        const found = link.byId.get(id);
        if (found !== undefined) link.uses.set(id, ++this.clock);
        return found;
    }

    /** @internal */
    entries(index: number): readonly GesStoreEntry[] {
        return this.links[index]!.entries;
    }

    // The target as the store of a link holds it: one that names no view names the link's where the type alone gives another.
    private named(link: Link, target: GesSubscriptionTarget): GesSubscriptionTarget {
        return target.projection === "" && this.network.findStore(link.type.name) !== link.store ? target.of(link.store.view.name) : target;
    }

    /** @internal Subscribes to the view the target names; one the network does not list and an attached type without a line are refused here, without a frame. */
    subscribeView(target: GesSubscriptionTarget): boolean {
        const store = this.network.findStore(target.typeName, target.projection);
        if (store !== undefined) return store.side === "server" && this.subscribe(store.index, target);
        if (this.connected && (this.network.unshared.has(target.typeName) || this.network.stores.some((other) => other.type.name === target.typeName && other.side === "server")))
            this.event("subscriptionRefused", -1, { kind: "subscriptionRefused", typeName: target.typeName, target, refusal: "notShared" });
        return false;
    }

    /** @internal */
    subscribe(index: number, asked: GesSubscriptionTarget): boolean {
        const link = this.links[index]!;
        const target = this.named(link, asked);
        if (!this.connected || this.network.findStore(target.typeName, target.projection) !== link.store) return false;
        const kind = target.kind === "store" ? 0 : target.kind === "root" ? 1 : 2;
        // A root needs a type with a part, an entry the part its type has; the owner would close the connection otherwise.
        if ((kind === 1 && link.type.part === undefined) || (kind === 2 && target.handle!.hasPart !== (link.type.part !== undefined))) return false;
        const number = this.subscriptionNumber + 1n;
        if (!this.writeSubscribe(index, number, target, true)) return false;
        this.subscriptionNumber = number;
        link.subscriptions.set(number, { target, accepted: false });
        return true;
    }

    // Queues a subscribe frame; strict also applies the byte limit of the send queue.
    private writeSubscribe(index: number, number: bigint, target: GesSubscriptionTarget, strict: boolean): boolean {
        this.frame.clear();
        this.frame.byte(subscribeFrame);
        this.frame.varint(number);
        this.frame.byte(target.kind === "store" ? 0 : target.kind === "root" ? 1 : 2);
        if (target.handle !== undefined) writeIdentity(this.frame, target.handle);
        if (!this.room(this.frame.length, strict)) return false;
        this.send(index);
        return true;
    }

    /** @internal */
    unsubscribe(index: number, asked: GesSubscriptionTarget): void {
        const link = this.links[index]!;
        const target = this.named(link, asked);
        for (const [number, subscription] of link.subscriptions) {
            if (!subscription.target.equals(target)) continue;
            link.subscriptions.delete(number);
            if (this.connected && !this.writeUnsubscribe(index, number)) this.fail(GesNetworkCodes.queueFull);
            return;
        }
    }

    /** @internal Whether a subscription of the target is held, and whether the owner accepted it. */
    subscription(index: number, asked: GesSubscriptionTarget): "none" | "waiting" | "accepted" {
        const target = this.named(this.links[index]!, asked);
        for (const subscription of this.links[index]!.subscriptions.values()) if (subscription.target.equals(target)) return subscription.accepted ? "accepted" : "waiting";
        return "none";
    }

    /** @internal */
    requestChange(index: number, transaction: bigint, operations: readonly GesChangeOperation[], key: GesValue, overwrite: boolean): void {
        if (operations.length === 0 || transaction < 1n || transaction > int64Max) throw new GesApiError("A change request has a transaction id and at least one operation.");
        const frame = new Writer();
        frame.byte(changeRequestFrame);
        frame.varint(transaction);
        const keyed = !key.isNothing;
        frame.byte((overwrite ? 1 : 0) | (keyed ? 2 : 0));
        if (keyed) writeChangeKey(frame, key);
        frame.varint(operations.length);
        const own = this.links[index]!;
        for (const operation of operations) {
            const link = operation.typeName === own.type.name && !operation.projection ? own : this.receiver(operation.typeName, operation.projection);
            if (operation === operations[0] && link !== own) throw new GesApiError("The first operation changes another store.");
            const verb = changeVerbs.indexOf(operation.verb);
            const entry = operation.entry;
            const path = operation.path;
            if (verb < 0) throw new GesApiError("The verb " + operation.verb + " is not defined.");
            if (entry !== undefined && entry.typeName !== operation.typeName && !(operation.verb === "removeAll" && entry.typeName === link.type.root && !entry.hasPart))
                throw new GesApiError("The entry is a handle of @" + entry.typeName + ", not of @" + operation.typeName + ".");
            checkOperation(operation.verb, entry !== undefined, path, operation.base !== undefined);
            frame.varint(link.store.index);
            frame.byte(verb);
            if (entry === undefined) frame.byte(0);
            else {
                frame.byte(entry.typeName === operation.typeName ? 1 : 2);
                writeIdentity(frame, entry);
            }
            frame.text(path ?? "");
            frame.text((operation.operand ?? GesValue.nothing).toJson());
            writeBase(frame, operation);
        }
        if (!this.connected) throw new GesApiError("The connection is not connected.", "invalidOperation");
        if (frame.length > own.frameLimit) throw new GesApiError("The change request does not fit a store frame.", "invalidOperation");
        if (!this.room(frame.length, true)) throw new GesApiError("The send queue is full.", "invalidOperation");
        this.send(index, frame);
        this.openChanges.push({ index, transaction });
    }

    /** @internal */
    compensate(index: number, transaction: bigint): void {
        if (transaction < 1n || transaction > int64Max) throw new GesApiError("A compensation names a transaction id.");
        if (!this.connected) throw new GesApiError("The connection is not connected.", "invalidOperation");
        this.frame.clear();
        this.frame.byte(compensateFrame);
        this.frame.varint(transaction);
        if (!this.room(this.frame.length, true)) throw new GesApiError("The send queue is full.", "invalidOperation");
        this.send(index);
    }
}

// The rules of an operation's parts, as C# GesChangeOperation's constructor: every verb but removeAll needs an entry,
// only set has an entry without a path, the removals take no path, append and removeFirst change a List and no element, and
// only set, removeFirst and remove carry a base, or every verb below an element.
function checkOperation(verb: string, hasEntry: boolean, path: string | undefined, hasBase: boolean): void {
    const whole = verb === "remove" || verb === "removeAll";
    if (verb !== "removeAll" && !hasEntry) throw new GesApiError("The verb " + verb + " needs an entry.");
    if (path === undefined ? !whole && verb !== "set" : whole) throw new GesApiError("The verb " + verb + (whole ? " takes no path." : " needs a path."));
    if (path !== undefined && !isChangePath(path)) throw new GesApiError("The text is no change path.");
    if (path?.endsWith("]") && (verb === "append" || verb === "removeFirst")) throw new GesApiError("The verb " + verb + " takes the path of a List.");
    if (hasBase && verb !== "set" && verb !== "removeFirst" && verb !== "remove" && !path?.includes("].")) throw new GesApiError("The verb " + verb + " carries no base.");
}

// Whether a text is the one spelling of a change path (specs/HostRuntime.md#change-paths): at most 16 names and indices, the
// indices from 1 to 2^31 - 1. A part after "[" starts with an index, the first one with a name.
function isChangePath(path: string): boolean {
    return /^(?:(?:^|\.)[a-z][A-Za-z\d]*(?:\[[1-9]\d*\])?)+$/.test(path) && path.split(/[.[]/).length <= 16 && !path.split("[").some((part) => parseInt(part) > 0x7fffffff);
}

// The idempotency key of a request: a Text of 1 to 128 UTF-8 bytes, or an integral Number without unit.
function writeChangeKey(frame: Writer, key: GesValue): void {
    const text = key.textValue;
    if (text !== undefined && key.valueKind === GesBytecodeTypeKind.text) {
        const bytes = Wire.utf8(text);
        if (bytes.length < 1 || bytes.length > maxKeyBytes) throw new GesApiError("The key is no idempotency key.");
        frame.byte(0);
        frame.varint(bytes.length);
        frame.write(bytes);
        return;
    }
    let number: bigint | undefined;
    if (!key.hasUnit && key.isNumeric) {
        if (key.integerValue !== undefined) number = key.integerValue;
        else {
            const float = key.floatValue;
            if (float !== undefined && Math.floor(float) === float && float >= -(2 ** 63) && float < 2 ** 63) number = BigInt(float);
        }
    }
    if (number === undefined) throw new GesApiError("The key is no idempotency key.");
    frame.byte(1);
    frame.varint(8);
    const bytes = new Uint8Array(8);
    new DataView(bytes.buffer).setBigInt64(0, number, true);
    frame.write(bytes);
}

function writeBase(frame: Writer, operation: GesChangeOperation): void {
    const base = operation.base;
    if (base === undefined) frame.byte(0);
    else if (base.kind === "absent") frame.byte(1);
    else if (base.kind === "bytes") {
        if (base.bytes.length > 8) throw new GesApiError("A base holds at most 8 bytes; a longer encoding is hashed.");
        frame.byte(2);
        frame.varint(base.bytes.length);
        frame.write(base.bytes);
    } else {
        frame.byte(3);
        const bytes = new Uint8Array(8);
        new DataView(bytes.buffer).setBigUint64(0, BigInt.asUintN(64, base.hash), true);
        frame.write(bytes);
    }
}

// Whether a text is a tag name a rejection may carry as its detail.
function isDetail(detail: string): boolean {
    return GesWireRules.isTagName(Wire.utf8(detail));
}

/**
 * The cache of one store the server owns, as a connection keeps it (specs/Network.md#stores): the entries the client
 * fetched, resolved, subscribed to or received with sent state. A view reads it as a {@link GesStoreSource}; its
 * requests go to the owner over the connection and their answers arrive as store events, which the cache's listeners
 * receive when the embedding takes them from the connection. Get it with {@link GesNetworkConnection.store}.
 */
export class GesNetworkCache implements GesStoreSource {
    private readonly links: StoreLinks;
    /** The store this cache holds. */
    readonly store: GesNetworkStore;

    /** @internal */
    constructor(links: StoreLinks, index: number) {
        this.links = links;
        this.store = links.links[index]!.store;
    }

    /** The handle type's name, without `@`. */
    get typeName(): string {
        return this.store.type.name;
    }

    /** Every entry, sorted by id. Reading the list does not count as a use of the entries. */
    get entries(): readonly GesStoreEntry[] {
        return this.links.entries(this.store.index);
    }

    /** The entry of a handle or an entry id, or undefined; a found entry counts as recently used. */
    entry(key: GesHandle | string): GesStoreEntry | undefined {
        if (typeof key !== "string" && key.typeName !== this.typeName) return undefined;
        return this.links.read(this.store.index, key);
    }

    /** The entries of a module: those whose id starts with the module name and `.`, sorted by id. */
    module(name: string): readonly GesStoreEntry[] {
        const prefix = name + ".";
        return this.entries.filter((entry) => entry.id.startsWith(prefix));
    }

    /**
     * The identities of every entry; with a root, the entries of a keyed type that belong to that root (a handle of the
     * root type), sorted by id.
     */
    handles(root?: GesHandle): readonly GesHandle[] {
        const type = this.store.type;
        const result: GesHandle[] = [];
        for (const entry of this.entries) {
            if (root !== undefined && (type.root !== root.typeName || !sameKey(entry.handle.id, root.id))) continue;
            result.push(entry.handle.identity);
        }
        return result;
    }

    /** Adds a listener of the store's events; the returned function removes it. */
    listen(listener: GesStoreListener): () => void {
        const listeners = this.links.links[this.store.index]!.listeners;
        listeners.add(listener);
        return () => listeners.delete(listener);
    }

    /**
     * Asks the owner for the index of a module, the empty name for every entry, and then requests the entries the cache
     * lacks or holds at another content hash; entries the index no longer lists leave the cache.
     * @throws {@link GesApiError} for a module name longer than 256 UTF-8 bytes.
     */
    fetch(module: string): GesNetworkSendStatus {
        return this.links.fetch(this.store.index, module);
    }

    /**
     * Requests the entries of handles of this store; the owner answers with their states or tells that they are
     * missing or not visible.
     * @throws {@link GesApiError} for a handle of another type.
     */
    resolve(handles: readonly GesHandle[]): GesNetworkSendStatus {
        for (const handle of handles) if (handle.typeName !== this.typeName) throw new GesApiError("The handle " + handle.toString() + " is no handle of @" + this.typeName + ".");
        return this.links.resolve(handles, this.store.view.name);
    }

    /**
     * Subscribes to a target of the store: the owner sends its initial state and then pushes each change of a covered
     * entry. A target that names no view means the view of this cache. False when the owner cannot be asked: not connected,
     * a target of another store or one the type cannot have, or a full send queue.
     * A refusal arrives as a `subscriptionRefused` event.
     */
    subscribe(target: GesSubscriptionTarget): boolean {
        return this.links.subscribe(this.store.index, target);
    }

    /** Ends a subscription of the target and tells the owner. */
    unsubscribe(target: GesSubscriptionTarget): void {
        this.links.unsubscribe(this.store.index, target);
    }

    /** Whether a subscription of the target is held: `waiting` for the owner's answer, `accepted`, or `none`. */
    subscription(target: GesSubscriptionTarget): "none" | "waiting" | "accepted" {
        return this.links.subscription(this.store.index, target);
    }

    /**
     * Sends the operations of one transaction to the owner of this store (specs/Network.md#change-requests); its answer
     * arrives as a `changeAnswered` event of this store. The first operation must change this store; later ones may
     * change the owner's other stores. An operation on this store's type that names no projection uses this view, every other
     * one the full state, else the only view of its type. A key makes the request idempotent at the owner; overwrite skips the base checks.
     * @throws {@link GesApiError} `invalidArgument` for an invalid transaction id, operation or key, `invalidOperation`
     * when the connection is not connected, the request fits no store frame or the send queue is full.
     */
    requestChange(transaction: bigint | number, operations: readonly GesChangeOperation[], options: { readonly key?: GesValue | undefined; readonly overwrite?: boolean | undefined } = {}): void {
        this.links.requestChange(this.store.index, BigInt(transaction), operations, options.key ?? GesValue.nothing, options.overwrite === true);
    }

    /**
     * Asks the owner to compensate an applied request of this store; its answer arrives as a `compensationAnswered`
     * event. Throws like {@link requestChange}.
     */
    compensate(transaction: bigint | number): void {
        this.links.compensate(this.store.index, BigInt(transaction));
    }
}
