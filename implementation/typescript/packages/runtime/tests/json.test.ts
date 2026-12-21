// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import assert from "node:assert/strict";
import test from "node:test";
import { GameEventScriptMessage, GesHandle, GesMessageArgument, GesMessageFormatError, GesValue } from "../src/index.js";

function code(body: () => unknown): string {
    try {
        body();
    } catch (error) {
        if (error instanceof GesMessageFormatError) return error.code;
        throw error;
    }
    return "accepted";
}

const wrap = (value: string): string => '{"version":1,"value":' + value + "}";

test("the writer sorts keys by Unicode scalar and escapes only quotes, backslashes and controls", () => {
    const value = GesValue.map([
        ["￿", GesValue.text('a"b\\c\u0001\u007f ')],
        ["\u{10000}", GesValue.nothing],
        ["B", GesValue.boolean(true)],
    ]);
    assert.equal(
        value.toJson(),
        '{"value":{"entries":[{"key":"B","value":{"type":"Boolean","value":true}},{"key":"￿","value":{"type":"Text","value":"a\\"b\\\\c\\u0001\u007f "}},' +
            '{"key":"\u{10000}","value":{"type":"Nothing"}}],"type":"Map"},"version":1}',
    );
    assert.ok(GesValue.fromJson(value.toJson()).equals(value));
});

test("the reader accepts JSON whitespace and every escape", () => {
    const text = ' \r\n\t{ "value" : { "type" : "Text" , "value" : "\\"\\\\\\/\\b\\f\\n\\r\\t\\u00e9\\ud83d\\ude00" } , "version" : 1 } \n';
    assert.equal(GesValue.fromJson(text).textValue, '"\\/\b\f\n\r\té\u{1F600}');
});

test("the reader rejects malformed JSON with message.invalidJson", () => {
    for (const json of [
        "",
        "{",
        '{"version":1,"value":{"type":"Nothing"}} x',
        '{"version":1,"version":1}',
        '{"version":1.0,"value":{"type":"Nothing"}}',
        '{"version":01,"value":{"type":"Nothing"}}',
        '{"version":1e0,"value":{"type":"Nothing"}}',
        '{"version":9223372036854775808,"value":{"type":"Nothing"}}',
        wrap('{"type":"Text","value":"\\ud800"}'),
        wrap('{"type":"Text","value":"\\u12"}'),
        wrap('{"type":"Text","value":"\\x"}'),
        wrap('{"type":"Text","value":"a\u0001"}'),
        wrap('{"type":"List","items":[,]}'),
        "{'version':1}",
        "[1,]",
    ]) {
        assert.equal(code(() => GesValue.fromJson(json)), "message.invalidJson", json);
    }
});

test("envelopes, value objects and versions report their codes", () => {
    assert.equal(code(() => GesValue.fromJson('{"version":2,"value":{"type":"Nothing"}}')), "message.unsupportedVersion");
    assert.equal(code(() => GesValue.fromJson('{"version":"1","value":{"type":"Nothing"}}')), "message.unsupportedVersion");
    assert.equal(code(() => GesValue.fromJson('{"version":1,"message":{"type":"Nothing"}}')), "message.invalidValue");
    assert.equal(code(() => GesValue.fromJson('{"version":1,"value":{"type":"Nothing"},"extra":1}')), "message.invalidValue");
    assert.equal(code(() => GesValue.fromJson(wrap('{"type":"Series","kind":"primes","offset":"0"}'))), "message.unsupportedSeries");
    assert.equal(code(() => GesValue.fromJson(wrap('{"type":"Series","kind":"primes","offset":"-1"}'))), "message.invalidValue");
    for (const value of [
        '{"type":"Nothing","value":null}',
        '{"type":"Number","value":"1","unit":"meter"}',
        '{"type":"Number","value":"1m","unit":""}',
        '{"type":"Number","value":"NaN","unit":""}',
        '{"type":"Number","value":1,"unit":""}',
        '{"type":"Percentage","value":"Infinity"}',
        '{"type":"Tag","value":"Bad"}',
        '{"type":"Bytes","base64":"AA"}',
        '{"type":"Bytes","base64":"AB=="}',
        '{"type":"Dice","rolls":["0"]}',
        '{"type":"Dice","rolls":["2147483648"]}',
        '{"type":"Map","entries":[{"key":"a","value":{"type":"Nothing"}},{"key":"a","value":{"type":"Nothing"}}]}',
        '{"type":"Record","name":"lower","entries":[]}',
        '{"type":"Type","value":":Quantity(meter)"}',
        '{"type":"Handler","name":"Done","labels":["a","a"]}',
        '{"type":"HandlerSet","handlers":[{"name":"A","labels":[]},{"name":"A","labels":[]}]}',
        '{"type":"Handle","name":"Drone","id":{"type":"Number","value":"1","unit":"m"}}',
        '{"type":"Handle","name":"Drone","id":{"type":"Text","value":"a"},"keyed":true}',
        '{"type":"Unknown"}',
    ]) {
        assert.equal(code(() => GesValue.fromJson(wrap(value))), "message.invalidValue", value);
    }
});

