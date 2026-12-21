// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The value codec of bound schemas, messages and message sets: GesSchemaEncoder (entry point
// @gameeventscript/runtime/encode) against bytes that C# GesSchemaValues.Encode wrote for the same values, and
// GesSchemaValues.decode back to Records and Messages. The shared corpus checks the schemaApi codec cases too.

import assert from "node:assert/strict";
import test from "node:test";
import { GameEventScriptMessage, GesHandle, GesMessageArgument, GesQuantityUnits, GesSchemaLayout, GesSchemaValues, GesValue, GesWireError } from "../src/index.js";
import { GesSchemaEncoder } from "../src/encode.js";

// `ges schema layout test.gess --root Card --root UpdateProfile --root ChangeDisplay --root Commands --root Envelope` of:
//
//     schema :Score as { label: :Text max 8, value: :Number integer between 0 and 1000 }
//     schema :Card as {
//       name: :Text max 16
//       theme: :Tag(#light, #dark) default #dark
//       accent: :Quantity(dp) between 0dp and 64dp step 0.5dp | :Quantity(em) between 0em and 4em step 0.125em | :Nothing
//       flags: :Flags(#pinned, #muted)
//       owner: @Player
//       scores: :List(:Score) max 4
//       nested: :List(:List(:Score) max 2) max 2
//       note: :Text max 8 optional
//       ratio: :Percentage default 50%
//     }
//     handle @Player with id :Text max 16
//     message UpdateProfile(card: :Card) tags (#urgent, #quiet)
//     message ChangeDisplay(theme: :Tag(#light, #dark), scheme: :Text max 8, _ language: :Text max 5 optional)
//     messages Commands as (UpdateProfile, ChangeDisplay)
//     messages Envelope(seq: :Number integer between 0 and 255) as (UpdateProfile, ChangeDisplay)
const layout = GesSchemaLayout.parse(
    '{"layout":1,"roots":["Card","UpdateProfile","ChangeDisplay","Commands","Envelope"],"parameters":[],"types":[{"name":"Card","kind":"schema","hash":"c969257ce3a0503c","bindingHash":"45fcfcbd742c6261","bindingHashDepends":[],"maxByteCount":132,"maxByteCountDepends":[],"fields":[{"name":"name","path":"name","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":16,"width":5}},{"name":"theme","path":"theme","optional":false,"key":false,"unlabeled":false,"default":{"kind":"tag","value":"dark"},"encoding":{"kind":"tag","tags":["light","dark"],"width":1}},{"name":"accent","path":"accent","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"union","width":2,"alternatives":[{"name":"displayPoint","path":"accent:Quantity(displayPoint)","encoding":{"kind":"quantized","type":"Quantity","unit":"displayPoint","range":true,"wrapping":false,"lower":0,"maxIndex":128,"width":8,"numerator":5,"tenPower":10,"lowerValue":"0x0000000000000000","upperValue":"0x4050000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}},{"name":"em","path":"accent:Quantity(em)","encoding":{"kind":"quantized","type":"Quantity","unit":"em","range":true,"wrapping":false,"lower":0,"maxIndex":32,"width":6,"numerator":125,"tenPower":1000,"lowerValue":"0x0000000000000000","upperValue":"0x4010000000000000","deltaRange":0,"deltaWidth":0,"depends":[]}},{"name":"Nothing","path":"accent:Nothing","encoding":{"kind":"nothing"}}]}},{"name":"flags","path":"flags","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"flags","tags":["pinned","muted"],"width":2}},{"name":"owner","path":"owner","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"handle","name":"Player","versioned":false}},{"name":"scores","path":"scores","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"list","dice":false,"maxCount":4,"width":3,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"scores[]","encoding":{"kind":"schema","name":"Score"}}}},{"name":"nested","path":"nested","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"list","dice":false,"maxCount":2,"width":2,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"nested[]","encoding":{"kind":"list","dice":false,"maxCount":2,"width":2,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"nested[][]","encoding":{"kind":"schema","name":"Score"}}}}}},{"name":"note","path":"note","optional":true,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":8,"width":4}},{"name":"ratio","path":"ratio","optional":false,"key":false,"unlabeled":false,"default":{"kind":"number","value":"5e-1"},"encoding":{"kind":"float","type":"Percentage","unit":"none","range":false,"width":64,"deltaRange":0,"deltaWidth":0,"depends":[]}}]},{"name":"ChangeDisplay","kind":"message","hash":"29a64e0b78dc9a73","bindingHash":"062b8923f4293322","bindingHashDepends":[],"maxByteCount":15,"maxByteCountDepends":[],"fields":[{"name":"theme","path":"theme","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"tag","tags":["light","dark"],"width":1}},{"name":"scheme","path":"scheme","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":8,"width":4}},{"name":"language","path":"language","optional":true,"key":false,"unlabeled":true,"encoding":{"kind":"text","tagName":false,"maxCount":5,"width":3}}],"tags":[]},{"name":"Commands","kind":"messages","hash":"42ddc67c613e838f","bindingHash":"d6ae612c414c160c","bindingHashDepends":[],"maxByteCount":131,"maxByteCountDepends":[],"members":["UpdateProfile","ChangeDisplay"],"memberWidth":1},{"name":"Envelope","kind":"messages","hash":"04a72c49b2040a36","bindingHash":"5eeb7e716aa07df7","bindingHashDepends":[],"maxByteCount":132,"maxByteCountDepends":[],"fields":[{"name":"seq","path":"seq","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":255,"width":8,"deltaRange":0,"deltaWidth":0,"depends":[]}}],"members":["UpdateProfile","ChangeDisplay"],"memberWidth":1},{"name":"Score","kind":"schema","hash":"9203f4fc872b335c","bindingHash":"6101ce062b8b6981","bindingHashDepends":[],"maxByteCount":10,"maxByteCountDepends":[],"fields":[{"name":"label","path":"label","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":8,"width":4}},{"name":"value","path":"value","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":1000,"width":10,"deltaRange":0,"deltaWidth":0,"depends":[]}}]},{"name":"UpdateProfile","kind":"message","hash":"d0aff9698268bc18","bindingHash":"2351a6a74aaf52e2","bindingHashDepends":[],"maxByteCount":131,"maxByteCountDepends":[],"fields":[{"name":"card","path":"card","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"schema","name":"Card"}}],"tags":["urgent","quiet"]}],"handles":[{"name":"Player","hash":"996ecac4bcd54972","id":{"kind":"text","tagName":false,"maxCount":16,"width":5},"version":{"kind":"none"}}]}',
);

