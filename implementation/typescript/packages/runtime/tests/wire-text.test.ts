// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Text and bytes move without a call per byte; every result, error and position must be that of a reference that moves one byte
// after another. Mirrors the C# and Swift tests (GesWireTextTests, WireTextTests).

import assert from "node:assert/strict";
import test from "node:test";
import { GesBitReader, GesBitWriter, GesSchemaDelta, GesSchemaLayout, GesWireError, GesWireRules, type GesBoundSchema } from "../src/index.js";

// `ges schema layout test.gess --root Texts --root Items` of:
// schema :Texts as { shift: :Number integer between 0 and 7, text: :Text max 31, tag: :Tag max 31 }
// schema :Item as { id: :Text max 20 key, n: :Number integer between 0 and 7 }
// schema :Items as { list: :List(:Item) max 2 }
const layout = GesSchemaLayout.parse(
    '{"layout":1,"roots":["Texts","Items"],"parameters":[],"types":[{"name":"Item","kind":"schema","hash":"51e6364a354891a3","bindingHash":"3a20d575f40bb34a","bindingHashDepends":[],"maxByteCount":21,"maxByteCountDepends":[],"fields":[{"name":"id","path":"id","optional":false,"key":true,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":20,"width":5}},{"name":"n","path":"n","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":7,"width":3,"deltaRange":0,"deltaWidth":0,"depends":[]}}]},{"name":"Items","kind":"schema","hash":"13aa1c27569f2a14","bindingHash":"81d2d681d9363962","bindingHashDepends":[],"maxByteCount":44,"maxByteCountDepends":[],"fields":[{"name":"list","path":"list","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"list","dice":false,"maxCount":2,"width":2,"keyed":true,"positionWidth":1,"element":{"name":"[]","path":"list[]","encoding":{"kind":"schema","name":"Item"}}}}]},{"name":"Texts","kind":"schema","hash":"70723f860590047f","bindingHash":"dbb0d509d409d2d7","bindingHashDepends":[],"maxByteCount":64,"maxByteCountDepends":[],"fields":[{"name":"shift","path":"shift","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"integer","type":"Number","unit":"none","range":true,"wrapping":false,"lower":0,"maxIndex":7,"width":3,"deltaRange":0,"deltaWidth":0,"depends":[]}},{"name":"text","path":"text","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":false,"maxCount":31,"width":5}},{"name":"tag","path":"tag","optional":false,"key":false,"unlabeled":false,"encoding":{"kind":"text","tagName":true,"maxCount":31,"width":5}}]}]}',
);

const maxLength = 20;

// The encoders of the platform, which the language's own library does not declare.
interface Decoder {
    decode(bytes: Uint8Array): string;
}
const { TextEncoder, TextDecoder } = globalThis as unknown as {
    TextEncoder: new () => { encode(text: string): Uint8Array };
    TextDecoder: new (label: string, options: { fatal?: boolean; ignoreBOM: boolean }) => Decoder;
};
const encoder = new TextEncoder();
const decoder = new TextDecoder("utf-8", { ignoreBOM: true });
const strict = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

// A character of one to four bytes, and lone surrogates, which are written as U+FFFD.
const characters = ["a", "é", "\u07ff", "\u0800", "日", "\uffff", "😀", "\ud83d", "\ude00"];

const lengths = (from: number, to: number): number[] => Array.from({ length: to - from + 1 }, (_, index) => from + index);

function texts(): string[] {
    const all: string[] = [];
    for (const length of lengths(0, maxLength)) {
        const ascii = "abcdefghijklmnopqrst".slice(0, length);
        all.push(ascii);
        for (const character of characters)
            for (let place = 0; place < length; place++) {
                all.push(ascii.slice(0, place) + character + ascii.slice(place + 1));
                if (place + 2 < length) all.push(ascii.slice(0, place) + character + character + ascii.slice(place + 2));
            }
    }
    for (const character of characters) for (const count of lengths(1, 9)) all.push(character.repeat(count));
    return all;
}

// A sequence at every place of `a` bytes of every length.
function placed(sequence: number[]): Uint8Array[] {
    return lengths(sequence.length, maxLength).flatMap((length) =>
        lengths(0, length - sequence.length).map((place) => {
            const bytes = new Uint8Array(length).fill(0x61);
            bytes.set(sequence, place);
            return bytes;
        }),
    );
}

const bytesOf = (length: number, seed: number): Uint8Array => Uint8Array.from({ length }, (_, index) => index * 73 + seed * 31 + 129);

