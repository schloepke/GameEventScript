// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Fixed Lists of generated models: `ges schema generate --model fills --language typescript` for
// SchemaGeneration/fills.gess. A value that leaves out a List of exactly n elements gets n copies of its default, as the
// value path fills it, for a tag default too. test-typescript.sh type-checks this file with the model tsconfig, bundles it
// and runs it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesValue } from "@gameeventscript/runtime";
import { Gear } from "../../../../Generated/FillsModel.js";

test("a fixed List left out of a value is filled with its default", () => {
    for (const value of [GesValue.record("Gear", []), GesValue.map([])]) {
        const gear = Gear.fromGesValue(value);
        assert.deepEqual(gear.weapons, ["none", "none"]);
        assert.deepEqual(gear.ranks, ["guest", "guest"]);
        assert.deepEqual(gear.marks, ["mark", "mark"]);
        assert.deepEqual(gear.flags, [true, true, true]);
        assert.deepEqual(gear.levels, [3, 3]);
        assert.deepEqual(gear.scales, [0.5, 0.5]);
        assert.deepEqual(gear.names, ["-", "-"]);
        assert.ok(gear.equals(new Gear()));
        const weapons = gear.toGesValue().asMap!.get("weapons")!.listValue!;
        assert.deepEqual(weapons.map((tag) => tag.toJson()), [GesValue.tag("none").toJson(), GesValue.tag("none").toJson()]);
    }
});
