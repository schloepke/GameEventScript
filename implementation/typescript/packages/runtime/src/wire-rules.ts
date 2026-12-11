// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The value rules of the schema wire format that generated code calls with constants, as C# GesWireRules and Swift
// WireRules.swift: UTF-8 and tag checks, quantization, wrapped indices, the range form of a `delta within` field and
// Text. Indices are `number`s, exact up to 2^53, which covers every quantized field (at most 2^51 steps).

import type { GesBitReader, GesBitWriter } from "./bits.js";
import { GesWireError } from "./errors.js";
import { utf8Decode, utf8Encode } from "./utf8.js";

// 2^50, the largest step count of a quantized value.
const largestSteps = 1125899906842624;

/** The value rules of the schema wire format (specs/Schemas.md#quantization and #deltas). */
export class GesWireRules {
    private constructor() {}

    /** Whether the bytes are well-formed UTF-8: no overlong forms, surrogates or scalars above U+10FFFF. */
    static isValidUtf8(bytes: Uint8Array): boolean {
        let index = 0;
        while (index < bytes.length) {
            const first = bytes[index]!;
            if (first < 0x80) {
                index++;
                continue;
            }
            let more: number;
            let least: number;
            let value: number;
            if (first >= 0xc2 && first <= 0xdf) [more, least, value] = [1, 0x80, first & 0x1f];
            else if (first >= 0xe0 && first <= 0xef) [more, least, value] = [2, 0x800, first & 0x0f];
            else if (first >= 0xf0 && first <= 0xf4) [more, least, value] = [3, 0x10000, first & 0x07];
            else return false;
            if (index + more >= bytes.length) return false;
            for (let offset = 1; offset <= more; offset++) {
                const next = bytes[index + offset]!;
                if ((next & 0xc0) !== 0x80) return false;
                value = (value << 6) | (next & 0x3f);
            }
            if (value < least || value > 0x10ffff || (value >= 0xd800 && value <= 0xdfff)) return false;
            index += more + 1;
        }
        return true;
    }

    /** Whether the bytes spell a tag name: a lowercase ASCII letter, then ASCII letters and digits. */
    static isTagName(bytes: Uint8Array): boolean {
        if (bytes.length === 0 || bytes[0]! < 0x61 || bytes[0]! > 0x7a) return false;
        for (let index = 1; index < bytes.length; index++) {
            const value = bytes[index]!;
            if (!((value >= 0x30 && value <= 0x39) || (value >= 0x41 && value <= 0x5a) || (value >= 0x61 && value <= 0x7a))) return false;
        }
        return true;
    }

    /** The index of a quantized value within its range; `wire.outOfRange` outside it. */
    static quantizedIndex(value: number, lowerValue: number, upperValue: number, tenPower: number, numerator: number, lower: number, path: string): number {
        if (!Number.isFinite(value) || value < lowerValue || value > upperValue) throw new GesWireError(GesWireError.outOfRange, path);
        return steps(value, tenPower, numerator, path) - lower;
    }

    /** The index of a value of a wrapping quantized field, any finite value wrapped into the period. */
    static wrappedQuantizedIndex(value: number, tenPower: number, numerator: number, lower: number, period: number, path: string): number {
        if (!Number.isFinite(value)) throw new GesWireError(GesWireError.outOfRange, path);
        return GesWireRules.wrappedIndex(steps(value, tenPower, numerator, path), lower, period);
    }

    /** The value of a quantized index: `(index + lower) · p / 10^k`, the product exact as in Int64. */
    static quantizedValue(index: number, lower: number, numerator: number, tenPower: number): number {
        return Number(BigInt.asIntN(64, (BigInt(index) + BigInt(lower)) * BigInt(numerator))) / tenPower;
    }

    /** The index of a step count wrapped into the period from the lower bound on. */
    static wrappedIndex(value: number, lower: number, period: number): number {
        if (value >= lower) return (value - lower) % period;
        const remainder = (lower - value) % period;
        return remainder === 0 ? 0 : period - remainder;
    }

