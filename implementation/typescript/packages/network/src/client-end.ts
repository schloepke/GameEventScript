// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The client end of a network session (specs/Network.md#ends): a connection, its link and a clock, driven by polls.
// A port of C# GesNetworkClientEnd without its synchronous pair.

import { GesApiError, GesSystemClock, type GesClock } from "@gameeventscript/runtime";
import type { GesBoundNetwork } from "./bound-network.js";
import { GesNetworkConnection, maxQueuedTransfers, queuedTransferBytes } from "./connection.js";
import { maximumReliable } from "./buffers.js";
import type { GesNetworkConnector, GesNetworkEndEvent, GesNetworkEndEventKind, GesNetworkEndHandler, GesNetworkLink } from "./end.js";
import type { GesNetworkReconnect } from "./reconnect.js";
import { GesNetworkOptions, type GesNetworkEvent, type GesNetworkSendStatus } from "./types.js";

interface Queued {
    readonly route: number;
    readonly publish: boolean;
    readonly payload: Uint8Array;
}

const emptyBytes: Uint8Array = new Uint8Array(0);

function endEvent(kind: GesNetworkEndEventKind, source: GesNetworkEvent | undefined, security: "none" | "encrypted" | "verified", resumed = false): GesNetworkEndEvent {
    return {
        kind,
        route: source?.route ?? -1,
        payload: source?.payload ?? emptyBytes,
        code: source?.code ?? "",
        detail: source?.detail ?? "",
        byPeer: source?.byPeer ?? false,
        security,
        attempt: 0,
        delayMicroseconds: 0,
        resumed,
        tickNumber: source?.tickNumber ?? -1,
        transferId: source?.transferId ?? -1,
        bytes: source?.bytes ?? 0,
        total: source?.total ?? 0,
    };
}

function endKind(kind: GesNetworkEvent["kind"]): GesNetworkEndEventKind {
    switch (kind) {
        case "connected":
            return "connected";
        case "closed":
            return "disconnected";
        case "message":
            return "message";
        case "tick":
            return "tick";
        case "transferProgress":
            return "transferProgress";
        default:
            return "transferCancelled";
    }
}

/**
 * The client end of a network session: it owns a client {@link GesNetworkConnection}, opens its transport through a
 * {@link GesNetworkConnector} on the first {@link poll}, and reports the connection's events to a handler. Sends before
 * the handshake wait in the end and pass to the connection once it connects. With a {@link GesNetworkReconnect} policy
 * the end connects again over a new transport after an established session lost its transport, timed out or the
 * server restarts (specs/Network.md#reconnecting). An end is single-threaded and does no I/O of its own: poll it from
 * the application's loop, at the latest at {@link nextDeadline}.
 */
export class GesNetworkClientEnd {
    /** The client connection. */
    readonly connection: GesNetworkConnection;
    /** The connector that opens the transport. */
    readonly connector: GesNetworkConnector;
    /** The clock the end reads at every poll. */
    readonly clock: GesClock;
    /** The reconnect policy; undefined when the end does not reconnect. */
    readonly reconnect: GesNetworkReconnect | undefined;
    private link: GesNetworkLink | undefined;
    private opened = false;
    private released = false;
    // Reconnecting: the count of jitter draws, whether the end reconnects, the attempt since the last drop, and the time
    // of the scheduled one.
    private draws = 0;
    private reconnecting = false;
    private attempt = 0;
    private scheduled = false;
    private attemptAt = 0;
    private polling = false;
    // Whether a send, publish, tick or close outside a poll left packets that only the next poll transmits.
    private transmitDue = false;
    // Sends before the handshake: reliable and bulk ones in order, latest ones as the newest per route.
    private queue: Queued[] = [];
    private queuedBytes = 0;
    private queuedReliable = 0;
    private queuedTransferBytes = 0;
    private queuedTransfers = 0;
    private readonly latest: (Uint8Array | undefined)[];
    private readonly latestSerials: number[];
    private readonly latestPublish: boolean[];
    private readonly hasLatest: boolean[];
    private serial = 0;
    // The last published state of each latest topic, which a tick before the handshake includes.
    private readonly kept: (Uint8Array | undefined)[];
    // A tick opened before the handshake, and the newest closed one that waits for it.
    private tickOpen = false;
    private tickOnConnection = false;
    private stage: (Uint8Array | undefined)[];
    private staged: boolean[];
    private closed: (Uint8Array | undefined)[];
    private closedMembers: boolean[];
    private hasClosed = false;
    private closedSerial = 0;

