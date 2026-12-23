// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The value rules of the schema wire format that generated code calls with constants, as C# GesWireRules and Swift
// WireRules.swift: UTF-8 and tag checks, quantization, wrapped indices, the range form of a `delta within` field and
// Text. Indices are `number`s, exact up to 2^53, which covers every quantized field (at most 2^51 steps).

import type { GesBitReader, GesBitWriter } from "./bits.js";
import { GesWireError } from "./errors.js";
import { scalarCompare } from "./text.js";
import { utf8Decode, utf8Encode, utf8Length } from "./utf8.js";

// 2^50, the largest step count of a quantized value.
const largestSteps = 1125899906842624;

// The view through which binary64 values and their bits convert.
const scratch = new DataView(new ArrayBuffer(8));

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
        // Below 2^53 the number product is exact, and a larger one cannot round down into the safe range.
        const product = (index + lower) * numerator;
        if (Number.isSafeInteger(product)) return product / tenPower;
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
        const count = utf8Length(text);
        if (count > maxCount) throw new GesWireError(GesWireError.tooLong, path);
        writer.write(count, width);
        if (count === text.length) writer.writeAscii(text);
        else writer.writeBytes(utf8Encode(text, count));
    }

    /** Reads a Text; `current` is returned when it has the same bytes, so a reused field keeps its string. */
    static readText(reader: GesBitReader, width: number, maxCount: number, current: string | undefined, path: string): string {
        const count = reader.read(width, path);
        if (count > maxCount) throw new GesWireError(GesWireError.invalidCount, path);
        reader.require(count * 8, path);
        const ascii = reader.readAscii(count, current);
        if (ascii.length === count) return ascii;
        const bytes = new Uint8Array(count - ascii.length);
        reader.readBytes(bytes, path);
        if (!GesWireRules.isValidUtf8(bytes)) throw new GesWireError(GesWireError.invalidText, path);
        const text = ascii + utf8Decode(bytes);
        return current === text ? current : text;
    }

    /** Writes a tag name without `#` as its UTF-8 byte count and bytes; `wire.invalidTag` when it is no tag name. */
    static writeTagName(writer: GesBitWriter, text: string, width: number, maxCount: number, path: string): void {
        if (utf8Length(text) > maxCount) throw new GesWireError(GesWireError.tooLong, path);
        if (!isTagText(text)) throw new GesWireError(GesWireError.invalidTag, path);
        writer.write(text.length, width);
        writer.writeAscii(text);
    }

    /** Reads a tag name without `#`; `current` is returned when it has the same bytes. */
    static readTagName(reader: GesBitReader, width: number, maxCount: number, current: string | undefined, path: string): string {
        const count = reader.read(width, path);
        if (count > maxCount) throw new GesWireError(GesWireError.invalidCount, path);
        reader.require(count * 8, path);
        const text = reader.readAscii(count, current);
        reader.seek(reader.bitPosition + (count - text.length) * 8);
        if (text.length < count || !isTagText(text)) throw new GesWireError(GesWireError.invalidTag, path);
        return text;
    }

    /** Writes Bytes as their count and the bytes; `wire.tooLong` beyond the maximum. */
    static writeBytes(writer: GesBitWriter, bytes: Uint8Array, width: number, maxCount: number, path: string): void {
        if (bytes.length > maxCount) throw new GesWireError(GesWireError.tooLong, path);
        writer.write(bytes.length, width);
        writer.writeBytes(bytes);
    }

    /** Reads Bytes into a new array. */
    static readBytes(reader: GesBitReader, width: number, maxCount: number, path: string): Uint8Array {
        const count = reader.read(width, path);
        if (count > maxCount) throw new GesWireError(GesWireError.invalidCount, path);
        reader.require(count * 8, path);
        const bytes = new Uint8Array(count);
        reader.readBytes(bytes, path);
        return bytes;
    }

    /** The bits of a binary64 as an unsigned 64-bit integer. */
    static binary64Bits(value: number): bigint {
        scratch.setFloat64(0, value, true);
        return scratch.getBigUint64(0, true);
    }

    /** The binary64 of 64 bits. */
    static binary64(bits: bigint): number {
        scratch.setBigUint64(0, BigInt.asUintN(64, bits), true);
        return scratch.getFloat64(0, true);
    }

    /**
     * The UTF-8 bytes of a Text or tag-name key, checked as writing it checks them: `wire.tooLong` beyond the maximum and
     * `wire.invalidTag` for a tag name that breaks the grammar.
     */
    static keyBytes(text: string, maxCount: number, tagName: boolean, path: string): Uint8Array {
        const bytes = utf8Encode(text);
        if (bytes.length > maxCount) throw new GesWireError(GesWireError.tooLong, path);
        if (tagName && !GesWireRules.isTagName(bytes)) throw new GesWireError(GesWireError.invalidTag, path);
        return bytes;
    }

    /** Reads the UTF-8 bytes of a Text or tag-name key and checks them as reading the Text does. */
    static readKeyBytes(reader: GesBitReader, width: number, maxCount: number, tagName: boolean, path: string): Uint8Array {
        const count = reader.read(width, path);
        if (count > maxCount) throw new GesWireError(GesWireError.invalidCount, path);
        reader.require(count * 8, path);
        const bytes = new Uint8Array(count);
        reader.readBytes(bytes, path);
        if (tagName ? !GesWireRules.isTagName(bytes) : !GesWireRules.isValidUtf8(bytes)) throw new GesWireError(tagName ? GesWireError.invalidTag : GesWireError.invalidText, path);
        return bytes;
    }

    /** The text of well-formed UTF-8 bytes. */
    static textOf(bytes: Uint8Array): string {
        return utf8Decode(bytes);
    }

    /** Compares bytes, which for UTF-8 is Unicode scalar order with a prefix first: below 0, 0 when equal, or above 0. */
    static compareBytes(a: Uint8Array, b: Uint8Array): number {
        const shared = Math.min(a.length, b.length);
        for (let index = 0; index < shared; index++) if (a[index] !== b[index]) return a[index]! < b[index]! ? -1 : 1;
        return a.length - b.length;
    }

    /** Sets the bits of a count written as zeros before, such as the count of a keyed list's delta section. */
    static setCount(writer: GesBitWriter, countBit: number, count: number, width: number): void {
        for (let bit = 0; bit < width; bit++) if (Math.floor(count / 2 ** bit) % 2 === 1) writer.setBit(countBit + bit);
    }

    /**
     * Compares two texts: below 0, 0 when they are the same string, or above 0. Well-formed texts compare in Unicode scalar
     * order, which is the order of their UTF-8 bytes. A lone surrogate compares by its UTF-16 unit after every scalar of the
     * Basic Multilingual Plane, among the scalars above U+FFFF, as in the C# port: such text orders consistently, but the
     * order is otherwise unspecified (specs/Semantics/Determinism.md#text-order). Unlike {@link GesWireRules.sameText}, which
     * sees the U+FFFD a lone surrogate writes, only the same string compares equal, so a Map keyed by the string agrees with it.
     */
    static compareText(a: string, b: string): number {
        return a === b ? 0 : scalarCompare(a, b);
    }

    /** The number of UTF-8 bytes of a text. */
    static utf8Length(text: string): number {
        return utf8Length(text);
    }

    /** Whether two texts write the same UTF-8 bytes, which lone surrogates make possible for different strings. */
    static sameText(a: string, b: string): boolean {
        if (a === b) return true;
        // Different strings without surrogates write different bytes; a lone surrogate writes U+FFFD, which can meet one.
        if (!hasSurrogate(a) && !hasSurrogate(b)) return false;
        return GesWireRules.sameBytes(utf8Encode(a), utf8Encode(b));
    }

    /** Whether two byte arrays hold the same bytes. */
    static sameBytes(a: Uint8Array, b: Uint8Array): boolean {
        if (a.length !== b.length) return false;
        for (let index = 0; index < a.length; index++) if (a[index] !== b[index]) return false;
        return true;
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

function isTagText(text: string): boolean {
    for (let index = 0; index < text.length; index++) {
        const unit = text.charCodeAt(index);
        if (!((unit >= 0x61 && unit <= 0x7a) || (index > 0 && ((unit >= 0x30 && unit <= 0x39) || (unit >= 0x41 && unit <= 0x5a))))) return false;
    }
    return text !== "";
}

function hasSurrogate(text: string): boolean {
    for (let index = 0; index < text.length; index++) {
        const unit = text.charCodeAt(index);
        if (unit >= 0xd800 && unit <= 0xdfff) return true;
    }
    return false;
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
