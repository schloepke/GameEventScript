// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Deltas on bytes (specs/Schemas.md#deltas): converts between a full record and its delta against a baseline, the last
// full record the other side holds, comparing wire values. A port of C# GesSchemaDelta: the encoder writes the
// canonical delta and the decoder rejects every other form. Wire values travel as `bigint`, since a field may hold 64
// bits; counts and bit positions are `number`s.

import { GesBitReader, GesBitWriter } from "./bits.js";
import { GesWireError } from "./errors.js";
import { NodeKind, type GesBoundSchema, type SchemaNode } from "./schema-layout.js";

/** The result of {@link GesSchemaDelta.decode}: the bytes of the full record written and of the delta read. */
export interface GesSchemaDeltaDecoded {
    /** The bytes of the full record written into the buffer. */
    readonly byteCount: number;
    /** The bytes of the delta that were read. */
    readonly deltaByteCount: number;
}

/** Converts between full records and deltas of a schema on bytes, as C# `GesSchemaDelta` and Swift `GesSchemaDelta`. */
export class GesSchemaDelta {
    private constructor() {}

    /**
     * Writes the delta of a record against a baseline of the same schema into the buffer and returns its length.
     * Fails with a {@link GesWireError}: `wire.keyMismatch` when the keys differ, the reading codes for an invalid
     * input, `wire.bufferTooSmall` when the buffer does not hold the delta.
     */
    static encode(schema: GesBoundSchema, record: Uint8Array, baseline: Uint8Array, buffer: Uint8Array): number {
        check(schema, buffer, record, baseline);
        return new Encoder(schema, record, baseline, buffer).run();
    }

    /**
     * Writes the full record of a delta against its baseline into the buffer. A delta that is not the canonical delta
     * of a change fails with `wire.invalidDelta`; `byteLimit` bounds the bytes of the delta that may be read.
     */
    static decode(schema: GesBoundSchema, delta: Uint8Array, baseline: Uint8Array, buffer: Uint8Array, byteLimit = Number.MAX_SAFE_INTEGER): GesSchemaDeltaDecoded {
        check(schema, buffer, delta, baseline);
        return new Decoder(schema, delta, baseline, buffer, byteLimit).run();
    }
}

function check(schema: GesBoundSchema, buffer: Uint8Array, first: Uint8Array, second: Uint8Array): void {
    if (schema.kind !== "schema") throw new GesWireError(GesWireError.typeMismatch, "");
    // A target that overlaps an input would overwrite bytes that are still to be read.
    if (overlaps(buffer, first) || overlaps(buffer, second)) throw new GesWireError(GesWireError.overlappingBuffers, "");
}

function overlaps(a: Uint8Array, b: Uint8Array): boolean {
    return a.buffer === b.buffer && a.length > 0 && b.length > 0 && a.byteOffset < b.byteOffset + b.length && b.byteOffset < a.byteOffset + a.length;
}

const float = new DataView(new ArrayBuffer(8));
const signBit = 1n << 63n;

function difference(node: SchemaNode, index: bigint, baseline: bigint): [bigint, boolean] {
    if (!node.wrapping) return index < baseline ? [baseline - index, true] : [index - baseline, false];
    const period = node.maxIndex + 1n;
    const forward = index >= baseline ? index - baseline : period - (baseline - index);
    const negative = forward >= period - period / 2n;
    return [negative ? period - forward : forward, negative];
}

// One validated value of a fixed width, or the bits of a number.
function wire(source: GesBitReader, node: SchemaNode): bigint {
    const value = source.readBig(node.width, node.path);
    if (node.kind !== NodeKind.Float) {
        if (value > node.maxIndex) throw new GesWireError(GesWireError.invalidIndex, node.path);
        return value;
    }
    float.setBigUint64(0, value);
    const number = float.getFloat64(0);
    if (Number.isNaN(number) || value === signBit || (node.hasRange && !Number.isFinite(number))) throw new GesWireError(GesWireError.invalidNumber, node.path);
    if (node.hasRange && (number < node.lowerValue || number > node.upperValue)) throw new GesWireError(GesWireError.outOfRange, node.path);
    return value;
}

function alternative(nodes: readonly SchemaNode[], index: number, position: number): number {
    let child = index + 1;
    for (let count = 0; count < position; count++) child = nodes[child]!.next;
    return child;
}

// A field in its full encoding with its presence bit, validated and written only when asked for.
function fullField(source: GesBitReader, nodes: readonly SchemaNode[], index: number, target: GesBitWriter, write: boolean): void {
    const node = nodes[index]!;
    if (node.optional) {
        const present = source.read(1, node.path);
        if (write) target.write(present, 1);
        if (present === 0) return;
    }
    fullValue(source, nodes, index, target, write);
}

