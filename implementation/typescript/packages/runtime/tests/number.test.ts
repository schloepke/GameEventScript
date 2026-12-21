// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { formatFloat, readNumberText } from "../src/number.js";
import { GesValue } from "../src/index.js";

test("binary64 spellings follow specs/MessageFormat.md#number-writing", () => {
    const cases: [number, string][] = [
        [12345678901234568, "12345678901234568"],
        [0.0001, "0.0001"],
        [1e17, "1e17"],
        [1e16, "10000000000000000"],
        [1.5e-5, "1.5e-5"],
        [5e-324, "5e-324"],
        [1.7976931348623157e308, "1.7976931348623157e308"],
        [0.1, "0.1"],
        [-0.5, "-0.5"],
        [123.456, "123.456"],
        [1.25e21, "1.25e21"],
        [9007199254740993e3, "9.007199254740993e18"],
        [1234567890123456.7, "1234567890123456.8"],
        [0, "0"],
        [-0, "0"],
        [Infinity, "Infinity"],
        [-Infinity, "-Infinity"],
    ];
    for (const [value, text] of cases) assert.equal(formatFloat(value), text, String(value));
});

test("value JSON writes integral binary64 Numbers as exact integers", () => {
    assert.equal(GesValue.float(12345678901234568).toJson(), '{"value":{"type":"Number","unit":"","value":"12345678901234568"},"version":1}');
    assert.equal(GesValue.float(1e17).integerValue, 100000000000000000n);
    assert.equal(GesValue.float(1e19).toJson(), '{"value":{"type":"Number","unit":"","value":"1e19"},"version":1}');
    assert.equal(GesValue.float(-1e-7).toJson(), '{"value":{"type":"Number","unit":"","value":"-1e-7"},"version":1}');
});

test("numeric text reads exact Int64 values or rounds once to binary64", () => {
    assert.equal(readNumberText("9223372036854775807"), 9223372036854775807n);
    assert.equal(readNumberText("-9223372036854775808"), -9223372036854775808n);
    assert.equal(readNumberText("9223372036854775808"), 9223372036854775808);
    assert.equal(readNumberText("1e3"), 1000n);
    assert.equal(readNumberText("1.50e1"), 15n);
    assert.equal(readNumberText("1_000"), 1000n);
    assert.equal(readNumberText(" \t12\t "), 12n);
    assert.equal(readNumberText("+0x7f_FF"), 0x7fffn);
    assert.equal(readNumberText("-0x10"), -16n);
    assert.equal(readNumberText("0.1"), 0.1);
    assert.equal(readNumberText("1e400"), Infinity);
    assert.equal(readNumberText("-Infinity"), -Infinity);
    assert.equal(readNumberText("-0.0"), 0n);
    assert.equal(readNumberText("1e-400"), 0);
    // Halfway between two binary64 values rounds to even, from the exact decimal.
    assert.equal(readNumberText("9007199254740993"), 9007199254740993n);
    assert.equal(readNumberText("9007199254740993.0e0"), 9007199254740993n);
    assert.equal(readNumberText("90071992547409930000.5"), 90071992547409930000);
    for (const invalid of ["", "NaN", "1.", ".5", "1__0", "_1", "1_", "1e", "0x", "0X1", "0x8000000000000000", "-0x8000000000000000", "1m", "5%", "1,000", "inf"]) {
        assert.equal(readNumberText(invalid), undefined, invalid);
    }
});

test("signed zero and infinities normalize as in every port", () => {
    assert.ok(GesValue.float(-0).equals(GesValue.integer(0n)));
    assert.equal(GesValue.float(-0).integerValue, 0n);
    assert.ok(Object.is(GesValue.percentage(-0).floatValue, 0));
    assert.ok(Object.is(GesValue.vector(-0, 0, -0).x, 0));
    assert.ok(GesValue.float(NaN).isNothing);
    assert.ok(GesValue.vector(1, NaN).isNothing);
    const infinite = GesValue.percentage(Infinity);
    assert.equal(infinite.floatValue, Infinity);
    assert.equal(infinite.toText(), "Infinity");
    assert.ok(infinite.equals(GesValue.float(Infinity)));
    assert.equal(GesValue.float(-Infinity, 2).toJson(), '{"value":{"type":"Number","unit":"m","value":"-Infinity"},"version":1}');
    assert.ok(GesValue.floatRange(0, Infinity).isNothing);
});