    /**
     * Creates the end of a client of the network. The options must use the connector's transport; the token travels
     * in the hello. Without a reconnect policy a lost transport closes the connection. Fails with a GesApiError for
     * options or a token the connection rejects.
     */
    constructor(
        network: GesBoundNetwork,
        connector: GesNetworkConnector,
        options: GesNetworkOptions = GesNetworkOptions.message(),
        token: Uint8Array = emptyBytes,
        clock: GesClock = new GesSystemClock(),
        reconnect?: GesNetworkReconnect,
    ) {
        if (options.transport !== connector.transport) throw new GesApiError("The options must use the transport of the connector.");
        this.connector = connector;
        this.clock = clock;
        this.connection = GesNetworkConnection.createClient(network, token, clock.elapsedMicroseconds, options);
        this.reconnect = reconnect;
        this.connection.reconnects = reconnect !== undefined;
        this.connection.resumeAttempts = reconnect?.resume === true;
        const routes = this.connection.routes;
        this.latest = new Array<Uint8Array | undefined>(routes).fill(undefined);
        this.latestSerials = new Array<number>(routes).fill(0);
        this.latestPublish = new Array<boolean>(routes).fill(false);
        this.hasLatest = new Array<boolean>(routes).fill(false);
        this.kept = new Array<Uint8Array | undefined>(routes).fill(undefined);
        this.stage = new Array<Uint8Array | undefined>(routes).fill(undefined);
        this.staged = new Array<boolean>(routes).fill(false);
        this.closed = new Array<Uint8Array | undefined>(routes).fill(undefined);
        this.closedMembers = new Array<boolean>(routes).fill(false);
    }

    /** The network the end connects to. */
    get network(): GesBoundNetwork {
        return this.connection.network;
    }

    /**
     * Whether the end connects again: from the `reconnecting` event of a drop until the `reconnected` or the final
     * `disconnected` event.
     */
    get isReconnecting(): boolean {
        return this.reconnecting;
    }

    /** The number of the current or next attempt since the last drop, from 1; 0 while the end does not reconnect. */
    get reconnectAttempt(): number {
        return this.reconnecting ? this.attempt : 0;
    }

    /**
     * The time by which the end needs its next poll: now while the transport is still to be opened or packets wait to
     * be transmitted, the time of the next attempt while the end reconnects, else the connection's next deadline
     * (`Number.MAX_SAFE_INTEGER` for none). Polling earlier, such as every frame or when the transport has data, is
     * always allowed.
     */
    get nextDeadline(): number {
        if (this.released) return this.connection.nextDeadline;
        if (!this.opened || this.transmitDue) return this.clock.elapsedMicroseconds;
        if (this.scheduled) return this.attemptAt;
        if (this.connection.isDetached) return this.clock.elapsedMicroseconds;
        return this.connection.nextDeadline;
    }

    /**
     * Sets the token of the next hello, at most 512 bytes: the server's host receives it with `connecting` when the end
     * connects again. Set it before an attempt, for example from the `reconnecting` event. Fails with a GesApiError for a
     * longer token.
     */
    setToken(token: Uint8Array): void {
        this.connection.setToken(token);
    }

    private get waiting(): boolean {
        return this.connection.state === "hello";
    }

    /** Sends a message on a route the client sends; before the handshake it waits in the end. */
    send(route: number, payload: Uint8Array): GesNetworkSendStatus {
        if (!this.waiting) return this.after(this.connection.send(route, payload));
        const status = this.connection.check(route, payload.length, false);
        return status !== "queued" ? status : this.enqueue(route, payload, false);
    }

    /** Publishes a full state of a topic the client publishes; before the handshake it waits in the end. */
    publish(route: number, payload: Uint8Array): GesNetworkSendStatus {
        if (!this.waiting || this.tickOnConnection) return this.after(this.connection.publish(route, payload));
        const status = this.connection.check(route, payload.length, true);
        if (status !== "queued") return status;
        if (this.connection.deliveryClass(route) !== "latest") return this.enqueue(route, payload, true);
        this.kept[route] = payload.slice();
        if (!this.tickOpen) return this.enqueue(route, payload, true);
        this.stage[route] = payload.slice();
        this.staged[route] = true;
        return "queued";
    }

    /** Opens a tick; see {@link GesNetworkConnection.beginTick}. */
    beginTick(): void {
        if (this.tickOpen) throw new GesApiError("A tick is open already.", "invalidOperation");
        if (!this.waiting) {
            this.connection.beginTick();
            this.tickOnConnection = true;
        }
        this.tickOpen = true;
    }

    /** Includes the last published state of a latest topic in the open tick. */
    include(route: number): void {
        if (this.tickOnConnection) {
            this.connection.include(route);
            return;
        }
        if (!this.tickOpen) throw new GesApiError("No tick is open.", "invalidOperation");
        if (!this.connection.isLocalLatestTopic(route)) throw new GesApiError("The route is no latest topic this side publishes.");
        const kept = this.kept[route];
        if (kept === undefined) throw new GesApiError("The topic has no published state.", "invalidOperation");
        if (this.staged[route]) return;
        this.stage[route] = kept;
        this.staged[route] = true;
    }