// The bytes after an offset of zero bits, moved bit by bit.
function reference(offset: number, bytes: Uint8Array): Uint8Array {
    const data = new Uint8Array(Math.ceil((offset + bytes.length * 8) / 8));
    for (let bit = 0; bit < bytes.length * 8; bit++) if ((bytes[bit >> 3]! >> (bit & 7)) & 1) data[(offset + bit) >> 3]! |= 1 << ((offset + bit) & 7);
    return data;
}

// Compares writing with single writes of eight bits, in buffers of all sizes: the bytes stored, the failure and the position.
function assertSameWrites(offset: number, bytes: Uint8Array, write: (writer: GesBitWriter) => void): void {
    const exact = Math.ceil((offset + bytes.length * 8) / 8);
    for (const size of [0, 1, exact - 2, exact - 1, exact, exact + 3]) {
        if (size * 8 < offset) continue;
        const run = (action: (writer: GesBitWriter) => void): [Uint8Array, number, number | string] => {
            const buffer = new Uint8Array(size).fill(0xa5);
            const writer = new GesBitWriter(buffer);
            writer.write(0, offset);
            try {
                action(writer);
                return [buffer, writer.bitPosition, writer.finish()];
            } catch (error) {
                if (!(error instanceof GesWireError)) throw error;
                return [buffer, writer.bitPosition, error.code + error.path];
            }
        };
        const actual = run(write);
        const expected = run((writer) => {
            for (const value of bytes) writer.write(value, 8);
        });
        assert.deepEqual(actual, expected, `offset ${offset}, size ${size}, ${bytes.length} bytes`);
        if (size >= exact) assert.deepEqual(actual[0].subarray(0, exact), reference(offset, bytes));
    }
    const counting = GesBitWriter.counting();
    counting.write(0, offset);
    write(counting);
    assert.equal(counting.bitPosition, offset + bytes.length * 8);
    assert.equal(counting.finish(), exact);
    assert.equal(counting.requiredByteCount, exact);
}

test("bytes are written as one after another at every bit offset", () => {
    for (const offset of lengths(0, 7)) for (const length of lengths(0, maxLength)) assertSameWrites(offset, bytesOf(length, offset), (writer) => writer.writeBytes(bytesOf(length, offset)));
});

test("texts are written as their bytes at every bit offset", () => {
    for (const text of texts()) {
        const bytes = encoder.encode(text);
        for (const offset of lengths(0, 7)) assertSameWrites(offset, bytes, (writer) => GesWireRules.writeText(writer, text, 0, 100, "p"));
        if (bytes.length > 0)
            assert.throws(() => GesWireRules.writeText(GesBitWriter.counting(), text, 7, bytes.length - 1, "p"), { code: GesWireError.tooLong, path: "p" });
    }
});

test("bytes are read as one after another up to the end of the data", () => {
    for (const offset of lengths(0, 7))
        for (const length of lengths(0, maxLength)) {
            const bytes = bytesOf(length, offset);
            const exact = reference(offset, bytes);
            for (const after of [0, 1, 9]) {
                const data = new Uint8Array(exact.length + after).fill(0xff);
                data.set(exact);
                const reader = new GesBitReader(data);
                reader.read(offset, "");
                const target = new Uint8Array(length + 2);
                reader.readBytes(target.subarray(1, length + 1), "p");
                assert.deepEqual(target, Uint8Array.from([0, ...bytes, 0]));
                assert.equal(reader.bitPosition, offset + length * 8);
            }
            for (const missing of lengths(1, length)) {
                const unread = (reader: GesBitReader, code: string): void => {
                    if (offset > reader.remainingBits) return;
                    reader.read(offset, "");
                    const target = new Uint8Array(length);
                    assert.throws(() => reader.readBytes(target, "p"), { code, path: "p" });
                    assert.deepEqual(target, new Uint8Array(length));
                    assert.equal(reader.bitPosition, offset);
                };
                unread(new GesBitReader(exact.subarray(0, exact.length - missing)), GesWireError.truncated);
                unread(new GesBitReader(exact, exact.length - missing), GesWireError.limitExceeded);
            }
        }
});

test("texts are read back with and without a held string", () => {
    for (const text of texts()) {
        const bytes = encoder.encode(text);
        const expected = decoder.decode(bytes);
        for (const offset of lengths(0, 7)) {
            const data = new Uint8Array(bytes.length + 2);
            const writer = new GesBitWriter(data);
            writer.write(0, offset);
            GesWireRules.writeText(writer, text, 7, 100, "p");
            const size = writer.finish();
            // The bytes of a held text as characters must not pass for the text.
            for (const held of [undefined, expected, expected + "a", expected.slice(0, -1), "é" + expected, String.fromCharCode(...bytes), expected.slice(0, -1) + "z"]) {
                const reader = new GesBitReader(data.subarray(0, size));
                reader.read(offset, "");
                assert.equal(GesWireRules.readText(reader, 7, 100, held, "p"), expected);
                assert.equal(reader.bitPosition, offset + 7 + bytes.length * 8);
            }
        }
    }
});

