// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// UTF-8 without TextEncoder/TextDecoder, which ES2022 does not declare: the runtime needs no DOM or Node types.

/** @internal The number of UTF-8 bytes of a string; a lone surrogate counts as U+FFFD. */
export function utf8Length(text: string): number {
    let length = text.length;
    for (let index = 0; index < text.length; index++) {
        const unit = text.charCodeAt(index);
        if (unit < 0x80) continue;
        if (unit < 0x800) {
            length += 1;
            continue;
        }
        if (unit >= 0xd800 && unit <= 0xdbff && index + 1 < text.length) {
            const low = text.charCodeAt(index + 1);
            if (low >= 0xdc00 && low <= 0xdfff) {
                // Two units, four bytes.
                length += 2;
                index++;
                continue;
            }
        }
        length += 2;
    }
    return length;
}

/** @internal The UTF-8 bytes of a string, whose number the caller may know; a lone surrogate becomes U+FFFD. */
export function utf8Encode(text: string, length = utf8Length(text)): Uint8Array {
    const bytes = new Uint8Array(length);
    let position = 0;
    for (let index = 0; index < text.length; index++) {
        let scalar = text.charCodeAt(index);
        if (scalar < 0x80) {
            bytes[position++] = scalar;
            continue;
        }
        if (scalar >= 0xd800 && scalar <= 0xdbff && index + 1 < text.length) {
            const low = text.charCodeAt(index + 1);
            if (low >= 0xdc00 && low <= 0xdfff) {
                scalar = 0x10000 + ((scalar - 0xd800) << 10) + (low - 0xdc00);
                index++;
            }
        }
        if (scalar >= 0xd800 && scalar <= 0xdfff) scalar = 0xfffd;
        if (scalar < 0x800) {
            bytes[position++] = 0xc0 | (scalar >> 6);
            bytes[position++] = 0x80 | (scalar & 0x3f);
        } else if (scalar < 0x10000) {
            bytes[position++] = 0xe0 | (scalar >> 12);
            bytes[position++] = 0x80 | ((scalar >> 6) & 0x3f);
            bytes[position++] = 0x80 | (scalar & 0x3f);
        } else {
            bytes[position++] = 0xf0 | (scalar >> 18);
            bytes[position++] = 0x80 | ((scalar >> 12) & 0x3f);
            bytes[position++] = 0x80 | ((scalar >> 6) & 0x3f);
            bytes[position++] = 0x80 | (scalar & 0x3f);
        }
    }
    return bytes;
}

/** @internal The string of well-formed UTF-8 bytes; the caller validated them. */
export function utf8Decode(bytes: Uint8Array): string {
    let text = "";
    let index = 0;
    while (index < bytes.length) {
        const first = bytes[index]!;
        let scalar: number;
        if (first < 0x80) {
            scalar = first;
            index += 1;
        } else if (first < 0xe0) {
            scalar = ((first & 0x1f) << 6) | (bytes[index + 1]! & 0x3f);
            index += 2;
        } else if (first < 0xf0) {
            scalar = ((first & 0x0f) << 12) | ((bytes[index + 1]! & 0x3f) << 6) | (bytes[index + 2]! & 0x3f);
            index += 3;
        } else {
            scalar = ((first & 0x07) << 18) | ((bytes[index + 1]! & 0x3f) << 12) | ((bytes[index + 2]! & 0x3f) << 6) | (bytes[index + 3]! & 0x3f);
            index += 4;
        }
        text += String.fromCodePoint(scalar);
    }
    return text;
}
