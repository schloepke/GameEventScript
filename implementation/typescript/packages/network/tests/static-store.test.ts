// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesHandle, GesMessageFormatError, GesSchemaLayout, GesValue } from "../../runtime/src/index.js";
import { GesStaticStore, GesStoreError, GesSubscriptionTarget, type GesStoreSource } from "../src/index.js";

const hashA = "a".repeat(64);
const hashB = "0123456789abcdef".repeat(4);

function handle(name: string, id: string): string {
    return `{"id":{"type":"Text","value":"${id}"},"name":"${name}","type":"Handle"}`;
}

function record(name: string, label: string): string {
    return `{"entries":[{"key":"label","value":{"type":"Text","value":"${label}"}}],"name":"${name}","type":"Record"}`;
}

// Two stores of the shape `ges store export` writes, entries deliberately out of id order and with whitespace.
const exported = `{"stores":[
  {"entries":[{"contentHash":"${hashA}","handle":${handle("Unit", "scout")},"state":${record("Unit", "Scout")}},
              {"contentHash":"${hashB}","handle":${handle("Unit", "drone.b")},"state":${record("Unit", "B")}},
              {"contentHash":"${hashA}","handle":${handle("Unit", "drone.a")},"state":${record("Unit", "A")}}],"type":"Unit"},
  {"entries":[{"contentHash":"${hashA}","handle":{"id":{"type":"Number","unit":"","value":"7"},"keyed":true,"name":"Slot","part":{"type":"Text","value":"belt"},"type":"Handle"},"state":${record("Slot", "Belt")}},
              {"contentHash":"${hashA}","handle":{"id":{"type":"Number","unit":"","value":"8"},"keyed":true,"name":"Slot","part":{"type":"Text","value":"belt"},"type":"Handle"},"state":${record("Slot", "Other")}}],
   "root":"Crew","type":"Slot"}],"version":1}`;

test("a static store reads every store of an export in id order", () => {
    const [units, slots] = GesStaticStore.read(exported);
    const source: GesStoreSource = units!;
    assert.equal(source.typeName, "Unit");
    assert.deepEqual(source.entries.map((entry) => entry.id), ["drone.a", "drone.b", "scout"]);
    assert.equal(source.entry("scout")!.value.get("label").textValue, "Scout");
    assert.equal(source.entry(GesHandle.parse("@Unit:drone.b"))!.entryHash[1], 0x23);
    assert.equal(source.entry(GesHandle.parse("@Hull:scout")), undefined);
    assert.equal(source.entry("absent"), undefined);
    assert.deepEqual(source.module("drone").map((entry) => entry.id), ["drone.a", "drone.b"]);
    assert.deepEqual(source.handles().map(String), ["@Unit:drone.a", "@Unit:drone.b", "@Unit:scout"]);
    const entry = units!.entries[0]!;
    assert.equal(entry.encoded.length, 0);
    assert(entry.nativeVersion.isNothing);

    assert.equal(slots!.rootTypeName, "Crew");
    assert.deepEqual(slots!.handles(GesHandle.create("Crew", GesValue.integer(7n))).map(String), ["@Slot:7/belt"]);
    assert.deepEqual(slots!.handles(GesHandle.create("Unit", GesValue.integer(7n))), []);
    assert.equal(slots!.entry("8/belt")!.value.get("label").textValue, "Other");
});

