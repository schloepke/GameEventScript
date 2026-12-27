// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import {
    GameEventScriptMessage,
    GesApiError,
    GesBytecodeTypeKind,
    GesHandle,
    GesHandlerSet,
    GesMessageArgument,
    GesMessageError,
    GesMessageSignature,
    GesQuantityUnit,
    GesQuantityUnits,
    GesTypeReference,
    GesValue,
} from "../src/index.js";

test("handle text forms read back to equal handles", () => {
    const forms = [
        "@Drone:7",
        "@Drone:-7~120",
        "@Drone:drone.gnabblo~#latest",
        "@Drone:'7'~'v ''1'''",
        "@Drone:'a b'/part.x",
        "@UnitSlot:drone.gnabblo~" + "3f".repeat(20) + "/1",
        "@Stats:3/7~12",
        "@Stats:3/'a//b'",
        "@Stats:3/a/b",
        "@Drone:" + "ab".repeat(32).slice(0, 10),
    ];
    for (const text of forms) assert.equal(GesHandle.parse(text).toString(), text, text);
    const keyed = GesHandle.parse("@Stats:3/7~12");
    assert.ok(keyed.isKeyed);
    assert.equal(keyed.version.integerValue, 12n);
    const attached = GesHandle.parse("@Slot:3~12/7");
    assert.ok(!attached.isKeyed && attached.hasPart && attached.hasVersion);
    // Equality, hashing and order ignore the version, ref and projection.
    assert.ok(GesHandle.parse("@Drone:7~1").equals(GesHandle.parse("@Drone:7~#x").withProjection("View")));
    assert.equal(GesHandle.parse("@Drone:7~1").hashCode(), GesHandle.parse("@Drone:7").hashCode());
    assert.equal(GesHandle.parse("@Drone:7").id.valueKind, GesBytecodeTypeKind.integer);
    assert.equal(GesHandle.parse("@Drone:07").id.textValue, "07");
    assert.equal(GesHandle.create("Drone", GesValue.text("7")).toString(), "@Drone:'7'");
    assert.equal(GesHandle.create("Drone", GesValue.text("")).toString(), "@Drone:''");
    for (const invalid of ["", "@drone:1", "@Drone", "@Drone:", "@Drone:1~", "@Drone:1~2/3~4", "@Drone:1 ", "@Drone:'a", "@Drone:1~#Bad", "@Drone:1//x", "@Drone:99999999999999999999"]) {
        assert.throws(() => GesHandle.parse(invalid), GesApiError, invalid);
    }
});

test("handles order by type name, id kind and value, then part", () => {
    const sorted = ["@A:1", "@A:2", "@A:10", "@A:a", "@A:b", "@A:b/1", "@A:b/x", "@B:0"].map((text) => GesHandle.parse(text));
    const shuffled = [sorted[5]!, sorted[2]!, sorted[7]!, sorted[0]!, sorted[4]!, sorted[6]!, sorted[1]!, sorted[3]!];
    assert.deepEqual(shuffled.sort(GesHandle.compare).map(String), sorted.map(String));
});

test("maps order Text keys by Unicode scalar and keep the last duplicate", () => {
    const map = GesValue.map([
        ["￿", GesValue.integer(1n)],
        ["\u{1F600}", GesValue.integer(2n)],
        ["a", GesValue.integer(3n)],
        ["a", GesValue.integer(4n)],
    ]).asMap!;
    assert.deepEqual(Array.from(map, ([key]) => key), ["a", "￿", "\u{1F600}"]);
    assert.equal(map.get("a")!.integerValue, 4n);
    assert.equal(GesValue.text("\u{1F600}x").length, 2);
    assert.throws(() => GesValue.text("\ud800"), GesApiError);
    assert.throws(() => GesValue.map([["\udc00", GesValue.nothing]]), GesApiError);
});

