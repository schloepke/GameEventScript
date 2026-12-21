// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The public vocabulary of a network session (specs/Network.md): codes, statuses, states, events and options, as C#
// GesNetworkTypes and Swift Types.swift. Enumerations are string unions, spelled as Swift's cases.

import { GesApiError } from "@gameeventscript/runtime";
import type { GesStoreEvent } from "./store-types.js";
import { maximumBaselineBytes, maximumPacketBytes, maximumTransferBytes, minimumPacketBytes } from "./wire.js";

/** The stable close and cancel codes of a session (specs/Network.md#codes). */
export const GesNetworkCodes = {
    /** The peer speaks another protocol or version. */
    protocolMismatch: "network.protocolMismatch",
    /** The network or a route root binds differently on the peer. */
    schemaMismatch: "network.schemaMismatch",
    /** A packet violates the wire format. */
    malformed: "network.malformed",
    /** A packet exceeds the packet limit. */
    packetTooLarge: "network.packetTooLarge",
    /** A message exceeds its route's largest message. */
    messageTooLarge: "network.messageTooLarge",
    /** Pending received bytes or events exceed their limits. */
    queueFull: "network.queueFull",
    /** More frames arrive than the frame limit allows. */
    rateExceeded: "network.rateExceeded",
    /** No packet arrived within the timeout. */
    timeout: "network.timeout",
    /** The server's host refused the client. */
    refused: "network.refused",
    /** A frame uses a route the peer does not send. */
    unexpectedRoute: "network.unexpectedRoute",
    /** The host closed the connection. */
    closed: "network.closed",
    /** The transport ended without a close packet. */
    transportClosed: "network.transportClosed",
    /** A transfer exceeds the receiver's transfer limit. */
    transferTooLarge: "network.transferTooLarge",
    /** A transfer's header, compressed data or hash is invalid. */
    transferCorrupt: "network.transferCorrupt",
    /** The host cancelled a transfer without its own code. */
    transferCancelled: "network.transferCancelled",
    /** The security of the peers does not match, such as a key a client without GES encryption is asked to use. */
    insecure: "network.insecure",
    /** A sealed packet does not authenticate. */
    authenticationFailed: "network.authenticationFailed",
    /** A store's owner failed. */
    storeFailed: "network.storeFailed",
    /** The server restarts and asks its clients to connect again (specs/Network.md#reconnecting). */
    restarting: "network.restarting",
} as const;

/** The result of a send or publish. */
export type GesNetworkSendStatus = "queued" | "notConnected" | "queueFull" | "messageTooLarge" | "invalidRoute" | "notSubscribed";

/**
 * The state of a connection; a client starts in `hello`. A client of a client end with a reconnect policy is `suspended`
 * while it connects again (specs/Network.md#reconnecting).
 */
export type GesNetworkState = "hello" | "awaitHello" | "awaitAccept" | "connected" | "closed" | "suspended";

/** The transport of a connection: one packet per message, or a byte stream with length prefixes. */
export type GesNetworkTransport = "message" | "stream";

/** The security a connected session reached; the TypeScript client is always `none`. */
export type GesNetworkSecurity = "none" | "encrypted" | "verified";

/** What a {@link GesNetworkEvent} reports. */
export type GesNetworkEventKind =
    | "none"
    | "connecting"
    | "connected"
    | "message"
    | "closed"
    | "transferProgress"
    | "transferCancelled"
    | "tick"
    | "storeUpdated"
    | "changeAnswered"
    | "compensationAnswered"
    | "subscriptionRefused";

/**
 * An event of a connection. Its payload belongs to the event and stays valid; a message's payload is the full record
 * of its route's root, a topic state included.
 */
export interface GesNetworkEvent {
    /** What happened; `none` when no event waits. */
    readonly kind: GesNetworkEventKind;
    /** The route of a message or transfer event, the store index of a store event, else -1, as for a `notShared` refusal. */
    readonly route: number;
    /** The message's bytes; empty for other events. */
    readonly payload: Uint8Array;
    /** The code of a closed or cancelled event, else empty. */
    readonly code: string;
    /** The detail of a closed event, else empty. */
    readonly detail: string;
    /** Whether the peer closed the connection or cancelled the transfer. */
    readonly byPeer: boolean;
    /** The transfer id of a transfer event or a bulk message, else -1. */
    readonly transferId: number;
    /** The bytes of a transfer the peer confirmed (sender) or received (receiver). */
    readonly bytes: number;
    /** The total bytes of a transfer. */
    readonly total: number;
    /** The number of a tick event, else -1. */
    readonly tickNumber: number;
    /**
     * What a store event reports, the same object the store's listeners received when the event was taken; undefined
     * for other events.
     */
    readonly store: GesStoreEvent | undefined;
}

/** @internal */
export const microsecondsPerSecond = 1_000_000;
/** @internal The defaults of the derived byte limits. */
export const defaultPendingReceiveBytes = 4194304;
/** @internal */
export const defaultSendQueueBytes = 1048576;
/** @internal */
export const defaultBaselineBytes = 65536;
/** @internal */
export const defaultTransferBytes = 67108864;
/** @internal The default limit of the cache bytes and of the subscribed bytes. */
export const defaultStoreBytes = 67108864;
/** @internal */
export const defaultSubscriptions = 256;
/** @internal */
export const maximumSubscriptions = 1_048_576;
/** @internal The largest byte limits and send budget. */
export const maximumBytes = 1 << 30;
/** @internal */
export const maximumFramesPerSecond = 1_000_000;
/** @internal The largest time interval in microseconds. */
export const maximumInterval = 3_600_000_000;

