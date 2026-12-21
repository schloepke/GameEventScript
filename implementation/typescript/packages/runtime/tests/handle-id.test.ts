// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// createHandle and idValue (entry point @gameeventscript/runtime/handle-id). The shared corpus (api.schema-id-values) owns
// the canonical texts; these tests keep the layout reading, the keyed types and the argument checks of the client.

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesHandle, GesQuantityUnit, GesSchemaLayout, GesValue } from "../src/index.js";
import { createHandle, idValue } from "../src/handle-id.js";

// `ges schema layout h.gess --wire default` without its types and roots, of:
//
//     schema :Query as {
//       tags: :List(:Text max 8) max 3
//       state: :Tag(#open, #done) optional
//       price: :Number between 0 and 100 step 0.5 optional
//       page: :Number integer between 1 and 99 default 1
//     }
//     handle @Page with id :Query
//     handle @Steps with id :List(:Quantity(m) between 0m and 10m step 0.5m) max 3
//     handle @Plain with id :Number integer between 0 and 9
//     handle @Note keyed by @Page with part :Number integer between 0 and 9
//     wire schema :World as { page: @Page, steps: @Steps, plain: @Plain, note: @Note }
const layout = GesSchemaLayout.parse(
    '{"layout":1,"roots":[],"parameters":[],"types":[],"handles":[{"name":"Note","hash":"7994bcd644f581d3","form":"keyed","root":"Page","part":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":9,"width":4,"deltaRange":0,"deltaWidth":0,"depends":[]},"version":{"kind":"none"}},{"name":"Page","hash":"af99ed395dcdb799","id":{"kind":"text","tagName":false,"maxCount":202,"width":8,"record":"Query","fields":[{"name":"tags","path":"tags","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"list","dice":false,"maxCount":3,"width":2,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"tags[]","encoding":{"kind":"text","tagName":false,"maxCount":8,"width":4}}}},{"name":"state","path":"state","optional":true,"key":false,"unlabeled":false,"encoding":{"kind":"tag","tags":["open","done"],"width":1}},{"name":"price","path":"price","optional":true,"key":false,"unlabeled":false,"encoding":{"kind":"quantized","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":200,"width":8,"numerator":5,"tenPower":10,"lowerValue":"0x0000000000000000","upperValue":"0x4059000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}},{"name":"page","path":"page","optional":false,"key":false,"unlabeled":false,"default":{"kind":"number","value":"1e0"},"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":1,"maxIndex":98,"width":7,"deltaRange":0,"deltaWidth":0,"depends":[]}}]},"version":{"kind":"none"}},{"name":"Plain","hash":"b2fd6151283265b3","id":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":9,"width":4,"deltaRange":0,"deltaWidth":0,"depends":[]},"version":{"kind":"none"}},{"name":"Steps","hash":"0ccacb714c6cfac4","id":{"kind":"text","tagName":false,"maxCount":16,"width":5,"set":{"kind":"list","dice":false,"maxCount":3,"width":2,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"[]","encoding":{"kind":"quantized","type":"Quantity","unit":"meter","range":true,"wrapping":false,"lower":0,"maxIndex":20,"width":5,"numerator":5,"tenPower":10,"lowerValue":"0x0000000000000000","upperValue":"0x4024000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}}}},"version":{"kind":"none"}}]}',
);

const texts = (items: string[]): GesValue => GesValue.list(items.map((item) => GesValue.text(item)));

test("a record id writes its defaults and sorts its sets", () => {
    const page = createHandle(layout.handleType("Page"), GesValue.record("Query", [["tags", texts(["b", "a", "b"])], ["price", GesValue.float(2.3)]]));
    assert.equal(page.id.textValue, '{"tags":["a","b"],"price":2.5,"page":1}');
    const value = idValue(layout.handleType("Page"), page);
    assert.equal(value.toText(), ':Record("Query", [page: 1, price: 2.5, state: nothing, tags: ["a", "b"]])');
});

test("a set of steps rounds each number and keeps it once", () => {
    const steps = layout.handleType("Steps");
    const m = GesQuantityUnit.meter;
    const handle = createHandle(steps, GesValue.list([GesValue.float(1.6, m), GesValue.float(1.4, m), GesValue.integer(3n, m)]));
    assert.equal(handle.id.textValue, "[1.5,3]");
    assert.equal(idValue(steps, handle).toText(), "[1.5m, 3m]");
});

test("another spelling and a foreign handle are no id", () => {
    const steps = layout.handleType("Steps");
    for (const text of ["[3,1.5]", "[1.5, 3]", "[1.50,3]", "[1.25]"])
        assert.throws(() => idValue(steps, GesHandle.create("Steps", GesValue.text(text))), GesApiError, text);
    assert.throws(() => idValue(steps, GesHandle.create("Page", GesValue.text("[]"))), GesApiError);
    assert.throws(() => createHandle(steps, GesValue.list([GesValue.float(11, GesQuantityUnit.meter)])), GesApiError);
    assert.throws(() => createHandle(steps, GesValue.list([GesValue.float(1)])), GesApiError);
});

test("a Number id is itself and a keyed type's id is its root's", () => {
    const plain = layout.handleType("Plain");
    assert.equal(createHandle(plain, GesValue.integer(7n)).toString(), "@Plain:7");
    assert.throws(() => createHandle(plain, GesValue.integer(10n)), GesApiError);
    assert.throws(() => createHandle(layout.handleType("Note"), GesValue.list([])), GesApiError);
});