    /** Closes the open tick. */
    endTick(): GesNetworkSendStatus {
        if (!this.tickOpen) throw new GesApiError("No tick is open.", "invalidOperation");
        this.tickOpen = false;
        if (this.tickOnConnection) {
            this.tickOnConnection = false;
            return this.after(this.connection.endTick());
        }
        if (!this.waiting) {
            // The connection closed while the tick waited.
            this.staged.fill(false);
            return "notConnected";
        }
        if (!this.staged.includes(true)) return "queued";
        if (this.hasClosed) this.releaseClosed();
        [this.closed, this.stage] = [this.stage, this.closed];
        [this.closedMembers, this.staged] = [this.staged, this.closedMembers];
        this.staged.fill(false);
        this.hasClosed = true;
        this.closedSerial = ++this.serial;
        return "queued";
    }

    /** Cancels a queued transfer; see {@link GesNetworkConnection.cancel}. */
    cancel(route: number, transferId: number, code?: string): boolean {
        return this.connection.cancel(route, transferId, code);
    }

    /**
     * Closes the session with `network.closed` and the detail; sends that still wait are dropped. It also stops
     * reconnecting, and a connection without a transport sends nothing. This only queues the close packet, which the
     * next poll sends: a caller that will not poll again, such as a page in `pagehide`, polls once after it, else the
     * server only sees the transport end and keeps the session for its resume window, if it has one.
     */
    close(detail: string): void {
        this.dropQueue();
        this.scheduled = false;
        this.connection.close(detail);
        this.after("queued");
    }

    /**
     * Opens the transport on the first call, passes received packets to the connection, reports its events to the
     * handler and transmits what is due. After the events of a poll that delivered messages or ticks the handler gets
     * one `received` event. When the handler closes the session, the remaining events up to the disconnect are
     * skipped. Fails with a GesApiError when the end is released or polled from its own handler.
     */
    poll(handler: GesNetworkEndHandler): void {
        if (this.released) throw new GesApiError("The end is released.", "invalidOperation");
        if (this.polling) throw new GesApiError("The end is polled already.", "invalidOperation");
        this.polling = true;
        this.transmitDue = true;
        try {
            const now = Math.max(this.clock.elapsedMicroseconds, this.connection.now);
            if (!this.opened) {
                this.opened = true;
                this.link = this.connector.connect(this.connection);
            } else if (this.scheduled && now >= this.attemptAt) {
                // The attempt opens the next transport, over which the connection greets the server again.
                this.scheduled = false;
                this.connection.reattach(now);
                this.link = this.connector.connect(this.connection);
            }
            if (this.link !== undefined) this.link.receive(now);
            else this.connection.advance(now);
            const state = { received: false, skipping: false };
            this.drain(handler, state);
            // A drop suspended the connection: the end schedules the next attempt, or gives up after its last one.
            if (this.connection.state === "suspended" && this.connection.isDetached && !this.scheduled) {
                this.schedule(handler, now);
                this.drain(handler, state);
            }
            if (state.received) handler(endEvent("received", undefined, "none"));
            this.link?.transmit();
            this.transmitDue = false;
        } finally {
            this.polling = false;
        }
    }

    // After the handler closed the session, the events up to the disconnect are skipped, store events included, which
    // then reach no listener either.
    private drain(handler: GesNetworkEndHandler, state: { received: boolean; skipping: boolean }): void {
        for (let next = this.connection.takeEvent(!state.skipping); next.kind !== "none"; next = this.connection.takeEvent(!state.skipping)) {
            // A store event went to the listeners of its store as the connection reported it.
            if ((state.skipping && next.kind !== "closed") || next.store !== undefined) continue;
            let renewed = false;
            if (next.kind === "connected") {
                renewed = this.reconnecting;
                this.reconnecting = false;
                this.attempt = 0;
                if (!renewed) this.passQueue();
            } else if (next.kind === "closed") {
                this.dropQueue();
                this.reconnecting = this.scheduled = false;
                this.attempt = 0;
            }
            const kind = renewed ? "reconnected" : endKind(next.kind);
            state.received ||= kind === "message" || kind === "tick";
            const open = !this.isClosed();
            handler(endEvent(kind, next, next.kind === "connected" ? this.connection.security : "none", renewed && this.connection.lastResumed));
            state.skipping = open && this.isClosed();
        }
    }

    // Schedules the next attempt after the delay of the policy and reports it, or gives up after the last attempt: the
    // connection then closes with the code of the last drop.
    private schedule(handler: GesNetworkEndHandler, now: number): void {
        this.link?.release();
        this.link = undefined;
        const policy = this.reconnect!;
        if (policy.maxAttempts !== 0 && this.attempt >= policy.maxAttempts) {
            this.connection.giveUp();
            return;
        }
        this.attempt++;
        const delay = policy.delay(this.attempt, undefined, this.draws++);
        this.attemptAt = now + delay;
        this.scheduled = this.reconnecting = true;
        handler({
            ...endEvent("reconnecting", undefined, "none"),
            code: this.connection.dropCode,
            detail: this.connection.dropDetail,
            byPeer: this.connection.dropByPeer,
            attempt: this.attempt,
            delayMicroseconds: delay,
        });
    }