function fullValue(source: GesBitReader, nodes: readonly SchemaNode[], index: number, target: GesBitWriter, write: boolean): void {
    const node = nodes[index]!;
    switch (node.kind) {
        case NodeKind.Nothing:
            break;
        case NodeKind.Boolean: {
            const flag = source.read(1, node.path);
            if (write) target.write(flag, 1);
            break;
        }
        case NodeKind.Text:
            fullText(source, node, target, write);
            break;
        case NodeKind.List: {
            const count = node.fixed ? node.maxCount : source.read(node.width, node.path);
            if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
            if (write) target.write(count, node.width);
            for (let item = 0; item < count; item++) fullField(source, nodes, index + 1, target, write);
            break;
        }
        case NodeKind.Group:
            for (let child = index + 1; child < node.next; child = nodes[child]!.next) fullField(source, nodes, child, target, write);
            break;
        case NodeKind.Union: {
            const position = source.read(node.width, node.path);
            if (BigInt(position) > node.maxIndex) throw new GesWireError(GesWireError.invalidIndex, node.path);
            if (write) target.write(position, node.width);
            fullValue(source, nodes, alternative(nodes, index, position), target, write);
            break;
        }
        default: {
            const value = wire(source, node);
            if (write) target.write(value, node.width);
        }
    }
}

// The bytes need not start at a byte boundary, so they are checked as they pass, without a buffer.
function fullText(source: GesBitReader, node: SchemaNode, target: GesBitWriter, write: boolean): void {
    const count = node.fixed ? node.maxCount : source.read(node.width, node.path);
    if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
    source.require(count * 8, node.path);
    if (write) target.write(count, node.width);
    const text = new Utf8Scanner();
    let valid = node.isBytes || !node.isTagText || count > 0;
    for (let index = 0; index < count; index++) {
        const value = source.read(8, node.path);
        if (write) target.write(value, 8);
        if (!valid || node.isBytes) continue;
        if (node.isTagText) valid = (value >= 0x61 && value <= 0x7a) || (index > 0 && ((value >= 0x30 && value <= 0x39) || (value >= 0x41 && value <= 0x5a)));
        else valid = text.next(value);
    }
    if (!valid) throw new GesWireError(node.isTagText ? GesWireError.invalidTag : GesWireError.invalidText, node.path);
    if (!node.isTagText && !node.isBytes && !text.isComplete) throw new GesWireError(GesWireError.invalidText, node.path);
}

// The sort value of a key: an integer without a range compares with its sign, every other key by its index.
function keyOrder(key: SchemaNode, value: bigint): bigint {
    return key.kind === NodeKind.Integer && !key.hasRange ? value ^ signBit : value;
}

// A key of a keyed list where it was read: the sort value of a scalar key, or the first bit and count of a Text key's bytes.
interface KeyMark {
    order: bigint;
    bytes: number;
    count: number;
}

const noKey: KeyMark = { order: 0n, bytes: 0, count: 0 };

function readKey(source: GesBitReader, key: SchemaNode, target: GesBitWriter, write: boolean): KeyMark {
    if (key.kind !== NodeKind.Text) {
        const value = wire(source, key);
        if (write) target.write(value, key.width);
        return { order: keyOrder(key, value), bytes: 0, count: 0 };
    }
    const bytes = source.bitPosition + (key.fixed ? 0 : key.width);
    fullText(source, key, target, write);
    return { order: 0n, bytes, count: (source.bitPosition - bytes) / 8 };
}

// Compares two keys: scalars by their sort value, Text by its UTF-8 bytes, a prefix first. Both readers keep their
// positions; they may be the same reader.
function compareKeys(key: SchemaNode, first: GesBitReader, a: KeyMark, second: GesBitReader, b: KeyMark): number {
    if (key.kind !== NodeKind.Text) return a.order < b.order ? -1 : a.order > b.order ? 1 : 0;
    const firstAt = first.bitPosition;
    const secondAt = second.bitPosition;
    let result = 0;
    const shared = Math.min(a.count, b.count);
    for (let index = 0; index < shared && result === 0; index++) {
        first.seek(a.bytes + index * 8);
        const left = first.read(8, key.path);
        second.seek(b.bytes + index * 8);
        result = left - second.read(8, key.path);
    }
    first.seek(firstAt);
    second.seek(secondAt);
    return result !== 0 ? Math.sign(result) : Math.sign(a.count - b.count);
}

// Writes a key that was read from `source` again; `source` keeps its position.
function writeKey(key: SchemaNode, source: GesBitReader, mark: KeyMark, target: GesBitWriter): void {
    if (key.kind !== NodeKind.Text) {
        target.write(keyOrder(key, mark.order), key.width);
        return;
    }
    if (!key.fixed) target.write(mark.count, key.width);
    const at = source.bitPosition;
    source.seek(mark.bytes);
    for (let index = 0; index < mark.count; index++) target.write(source.read(8, key.path), 8);
    source.seek(at);
}

