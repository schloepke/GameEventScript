// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The value encoding of the schema wire format, the entry point `@gameeventscript/runtime/encode`: a GES value becomes
 * the full record of a bound schema, message or message set, byte for byte as C# `GesSchemaValues.Encode` and Swift
 * `SchemaValues.encode` write it (specs/Schemas.md#record-values). It is an entry point of its own, so that a client
 * that only receives does not bundle it; decoding is `GesSchemaValues.decode` in the main entry point.
 * @packageDocumentation
 */

import { GesBitWriter } from "./bits.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { GesWireError } from "./errors.js";
import { Kind } from "./kinds.js";
import type { GesValueMap } from "./map.js";
import type { GameEventScriptMessage } from "./message.js";
import { NodeKind, NodeShape, type GesBoundSchema, type LayoutObject, type SchemaNode } from "./schema-layout.js";
import { utf8Encode } from "./utf8.js";
import { GesValue } from "./value.js";
import { GesWireRules } from "./wire-rules.js";

// The label of the argument that carries the message of a message set with parameters.
const messageLabel = "message";
const twoTo53 = 2 ** 53;
const twoTo63 = 2 ** 63;

/**
 * Encodes GES values through bound types (specs/Schemas.md#record-values), as C# `GesSchemaValues.Encode` and Swift
 * `SchemaValues.encode`: a Record or Map through a schema, a Message through a message, and a Message through a message
 * set, which selects the member by the message name; a set with parameters takes a Message of the set's name with its
 * parameters and the carried Message as the argument `message`.
 *
 * Record and Map fields are matched by name; a field the value leaves out takes its default, and keys without a field,
 * such as computed fields, are not transmitted. A Message gives every argument in signature order under its label and
 * may carry only the message's declared tags. Units do not convert, and a value selects a union alternative by its kind
 * with unit, or a Record by its type name. Box, Disc and Poly fields have no value in the TypeScript client and reject
 * every value with `wire.typeMismatch`.
 */
const GesSchemaEncoder = {
    /**
     * Encodes a value into a new array of exactly the encoding's bytes.
     * @throws {@link GesWireError} with the stable `wire.*` code and the field's path when the value does not fit the type.
     */
    encode(schema: GesBoundSchema, value: GesValue): Uint8Array {
        const buffer = new Uint8Array(schema.maxByteCount);
        return buffer.slice(0, GesSchemaEncoder.encodeInto(schema, value, buffer));
    },

    /**
     * Encodes a value into a buffer from its first byte and returns the number of bytes written;
     * {@link GesBoundSchema.maxByteCount} always suffices.
     * @throws {@link GesWireError} as {@link GesSchemaEncoder.encode}, and `wire.bufferTooSmall` when the buffer is too small.
     */
    encodeInto(schema: GesBoundSchema, value: GesValue, buffer: Uint8Array): number {
        const writer = new GesBitWriter(buffer);
        const nodes = schema.nodes;
        if (schema.kind === "messages") {
            const message = value.messageValue ?? mismatch("");
            if (nodes.length === 0) member(writer, schema, value, message);
            else {
                // The envelope of a set with parameters: the parameters, then the carried message, which keeps its own tags.
                const arguments_ = message.arguments;
                if (message.name !== schema.name || arguments_.count !== schema.labels.length + 1) mismatch("");
                if (message.tags.length > 0) throw new GesWireError(GesWireError.unknownTag, "");
                let argument = 0;
                for (let index = 0; index < nodes.length; index = nodes[index]!.next, argument++) {
                    if (arguments_.nameAt(argument) !== schema.labels[argument]) mismatch(nodes[index]!.path);
                    encodeNode(writer, nodes, index, arguments_.valueAt(argument), false);
                }
                const carried = arguments_.valueAt(argument);
                const inner = carried.messageValue;
                if (arguments_.nameAt(argument) !== messageLabel || inner === undefined) mismatch(messageLabel);
                // Errors of the carried message name it as the argument `message`.
                try {
                    member(writer, schema, carried, inner);
                } catch (error) {
                    if (!(error instanceof GesWireError)) throw error;
                    throw new GesWireError(error.code, error.path.length > 0 ? messageLabel + "." + error.path : messageLabel, error.detail);
                }
            }
        } else if (schema.kind === "message") encodeMessage(writer, schema, value);
        else {
            if (value.customTypeName !== undefined && value.customTypeName !== schema.name) mismatch("");
            encodeFields(writer, nodes, 0, nodes.length, value.asMap ?? mismatch(""), false);
        }
        return writer.finish();
    },
};

function mismatch(path: string): never {
    throw new GesWireError(GesWireError.typeMismatch, path);
}

// Selects the member of a set that a message names, writes its index and encodes the message.
function member(writer: GesBitWriter, schema: GesBoundSchema, value: GesValue, message: GameEventScriptMessage): void {
    const index = schema.members.findIndex((candidate) => candidate.name === message.name);
    if (index < 0) mismatch("");
    writer.write(index, schema.memberWidth);
    encodeMessage(writer, schema.members[index]!, value);
}

function encodeMessage(writer: GesBitWriter, schema: GesBoundSchema, value: GesValue): void {
    const message = value.messageValue;
    if (message === undefined || message.name !== schema.name) mismatch("");
    const nodes = schema.nodes;
    for (const tag of message.tags) if (!nodes.some((node) => node.isTagBit && node.name === tag)) throw new GesWireError(GesWireError.unknownTag, "");
    const arguments_ = message.arguments;
    let argument = 0;
    for (let index = 0; index < nodes.length; index = nodes[index]!.next) {
        const node = nodes[index]!;
        if (node.isTagBit) {
            writer.write(message.tags.includes(node.name) ? 1 : 0, 1);
            continue;
        }
        if (argument >= arguments_.count) throw new GesWireError(GesWireError.missingField, node.path);
        if (arguments_.nameAt(argument) !== schema.labels[argument]) mismatch(node.path);
        encodeNode(writer, nodes, index, arguments_.valueAt(argument++), false);
    }
    if (argument !== arguments_.count) mismatch("");
}

function encodeFields(writer: GesBitWriter, nodes: readonly SchemaNode[], start: number, end: number, fields: GesValueMap, strict: boolean): void {
    for (let index = start; index < end; index = nodes[index]!.next) {
        const [last, value] = held(nodes, start, end, fields, index);
        if (last >= 0 && !acceptsNothing(nodes, last)) throw new GesWireError(GesWireError.missingField, nodes[last]!.path);
        encodeNode(writer, nodes, index, value, strict);
    }
}

// The value of a field, or else of its default: a literal, or the value of the sibling it names, whose own default
// applies in turn. Gives -1, or the field at the end of the chain that has no value, which reads as Nothing.
function held(nodes: readonly SchemaNode[], start: number, end: number, fields: GesValueMap, index: number): [number, GesValue] {
    const node = nodes[index]!;
    const given = fields.get(node.name);
    if (given !== undefined) return [-1, given];
    const fallback = node.fallback;
    if (fallback === undefined) return [index, GesValue.nothing];
    if (fallback["kind"] === "field") {
        for (let sibling = start; sibling < end; sibling = nodes[sibling]!.next)
            if (nodes[sibling]!.name === fallback["value"]) return held(nodes, start, end, fields, sibling);
        return [index, GesValue.nothing];
    }
    if (node.fixed && node.kind === NodeKind.List) return [-1, filled([], node.maxCount, fillElement(nodes, index, fallback))];
    return [-1, literal(nodes, index, fallback, node.kind === NodeKind.Integer, node.percentage, node.unit)];
}

// The value of a literal default that names no sibling: a Boolean, a tag, a text, the Map of a record literal, the empty
// List, or a number of the field's kind and unit; the layout writes a number as its significand, `e` and its exponent.
function literal(nodes: readonly SchemaNode[], index: number, fallback: LayoutObject, integer: boolean, percentage: boolean, unit: GesQuantityUnit): GesValue {
    const value = fallback["value"];
    switch (fallback["kind"]) {
        case "boolean":
            return GesValue.boolean(value === true);
        case "tag":
            return GesValue.tag(value as string);
        case "text":
            return GesValue.text(value as string);
        case "empty":
            return GesValue.list([]);
        case "record":
            return recordLiteral(nodes, index, fallback);
    }
    const [significand, exponent] = (value as string).split("e") as [string, string];
    if (integer) return GesValue.integer(BigInt(significand) * 10n ** BigInt(Math.max(0, Number(exponent))), unit);
    const number = Number(value);
    return percentage ? GesValue.percentage(number) : GesValue.float(number, unit);
}

// A record literal: the Map of its entries, each a literal of the field of the record's schema that it names.
function recordLiteral(nodes: readonly SchemaNode[], index: number, fallback: LayoutObject): GesValue {
    const group = nodes[index]!.kind === NodeKind.Union ? index + 1 : index;
    const entries: [string, GesValue][] = [];
    for (const raw of fallback["entries"] as LayoutObject[]) {
        const name = raw["name"] as string;
        let child = group + 1;
        while (child < nodes[group]!.next && nodes[child]!.name !== name) child = nodes[child]!.next;
        // A field of several types takes the kind and unit of its first.
        const field = child < nodes.length && nodes[child]!.kind === NodeKind.Union ? child + 1 : child;
        const node = nodes[field];
        entries.push([name, literal(nodes, field, raw["default"] as LayoutObject, node?.kind === NodeKind.Integer, node?.percentage === true, node?.unit ?? GesQuantityUnit.none)]);
    }
    return GesValue.map(entries);
}

function filled(items: readonly GesValue[], count: number, element: GesValue): GesValue {
    const result = items.slice();
    while (result.length < count) result.push(element);
    return GesValue.list(result);
}

// The fill element of a fixed List with a literal default, from its element node.
function fillElement(nodes: readonly SchemaNode[], index: number, fallback: LayoutObject): GesValue {
    const element = nodes[index + 1]!;
    return literal(nodes, index + 1, fallback, element.kind === NodeKind.Integer, element.percentage, element.unit);
}

function acceptsNothing(nodes: readonly SchemaNode[], index: number): boolean {
    const node = nodes[index]!;
    if (node.optional) return true;
    if (node.kind !== NodeKind.Union) return false;
    for (let alternative = index + 1; alternative < node.next; alternative = nodes[alternative]!.next) if (nodes[alternative]!.kind === NodeKind.Nothing) return true;
    return false;
}

// A flag Map sets a member for true and leaves it unset for false or an absent key. Gives the wire code that rejects the
// value, or the mask; a union alternative holds exactly the Maps this accepts.
function flagMask(node: SchemaNode, value: GesValue): string | bigint {
    const map = value.asMap;
    if (value.k !== Kind.Map || map === undefined) return GesWireError.typeMismatch;
    let mask = 0n;
    for (const [key, set] of map) {
        const member = node.tags!.indexOf(key);
        if (member < 0) return GesWireError.unknownTag;
        if (set.k !== Kind.Boolean) return GesWireError.typeMismatch;
        if (set.asBoolean) mask |= 1n << BigInt(member);
    }
    return mask;
}

// Strict encoding is the trial of a Map against a union alternative: a key without a field means that the alternative does not hold.
function encodeNode(writer: GesBitWriter, nodes: readonly SchemaNode[], index: number, value: GesValue, strict: boolean): void {
    const node = nodes[index]!;
    const path = node.path;
    if (value.isNothing && (node.optional || node.kind !== NodeKind.Union)) {
        if (!node.optional) throw new GesWireError(GesWireError.nothingValue, path);
        writer.write(0, 1);
        return;
    }
    if (node.optional) writer.write(1, 1);
    switch (node.kind) {
        case NodeKind.Boolean:
            if (value.k !== Kind.Boolean) mismatch(path);
            writer.write(value.asBoolean ? 1 : 0, 1);
            return;
        case NodeKind.Tag: {
            if (value.k !== Kind.Tag) mismatch(path);
            const tag = node.tags!.indexOf(value.asText);
            if (tag < 0) throw new GesWireError(GesWireError.unknownTag, path);
            writer.write(tag, node.width);
            return;
        }
        case NodeKind.Flags: {
            const mask = flagMask(node, value);
            if (typeof mask === "string") throw new GesWireError(mask, path);
            writer.write(mask, node.width);
            return;
        }
        case NodeKind.Text: {
            if (value.k !== (node.isBytes ? Kind.Bytes : node.isTagText ? Kind.Tag : Kind.Text)) mismatch(path);
            const bytes = node.isBytes ? value.asBytes : utf8Encode(value.asText);
            if (bytes.length > node.maxCount) throw new GesWireError(GesWireError.tooLong, path);
            // A hash has exactly its length; one of another algorithm is another type.
            if (node.isBytes && node.fixed && bytes.length !== node.maxCount) mismatch(path);
            if (node.isTagText && !GesWireRules.isTagName(bytes)) throw new GesWireError(GesWireError.invalidTag, path);
            writer.write(bytes.length, node.width);
            writer.writeBytes(bytes);
            return;
        }
        case NodeKind.List:
            encodeList(writer, nodes, index, value, strict);
            return;
        case NodeKind.Group:
            encodeGroup(writer, nodes, index, value, strict);
            return;
        case NodeKind.Union:
            encodeUnion(writer, nodes, index, value, strict);
            return;
        case NodeKind.Nothing:
            mismatch(path);
    }
    // Boolean and Dice are numeric in the language, but a field takes them only after an explicit conversion.
    const percent = value.k === Kind.Percentage;
    if (!(value.k === Kind.Integer || value.k === Kind.Float || percent) || percent !== node.percentage || value.unit !== node.unit) mismatch(path);
    if (value.k === Kind.Integer) writeInteger(writer, node, value.n as bigint);
    else writeNumber(writer, node, value.n as number);
}

function encodeList(writer: GesBitWriter, nodes: readonly SchemaNode[], index: number, value: GesValue, strict: boolean): void {
    const node = nodes[index]!;
    if (node.shape === NodeShape.Dice) {
        if (value.k !== Kind.Dice) mismatch(node.path);
        const rolls = value.asDice;
        beginList(writer, node, rolls.length);
        for (const roll of rolls) writeInteger(writer, nodes[index + 1]!, BigInt(roll));
        return;
    }
    if (node.shape === NodeShape.HandleMap) {
        // A handle Map sends its entries in ascending key order, which is the canonical order of its handle keys.
        const map = value.asMap;
        if (value.k !== Kind.Map || map === undefined || map.textCount !== 0) mismatch(node.path);
        beginList(writer, node, map.length);
        const key = index + 2;
        const element = nodes[key]!.next;
        for (let position = 0; position < map.length; position++) {
            encodeNode(writer, nodes, key, GesValue.handle(map.handleKey(position)!), strict);
            encodeNode(writer, nodes, element, map.value(position), strict);
        }
        return;
    }
    if (value.k !== Kind.List || node.shape === NodeShape.Geometry) mismatch(node.path);
    let items = value.asList;
    if (node.fixed && items.length < node.maxCount && node.fallback !== undefined && node.fallback["kind"] !== "field")
        items = filled(items, node.maxCount, fillElement(nodes, index, node.fallback)).asList;
    beginList(writer, node, items.length);
    for (const item of items) encodeNode(writer, nodes, index + 1, item, strict);
}

function beginList(writer: GesBitWriter, node: SchemaNode, count: number): void {
    // A recursive List at its deepest level holds nothing; data that goes on is deeper than the depth.
    if (count > 0 && node.depthLimit > 0) throw new GesWireError(GesWireError.tooDeep, node.path, "deeper than depth " + node.depthLimit);
    if (count > node.maxCount) throw new GesWireError(GesWireError.tooLong, node.path);
    if (node.fixed && count < node.maxCount) throw new GesWireError(GesWireError.tooShort, node.path);
    writer.write(count, node.width);
}

// The kind and type name of a value select one alternative. Only a Map can fit several schemas, and the first that holds decides.
function encodeUnion(writer: GesBitWriter, nodes: readonly SchemaNode[], index: number, value: GesValue, strict: boolean): void {
    const node = nodes[index]!;
    let failure: GesWireError | undefined;
    for (let alternative = index + 1, position = 0; alternative < node.next; alternative = nodes[alternative]!.next, position++) {
        const candidate = nodes[alternative]!;
        if (candidate.kind === NodeKind.Group && candidate.schemaName !== "" && value.k === Kind.Map) {
            const mark = writer.bitPosition;
            try {
                writer.write(position, node.width);
                encodeNode(writer, nodes, alternative, value, true);
                return;
            } catch (error) {
                if (!(error instanceof GesWireError) || error.code === GesWireError.bufferTooSmall) throw error;
                // The next schema may hold; otherwise the last one reports why not.
                failure = error;
                writer.rewind(mark);
            }
        } else if (selects(candidate, value)) {
            writer.write(position, node.width);
            if (candidate.kind !== NodeKind.Nothing) encodeNode(writer, nodes, alternative, value, strict);
            return;
        }
    }
    throw failure ?? new GesWireError(value.isNothing ? GesWireError.nothingValue : GesWireError.typeMismatch, node.path);
}

function selects(candidate: SchemaNode, value: GesValue): boolean {
    const kind = value.k;
    switch (candidate.kind) {
        case NodeKind.Nothing:
            return kind === Kind.Nothing;
        case NodeKind.Boolean:
            return kind === Kind.Boolean;
        case NodeKind.Tag:
            return kind === Kind.Tag;
        case NodeKind.Text:
            return kind === (candidate.isBytes ? Kind.Bytes : candidate.isTagText ? Kind.Tag : Kind.Text);
        case NodeKind.Flags:
            return typeof flagMask(candidate, value) !== "string";
        case NodeKind.List:
            return candidate.shape === NodeShape.Plain ? kind === Kind.List : candidate.shape === NodeShape.Dice && kind === Kind.Dice;
        case NodeKind.Group:
            switch (candidate.shape) {
                case NodeShape.Point:
                    return kind === Kind.Point;
                case NodeShape.Vector:
                    return kind === Kind.Vector;
                case NodeShape.Handle:
                    return value.handleValue?.typeName === candidate.schemaName;
                case NodeShape.Geometry:
                    return false;
            }
            return value.customTypeName === candidate.schemaName;
    }
    if (candidate.percentage) return kind === Kind.Percentage;
    return (kind === Kind.Integer || kind === Kind.Float) && value.unit === candidate.unit;
}

function encodeGroup(writer: GesBitWriter, nodes: readonly SchemaNode[], index: number, value: GesValue, strict: boolean): void {
    const node = nodes[index]!;
    const path = node.path;
    if (node.shape === NodeShape.Point || node.shape === NodeShape.Vector) {
        if (value.k !== (node.shape === NodeShape.Point ? Kind.Point : Kind.Vector) || value.unit !== node.unit) mismatch(path);
        // The declared axes in order; an axis that the block leaves out must be zero.
        const components = [value.x, value.y, value.z];
        const seen = [false, false, false];
        for (let axis = index + 1; axis < node.next; axis++) {
            const position = "xyz".indexOf(nodes[axis]!.name);
            seen[position] = true;
            writeNumber(writer, nodes[axis]!, components[position]!);
        }
        if (components.some((component, position) => !seen[position] && component !== 0)) mismatch(path);
        return;
    }
    if (node.shape === NodeShape.Geometry) mismatch(path);
    if (node.shape === NodeShape.Handle) {
        // A handle sends its identity: the id, the version of an `@Name~` field and the part of a type with a part; a
        // version in an `@Name` field is dropped.
        const handle = value.handleValue;
        if (handle === undefined || handle.typeName !== node.schemaName) mismatch(path);
        if (!handle.ref.isNothing) throw new GesWireError(GesWireError.unresolvedRef, path);
        let child = index + 1;
        encodeNode(writer, nodes, child, handle.id, false);
        child = nodes[child]!.next;
        if (child < node.next && nodes[child]!.name === "version") {
            if (!handle.hasVersion) throw new GesWireError(GesWireError.missingVersion, nodes[child]!.path);
            encodeNode(writer, nodes, child, handle.version, false);
            child = nodes[child]!.next;
        }
        if (child < node.next) encodeNode(writer, nodes, child, handle.part, false);
        return;
    }
    const name = value.customTypeName;
    if (name !== undefined && name !== node.schemaName) mismatch(path);
    const fields = value.asMap ?? mismatch(path);
    if (strict && name === undefined) {
        // A Map holds a schema only when every key is one of its fields.
        for (const [key] of fields) {
            let child = index + 1;
            while (child < node.next && nodes[child]!.name !== key) child = nodes[child]!.next;
            if (child >= node.next) mismatch(path);
        }
    }
    encodeFields(writer, nodes, index + 1, node.next, fields, strict);
}

function writeInteger(writer: GesBitWriter, node: SchemaNode, value: bigint): void {
    switch (node.kind) {
        case NodeKind.Integer: {
            let index: bigint;
            if (!node.hasRange) index = value;
            else if (node.wrapping) {
                const period = node.maxIndex + 1n;
                index = (((value - node.lower) % period) + period) % period;
            } else {
                if (value < node.lower || value - node.lower > node.maxIndex) throw new GesWireError(GesWireError.outOfRange, node.path);
                index = value - node.lower;
            }
            writer.write(index, node.width);
            return;
        }
        case NodeKind.Quantized:
            if (value >= twoTo53 || value <= -twoTo53) throw new GesWireError(GesWireError.outOfRange, node.path);
            writeNumber(writer, node, Number(value));
            return;
        case NodeKind.Float: {
            const converted = Number(value);
            if (converted >= twoTo63 || BigInt(converted) !== value) throw new GesWireError(GesWireError.notRepresentable, node.path);
            writeNumber(writer, node, converted);
            return;
        }
    }
    mismatch(node.path);
}

function writeNumber(writer: GesBitWriter, node: SchemaNode, value: number): void {
    switch (node.kind) {
        case NodeKind.Quantized: {
            const lower = Number(node.lower);
            const index = node.wrapping
                ? GesWireRules.wrappedQuantizedIndex(value, node.tenPower, node.numerator, lower, Number(node.maxIndex) + 1, node.path)
                : GesWireRules.quantizedIndex(value, node.lowerValue, node.upperValue, node.tenPower, node.numerator, lower, node.path);
            writer.write(index, node.width);
            return;
        }
        case NodeKind.Float:
            if (value !== value) throw new GesWireError(GesWireError.notRepresentable, node.path);
            if (node.hasRange && (value < node.lowerValue || value > node.upperValue)) throw new GesWireError(GesWireError.outOfRange, node.path);
            writer.writeBinary64(value === 0 ? 0 : value);
            return;
        case NodeKind.Integer:
            if (value !== Math.floor(value) || value >= twoTo63 || value < -twoTo63) throw new GesWireError(GesWireError.notRepresentable, node.path);
            writeInteger(writer, node, BigInt(value));
            return;
    }
    mismatch(node.path);
}

export { GesSchemaEncoder };
