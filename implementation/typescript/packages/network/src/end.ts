// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// What an end drives: the link of a connection to its transport, the connector that opens it, and the events an end
// reports (specs/Network.md#ends), as C# GesNetworkEnd and Swift End.swift.

import type { GesNetworkConnection } from "./connection.js";
import type { GesNetworkSecurity, GesNetworkTransport } from "./types.js";

/**
 * One connection's transport as an end drives it: it passes received packets to the connection and hands the
 * connection's packets to the transport. Implementations come from a {@link GesNetworkConnector}.
 */
export interface GesNetworkLink {
    /** The connection this link carries. */
    readonly connection: GesNetworkConnection;
    /**
     * Passes the received packets to the connection while it takes them, advances it to `now` and reports the end of
     * the transport with {@link GesNetworkConnection.transportClosed} once every received packet is passed.
     */
    receive(now: number): void;
    /** Hands every packet the connection has due to the transport. */
    transmit(): void;
    /** Releases the transport once the packets already handed to it have left. Does nothing when called again. */
    release(): void;
}

/** Opens the transport of a client end. */
export interface GesNetworkConnector {
    /** The transport the connector opens; the client end's options must use it. */
    readonly transport: GesNetworkTransport;
    /**
     * Starts opening the transport of a client connection without blocking. The link may still be opening: it takes
     * packets once the transport is open, and a failure to open ends the transport.
     */
    connect(connection: GesNetworkConnection): GesNetworkLink;
}

/**
 * The kind of an end event; a client end reports these. `reconnecting` tells that the session lost its transport and the
 * end connects again, `reconnected` that it did (specs/Network.md#reconnecting).
 */
export type GesNetworkEndEventKind = "connected" | "disconnected" | "message" | "tick" | "transferProgress" | "transferCancelled" | "received" | "reconnecting" | "reconnected";

/**
 * An event a {@link GesNetworkClientEnd} reports to its handler. The payload belongs to the event and stays valid after
 * the handler returns.
 */
export interface GesNetworkEndEvent {
    /** What happened. */
    readonly kind: GesNetworkEndEventKind;
    /** The route of a message or transfer event, else -1. */
    readonly route: number;
    /** A message's full record or a transfer's data; empty for other events. */
    readonly payload: Uint8Array;
    /** The code of a disconnected, reconnecting or cancelled event, else empty. */
    readonly code: string;
    /** The detail of a disconnected or reconnecting event, else empty. */
    readonly detail: string;
    /** Whether the peer closed the session of a disconnected or reconnecting event or cancelled the transfer. */
    readonly byPeer: boolean;
    /** The security of a connected or reconnected event; `none` for the others. */
    readonly security: GesNetworkSecurity;
    /** The number of the next attempt of a reconnecting event, from 1; 0 for the others. */
    readonly attempt: number;
    /** The delay in microseconds before the next attempt of a reconnecting event, its jitter included; 0 for the others. */
    readonly delayMicroseconds: number;
    /** Whether the session of a reconnected event resumed; false for a new session and the other events. */
    readonly resumed: boolean;
    /** The number of a tick event, else -1. */
    readonly tickNumber: number;
    /** The transfer id of a transfer event or a bulk message, else -1. */
    readonly transferId: number;
    /** The confirmed or received bytes of a transfer progress event. */
    readonly bytes: number;
    /** The total bytes of a transfer progress event. */
    readonly total: number;
}

/** Receives the events of an end's poll. An error it throws ends the poll and propagates. */
export type GesNetworkEndHandler = (event: GesNetworkEndEvent) => void;
