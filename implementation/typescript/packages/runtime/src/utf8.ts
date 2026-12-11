// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// UTF-8 without TextEncoder/TextDecoder, which ES2022 does not declare: the runtime needs no DOM or Node types.

/** @internal The UTF-8 bytes of a string; a lone surrogate becomes U+FFFD. */
export function utf8Encode(text: string): Uint8Array {
    const bytes: number[] = [];
    for (let index = 0; index < text.length; index++) {
        let scalar = text.charCodeAt(index);
        if (scalar >= 0xd800 && scalar <= 0xdbff && index + 1 < text.length) {
            const low = text.charCodeAt(index + 1);
            if (low >= 0xdc00 && low <= 0xdfff) {
                scalar = 0x10000 + ((scalar - 0xd800) << 10) + (low - 0xdc00);
                index++;
            }
        }
        if (scalar >= 0xd800 && scalar <= 0xdfff) scalar = 0xfffd;
        if (scalar < 0x80) bytes.push(scalar);
        else if (scalar < 0x800) bytes.push(0xc0 | (scalar >> 6), 0x80 | (scalar & 0x3f));
        else if (scalar < 0x10000) bytes.push(0xe0 | (scalar >> 12), 0x80 | ((scalar >> 6) & 0x3f), 0x80 | (scalar & 0x3f));
        else bytes.push(0xf0 | (scalar >> 18), 0x80 | ((scalar >> 12) & 0x3f), 0x80 | ((scalar >> 6) & 0x3f), 0x80 | (scalar & 0x3f));
    }
    return Uint8Array.from(bytes);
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