test("with a generation layout, each state holds the computed fields the export leaves out", () => {
    // `ges schema layout unit.gess --root Unit` of:
    //
    //     schema :Unit as { label: :Text max 8, hp: :Number integer between 0 and 100, hurt: :Boolean computed by hp < 50 }
    //     handle @Unit of :Unit with id :Text max 16
    const layout = GesSchemaLayout.parse('{"layout":1,"roots":["Unit"],"parameters":[],"types":[{"name":"Unit","kind":"schema","hash":"dea69fe2dd82fbb6","bindingHash":"5a369c048f62c133","bindingHashDepends":[],"maxByteCount":10,"maxByteCountDepends":[],"fields":[{"name":"label","path":"label","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":8,"width":4}},{"name":"hp","path":"hp","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":100,"width":7,"deltaRange":0,"deltaWidth":0,"depends":[]}}],"computed":[{"name":"hurt","type":"Boolean","unit":"none","optional":false,"canonical":"(less (field hp) (number 5e1))","expression":{"op":"less","type":"Boolean","unit":"none","children":[{"op":"field","type":"Number","unit":"none","path":["hp"]},{"op":"literal","type":"Number","unit":"none","value":"5e1","integer":true}]}}]}]}');
    const state = (hp: number): string =>
        `{"entries":[{"key":"hp","value":{"type":"Number","unit":"","value":"${hp}"}},{"key":"label","value":{"type":"Text","value":"U"}}],"name":"Unit","type":"Record"}`;
    const json = `{"stores":[{"entries":[{"contentHash":"${hashA}","handle":${handle("Unit", "a")},"state":${state(20)}},
        {"contentHash":"${hashA}","handle":${handle("Unit", "b")},"state":${state(80)}}],"type":"Unit"}],"version":1}`;
    const [units] = GesStaticStore.read(json, layout);
    assert.equal(units!.entry("a")!.value.get("hurt").asBoolean, true);
    assert.equal(units!.entry("b")!.value.get("hurt").asBoolean, false);
    assert.equal(units!.entry("b")!.value.get("hp").integerValue, 80n);
    // Without a layout the states stay as exported.
    assert.equal(GesStaticStore.read(json)[0]!.entry("a")!.value.get("hurt").isNothing, true);
});