test("flags, lengths and conversions match the other ports", () => {
    assert.ok(GesValue.text("TrUe").asBoolean);
    assert.ok(GesValue.text("1").asBoolean);
    assert.ok(!GesValue.text("yes").asBoolean);
    assert.ok(!GesValue.text("").hasValue);
    assert.ok(GesValue.integer(0n).hasValue && !GesValue.integer(0n).asBoolean);
    assert.equal(GesValue.dice([1, 6, 3]).asInteger, 10n);
    assert.deepEqual(GesValue.dice([1, 6, 3]).asDice, [6, 3, 1]);
    assert.equal(GesValue.float(1e300).asInteger, 9223372036854775807n);
    assert.equal(GesValue.float(-2.9).asInteger, -2n);
    assert.equal(GesValue.text("x").asInteger, 0n);
    assert.equal(GesValue.integerRange(1n, -9223372036854775808n, -1n).length, 2147483647);
    assert.ok(GesValue.integerRange(1n, 0n).equals(GesValue.integerRange(5n, 6n, 0n)));
    assert.ok(GesValue.floatRange(1, 3, 1).integerRangeValue !== undefined);
    assert.equal(GesValue.floatRange(0, 1, 0.5).length, 3);
    assert.equal(GesValue.vector(1, 2, 3, GesQuantityUnit.meter).get("y").toText(), "2m");
    assert.equal(GesValue.record("Unit", [["hp", GesValue.integer(3n)]]).get("hp").integerValue, 3n);
    assert.ok(GesValue.text("a").get("x").isNothing);
});

test("language text quotes nested Text and spaces handler labels", () => {
    const handler = new GesMessageSignature("Done", ["value", "_", null]);
    assert.equal(handler.signatureId, "Done(value,_,_)");
    assert.equal(GesValue.handler(handler).toText(), ":Handler(Done(value, _, _))");
    assert.equal(new GesHandlerSet([new GesMessageSignature("SetLevel", ["level"]), new GesMessageSignature("Stop")]).toString(), ":HandlerSet(SetLevel(level), Stop())");
    assert.equal(GesValue.list([GesValue.text('say "hi"'), GesValue.percentage(0.125)]).toText(), '[\"say \"\"hi\"\"\", 12.5%]');
    assert.equal(GesValue.map([]).toText(), "[:]");
    assert.equal(GesValue.map([["Key", GesValue.tag("t")], ["ok", GesValue.boolean(true)]]).toText(), '["Key": #t, ok: true]');
    assert.equal(GesValue.bytes([10, 255]).toText(), ':Bytes("0aff")');
    assert.equal(GesValue.floatRange(0, 1, 0.25).toText(), ":Range(from: 0, to: 1, step: 0.25)");
    const message = new GameEventScriptMessage("Hit", [new GesMessageArgument("target", GesValue.text("x"))], ["crit"]);
    assert.equal(GesValue.message(message).toText(), ':Message(Hit(target: "x") with #crit)');
    assert.equal(message.toString(), "Hit(target: x) with #crit");
});

test("messages normalize names, labels and tags", () => {
    const message = new GameEventScriptMessage("\tHit ", [new GesMessageArgument(" target ", GesValue.nothing), new GesMessageArgument(null, GesValue.nothing)], [" #crit", "crit"]);
    assert.equal(message.signatureId, "Hit(target,_)");
    assert.deepEqual(message.tags, ["crit"]);
    assert.ok(message.hasTag("#crit"));
    assert.deepEqual(message.withTags(["fast", "crit"]).tags, ["crit", "fast"]);
    const reason = (body: () => unknown): string => {
        try {
            body();
        } catch (error) {
            if (error instanceof GesMessageError) return error.reason;
        }
        return "none";
    };
    assert.equal(reason(() => new GameEventScriptMessage("")), "emptyMessageName");
    assert.equal(reason(() => new GameEventScriptMessage("initialization")), "invalidName");
    assert.equal(reason(() => new GameEventScriptMessage("hit")), "invalidName");
    assert.equal(reason(() => new GameEventScriptMessage("Hit", [], ["Bad"])), "invalidTag");
    assert.equal(reason(() => new GesMessageArgument("Bad", GesValue.nothing)), "invalidParameterName");
    assert.equal(reason(() => new GesMessageSignature("Hit", ["a", "a"])), "duplicateArgumentName");
    const signature = new GesMessageSignature("Hit", ["target", "_"]);
    assert.ok(signature.matches(signature.makeMessage([GesValue.nothing, GesValue.nothing])!));
    assert.equal(signature.makeMessage([GesValue.nothing]), undefined);
    assert.equal(new GesMessageSignature("undeliverable").makeMessage([]), undefined);
    assert.equal(GesMessageSignature.makeSignatureId(" Hit", ["", "a"]), "Hit(_,a)");
});

