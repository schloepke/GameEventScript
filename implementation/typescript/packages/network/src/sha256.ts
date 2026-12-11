// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// SHA-256 (FIPS 180-4) of a transfer's data. The session is synchronous, and Web Crypto's digest is asynchronous, so
// the client computes it itself.

const k = new Uint32Array([
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3,
    0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
    0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
    0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
]);

const w = new Uint32Array(64);

/** @internal Writes the SHA-256 of the data into the first 32 bytes of the target. */
export function sha256(data: Uint8Array, target: Uint8Array): void {
    const h = new Uint32Array([0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19]);
    const tail = new Uint8Array(128);
    // The last one or two blocks hold the rest of the data, the 0x80 marker and the bit length.
    const fullBlocks = Math.floor(data.length / 64);
    const rest = data.length - fullBlocks * 64;
    tail.set(data.subarray(fullBlocks * 64));
    tail[rest] = 0x80;
    const tailBlocks = rest + 9 > 64 ? 2 : 1;
    const bits = data.length * 8;
    const view = new DataView(tail.buffer);
    view.setUint32(tailBlocks * 64 - 8, Math.floor(bits / 4294967296));
    view.setUint32(tailBlocks * 64 - 4, bits >>> 0);
    for (let block = 0; block < fullBlocks; block++) compress(h, data, block * 64);
    for (let block = 0; block < tailBlocks; block++) compress(h, tail, block * 64);
    for (let index = 0; index < 8; index++) {
        target[index * 4] = h[index]! >>> 24;
        target[index * 4 + 1] = (h[index]! >>> 16) & 0xff;
        target[index * 4 + 2] = (h[index]! >>> 8) & 0xff;
        target[index * 4 + 3] = h[index]! & 0xff;
    }
}

function compress(h: Uint32Array, bytes: Uint8Array, offset: number): void {
    for (let index = 0; index < 16; index++) {
        const at = offset + index * 4;
        w[index] = (bytes[at]! << 24) | (bytes[at + 1]! << 16) | (bytes[at + 2]! << 8) | bytes[at + 3]!;
    }
    for (let index = 16; index < 64; index++) {
        const a = w[index - 15]!;
        const b = w[index - 2]!;
        const s0 = ((a >>> 7) | (a << 25)) ^ ((a >>> 18) | (a << 14)) ^ (a >>> 3);
        const s1 = ((b >>> 17) | (b << 15)) ^ ((b >>> 19) | (b << 13)) ^ (b >>> 10);
        w[index] = w[index - 16]! + s0 + w[index - 7]! + s1;
    }
    let a = h[0]!;
    let b = h[1]!;
    let c = h[2]!;
    let d = h[3]!;
    let e = h[4]!;
    let f = h[5]!;
    let g = h[6]!;
    let hh = h[7]!;
    for (let index = 0; index < 64; index++) {
        const s1 = ((e >>> 6) | (e << 26)) ^ ((e >>> 11) | (e << 21)) ^ ((e >>> 25) | (e << 7));
        const choose = (e & f) ^ (~e & g);
        const first = (hh + s1 + choose + k[index]! + w[index]!) | 0;
        const s0 = ((a >>> 2) | (a << 30)) ^ ((a >>> 13) | (a << 19)) ^ ((a >>> 22) | (a << 10));
        const majority = (a & b) ^ (a & c) ^ (b & c);
        const second = (s0 + majority) | 0;
        hh = g;
        g = f;
        f = e;
        e = (d + first) | 0;
        d = c;
        c = b;
        b = a;
        a = (first + second) | 0;
    }
    h[0] = h[0]! + a;
    h[1] = h[1]! + b;
    h[2] = h[2]! + c;
    h[3] = h[3]! + d;
    h[4] = h[4]! + e;
    h[5] = h[5]! + f;
    h[6] = h[6]! + g;
    h[7] = h[7]! + hh;
}
