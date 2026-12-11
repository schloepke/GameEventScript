// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The message transport (specs/Network.md#transports): one packet per transport message. The connector drives any
// injectable GesNetworkMessageTransport, such as a WebSocket or an in-memory pair.

import { GesApiError } from "../../runtime/src/index.js";
import type { GesNetworkConnection } from "./connection.js";
import type { GesNetworkConnector, GesNetworkLink } from "./end.js";

/** The state of a message transport: still opening, open, or ended for good. */
export type GesNetworkMessageTransportState = "opening" | "open" | "ended";

/**
 * A bidirectional channel of binary messages that carries one packet per message, as a WebSocket does. It buffers
 * what arrives until the link takes it; a message that is not binary arrives as an empty message, so the connection
 * closes with `network.malformed`.
 */
export interface GesNetworkMessageTransport {
    /** Whether the transport is still opening, open or ended; an ended transport has delivered its last message. */
    readonly state: GesNetworkMessageTransportState;
    /** Sends one message; called only while the transport is open. */
    send(message: Uint8Array): void;
    /** Takes the next received message, or `undefined` when none waits. */
    receive(): Uint8Array | undefined;
    /** Ends the transport after the messages already sent. Does nothing when called again. */
    close(): void;
}

/** A connector of the message transport over transports that a factory opens, one per connection. */
export class GesNetworkMessageConnector implements GesNetworkConnector {
    /** Always `message`. */
    readonly transport = "message" as const;
    private readonly open: (connection: GesNetworkConnection) => GesNetworkMessageTransport;

    /** Creates the connector; `open` starts opening the transport of a connection without blocking. */
    constructor(open: (connection: GesNetworkConnection) => GesNetworkMessageTransport) {
        this.open = open;
    }

    /** Opens the transport of a client connection and returns its link. */
    connect(connection: GesNetworkConnection): GesNetworkLink {
        if (connection.transport !== "message") throw new GesApiError("The connection does not use the message transport.");
        return new MessageLink(connection, this.open(connection));
    }
}

// Passes one message per packet. While the connection takes no bytes, the next message waits here; while the transport
// still opens, the packets wait in the connection.
class MessageLink implements GesNetworkLink {
    private held: Uint8Array | undefined;
    private readonly buffer: Uint8Array;
    private released = false;

    constructor(readonly connection: GesNetworkConnection, private readonly channel: GesNetworkMessageTransport) {
        this.buffer = new Uint8Array(connection.maxPacketBytes);
    }

    receive(now: number): void {
        // Read the end first, so no message received before the end is left behind.
        const ended = this.channel.state === "ended";
        // Advancing refills the frame bucket, which may let in the message that still waits.
        let drained = this.feed(now);
        this.connection.advance(now);
        if (!drained) drained = this.feed(now);
        if (ended && drained) this.connection.transportClosed();
    }

    private feed(now: number): boolean {
        for (;;) {
            this.held ??= this.channel.receive();
            if (this.held === undefined) return true;
            if (!this.connection.canReceive) return false;
            const message = this.held;
            this.held = undefined;
            this.connection.receive(message, now);
        }
    }

    transmit(): void {
        if (this.released || this.channel.state !== "open") return;
        for (let length = this.connection.transmit(this.buffer); length > 0; length = this.connection.transmit(this.buffer)) this.channel.send(this.buffer.slice(0, length));
    }

    release(): void {
        if (this.released) return;
        this.released = true;
        this.channel.close();
    }
}

/** An in-memory message transport: two connected ends, for tests and in-process sessions. */
export class GesNetworkMemoryTransport implements GesNetworkMessageTransport {
    private readonly inbox: Uint8Array[] = [];
    private first = 0;
    private peer: GesNetworkMemoryTransport | undefined;
    private ended = false;

    private constructor() {}

    /** Creates two connected, open ends: what one sends, the other receives. */
    static pair(): [GesNetworkMemoryTransport, GesNetworkMemoryTransport] {
        const a = new GesNetworkMemoryTransport();
        const b = new GesNetworkMemoryTransport();
        a.peer = b;
        b.peer = a;
        return [a, b];
    }

    /** `open` until either end closes, then `ended` once this end has taken every message. */
    get state(): "open" | "ended" {
        return this.ended && this.first === this.inbox.length ? "ended" : "open";
    }

    /** Delivers a copy of the message to the other end; nothing after either end closed. */
    send(message: Uint8Array): void {
        if (this.ended || this.peer === undefined) return;
        this.peer.inbox.push(message.slice());
    }

    /** Takes the next message the other end sent. */
    receive(): Uint8Array | undefined {
        if (this.first === this.inbox.length) return undefined;
        const message = this.inbox[this.first]!;
        this.inbox[this.first++] = undefined as unknown as Uint8Array;
        if (this.first === this.inbox.length) {
            this.inbox.length = 0;
            this.first = 0;
        }
        return message;
    }

    /** Ends both ends; each still takes the messages sent before. */
    close(): void {
        this.ended = true;
        if (this.peer !== undefined) this.peer.ended = true;
    }
}