/**
 * The limits and timing of a connection (specs/Network.md#limits). An unset byte limit grows to what the network
 * needs, at least its default. The TypeScript client has no GES encryption: its security is always `none`, so it
 * belongs on a transport that protects the session, such as WebSocket over `wss`.
 */
export class GesNetworkOptions {
    /** The transport; `message` (one packet per transport message) by default. */
    transport: GesNetworkTransport = "message";
    /** The packet limit, 1200 to 65535, or 0 for the transport's default of 16384. */
    maxPacketBytes = 0;
    /** The limit of received bytes not yet taken as events; derived when unset. */
    maxPendingReceiveBytes: number | undefined = undefined;
    /** The frames the connection takes per second. */
    maxFramesPerSecond = 4096;
    /** The limit of queued reliable bytes; derived when unset. */
    maxSendQueueBytes: number | undefined = undefined;
    /** The time without a received packet after which the connection closes; 0 for none. */
    timeoutMicroseconds = 10_000_000;
    /** The time without a sent packet after which a keepalive is sent; 0 for none. */
    keepaliveMicroseconds = 1_000_000;
    /** The time an acknowledgement may wait for a packet with frames. */
    ackDelayMicroseconds = 10_000;
    /** The bytes per second data packets may carry; 0 for no budget. */
    sendBudgetBytesPerSecond = 0;
    /** This side's baseline limit, the topic states it keeps; derived when unset. */
    maxBaselineBytes: number | undefined = undefined;
    /** This side's transfer limit; derived when unset. */
    maxTransferBytes: number | undefined = undefined;
    /** Whether transfers may travel compressed with Deflate. */
    deflateTransfers = true;
    /** The limit of the encoded entry bytes all store caches of a connection hold together, 1 to 2^30. */
    maxStoreBytes = defaultStoreBytes;
    /**
     * How many store subscriptions the other side may hold at once on the stores this side owns, 0 to 1048576. A
     * client owns no store in this port, so its subscriptions only wait.
     */
    maxSubscriptions = defaultSubscriptions;
    /**
     * The encoded entry bytes the initial states of the other side's store subscriptions may hold together, 0 to 2^30;
     * checked by an owner, which a client in this port never is.
     */
    maxSubscribedBytes = defaultStoreBytes;

    /** The options of a client over a message transport such as WebSocket, with the defaults of every limit. */
    static message(): GesNetworkOptions {
        return new GesNetworkOptions();
    }

    /** The options of a stream transport, whose packets carry a varint length prefix. */
    static stream(): GesNetworkOptions {
        const options = new GesNetworkOptions();
        options.transport = "stream";
        return options;
    }

    /** The options of an in-process message link: the largest packets and no acknowledgement delay, timeout or keepalive. */
    static inProcess(): GesNetworkOptions {
        const options = new GesNetworkOptions();
        options.maxPacketBytes = maximumPacketBytes;
        options.ackDelayMicroseconds = 0;
        options.timeoutMicroseconds = 0;
        options.keepaliveMicroseconds = 0;
        return options;
    }

    /** A copy whose changes leave these options alone. */
    copy(): GesNetworkOptions {
        return Object.assign(new GesNetworkOptions(), this);
    }

    /** @internal The packet limit in effect. */
    get packetLimit(): number {
        return this.maxPacketBytes !== 0 ? this.maxPacketBytes : 16384;
    }

    /** @internal Rejects a value out of its range with a GesApiError. */
    validate(): void {
        const check = (valid: boolean, name: string): void => {
            if (!valid) throw new GesApiError("The option " + name + " is out of its range.");
        };
        const whole = (value: number, low: number, high: number): boolean => Number.isSafeInteger(value) && value >= low && value <= high;
        const optional = (value: number | undefined, low: number, high: number): boolean => value === undefined || whole(value, low, high);
        check(this.maxPacketBytes === 0 || whole(this.maxPacketBytes, minimumPacketBytes, maximumPacketBytes), "maxPacketBytes");
        check(optional(this.maxPendingReceiveBytes, 1, maximumBytes), "maxPendingReceiveBytes");
        check(whole(this.maxFramesPerSecond, 1, maximumFramesPerSecond), "maxFramesPerSecond");
        check(optional(this.maxSendQueueBytes, 1, maximumBytes), "maxSendQueueBytes");
        check(whole(this.timeoutMicroseconds, 0, maximumInterval), "timeoutMicroseconds");
        check(whole(this.keepaliveMicroseconds, 0, maximumInterval), "keepaliveMicroseconds");
        check(whole(this.ackDelayMicroseconds, 0, maximumInterval), "ackDelayMicroseconds");
        check(whole(this.sendBudgetBytesPerSecond, 0, maximumBytes), "sendBudgetBytesPerSecond");
        check(optional(this.maxBaselineBytes, 0, maximumBaselineBytes), "maxBaselineBytes");
        check(optional(this.maxTransferBytes, 0, maximumTransferBytes), "maxTransferBytes");
        check(whole(this.maxStoreBytes, 1, maximumBytes), "maxStoreBytes");
        check(whole(this.maxSubscriptions, 0, maximumSubscriptions), "maxSubscriptions");
        check(whole(this.maxSubscribedBytes, 0, maximumBytes), "maxSubscribedBytes");
        check(this.transport === "message" || this.transport === "stream", "transport");
    }
}
