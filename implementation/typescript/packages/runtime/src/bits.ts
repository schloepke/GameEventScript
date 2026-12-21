// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The bit primitives of the schema wire format (specs/Schemas.md#bit-primitives): least significant bit first,
// little-endian bytes, the last byte padded with zero bits. C# GesBitWriter/GesBitReader and Swift Bits.swift keep a
// 64-bit word; JavaScript has no unsigned 64-bit integer, so these write and read the buffer directly, byte by byte.
// Widths up to 53 bits travel as `number`, wider ones (up to 64) as `bigint`.

import { GesApiError, GesWireError } from "./errors.js";

const twoTo32 = 4294967296;

// The view through which a binary64 moves as two 32-bit halves, without a bigint.
const halves = new DataView(new ArrayBuffer(8));

/**
 * Writes bit fields into a buffer, or only counts the bytes they need ({@link GesBitWriter.counting}). Generated
 * schema code and the delta conversion build on it.
 */
export class GesBitWriter {
    private readonly buffer: Uint8Array;
    private isCounting: boolean;
    private position = 0;
    private required = 0;

    /** Creates a writer that fills the buffer from its first byte. */
    constructor(buffer: Uint8Array) {
        this.buffer = buffer;
        this.isCounting = false;
    }

    /** A writer without a buffer that only counts: {@link GesBitWriter.requiredByteCount} tells the bytes needed. */
    static counting(): GesBitWriter {
        const writer = new GesBitWriter(new Uint8Array(0));
        writer.isCounting = true;
        return writer;
    }

    /** The bytes a buffer needs for everything a counting writer was given. */
    get requiredByteCount(): number {
        return this.required;
    }

    /** The number of bits written so far. */
    get bitPosition(): number {
        return this.position;
    }

    /**
     * Writes the lowest `width` bits of the value, 0 to 64; a `number` holds at most 53 bits. A write past the end of
     * the buffer fails with `wire.bufferTooSmall`.
     */
    write(value: number | bigint, width: number): void {
        if (width === 0) return;
        if (typeof value === "bigint") {
            const masked = BigInt.asUintN(64, value);
            this.write32(Number(masked & 0xffffffffn), Math.min(width, 32));
            if (width > 32) this.write32(Number(masked >> 32n), width - 32);
            return;
        }
        if (width <= 32) {
            this.write32(value, width);
            return;
        }
        if (width > 53) throw new GesApiError("A number holds at most 53 bits; write wider values as a bigint.");
        this.write32(value % twoTo32 >>> 0, 32);
        this.write32(Math.floor(value / twoTo32), width - 32);
    }

    /** Writes the 64 bits of a binary64, as `write` writes its bits as an unsigned integer, without a bigint. */
    writeBinary64(value: number): void {
        halves.setFloat64(0, value, true);
        this.write32(halves.getUint32(0, true), 32);
        this.write32(halves.getUint32(4, true), 32);
    }

    /** Writes whole bytes, eight bits each. */
    writeBytes(bytes: Uint8Array): void {
        if (this.isCounting) {
            this.position += bytes.length * 8;
            this.note();
            return;
        }
        for (const value of bytes) this.write32(value, 8);
    }

    /** Sets a bit that was written already, such as a change bit of a delta written before its fields. */
    setBit(bit: number): void {
        if (this.isCounting) return;
        this.buffer[bit >>> 3]! |= 1 << (bit & 7);
    }

    /** Goes back to an earlier bit position; the bits after it are dropped. */
    rewind(bit: number): void {
        this.position = bit;
    }

    /** Pads the last byte with zero bits and returns the number of bytes written. */
    finish(): number {
        const bytes = Math.ceil(this.position / 8);
        if (this.isCounting) {
            this.position = bytes * 8;
            this.note();
            return bytes;
        }
        const rest = this.position & 7;
        if (rest !== 0) {
            if (bytes > this.buffer.length) throw new GesWireError(GesWireError.bufferTooSmall, "");
            this.buffer[bytes - 1]! &= (1 << rest) - 1;
        }
        this.position = bytes * 8;
        return bytes;
    }

    private note(): void {
        const bytes = Math.ceil(this.position / 8);
        if (bytes > this.required) this.required = bytes;
    }