const dp = GesQuantityUnits.parseTypeName("displayPoint")!;
const em = GesQuantityUnits.parseTypeName("em")!;
const score = (label: string, value: number): GesValue => GesValue.record("Score", [["label", GesValue.text(label)], ["value", GesValue.integer(BigInt(value))]]);
const card = (...extra: [string, GesValue][]): GesValue =>
    GesValue.record("Card", [
        ["name", GesValue.text("Ada")],
        ["accent", GesValue.float(1.5, dp)],
        ["flags", GesValue.map([["muted", GesValue.boolean(true)], ["pinned", GesValue.boolean(false)]])],
        ["owner", GesValue.handle(GesHandle.parse("@Player:ada"))],
        ["scores", GesValue.list([score("a", 1), score("bb", 999)])],
        ["nested", GesValue.list([GesValue.list([score("x", 7)]), GesValue.list([])])],
        ...extra,
    ]);
const message = (name: string, arguments_: [string, GesValue][], tags: string[] = []): GesValue =>
    GesValue.message(new GameEventScriptMessage(name, arguments_.map(([label, value]) => new GesMessageArgument(label, value)), tags));
const display = (scheme: GesValue = GesValue.text("x")): GesValue => message("ChangeDisplay", [["theme", GesValue.tag("light")], ["scheme", scheme], ["_", GesValue.nothing]]);

