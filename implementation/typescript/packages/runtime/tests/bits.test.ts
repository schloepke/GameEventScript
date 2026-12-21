// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GesBitReader, GesBitWriter, GesWireRules } from "../src/index.js";

const values = [0, -0, 1, -1, 0.1, -2.5e-308, 5e-324, Number.MAX_VALUE, -Number.MAX_VALUE, Infinity, -Infinity, Math.PI, 2 ** 53 + 2, NaN];

test("binary64 halves write and read the bits of the unsigned 64-bit form at every bit offset", () => {
    for (const value of values) {
        const bits = GesWireRules.binary64Bits(value);
        for (let offset = 0; offset < 8; offset++) {
            const halves = new Uint8Array(9);
            const big = new Uint8Array(9);
            const writer = new GesBitWriter(halves);
            const reference = new GesBitWriter(big);
            writer.write(1, offset);
            reference.write(1, offset);
            writer.writeBinary64(value);
            reference.write(bits, 64);
            assert.equal(writer.finish(), reference.finish());
            assert.deepEqual(halves, big, `${value} at ${offset}`);

            const reader = new GesBitReader(halves);
            reader.read(offset, "");
            const read = reader.readBinary64("x");
            assert.equal(reader.bitPosition, offset + 64);
            if (Number.isNaN(value)) assert.ok(Number.isNaN(read));
            else assert.ok(Object.is(read, value), `${value} at ${offset}`);
        }
    }
});

test("binary64 halves count 64 bits and fail like other reads at the end of the data", () => {
    const counting = GesBitWriter.counting();
    counting.write(1, 3);
    counting.writeBinary64(1.5);
    assert.equal(counting.finish(), 9);
    assert.throws(() => new GesBitWriter(new Uint8Array(7)).writeBinary64(1), { code: "wire.bufferTooSmall" });
    assert.throws(() => new GesBitReader(new Uint8Array(7)).readBinary64("p"), { code: "wire.truncated", path: "p" });
    assert.throws(() => new GesBitReader(new Uint8Array(9), 7).readBinary64("p"), { code: "wire.limitExceeded" });
});
