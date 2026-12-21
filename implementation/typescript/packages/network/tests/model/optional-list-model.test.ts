// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Optional and required Lists of generated models: `ges schema generate --model views --language typescript` for
// SchemaGeneration/views.gess and `--model tree` for tree.gess. An optional List stays undefined when it is not given and
// is never replaced by an empty one, since a present empty List means something else: a covering List that a document
// holds is checked against its handler even when it is empty (document.missingArgument), an absent one is not. A required
// List may start empty. test-typescript.sh type-checks this file with the model tsconfig, bundles it and runs it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesValue } from "@gameeventscript/runtime";
import { Bind } from "../../../../Generated/TreeModel.js";
import { UI_Node } from "../../../../Generated/ViewsModel.js";

test("an optional List that is not given stays undefined", () => {
    const node = new UI_Node();
    assert.equal(node.arguments, undefined);
    assert.equal(new UI_Node({}).arguments, undefined);
    assert.equal(new UI_Node({ arguments: undefined }).arguments, undefined);
});

test("toGesValue leaves an absent optional List out and keeps an empty one", () => {
    const absent = new UI_Node().toGesValue();
    assert.equal(absent.customTypeName, "UI_Node");
    assert.equal(absent.asMap!.get("arguments"), undefined);
    const empty = new UI_Node({ arguments: [] }).toGesValue();
    const list = empty.asMap!.get("arguments");
    assert.notEqual(list, undefined);
    assert.deepEqual(list!.listValue, []);
});

test("fromGesValue keeps absent and empty apart in both directions", () => {
    const absent = UI_Node.fromGesValue(new UI_Node().toGesValue());
    assert.equal(absent.arguments, undefined);
    const empty = UI_Node.fromGesValue(new UI_Node({ arguments: [] }).toGesValue());
    assert.deepEqual(empty.arguments, []);
    // Written as nothing, the field is absent; an empty List stays a present List.
    assert.equal(UI_Node.fromGesValue(GesValue.record("UI_Node", [["arguments", GesValue.nothing]])).arguments, undefined);
    assert.deepEqual(UI_Node.fromGesValue(GesValue.record("UI_Node", [["arguments", GesValue.list([])]])).arguments, []);
    assert(UI_Node.fromGesValue(absent.toGesValue()).equals(absent));
    assert(UI_Node.fromGesValue(empty.toGesValue()).equals(empty));
});

test("equals tells an absent optional List from an empty one", () => {
    assert(new UI_Node().equals(new UI_Node()));
    assert(new UI_Node({ arguments: [] }).equals(new UI_Node({ arguments: [] })));
    assert(!new UI_Node().equals(new UI_Node({ arguments: [] })));
    assert(!new UI_Node({ arguments: [] }).equals(new UI_Node()));
    assert(!new UI_Node().toGesValue().equals(new UI_Node({ arguments: [] }).toGesValue()));
});

test("a required List starts empty", () => {
    const bind = new Bind({ name: "root" });
    assert.deepEqual(bind.units, []);
    assert.deepEqual(bind.toGesValue().asMap!.get("units")!.listValue, []);
    assert(Bind.fromGesValue(bind.toGesValue()).equals(bind));
});
