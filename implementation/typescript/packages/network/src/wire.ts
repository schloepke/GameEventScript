// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Constants and value codecs of the network wire format (specs/Network.md#wire-format), as C# GesNetworkWire.

/** @internal */
export const minimumPacketBytes = 1200;
/** @internal */
export const maximumPacketBytes = 65535;
/** @internal */
export const maximumTokenBytes = 512;
/** @internal */
export const maximumDetailBytes = 512;
/** @internal */
export const maximumCodeBytes = 64;
/** @internal */
export const maximumRoutes = 64;
/** @internal */
export const maximumBaselineBytes = 1 << 30;
/** @internal */
export const version = 1;
/** @internal */
export const maximumCookieBytes = 64;
/** @internal */
export const maximumTransferBytes = 1 << 30;
/** @internal The largest transfer header: compression byte, ten-byte size varint and SHA-256. */
export const transferHeaderBytes = 43;
/** @internal */
export const hashBytes = 32;
/** @internal */
export const compressionNone = 0;
/** @internal */
export const compressionDeflate = 1;
/** @internal */
export const compressionMaskDeflate = 1;
/** @internal Kinds of a control frame on channel 0. */
export const controlCancel = 1;
/** @internal */
export const controlTick = 2;
/** @internal The mode byte bit of a tick member. */
export const tickMember = 0x80;
/** @internal Packet types. */
export const packetHello = 1;
/** @internal */
export const packetRetry = 2;
/** @internal */
export const packetWelcome = 3;
/** @internal */
export const packetClose = 4;
/** @internal */
export const packetData = 5;
/** @internal */
export const packetSealed = 6;
/** @internal The magic of a hello: "GESN". */
export const magic = 0x4e534547;

/** @internal The bytes of a varint of at most 32 bits. */
export function varintSize(value: number): number {
    let size = 1;
    while (value >= 0x80) {
        value = Math.floor(value / 128);
        size++;
    }
    return size;
}

/** @internal Writes a varint and returns the position after it; also for values up to 2^53. */
export function writeVarint(target: Uint8Array, position: number, value: number): number {
    while (value >= 0x80) {
        target[position++] = (value % 128) | 0x80;
        value = Math.floor(value / 128);
    }
    target[position++] = value;
    return position;
}

/**
 * @internal Reads a canonical varint of at most 32 bits (`maximumBytes` 5) or 64 bits (10) at the cursor. Returns 1
 * and advances the cursor on success, 0 when the bytes end first, -1 when it is not canonical or too long. A 64-bit
 * value beyond 2^53 is inexact, which every limit it is checked against still rejects.
 */
export function readVarint(source: Uint8Array, cursor: { position: number; value: number }, maximumBytes = 5): number {
    let value = 0;
    const start = cursor.position;
    for (let index = 0; index < maximumBytes; index++) {
        if (start + index >= source.length) return 0;
        const current = source[start + index]!;
        if (index === maximumBytes - 1 && current > (maximumBytes === 5 ? 0x0f : 0x01)) return -1;
        value += (current & 0x7f) * 2 ** (7 * index);
        if ((current & 0x80) === 0) {
            if (current === 0 && index > 0) return -1;
            cursor.position = start + index + 1;
            cursor.value = value;
            return 1;
        }
    }
    return -1;
}

/** @internal */
export function writeUInt16(target: Uint8Array, position: number, value: number): void {
    target[position] = value & 0xff;
    target[position + 1] = (value >>> 8) & 0xff;
}

/** @internal */
export function readUInt16(source: Uint8Array, position: number): number {
    return source[position]! | (source[position + 1]! << 8);
}

/** @internal */
export function writeUInt32(target: Uint8Array, position: number, value: number): void {
    target[position] = value & 0xff;
    target[position + 1] = (value >>> 8) & 0xff;
    target[position + 2] = (value >>> 16) & 0xff;
    target[position + 3] = (value >>> 24) & 0xff;
}

/** @internal */
export function readUInt32(source: Uint8Array, position: number): number {
    return (source[position]! | (source[position + 1]! << 8) | (source[position + 2]! << 16) | (source[position + 3]! << 24)) >>> 0;
}