    /** Releases the transport; the end cannot be polled afterwards. Does nothing when called again. */
    release(): void {
        if (this.released) return;
        this.released = true;
        this.dropQueue();
        this.link?.release();
    }

    // Reads the state anew after a handler that may have closed the session.
    private isClosed(): boolean {
        return this.connection.state === "closed";
    }

    private after(status: GesNetworkSendStatus): GesNetworkSendStatus {
        if (!this.polling) this.transmitDue = true;
        return status;
    }

    private enqueue(route: number, payload: Uint8Array, publish: boolean): GesNetworkSendStatus {
        const deliveryClass = this.connection.deliveryClass(route);
        if (deliveryClass === "latest") {
            this.latest[route] = payload.slice();
            this.latestSerials[route] = ++this.serial;
            this.latestPublish[route] = publish;
            this.hasLatest[route] = true;
            return "queued";
        }
        if (deliveryClass === "reliable") {
            // As the connection counts it: a topic state with its mode byte, so passing the queue never fills it.
            const bytes = publish ? payload.length + 1 : payload.length;
            if (this.queuedReliable >= maximumReliable || this.queuedBytes + bytes > this.connection.maxSendQueueBytes) return "queueFull";
            this.queuedBytes += bytes;
            this.queuedReliable++;
        } else {
            // As the connection bounds its transfers, against this side's transfer limit, uncompressed.
            if (this.queuedTransfers >= maxQueuedTransfers || this.queuedTransferBytes + payload.length > this.connection.maxTransferQueueBytes) return "queueFull";
            this.queuedTransfers++;
            this.queuedTransferBytes += queuedTransferBytes(payload.length);
        }
        this.queue.push({ route, publish, payload: payload.slice() });
        return "queued";
    }

    // Passes everything that waited for the handshake to the connection: reliable and bulk sends in order, latest
    // states older than the waiting tick, the tick, and then newer latest states.
    private passQueue(): void {
        for (const entry of this.queue) {
            if (entry.publish) this.connection.publish(entry.route, entry.payload);
            else if (this.connection.deliveryClass(entry.route) === "bulk") this.connection.passTransfer(entry.route, entry.payload);
            else this.connection.send(entry.route, entry.payload);
        }
        this.queue = [];
        this.queuedBytes = this.queuedReliable = this.queuedTransferBytes = this.queuedTransfers = 0;
        this.passLatest(true);
        if (this.hasClosed) {
            this.connection.beginTick();
            for (let route = 0; route < this.closedMembers.length; route++) if (this.closedMembers[route]) this.connection.publish(route, this.closed[route]!);
            this.connection.endTick();
        }
        this.passLatest(false);
        this.hasClosed = false;
        this.closedMembers.fill(false);
        this.hasLatest.fill(false);
        if (!this.tickOpen) return;
        // An open tick moves to the connection with its members.
        this.connection.beginTick();
        this.tickOnConnection = true;
        for (let route = 0; route < this.staged.length; route++) if (this.staged[route]) this.connection.publish(route, this.stage[route]!);
        this.staged.fill(false);
    }

    private passLatest(older: boolean): void {
        for (let route = 0; route < this.hasLatest.length; route++) {
            if (!this.hasLatest[route] || (this.hasClosed && this.latestSerials[route]! < this.closedSerial) !== older) continue;
            // A tick member newer than the state replaces it.
            if (older && this.hasClosed && this.closedMembers[route]) continue;
            const payload = this.latest[route]!;
            if (this.latestPublish[route]) this.connection.publish(route, payload);
            else this.connection.send(route, payload);
        }
    }

    // Turns the members of the replaced closed tick into latest states that newer states of their routes replace.
    private releaseClosed(): void {
        for (let route = 0; route < this.closedMembers.length; route++) {
            if (!this.closedMembers[route] || (this.hasLatest[route] && this.latestSerials[route]! > this.closedSerial)) continue;
            this.latest[route] = this.closed[route];
            this.latestSerials[route] = this.closedSerial;
            this.latestPublish[route] = true;
            this.hasLatest[route] = true;
        }
    }

    private dropQueue(): void {
        this.queue = [];
        this.queuedBytes = this.queuedReliable = this.queuedTransferBytes = this.queuedTransfers = 0;
        this.hasLatest.fill(false);
        this.staged.fill(false);
        this.closedMembers.fill(false);
        this.hasClosed = false;
    }
}
