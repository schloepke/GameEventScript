// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Ranges per power in generated code: `ges schema generate --model radar` and `--wire radar` with `--language typescript`
// for SchemaGeneration/radar.gess. A wire record reads the bytes the C# and Swift tests write, its computed fields derive
// meters, watts and meters per watt, and the model carries the unit. test-typescript.sh type-checks this file with the
// model tsconfig, bundles it and runs it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesQuantityUnit } from "@gameeventscript/runtime";
import { Radar as Model, ScanRange } from "../../../../Generated/RadarModel.js";
import { Radar as Wire } from "../../../../Generated/RadarWire.js";

test("a range per power passes over the wire into the model", () => {
    const bytes = Uint8Array.from([0xd0, 0x47, 0x86, 0x0c, 0x19, 0x00]);
    const wire = new Wire();
    wire.read(bytes);
    assert.deepEqual([wire.power, wire.share, wire.perPower.focus, wire.perPower.full], [2000, 0.25, 0.1, 0.05]);
    assert.deepEqual([wire.range, wire.measured, wire.needed], [125, 0.025, 2000]);
    assert.deepEqual(wire.encoded(), bytes);

    const model = new Model({ power: 2000, share: 0.25, perPower: new ScanRange({ focus: 0.1, full: 0.05 }) });
    assert.deepEqual([model.range, model.measured, model.needed], [125, 0.025, 2000]);
    assert.deepEqual([model.beam.x, model.beam.y, model.spread.x, model.spread.y], [100, 200, 0.025, 0.05]);
    const fields = model.toGesValue().asMap!;
    assert.equal(fields.get("perPower")!.asMap!.get("full")!.unit, GesQuantityUnit.meterPerWatt);
    assert.equal(fields.get("measured")!.unit, GesQuantityUnit.meterPerWatt);
    assert.equal(fields.get("spread")!.unit, GesQuantityUnit.meterPerWatt);
    assert.ok(Model.fromJson(model.toJson()).equals(model));
});
