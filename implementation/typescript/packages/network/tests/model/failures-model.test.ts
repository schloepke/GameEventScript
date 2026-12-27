// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Failures in generated code: `ges schema generate --model failures` and `--wire failures` with `--language typescript` for
// SchemaGeneration/failures.gess. A wire record reads the bytes the C# and Swift tests write and sends the changed parts of a
// failure in a delta; the model converts to GES values and value JSON and refuses what its type does not take.
// test-typescript.sh type-checks this file with the model tsconfig, bundles it and runs it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesMessageArgument, GameEventScriptMessage, GesValue, GesWireError } from "@gameeventscript/runtime";
import {
    Answered,
    Answered_ResultAlternative,
    Lack,
    Obstacle,
    Order as Model,
    Order_PathAlternative,
    Order_PriceAlternative,
    Order_SpeedAlternative,
    Order_StepsItemAlternative,
    Order_TargetAlternative,
    Quote,
} from "../../../../Generated/FailuresModel.js";
import { Order as Wire } from "../../../../Generated/FailuresWire.js";

// GesFailuresGeneratedCodeTests.Bytes of the C# tests.
const hex = "077b427217c6c63603cb363200";
const bytes = Uint8Array.from(hex.match(/../g)!.map((pair) => parseInt(pair, 16)));

function model(): Model {
    return new Model({
        id: 7,
        target: Order_TargetAlternative.failure("gone"),
        path: Order_PathAlternative.failure({ tag: "tooFar", details: new Obstacle({ cell: 9, note: "wall" }) }),
        price: Order_PriceAlternative.failure({ tag: "tooExpensive", details: new Lack({ missing: 12 }) }),
        wish: "late",
        steps: [Order_StepsItemAlternative.boolean(true), Order_StepsItemAlternative.failure({ tag: "blocked" })],
        quote: Quote.failure({ tag: "sold" }),
        best: Quote.failure({ tag: "closed" }),
        speed: Order_SpeedAlternative.quantity(2.5),
    });
}

function refused(code: string, path?: string): (error: unknown) => boolean {
    return (error) => error instanceof GesWireError && error.code === code && (path === undefined || error.path === path);
}

test("an order reads the bytes of the other ports and writes them again", () => {
    const wire = new Wire();
    wire.read(bytes);
    assert.deepEqual([wire.target, wire.targetFailure], ["failure", "gone"]);
    assert.deepEqual([wire.path, wire.pathFailure.tag, wire.pathFailure.details?.note], ["failure", "tooFar", "wall"]);
    assert.deepEqual([wire.priceFailure.details?.missing, wire.wishFailure, wire.quoteFailure.details], [12, "late", undefined]);
    assert.deepEqual(wire.encoded(), bytes);
});

test("a model converts to GES values and value JSON", () => {
    const order = model();
    const fields = order.toGesValue().asMap!;
    const target = fields.get("target")!;
    assert.ok(target.isNothing && target.isFailure);
    assert.equal(target.failureTag, "gone");
    assert.equal(fields.get("path")!.failureDetails.asMap!.get("cell")!.asInteger, 9n);
    assert.ok(order.toJson().includes('{"key":"wish","value":{"tag":"late","type":"Failure"}}'));
    assert.ok(Model.fromJson(order.toJson()).equals(order));
    assert.ok(Model.fromGesValue(order.toStoredValue()).equals(order));
    const other = model();
    other.path = Order_PathAlternative.failure({ tag: "tooFar", details: new Obstacle({ cell: 9 }) });
    assert.ok(!other.equals(order), "Details distinguish two models.");
    other.path = undefined;
    assert.ok(Model.fromGesValue(other.toGesValue()).equals(other), "A plain nothing is no failure.");
    const missing = order.toGesValue().asMap!;
    const withTarget = (value: GesValue): GesValue => GesValue.record("Order", [...missing].map(([key, held]) => [key, key === "target" ? value : held]));
    assert.throws(() => Model.fromGesValue(withTarget(GesValue.nothing)), refused(GesWireError.nothingValue));
    assert.throws(() => Model.fromGesValue(withTarget(GesValue.failure("lost"))), GesWireError);
});

test("a delta sends the changed parts of a failure", () => {
    const [baseline, next, read] = [new Wire(), new Wire(), new Wire()];
    baseline.read(bytes);
    next.read(bytes);
    next.pathFailure.tag = "blocked";
    next.targetFailure = "unseen";
    assert.ok(!next.wireEquals(baseline));
    const delta = next.deltaEncoded(baseline);
    assert.ok(delta.length < 6);
    read.readDelta(delta, baseline);
    assert.ok(read.wireEquals(next));
});

test("a message carries a failure", () => {
    const answered = new Answered({ order: 3, result: Answered_ResultAlternative.failure({ tag: "refused", details: new Obstacle({ cell: 1 }) }) });
    const message = answered.toMessage();
    assert.equal(message.arguments.values[1]!.failureTag, "refused");
    assert.ok(Answered.fromMessage(GameEventScriptMessage.fromJson(message.toJson())).equals(answered));
    const plain = new GameEventScriptMessage("Answered", [new GesMessageArgument("order", GesValue.integer(3n)), new GesMessageArgument("result", GesValue.nothing)]);
    assert.throws(() => Answered.fromMessage(plain), refused(GesWireError.nothingValue, "result"));
});