/** @internal */
export function writeUInt64(target: Uint8Array, position: number, value: bigint): void {
    writeUInt32(target, position, Number(value & 0xffffffffn));
    writeUInt32(target, position + 4, Number((value >> 32n) & 0xffffffffn));
}

/** @internal */
export function readUInt64(source: Uint8Array, position: number): bigint {
    return BigInt(readUInt32(source, position)) | (BigInt(readUInt32(source, position + 4)) << 32n);
}

/** @internal The UTF-8 bytes of a string; a lone surrogate becomes U+FFFD. */
export function utf8(text: string): Uint8Array {
    const bytes: number[] = [];
    for (let index = 0; index < text.length; index++) {
        let scalar = text.codePointAt(index)!;
        if (scalar > 0xffff) index++;
        else if (scalar >= 0xd800 && scalar <= 0xdfff) scalar = 0xfffd;
        if (scalar < 0x80) bytes.push(scalar);
        else if (scalar < 0x800) bytes.push(0xc0 | (scalar >> 6), 0x80 | (scalar & 0x3f));
        else if (scalar < 0x10000) bytes.push(0xe0 | (scalar >> 12), 0x80 | ((scalar >> 6) & 0x3f), 0x80 | (scalar & 0x3f));
        else bytes.push(0xf0 | (scalar >> 18), 0x80 | ((scalar >> 12) & 0x3f), 0x80 | ((scalar >> 6) & 0x3f), 0x80 | (scalar & 0x3f));
    }
    return Uint8Array.from(bytes);
}

/** @internal The text of well-formed UTF-8 bytes. */
export function fromUtf8(bytes: Uint8Array): string {
    let text = "";
    let index = 0;
    while (index < bytes.length) {
        const first = bytes[index]!;
        let scalar: number;
        if (first < 0x80) [scalar, index] = [first, index + 1];
        else if (first < 0xe0) [scalar, index] = [((first & 0x1f) << 6) | (bytes[index + 1]! & 0x3f), index + 2];
        else if (first < 0xf0) [scalar, index] = [((first & 0x0f) << 12) | ((bytes[index + 1]! & 0x3f) << 6) | (bytes[index + 2]! & 0x3f), index + 3];
        else [scalar, index] = [((first & 0x07) << 18) | ((bytes[index + 1]! & 0x3f) << 12) | ((bytes[index + 2]! & 0x3f) << 6) | (bytes[index + 3]! & 0x3f), index + 4];
        text += String.fromCodePoint(scalar);
    }
    return text;
}

/** @internal The UTF-8 bytes of a detail, shortened to whole scalars of at most 512 bytes. */
export function detailBytes(detail: string): Uint8Array {
    const bytes = utf8(detail);
    if (bytes.length <= maximumDetailBytes) return bytes;
    let length = maximumDetailBytes;
    while ((bytes[length]! & 0xc0) === 0x80) length--;
    return bytes.slice(0, length);
}

/** @internal Whether the bytes are well-formed UTF-8: no overlong forms, surrogates or scalars above U+10FFFF. */
export function isValidUtf8(bytes: Uint8Array): boolean {
    let index = 0;
    while (index < bytes.length) {
        const lead = bytes[index]!;
        if (lead < 0x80) {
            index++;
            continue;
        }
        let count: number;
        let low = 0x80;
        let high = 0xbf;
        if (lead >= 0xc2 && lead <= 0xdf) count = 1;
        else if (lead >= 0xe0 && lead <= 0xef) {
            count = 2;
            if (lead === 0xe0) low = 0xa0;
            else if (lead === 0xed) high = 0x9f;
        } else if (lead >= 0xf0 && lead <= 0xf4) {
            count = 3;
            if (lead === 0xf0) low = 0x90;
            else if (lead === 0xf4) high = 0x8f;
        } else return false;
        if (index + count >= bytes.length) return false;
        const second = bytes[index + 1]!;
        if (second < low || second > high) return false;
        for (let next = 2; next <= count; next++) if ((bytes[index + next]! & 0xc0) !== 0x80) return false;
        index += count + 1;
    }
    return true;
}
