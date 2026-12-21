// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { int64Max } from "./number.js";

/** An immutable exact Int64 range descriptor; its terms are computed lazily. */
export class GesIntegerRange {
    /** The first term. */
    readonly from: bigint;
    /** The inclusive bound; it need not itself be a term. */
    readonly to: bigint;
    /** The signed increment; zero or a direction against the bounds gives an empty range. */
    readonly step: bigint;
    /** The number of terms, saturated at Int64.max. */
    readonly count: bigint;

    /** Creates a descriptor without enumerating its terms. */
    constructor(from: bigint, to: bigint, step = 1n) {
        this.from = from;
        this.to = to;
        this.step = step;
        if (step === 0n || (step > 0n ? from > to : from < to)) {
            this.count = 0n;
        } else {
            const zeroBased = (step > 0n ? to - from : from - to) / (step > 0n ? step : -step);
            this.count = zeroBased >= int64Max ? int64Max : zeroBased + 1n;
        }
    }

    /** The one-based term, or undefined for an index outside the range. */
    term(oneBasedIndex: bigint): bigint | undefined {
        return oneBasedIndex > 0n && oneBasedIndex <= this.count ? this.from + (oneBasedIndex - 1n) * this.step : undefined;
    }

    /** Exact membership without enumerating the terms. */
    contains(value: bigint): boolean {
        if (this.count === 0n) return false;
        const offset = this.step > 0n ? value - this.from : this.from - value;
        const magnitude = this.step > 0n ? this.step : -this.step;
        return offset >= 0n && (this.step > 0n ? value <= this.to : value >= this.to) && offset % magnitude === 0n;
    }

    /** Whether both descriptors have equal from, to and step. */
    equals(other: GesIntegerRange): boolean {
        return this.from === other.from && this.to === other.to && this.step === other.step;
    }
}

/** An immutable binary64 range descriptor; each term is `from + step × (index - 1)`, bounded by `to`. */
export class GesFloatRange {
    /** The first term. */
    readonly from: number;
    /** The inclusive bound; it need not itself be a term. */
    readonly to: number;
    /** The signed increment. */
    readonly step: number;
    /** The number of terms, saturated at Int64.max; zero for an invalid descriptor. */
    readonly count: bigint;

    /** Creates a descriptor, normalizing signed zeroes, without enumerating its terms. */
    constructor(from: number, to: number, step = 1) {
        this.from = from + 0;
        this.to = to + 0;
        this.step = step + 0;
        if (!Number.isFinite(from) || !Number.isFinite(to) || !Number.isFinite(step) || step === 0 || (step > 0 ? from > to : from < to)) {
            this.count = 0n;
        } else {
            const distance = step > 0 ? (to - from) / step : (from - to) / -step;
            this.count = distance >= 9223372036854775808 ? int64Max : BigInt(Math.floor(distance)) + 1n;
        }
    }

    /** The one-based term, or undefined for an index outside the range. */
    term(oneBasedIndex: bigint): number | undefined {
        if (oneBasedIndex <= 0n || oneBasedIndex > this.count) return undefined;
        const value = this.from + this.step * Number(oneBasedIndex - 1n);
        return (this.step > 0 ? Math.min(value, this.to) : Math.max(value, this.to)) + 0;
    }

    /** Whether both descriptors have equal from, to and step. */
    equals(other: GesFloatRange): boolean {
        return this.from === other.from && this.to === other.to && this.step === other.step;
    }
}

/** The kind of a built-in Series; custom Series do not exist. */
export type GesSeriesKind = "fibonacci" | "factorial";

/** An immutable built-in Series descriptor: its kind and the number of leading terms it skips. Terms are not computed. */
export class GesSeries {
    /** The built-in sequence. */
    readonly kind: GesSeriesKind;
    /** The number of leading terms skipped, at least zero. */
    readonly offset: bigint;

    /** Creates a descriptor. */
    constructor(kind: GesSeriesKind, offset = 0n) {
        this.kind = kind;
        this.offset = offset;
    }

    /** Whether both descriptors have the same kind and offset. */
    equals(other: GesSeries): boolean {
        return this.kind === other.kind && this.offset === other.offset;
    }
}
