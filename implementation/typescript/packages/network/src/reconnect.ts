// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The reconnect policy of a client end (specs/Network.md#reconnecting), as C# GesNetworkReconnect and Swift
// GesNetworkReconnect.

// The Web Crypto random source of browsers and Node.js 19 and later, which the ES2022 library leaves untyped.
declare const crypto: { getRandomValues(array: Uint32Array): Uint32Array };

import { GesApiError } from "@gameeventscript/runtime";
import { sha256 } from "./sha256.js";

/** The largest delay of an attempt: one hour in microseconds. */
const maximumDelay = 3_600_000_000;

/** The fields of a {@link GesNetworkReconnect}; each one left out takes its default. */
export interface GesNetworkReconnectOptions {
    /** The delay before the first attempt in microseconds, 0 to one hour; 500 milliseconds by default. */
    readonly firstDelayMicroseconds?: number | undefined;
    /** How much each further delay grows, in percent of the previous one, 100 to 1000; 200 by default. */
    readonly factorPercent?: number | undefined;
    /** The largest delay in microseconds, from the first delay to one hour; 30 seconds by default. */
    readonly maxDelayMicroseconds?: number | undefined;
    /** The attempts after one drop before the end gives up, or 0 for no limit, the default. */
    readonly maxAttempts?: number | undefined;
    /** The largest random addition to a delay in percent of it, 0 to 20; 20 by default. */
    readonly jitterPercent?: number | undefined;
    /** Whether an attempt asks the server to resume the session with the key of its last welcome; true by default. */
    readonly resume?: boolean | undefined;
}

/**
 * How a client end connects again after its session lost the transport (specs/Network.md#reconnecting): the delay before
 * each attempt, how it grows, its jitter and how many attempts the end makes. Times are whole microseconds. Immutable.
 */
export class GesNetworkReconnect {
    /** The largest delay of an attempt: one hour in microseconds. */
    static readonly maximumDelayMicroseconds = maximumDelay;
    /** The delay before the first attempt in microseconds. */
    readonly firstDelayMicroseconds: number;
    /** How much each further delay grows, in percent of the previous one. */
    readonly factorPercent: number;
    /** The largest delay in microseconds. */
    readonly maxDelayMicroseconds: number;
    /** The attempts after one drop before the end gives up; 0 for no limit. */
    readonly maxAttempts: number;
    /** The largest random addition to a delay in percent of it. */
    readonly jitterPercent: number;
    /**
     * Whether an attempt asks the server to resume the session with the key of its last welcome; a server without a resume
     * window, or whose host does not resume it, starts a new session (specs/Network.md#resuming).
     */
    readonly resume: boolean;

    /** Creates a reconnect policy; fails with a GesApiError for a value outside its range. */
    constructor(options: GesNetworkReconnectOptions = {}) {
        const whole = (value: number, low: number, high: number, name: string): number => {
            if (!Number.isSafeInteger(value) || value < low || value > high) throw new GesApiError("The reconnect field " + name + " is out of its range.");
            return value;
        };
        this.firstDelayMicroseconds = whole(options.firstDelayMicroseconds ?? 500_000, 0, maximumDelay, "firstDelayMicroseconds");
        this.factorPercent = whole(options.factorPercent ?? 200, 100, 1000, "factorPercent");
        this.maxDelayMicroseconds = whole(options.maxDelayMicroseconds ?? 30_000_000, this.firstDelayMicroseconds, maximumDelay, "maxDelayMicroseconds");
        this.maxAttempts = whole(options.maxAttempts ?? 0, 0, 0x7fffffff, "maxAttempts");
        this.jitterPercent = whole(options.jitterPercent ?? 20, 0, 20, "jitterPercent");
        this.resume = options.resume ?? true;
    }

    /**
     * @internal The delay of an attempt, 1 or later, without jitter: the first delay, each further one the previous times the
     * factor in percent, truncated, at most the largest delay.
     */
    baseDelay(attempt: number): number {
        let delay = this.firstDelayMicroseconds;
        for (let step = 1; step < attempt && delay < this.maxDelayMicroseconds; step++) delay = Math.min(this.maxDelayMicroseconds, Math.floor((delay * this.factorPercent) / 100));
        return delay;
    }

    /**
     * @internal The delay of an attempt with its jitter: a whole number from 0 to the delay times the jitter percent,
     * truncated. A test seed draws it from SHA-256("GESR", seed, draw), each 8 bytes Little Endian, as the first 8 digest
     * bytes Little Endian modulo the span plus 1; otherwise the platform's cryptographic generator draws it.
     */
    delay(attempt: number, seed: bigint | undefined, draw: number): number {
        const delay = this.baseDelay(attempt);
        const span = Math.floor((delay * this.jitterPercent) / 100);
        if (span === 0) return delay;
        if (seed === undefined) {
            const random = new Uint32Array(2);
            crypto.getRandomValues(random);
            return delay + Number(((BigInt(random[1]!) << 32n) | BigInt(random[0]!)) % BigInt(span + 1));
        }
        const input = new Uint8Array(20);
        input.set([0x47, 0x45, 0x53, 0x52]);
        const view = new DataView(input.buffer);
        view.setBigUint64(4, BigInt.asUintN(64, seed), true);
        view.setBigUint64(12, BigInt(draw), true);
        const digest = new Uint8Array(32);
        sha256(input, digest);
        return delay + Number(new DataView(digest.buffer).getBigUint64(0, true) % BigInt(span + 1));
    }
}