// A keyed list in its full encoding, validated and written only when asked for; returns whether its keys ascend strictly.
function ascending(source: GesBitReader, nodes: readonly SchemaNode[], index: number, target: GesBitWriter, write: boolean): boolean {
    const node = nodes[index]!;
    const key = nodes[index + 2]!;
    const count = source.read(node.width, node.path);
    if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
    if (write) target.write(count, node.width);
    let result = true;
    let previous = noKey;
    for (let item = 0; item < count; item++) {
        const mark = readKey(source, key, target, write);
        if (item > 0 && compareKeys(key, source, mark, source, previous) <= 0) result = false;
        previous = mark;
        rest(source, nodes, index, target, write);
    }
    return result;
}

// The fields of a keyed list's element after its key.
function rest(source: GesBitReader, nodes: readonly SchemaNode[], index: number, target: GesBitWriter, write: boolean): void {
    const end = nodes[index + 1]!.next;
    for (let child = nodes[index + 2]!.next; child < end; child = nodes[child]!.next) fullField(source, nodes, child, target, write);
}

// The first pass over a keyed list validates the rest of an element it does not write; later passes only skip it.
function pass(source: GesBitReader, nodes: readonly SchemaNode[], index: number, target: GesBitWriter, validate: boolean): void {
    if (validate) rest(source, nodes, index, target, false);
    else skipRest(source, nodes, index);
}

function skipRest(source: GesBitReader, nodes: readonly SchemaNode[], index: number): void {
    const end = nodes[index + 1]!.next;
    for (let child = nodes[index + 2]!.next; child < end; child = nodes[child]!.next) skip(source, nodes, child);
}

// Copies the fields of a keyed list's element after its key, which an earlier pass validated, as raw bits.
function copyRest(source: GesBitReader, nodes: readonly SchemaNode[], index: number, target: GesBitWriter): void {
    const start = source.bitPosition;
    skipRest(source, nodes, index);
    const end = source.bitPosition;
    source.seek(start);
    for (let left = end - start; left > 0; ) {
        const width = Math.min(left, 32);
        target.write(source.read(width, ""), width);
        left -= width;
    }
}

function skip(source: GesBitReader, nodes: readonly SchemaNode[], index: number): void {
    const node = nodes[index]!;
    if (node.optional && source.read(1, node.path) === 0) return;
    skipValue(source, nodes, index);
}

function skipValue(source: GesBitReader, nodes: readonly SchemaNode[], index: number): void {
    const node = nodes[index]!;
    switch (node.kind) {
        case NodeKind.Text: {
            const length = node.fixed ? node.maxCount : source.read(node.width, node.path);
            source.seek(source.bitPosition + length * 8);
            break;
        }
        case NodeKind.List: {
            const count = node.fixed ? node.maxCount : source.read(node.width, node.path);
            for (let item = 0; item < count; item++) skip(source, nodes, index + 1);
            break;
        }
        case NodeKind.Group:
            for (let child = index + 1; child < node.next; child = nodes[child]!.next) skip(source, nodes, child);
            break;
        case NodeKind.Union:
            skipValue(source, nodes, alternative(nodes, index, source.read(node.width, node.path)));
            break;
        default:
            source.seek(source.bitPosition + node.width);
    }
}

function equal(first: GesBitReader, firstStart: number, firstEnd: number, second: GesBitReader, secondStart: number, secondEnd: number): boolean {
    if (firstEnd - firstStart !== secondEnd - secondStart) return false;
    let same = true;
    first.seek(firstStart);
    second.seek(secondStart);
    for (let left = firstEnd - firstStart; left > 0 && same; ) {
        const width = Math.min(left, 32);
        same = first.read(width, "") === second.read(width, "");
        left -= width;
    }
    first.seek(firstEnd);
    second.seek(secondEnd);
    return same;
}

class Utf8Scanner {
    private more = 0;
    private least = 0;
    private value = 0;

    get isComplete(): boolean {
        return this.more === 0;
    }

    next(next: number): boolean {
        if (this.more > 0) {
            if ((next & 0xc0) !== 0x80) return false;
            this.value = (this.value << 6) | (next & 0x3f);
            return --this.more > 0 || (this.value >= this.least && this.value <= 0x10ffff && (this.value < 0xd800 || this.value > 0xdfff));
        }
        if (next < 0x80) return true;
        if (next >= 0xc2 && next <= 0xdf) [this.more, this.least, this.value] = [1, 0x80, next & 0x1f];
        else if (next >= 0xe0 && next <= 0xef) [this.more, this.least, this.value] = [2, 0x800, next & 0x0f];
        else if (next >= 0xf0 && next <= 0xf4) [this.more, this.least, this.value] = [3, 0x10000, next & 0x07];
        else return false;
        return true;
    }
}

const removed = 0;
const added = 1;
const changed = 2;

