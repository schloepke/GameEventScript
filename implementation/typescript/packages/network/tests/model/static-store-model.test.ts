// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The static store with generated models: the export the C# CLI writes from conformance/fixtures/StoreExport
// (scripts/compare-store-export.py keeps it current and equal to the Swift CLI's), read through GesStaticStore, and its
// states converted by the models that `ges schema generate --model store --language typescript` generates for
// SchemaGeneration/stores.gess. test-typescript.sh type-checks this file with its own tsconfig, which maps the package
// names to the sources, bundles it with esbuild and runs it with the export's path as its argument.

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import process from "node:process";
import test from "node:test";
import { GesHandle, GesQuantityUnit, GesValue } from "@gameeventscript/runtime";
import { GesStaticStore, GesStoreError } from "@gameeventscript/network";
import { Hull, Unit } from "../../../../Generated/StoreModel.js";

const stores = GesStaticStore.read(readFileSync(process.argv[2]!, "utf8"));

function store(name: string): GesStaticStore {
    return stores.find((candidate) => candidate.typeName === name)!;
}

function hex(bytes: Uint8Array): string {
    return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

test("the export holds every store of the fixture in type order", () => {
    assert.deepEqual(stores.map((candidate) => candidate.typeName), ["Crew", "Hull", "Slot", "Unit"]);
    assert.deepEqual(store("Crew").entries.map((entry) => entry.id), ["-3", "12", "7"]);
    assert.deepEqual(store("Slot").entries.map((entry) => entry.id), ["-3/belt", "7/'left hand'", "7/belt"]);
    // Ids order by scalar value: U+FF01 before U+1F600, which UTF-16 code units would put first.
    assert.deepEqual(store("Unit").entries.map((entry) => entry.id), ["'b c'", "'！'", "'😀'", "drone.gnabblo", "scout"]);
    assert.deepEqual(store("Slot").handles(GesHandle.create("Crew", GesValue.integer(7n))).map(String), ["@Slot:7/'left hand'", "@Slot:7/belt"]);
    // A default applied by the read, and an optional field left out.
    const ada = store("Crew").entry("-3")!.value;
    assert.equal(ada.get("rank").integerValue, 1n);
    assert(ada.get("note").isNothing);
});

test("generated models read the states, and versions are the content hashes", () => {
    const hulls = store("Hull");
    const heavy = Hull.fromGesValue(hulls.entry("hull.heavy")!.value);
    assert.equal(heavy.name, "Heavy Hull");
    assert.equal(heavy.armor, 300);
    const units = store("Unit");
    const drone = units.entry(GesHandle.parse("@Unit:drone.gnabblo"))!;
    const model = Unit.fromGesValue(drone.value);
    assert.equal(model.name, "Gnabblo");
    assert.equal(model.speed, 80.25);
    assert.equal(model.look?.icon, "g");
    assert.deepEqual(model.escorts.map((escort) => escort.toGesHandle().toString()), ["@Unit:scout"]);
    // A pinned reference carries the content hash of the entry it names.
    const pinned = model.hull.toGesHandle();
    assert.equal(pinned.identity.toString(), "@Hull:hull.heavy");
    assert.equal(hex(pinned.version.bytesValue!), hex(hulls.entry(pinned)!.entryHash));
    // A type versioned by hash(#ges) carries the content hash as the entry handle's version.
    assert.equal(hex(drone.handle.version.bytesValue!), hex(drone.entryHash));
    assert.equal(drone.value.get("speed").unit, GesQuantityUnit.meterPerSecond);
    // The models convert back to the states the export holds.
    assert(model.toGesValue().equals(drone.value));
    assert(Unit.fromGesValue(units.entry("'b c'")!.value).escorts.length === 2);
    assert.throws(() => units.requestChange(1, []), (error: unknown) => error instanceof GesStoreError && error.code === GesStoreError.readOnly);
});
