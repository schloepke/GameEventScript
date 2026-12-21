// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The client end of one network session over a stream or message transport (specs/Network.md), a port of C#
// GesNetworkConnection without its server, datagram and encryption parts; its stores live in stores.ts. The connection is a synchronous state
// machine: received packets go in with `receive`, packets to send come out of `transmit`, and events wait in its queue.

import { GesApiError, GesSchemaDelta, GesWireError, type GesBoundSchema, type GesHandle } from "@gameeventscript/runtime";
import type { GesBoundNetwork } from "./bound-network.js";
import { sha256 } from "./sha256.js";
import { GesNetworkDeflater, GesNetworkInflater } from "./deflate.js";
import { LatestSlot, Reassembly, SendQueue, Topic, maximumReliable, maximumStarted } from "./buffers.js";
import type { GesStoreEvent, GesSubscriptionTarget } from "./store-types.js";
import { GesNetworkCache, StoreLinks } from "./stores.js";
import {
    GesNetworkCodes,
    GesNetworkOptions,
    defaultBaselineBytes,
    defaultPendingReceiveBytes,
    defaultSendQueueBytes,
    defaultTransferBytes,
    maximumBytes,
    type GesNetworkEvent,
    type GesNetworkEventKind,
    type GesNetworkSecurity,
    type GesNetworkSendStatus,
    type GesNetworkState,
    type GesNetworkTransport,
} from "./types.js";
import * as Wire from "./wire.js";

const microsecondsPerSecond = 1_000_000;
const sendTimeWindow = 256;
const maxPendingEvents = 65536;
const maximumCancels = 16384;
const maximumWrittenTransfers = 8192;
/** @internal A time that never comes: the deadline of a connection with nothing to wait for. */
export const never = Number.MAX_SAFE_INTEGER;

const stageNone = 0;
const stagePublished = 1;
const stageIncluded = 2;

type Counter = "none" | "pending" | "bulk";

interface EventEntry {
    readonly kind: GesNetworkEventKind;
    readonly route: number;
    payload: Uint8Array;
    readonly counter: Counter;
    readonly code: string;
    readonly detail: string;
    readonly byPeer: boolean;
    readonly transferId: number;
    bytes: number;
    total: number;
    readonly store: GesStoreEvent | undefined;
}

interface Written {
    readonly route: number;
    readonly id: number;
    readonly start: number;
    readonly total: number;
    reported: number;
    cancelled: boolean;
}

const emptyBytes: Uint8Array = new Uint8Array(0);

/** The unset limit is the larger of its default and what the network needs, at most the largest limit. */
function derived(limit: number | undefined, fallback: number, needed: number, maximum: number): number {
    return limit ?? Math.min(Math.max(fallback, needed), maximum);
}

/** Refills a token bucket of units per microsecond up to its capacity. */
function refill(units: number, capacity: number, elapsed: number, rate: number): number {
    if (units >= capacity) return capacity;
    const room = capacity - units;
    if (elapsed >= Math.floor(room / rate) + 1) return capacity;
    return units + elapsed * rate;
}

function isValidCode(code: string): boolean {
    if (code.length < 1 || code.length > Wire.maximumCodeBytes) return false;
    for (let index = 0; index < code.length; index++) {
        const character = code.charCodeAt(index);
        if (character < 0x21 || character > 0x7e) return false;
    }
    return true;
}

function ascii(bytes: Uint8Array): string {
    let text = "";
    for (const value of bytes) text += String.fromCharCode(value);
    return text;
}

function equalBytes(a: Uint8Array, b: Uint8Array): boolean {
    if (a.length !== b.length) return false;
    for (let index = 0; index < a.length; index++) if (a[index] !== b[index]) return false;
    return true;
}

/**
 * The client end of a network session over a stream or message transport, as C# and Swift `GesNetworkConnection`.
 * It is synchronous and does no I/O: feed it the transport's packets with {@link receive}, send what {@link transmit}
 * writes, and take its events with {@link nextEvent}. Times are microseconds of one monotonic clock. Most embeddings
 * use it through a {@link GesNetworkClientEnd}.
 */
export class GesNetworkConnection {
    /** The network both sides bind. */
    readonly network: GesBoundNetwork;
    /** The transport. */
    readonly transport: GesNetworkTransport;
    /** This side's packet limit. */
    readonly maxPacketBytes: number;
    private _state: GesNetworkState = "hello";
    private _now: number;
    private _roundTrip = -1;

    private readonly framesPerSecond: number;
    private readonly maxPending: number;
    private readonly maxSendQueue: number;
    private readonly timeout: number;
    private readonly keepalive: number;
    private readonly ackDelay: number;
    private readonly maxBaseline: number;
    private baselineLimit = 0;
    private readonly maxTransfer: number;
    private readonly deflate: boolean;
    private peerTransferLimit = 0;
    private peerDeflate = false;
    private readonly routeCount: number;
    private readonly classes: ("reliable" | "latest" | "bulk")[] = [];
    private readonly localSends: boolean[] = [];
    private readonly maxBytes: number[] = [];
    private readonly topics: (Topic | undefined)[] = [];
    private token: Uint8Array;
    private helloSent = false;
    private peerPacketLimit = Wire.minimumPacketBytes;
    private closePending = false;
    private closeCode = "";
    private closeDetail = emptyBytes;
    private lastReceive: number;
    private lastSend: number;
    private readonly sendReliable = new SendQueue();
    private readonly sendBulk = new SendQueue(true);
    private readonly sendLatest: (LatestSlot | undefined)[] = [];
    private nextReliableId = 0;
    private nextBulkId = 0;
    private bulkIdsWrapped = false;
    private readonly receiveReliable = new Reassembly();
    private readonly receiveBulk = new Reassembly();
    private readonly receiveLatest: (Reassembly | undefined)[] = [];
    private sentCount = 0;
    private readonly sendTimes = new Array<number>(sendTimeWindow).fill(0);
    private readonly sendAsks = new Array<boolean>(sendTimeWindow).fill(false);
    private ackedIndex = -1;
    private receivedCount = 0;
    /**
     * @internal The reliable messages (store frames included) and the bulk transfers (cancelled ones included) completely
     * received from the peer, in order: the next id of each is its count modulo 65536 (specs/Network.md#retention).
     */
    receivedReliableCount = 0;
    /** @internal */
    receivedTransferCount = 0;
    private ackDue = false;
    private ackDeadline = 0;
    private frameUnits: number;
    private packetFrames = 0;
    private budget: number;
    private budgetUnits: number;
    private events: EventEntry[] = [];
    private eventHead = 0;
    private pending = 0;
    private pendingBulk = 0;
    private stream = emptyBytes;
    private streamLength = 0;

    // Transfers.
    private deflater: GesNetworkDeflater | undefined;
    private inflater: GesNetworkInflater | undefined;
    private readonly hash = new Uint8Array(Wire.hashBytes);
    // The cancel frames of refused transfers: each is kept with the packet that carried it until the peer acknowledges
    // that packet, so that a resumed session sends it again; the first cancelsSent are written.
    private cancels: { route: number; id: number; code: string; packet: number }[] = [];
    private cancelsSent = 0;
    private readonly peerCancelled = new Uint32Array(65536 / 32);
    private bulkWritten = 0;
    private readonly bulkMarks = new Array<number>(sendTimeWindow).fill(0);
    private written: Written[] = [];
    private _lastTransferId = -1;

    // Ticks.
    private readonly lastRecords: (Uint8Array | undefined)[] = [];
    private tickOpen = false;
    private tickWaiting = false;
    private readonly stageKinds: number[] = [];
    private readonly stageRecords: (Uint8Array | undefined)[] = [];
    private stageCount = 0;
    private tickSending = false;
    private tickFrameDue = false;
    private tickNumber = 0;
    private nextTick = 0;
    private tickPending = 0;
    private readonly tickMembers: boolean[] = [];
    private readonly tickUnsent: boolean[] = [];
    private readonly tickNames: number[] = [];
    private readonly heldRecords: (Uint8Array | undefined)[] = [];
    private readonly heldNumbers: number[] = [];
    private readonly held: boolean[] = [];
    private readonly reportedNumbers: number[] = [];
    private readonly reported: boolean[] = [];
    private hasHeldTick = false;
    private heldTick = 0;
    private heldTickRoutes: number[] = [];
    private heldTickStates: number[] = [];
    private hasReportedTick = false;
    private reportedTick = 0;

    // Reconnecting (specs/Network.md#reconnecting): whether the client end reconnects this connection, whether the
    // suspended connection has no transport, and the drop that suspended it.
    /** @internal Set once by a client end with a reconnect policy. */
    reconnects = false;
    private detached = false;
    /** @internal */
    dropCode = "";
    /** @internal */
    dropDetail = "";
    /** @internal */
    dropByPeer = false;

    // Resuming (specs/Network.md#resuming): the key of the last welcome, whether the last hello presented it, and the
    // queue serials of the session's first reliable message and transfer, where the peer's received counts start.
    private resumeKey: Uint8Array | undefined;
    private helloResumes = false;
    private reliableBase = 0;
    private transferBase = 0;
    /** @internal Whether a reconnect attempt presents the resume key; set by a client end from its policy. */
    resumeAttempts = false;
    /** @internal Whether the last welcome resumed the session. */
    lastResumed = false;

    // Stores: the reliable serial behind the last queued store frame, which a latest message set now waits for.
    private readonly channelCount: number;
    private readonly stores: StoreLinks;
    /** @internal Called when no event waits any more; the lease views of lease.ts set it. */
    settled: (() => void) | undefined = undefined;
    private storeBarrier = 0;