class Encoder {
    private readonly nodes: readonly SchemaNode[];
    private readonly fieldCount: number;
    private readonly packed: boolean;
    private readonly record: GesBitReader;
    private readonly baseline: GesBitReader;
    private readonly writer: GesBitWriter;

    constructor(schema: GesBoundSchema, record: Uint8Array, baseline: Uint8Array, buffer: Uint8Array) {
        this.packed = schema.packed;
        this.nodes = schema.nodes;
        this.fieldCount = schema.fieldCount;
        this.record = new GesBitReader(record);
        this.baseline = new GesBitReader(baseline);
        this.writer = new GesBitWriter(buffer);
    }

    run(): number {
        let start = 0;
        if (this.nodes.length > 0 && this.nodes[0]!.key) {
            const key = this.nodes[0]!;
            const value = readKey(this.record, key, this.writer, false);
            const held = readKey(this.baseline, key, this.writer, false);
            if (compareKeys(key, this.record, value, this.baseline, held) !== 0) throw new GesWireError(GesWireError.keyMismatch, key.path);
            writeKey(key, this.record, value, this.writer);
            start = key.next;
        }
        if (this.packed) this.wholeRecord();
        else this.group(start, this.nodes.length, this.fieldCount);
        this.record.finish();
        this.baseline.finish();
        return this.writer.finish();
    }

    // A packed record changes as a whole, also as the root: a change bit, then its word when it differs.
    private wholeRecord(): void {
        const nodes = this.nodes;
        const recordStart = this.record.bitPosition;
        for (let index = 0; index < nodes.length; index = nodes[index]!.next) fullField(this.record, nodes, index, this.writer, false);
        const recordEnd = this.record.bitPosition;
        const baselineStart = this.baseline.bitPosition;
        for (let index = 0; index < nodes.length; index = nodes[index]!.next) fullField(this.baseline, nodes, index, this.writer, false);
        if (equal(this.record, recordStart, recordEnd, this.baseline, baselineStart, this.baseline.bitPosition)) {
            this.writer.write(0, 1);
            return;
        }
        this.writer.write(1, 1);
        this.record.seek(recordStart);
        for (let index = 0; index < nodes.length; index = nodes[index]!.next) fullField(this.record, nodes, index, this.writer, true);
    }

    // The change bits come first and are set as the fields turn out to differ.
    private group(start: number, end: number, count: number): boolean {
        const first = this.writer.bitPosition;
        for (let left = count; left > 0; left -= 32) this.writer.write(0, Math.min(left, 32));
        let result = false;
        let ordinal = 0;
        for (let index = start; index < end; index = this.nodes[index]!.next, ordinal++) {
            if (!this.field(index)) continue;
            this.writer.setBit(first + ordinal);
            result = true;
        }
        return result;
    }

    // Writes the payload of a changed field and nothing for an unchanged one.
    private field(index: number): boolean {
        const node = this.nodes[index]!;
        if (!node.optional) return this.payload(index);
        const present = this.record.read(1, node.path) === 1;
        const held = this.baseline.read(1, node.path) === 1;
        if (!present && !held) return false;
        if (present !== held) {
            this.writer.write(present ? 1 : 0, 1);
            if (present) fullValue(this.record, this.nodes, index, this.writer, true);
            else fullValue(this.baseline, this.nodes, index, this.writer, false);
            return true;
        }
        const entry = this.writer.bitPosition;
        this.writer.write(1, 1);
        if (this.payload(index)) return true;
        this.writer.rewind(entry);
        return false;
    }

    private payload(index: number): boolean {
        const node = this.nodes[index]!;
        switch (node.kind) {
            case NodeKind.Nothing:
                return false;
            case NodeKind.Boolean:
                return this.record.read(1, node.path) !== this.baseline.read(1, node.path);
            case NodeKind.List:
                return node.keyedElements ? this.keyedList(index) : this.whole(index);
            case NodeKind.Text:
                return this.whole(index);
            case NodeKind.Group: {
                if (node.packed) return this.whole(index);
                const start = this.writer.bitPosition;
                if (this.group(index + 1, node.next, node.childCount)) return true;
                this.writer.rewind(start);
                return false;
            }
            case NodeKind.Union:
                return this.union(index);
            default:
                return this.number(node);
        }
    }

    private number(node: SchemaNode): boolean {
        const value = wire(this.record, node);
        const held = wire(this.baseline, node);
        if (value === held) return false;
        if (node.deltaRange === 0n) {
            this.writer.write(value, node.width);
            return true;
        }
        const [distance, negative] = difference(node, value, held);
        if (distance > node.deltaRange) {
            this.writer.write(1, 1);
            this.writer.write(value, node.width);
            return true;
        }
        this.writer.write(0, 1);
        this.writer.write(negative ? node.deltaRange - distance : node.deltaRange + distance, node.deltaWidth);
        return true;
    }

