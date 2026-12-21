// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Unicode scalar and name rules shared by the value model. JavaScript strings are UTF-16; for well-formed text, equal
// scalar sequences are equal code-unit sequences, so `===` is scalar equality. Only the order differs: UTF-16 sorts the
// supplementary planes before U+E000..U+FFFF, scalar order after them.

/** Orders text by Unicode scalar value: negative, zero or positive. */
export function scalarCompare(left: string, right: string): number {
    if (left === right) return 0;
    const length = left.length < right.length ? left.length : right.length;
    for (let i = 0; i < length; i++) {
        let a = left.charCodeAt(i);
        let b = right.charCodeAt(i);
        if (a === b) continue;
        // Surrogates (D800..DFFF) stand for scalars above FFFF, so they sort after E000..FFFF.
        if (a >= 0xd800 && b >= 0xd800) {
            a = a >= 0xe000 ? a - 0x800 : a + 0x2000;
            b = b >= 0xe000 ? b - 0x800 : b + 0x2000;
        }
        return a - b;
    }
    return left.length - right.length;
}

/** Whether text has no unpaired UTF-16 surrogate. */
export function isWellFormed(text: string): boolean {
    return !/[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/.test(text);
}

/** The number of Unicode scalars of well-formed text. */
export function scalarCount(text: string): number {
    let count = text.length;
    for (let i = 0; i < text.length; i++) {
        const unit = text.charCodeAt(i);
        if (unit >= 0xd800 && unit < 0xdc00) count--;
    }
    return count;
}

/** A lowercase-starting ASCII name of letters and digits: a field, tag or argument label. */
export function isLowerName(text: string): boolean {
    return /^[a-z][A-Za-z0-9]*$/.test(text);
}

/** An ASCII type or message name: segments that each start uppercase, joined by single underscores. */
export function isUpperName(text: string): boolean {
    return /^[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*$/.test(text);
}

/** Removes surrounding ASCII spaces and tabs. */
export function trimSpaces(text: string): string {
    return text.replace(/^[ \t]+|[ \t]+$/g, "");
}

/** Quotes a GES text literal by doubling embedded double quotes. */
export function quoted(text: string): string {
    return '"' + text.replace(/"/g, '""') + '"';
}

/** Mixes one 32-bit word into a running hash. */
export function mix(hash: number, word: number): number {
    return Math.imul(hash ^ word, 0x01000193) ^ (hash >>> 15);
}

/** Mixes the code units of text into a running hash; equal text hashes equally. */
export function mixText(hash: number, text: string): number {
    hash = mix(hash, text.length);
    for (let i = 0; i < text.length; i++) hash = Math.imul(hash ^ text.charCodeAt(i), 0x01000193);
    return hash;
}