test("texts and tag names that end early or are invalid name their field", () => {
    for (const length of lengths(1, maxLength))
        for (const place of lengths(0, length - 1))
            for (const [value, tagOnly] of [
                [0xff, false],
                [0x2d, true],
            ] as const) {
                const data = new Uint8Array(length + 1).fill(0x61);
                data[0] = length;
                data[place + 1] = value;
                for (const tag of tagOnly ? [true] : [false, true]) {
                    const read = (reader: GesBitReader): string => (tag ? GesWireRules.readTagName(reader, 8, 100, undefined, "p") : GesWireRules.readText(reader, 8, 100, undefined, "p"));
                    const reader = new GesBitReader(data);
                    assert.throws(() => read(reader), { code: tag ? GesWireError.invalidTag : GesWireError.invalidText, path: "p" });
                    assert.equal(reader.bitPosition, 8 + length * 8);
                    const cut = new GesBitReader(data.subarray(0, place + 1));
                    assert.throws(() => read(cut), { code: GesWireError.truncated, path: "p" });
                    assert.equal(cut.bitPosition, 8);
                }
            }
});

test("UTF-8 is checked like a strict decoder at every place", () => {
    const sequences = [
        [0x80], [0xbf], [0xc0, 0x80], [0xc1, 0xbf], [0xc2], [0xc2, 0x7f], [0xc2, 0xc0], [0xdf, 0xbf], [0xe0, 0x9f, 0xbf], [0xe0, 0xa0, 0x80], [0xe1, 0x80], [0xe1, 0x80, 0x41],
        [0xed, 0x9f, 0xbf], [0xed, 0xa0, 0x80], [0xed, 0xbf, 0xbf], [0xee, 0x80, 0x80], [0xef, 0xbf, 0xbf], [0xf0, 0x8f, 0xbf, 0xbf], [0xf0, 0x90, 0x80, 0x80], [0xf0, 0x90, 0x80],
        [0xf4, 0x8f, 0xbf, 0xbf], [0xf4, 0x90, 0x80, 0x80], [0xf5, 0x80, 0x80, 0x80], [0xff], [0x00], [0x7f],
    ];
    for (const sequence of sequences)
        for (const bytes of placed(sequence)) {
            let text: string | undefined;
            try {
                text = strict.decode(bytes);
            } catch {
                text = undefined;
            }
            assert.equal(GesWireRules.isValidUtf8(bytes), text !== undefined);
            const data = Uint8Array.from([bytes.length, ...bytes]);
            if (text === undefined) assert.throws(() => GesWireRules.readText(new GesBitReader(data), 8, 100, undefined, "p"), { code: GesWireError.invalidText });
            else assert.equal(GesWireRules.readText(new GesBitReader(data), 8, 100, undefined, "p"), text);
        }
});

test("tag names are written and read exactly when their grammar holds", () => {
    for (const length of lengths(0, 9))
        for (const place of lengths(0, Math.max(0, length - 1)))
            for (let value = 0; value < 256; value++) {
                const text = length === 0 ? "" : "aZ9bY8cX7".slice(0, place) + String.fromCharCode(value) + "aZ9bY8cX7".slice(place + 1, length);
                const valid = /^[a-z][a-zA-Z0-9]*$/.test(text) && !text.endsWith("\n");
                const buffer = new Uint8Array(20);
                const writer = new GesBitWriter(buffer);
                if (valid) {
                    GesWireRules.writeTagName(writer, text, 5, 20, "p");
                    assert.equal(GesWireRules.readTagName(new GesBitReader(buffer), 5, 20, undefined, "p"), text);
                } else {
                    assert.throws(() => GesWireRules.writeTagName(writer, text, 5, 20, "p"), { code: GesWireError.invalidTag, path: "p" });
                    assert.equal(writer.bitPosition, 0);
                }
            }
});

// Encodes the record against the baseline and requires that decoding gives it back; returns the delta.
function roundTrip(schema: GesBoundSchema, record: Uint8Array, baseline: Uint8Array): Uint8Array {
    const delta = new Uint8Array(128);
    const size = GesSchemaDelta.encode(schema, record, baseline, delta);
    const full = new Uint8Array(128);
    const decoded = GesSchemaDelta.decode(schema, delta.subarray(0, size), baseline, full);
    assert.deepEqual(full.subarray(0, decoded.byteCount), record);
    return delta;
}