    // A Text or List is compared and replaced as a whole.
    private whole(index: number): boolean {
        const recordStart = this.record.bitPosition;
        fullValue(this.record, this.nodes, index, this.writer, false);
        const recordEnd = this.record.bitPosition;
        const baselineStart = this.baseline.bitPosition;
        fullValue(this.baseline, this.nodes, index, this.writer, false);
        if (equal(this.record, recordStart, recordEnd, this.baseline, baselineStart, this.baseline.bitPosition)) return false;
        this.record.seek(recordStart);
        fullValue(this.record, this.nodes, index, this.writer, true);
        return true;
    }

    // Unchanged, whole when one side's keys do not ascend strictly, and otherwise by element. The first pass validates
    // both lists, finds whether they ascend and already writes the removed section, which is dropped again when the list
    // is unchanged or goes whole.
    private keyedList(index: number): boolean {
        const entry = this.writer.bitPosition;
        const recordStart = this.record.bitPosition;
        const baselineStart = this.baseline.bitPosition;
        this.writer.write(0, 1);
        const ascends = this.section(index, recordStart, baselineStart, removed);
        const recordEnd = this.record.bitPosition;
        const baselineEnd = this.baseline.bitPosition;
        if (equal(this.record, recordStart, recordEnd, this.baseline, baselineStart, baselineEnd)) {
            this.writer.rewind(entry);
            return false;
        }
        if (!ascends) {
            this.writer.rewind(entry);
            this.writer.write(1, 1);
            this.record.seek(recordStart);
            fullValue(this.record, this.nodes, index, this.writer, true);
            return true;
        }
        this.section(index, recordStart, baselineStart, added);
        this.section(index, recordStart, baselineStart, changed);
        this.record.seek(recordEnd);
        this.baseline.seek(baselineEnd);
        return true;
    }

