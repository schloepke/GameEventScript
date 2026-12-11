// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Monotonic time in whole microseconds, as C# IGesClock and Swift GesClock. JavaScript numbers hold integers exactly up
// to 2^53, which is 285 years of microseconds, so a clock is a `number` rather than a `bigint`: the network session
// computes with it on every poll and packet, and its token buckets stay below 2^47.

import { GesApiError } from "./errors.js";

/** A monotonic clock in whole microseconds since an arbitrary origin; it never goes back. */
export interface GesClock {
    /** The elapsed time in whole microseconds, a non-negative safe integer. */
    readonly elapsedMicroseconds: number;
}

/** The clock of the platform: `performance.now()` where it exists, else `Date.now()`, from the clock's creation on. */
export class GesSystemClock implements GesClock {
    private readonly origin = GesSystemClock.read();
    private last = 0;

    /** The microseconds since the clock was created; a platform clock that steps back is held at its last value. */
    get elapsedMicroseconds(): number {
        const elapsed = Math.floor((GesSystemClock.read() - this.origin) * 1000);
        if (elapsed > this.last) this.last = elapsed;
        return this.last;
    }

    private static read(): number {
        const performance = (globalThis as { performance?: { now(): number } }).performance;
        return performance !== undefined ? performance.now() : Date.now();
    }
}

/** A clock that only moves when it is advanced, for tests and simulations. */
export class GesVirtualClock implements GesClock {
    private elapsed: number;

    /** Creates the clock at a start time, 0 by default. */
    constructor(elapsedMicroseconds = 0) {
        if (!Number.isSafeInteger(elapsedMicroseconds) || elapsedMicroseconds < 0) throw new GesApiError("The time is a non-negative safe integer.");
        this.elapsed = elapsedMicroseconds;
    }

    /** The current time in microseconds. */
    get elapsedMicroseconds(): number {
        return this.elapsed;
    }

    /** Moves the clock forward. */
    advance(microseconds: number): void {
        if (!Number.isSafeInteger(microseconds) || microseconds < 0) throw new GesApiError("Time does not go back.");
        if (!Number.isSafeInteger(this.elapsed + microseconds)) throw new GesApiError("The time exceeds the safe integer range.");
        this.elapsed += microseconds;
    }
}