test("limits report message.resourceLimit", () => {
    let nested = '{"type":"Nothing"}';
    for (let i = 0; i < 65; i++) nested = '{"type":"List","items":[' + nested + "]}";
    assert.equal(code(() => GesValue.fromJson(wrap(nested))), "message.resourceLimit");
    assert.equal(code(() => GesValue.fromJson("[".repeat(300))), "message.resourceLimit");
    assert.equal(code(() => GesValue.fromJson(" ".repeat(4194305))), "message.resourceLimit");
    const many = GesValue.list(Array.from({ length: 65536 }, () => GesValue.nothing));
    assert.equal(code(() => many.toJson()), "message.resourceLimit");
    assert.equal(code(() => GesValue.text("x".repeat(4194305)).toJson()), "message.resourceLimit");
});

test("values without a portable JSON form report message.invalidValue", () => {
    const withRef = GesHandle.parse("@Drone:7~#latest");
    assert.equal(code(() => GesValue.handle(withRef).toJson()), "message.invalidValue");
    assert.equal(code(() => GesValue.dice([3, -1]).toJson()), "message.invalidValue");
    assert.equal(code(() => GesValue.record("lower", []).toJson()), "message.invalidValue");
});

test("every value kind round-trips through value JSON", () => {
    const drone = GesHandle.create("Drone", GesValue.integer(7n), GesValue.integer(3n));
    const values = [
        GesValue.nothing,
        GesValue.boolean(false),
        GesValue.integer(-9223372036854775808n, 3),
        GesValue.float(0.1, 4),
        GesValue.percentage(0.255),
        GesValue.text(""),
        GesValue.tag("ready"),
        GesValue.vector(1, -2.5, Infinity, 2),
        GesValue.point(0.5),
        GesValue.integerRange(1n, 10n, 3n),
        GesValue.floatRange(0, 1, 0.25),
        GesValue.dice([2, 6, 6]),
        GesValue.bytes([0, 255, 16]),
        GesValue.list([GesValue.text("a"), GesValue.list([])]),
        GesValue.mapOfKeys([GesValue.handle(GesHandle.create("Drone", GesValue.text("b"))), GesValue.text("z")], [GesValue.integer(1n), GesValue.integer(2n)]),
        GesValue.record("Unit_Weapon", [["power", GesValue.integer(3n)]]),
        GesValue.handle(drone),
        GesValue.handle(GesHandle.createAttached("Slot", drone, GesValue.integer(2n))),
        GesValue.handle(GesHandle.createKeyed("Stats", drone, GesValue.text("a/b"), GesValue.integer(12n))),
        GesValue.message(new GameEventScriptMessage("Hit", [new GesMessageArgument("target", GesValue.handle(drone))], ["crit"])),
    ];
    for (const value of values) {
        const read = GesValue.fromJson(value.toJson());
        assert.ok(read.equals(value), value.toText());
        assert.equal(read.toJson(), value.toJson());
        assert.equal(read.hashCode(), value.hashCode());
    }
});

test("message JSON keeps labels, positional arguments and tags", () => {
    const message = new GameEventScriptMessage(" Hit ", [new GesMessageArgument("_", GesValue.integer(1n)), new GesMessageArgument("target", GesValue.text("x"))], ["#crit", "crit", "fast"]);
    const json = message.toJson();
    assert.equal(
        json,
        '{"message":{"args":[{"name":"_","value":{"type":"Number","unit":"","value":"1"}},{"name":"target","value":{"type":"Text","value":"x"}}],"name":"Hit","tags":["crit","fast"]},"version":1}',
    );
    assert.ok(GameEventScriptMessage.fromJson(json).equals(message));
    const system = '{"message":{"args":[],"name":"initialization","tags":[]},"version":1}';
    assert.equal(code(() => GameEventScriptMessage.fromJson(system)), "message.invalidValue");
    const duplicate = '{"message":{"args":[{"name":"a","value":{"type":"Nothing"}},{"name":"a","value":{"type":"Nothing"}}],"name":"Hit","tags":[]},"version":1}';
    assert.equal(code(() => GameEventScriptMessage.fromJson(duplicate)), "message.invalidValue");
});