    private constructor(network: GesBoundNetwork, token: Uint8Array, now: number, options: GesNetworkOptions) {
        options.validate();
        if (!Number.isSafeInteger(now) || now < 0) throw new GesApiError("The time is a non-negative safe integer.");
        if (token.length > Wire.maximumTokenBytes) throw new GesApiError("A token holds at most 512 bytes.");
        this.network = network;
        this.transport = options.transport;
        this.maxPacketBytes = options.packetLimit;
        this.framesPerSecond = options.maxFramesPerSecond;
        this.timeout = options.timeoutMicroseconds;
        this.keepalive = options.keepaliveMicroseconds;
        this.ackDelay = options.ackDelayMicroseconds;
        this.budget = options.sendBudgetBytesPerSecond;
        this.deflate = options.deflateTransfers;
        const routes = network.routes;
        // Both sides send and receive store frames. Unset limits grow to the largest message of the network they bound.
        const storeFrames = network.storeFrameLimit;
        let received = storeFrames;
        let sent = storeFrames;
        let baseline = 0;
        let transfer = 0;
        for (let index = 0; index < routes.length; index++) {
            const route = routes[index]!;
            const bytes = network.roots[index]!.maxByteCount;
            const publishes = route.verb === "publishes";
            const local = route.side === "client";
            if (publishes) baseline = Math.max(baseline, bytes);
            if (route.deliveryClass === "bulk") transfer = Math.max(transfer, bytes);
            else if (!local) received = Math.max(received, publishes ? bytes + 1 : bytes);
            else {
                // A send that carries state queues its message after the store frames, so both must fit together.
                const reliable = route.deliveryClass === "reliable" ? (publishes ? bytes + 1 : bytes) : 0;
                sent = Math.max(sent, network.carriesState[index] === true ? reliable + storeFrames : reliable);
            }
        }
        this.maxPending = derived(options.maxPendingReceiveBytes, defaultPendingReceiveBytes, received, maximumBytes);
        this.maxSendQueue = derived(options.maxSendQueueBytes, defaultSendQueueBytes, sent, maximumBytes);
        this.maxBaseline = derived(options.maxBaselineBytes, defaultBaselineBytes, baseline, Wire.maximumBaselineBytes);
        this.maxTransfer = derived(options.maxTransferBytes, defaultTransferBytes, transfer, Wire.maximumTransferBytes);
        this.routeCount = routes.length;
        for (let index = 0; index < this.routeCount; index++) {
            const route = routes[index]!;
            const schema: GesBoundSchema = network.roots[index]!;
            this.classes.push(route.deliveryClass);
            this.localSends.push(route.side === "client");
            this.maxBytes.push(schema.maxByteCount);
            this.topics.push(undefined);
            this.sendLatest.push(undefined);
            this.receiveLatest.push(undefined);
            if (route.verb === "publishes") {
                // A topic message adds its mode byte.
                this.maxBytes[index]!++;
                this.topics[index] = new Topic(schema);
            }
            if (route.deliveryClass === "latest") {
                if (this.localSends[index]) this.sendLatest[index] = new LatestSlot();
                else this.receiveLatest[index] = new Reassembly();
            }
            this.lastRecords.push(undefined);
            this.stageKinds.push(stageNone);
            this.stageRecords.push(undefined);
            this.tickMembers.push(false);
            this.tickUnsent.push(false);
            this.tickNames.push(0);
            this.heldRecords.push(undefined);
            this.heldNumbers.push(0);
            this.held.push(false);
            this.reportedNumbers.push(0);
            this.reported.push(false);
        }
        // A store channel is reliable, and both sides send on it.
        this.channelCount = this.routeCount + network.stores.length;
        for (let index = 0; index < network.stores.length; index++) {
            this.classes.push("reliable");
            this.localSends.push(false);
            this.maxBytes.push(storeFrames);
            this.topics.push(undefined);
        }
        this.stores = new StoreLinks(
            network,
            storeFrames,
            {
                connected: () => this.live,
                maxSendQueue: this.maxSendQueue,
                maxPending: this.maxPending,
                sendQueueCount: () => this.sendReliable.count,
                sendQueueBytes: () => this.sendReliable.bytes,
                enqueue: (index, frame) => {
                    this.sendReliable.enqueue(this.routeCount + index, frame);
                    this.storeBarrier = this.sendReliable.nextSerial;
                },
                fail: (code, detail) => this.fail(code, detail),
                reserve: (kind, index, event) => this.reserveEvent(kind, index, emptyBytes, "none", "", "", false, -1, 0, 0, event),
            },
            options.maxStoreBytes,
            options.maxSubscriptions,
        );
        this.token = token.slice();
        this._now = this.lastReceive = this.lastSend = now;
        this.frameUnits = this.framesPerSecond * microsecondsPerSecond;
        this.budgetUnits = this.budgetCapacity;
    }

    /**
     * Creates the client connection of a network in state `hello`; its first transmitted packet is the hello. Fails
     * with a GesApiError for options out of range, a token longer than 512 bytes or a time that is no safe integer.
     */
    static createClient(network: GesBoundNetwork, token: Uint8Array, now: number, options: GesNetworkOptions): GesNetworkConnection {
        return new GesNetworkConnection(network, token, now, options);
    }

    /** Always true: the TypeScript port has client connections only. */
    get isClient(): boolean {
        return true;
    }

    /** The connection's state. */
    get state(): GesNetworkState {
        return this._state;
    }

    /** The security of the session: always `none`, as the TypeScript client has no GES encryption. */
    get security(): GesNetworkSecurity {
        return "none";
    }

    /** The time the connection was last advanced to. */
    get now(): number {
        return this._now;
    }

    /** The smoothed round-trip time in microseconds, or -1 before the first sample. */
    get roundTripMicroseconds(): number {
        return this._roundTrip;
    }

    /** The received bytes not yet taken as events. */
    get pendingReceiveBytes(): number {
        return this.pending + this.pendingBulk;
    }

    /** The bytes of reliable messages and transfers the peer has not yet completely acknowledged. */
    get queuedSendBytes(): number {
        return this.sendReliable.bytes + this.sendBulk.bytes;
    }

    /** The id the last queued transfer got, or -1 before the first. */
    get lastTransferId(): number {
        return this._lastTransferId;
    }

    /**
     * The cache of a store the server owns, which a view reads and whose requests go to the owner
     * (specs/Network.md#stores). Each call returns the same object for the life of the connection.
     * @param projection - The view's name without `:`: a projection, or the state schema for the full state; empty for the
     * full state or else the only view (specs/Network.md#choosing-a-view).
     * @throws {@link GesApiError} when the network has no such store that the client receives.
     */
    store(typeName: string, projection = ""): GesNetworkCache {
        return this.stores.caches[this.stores.receiver(typeName, projection).store.index]!;
    }

    /**
     * The cache of the store a handle reads: the nearest view the network lists for the projection it carries
     * (specs/Network.md#reading-handles). Undefined without one, which reads as not visible.
     */
    readStore(handle: GesHandle): GesNetworkCache | undefined {
        return this.stores.caches[this.network.readStore(handle)?.index ?? -1];
    }

    /**
     * Subscribes as {@link GesNetworkCache.subscribe} to the view the target names. A view the network does not list, or none
     * named among several without the full state, is refused here without asking the owner: it returns false and a
     * `subscriptionRefused` event with `notShared` follows, whose route is -1.
     */
    subscribeStore(target: GesSubscriptionTarget): boolean {
        return this.stores.subscribeView(target);
    }

    /** Ends a subscription of the target in the view it names and tells the owner. */
    unsubscribeStore(target: GesSubscriptionTarget): void {
        const store = this.network.findStore(target.typeName, target.projection);
        if (store !== undefined) this.stores.unsubscribe(store.index, target);
    }

    /**
     * Requests the entries of handles of the stores the server owns in one batch per store; the owner answers with
     * their states or tells that they are missing or not visible. Handles requested already are not asked again.
     * @param projection - The view's name as for {@link store}.
     * @throws {@link GesApiError} for a handle of a type without such a store.
     */
    resolve(handles: readonly GesHandle[], projection = ""): GesNetworkSendStatus {
        return this.stores.resolve(handles, projection);
    }

    /** Whether the connection takes received bytes now: its frame bucket holds a frame, or it is closed. */
    get canReceive(): boolean {
        return this._state === "closed" || this.frameUnits >= microsecondsPerSecond;
    }

    /** The time at which the frame bucket holds a frame again; a link waits until then while {@link canReceive} is false. */
    get frameRefill(): number {
        return this.frameUnits >= microsecondsPerSecond
            ? this._now
            : this._now + Math.floor((microsecondsPerSecond - this.frameUnits + this.framesPerSecond - 1) / this.framesPerSecond);
    }

    /** The bytes per second data packets may carry; 0 for no budget. */
    get sendBudgetBytesPerSecond(): number {
        return this.budget;
    }

    set sendBudgetBytesPerSecond(value: number) {
        if (!Number.isSafeInteger(value) || value < 0 || value > maximumBytes) throw new GesApiError("The send budget is 0 to 2^30 bytes per second.");
        if (this.budget === 0) this.budgetUnits = this.budgetCapacity;
        this.budget = value;
    }

    /** The time of the next timer the connection waits for, or `Number.MAX_SAFE_INTEGER` for none. */
    get nextDeadline(): number {
        if (this._state === "closed" || this.detached) return never;
        let deadline = this.timeout !== 0 ? this.lastReceive + this.timeout : never;
        if (this._state === "connected" && this.keepalive !== 0) deadline = Math.min(deadline, this.lastSend + this.keepalive);
        if (this.ackDue) deadline = Math.min(deadline, this.ackDeadline);
        if (this.budget > 0 && this.budgetUnits < 0 && this.hasPendingFrames())
            deadline = Math.min(deadline, this._now + Math.floor((-this.budgetUnits + this.budget - 1) / this.budget));
        if (this.frameUnits < microsecondsPerSecond) deadline = Math.min(deadline, this.frameRefill);
        return deadline;
    }

    private get sendPacketLimit(): number {
        return Math.min(this.maxPacketBytes, this.peerPacketLimit);
    }

    private get budgetCapacity(): number {
        return this.sendPacketLimit * microsecondsPerSecond;
    }

    /** Advances the connection to a time: refills its buckets and closes it when the timeout has passed. */
    advance(now: number): void {
        if (!Number.isSafeInteger(now) || now < this._now) throw new GesApiError("Time does not go back.");
        const elapsed = now - this._now;
        this._now = now;
        this.frameUnits = refill(this.frameUnits, this.framesPerSecond * microsecondsPerSecond, elapsed, this.framesPerSecond);
        this.budgetUnits = this.budget === 0 ? this.budgetCapacity : refill(this.budgetUnits, this.budgetCapacity, elapsed, this.budget);
        if (this._state !== "closed" && !this.detached && this.timeout !== 0 && now - this.lastReceive >= this.timeout) this.closeLocal(GesNetworkCodes.timeout, "", true);
    }