test("a model layout derives the same computed fields as a generation layout", () => {
    // `ges schema layout unit.gess --model view` and `--root Unit` of:
    //
    //     model(view) schema :Unit as {
    //       kind: :Tag(#text, #image),
    //       hp: :Number integer between 0 and 100,
    //       items: :List(:Number integer between 0 and 9) max 4,
    //       isText: :Boolean computed by kind = #text,
    //       itemCount: :Number computed by items[:count],
    //       hurt: :Boolean computed by hp < 50
    //     }
    //     handle @Unit of :Unit with id :Text max 16
    const model = GesSchemaLayout.parse('{"model":1,"roots":["Unit"],"types":[{"name":"Unit","hash":"688fc77e307aee84","fields":[{"name":"kind","path":"kind","optional":false,"key":false,"type":{"kind":"tag","tags":["text","image"],"max":null}},{"name":"hp","path":"hp","optional":false,"key":false,"type":{"kind":"number","type":"Number","unit":"none","integer":true,"wrapping":false,"lower":"0e0","upper":"1e2","step":null}},{"name":"items","path":"items","optional":false,"key":false,"type":{"kind":"list","max":4,"element":{"name":"[]","path":"items[]","type":{"kind":"number","type":"Number","unit":"none","integer":true,"wrapping":false,"lower":"0e0","upper":"9e0","step":null}}}}],"computed":[{"name":"isText","type":"Boolean","unit":"none","optional":false,"canonical":"(equal (field kind) (tag text))","expression":{"op":"equal","type":"Boolean","unit":"none","children":[{"op":"field","type":"Tag","unit":"none","path":["kind"]},{"op":"literal","type":"Tag","unit":"none","value":"text","integer":false}]}},{"name":"itemCount","type":"Number","unit":"none","optional":false,"canonical":"(count (field items))","expression":{"op":"count","type":"Number","unit":"none","children":[{"op":"field","type":"List","unit":"none","path":["items"]}]}},{"name":"hurt","type":"Boolean","unit":"none","optional":false,"canonical":"(less (field hp) (number 5e1))","expression":{"op":"less","type":"Boolean","unit":"none","children":[{"op":"field","type":"Number","unit":"none","path":["hp"]},{"op":"literal","type":"Number","unit":"none","value":"5e1","integer":true}]}}]}],"handles":[{"name":"Unit","hash":"3d81135a9ae8b3e1","state":"Unit","version":"none","id":{"kind":"text","max":16}}]}');
    const generation = GesSchemaLayout.parse('{"layout":1,"roots":["Unit"],"parameters":[],"types":[{"name":"Unit","kind":"schema","hash":"688fc77e307aee84","bindingHash":"7828a0dd92b56800","bindingHashDepends":[],"maxByteCount":4,"maxByteCountDepends":[],"fields":[{"name":"kind","path":"kind","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"tag","tags":["text","image"],"width":1}},{"name":"hp","path":"hp","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":100,"width":7,"deltaRange":0,"deltaWidth":0,"depends":[]}},{"name":"items","path":"items","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"list","dice":false,"maxCount":4,"width":3,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"items[]","encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":9,"width":4,"deltaRange":0,"deltaWidth":0,"depends":[]}}}}],"computed":[{"name":"isText","type":"Boolean","unit":"none","optional":false,"canonical":"(equal (field kind) (tag text))","expression":{"op":"equal","type":"Boolean","unit":"none","children":[{"op":"field","type":"Tag","unit":"none","path":["kind"]},{"op":"literal","type":"Tag","unit":"none","value":"text","integer":false}]}},{"name":"itemCount","type":"Number","unit":"none","optional":false,"canonical":"(count (field items))","expression":{"op":"count","type":"Number","unit":"none","children":[{"op":"field","type":"List","unit":"none","path":["items"]}]}},{"name":"hurt","type":"Boolean","unit":"none","optional":false,"canonical":"(less (field hp) (number 5e1))","expression":{"op":"less","type":"Boolean","unit":"none","children":[{"op":"field","type":"Number","unit":"none","path":["hp"]},{"op":"literal","type":"Number","unit":"none","value":"5e1","integer":true}]}}]}]}');
    assert.equal(model.isModel, true);
    assert.equal(generation.isModel, false);
    const number = (value: number): string => `{"type":"Number","unit":"","value":"${value}"}`;
    const state = (kind: string, hp: number, items: number[]): string =>
        `{"entries":[{"key":"hp","value":${number(hp)}},{"key":"items","value":{"type":"List","items":[${items.map(number).join(",")}]}},` +
        `{"key":"kind","value":{"type":"Tag","value":"${kind}"}}],"name":"Unit","type":"Record"}`;
    const json = `{"stores":[{"entries":[{"contentHash":"${hashA}","handle":${handle("Unit", "a")},"state":${state("text", 20, [1, 2, 3])}},
        {"contentHash":"${hashA}","handle":${handle("Unit", "b")},"state":${state("image", 80, [])}}],"type":"Unit"}],"version":1}`;
    const [fromModel] = GesStaticStore.read(json, model);
    const [fromGeneration] = GesStaticStore.read(json, generation);
    const a = fromModel!.entry("a")!.value;
    const b = fromModel!.entry("b")!.value;
    assert.equal(a.get("isText").asBoolean, true);
    assert.equal(a.get("itemCount").integerValue, 3n);
    assert.equal(a.get("hurt").asBoolean, true);
    assert.equal(b.get("isText").asBoolean, false);
    assert.equal(b.get("itemCount").integerValue, 0n);
    assert.equal(b.get("hurt").asBoolean, false);
    for (const id of ["a", "b"]) assert(fromModel!.entry(id)!.value.equals(fromGeneration!.entry(id)!.value));
    // A model layout describes no wire encoding.
    assert.throws(() => model.schema("Unit"), GesApiError);
    assert.throws(() => model.handleType("Unit"), GesApiError);
    assert.throws(() => model.reachedHandles("Unit"), GesApiError);
    assert.throws(() => GesSchemaLayout.parse('{"model":2,"roots":[],"types":[]}'), GesApiError);
});

