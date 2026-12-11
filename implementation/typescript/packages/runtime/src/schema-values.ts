// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The value decoding of a full record (specs/Schemas.md#record-values), as C# GesSchemaValues.Decode without computed
// fields: a store entry's view state becomes the Record a view reads and whose content hash the receiver checks.

import { GesBitReader } from "./bits.js";
import { GesApiError, GesWireError } from "./errors.js";
import { GesHandle } from "./handle.js";
import { utf8Decode, utf8Encode } from "./utf8.js";
import { encodeValueObject } from "./json.js";
import { NodeKind, NodeShape, type GesBoundSchema, type SchemaNode } from "./schema-layout.js";
import { GesValue } from "./value.js";
import { GesWireRules } from "./wire-rules.js";

const float = new DataView(new ArrayBuffer(8));
const signBit = 1n << 63n;

/** The values of bound schemas (specs/Schemas.md#record-values), as C# `GesSchemaValues` and Swift `SchemaValues`. */
export const GesSchemaValues = {
    /**
     * Decodes the full record of a schema, which must fill the bytes exactly, into a Record of the schema's name.
     * Absent optional fields are left out and computed fields are not derived. Box, Disc and Poly fields have no value
     * in the TypeScript client and fail with a GesApiError.
     * @throws {@link GesWireError} for bytes that are no valid record of the schema.
     */
    decode(schema: GesBoundSchema, data: Uint8Array): GesValue {
        const reader = new GesBitReader(data);
        const value = record(reader, schema.nodes, schema.name, 0, schema.nodes.length);
        if (reader.finish() !== data.length) throw new GesWireError(GesWireError.invalidPadding, "");
        return value;
    },

    /**
     * The UTF-8 bytes whose SHA-256 is a record's content hash (specs/Schemas.md#content-hash): the compact product
     * JSON value object of the value, with sorted keys and without the envelope.
     */
    contentHashInput(value: GesValue): Uint8Array {
        return utf8Encode(encodeValueObject(value));
    },
};

function record(reader: GesBitReader, nodes: readonly SchemaNode[], name: string, start: number, end: number): GesValue {
    const entries: [string, GesValue][] = [];
    for (let index = start; index < end; index = nodes[index]!.next) {
        const value = field(reader, nodes, index);
        if (value !== undefined) entries.push([nodes[index]!.name, value]);
    }
    return GesValue.record(name, entries);
}

// A field with its presence bit; undefined when an optional field is absent.
function field(reader: GesBitReader, nodes: readonly SchemaNode[], index: number): GesValue | undefined {
    const node = nodes[index]!;
    if (node.optional && reader.read(1, node.path) === 0) return undefined;
    return value(reader, nodes, index);
}