    /** Queues a message on a route this side sends; the status says whether it was queued. */
    send(route: number, payload: Uint8Array): GesNetworkSendStatus {
        if (!this.isRoute(route) || !this.localSends[route] || this.topics[route] !== undefined) return "invalidRoute";
        if (!this.live) return "notConnected";
        if (this.classes[route] === "bulk") return this.sendTransfer(route, payload);
        if (payload.length > this.maxBytes[route]!) return "messageTooLarge";
        const slot = this.sendLatest[route];
        if (slot !== undefined) {
            slot.set(payload, false, this.storeBarrier);
            return "queued";
        }
        if (this.sendReliable.count >= maximumReliable || this.sendReliable.bytes + payload.length > this.maxSendQueue) return "queueFull";
        this.sendReliable.enqueue(route, payload);
        return "queued";
    }

    /** Publishes a new full state of a topic this side publishes; it travels as a delta when that is shorter. */
    publish(route: number, payload: Uint8Array): GesNetworkSendStatus {
        const topic = this.isRoute(route) && this.localSends[route] ? this.topics[route] : undefined;
        if (topic === undefined) return "invalidRoute";
        if (!this.live) return "notConnected";
        if (payload.length >= this.maxBytes[route]!) return "messageTooLarge";
        const slot = this.sendLatest[route];
        if (slot !== undefined) {
            this.lastRecords[route] = payload.slice();
            if (this.tickOpen) this.stageState(route, payload);
            else slot.set(payload, false, this.storeBarrier);
            return "queued";
        }
        const length = this.encodeState(topic, payload, topic.next);
        if (this.sendReliable.count >= maximumReliable || this.sendReliable.bytes + length > this.maxSendQueue) return "queueFull";
        this.sendReliable.enqueue(route, topic.scratch.subarray(0, length), topic.next);
        topic.add(payload, this.baselineLimit, topic.next);
        topic.next = (topic.next + 1) & 0xffff;
        return "queued";
    }

    // Reads the state anew after a call that may have closed the connection.
    private isClosed(): boolean {
        return this._state === "closed";
    }

    private isRoute(route: number): boolean {
        return Number.isInteger(route) && route >= 0 && route < this.routeCount;
    }

    // Writes the message of a new state into the topic's scratch: a delta against the newest confirmed state when it is
    // shorter than the full record, else the full record. Returns the message length.
    private encodeState(topic: Topic, record: Uint8Array, number: number, member = false): number {
        const flag = member ? Wire.tickMember : 0;
        const message = topic.scratch;
        const base = topic.base(this.ackedIndex, number);
        if (base !== undefined && base[0] > 0) {
            try {
                const length = GesSchemaDelta.encode(topic.schema, record, base[1], message.subarray(1));
                if (length < record.length) {
                    message[0] = base[0] | flag;
                    return length + 1;
                }
            } catch (error) {
                // A record without a delta, such as one with another key or an invalid one, travels in full.
                if (!(error instanceof GesWireError)) throw error;
            }
        }
        message[0] = flag;
        message.set(record, 1);
        return record.length + 1;
    }

    /** Closes the connection with `network.closed` and the detail, which the close packet carries to the peer. */
    close(detail: string): void {
        if (this._state !== "closed") this.closeLocal(GesNetworkCodes.closed, detail, true);
    }

    /** Reports that the transport ended: the connection closes with `network.transportClosed` without a close packet. */
    transportClosed(): void {
        if (this.detached) return;
        this.closePending = false;
        if (this._state !== "closed") this.closeLocal(GesNetworkCodes.transportClosed, "", false);
    }

    /** Takes the next event; its kind is `none` when no event waits. A store event reaches its store's listeners first. */
    nextEvent(): GesNetworkEvent {
        return this.takeEvent(true);
    }

    /** @internal Takes the next event; without notifying, a store event does not reach its store's listeners. */
    takeEvent(notify: boolean): GesNetworkEvent {
        if (this.eventHead === this.events.length) {
            this.events = [];
            this.eventHead = 0;
            this.settled?.();
            // A request of a lease view that heard of a change may have closed the connection.
            if (this.events.length > 0) return this.takeEvent(notify);
            return { kind: "none", route: -1, payload: emptyBytes, code: "", detail: "", byPeer: false, transferId: -1, bytes: 0, total: 0, tickNumber: -1, store: undefined };
        }
        const entry = this.events[this.eventHead]!;
        this.events[this.eventHead++] = undefined as unknown as EventEntry;
        if (this.eventHead >= 1024 && this.eventHead * 2 >= this.events.length) {
            this.events = this.events.slice(this.eventHead);
            this.eventHead = 0;
        }
        if (entry.counter === "pending") this.pending -= entry.payload.length;
        else if (entry.counter === "bulk") this.pendingBulk -= entry.payload.length;
        const tick = entry.kind === "tick";
        if (notify && entry.store !== undefined) this.stores.notify(entry.route, entry.store);
        return {
            kind: entry.kind,
            route: entry.route,
            payload: entry.payload,
            code: entry.code,
            detail: entry.detail,
            byPeer: entry.byPeer,
            transferId: tick ? -1 : entry.transferId,
            bytes: entry.bytes,
            total: entry.total,
            tickNumber: tick ? entry.transferId : -1,
            store: entry.store,
        };
    }

    private closeLocal(code: string, detail: string, sendPacket: boolean): void {
        if (this.suspends(code)) {
            this.suspend(code, "", false);
            return;
        }
        // A connection without a transport closes without a packet.
        const detached = this.detached;
        this.endSession();
        let reported = "";
        if (sendPacket) {
            this.closePending = !detached;
            this.closeCode = code;
            this.closeDetail = Wire.detailBytes(detail);
            reported = Wire.fromUtf8(this.closeDetail);
        }
        this.addEvent("closed", -1, emptyBytes, "none", code, reported, false);
    }

    // Closes the session, whoever ended it: its queues and store subscriptions are gone. The caller reports the closed event.
    private endSession(): void {
        this._state = "closed";
        this.detached = false;
        this.dropSending();
        this.stores.close();
    }

    private dropSending(): void {
        this.sendReliable.clear();
        this.sendBulk.clear();
        this.cancels = [];
        this.cancelsSent = 0;
        this.written = [];
        for (const slot of this.sendLatest) slot?.clear();
        this.clearStage();
        this.tickWaiting = this.tickSending = this.tickFrameDue = false;
        this.ackDue = false;
    }

    private hasPendingFrames(): boolean {
        if (this.sendReliable.hasUnwritten || this.sendBulk.hasUnwritten || this.cancelsSent < this.cancels.length || this.tickFrameDue) return true;
        for (const slot of this.sendLatest) if (slot?.hasCurrent && !this.barred(slot)) return true;
        return false;
    }

    // Whether a latest slot's message waits for store frames queued before it (specs/Network.md#store-frames).
    private barred(slot: LatestSlot): boolean {
        return !slot.started && slot.barrier > this.sendReliable.writtenSerial;
    }

    // Adds an event; a counted payload adds to its pending received bytes. Returns false when they exceed their limit or
    // the pending events their count; a closed event always fits. The payload is the event's own copy.
    private reserveEvent(
        kind: GesNetworkEventKind,
        route: number,
        payload: Uint8Array,
        counter: Counter,
        code: string,
        detail: string,
        byPeer: boolean,
        transferId = -1,
        bytes = 0,
        total = 0,
        store: GesStoreEvent | undefined = undefined,
    ): boolean {
        if (this.events.length - this.eventHead >= maxPendingEvents && kind !== "closed") return false;
        if (counter === "pending") {
            this.pending += payload.length;
            if (this.pending > this.maxPending) return false;
        } else if (counter === "bulk") {
            this.pendingBulk += payload.length;
            if (this.pendingBulk > this.maxPendingBulk) return false;
        }
        this.events.push({ kind, route, payload, counter, code, detail, byPeer, transferId, bytes, total, store });
        return true;
    }

    private addEvent(kind: GesNetworkEventKind, route: number, payload: Uint8Array, counter: Counter, code: string, detail: string, byPeer: boolean, transferId = -1): boolean {
        return this.reserveEvent(kind, route, payload.length === 0 ? emptyBytes : payload.slice(), counter, code, detail, byPeer, transferId);
    }

    // Reports the progress of a transfer; it replaces the newest event when that reports the same transfer.
    private addProgress(route: number, id: number, bytes: number, total: number): boolean {
        if (this.events.length > this.eventHead) {
            const last = this.events[this.events.length - 1]!;
            if (last.kind === "transferProgress" && last.route === route && last.transferId === id) {
                last.bytes = bytes;
                last.total = total;
                return true;
            }
        }
        return this.reserveEvent("transferProgress", route, emptyBytes, "none", "", "", false, id, bytes, total) || this.fail(GesNetworkCodes.queueFull);
    }

    // Closes the connection with an error found in received data and returns false.
    private fail(code: string, detail = ""): boolean {
        this.closeLocal(code, detail, true);
        return false;
    }

    // ---- Receiving ----

    /**
     * Passes received bytes to the connection at a time: one packet on a message transport, any part of the byte
     * stream on a stream transport. A link holds the bytes while {@link canReceive} is false; bytes that arrive then
     * close the connection with `network.rateExceeded`.
     */
    receive(data: Uint8Array, now: number): void {
        this.advance(now);
        if (this._state === "closed" || this.detached) return;
        if (this.frameUnits < microsecondsPerSecond && data.length > 0) {
            this.fail(GesNetworkCodes.rateExceeded);
            return;
        }
        if (this.transport !== "stream") {
            this.receivePacket(data);
            return;
        }
        const cursor = { position: 0, value: 0 };
        while (data.length > 0 && !this.isClosed()) {
            if (this.streamLength === 0) {
                cursor.position = 0;
                const result = Wire.readVarint(data, cursor);
                if (result > 0 && !this.checkStreamLength(cursor.value)) return;
                if (result < 0) {
                    this.fail(GesNetworkCodes.malformed);
                    return;
                }
                if (result > 0 && data.length - cursor.position >= cursor.value) {
                    const end = cursor.position + cursor.value;
                    this.receivePacket(data.subarray(cursor.position, end));
                    data = data.subarray(end);
                    continue;
                }
                // The prefix or the packet is incomplete: keep the bytes, which are at most a prefix and a packet.
                if (this.stream.length === 0) this.stream = new Uint8Array(this.maxPacketBytes + 5);
                this.stream.set(data);
                this.streamLength = data.length;
                return;
            }
            cursor.position = 0;
            let prefix = Wire.readVarint(this.stream.subarray(0, this.streamLength), cursor);
            if (prefix === 0) {
                this.stream[this.streamLength++] = data[0]!;
                data = data.subarray(1);
                cursor.position = 0;
                prefix = Wire.readVarint(this.stream.subarray(0, this.streamLength), cursor);
                if (prefix < 0) {
                    this.fail(GesNetworkCodes.malformed);
                    return;
                }
                if (prefix === 0 || !this.checkStreamLength(cursor.value)) continue;
            }
            const buffered = cursor.position;
            const packetLength = cursor.value;
            const end = buffered + packetLength;
            const take = Math.min(end - this.streamLength, data.length);
            this.stream.set(data.subarray(0, take), this.streamLength);
            this.streamLength += take;
            data = data.subarray(take);
            if (this.streamLength < end) return;
            this.streamLength = 0;
            this.receivePacket(this.stream.subarray(buffered, end));
        }
    }