function hex(bytes: Uint8Array): string {
    return Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function bytes(text: string): Uint8Array {
    return Uint8Array.from(text.match(/../g)!, (pair) => parseInt(pair, 16));
}

function wireError(code: string, path: string): (error: unknown) => boolean {
    return (error) => error instanceof GesWireError && error.code === code && error.path === path;
}

test("encoding writes the bytes C# writes for records, messages and message sets", () => {
    // Each value with the bytes of C# GesSchemaValues.Encode for it.
    const cases: [string, GesValue, string][] = [
        // Defaults (theme #dark, ratio 50%), an absent optional field, a union by unit, flags, a handle, nested Lists of Records.
        ["Card", card(), "23882c2c038e30b230455800222676be05de0100000000000000ff01"],
        ["Card", card(["theme", GesValue.tag("light")], ["accent", GesValue.float(2, em)], ["note", GesValue.text("hi")], ["ratio", GesValue.percentage(0.25)]), "23882c4c90238c2c4c11168088899d6f817700052d0d000000000000fa07"],
        ["Card", card(["accent", GesValue.nothing]), "23882cac8e30b230455800222676be05de0100000000000000ff01"],
        ["UpdateProfile", message("UpdateProfile", [["card", card()]]), "23882c2c038e30b230455800222676be05de0100000000000000ff01"],
        ["UpdateProfile", message("UpdateProfile", [["card", card()]], ["quiet"]), "23882c2c038e30b230455800222676be05de0100000000000000ff11"],
        ["ChangeDisplay", message("ChangeDisplay", [["theme", GesValue.tag("dark")], ["scheme", GesValue.text("hc")], ["_", GesValue.text("de")]]), "056dacc8ca00"],
        ["ChangeDisplay", message("ChangeDisplay", [["theme", GesValue.tag("dark")], ["scheme", GesValue.text("hc")], ["_", GesValue.nothing]]), "056d0c"],
        ["Commands", display(), "051e"],
        ["Commands", message("UpdateProfile", [["card", card()]], ["urgent"]), "46105958061c6164618ab000444cec7c0bbc0300000000000000fe13"],
        ["Envelope", message("Envelope", [["seq", GesValue.integer(7n)], ["message", display()]]), "07051e"],
    ];
    for (const [root, value, expected] of cases) {
        const schema = layout.schema(root);
        assert.equal(hex(GesSchemaEncoder.encode(schema, value)), expected, root + " " + value.toString());
        const buffer = new Uint8Array(schema.maxByteCount + 3);
        assert.equal(GesSchemaEncoder.encodeInto(schema, value, buffer), expected.length / 2);
    }
});

test("encoding fills left-out Text fields with their text defaults, as C# does", () => {
    // schema :S as { name: :Text max 8 default "ab", info: :Text max 4 default "", marks: :List(:Text max 2) exactly 2 default "-" }
    const texts = GesSchemaLayout.parse(
        '{"layout":1,"roots":["S"],"parameters":[],"types":[{"name":"S","kind":"schema","hash":"fab1afc95636ea9e","bindingHash":"47a93f5847280bc2","bindingHashDepends":[],"maxByteCount":18,"maxByteCountDepends":[],"fields":[{"name":"name","path":"name","optional":false,"key":false,"unlabeled":false,"default":{"kind":"text","value":"ab"},"encoding":{"kind":"text","tagName":false,"maxCount":8,"width":4}},{"name":"info","path":"info","optional":false,"key":false,"unlabeled":false,"default":{"kind":"text","value":""},"encoding":{"kind":"text","tagName":false,"maxCount":4,"width":3}},{"name":"marks","path":"marks","optional":false,"key":false,"unlabeled":false,"default":{"kind":"text","value":"-"},"encoding":{"kind":"list","dice":false,"maxCount":2,"fixed":true,"width":0,"keyed":false,"positionWidth":0,"element":{"name":"[]","path":"marks[]","encoding":{"kind":"text","tagName":false,"maxCount":2,"width":2}}}}]}]}',
    );
    const schema = texts.schema("S");
    assert.equal(hex(GesSchemaEncoder.encode(schema, GesValue.map([]))), "1226865a6a01");
    const given = GesValue.map([["name", GesValue.text("ab")], ["info", GesValue.text("")], ["marks", GesValue.list([GesValue.text("-"), GesValue.text("-")])]]);
    assert.equal(hex(GesSchemaEncoder.encode(schema, given)), "1226865a6a01");
    // Decoding is strict and gives the Record the encoder was handed, defaults written out.
    const decoded = GesSchemaValues.decode(schema, bytes("1226865a6a01"));
    assert.equal(decoded.customTypeName, "S");
    for (const name of ["name", "info", "marks"]) assert.ok(decoded.get(name).equals(given.get(name)), name);
});

test("encoding rejects values with the wire codes and paths of C#", () => {
    const cases: [string, GesValue, string, string][] = [
        ["Card", card(["accent", GesValue.float(2, GesQuantityUnits.parseTypeName("meter")!)]), GesWireError.typeMismatch, "accent"],
        ["Card", card(["theme", GesValue.tag("blue")]), GesWireError.unknownTag, "theme"],
        ["Card", GesValue.map([["name", GesValue.text("x")]]), GesWireError.missingField, "flags"],
        ["Card", card(["name", GesValue.text("0123456789abcdefg")]), GesWireError.tooLong, "name"],
        ["Card", card(["scores", GesValue.list(Array.from({ length: 5 }, () => score("a", 1)))]), GesWireError.tooLong, "scores"],
        ["Card", card(["owner", GesValue.handle(GesHandle.parse("@Other:ada"))]), GesWireError.typeMismatch, "owner"],
        ["Card", card(["scores", GesValue.list([score("a", 1001)])]), GesWireError.outOfRange, "scores[].value"],
        ["Card", GesValue.text("Ada"), GesWireError.typeMismatch, ""],
        ["UpdateProfile", message("UpdateProfile", [["card", card()]], ["loud"]), GesWireError.unknownTag, ""],
        ["UpdateProfile", message("UpdateProfile", []), GesWireError.missingField, "card"],
        ["ChangeDisplay", message("ChangeDisplay", [["theme", GesValue.tag("dark")], ["schema", GesValue.text("hc")], ["_", GesValue.nothing]]), GesWireError.typeMismatch, "scheme"],
        ["Commands", message("Unknown", []), GesWireError.typeMismatch, ""],
        ["Envelope", message("Envelope", [["seq", GesValue.integer(7n)], ["message", display(GesValue.integer(1n))]]), GesWireError.typeMismatch, "message.scheme"],
    ];
    for (const [root, value, code, path] of cases) assert.throws(() => GesSchemaEncoder.encode(layout.schema(root), value), wireError(code, path), root + " " + value.toString());
    assert.throws(() => GesSchemaEncoder.encodeInto(layout.schema("Card"), card(), new Uint8Array(4)), wireError(GesWireError.bufferTooSmall, ""));
});

test("decoding gives messages with their labels and tags, and a set the message it carries", () => {
    const update = GesSchemaValues.decode(layout.schema("Commands"), bytes("46105958061c6164618ab000444cec7c0bbc0300000000000000fe13")).messageValue!;
    assert.equal(update.name, "UpdateProfile");
    assert.deepEqual(update.tags, ["urgent"]);
    assert.equal(update.arguments.nameAt(0), "card");
    const decoded = update.arguments.get("card");
    assert.equal(decoded.customTypeName, "Card");
    assert.ok(decoded.get("owner").equals(GesValue.handle(GesHandle.parse("@Player:ada"))));
    assert.ok(decoded.get("theme").equals(GesValue.tag("dark")));
    assert.ok(decoded.get("accent").equals(GesValue.float(1.5, dp)));
    assert.ok(decoded.get("flags").equals(GesValue.map([["muted", GesValue.boolean(true)]])));
    assert.ok(decoded.get("nested").equals(GesValue.list([GesValue.list([score("x", 7)]), GesValue.list([])])));
    // An absent optional field holds Nothing, as C# decodes it.
    assert.ok(decoded.asMap!.containsKey("note") && decoded.get("note").isNothing);

    const change = GesSchemaValues.decode(layout.schema("ChangeDisplay"), bytes("056d0c")).messageValue!;
    assert.equal(change.signatureId, "ChangeDisplay(theme,scheme,_)");
    assert.ok(change.arguments.valueAt(2).isNothing);
    assert.ok(GesSchemaValues.decode(layout.schema("Commands"), bytes("051e")).equals(display()));
    assert.ok(GesSchemaValues.decode(layout.schema("Envelope"), bytes("07051e")).equals(message("Envelope", [["seq", GesValue.integer(7n)], ["message", display()]])));
});

test("a decoded value encodes to the same bytes", () => {
    for (const [root, encoded] of [
        ["Card", "23882c4c90238c2c4c11168088899d6f817700052d0d000000000000fa07"],
        ["UpdateProfile", "23882c2c038e30b230455800222676be05de0100000000000000ff11"],
        ["Commands", "46105958061c6164618ab000444cec7c0bbc0300000000000000fe13"],
        ["Envelope", "07051e"],
    ] as const) {
        const schema = layout.schema(root);
        assert.equal(hex(GesSchemaEncoder.encode(schema, GesSchemaValues.decode(schema, bytes(encoded)))), encoded, root);
    }
});

test("decoding rejects data that does not end with the message", () => {
    assert.throws(() => GesSchemaValues.decode(layout.schema("Commands"), bytes("051e00")), wireError(GesWireError.invalidPadding, ""));
    assert.throws(() => GesSchemaValues.decode(layout.schema("ChangeDisplay"), bytes("05")), (error) => error instanceof GesWireError && error.code === GesWireError.truncated);
});

test("a handle's id or part keeps the named type it is written as", () => {
    // `ges schema layout --root View` of `type :WorkflowQuery as :Text max 32`, `type :Slot as :Number integer between 0
    // and 15`, `@WorkflowList with id :WorkflowQuery`, `@Entry keyed by @WorkflowList with part :Slot` and `@Plain with id
    // :Text max 8`.
    const handles = GesSchemaLayout.parse(
        '{"layout":1,"roots":["View"],"parameters":[],"types":[{"name":"View","kind":"schema","hash":"686df36093becfd0","bindingHash":"2fd72e702533f67e","bindingHashDepends":[],"maxByteCount":76,"maxByteCountDepends":[],"fields":[{"name":"list","path":"list","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"handle","name":"WorkflowList","versioned":false}},{"name":"entry","path":"entry","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"handle","name":"Entry","versioned":false}},{"name":"plain","path":"plain","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"handle","name":"Plain","versioned":false}}]}],"handles":[{"name":"Entry","hash":"978ff683ec4989d5","state":"WorkflowList","form":"keyed","root":"WorkflowList","part":{"kind":"integer","named":"Slot","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":15,"width":4,"deltaRange":0,"deltaWidth":0,"depends":[]},"version":{"kind":"revision","encoding":{"kind":"integer","type":"Number","unit":"none","range":false,"wrapping":false,"lower":0,"maxIndex":18446744073709551615,"width":64,"deltaRange":0,"deltaWidth":0,"depends":[]}}},{"name":"Plain","hash":"fbf06051682bb32c","state":"WorkflowList","id":{"kind":"text","tagName":false,"maxCount":8,"width":4},"version":{"kind":"none"}},{"name":"WorkflowList","hash":"edecaf3cc751e77c","state":"WorkflowList","id":{"kind":"text","named":"WorkflowQuery","tagName":false,"maxCount":32,"width":6},"version":{"kind":"revision","encoding":{"kind":"integer","type":"Number","unit":"none","range":false,"wrapping":false,"lower":0,"maxIndex":18446744073709551615,"width":64,"deltaRange":0,"deltaWidth":0,"depends":[]}}}]}',
    );
    assert.equal(handles.handleType("WorkflowList").id.named, "WorkflowQuery");
    assert.equal(handles.handleType("WorkflowList").id.maxLength, 32);
    assert.equal(handles.handleType("Entry").id.named, "WorkflowQuery");
    assert.equal(handles.handleType("Entry").part!.named, "Slot");
    assert.equal(handles.handleType("Entry").part!.maximum, 15n);
    assert.equal(handles.handleType("Plain").id.named, "");
});