function value(reader: GesBitReader, nodes: readonly SchemaNode[], index: number): GesValue {
    const node = nodes[index]!;
    if (node.shape === NodeShape.Geometry) throw new GesApiError("Box, Disc and Poly values are not supported by the TypeScript client.");
    switch (node.kind) {
        case NodeKind.Nothing:
            return GesValue.nothing;
        case NodeKind.Boolean:
            return GesValue.boolean(reader.read(1, node.path) === 1);
        case NodeKind.Tag:
            return GesValue.tag(node.tags![Number(checked(reader, node))]!);
        case NodeKind.Flags: {
            const mask = reader.readBig(node.width, node.path);
            const entries: [string, GesValue][] = [];
            node.tags!.forEach((tag, bit) => {
                if (((mask >> BigInt(bit)) & 1n) === 1n) entries.push([tag, GesValue.boolean(true)]);
            });
            return GesValue.map(entries);
        }
        case NodeKind.Text: {
            const count = node.fixed ? node.maxCount : reader.read(node.width, node.path);
            if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
            const bytes = new Uint8Array(count);
            reader.readBytes(bytes, node.path);
            if (node.isBytes) return GesValue.bytes(bytes);
            if (node.isTagText ? !GesWireRules.isTagName(bytes) : !GesWireRules.isValidUtf8(bytes))
                throw new GesWireError(node.isTagText ? GesWireError.invalidTag : GesWireError.invalidText, node.path);
            const text = utf8Decode(bytes);
            return node.isTagText ? GesValue.tag(text) : GesValue.text(text);
        }
        case NodeKind.Union: {
            const position = Number(checked(reader, node));
            let selected = index + 1;
            for (let skipped = 0; skipped < position; skipped++) selected = nodes[selected]!.next;
            return value(reader, nodes, selected);
        }
        case NodeKind.List: {
            const count = node.fixed ? node.maxCount : reader.read(node.width, node.path);
            if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
            if (node.shape === NodeShape.HandleMap) return handleMap(reader, nodes, index, count);
            const items: GesValue[] = [];
            for (let item = 0; item < count; item++) items.push(field(reader, nodes, index + 1) ?? GesValue.nothing);
            return node.shape === NodeShape.Dice ? GesValue.dice(items.map((roll) => Number(roll.asInteger))) : GesValue.list(items);
        }
        case NodeKind.Group: {
            if (node.shape === NodeShape.Handle) return GesValue.handle(handle(reader, nodes, index));
            if (node.shape === NodeShape.Point || node.shape === NodeShape.Vector) {
                const axes = [0, 0, 0];
                for (let axis = index + 1; axis < node.next; axis = nodes[axis]!.next) {
                    const component = number(reader, nodes[axis]!);
                    axes["xyz".indexOf(nodes[axis]!.name)] = component;
                }
                return node.shape === NodeShape.Point ? GesValue.point(axes[0]!, axes[1]!, axes[2]!, node.unit) : GesValue.vector(axes[0]!, axes[1]!, axes[2]!, node.unit);
            }
            return record(reader, nodes, node.schemaName, index + 1, node.next);
        }
        case NodeKind.Integer: {
            const index = checked(reader, node);
            const integer = node.hasRange ? BigInt.asIntN(64, node.lower + index) : BigInt.asIntN(64, index);
            return GesValue.integer(integer, node.unit);
        }
        default: {
            const result = number(reader, node);
            return node.percentage ? GesValue.percentage(result) : GesValue.float(result, node.unit);
        }
    }
}

// An index of a fixed width that must not exceed its largest index.
function checked(reader: GesBitReader, node: SchemaNode): bigint {
    const index = reader.readBig(node.width, node.path);
    if (index > node.maxIndex) throw new GesWireError(GesWireError.invalidIndex, node.path);
    return index;
}

// A numeric field as a binary64, as C# GesSchemaReader.ReadNumber.
function number(reader: GesBitReader, node: SchemaNode): number {
    if (node.kind === NodeKind.Integer) {
        const index = checked(reader, node);
        return Number(node.hasRange ? BigInt.asIntN(64, node.lower + index) : BigInt.asIntN(64, index));
    }
    if (node.kind === NodeKind.Quantized) return GesWireRules.quantizedValue(Number(checked(reader, node)), Number(node.lower), node.numerator, node.tenPower);
    const bits = reader.readBig(64, node.path);
    float.setBigUint64(0, bits);
    const result = float.getFloat64(0);
    if (Number.isNaN(result) || bits === signBit || (node.hasRange && !Number.isFinite(result))) throw new GesWireError(GesWireError.invalidNumber, node.path);
    if (node.hasRange && (result < node.lowerValue || result > node.upperValue)) throw new GesWireError(GesWireError.outOfRange, node.path);
    return result;
}

// A handle group: the id or the root's id, the version when the field carries it, and the part of a type with one.
function handle(reader: GesBitReader, nodes: readonly SchemaNode[], index: number): GesHandle {
    const node = nodes[index]!;
    let child = index + 1;
    const id = value(reader, nodes, child);
    child = nodes[child]!.next;
    let version = GesValue.nothing;
    if (child < node.next && nodes[child]!.name === "version") {
        version = value(reader, nodes, child);
        child = nodes[child]!.next;
    }
    const part = child < node.next ? value(reader, nodes, child) : GesValue.nothing;
    return GesHandle.fromWire(node.schemaName, id, version, part, node.keyedHandle);
}

function handleMap(reader: GesBitReader, nodes: readonly SchemaNode[], index: number, count: number): GesValue {
    const key = index + 2;
    const element = nodes[key]!.next;
    const keys: GesValue[] = [];
    const values: GesValue[] = [];
    let previous: GesHandle | undefined;
    for (let position = 0; position < count; position++) {
        const next = handle(reader, nodes, key);
        if (previous !== undefined && GesHandle.compare(previous, next) >= 0) throw new GesWireError(GesWireError.invalidKeyOrder, nodes[key]!.path);
        previous = next;
        keys.push(GesValue.handle(next));
        values.push(value(reader, nodes, element));
    }
    return GesValue.mapOfKeys(keys, values);
}