test("deltas check texts like readers at every place", () => {
    const schema = layout.schema("Texts");
    const a = Uint8Array.of(0x61);
    const record = (text: Uint8Array, tag: Uint8Array): Uint8Array => {
        const data = new Uint8Array(64);
        const writer = new GesBitWriter(data);
        writer.write(5, 3);
        for (const bytes of [text, tag]) {
            writer.write(bytes.length, 5);
            for (const value of bytes) writer.write(value, 8);
        }
        return data.subarray(0, writer.finish());
    };
    const baseline = record(Uint8Array.of(0x62), Uint8Array.of(0x62));
    const check = (changed: Uint8Array, code: string | undefined, path: string): void => {
        if (code === undefined) roundTrip(schema, changed, baseline);
        else assert.throws(() => GesSchemaDelta.encode(schema, changed, baseline, new Uint8Array(64)), { code, path });
    };
    const sequences = [[0x80], [0xc3], [0xc3, 0xa9], [0xe2, 0x82], [0xe2, 0x82, 0xac], [0xed, 0xa0, 0x80], [0xf0, 0x9f, 0x98, 0x80], [0xf0, 0x9f, 0x98], [0x40], [0x5b], [0x60], [0x7b], [0x2f], [0x3a]];
    for (const sequence of sequences)
        for (const bytes of placed(sequence)) {
            check(record(bytes, a), GesWireRules.isValidUtf8(bytes) ? undefined : GesWireError.invalidText, "text");
            check(record(a, bytes), GesWireRules.isTagName(bytes) ? undefined : GesWireError.invalidTag, "tag");
        }
    check(record(a, new Uint8Array(0)), GesWireError.invalidTag, "tag");
});

test("keyed lists order text keys by their bytes", () => {
    const schema = layout.schema("Items");
    const keys = ["", "a", "b", "ab", "aaa", "aaaa", "aaab", "baaa", "aaaaaaa", "aaaaaaaa", "aaaaaaab", "aaaaaaaaa", "aaaaaaaaz", "aaaaaaaéa", "aaaaaaa😀", "aaaaaaa\uffff", "aaaaaaaaaaaaaaab", "aaaaaaaaaaaaaaaa", "é", "日", "😀"];
    const record = (first: string, second: string, value: number): Uint8Array => {
        const data = new Uint8Array(64);
        const writer = new GesBitWriter(data);
        writer.write(2, 2);
        for (const key of [first, second]) {
            GesWireRules.writeText(writer, key, 5, 20, "");
            writer.write(value, 3);
        }
        return data.subarray(0, writer.finish());
    };
    for (const first of keys)
        for (const second of keys) {
            // Only a list whose keys ascend is written by element, so a changed list shows the order.
            const delta = roundTrip(schema, record(first, second, 2), record(first, second, 1));
            assert.equal((delta[0]! & 2) === 0, GesWireRules.compareBytes(encoder.encode(first), encoder.encode(second)) < 0, `${first} ${second}`);
        }
});

test("fields of every width move bit by bit at every bit offset", () => {
    for (const offset of lengths(0, 7))
        for (const width of lengths(1, 53)) {
            const value = Number(BigInt.asUintN(width, 0xb5e6d3a9_7c4f1e93n));
            const exact = Math.ceil((offset + width) / 8);
            const expected = new Uint8Array(exact + 1).fill(0xff);
            expected.fill(0, 0, exact);
            for (let bit = 0; bit < width; bit++) if (Math.floor(value / 2 ** bit) % 2 === 1) expected[(offset + bit) >> 3]! |= 1 << ((offset + bit) & 7);
            const buffer = new Uint8Array(exact + 1).fill(0xff);
            const writer = new GesBitWriter(buffer);
            writer.write(0, offset);
            writer.write(value, width);
            assert.equal(writer.bitPosition, offset + width);
            assert.equal(writer.finish(), exact);
            assert.deepEqual(buffer, expected, `width ${width} at ${offset}`);

            const data = Uint8Array.from(expected, (byte, index) => (index === exact - 1 && (offset + width) % 8 !== 0 ? byte | (0xff << (offset + width) % 8) : byte));
            const reader = new GesBitReader(data);
            reader.read(offset, "");
            assert.equal(reader.read(width, "p"), value, `width ${width} at ${offset}`);
            assert.equal(reader.bitPosition, offset + width);

            // A buffer that ends before the field takes the bytes before its end.
            const short = new Uint8Array(exact - 1);
            const failing = new GesBitWriter(short);
            if (short.length * 8 < offset) continue;
            failing.write(0, offset);
            assert.throws(() => failing.write(value, width), { code: GesWireError.bufferTooSmall, path: "" });
            assert.equal(failing.bitPosition, short.length * 8);
            assert.deepEqual(short, expected.subarray(0, exact - 1));
        }
});