    private checkStreamLength(length: number): boolean {
        if (length === 0) this.fail(GesNetworkCodes.malformed);
        else if (length > this.maxPacketBytes) this.fail(GesNetworkCodes.packetTooLarge);
        else return true;
        return false;
    }

    private receivePacket(packet: Uint8Array): void {
        if (packet.length === 0) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        if (packet.length > this.maxPacketBytes) {
            this.fail(GesNetworkCodes.packetTooLarge);
            return;
        }
        this.lastReceive = this._now;
        this.packetFrames = 0;
        const type = packet[0];
        if (type === Wire.packetClose) this.receiveClose(packet);
        else if (type === Wire.packetRetry && this.awaitsWelcome && this.helloSent) this.receiveRetry(packet);
        else if (type === Wire.packetWelcome && this.awaitsWelcome && this.helloSent) this.acceptWelcome(packet, 1);
        else if (type === Wire.packetData && this._state === "connected") this.receiveData(packet);
        else this.fail(GesNetworkCodes.malformed);
    }

    // A retry asks a hello without a key to come again sealed with the server's key. This client has no GES encryption,
    // so a valid retry closes the connection with network.insecure (specs/Network.md#security).
    private receiveRetry(packet: Uint8Array): void {
        const cursor = { position: 1, value: 0 };
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value > Wire.maximumCookieBytes || packet.length - cursor.position < cursor.value) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        const cookieLength = cursor.value;
        cursor.position += cookieLength;
        if (Wire.readVarint(packet, cursor) !== 1 || (cursor.value !== 0 && cursor.value !== 32) || packet.length - cursor.position !== cursor.value || (cookieLength === 0 && cursor.value === 0)) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        // One retry answers a hello that is not sealed, with a key and without a cookie.
        if (cookieLength !== 0 || cursor.value === 0) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        this.fail(GesNetworkCodes.insecure, "The client has no GES encryption.");
    }

    // Reads the welcome fields from the position to the end and connects.
    private acceptWelcome(packet: Uint8Array, position: number): void {
        const cursor = { position, value: 0 };
        if (!this.readVersion(packet, cursor)) return;
        const limit = this.readPacketLimit(packet, cursor);
        if (limit < 0) return;
        const baseline = this.readBaselineLimit(packet, cursor);
        if (baseline < 0 || !this.readTransferLimits(packet, cursor)) return;
        // The resume field of a server with a resume window: a new session's key (1), or a resumed session's key and the
        // server's received counts (2), which answer only a hello that presented a key (specs/Network.md#resuming).
        const start = cursor.position + 1;
        const field = start <= packet.length;
        const resume = field ? packet[start - 1]! : 0;
        if (field && ((resume !== 1 && resume !== 2) || packet.length - start !== (resume === 2 ? 32 : 16) || (resume === 2 && !this.helloResumes))) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        this.peerPacketLimit = limit;
        this.baselineLimit = Math.min(this.maxBaseline, baseline);
        this.resumeKey = field ? packet.slice(start, start + 16) : undefined;
        this.lastResumed = resume === 2;
        // A reconnected client continues a resumed session, or starts a new one: what the previous one queued, numbered
        // and cached is gone.
        const renewed = this._state === "suspended";
        if (this.lastResumed) {
            if (!this.resumeSession(Number(Wire.readUInt64(packet, start + 16)), Number(Wire.readUInt64(packet, start + 24)))) return;
        } else if (renewed) this.resetSession();
        this._state = "connected";
        this.addEvent("connected", -1, emptyBytes, "none", "", "", false);
        if (this.lastResumed) {
            // The first data packet commits the resumption on the server; it leaves at once.
            this.ackDue = true;
            this.ackDeadline = this._now;
            return;
        }
        if (renewed) this.reportReset();
        this.stores.startStaticSubscriptions();
        if (renewed && this._state === "connected" && !this.stores.resubscribe()) this.fail(GesNetworkCodes.queueFull);
    }

    private readVersion(packet: Uint8Array, cursor: { position: number; value: number }): boolean {
        if (Wire.readVarint(packet, cursor) !== 1) this.fail(GesNetworkCodes.malformed);
        else if (cursor.value !== Wire.version) this.fail(GesNetworkCodes.protocolMismatch);
        else return true;
        return false;
    }

    private readPacketLimit(packet: Uint8Array, cursor: { position: number; value: number }): number {
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value < Wire.minimumPacketBytes || cursor.value > Wire.maximumPacketBytes) {
            this.fail(GesNetworkCodes.malformed);
            return -1;
        }
        return cursor.value;
    }

    private readBaselineLimit(packet: Uint8Array, cursor: { position: number; value: number }): number {
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value > Wire.maximumBaselineBytes) {
            this.fail(GesNetworkCodes.malformed);
            return -1;
        }
        return cursor.value;
    }

    // Reads the peer's transfer limit and the mask of the compressions it accepts; unknown compressions are malformed.
    private readTransferLimits(packet: Uint8Array, cursor: { position: number; value: number }): boolean {
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value > Wire.maximumTransferBytes) {
            this.fail(GesNetworkCodes.malformed);
            return false;
        }
        const limit = cursor.value;
        if (Wire.readVarint(packet, cursor) !== 1 || (cursor.value & ~Wire.compressionMaskDeflate) !== 0) {
            this.fail(GesNetworkCodes.malformed);
            return false;
        }
        this.peerTransferLimit = limit;
        this.peerDeflate = (cursor.value & Wire.compressionMaskDeflate) !== 0;
        return true;
    }

    private receiveClose(packet: Uint8Array): void {
        const cursor = { position: 1, value: 0 };
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value < 1 || cursor.value > Wire.maximumCodeBytes || packet.length - cursor.position < cursor.value) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        const code = packet.subarray(cursor.position, cursor.position + cursor.value);
        cursor.position += code.length;
        for (const character of code) {
            if (character < 0x21 || character > 0x7e) {
                this.fail(GesNetworkCodes.malformed);
                return;
            }
        }
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value > Wire.maximumDetailBytes || packet.length - cursor.position !== cursor.value) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        const detail = packet.subarray(cursor.position);
        if (!Wire.isValidUtf8(detail)) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        const text = ascii(code);
        if (this.suspends(text)) {
            this.suspend(text, Wire.fromUtf8(detail), true);
            return;
        }
        this.endSession();
        this.closePending = false;
        this.addEvent("closed", -1, emptyBytes, "none", text, Wire.fromUtf8(detail), true);
    }

    private receiveData(packet: Uint8Array): void {
        if (packet.length < 4 || (packet[1]! & ~3) !== 0 || Wire.readUInt16(packet, 2) !== (this.receivedCount & 0xffff)) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        const cursor = { position: 4, value: 0 };
        if ((packet[1]! & 1) !== 0) {
            if (packet.length - cursor.position < 6 || !this.acknowledge(Wire.readUInt16(packet, cursor.position))) {
                this.fail(GesNetworkCodes.malformed);
                return;
            }
            // Progress the acknowledgement reports may exceed the pending events.
            if (this.isClosed()) return;
            cursor.position += 6;
        }
        // A packet with frames asks for acknowledgement.
        const asks = (packet[1]! & 2) !== 0;
        if (!asks && cursor.position < packet.length) {
            this.fail(GesNetworkCodes.malformed);
            return;
        }
        this.receivedCount++;
        while (cursor.position < packet.length) {
            if (!this.receiveFrame(packet, cursor)) return;
        }
        if (asks && !this.ackDue) {
            this.ackDue = true;
            this.ackDeadline = this._now + this.ackDelay;
        }
    }

    // Applies an acknowledgement; false when it names a sequence not sent or older than the previous one.
    private acknowledge(sequence: number): boolean {
        if (this.sentCount === 0) return false;
        const start = Math.max(this.ackedIndex, 0);
        const index = start + ((sequence - (start & 0xffff)) & 0xffff);
        if (index >= this.sentCount) return false;
        if (index <= this.ackedIndex) return true;
        if (this.sentCount - index <= sendTimeWindow && this.sendAsks[index % sendTimeWindow]) {
            const sample = this._now - this.sendTimes[index % sendTimeWindow]!;
            this._roundTrip = this._roundTrip < 0 ? sample : this._roundTrip + Math.trunc((sample - this._roundTrip) / 8);
        }
        this.ackedIndex = index;
        this.confirmWritten(index);
        this.sendReliable.release(index);
        this.sendBulk.release(index);
        while (this.cancelsSent > 0 && this.cancels[0]!.packet <= index) {
            this.cancels.shift();
            this.cancelsSent--;
        }
        return true;
    }

    // Reads one frame; false when it closed the connection.
    private receiveFrame(packet: Uint8Array, cursor: { position: number; value: number }): boolean {
        if (this.packetFrames >= this.framesPerSecond) return this.fail(GesNetworkCodes.rateExceeded);
        this.packetFrames++;
        this.frameUnits -= microsecondsPerSecond;
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value > this.channelCount) return this.fail(GesNetworkCodes.malformed);
        const channel = cursor.value;
        if (channel === 0) {
            // Control frames: a stream or message transport carries only cancels and ticks.
            if (cursor.position === packet.length) return this.fail(GesNetworkCodes.malformed);
            const kind = packet[cursor.position++];
            if (kind === Wire.controlTick) return this.receiveTick(packet, cursor);
            if (kind !== Wire.controlCancel) return this.fail(GesNetworkCodes.malformed);
            return this.receiveCancel(packet, cursor);
        }
        const route = channel - 1;
        if (this.localSends[route]) return this.fail(GesNetworkCodes.unexpectedRoute);
        if (packet.length - cursor.position < 2) return this.fail(GesNetworkCodes.malformed);
        const id = Wire.readUInt16(packet, cursor.position);
        cursor.position += 2;
        if (Wire.readVarint(packet, cursor) !== 1) return this.fail(GesNetworkCodes.malformed);
        const offset = cursor.value;
        if (Wire.readVarint(packet, cursor) !== 1) return this.fail(GesNetworkCodes.malformed);
        const total = cursor.value;
        const bulk = this.classes[route] === "bulk";
        if (total > this.messageLimit(route)) return this.fail(GesNetworkCodes.messageTooLarge);
        if (Wire.readVarint(packet, cursor) !== 1 || packet.length - cursor.position < cursor.value) return this.fail(GesNetworkCodes.malformed);
        const length = cursor.value;
        const chunk = packet.subarray(cursor.position, cursor.position + length);
        cursor.position += length;
        if ((length === 0 && total !== 0) || offset + length > total) return this.fail(GesNetworkCodes.malformed);
        const assembly = this.classes[route] === "reliable" ? this.receiveReliable : bulk ? this.receiveBulk : this.receiveLatest[route]!;
        if (offset === 0) {
            if (assembly.active || id !== assembly.nextId) return this.fail(GesNetworkCodes.malformed);
            assembly.nextId = (assembly.nextId + 1) & 0xffff;
            if (length === total) {
                if (bulk && !this.addProgress(route, id, total, total)) return false;
                return this.deliver(route, id, chunk);
            }
            assembly.start(channel, id, total);
        } else if (!assembly.active || assembly.channel !== channel || assembly.id !== id || assembly.total !== total || assembly.received !== offset) {
            return this.fail(GesNetworkCodes.malformed);
        }
        if (bulk) {
            this.pendingBulk += length;
            if (this.pendingBulk > this.maxPendingBulk) return this.fail(GesNetworkCodes.queueFull);
        } else {
            this.pending += length;
            if (this.pending > this.maxPending) return this.fail(GesNetworkCodes.queueFull);
        }
        assembly.append(chunk);
        if (bulk && !this.addProgress(route, id, assembly.received, total)) return false;
        if (assembly.received !== total) return true;
        assembly.active = false;
        // The message's bytes are pending already; the event counts them again.
        if (bulk) this.pendingBulk -= total;
        else this.pending -= total;
        return this.deliver(route, id, assembly.message);
    }

    // Reports a complete message; a topic message becomes its state's full record. False when it closed the connection.
    private deliver(route: number, id: number, message: Uint8Array): boolean {
        if (this.classes[route] === "reliable") this.receivedReliableCount++;
        if (route >= this.routeCount) return this.stores.receive(route - this.routeCount, message);
        if (this.classes[route] === "bulk") {
            this.receivedTransferCount++;
            return this.deliverTransfer(route, id, message);
        }
        const topic = this.topics[route];
        if (topic !== undefined) {
            if (message.length === 0) return this.fail(GesNetworkCodes.malformed);
            const latest = this.classes[route] === "latest";
            // The mode byte: the distance to the delta's base, and on a latest topic whether the state is a tick member.
            const member = (message[0]! & Wire.tickMember) !== 0;
            const distance = message[0]! & ~Wire.tickMember;
            if ((member && !latest) || distance > Topic.maximumStates) return this.fail(GesNetworkCodes.malformed);
            let number: number;
            if (latest) number = id;
            else {
                number = topic.next;
                topic.next = (topic.next + 1) & 0xffff;
            }
            let rest = message.subarray(1);
            if (distance !== 0) {
                const baseline = topic.find((number - distance) & 0xffff);
                if (baseline === undefined) return this.fail(GesNetworkCodes.malformed);
                try {
                    const decoded = GesSchemaDelta.decode(topic.schema, rest, baseline, topic.scratch);
                    if (decoded.deltaByteCount !== rest.length) return this.fail(GesNetworkCodes.malformed);
                    rest = topic.scratch.subarray(0, decoded.byteCount);
                } catch (error) {
                    if (!(error instanceof GesWireError)) throw error;
                    return this.fail(GesNetworkCodes.malformed);
                }
            }
            topic.add(rest, this.baselineLimit, number);
            if (member) return this.holdMember(route, number, rest);
            if (latest) {
                this.releaseHeld(route, number);
                this.reported[route] = true;
                this.reportedNumbers[route] = number;
                if (!this.addEvent("message", route, rest, "pending", "", "", false)) return this.fail(GesNetworkCodes.queueFull);
                return this.completeTick();
            }
            message = rest;
        }
        return this.addEvent("message", route, message, "pending", "", "", false) || this.fail(GesNetworkCodes.queueFull);
    }

    // The largest message of a received route: on a bulk route a transfer's header and data.
    private messageLimit(route: number): number {
        return this.classes[route] === "bulk" ? this.transferLimit(route) + Wire.transferHeaderBytes : this.maxBytes[route]!;
    }

    // ---- Transmitting ----

    /**
     * Writes the next due packet into the buffer and returns its length, 0 when none is due. The buffer holds at least
     * 1200 bytes; on a stream transport the packet carries its length prefix and needs up to 3 more bytes. Call it
     * until it returns 0.
     */
    transmit(buffer: Uint8Array): number {
        if (buffer.length < Wire.minimumPacketBytes) throw new GesApiError("The buffer holds at least 1200 bytes.");
        // A stream packet is written behind room for the longest prefix of a 65535-byte packet and then moved.
        const prefix = this.transport === "stream" ? 3 : 0;
        const packet = buffer.subarray(prefix);
        let length: number;
        if (this.closePending) {
            length = this.writeClose(packet);
            this.closePending = false;
        } else if (this._state === "closed" || this.detached) {
            return 0;
        } else if (!this.helloSent) {
            length = this.writeHello(packet);
            this.helloSent = true;
        } else if (this._state === "connected") {
            this.stores.serveDeferred();
            if (this._state !== "connected") return this.transmit(buffer);
            const limit = Math.min(this.sendPacketLimit, packet.length);
            length = this.writeData(packet, limit);
            if (length === 0) return 0;
        } else {
            return 0;
        }
        this.lastSend = this._now;
        if (prefix === 0) return length;
        const size = Wire.varintSize(length);
        buffer.copyWithin(size, prefix, prefix + length);
        Wire.writeVarint(buffer, 0, length);
        return size + length;
    }

    private writeHello(packet: Uint8Array): number {
        packet[0] = Wire.packetHello;
        Wire.writeUInt32(packet, 1, Wire.magic);
        let position = Wire.writeVarint(packet, 5, Wire.version);
        Wire.writeUInt64(packet, position, this.network.hash);
        position = Wire.writeVarint(packet, position + 8, this.routeCount);
        for (let index = 0; index < this.routeCount; index++) {
            Wire.writeUInt64(packet, position, this.network.roots[index]!.bindingHash);
            position += 8;
        }
        position = Wire.writeVarint(packet, position, this.maxPacketBytes);
        position = Wire.writeVarint(packet, position, this.maxBaseline);
        position = this.writeTransferLimits(packet, position);
        // No cookie, and the plain security with the token. A reconnect attempt that resumes presents the resume key and
        // the received counts after the token (security 3), unless that hello would exceed the smallest packet limit
        // (specs/Network.md#resuming).
        position = Wire.writeVarint(packet, position, 0);
        const token = this.token.length;
        const key = this.resumeKey;
        this.helloResumes =
            this.resumeAttempts && key !== undefined && this._state === "suspended" && position + 1 + Wire.varintSize(token + 32) + token + 32 <= Math.min(packet.length, Wire.minimumPacketBytes);
        packet[position++] = this.helloResumes ? 3 : 0;
        position = Wire.writeVarint(packet, position, token);
        packet.set(this.token, position);
        position += token;
        if (!this.helloResumes) return position;
        packet.set(key!, position);
        Wire.writeUInt64(packet, position + 16, BigInt(this.receivedReliableCount));
        Wire.writeUInt64(packet, position + 24, BigInt(this.receivedTransferCount));
        return position + 32;
    }

    private writeTransferLimits(packet: Uint8Array, position: number): number {
        position = Wire.writeVarint(packet, position, this.maxTransfer);
        return Wire.writeVarint(packet, position, this.deflate ? Wire.compressionMaskDeflate : 0);
    }

    private writeClose(packet: Uint8Array): number {
        packet[0] = Wire.packetClose;
        let position = Wire.writeVarint(packet, 1, this.closeCode.length);
        for (let index = 0; index < this.closeCode.length; index++) packet[position++] = this.closeCode.charCodeAt(index);
        position = Wire.writeVarint(packet, position, this.closeDetail.length);
        packet.set(this.closeDetail, position);
        return position + this.closeDetail.length;
    }

    // Writes a data packet when frames, an acknowledgement or the keepalive are due; 0 otherwise.
    private writeData(packet: Uint8Array, limit: number): number {
        const frames = this.hasPendingFrames() && (this.budget === 0 || this.budgetUnits >= 0);
        const keepalive = this.keepalive !== 0 && this._now - this.lastSend >= this.keepalive;
        if (!frames && !(this.ackDue && this._now >= this.ackDeadline) && !keepalive) return 0;
        packet[0] = Wire.packetData;
        packet[1] = 0;
        Wire.writeUInt16(packet, 2, this.sentCount & 0xffff);
        let position = 4;
        if (this.receivedCount > 0) {
            packet[1] = 1;
            Wire.writeUInt16(packet, position, (this.receivedCount - 1) & 0xffff);
            const earlier = Math.min(32, this.receivedCount - 1);
            Wire.writeUInt32(packet, position + 2, 2 ** earlier - 1);
            position += 6;
        }
        const start = position;
        if (frames) {
            position = this.writeCancels(packet, position, limit);
            position = this.writeQueue(this.sendReliable, false, packet, position, limit);
            for (let route = 0; route < this.routeCount; route++) {
                const slot = this.sendLatest[route];
                if (slot !== undefined) position = this.writeLatest(route, slot, packet, position, limit);
            }
            position = this.writeTickFrame(packet, position, limit);
            position = this.writeQueue(this.sendBulk, true, packet, position, limit);
        }
        // Frames and keepalives ask for acknowledgement; a packet that only acknowledges does not.
        const asks = position > start || keepalive;
        if (asks) packet[1]! |= 2;
        this.sendTimes[this.sentCount % sendTimeWindow] = this._now;
        this.sendAsks[this.sentCount % sendTimeWindow] = asks;
        this.bulkMarks[this.sentCount % sendTimeWindow] = this.bulkWritten;
        this.sentCount++;
        this.ackDue = false;
        if (position > start && this.budget > 0) this.budgetUnits -= position * microsecondsPerSecond;
        return position;
    }

    // Writes fragments of reliable or bulk messages until the packet is full or every message is written. A written
    // message stays in the queue until the peer acknowledges this packet (specs/Network.md#retention).
    private writeQueue(queue: SendQueue, bulk: boolean, packet: Uint8Array, position: number, limit: number): number {
        while (queue.hasUnwritten) {
            const index = queue.written;
            if (queue.preassigned && queue.isCancelled(index)) {
                // A cancelled transfer tells the peer in queue order and waits for the acknowledgement; one the peer
                // refused needs no cancel and leaves once the messages before it have left.
                const code = queue.code(index);
                if (code.length === 0) {
                    queue.markWritten(-1);
                    queue.release(this.ackedIndex);
                    continue;
                }
                if (limit - position < cancelFrameSize(queue.currentRoute, code)) break;
                position = writeCancelFrame(packet, position, queue.currentRoute, queue.entryId(index), code);
                queue.markWritten(this.sentCount);
                continue;
            }
            const message = queue.current;
            const id = queue.preassigned ? queue.entryId(index) : queue.started ? queue.id : bulk ? this.nextBulkId : this.nextReliableId;
            const written = writeFrame(packet, position, limit, queue.currentRoute + 1, id, queue.offset, message);
            if (written === undefined) break;
            position = written[0];
            const chunk = written[1];
            if (!queue.started) {
                queue.started = true;
                if (queue.preassigned) {
                    queue.id = id;
                    this.noteTransferStarted(queue.currentRoute, id, message.length);
                } else {
                    queue.id = this.nextReliableId;
                    this.nextReliableId = (this.nextReliableId + 1) & 0xffff;
                }
            }
            if (queue.preassigned) this.bulkWritten += chunk;
            queue.offset += chunk;
            if (queue.offset < message.length) break;
            this.topics[queue.currentRoute]?.markSent(this.sentCount);
            queue.markWritten(this.sentCount);
        }
        return position;
    }

    // Writes fragments of a latest route's current message and of the newer one that then takes its place. A topic
    // state is encoded when its first fragment is written and numbered only when that fragment fits.
    private writeLatest(route: number, slot: LatestSlot, packet: Uint8Array, position: number, limit: number): number {
        const topic = this.topics[route];
        while (slot.hasCurrent && !this.barred(slot)) {
            let message = slot.current;
            if (topic !== undefined) {
                if (!slot.started) topic.message = topic.scratch.slice(0, this.encodeState(topic, message, slot.nextId, slot.currentMember));
                message = topic.message;
            }
            const id = slot.started ? slot.id : slot.nextId;
            const written = writeFrame(packet, position, limit, route + 1, id, slot.offset, message);
            if (written === undefined) break;
            position = written[0];
            if (!slot.started) {
                slot.started = true;
                slot.id = slot.nextId;
                slot.nextId = (slot.nextId + 1) & 0xffff;
                topic?.add(slot.current, this.baselineLimit, slot.id);
            }
            slot.offset += written[1];
            if (slot.offset < message.length) break;
            topic?.markSent(this.sentCount);
            if (slot.currentMember) this.completeMember(route, slot.id);
            slot.complete();
        }
        return position;
    }

    // ---- Transfers ----

    // The pending limit of bulk bytes: a transfer being received and a delivered one.
    private get maxPendingBulk(): number {
        return 2 * (this.maxTransfer + Wire.transferHeaderBytes);
    }

    // The largest data of a transfer on a bulk route: the route's root limit and the transfer limit.
    private transferLimit(route: number): number {
        return Math.min(this.maxBytes[route]!, this.maxTransfer);
    }

    /**
     * Cancels a queued transfer of a bulk route this side sends, with a code of 1 to 64 characters from `!` to `~`
     * (`network.transferCancelled` by default). Returns false when the transfer is no longer queued or the connection
     * is not connected; fails with a GesApiError for another route or an invalid code.
     */
    cancel(route: number, transferId: number, code: string = GesNetworkCodes.transferCancelled): boolean {
        if (!this.isRoute(route) || !this.localSends[route] || this.classes[route] !== "bulk") throw new GesApiError("The route is no bulk route this side sends.");
        if (!isValidCode(code)) throw new GesApiError("A code holds 1 to 64 characters from '!' to '~'.");
        if (!this.live || !Number.isInteger(transferId) || transferId < 0 || transferId > 0xffff) return false;
        const index = this.sendBulk.findTransfer(route, transferId);
        if (index < this.sendBulk.written) return false;
        this.cancelAt(route, transferId, index, code);
        return true;
    }

    private cancelAt(route: number, transferId: number, index: number, code: string): void {
        // The started transfer is the first one not yet written; its written bytes are no longer reported. The cancel
        // frame is written when the placeholder is next to be written.
        if (index === this.sendBulk.written && this.sendBulk.started && this.written.length > 0) this.written[this.written.length - 1]!.cancelled = true;
        this.sendBulk.cancel(index, code);
        if (!this.addEvent("transferCancelled", route, emptyBytes, "none", code, "", false, transferId)) this.fail(GesNetworkCodes.queueFull);
    }

    private sendTransfer(route: number, data: Uint8Array): GesNetworkSendStatus {
        const limit = Math.min(this.transferLimit(route), this.peerTransferLimit);
        if (data.length > limit) return "messageTooLarge";
        if (this.sendBulk.count >= maximumStarted || this.sendBulk.bytes + data.length > Math.min(this.maxTransfer, this.peerTransferLimit)) return "queueFull";
        this.queueTransfer(route, data);
        return "queued";
    }

    /** @internal Passes a transfer a client end kept before the handshake; one beyond the peer's limit is cancelled at once. */
    passTransfer(route: number, data: Uint8Array): void {
        if (this._state !== "connected") return;
        if (data.length <= this.peerTransferLimit) {
            this.queueTransfer(route, data);
            return;
        }
        this.queueTransfer(route, emptyBytes);
        const index = this.sendBulk.findTransfer(route, this._lastTransferId);
        this.cancelAt(route, this._lastTransferId, index, GesNetworkCodes.transferTooLarge);
    }

    private queueTransfer(route: number, data: Uint8Array): void {
        const id = this.nextBulkId;
        this.nextBulkId = (this.nextBulkId + 1) & 0xffff;
        if (this.nextBulkId === 0) this.bulkIdsWrapped = true;
        const header = 1 + Wire.varintSize(data.length) + Wire.hashBytes;
        const message = new Uint8Array(header + data.length);
        let length = -1;
        if (this.deflate && this.peerDeflate && data.length > 0) {
            this.deflater ??= new GesNetworkDeflater();
            length = this.deflater.compress(data, message.subarray(header, header + data.length - 1));
        }
        if (length >= 0) message[0] = Wire.compressionDeflate;
        else {
            message[0] = Wire.compressionNone;
            message.set(data, header);
        }
        const position = Wire.writeVarint(message, 1, data.length);
        sha256(data, message.subarray(position, position + Wire.hashBytes));
        this.sendBulk.enqueue(route, length >= 0 ? message.subarray(0, header + length) : message, -1, id);
        this.peerCancelled[id >>> 5]! &= ~(1 << (id & 31));
        this._lastTransferId = id;
    }

    // Queues a cancel frame for the peer; false when it closed the connection because too many are pending.
    private queueCancel(route: number, id: number, code: string): boolean {
        if (this.cancels.length >= maximumCancels) return this.fail(GesNetworkCodes.queueFull);
        this.cancels.push({ route, id, code, packet: 0 });
        return true;
    }

    private writeCancels(packet: Uint8Array, position: number, limit: number): number {
        while (this.cancelsSent < this.cancels.length) {
            const cancel = this.cancels[this.cancelsSent]!;
            if (limit - position < cancelFrameSize(cancel.route, cancel.code)) break;
            position = writeCancelFrame(packet, position, cancel.route, cancel.id, cancel.code);
            cancel.packet = this.sentCount;
            this.cancelsSent++;
        }
        return position;
    }

    private receiveCancel(packet: Uint8Array, cursor: { position: number; value: number }): boolean {
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value === 0 || cursor.value > this.routeCount || packet.length - cursor.position < 2)
            return this.fail(GesNetworkCodes.malformed);
        const channel = cursor.value;
        const route = channel - 1;
        const id = Wire.readUInt16(packet, cursor.position);
        cursor.position += 2;
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value < 1 || cursor.value > Wire.maximumCodeBytes || packet.length - cursor.position < cursor.value)
            return this.fail(GesNetworkCodes.malformed);
        const codeBytes = packet.subarray(cursor.position, cursor.position + cursor.value);
        cursor.position += codeBytes.length;
        for (const value of codeBytes) if (value < 0x21 || value > 0x7e) return this.fail(GesNetworkCodes.malformed);
        const code = ascii(codeBytes);
        if (this.classes[route] !== "bulk") return this.fail(GesNetworkCodes.malformed);
        if (this.localSends[route]) {
            // The receiver refused a transfer of ours: stop sending it and report it once. An id this side never gave a
            // transfer names none.
            if (!this.bulkIdsWrapped && id >= this.nextBulkId) return this.fail(GesNetworkCodes.malformed);
            const index = this.sendBulk.findTransfer(route, id);
            if (index >= 0) this.sendBulk.cancel(index, "");
            if (this.isPeerCancelled(id)) return true;
            this.peerCancelled[id >>> 5]! |= 1 << (id & 31);
            return this.addCancelled(route, id, code);
        }
        const assembly = this.receiveBulk;
        if (assembly.active && assembly.id === id && assembly.channel === channel) {
            assembly.active = false;
            this.pendingBulk -= assembly.received;
        } else if (!assembly.active && id === assembly.nextId) {
            assembly.nextId = (assembly.nextId + 1) & 0xffff;
        } else {
            return this.fail(GesNetworkCodes.malformed);
        }
        this.receivedTransferCount++;
        return this.addCancelled(route, id, code);
    }

    private isPeerCancelled(id: number): boolean {
        return (this.peerCancelled[id >>> 5]! & (1 << (id & 31))) !== 0;
    }

    private addCancelled(route: number, id: number, code: string): boolean {
        return this.addEvent("transferCancelled", route, emptyBytes, "none", code, "", true, id) || this.fail(GesNetworkCodes.queueFull);
    }

    // Checks a received transfer and reports its data as a message; a transfer that fails a check is cancelled.
    private deliverTransfer(route: number, id: number, message: Uint8Array): boolean {
        const code = GesNetworkCodes.transferCorrupt;
        const compression = message.length === 0 ? 0xff : message[0]!;
        const cursor = { position: 1, value: 0 };
        if (message.length === 0 || Wire.readVarint(message, cursor, 10) !== 1) return this.refuseTransfer(route, id, code);
        const size = cursor.value;
        if (size > this.transferLimit(route)) return this.refuseTransfer(route, id, GesNetworkCodes.transferTooLarge);
        if (compression > Wire.compressionDeflate || (compression === Wire.compressionDeflate && !this.deflate)) return this.refuseTransfer(route, id, code);
        if (message.length - cursor.position < Wire.hashBytes) return this.refuseTransfer(route, id, code);
        const hash = message.subarray(cursor.position, cursor.position + Wire.hashBytes);
        const data = message.subarray(cursor.position + Wire.hashBytes);
        if (compression === Wire.compressionNone ? data.length !== size : data.length >= size) return this.refuseTransfer(route, id, code);
        const target = new Uint8Array(size);
        if (!this.reserveEvent("message", route, target, "bulk", "", "", false, id)) return this.fail(GesNetworkCodes.queueFull);
        if (compression === Wire.compressionNone) target.set(data);
        else {
            this.inflater ??= new GesNetworkInflater();
            if (!this.inflater.inflate(data, target)) return this.dropEvent(size) && this.refuseTransfer(route, id, code);
        }
        sha256(target, this.hash);
        return equalBytes(hash, this.hash) || (this.dropEvent(size) && this.refuseTransfer(route, id, code));
    }

    // Removes the newest event, a delivered transfer whose data failed a check.
    private dropEvent(length: number): boolean {
        this.events.pop();
        this.pendingBulk -= length;
        return true;
    }

    private refuseTransfer(route: number, id: number, code: string): boolean {
        if (!this.addEvent("transferCancelled", route, emptyBytes, "none", code, "", false, id)) return this.fail(GesNetworkCodes.queueFull);
        return this.queueCancel(route, id, code);
    }

    private noteTransferStarted(route: number, id: number, length: number): void {
        if (this.written.length === maximumWrittenTransfers) this.written.shift();
        this.written.push({ route, id, start: this.bulkWritten, total: length, reported: 0, cancelled: false });
    }

    // Reports the progress of the written transfers the peer confirmed up to the written count of the packet.
    private confirmWritten(index: number): void {
        if (this.sentCount - index > sendTimeWindow) return;
        const confirmed = this.bulkMarks[index % sendTimeWindow]!;
        while (this.written.length > 0) {
            const transfer = this.written[0]!;
            if (transfer.cancelled || this.isPeerCancelled(transfer.id)) {
                this.written.shift();
                continue;
            }
            const bytes = Math.min(confirmed - transfer.start, transfer.total);
            if (bytes <= transfer.reported) return;
            if (!this.addProgress(transfer.route, transfer.id, bytes, transfer.total)) return;
            transfer.reported = bytes;
            if (bytes < transfer.total) return;
            this.written.shift();
        }
    }

    // ---- Ticks ----

    /** Opens a tick: the latest topic states published or included until {@link endTick} reach the peer together. */
    beginTick(): void {
        if (this.tickOpen) throw new GesApiError("A tick is open already.", "invalidOperation");
        this.tickOpen = true;
        // A closed tick that still waits is replaced by the new one: its published members become latest states.
        if (this.tickWaiting) this.releaseStage();
        this.tickWaiting = false;
    }

    /** Includes the last published state of a latest topic in the open tick. */
    include(route: number): void {
        if (!this.tickOpen) throw new GesApiError("No tick is open.", "invalidOperation");
        if (!this.isLocalLatestTopic(route)) throw new GesApiError("The route is no latest topic this side publishes.");
        if (this.lastRecords[route] === undefined) throw new GesApiError("The topic has no published state.", "invalidOperation");
        if (this.stageKinds[route] !== stageNone) return;
        this.stageKinds[route] = stageIncluded;
        this.stageCount++;
    }

    /** Closes the open tick; it is sent once the tick before it is. */
    endTick(): GesNetworkSendStatus {
        if (!this.tickOpen) throw new GesApiError("No tick is open.", "invalidOperation");
        this.tickOpen = false;
        if (!this.live) {
            this.clearStage();
            return "notConnected";
        }
        if (this.stageCount === 0) return "queued";
        this.tickWaiting = true;
        if (!this.tickSending) this.startTick();
        return "queued";
    }

    private stageState(route: number, payload: Uint8Array): void {
        this.stageRecords[route] = payload.slice();
        if (this.stageKinds[route] === stageNone) this.stageCount++;
        this.stageKinds[route] = stagePublished;
    }

    private releaseStage(): void {
        for (let route = 0; route < this.routeCount; route++) {
            if (this.stageKinds[route] === stagePublished) this.sendLatest[route]!.set(this.stageRecords[route]!, false, this.storeBarrier);
        }
        this.clearStage();
    }

    private clearStage(): void {
        this.stageKinds.fill(stageNone);
        this.stageCount = 0;
    }

    private startTick(): void {
        this.tickWaiting = false;
        this.tickSending = true;
        this.tickFrameDue = false;
        this.tickPending = 0;
        this.tickMembers.fill(false);
        this.tickUnsent.fill(false);
        let members = 0;
        for (let route = 0; route < this.routeCount; route++) {
            const kind = this.stageKinds[route];
            if (kind === stageNone) continue;
            this.stageKinds[route] = stageNone;
            const slot = this.sendLatest[route]!;
            members++;
            this.tickMembers[route] = true;
            // An included member names the topic's newest state when the receiver holds it: the newest completely sent
            // one, with no newer state waiting.
            if (kind === stageIncluded && slot.hasSent && !slot.hasWaiting && !slot.hasCurrent) {
                this.tickNames[route] = slot.id;
                continue;
            }
            slot.set(kind === stagePublished ? this.stageRecords[route]! : this.lastRecords[route]!, true, this.storeBarrier);
            this.tickUnsent[route] = true;
            this.tickPending++;
        }
        this.stageCount = 0;
        if (members === 0) this.tickSending = false;
        else this.tickFrameDue = this.tickPending === 0;
    }

    private completeMember(route: number, number: number): void {
        if (!this.tickSending || !this.tickUnsent[route]) return;
        this.tickUnsent[route] = false;
        this.tickNames[route] = number;
        if (--this.tickPending === 0) this.tickFrameDue = true;
    }

    private tickFrameSize(): number {
        let size = 4;
        let count = 0;
        for (let route = 0; route < this.routeCount; route++) {
            if (!this.tickMembers[route]) continue;
            count++;
            size += Wire.varintSize(route + 1) + 2;
        }
        return size + Wire.varintSize(count);
    }

    private writeTickFrame(packet: Uint8Array, position: number, limit: number): number {
        if (!this.tickFrameDue || limit - position < this.tickFrameSize()) return position;
        if (this.tickSending) {
            this.tickNumber = this.nextTick;
            this.nextTick = (this.nextTick + 1) & 0xffff;
        }
        let count = 0;
        for (let route = 0; route < this.routeCount; route++) count += this.tickMembers[route] ? 1 : 0;
        position = Wire.writeVarint(packet, position, 0);
        packet[position++] = Wire.controlTick;
        Wire.writeUInt16(packet, position, this.tickNumber);
        position = Wire.writeVarint(packet, position + 2, count);
        for (let route = 0; route < this.routeCount; route++) {
            if (!this.tickMembers[route]) continue;
            position = Wire.writeVarint(packet, position, route + 1);
            Wire.writeUInt16(packet, position, this.tickNames[route]!);
            position += 2;
        }
        this.tickFrameDue = false;
        if (!this.tickSending) return position;
        this.tickSending = false;
        if (this.tickWaiting) this.startTick();
        return position;
    }

    private holdMember(route: number, number: number, record: Uint8Array): boolean {
        if (this.held[route]) this.pending -= this.heldRecords[route]!.length;
        this.heldRecords[route] = record.slice();
        this.heldNumbers[route] = number;
        this.held[route] = true;
        this.pending += record.length;
        if (this.pending > this.maxPending) return this.fail(GesNetworkCodes.queueFull);
        return this.completeTick();
    }

    private receiveTick(packet: Uint8Array, cursor: { position: number; value: number }): boolean {
        if (packet.length - cursor.position < 2) return this.fail(GesNetworkCodes.malformed);
        const number = Wire.readUInt16(packet, cursor.position);
        cursor.position += 2;
        if (Wire.readVarint(packet, cursor) !== 1 || cursor.value === 0 || cursor.value > this.routeCount) return this.fail(GesNetworkCodes.malformed);
        const count = cursor.value;
        const routes: number[] = [];
        const states: number[] = [];
        let previous = 0;
        for (let index = 0; index < count; index++) {
            if (Wire.readVarint(packet, cursor) !== 1 || cursor.value <= previous || cursor.value > this.routeCount || packet.length - cursor.position < 2)
                return this.fail(GesNetworkCodes.malformed);
            const route = cursor.value - 1;
            if (this.localSends[route] || this.classes[route] !== "latest" || this.topics[route] === undefined) return this.fail(GesNetworkCodes.malformed);
            routes.push(route);
            states.push(Wire.readUInt16(packet, cursor.position));
            cursor.position += 2;
            previous = route + 1;
        }
        // A tick 1 to 32767 ahead of the held one, or of the last reported one when none is held, replaces it.
        if (this.hasHeldTick || this.hasReportedTick) {
            const ahead = (number - (this.hasHeldTick ? this.heldTick : this.reportedTick)) & 0xffff;
            if (ahead === 0 || ahead >= 32768) return true;
        }
        this.heldTickRoutes = routes;
        this.heldTickStates = states;
        this.hasHeldTick = true;
        this.heldTick = number;
        return this.completeTick();
    }

    private holds(route: number, number: number): boolean {
        return (this.held[route]! && this.heldNumbers[route] === number) || (this.reported[route]! && this.reportedNumbers[route] === number) || this.topics[route]!.find(number) !== undefined;
    }

    private completeTick(): boolean {
        if (!this.hasHeldTick) return true;
        for (let index = 0; index < this.heldTickRoutes.length; index++) {
            if (!this.holds(this.heldTickRoutes[index]!, this.heldTickStates[index]!)) return true;
        }
        this.hasHeldTick = false;
        for (let index = 0; index < this.heldTickRoutes.length; index++) {
            const route = this.heldTickRoutes[index]!;
            const number = this.heldTickStates[index]!;
            const fromHeld = this.held[route]! && this.heldNumbers[route] === number;
            this.releaseHeld(route, number);
            // A state no newer than the last reported one of its topic is not reported again.
            if (this.reported[route]) {
                const ahead = (number - this.reportedNumbers[route]!) & 0xffff;
                if (ahead === 0 || ahead >= 32768) continue;
            }
            const record = fromHeld ? this.heldRecords[route]! : this.topics[route]!.find(number) ?? emptyBytes;
            if (!this.addEvent("message", route, record, "pending", "", "", false)) return this.fail(GesNetworkCodes.queueFull);
            this.reported[route] = true;
            this.reportedNumbers[route] = number;
        }
        this.hasReportedTick = true;
        this.reportedTick = this.heldTick;
        return this.reserveEvent("tick", -1, emptyBytes, "none", "", "", false, this.heldTick) || this.fail(GesNetworkCodes.queueFull);
    }

    private releaseHeld(route: number, number: number): void {
        if (!this.held[route]) return;
        const newer = (this.heldNumbers[route]! - number) & 0xffff;
        if (newer > 0 && newer < 32768) return;
        this.held[route] = false;
        this.pending -= this.heldRecords[route]!.length;
    }

    // ---- What a client end asks ----

    /** @internal The status send or publish would give for a payload of this length on a connected connection. */
    check(route: number, length: number, publish: boolean): GesNetworkSendStatus {
        if (!this.isRoute(route) || !this.localSends[route] || (this.topics[route] === undefined) === publish) return "invalidRoute";
        if (this.classes[route] === "bulk") return length > this.transferLimit(route) ? "messageTooLarge" : "queued";
        return (publish ? length >= this.maxBytes[route]! : length > this.maxBytes[route]!) ? "messageTooLarge" : "queued";
    }

    /** @internal Whether the route is a latest topic this side publishes. */
    isLocalLatestTopic(route: number): boolean {
        return this.isRoute(route) && this.localSends[route]! && this.topics[route] !== undefined && this.sendLatest[route] !== undefined;
    }

    /** @internal */
    deliveryClass(route: number): "reliable" | "latest" | "bulk" {
        return this.classes[route]!;
    }

    /** @internal */
    get maxSendQueueBytes(): number {
        return this.maxSendQueue;
    }

    /** @internal The bound of the transfers a client end keeps before the handshake. */
    get maxTransferQueueBytes(): number {
        return this.maxTransfer;
    }

    /** @internal */
    get routes(): number {
        return this.routeCount;
    }

    // ---- Reconnecting (specs/Network.md#reconnecting) ----

    /** @internal Connected or suspended: sends, publishes and store requests queue within the connected limits. */
    get live(): boolean {
        return this._state === "connected" || this._state === "suspended";
    }

    /** @internal Whether the suspended connection waits for the end to attach a transport. */
    get isDetached(): boolean {
        return this.detached;
    }

    // A client greets the server: the first time and again after each attached transport while suspended.
    private get awaitsWelcome(): boolean {
        return this._state === "hello" || this._state === "suspended";
    }

    // Whether a drop with the code suspends instead of closing: only a session that reached connected reconnects, and only
    // after the transport ended, the peer stayed silent or the server restarts.
    private suspends(code: string): boolean {
        return (
            this.reconnects &&
            (this._state === "connected" || this._state === "suspended") &&
            (code === GesNetworkCodes.transportClosed || code === GesNetworkCodes.timeout || code === GesNetworkCodes.restarting)
        );
    }

    /** @internal Sets the token of the next hello; a GesApiError for more than 512 bytes. */
    setToken(token: Uint8Array): void {
        if (token.length > Wire.maximumTokenBytes) throw new GesApiError("A token holds at most 512 bytes.");
        this.token = token.slice();
    }

    // Suspends after a drop: the transport and its handshake state are gone; queues, numbering and caches stay until the
    // next welcome.
    private suspend(code: string, detail: string, byPeer: boolean): void {
        this._state = "suspended";
        this.detached = true;
        this.dropCode = code;
        this.dropDetail = detail;
        this.dropByPeer = byPeer;
        this.closePending = false;
        this.helloSent = false;
        this.streamLength = 0;
        this.sentCount = 0;
        this.ackedIndex = -1;
        this.receivedCount = 0;
        this.ackDue = false;
        this._roundTrip = -1;
        this.bulkWritten = 0;
    }

    /** @internal Attaches the next transport at the time: the connection greets the server again, and the timeout counts from now. */
    reattach(now: number): void {
        this.advance(now);
        this.lastReceive = this.lastSend = this._now;
        this.detached = false;
    }

    /** @internal Gives up reconnecting: the connection closes with the code of the last drop, without a packet. */
    giveUp(): void {
        if (this._state !== "suspended") return;
        this.endSession();
        this.addEvent("closed", -1, emptyBytes, "none", this.dropCode, this.dropDetail, this.dropByPeer);
    }

    // A welcome after a reconnect starts a new session: what the previous one queued is dropped and the numbering of every
    // message, transfer, topic state and tick restarts. The token stays.
    private resetSession(): void {
        this.dropSending();
        this.reliableBase = this.sendReliable.nextSerial;
        this.transferBase = this.sendBulk.nextSerial;
        this.peerCancelled.fill(0);
        for (const slot of this.sendLatest) slot?.reset();
        this.resetTicks();
        this.lastRecords.fill(undefined);
        this.nextReliableId = this.nextBulkId = 0;
        this.bulkIdsWrapped = false;
        this.receiveReliable.reset(true);
        this.receiveBulk.reset(true);
        for (const assembly of this.receiveLatest) assembly?.reset(true);
        for (const topic of this.topics) topic?.reset();
        this.receivedReliableCount = this.receivedTransferCount = 0;
        this.stores.resetSession();
        this.recountPending();
    }

    // The pending received bytes are those of the events not yet taken.
    private recountPending(): void {
        this.pending = this.pendingBulk = 0;
        for (let position = this.eventHead; position < this.events.length; position++) {
            const entry = this.events[position]!;
            if (entry.counter === "pending") this.pending += entry.payload.length;
            else if (entry.counter === "bulk") this.pendingBulk += entry.payload.length;
        }
    }

    // No tick is in transmission or held and the numbering restarts; a closed tick that waited starts.
    private resetTicks(): void {
        this.tickSending = this.tickFrameDue = false;
        this.tickNumber = this.nextTick = this.tickPending = 0;
        this.tickMembers.fill(false);
        this.tickUnsent.fill(false);
        this.held.fill(false);
        this.reported.fill(false);
        this.hasHeldTick = this.hasReportedTick = false;
        this.heldTickRoutes = [];
        this.heldTickStates = [];
        if (this.tickWaiting) this.startTick();
    }

    // Continues the session over the new transport from the server's received counts (specs/Network.md#resuming): what
    // the server received leaves the queues, the rest is written again from offset 0 with its first ids; partly received
    // messages are dropped and sent again by the server; latest numbering, latest topic rings and ticks start anew. False
    // when a count lies outside what this side holds, which closes the connection.
    private resumeSession(reliable: number, transfer: number): boolean {
        const queue = this.sendReliable;
        const bulk = this.sendBulk;
        if (
            reliable < queue.firstSerial - this.reliableBase ||
            reliable > queue.writtenSerial - this.reliableBase ||
            transfer < bulk.firstSerial - this.transferBase ||
            transfer > bulk.writtenSerial - this.transferBase
        )
            return this.fail(GesNetworkCodes.malformed);
        queue.rewind(this.reliableBase + reliable);
        bulk.rewind(this.transferBase + transfer);
        this.nextReliableId = reliable % 65536;
        const unsent = new Array<number>(this.channelCount).fill(0);
        for (let index = 0; index < queue.count; index++) unsent[queue.route(index)]!++;
        for (let route = 0; route < this.routeCount; route++) {
            if (this.classes[route] === "latest") this.topics[route]?.reset();
            else if (this.localSends[route]) this.topics[route]?.resume(unsent[route]!);
            this.sendLatest[route]?.resume();
        }
        this.resetTicks();
        this.cancelsSent = 0;
        this.written = [];
        this.receiveReliable.reset(false);
        this.receiveReliable.nextId = this.receivedReliableCount % 65536;
        this.receiveBulk.reset(false);
        this.receiveBulk.nextId = this.receivedTransferCount % 65536;
        for (const assembly of this.receiveLatest) assembly?.reset(true);
        this.recountPending();
        return true;
    }

    // After the connected event of a new session: every open change request is answered #unreachable and every cache is
    // emptied with reason reset.
    private reportReset(): void {
        if (!this.stores.reportReset()) this.fail(GesNetworkCodes.queueFull);
    }
}