test("type references read their canonical text", () => {
    assert.equal(GesTypeReference.parse(":Quantity(m/s^2)").text, ":Quantity(m/s²)");
    assert.equal(GesTypeReference.parse(":Quantity(none)").text, ":Number");
    assert.equal(GesTypeReference.parse(":Quantity(J/(kg*K))").unit, GesQuantityUnit.joulePerKilogramKelvin);
    assert.equal(GesTypeReference.parse("@Drone(:DroneView)").projection, "DroneView");
    assert.equal(GesTypeReference.parse(":Unit_Weapon").kind, "custom");
    const list = GesTypeReference.parse(":List( :List(@Drone(:View))  exactly\t2 ) max 3");
    assert.equal(list.text, ":List(:List(@Drone(:View)) exactly 2) max 3");
    assert.equal(list.kind, "list");
    assert.equal(list.max, 3);
    assert.equal(list.isExact, false);
    assert.equal(list.element?.isExact, true);
    assert.equal(list.element?.element?.text, "@Drone(:View)");
    assert.equal(GesTypeReference.parse(":List(:Actor)").max, undefined);
    assert.equal(GesTypeReference.parse(":List").kind, "builtIn");
    assert.equal(GesTypeReference.parse(":List(:Actor) max 999999999999").max, 999999999999);
    const nested = ":List(".repeat(32) + ":A" + ")".repeat(32);
    assert.equal(GesTypeReference.parse(nested).text, nested);
    for (const invalid of [":Record", ":Nothing", ":Quantity", ":Quantity(furlong)", "@drone", "@Drone(:Number)", ":Number(m)", ": Number",
        ":List(:Actor) max 0", ":List(:Actor) max 012", ":List(:Actor) max 1000000000000", ":List(:Actor) max", ":List(:Nothing)", ":List()",
        ":List(:A)\nmax 3", ":List(" + nested + ")"]) {
        assert.throws(() => GesTypeReference.parse(invalid), GesApiError, invalid);
    }
    assert.equal(GesQuantityUnits.toSuffix(GesQuantityUnit.ohm), "\u03a9");
    assert.equal(GesQuantityUnits.parseQuantityName("deg/s"), GesQuantityUnit.degreePerSecond);
});

test("equal values hash equally", () => {
    const pairs: [GesValue, GesValue][] = [
        [GesValue.float(3), GesValue.integer(3n)],
        [GesValue.list([GesValue.text("a")]), GesValue.list([GesValue.text("a")])],
        [GesValue.dice([1, 2]), GesValue.dice([2, 1])],
        [
            GesValue.mapOfKeys([GesValue.handle(GesHandle.parse("@A:1~3"))], [GesValue.nothing]),
            GesValue.mapOfKeys([GesValue.handle(GesHandle.parse("@A:1"))], [GesValue.nothing]),
        ],
        [GesValue.type(GesTypeReference.parse(":Quantity(meter)")), GesValue.type(GesTypeReference.parse(":Quantity(m)"))],
    ];
    for (const [left, right] of pairs) {
        assert.ok(left.equals(right), left.toText());
        assert.equal(left.hashCode(), right.hashCode());
    }
    assert.ok(!GesValue.integer(1n).equals(GesValue.integer(1n, GesQuantityUnit.meter)));
    assert.ok(!GesValue.percentage(0.5).equals(GesValue.float(0.5)));
    assert.ok(!GesValue.text("a").equals(GesValue.tag("a")));
});

test("a failure is a nothing with a reason", () => {
    const failure = GesValue.failure("noPath", GesValue.map([["cell", GesValue.integer(3n)]]));
    assert.ok(failure.isNothing && failure.isFailure);
    assert.equal(failure.failureTag, "noPath");
    assert.equal(failure.failureDetails.asMap!.get("cell")!.asInteger, 3n);
    assert.ok(failure.equals(GesValue.nothing), "Equality leaves the reason out.");
    assert.ok(!GesValue.nothing.isFailure);
    assert.equal(GesValue.nothing.failureTag, undefined);
    assert.throws(() => GesValue.failure("noPath", GesValue.integer(1n)));
    assert.throws(() => GesValue.failure("No path"));
    const text = failure.toJson();
    assert.equal(text, '{"value":{"details":{"entries":[{"key":"cell","value":{"type":"Number","unit":"","value":"3"}}],"type":"Map"},"tag":"noPath","type":"Failure"},"version":1}');
    assert.equal(GesValue.fromJson(text).toJson(), text);
    assert.throws(() => GesValue.fromJson('{"value":{"tag":"No path","type":"Failure"},"version":1}'));
});