test("requests answer at once, listeners never hear, changes are read-only", () => {
    const units = GesStaticStore.read(exported)[0]!;
    let heard = 0;
    const stop = units.listen(() => heard++);
    assert.deepEqual(units.fetch("drone").map((entry) => entry.id), ["drone.a", "drone.b"]);
    assert.equal(units.fetch("").length, 3);
    assert.throws(() => units.fetch("x".repeat(257)), GesApiError);
    assert.deepEqual(units.resolve([GesHandle.parse("@Unit:scout"), GesHandle.parse("@Unit:gone")]).map((found) => found?.id), ["scout", undefined]);
    assert.throws(() => units.resolve([GesHandle.parse("@Hull:scout")]), GesApiError);
    assert.equal(units.subscribe(GesSubscriptionTarget.store("Unit")), true);
    assert.equal(units.subscription(GesSubscriptionTarget.store("Unit")), "accepted");
    assert.equal(units.subscribe(GesSubscriptionTarget.store("Hull")), false);
    // The export holds the full states: their schema's name is the view it shows, another one is not.
    assert.equal(units.subscribe(GesSubscriptionTarget.store("Unit", "Unit")), true);
    assert.equal(units.subscribe(GesSubscriptionTarget.store("Unit", "UnitPublic")), false);
    assert.equal(units.subscription(GesSubscriptionTarget.store("Unit", "UnitPublic")), "none");
    units.unsubscribe(GesSubscriptionTarget.store("Unit"));
    const readOnly = (error: unknown): boolean => error instanceof GesStoreError && error.code === "store.readOnly";
    assert.throws(() => units.requestChange(1, [{ verb: "set", typeName: "Unit", entry: GesHandle.parse("@Unit:scout"), field: "label", operand: GesValue.text("X") }]), readOnly);
    assert.throws(() => units.compensate(1), readOnly);
    stop();
    assert.equal(heard, 0);
});

test("an invalid export fails with a message code", () => {
    const code = (expected: string) => (error: unknown): boolean => error instanceof GesMessageFormatError && error.code === expected;
    const store = (entries: string, extra = ""): string => `{"stores":[{"entries":[${entries}],"type":"Unit"${extra}}],"version":1}`;
    const entry = (id: string, hash = hashA): string => `{"contentHash":"${hash}","handle":${handle("Unit", id)},"state":${record("Unit", id)}}`;
    assert.equal(GesStaticStore.read(store(entry("a"))).length, 1);
    assert.throws(() => GesStaticStore.read("{"), code("message.invalidJson"));
    assert.throws(() => GesStaticStore.read(`{"stores":[],"version":1,"stores":[]}`), code("message.invalidJson"));
    assert.throws(() => GesStaticStore.read(`{"stores":[],"version":2}`), code("message.unsupportedVersion"));
    assert.throws(() => GesStaticStore.read(`{"stores":[]}`), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(`{"stores":[],"version":1,"extra":0}`), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(entry("a"), `,"note":"x"`)), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(entry("a") + "," + entry("a"))), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(entry("a", "abc"))), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(entry("a", hashA.toUpperCase()))), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(`{"contentHash":"${hashA}","handle":${handle("Hull", "a")},"state":${record("Unit", "a")}}`)), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(`{"contentHash":"${hashA}","handle":{"type":"Text","value":"a"},"state":${record("Unit", "a")}}`)), code("message.invalidValue"));
    assert.throws(() => GesStaticStore.read(store(`{"contentHash":"${hashA}","handle":${handle("Unit", "a")},"state":{"type":"Number","value":"1"}}`)), code("message.invalidValue"));
    const twice = `{"stores":[{"entries":[],"type":"Unit"},{"entries":[],"type":"Unit"}],"version":1}`;
    assert.throws(() => GesStaticStore.read(twice), code("message.invalidValue"));
});