/** @internal The most transfers a client end keeps before the handshake. */
export const maxQueuedTransfers = maximumStarted;

/** @internal The bytes an uncompressed transfer of this length takes in the send queue: its header and its data. */
export function queuedTransferBytes(length: number): number {
    return 1 + Wire.varintSize(length) + Wire.hashBytes + length;
}

function cancelFrameSize(route: number, code: string): number {
    return Wire.varintSize(0) + 1 + Wire.varintSize(route + 1) + 2 + Wire.varintSize(code.length) + code.length;
}

function writeCancelFrame(packet: Uint8Array, position: number, route: number, id: number, code: string): number {
    position = Wire.writeVarint(packet, position, 0);
    packet[position++] = Wire.controlCancel;
    position = Wire.writeVarint(packet, position, route + 1);
    Wire.writeUInt16(packet, position, id);
    position = Wire.writeVarint(packet, position + 2, code.length);
    for (let index = 0; index < code.length; index++) packet[position++] = code.charCodeAt(index);
    return position;
}

// Writes the largest fragment of a message at its offset that fits: the new position and the chunk, or undefined.
function writeFrame(packet: Uint8Array, position: number, limit: number, channel: number, id: number, offset: number, message: Uint8Array): [number, number] | undefined {
    const total = message.length;
    const space = limit - position - Wire.varintSize(channel) - 2 - Wire.varintSize(offset) - Wire.varintSize(total);
    if (space < 1) return undefined;
    const remaining = total - offset;
    let length = Math.min(remaining, space - 1);
    while (Wire.varintSize(length) + length > space) length--;
    if (length === 0 && remaining > 0) return undefined;
    position = Wire.writeVarint(packet, position, channel);
    Wire.writeUInt16(packet, position, id);
    position = Wire.writeVarint(packet, position + 2, offset);
    position = Wire.writeVarint(packet, position, total);
    position = Wire.writeVarint(packet, position, length);
    packet.set(message.subarray(offset, offset + length), position);
    return [position + length, length];
}