    // Writes up to 32 bits: each touched byte keeps the bits before the position and takes the new ones.
    private write32(value: number, width: number): void {
        if (this.isCounting) {
            this.position += width;
            this.note();
            return;
        }
        let rest = width === 32 ? value >>> 0 : (value >>> 0) & ((1 << width) >>> 0) - 1;
        let left = width;
        while (left > 0) {
            const index = this.position >>> 3;
            if (index >= this.buffer.length) throw new GesWireError(GesWireError.bufferTooSmall, "");
            const shift = this.position & 7;
            const take = Math.min(8 - shift, left);
            const mask = (1 << take) - 1;
            this.buffer[index] = (this.buffer[index]! & ((1 << shift) - 1)) | ((rest & mask) << shift);
            rest >>>= take;
            left -= take;
            this.position += take;
        }
    }
}

/**
 * Reads bit fields from bytes, optionally up to a byte limit: reading beyond the data fails with `wire.truncated`,
 * beyond the limit with `wire.limitExceeded`.
 */
export class GesBitReader {
    private readonly data: Uint8Array;
    private readonly bitCount: number;
    private readonly limited: boolean;
    private bit = 0;

    /** Creates a reader of the data; `byteLimit` bounds how much of it may be read. */
    constructor(data: Uint8Array, byteLimit = Number.MAX_SAFE_INTEGER) {
        this.data = data;
        this.bitCount = Math.min(data.length, byteLimit) * 8;
        this.limited = data.length > byteLimit;
    }

    /** The number of bits read so far. */
    get bitPosition(): number {
        return this.bit;
    }

    /** The bits left before the data or the limit ends. */
    get remainingBits(): number {
        return this.bitCount - this.bit;
    }

    /** Reads a field of `width` bits, 0 to 53, as a `number`; the path names it in an error. */
    read(width: number, path: string): number {
        if (width === 0) return 0;
        if (width > 53) throw new GesApiError("A number holds at most 53 bits; read wider values with readBig.");
        this.require(width, path);
        if (width <= 32) return this.read32(width);
        const low = this.read32(32);
        return this.read32(width - 32) * twoTo32 + low;
    }

    /** Reads a field of `width` bits, 0 to 64, as an unsigned `bigint`. */
    readBig(width: number, path: string): bigint {
        if (width === 0) return 0n;
        this.require(width, path);
        if (width <= 32) return BigInt(this.read32(width));
        const low = this.read32(32);
        return (BigInt(this.read32(width - 32)) << 32n) | BigInt(low);
    }

    /** Reads the 64 bits of a binary64 written by `writeBinary64`, without a bigint. */
    readBinary64(path: string): number {
        this.require(64, path);
        halves.setUint32(0, this.read32(32), true);
        halves.setUint32(4, this.read32(32), true);
        return halves.getFloat64(0, true);
    }

    /** Fills the destination with bytes, eight bits each. */
    readBytes(destination: Uint8Array, path: string): void {
        this.require(destination.length * 8, path);
        for (let index = 0; index < destination.length; index++) destination[index] = this.read32(8);
    }

    /** Fails like reading when the data ends before these bits do. */
    require(bits: number, path: string): void {
        if (this.bit + bits > this.bitCount) throw new GesWireError(this.limited ? GesWireError.limitExceeded : GesWireError.truncated, path);
    }

    /** Moves to a bit position. */
    seek(bit: number): void {
        this.bit = bit;
    }

    /** Checks that the padding bits up to the next byte are zero and returns the number of bytes read. */
    finish(): number {
        const rest = -this.bit & 7;
        if (rest > 0 && this.read(rest, "") !== 0) throw new GesWireError(GesWireError.invalidPadding, "");
        return this.bit / 8;
    }

    private read32(width: number): number {
        let value = 0;
        let done = 0;
        while (done < width) {
            const shift = this.bit & 7;
            const take = Math.min(8 - shift, width - done);
            const bits = (this.data[this.bit >>> 3]! >>> shift) & ((1 << take) - 1);
            value += bits * 2 ** done;
            done += take;
            this.bit += take;
        }
        return value;
    }
}