    // One merge pass over both lists writes one section; its count is set afterwards, since only the nested deltas tell
    // whether a kept element changed. Returns whether the keys of both lists ascend strictly.
    private section(index: number, recordStart: number, baselineStart: number, section: number): boolean {
        const nodes = this.nodes;
        const node = nodes[index]!;
        const key = nodes[index + 2]!;
        this.record.seek(recordStart);
        this.baseline.seek(baselineStart);
        let recordLeft = this.record.read(node.width, node.path);
        if (recordLeft > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
        const baselineCount = this.baseline.read(node.width, node.path);
        if (baselineCount > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
        const countBit = this.writer.bitPosition;
        this.writer.write(0, node.width);
        let count = 0;
        let position = 0;
        let ascends = true;
        let recordKey = recordLeft > 0 ? readKey(this.record, key, this.writer, false) : noKey;
        let baselineKey = baselineCount > 0 ? readKey(this.baseline, key, this.writer, false) : noKey;
        while (recordLeft > 0 || position < baselineCount) {
            const holdsRecord = recordLeft > 0;
            const holdsBaseline = position < baselineCount;
            const order = holdsRecord && holdsBaseline ? compareKeys(key, this.record, recordKey, this.baseline, baselineKey) : 0;
            const useRecord = holdsRecord && (!holdsBaseline || order <= 0);
            const useBaseline = holdsBaseline && (!holdsRecord || order >= 0);
            if (useRecord && useBaseline) {
                if (section === changed) {
                    const entry = this.writer.bitPosition;
                    this.writer.write(position, node.positionWidth);
                    if (this.group(key.next, nodes[index + 1]!.next, nodes[index + 1]!.childCount - 1)) count++;
                    else this.writer.rewind(entry);
                } else {
                    pass(this.record, nodes, index, this.writer, section === removed);
                    pass(this.baseline, nodes, index, this.writer, section === removed);
                }
            } else if (useRecord) {
                if (section === added) {
                    writeKey(key, this.record, recordKey, this.writer);
                    copyRest(this.record, nodes, index, this.writer);
                    count++;
                } else {
                    pass(this.record, nodes, index, this.writer, section === removed);
                }
            } else {
                if (section === removed) {
                    this.writer.write(position, node.positionWidth);
                    count++;
                }
                pass(this.baseline, nodes, index, this.writer, section === removed);
            }
            if (useRecord && --recordLeft > 0) {
                const next = readKey(this.record, key, this.writer, false);
                ascends &&= compareKeys(key, this.record, next, this.record, recordKey) > 0;
                recordKey = next;
            }
            if (useBaseline && ++position < baselineCount) {
                const next = readKey(this.baseline, key, this.writer, false);
                ascends &&= compareKeys(key, this.baseline, next, this.baseline, baselineKey) > 0;
                baselineKey = next;
            }
        }
        for (let bit = 0; bit < node.width; bit++) if (Math.floor(count / 2 ** bit) % 2 !== 0) this.writer.setBit(countBit + bit);
        return ascends;
    }

    private union(index: number): boolean {
        const node = this.nodes[index]!;
        const position = wire(this.record, node);
        const held = wire(this.baseline, node);
        const chosen = alternative(this.nodes, index, Number(position));
        if (position !== held) {
            this.writer.write(position, node.width);
            fullValue(this.record, this.nodes, chosen, this.writer, true);
            fullValue(this.baseline, this.nodes, alternative(this.nodes, index, Number(held)), this.writer, false);
            return true;
        }
        const entry = this.writer.bitPosition;
        this.writer.write(position, node.width);
        if (this.payload(chosen)) return true;
        this.writer.rewind(entry);
        return false;
    }
}

class Decoder {
    private readonly nodes: readonly SchemaNode[];
    private readonly fieldCount: number;
    private readonly packed: boolean;
    private readonly delta: GesBitReader;
    private readonly baseline: GesBitReader;
    private readonly writer: GesBitWriter;

    constructor(schema: GesBoundSchema, delta: Uint8Array, baseline: Uint8Array, buffer: Uint8Array, byteLimit: number) {
        this.packed = schema.packed;
        this.nodes = schema.nodes;
        this.fieldCount = schema.fieldCount;
        this.delta = new GesBitReader(delta, byteLimit);
        this.baseline = new GesBitReader(baseline);
        this.writer = new GesBitWriter(buffer);
    }

    run(): GesSchemaDeltaDecoded {
        let start = 0;
        if (this.nodes.length > 0 && this.nodes[0]!.key) {
            const key = this.nodes[0]!;
            const value = readKey(this.delta, key, this.writer, false);
            const held = readKey(this.baseline, key, this.writer, false);
            if (compareKeys(key, this.delta, value, this.baseline, held) !== 0) throw new GesWireError(GesWireError.invalidDelta, key.path);
            writeKey(key, this.delta, value, this.writer);
            start = key.next;
        }
        if (this.packed) this.wholeRecord();
        else this.group(start, this.nodes.length, this.fieldCount, "");
        const deltaByteCount = this.delta.finish();
        this.baseline.finish();
        return { byteCount: this.writer.finish(), deltaByteCount };
    }

    // A packed record's delta: its baseline when the change bit is clear, else its word, which must differ.
    private wholeRecord(): void {
        const nodes = this.nodes;
        if (this.delta.read(1, "") === 0) {
            for (let index = 0; index < nodes.length; index = nodes[index]!.next) fullField(this.baseline, nodes, index, this.writer, true);
            return;
        }
        const deltaStart = this.delta.bitPosition;
        for (let index = 0; index < nodes.length; index = nodes[index]!.next) fullField(this.delta, nodes, index, this.writer, true);
        const deltaEnd = this.delta.bitPosition;
        const baselineStart = this.baseline.bitPosition;
        for (let index = 0; index < nodes.length; index = nodes[index]!.next) fullField(this.baseline, nodes, index, this.writer, false);
        if (equal(this.delta, deltaStart, deltaEnd, this.baseline, baselineStart, this.baseline.bitPosition)) throw new GesWireError(GesWireError.invalidDelta, "");
    }

    private group(start: number, end: number, count: number, path: string): boolean {
        this.delta.require(count, path);
        let bit = this.delta.bitPosition;
        this.delta.seek(bit + count);
        let result = false;
        for (let index = start; index < end; index = this.nodes[index]!.next, bit++) {
            const payload = this.delta.bitPosition;
            this.delta.seek(bit);
            const set = this.delta.read(1, this.nodes[index]!.path) === 1;
            this.delta.seek(payload);
            if (set) {
                this.field(index);
                result = true;
            } else {
                fullField(this.baseline, this.nodes, index, this.writer, true);
            }
        }
        return result;
    }

    private field(index: number): void {
        const node = this.nodes[index]!;
        if (!node.optional) {
            this.payload(index);
            return;
        }
        const present = this.delta.read(1, node.path) === 1;
        const held = this.baseline.read(1, node.path) === 1;
        if (!present && !held) throw new GesWireError(GesWireError.invalidDelta, node.path);
        this.writer.write(present ? 1 : 0, 1);
        if (present && held) this.payload(index);
        else if (present) fullValue(this.delta, this.nodes, index, this.writer, true);
        else fullValue(this.baseline, this.nodes, index, this.writer, false);
    }

    // The payload of a field whose change bit is set, which must be a change.
    private payload(index: number): void {
        const node = this.nodes[index]!;
        switch (node.kind) {
            case NodeKind.Nothing:
                throw new GesWireError(GesWireError.invalidDelta, node.path);
            case NodeKind.Boolean:
                this.writer.write(this.baseline.read(1, node.path) ^ 1, 1);
                break;
            case NodeKind.List:
                if (node.keyedElements) this.keyedList(index);
                else this.wholePayload(index);
                break;
            case NodeKind.Text:
                this.wholePayload(index);
                break;
            case NodeKind.Group:
                // A packed record changes as a whole: its word follows the change bit.
                if (node.packed) this.wholePayload(index);
                else if (!this.group(index + 1, node.next, node.childCount, node.path)) throw new GesWireError(GesWireError.invalidDelta, node.path);
                break;
            case NodeKind.Union:
                this.union(index);
                break;
            default:
                this.writer.write(this.number(node), node.width);
        }
    }

    // A field that changes as a whole: its full value, which must differ from the baseline's.
    private wholePayload(index: number): void {
        const node = this.nodes[index]!;
        const deltaStart = this.delta.bitPosition;
        fullValue(this.delta, this.nodes, index, this.writer, true);
        const deltaEnd = this.delta.bitPosition;
        const baselineStart = this.baseline.bitPosition;
        fullValue(this.baseline, this.nodes, index, this.writer, false);
        if (equal(this.delta, deltaStart, deltaEnd, this.baseline, baselineStart, this.baseline.bitPosition)) throw new GesWireError(GesWireError.invalidDelta, node.path);
    }

    private keyedList(index: number): void {
        const node = this.nodes[index]!;
        if (this.delta.read(1, node.path) === 1) this.wholeKeyedList(index);
        else this.elementKeyedList(index);
    }

    private wholeKeyedList(index: number): void {
        const node = this.nodes[index]!;
        const deltaStart = this.delta.bitPosition;
        const deltaAscending = ascending(this.delta, this.nodes, index, this.writer, true);
        const deltaEnd = this.delta.bitPosition;
        const baselineStart = this.baseline.bitPosition;
        const baselineAscending = ascending(this.baseline, this.nodes, index, this.writer, false);
        if ((deltaAscending && baselineAscending) || equal(this.delta, deltaStart, deltaEnd, this.baseline, baselineStart, this.baseline.bitPosition))
            throw new GesWireError(GesWireError.invalidDelta, node.path);
    }

    private count(node: SchemaNode): number {
        const count = this.delta.read(node.width, node.path);
        if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
        return count;
    }

    // The removed positions ascending inside the baseline.
    private positions(node: SchemaNode, count: number, baselineCount: number): void {
        let previous = 0;
        for (let item = 0; item < count; item++) {
            const position = this.delta.read(node.positionWidth, node.path);
            if (position >= baselineCount || (item > 0 && position <= previous)) throw new GesWireError(GesWireError.invalidDelta, node.path);
            previous = position;
        }
    }

    // Checks run in wire order; one that needs the baseline belongs to the item that triggers it. The sections are then
    // read side by side through their own cursors.
    private elementKeyedList(index: number): void {
        const nodes = this.nodes;
        const node = nodes[index]!;
        const key = nodes[index + 2]!;
        const baselineStart = this.baseline.bitPosition;
        if (!ascending(this.baseline, nodes, index, this.writer, false)) throw new GesWireError(GesWireError.invalidDelta, node.path);
        this.baseline.seek(baselineStart);
        const baselineCount = this.baseline.read(node.width, node.path);
        const elementsStart = this.baseline.bitPosition;

        const removedCursor = { at: 0, left: this.count(node) };
        removedCursor.at = this.delta.bitPosition;
        this.positions(node, removedCursor.left, baselineCount);
        const addedCursor = { at: 0, left: this.count(node) };
        addedCursor.at = this.delta.bitPosition;
        let previous = noKey;
        let heldLeft = baselineCount;
        let heldKey = noKey;
        let holds = false;
        for (let item = 0; item < addedCursor.left; item++) {
            const addedKey = readKey(this.delta, key, this.writer, false);
            if (item > 0 && compareKeys(key, this.delta, addedKey, this.delta, previous) <= 0) throw new GesWireError(GesWireError.invalidDelta, node.path);
            previous = addedKey;
            for (;;) {
                if (!holds) {
                    if (heldLeft === 0) break;
                    heldKey = readKey(this.baseline, key, this.writer, false);
                    skipRest(this.baseline, nodes, index);
                    heldLeft--;
                    holds = true;
                }
                const order = compareKeys(key, this.baseline, heldKey, this.delta, addedKey);
                if (order === 0) throw new GesWireError(GesWireError.invalidDelta, node.path);
                if (order > 0) break;
                holds = false;
            }
            rest(this.delta, nodes, index, this.writer, false);
        }

        this.baseline.seek(elementsStart);
        const changedCursor = { at: 0, left: this.count(node) };
        changedCursor.at = this.delta.bitPosition;
        if (removedCursor.left === 0 && addedCursor.left === 0 && changedCursor.left === 0) throw new GesWireError(GesWireError.invalidDelta, node.path);
        const resultCount = baselineCount - removedCursor.left + addedCursor.left;
        if (resultCount > node.maxCount) throw new GesWireError(GesWireError.invalidDelta, node.path);
        this.writer.write(resultCount, node.width);

        let nextRemoved = this.nextPosition(node, removedCursor);
        let nextChanged = this.nextPosition(node, changedCursor);
        let addedKey = addedCursor.left > 0 ? this.addedKey(key, addedCursor) : noKey;
        for (let position = 0; position < baselineCount; position++) {
            const held = readKey(this.baseline, key, this.writer, false);
            while (addedCursor.left > 0 && compareKeys(key, this.delta, addedKey, this.baseline, held) < 0) addedKey = this.writeAdded(index, addedCursor, addedKey);
            if (position === nextRemoved) {
                if (position === nextChanged) throw new GesWireError(GesWireError.invalidDelta, node.path);
                skipRest(this.baseline, nodes, index);
                nextRemoved = this.nextPosition(node, removedCursor);
            } else if (position === nextChanged) {
                writeKey(key, this.baseline, held, this.writer);
                this.delta.seek(changedCursor.at);
                if (!this.group(key.next, nodes[index + 1]!.next, nodes[index + 1]!.childCount - 1, nodes[index + 1]!.path))
                    throw new GesWireError(GesWireError.invalidDelta, nodes[index + 1]!.path);
                changedCursor.at = this.delta.bitPosition;
                const before = nextChanged;
                nextChanged = this.nextPosition(node, changedCursor);
                if (nextChanged <= before) throw new GesWireError(GesWireError.invalidDelta, node.path);
            } else {
                writeKey(key, this.baseline, held, this.writer);
                copyRest(this.baseline, nodes, index, this.writer);
            }
        }
        // A changed position beyond the baseline was never reached.
        if (nextChanged !== Number.MAX_SAFE_INTEGER) throw new GesWireError(GesWireError.invalidDelta, node.path);
        while (addedCursor.left > 0) addedKey = this.writeAdded(index, addedCursor, addedKey);
        this.delta.seek(changedCursor.at);
    }

    // The next position of a section, or the largest number when it has ended.
    private nextPosition(node: SchemaNode, cursor: { at: number; left: number }): number {
        if (cursor.left === 0) return Number.MAX_SAFE_INTEGER;
        cursor.left--;
        this.delta.seek(cursor.at);
        const position = this.delta.read(node.positionWidth, node.path);
        cursor.at = this.delta.bitPosition;
        return position;
    }

    private addedKey(key: SchemaNode, cursor: { at: number; left: number }): KeyMark {
        this.delta.seek(cursor.at);
        const mark = readKey(this.delta, key, this.writer, false);
        cursor.at = this.delta.bitPosition;
        return mark;
    }

    private writeAdded(index: number, cursor: { at: number; left: number }, addedKey: KeyMark): KeyMark {
        const key = this.nodes[index + 2]!;
        writeKey(key, this.delta, addedKey, this.writer);
        this.delta.seek(cursor.at);
        copyRest(this.delta, this.nodes, index, this.writer);
        cursor.at = this.delta.bitPosition;
        return --cursor.left > 0 ? this.addedKey(key, cursor) : addedKey;
    }

    private number(node: SchemaNode): bigint {
        const held = wire(this.baseline, node);
        if (node.deltaRange === 0n || this.delta.read(1, node.path) === 1) {
            const value = wire(this.delta, node);
            if (value === held || (node.deltaRange > 0n && difference(node, value, held)[0] <= node.deltaRange)) throw new GesWireError(GesWireError.invalidDelta, node.path);
            return value;
        }
        const range = this.delta.readBig(node.deltaWidth, node.path);
        if (range > node.deltaRange * 2n || range === node.deltaRange) throw new GesWireError(GesWireError.invalidDelta, node.path);
        return range > node.deltaRange ? forward(node, held, range - node.deltaRange) : backward(node, held, node.deltaRange - range);
    }

    private union(index: number): void {
        const node = this.nodes[index]!;
        const position = wire(this.delta, node);
        const held = wire(this.baseline, node);
        this.writer.write(position, node.width);
        const chosen = alternative(this.nodes, index, Number(position));
        if (position === held) {
            this.payload(chosen);
            return;
        }
        fullValue(this.delta, this.nodes, chosen, this.writer, true);
        fullValue(this.baseline, this.nodes, alternative(this.nodes, index, Number(held)), this.writer, false);
    }
}

function forward(node: SchemaNode, held: bigint, distance: bigint): bigint {
    if (node.wrapping) return distance >= node.maxIndex + 1n - held ? held - (node.maxIndex + 1n - distance) : held + distance;
    if (distance > node.maxIndex - held) throw new GesWireError(GesWireError.invalidDelta, node.path);
    return held + distance;
}

function backward(node: SchemaNode, held: bigint, distance: bigint): bigint {
    if (distance <= held) return held - distance;
    if (!node.wrapping) throw new GesWireError(GesWireError.invalidDelta, node.path);
    return node.maxIndex + 1n - (distance - held);
}
