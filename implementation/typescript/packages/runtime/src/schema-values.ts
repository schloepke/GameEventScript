// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The value decoding of a full record or message (specs/Schemas.md#record-values), as C# GesSchemaValues.Decode, with the
// computed fields that the generation layout carries (./computed.ts): a store entry's view state becomes the Record a view
// reads and whose content hash the receiver checks, and a received message the GameEventScriptMessage a client handles.
// Encoding lives in ./encode.ts, its own entry point.

import { GesBitReader } from "./bits.js";
import { GesApiError, GesWireError } from "./errors.js";
import { GesHandle } from "./handle.js";
import { geometryUnsupported, withComputed, type ComputedField } from "./computed.js";
import { trustedMessage, type GameEventScriptMessage } from "./message.js";
import { NodeKind, NodeShape, type GesBoundSchema, type SchemaNode } from "./schema-layout.js";
import { GesDuration, durationParts, fromCount, isDuration } from "./temporal.js";
import { GesValue, temporalValue } from "./value.js";
import { GesWireRules } from "./wire-rules.js";

const float = new DataView(new ArrayBuffer(8));
const signBit = 1n << 63n;

/** The values of bound schemas (specs/Schemas.md#record-values), as C# `GesSchemaValues` and Swift `SchemaValues`. */
export const GesSchemaValues = {
    /**
     * Decodes an encoding, which must fill the bytes exactly: the full record of a schema into a Record of the schema's
     * name, a message into a Message with its name, its arguments in signature order under their labels (`_` for an
     * unlabeled one, Nothing for an absent optional one) and its set tags in declared order, and a message set into the
     * Message of the member it carries; a set with parameters gives a Message of the set's name with the parameters and
     * the carried Message as the argument `message`. An absent optional record field holds Nothing, as in C# and Swift.
     * Every Record holds the computed fields of its schema (specs/Schemas.md#computed-fields) after its stored fields,
     * derived from the expressions the generation layout carries with the rules of the virtual machine. Box, Disc and
     * Poly fields, stored or computed, have no value in the TypeScript client and fail with a GesApiError.
     * @throws {@link GesWireError} for bytes that are no valid encoding of the type.
     */
    decode(schema: GesBoundSchema, data: Uint8Array): GesValue {
        leaveOut = false;
        derive = schema.computed;
        try {
            const value = decode(schema, data);
            return derive === undefined ? value : withComputed(value, derive);
        } finally {
            derive = undefined;
        }
    },

    /**
     * @internal The view state of a store entry: {@link GesSchemaValues.decode} with absent optional record fields left
     * out, as the stores of the other ports hold them, and without computed fields, which
     * {@link GesSchemaValues.withComputed} adds afterwards.
     */
    decodeState(schema: GesBoundSchema, data: Uint8Array): GesValue {
        leaveOut = true;
        return decode(schema, data);
    },

    /** @internal A decoded value with the computed fields of the Records of the schema's layout, at every depth. */
    withComputed(schema: GesBoundSchema, value: GesValue): GesValue {
        return schema.computed === undefined ? value : withComputed(value, schema.computed);
    },

};

// Whether the current decoding leaves absent optional record fields out instead of holding Nothing.
let leaveOut = false;
// The computed fields the current decoding adds to the Records of a message's arguments; undefined for none.
let derive: ((name: string) => readonly ComputedField[] | undefined) | undefined;

function decode(schema: GesBoundSchema, data: Uint8Array): GesValue {
    const reader = new GesBitReader(data);
    let current = schema;
    let envelope: GesValue[] | undefined;
    if (schema.kind === "messages") {
        if (schema.nodes.length > 0) envelope = message(reader, schema).arguments.values.slice();
        current = schema.members[reader.read(schema.memberWidth, "")] ?? fail(GesWireError.invalidIndex);
    }
    let value = current.kind === "schema" ? record(reader, current.nodes, current.name, 0, current.nodes.length) : GesValue.message(message(reader, current));
    if (envelope !== undefined) {
        envelope.push(value);
        value = GesValue.message(trustedMessage(schema.name, [...schema.labels, "message"], envelope, []));
    }
    if (reader.finish() !== data.length) fail(GesWireError.invalidPadding);
    return value;
}

