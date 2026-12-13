// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Computed fields in the client: GesSchemaValues.decode and GesSchemaLayout.withComputedFields derive them from the
// expressions the generation layout carries, nested records first, and decodeState leaves them out. The shared corpus
// checks the evaluation rules (capability schema-computed); these tests pin the API paths around it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesQuantityUnits, GesSchemaLayout, GesSchemaValues, GesValue } from "../src/index.js";
import { GesSchemaEncoder } from "../src/encode.js";

// `ges schema layout profile.gess --root Profile` of:
//
//     schema :ProfileCard as { name: :Text max 16 }
//     schema :Loadout as { name: :Text max 16, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }
//     schema :Profile as {
//       card: :ProfileCard
//       let maxFavorites be 8
//       favorites: :List(:Loadout) max maxFavorites
//       canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites
//     }
//     handle @Profile of :Profile with id :Number integer between 0 and 7
const layout = GesSchemaLayout.parse('{"layout":1,"roots":["Profile"],"parameters":[],"types":[{"name":"Loadout","kind":"schema","hash":"0608ace92a760568","bindingHash":"c316ef870e99b766","bindingHashDepends":[],"maxByteCount":18,"maxByteCountDepends":[],"fields":[{"name":"name","path":"name","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":16,"width":5}},{"name":"weight","path":"weight","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"quantized","type":"Quantity","unit":"kilogram","range":true,"wrapping":false,"lower":0,"maxIndex":100,"width":7,"numerator":1,"tenPower":1,"lowerValue":"0x0000000000000000","upperValue":"0x4059000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}}],"computed":[{"name":"heavy","type":"Boolean","unit":"none","optional":false,"canonical":"(greater (field weight) (quantity kilogram 1e1))","expression":{"op":"greater","type":"Boolean","unit":"none","children":[{"op":"field","type":"Number","unit":"kilogram","path":["weight"]},{"op":"literal","type":"Number","unit":"kilogram","value":"1e1","integer":true}]}}]},{"name":"Profile","kind":"schema","hash":"e5a058ee70cfaba3","bindingHash":"72a648d245cfb22e","bindingHashDepends":[],"maxByteCount":158,"maxByteCountDepends":[],"fields":[{"name":"card","path":"card","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"schema","name":"ProfileCard"}},{"name":"favorites","path":"favorites","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"list","dice":false,"maxCount":8,"width":4,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"favorites[]","encoding":{"kind":"schema","name":"Loadout"}}}}],"constants":[{"name":"maxFavorites","type":"Number","unit":"none","value":"8e0","integer":true}],"computed":[{"name":"canAddFavorite","type":"Boolean","unit":"none","optional":false,"canonical":"(less (count (field favorites)) (number 8e0))","expression":{"op":"less","type":"Boolean","unit":"none","children":[{"op":"count","type":"Number","unit":"none","children":[{"op":"field","type":"List","unit":"none","path":["favorites"]}]},{"op":"literal","type":"Number","unit":"none","value":"8e0","integer":true}]}}]},{"name":"ProfileCard","kind":"schema","hash":"436f3cb75eb953ad","bindingHash":"85eb4cb28ea738a7","bindingHashDepends":[],"maxByteCount":17,"maxByteCountDepends":[],"fields":[{"name":"name","path":"name","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":16,"width":5}}]}]}');

const kilogram = GesQuantityUnits.parseTypeName("kilogram")!;
const loadout = (name: string, weight: number): GesValue =>
    GesValue.record("Loadout", [["name", GesValue.text(name)], ["weight", GesValue.integer(BigInt(weight), kilogram)]]);
const profile = (count: number): GesValue =>
    GesValue.record("Profile", [
        ["card", GesValue.record("ProfileCard", [["name", GesValue.text("Ada")]])],
        ["favorites", GesValue.list(Array.from({ length: count }, (_, index) => loadout("l" + index, index * 4)))],
    ]);

test("decoding derives computed fields, which change with the stored fields they read", () => {
    const schema = layout.schema("Profile");
    for (const [count, expected] of [[0, true], [2, true], [7, true], [8, false]] as const) {
        const decoded = GesSchemaValues.decode(schema, GesSchemaEncoder.encode(schema, profile(count)));
        assert.equal(decoded.asMap!.get("canAddFavorite")?.asBoolean, expected, String(count));
        // Nested records hold theirs too: 4 kg * index is heavy above 10 kg.
        const heavy = decoded.asMap!.get("favorites")!.listValue!.map((item) => item.asMap!.get("heavy")?.asBoolean);
        assert.deepEqual(heavy, Array.from({ length: count }, (_, index) => index * 4 > 10));
    }
});

test("decodeState leaves computed fields out and withComputedFields adds them to a stored value", () => {
    const schema = layout.schema("Profile");
    const stored = GesSchemaValues.decodeState(schema, GesSchemaEncoder.encode(schema, profile(8)));
    assert.equal(stored.asMap!.get("canAddFavorite"), undefined);
    assert.ok(stored.equals(profile(8)));
    const derived = layout.withComputedFields(stored);
    assert.equal(derived.asMap!.get("canAddFavorite")?.asBoolean, false);
    assert.ok(derived.equals(GesSchemaValues.decode(schema, GesSchemaEncoder.encode(schema, profile(8)))));
    // A computed field the value already holds is derived again, and a value of no layout type stays as it is.
    assert.equal(layout.withComputedFields(GesValue.record("Profile", [...profile(3).asMap!].concat([["canAddFavorite", GesValue.boolean(false)]]))).asMap!.get("canAddFavorite")?.asBoolean, true);
    const other = GesValue.record("Other", [["count", GesValue.integer(1n)]]);
    assert.equal(layout.withComputedFields(other), other);
});
