// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GesSchemaEncoder } from "../src/encode.js";

const whiteSpace = "\t\n\v\f\r \x85\xa0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000";

test("every code point is judged like the list of Text", () => {
    for (let code = 0; code <= 0xffff; code++) {
        const text = String.fromCharCode(code);
        assert.equal(GesSchemaEncoder.trimText(text), whiteSpace.includes(text) ? "" : text, code.toString(16));
    }
});

// A pattern such as /\s+$/ takes quadratic time here.
test("long inner runs take linear time", () => {
    const inner = "x" + " ".repeat(2_000_000) + "x";
    assert.equal(GesSchemaEncoder.trimText(inner), inner);
    assert.equal(GesSchemaEncoder.trimText("\n" + inner + "\t"), inner);
});