    /** Writes a changed index of a `delta within` field: its range form when the difference fits, else in full. */
    static writeDeltaRange(writer: GesBitWriter, index: number, held: number, maxIndex: number, wrapping: boolean, deltaRange: number, deltaWidth: number, width: number): void {
        const [difference, negative] = GesWireRules.difference(index, held, maxIndex, wrapping);
        if (difference > deltaRange) {
            writer.write(1, 1);
            writer.write(index, width);
            return;
        }
        writer.write(0, 1);
        writer.write(negative ? deltaRange - difference : deltaRange + difference, deltaWidth);
    }

    /** Reads a changed index of a `delta within` field and checks that its form is the canonical one. */
    static readDeltaRange(reader: GesBitReader, held: number, maxIndex: number, wrapping: boolean, deltaRange: number, deltaWidth: number, width: number, path: string): number {
        if (reader.read(1, path) === 1) {
            const value = reader.read(width, path);
            if (value > maxIndex) throw new GesWireError(GesWireError.invalidIndex, path);
            if (value === held || GesWireRules.difference(value, held, maxIndex, wrapping)[0] <= deltaRange) throw new GesWireError(GesWireError.invalidDelta, path);
            return value;
        }
        const range = reader.read(deltaWidth, path);
        if (range > deltaRange * 2 || range === deltaRange) throw new GesWireError(GesWireError.invalidDelta, path);
        if (range > deltaRange) {
            const forward = range - deltaRange;
            if (wrapping) return forward >= maxIndex + 1 - held ? held - (maxIndex + 1 - forward) : held + forward;
            if (forward > maxIndex - held) throw new GesWireError(GesWireError.invalidDelta, path);
            return held + forward;
        }
        const backward = deltaRange - range;
        if (backward <= held) return held - backward;
        if (!wrapping) throw new GesWireError(GesWireError.invalidDelta, path);
        return maxIndex + 1 - (backward - held);
    }

    /** Writes a Text as its UTF-8 byte count and bytes; a lone surrogate becomes U+FFFD. */
    static writeText(writer: GesBitWriter, text: string, width: number, maxCount: number, path: string): void {
        const bytes = utf8Encode(text);
        if (bytes.length > maxCount) throw new GesWireError(GesWireError.tooLong, path);
        writer.write(bytes.length, width);
        writer.writeBytes(bytes);
    }

    /** Reads a Text; `current` is returned when it has the same bytes, so a reused field keeps its string. */
    static readText(reader: GesBitReader, width: number, maxCount: number, current: string | undefined, path: string): string {
        const count = reader.read(width, path);
        if (count > maxCount) throw new GesWireError(GesWireError.invalidCount, path);
        reader.require(count * 8, path);
        const bytes = new Uint8Array(count);
        reader.readBytes(bytes, path);
        if (!GesWireRules.isValidUtf8(bytes)) throw new GesWireError(GesWireError.invalidText, path);
        const text = utf8Decode(bytes);
        return current === text ? current : text;
    }

    /**
     * The difference of two indices and whether it is negative; a wrapping field takes the shorter way, and an exact
     * half period is negative.
     * @internal
     */
    static difference(index: number, baseline: number, maxIndex: number, wrapping: boolean): [number, boolean] {
        if (!wrapping) return index < baseline ? [baseline - index, true] : [index - baseline, false];
        const period = maxIndex + 1;
        const forward = index >= baseline ? index - baseline : period - (baseline - index);
        const negative = forward >= period - Math.floor(period / 2);
        return [negative ? period - forward : forward, negative];
    }
}

// The step count of a quantized value, rounded half to even.
function steps(value: number, tenPower: number, numerator: number, path: string): number {
    const quotient = (value * tenPower) / numerator;
    if (quotient > largestSteps || quotient < -largestSteps) throw new GesWireError(GesWireError.outOfRange, path);
    const floor = Math.floor(quotient);
    const fraction = quotient - floor;
    if (fraction > 0.5) return floor + 1;
    if (fraction < 0.5) return floor;
    return floor % 2 === 0 ? floor : floor + 1;
}
