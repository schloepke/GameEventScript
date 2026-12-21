// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GesWireRules } from "../src/index.js";
import * as Utf8Module from "../src/utf8.js";

// Internal helpers, which the declarations leave out.
const { utf8Encode, utf8Length } = Utf8Module as unknown as { utf8Encode(text: string): Uint8Array; utf8Length(text: string): number };

// The Int64 path that a quantized value takes beyond 2^53, as in C# and Swift.
function exact(index: number, lower: number, numerator: number, tenPower: number): number {
    return Number(BigInt.asIntN(64, (BigInt(index) + BigInt(lower)) * BigInt(numerator))) / tenPower;
}

test("quantized values match the Int64 product on both sides of 2^53", () => {
    const cases: [number, number, number, number][] = [
        [0, 0, 1, 1],
        [1023, -500, 3, 100],
        [12345, -6789, 7, 1000],
        [2 ** 50, 0, 1, 1e6],
        [2 ** 50, 2 ** 50, 5, 1e3],
        [2 ** 51, -(2 ** 51), 1, 10],
        [2 ** 51, 2 ** 51, 3, 10],
        [2 ** 50 + 1, -3, 9, 1e9],
    ];
    for (const [index, lower, numerator, tenPower] of cases) {
        assert.equal(GesWireRules.quantizedValue(index, lower, numerator, tenPower), exact(index, lower, numerator, tenPower), `${index} ${lower} ${numerator} ${tenPower}`);
    }
});

test("UTF-8 lengths and bytes agree, lone surrogates as U+FFFD", () => {
    const texts = ["", "abc", "ß", "€", "😀", "a😀b", "\ud800", "x\udc00y", "\ud83d", "😀\ud83d", "�"];
    for (const text of texts) {
        const bytes = utf8Encode(text);
        assert.equal(utf8Length(text), bytes.length, JSON.stringify(text));
        assert.equal(GesWireRules.utf8Length(text), bytes.length);
    }
    assert.deepEqual(Array.from(utf8Encode("a😀\ud800")), [0x61, 0xf0, 0x9f, 0x98, 0x80, 0xef, 0xbf, 0xbd]);
});

test("texts are the same on the wire exactly when their bytes are", () => {
    assert.equal(GesWireRules.sameText("abc", "abc"), true);
    assert.equal(GesWireRules.sameText("abc", "abd"), false);
    assert.equal(GesWireRules.sameText("\ud800", "\udc00"), true);
    assert.equal(GesWireRules.sameText("\ud800", "�"), true);
    assert.equal(GesWireRules.sameText("�", "\udbff"), true);
    assert.equal(GesWireRules.sameText("😀", "��"), false);
    assert.equal(GesWireRules.sameText("\u00e9", "e\u0301"), false);
});

test("texts order by Unicode scalar value, also at the boundary pair", () => {
    // UTF-16 order puts U+1F600 before U+FF01; scalar order, which the UTF-8 bytes have too, puts it after.
    for (const prefix of ["", "a", "drone.heavy.unit."]) {
        const pairs: [string, string][] = [
            [prefix + "！", prefix + "😀"],
            [prefix + "", prefix + "\u{10000}"],
            [prefix + "퟿", prefix + ""],
            [prefix + "😀", prefix + "😁"],
            [prefix, prefix + "！"],
        ];
        for (const [less, more] of pairs) {
            assert.ok(GesWireRules.compareText(less, more) < 0, `${less} < ${more}`);
            assert.ok(GesWireRules.compareText(more, less) > 0, `${more} > ${less}`);
            assert.ok(GesWireRules.compareBytes(utf8Encode(less), utf8Encode(more)) < 0);
        }
    }
    const sorted = ["😀", "z", "！", "a😀", "a！", ""].sort(GesWireRules.compareText);
    assert.deepEqual(sorted, ["a！", "a😀", "z", "", "！", "😀"]);
    // A lone surrogate orders by its unit among the surrogates, after every BMP scalar, as in C#.
    assert.ok(GesWireRules.compareText("\ud800", "￿") > 0);
    assert.ok(GesWireRules.compareText("\ud800", "\udc00") < 0);
    assert.ok(GesWireRules.compareText("퟿", "\ud800") < 0);
});