function fail(code: string): never {
    throw new GesWireError(code, "");
}

// The arguments of a message in signature order, then the bits of its tags; or the parameters of a message set.
function message(reader: GesBitReader, schema: GesBoundSchema): GameEventScriptMessage {
    const nodes = schema.nodes;
    const values: GesValue[] = [];
    const tags: string[] = [];
    for (let index = 0; index < nodes.length; index = nodes[index]!.next) {
        if (!nodes[index]!.isTagBit) {
            const value = field(reader, nodes, index) ?? GesValue.nothing;
            values.push(derive === undefined ? value : withComputed(value, derive));
        }
        else if (reader.read(1, nodes[index]!.path) === 1) tags.push(nodes[index]!.name);
    }
    return trustedMessage(schema.name, schema.labels, values, tags);
}

function record(reader: GesBitReader, nodes: readonly SchemaNode[], name: string, start: number, end: number): GesValue {
    const entries: [string, GesValue][] = [];
    for (let index = start; index < end; index = nodes[index]!.next) {
        const value = field(reader, nodes, index);
        if (value !== undefined || !leaveOut) entries.push([nodes[index]!.name, value ?? GesValue.nothing]);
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
    if (node.shape === NodeShape.Geometry) throw new GesApiError(geometryUnsupported);
    switch (node.kind) {
        case NodeKind.Nothing:
            return GesValue.nothing;
        case NodeKind.Boolean:
            return GesValue.boolean(reader.read(1, node.path) === 1);
        case NodeKind.Tag:
            return (node.shape === NodeShape.Failure ? GesValue.failure : GesValue.tag)(node.tags![Number(checked(reader, node))]!);
        case NodeKind.Flags: {
            const mask = reader.readBig(node.width, node.path);
            const entries: [string, GesValue][] = [];
            node.tags!.forEach((tag, bit) => {
                if (((mask >> BigInt(bit)) & 1n) === 1n) entries.push([tag, GesValue.boolean(true)]);
            });
            return GesValue.map(entries);
        }
        case NodeKind.Text: {
            if (node.isTagText) return GesValue.tag(GesWireRules.readTagName(reader, node.width, node.maxCount, undefined, node.path));
            if (!node.isBytes) return GesValue.text(GesWireRules.readText(reader, node.width, node.maxCount, undefined, node.path));
            // Only a hash has a fixed count.
            const count = node.fixed ? node.maxCount : reader.read(node.width, node.path);
            if (count > node.maxCount) throw new GesWireError(GesWireError.invalidCount, node.path);
            const bytes = new Uint8Array(count);
            reader.readBytes(bytes, node.path);
            return GesValue.bytes(bytes);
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
            if (node.shape === NodeShape.Failure) return GesValue.failure(value(reader, nodes, index + 1).asText, field(reader, nodes, index + 2));
            if (node.shape === NodeShape.Duration) return duration(reader, nodes, index);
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
            return node.temporal !== 0 ? temporalValue(fromCount(node.temporal, Number(integer))) : GesValue.integer(integer, node.unit);
        }
        default: {
            const result = number(reader, node);
            return node.percentage ? GesValue.percentage(result) : GesValue.float(result, node.unit);
        }
    }
}

// The parts of a Duration in wire order, a part the form leaves out zero; nonzero parts of different signs are no Duration.
function duration(reader: GesBitReader, nodes: readonly SchemaNode[], index: number): GesValue {
    const node = nodes[index]!;
    const parts = [0, 0, 0];
    for (let part = index + 1; part < node.next; part = nodes[part]!.next) parts[durationParts.indexOf(nodes[part]!.name)] = number(reader, nodes[part]!);
    if (!isDuration(parts[0]!, parts[1]!, parts[2]!)) throw new GesWireError(GesWireError.outOfRange, node.path);
    return temporalValue(new GesDuration(parts[0], parts[1], parts[2]));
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
    return GesHandle.fromWire(node.schemaName, id, version, part, node.keyedHandle, node.handleView);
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
