// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// GesChangeBase.of (entry point @gameeventscript/runtime/encode). The shared corpus (api.change-bases) owns its vectors;
// these tests keep what its transport cannot spell, −0, and the layout and argument checks of the client.

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesSchemaLayout, GesValue } from "../src/index.js";
import { GesChangeBase } from "../src/encode.js";

// `ges schema layout motion.gess --root Game --root Motion` of:
//
//     schema :Motion as { speed: :Number between -1 and 1, turn: :Number between -1 and 1 }
//     schema :Hidden as { x: :Number integer between 0 and 9 }
//     wire schema :Tick as { tick: :Number integer between 0 and 255 }
//     handle @Mover of :Motion with id :Number integer between 0 and 255
//     handle @Ghost of :Hidden with id :Number integer between 0 and 255
//     handle @Marker with id :Number integer between 0 and 255
//     network :Game as {
//       server publishes :Tick latest
//       server owns @Mover
//       server owns @Ghost
//       server owns @Marker
//     }
const layout = GesSchemaLayout.parse(
    '{"layout":1,"roots":["Game","Tick","Motion"],"parameters":[],"types":[{"name":"Motion","kind":"schema","hash":"5b18f7d3da22898f","bindingHash":"37431ec91b70cc17","bindingHashDepends":[],"maxByteCount":17,"maxByteCountDepends":[],"fields":[{"name":"speed","path":"speed","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"float","type":"Number","unit":"none","range":true,"width":64,"lowerValue":"0xbff0000000000000","upperValue":"0x3ff0000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}},{"name":"turn","path":"turn","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"float","type":"Number","unit":"none","range":true,"width":64,"lowerValue":"0xbff0000000000000","upperValue":"0x3ff0000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}}]},{"name":"Tick","kind":"schema","hash":"eed367f1b488b228","bindingHash":"d0a197bf58f5d666","bindingHashDepends":[],"maxByteCount":2,"maxByteCountDepends":[],"fields":[{"name":"tick","path":"tick","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":255,"width":8,"deltaRange":0,"deltaWidth":0,"depends":[]}}]}],"handles":[{"name":"Ghost","hash":"a7939eac6fc5ad95","state":"Hidden","id":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":255,"width":8,"deltaRange":0,"deltaWidth":0,"depends":[]},"version":{"kind":"none"}},{"name":"Marker","hash":"e4e9b1ab0056a69e","id":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":255,"width":8,"deltaRange":0,"deltaWidth":0,"depends":[]},"version":{"kind":"none"}},{"name":"Mover","hash":"ebf11f8721ef74c7","state":"Motion","id":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":255,"width":8,"deltaRange":0,"deltaWidth":0,"depends":[]},"version":{"kind":"none"}}],"networks":[{"name":"Game","hash":"56ff2d971b12275b","routes":[{"index":0,"side":"server","verb":"publishes","root":"Tick","class":"latest","rateMicroseconds":0}],"owners":[{"side":"server","handle":"Ghost"},{"side":"server","handle":"Marker"},{"side":"server","handle":"Mover"}]}]}',
);

const motion = (speed: number): GesValue => GesValue.record("Motion", [["speed", GesValue.float(speed)], ["turn", GesValue.float(0.5)]]);

test("-0 has the base of 0", () => {
    assert.deepEqual(GesChangeBase.of(layout, "Mover", motion(-0), { field: "speed" }), { kind: "bytes", bytes: new Uint8Array(8) });
    assert.deepEqual(GesChangeBase.of(layout, "Mover", motion(0), { field: "speed" }), { kind: "bytes", bytes: new Uint8Array(8) });
    const whole = GesChangeBase.of(layout, "Mover", motion(-0));
    assert.equal(whole?.kind, "hash");
    assert.deepEqual(whole, GesChangeBase.of(layout, "Mover", motion(0)));
});

test("the layout must hold the handle type and its state", () => {
    assert.throws(() => GesChangeBase.of(layout, "Missing", motion(0)), GesApiError);
    assert.throws(() => GesChangeBase.of(layout, "Ghost", GesValue.record("Hidden", [["x", GesValue.integer(1n)]])), /--root Hidden/);
    assert.throws(() => GesChangeBase.of(layout, "Marker", GesValue.nothing), GesApiError);
});

test("arguments are checked", () => {
    assert.throws(() => GesChangeBase.of(layout, "Mover", motion(0), { field: "speed", index: -1 }), GesApiError);
    assert.throws(() => GesChangeBase.of(layout, "Mover", motion(0), { field: "speed", index: 1.5 }), GesApiError);
    assert.throws(() => GesChangeBase.of(layout, "Mover", motion(0), { index: 1 }), GesApiError);
    assert.throws(() => GesChangeBase.of(layout, "Mover", GesValue.record("Other", [["speed", GesValue.float(0)]])), GesApiError);
    assert.throws(() => GesChangeBase.of(layout, "Mover", GesValue.record("Motion", [["speed", GesValue.float(0.5)]])), /lacks 'turn'/);
    assert.notEqual(GesChangeBase.of(layout, "Mover", GesValue.record("Motion", [["speed", GesValue.float(0.5)]]), { field: "speed" }), undefined);
    assert.deepEqual(GesChangeBase.of(layout, "Mover", GesValue.nothing, { field: "speed" }), { kind: "absent" });
});
