// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The message transport over a WebSocket (specs/Network.md#websocket): one binary message per packet, no subprotocol.

import { GesApiError } from "../../runtime/src/index.js";
import type { GesNetworkConnection } from "./connection.js";
import { GesNetworkMessageConnector, type GesNetworkMessageTransport, type GesNetworkMessageTransportState } from "./message-link.js";

/** The part of the WHATWG `WebSocket` the transport uses, so a test or another implementation can stand in for it. */
export interface GesWebSocketLike {
    /** Set to `arraybuffer` by the transport. */
    binaryType: string;
    /** 0 connecting, 1 open, 2 closing, 3 closed. */
    readonly readyState: number;
    /** Sends a binary message. */
    send(data: Uint8Array): void;
    /** Starts the closing handshake. */
    close(code?: number, reason?: string): void;
    /** Called once the socket is open. */
    onopen: ((event: unknown) => void) | null;
    /** Called for each received message; `data` is an `ArrayBuffer` for a binary message, a string for a text one. */
    onmessage: ((event: { readonly data: unknown }) => void) | null;
    /** Called when the socket closed. */
    onclose: ((event: unknown) => void) | null;
    /** Called when the socket failed; a close follows. */
    onerror: ((event: unknown) => void) | null;
}

/**
 * A message transport over a WebSocket. A binary message is one packet; a text message arrives as an empty packet,
 * which closes the connection with `network.malformed`, and ends reading. Messages wait unbounded until the link takes
 * them, since a browser WebSocket cannot hold the peer back.
 */
export class GesNetworkWebSocketTransport implements GesNetworkMessageTransport {
    private readonly socket: GesWebSocketLike;
    private readonly inbox: Uint8Array[] = [];
    private first = 0;
    private reading = true;
    private ended = false;

    /** Takes over a socket that is connecting or open; it sets the binary type and the socket's handlers. */
    constructor(socket: GesWebSocketLike) {
        this.socket = socket;
        socket.binaryType = "arraybuffer";
        socket.onmessage = (event) => {
            if (!this.reading) return;
            const data = event.data;
            if (data instanceof ArrayBuffer) this.inbox.push(new Uint8Array(data));
            else if (ArrayBuffer.isView(data)) this.inbox.push(new Uint8Array(data.buffer, data.byteOffset, data.byteLength).slice());
            else {
                this.inbox.push(new Uint8Array(0));
                this.reading = false;
            }
        };
        socket.onclose = () => {
            this.ended = true;
        };
        socket.onerror = () => {
            this.ended = true;
        };
        socket.onopen = null;
        if (socket.readyState > 1) this.ended = true;
    }

    /** `opening` while the socket connects, `open` while it is open, `ended` once it closed and every message is taken. */
    get state(): GesNetworkMessageTransportState {
        if (this.ended || this.socket.readyState > 1) return this.first === this.inbox.length ? "ended" : "open";
        return this.socket.readyState === 1 ? "open" : "opening";
    }

    /** Sends one binary message. */
    send(message: Uint8Array): void {
        if (this.socket.readyState === 1) this.socket.send(message);
    }

    /** Takes the next received message. */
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

    /** Closes the socket normally; the browser still sends what it buffered. */
    close(): void {
        this.reading = false;
        if (this.socket.readyState < 2) this.socket.close(1000);
    }
}

/**
 * The connector of a browser or Node.js client over a WebSocket URL (`ws:` or `wss:`), with the platform's global
 * `WebSocket` or a factory. The session is not encrypted by GES, so a `wss:` URL protects it.
 */
export class GesNetworkWebSocketConnector extends GesNetworkMessageConnector {
    /** Creates the connector; `create` opens a socket for the URL, the global `WebSocket` by default, without a subprotocol. */
    constructor(url: string, create?: (url: string) => GesWebSocketLike) {
        const factory = create ?? GesNetworkWebSocketConnector.globalSocket;
        super((_connection: GesNetworkConnection) => new GesNetworkWebSocketTransport(factory(url)));
    }

    private static globalSocket(url: string): GesWebSocketLike {
        const constructor = (globalThis as { WebSocket?: new (url: string) => GesWebSocketLike }).WebSocket;
        if (constructor === undefined) throw new GesApiError("The platform has no WebSocket.", "invalidOperation");
        return new constructor(url);
    }
}
