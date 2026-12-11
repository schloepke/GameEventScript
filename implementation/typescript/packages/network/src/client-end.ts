// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The client end of a network session (specs/Network.md#ends): a connection, its link and a clock, driven by polls.
// A port of C# GesNetworkClientEnd without its synchronous pair.

import { GesApiError, GesSystemClock, type GesClock } from "@gameeventscript/runtime";
import type { GesBoundNetwork } from "./bound-network.js";
import { GesNetworkConnection, maxQueuedTransfers, queuedTransferBytes } from "./connection.js";
import { maximumReliable } from "./buffers.js";
import type { GesNetworkConnector, GesNetworkEndEvent, GesNetworkEndEventKind, GesNetworkEndHandler, GesNetworkLink } from "./end.js";
import { GesNetworkOptions, type GesNetworkEvent, type GesNetworkSendStatus } from "./types.js";

interface Queued {
    readonly route: number;
    readonly publish: boolean;
    readonly payload: Uint8Array;
}

const emptyBytes: Uint8Array = new Uint8Array(0);

function endEvent(kind: GesNetworkEndEventKind, source: GesNetworkEvent | undefined, security: "none" | "encrypted" | "verified"): GesNetworkEndEvent {
    return {
        kind,
        route: source?.route ?? -1,
        payload: source?.payload ?? emptyBytes,
        code: source?.code ?? "",
        detail: source?.detail ?? "",
        byPeer: source?.byPeer ?? false,
        security,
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
 * the handshake wait in the end and pass to the connection once it connects. An end is single-threaded and does no
 * I/O of its own: poll it from the application's loop, at the latest at {@link nextDeadline}.
 */
export class GesNetworkClientEnd {
    /** The client connection. */
    readonly connection: GesNetworkConnection;
    /** The connector that opens the transport. */
    readonly connector: GesNetworkConnector;
    /** The clock the end reads at every poll. */
    readonly clock: GesClock;
    private link: GesNetworkLink | undefined;
    private released = false;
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
     * in the hello. Fails with a GesApiError for options or a token the connection rejects.
     */
    constructor(network: GesBoundNetwork, connector: GesNetworkConnector, options: GesNetworkOptions = GesNetworkOptions.message(), token: Uint8Array = emptyBytes, clock: GesClock = new GesSystemClock()) {
        if (options.transport !== connector.transport) throw new GesApiError("The options must use the transport of the connector.");
        this.connector = connector;
        this.clock = clock;
        this.connection = GesNetworkConnection.createClient(network, token, clock.elapsedMicroseconds, options);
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
     * The time by which the end needs its next poll: now while the transport is still to be opened or packets wait to
     * be transmitted, else the connection's next deadline (`Number.MAX_SAFE_INTEGER` for none). Polling earlier, such as
     * every frame or when the transport has data, is always allowed.
     */
    get nextDeadline(): number {
        return (this.link === undefined || this.transmitDue) && !this.released ? this.clock.elapsedMicroseconds : this.connection.nextDeadline;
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

    /** Closes the session with `network.closed` and the detail; sends that still wait are dropped. */
    close(detail: string): void {
        this.dropQueue();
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
            this.link ??= this.connector.connect(this.connection);
            this.link.receive(now);
            let received = false;
            let skipping = false;
            // After the handler closed the session, the events up to the disconnect are skipped, store events included,
            // which then reach no listener either.
            for (let next = this.connection.takeEvent(!skipping); next.kind !== "none"; next = this.connection.takeEvent(!skipping)) {
                // A store event went to the listeners of its store as the connection reported it.
                if ((skipping && next.kind !== "closed") || next.store !== undefined) continue;
                if (next.kind === "connected") this.passQueue();
                else if (next.kind === "closed") this.dropQueue();
                const kind = endKind(next.kind);
                received ||= kind === "message" || kind === "tick";
                const open = !this.isClosed();
                handler(endEvent(kind, next, kind === "connected" ? this.connection.security : "none"));
                skipping = open && this.isClosed();
            }
            if (received) handler(endEvent("received", undefined, "none"));
            this.link.transmit();
            this.transmitDue = false;
        } finally {
            this.polling = false;
        }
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
