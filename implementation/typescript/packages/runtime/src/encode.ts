// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The value encoding of the schema wire format, the entry point `@gameeventscript/runtime/encode`: a GES value becomes
 * the full record of a bound schema, message or message set, byte for byte as C# `GesSchemaValues.Encode` and Swift
 * `SchemaValues.encode` write it (specs/Schemas.md#record-values). It is an entry point of its own, so that a client
 * that only receives does not bundle it; decoding is `GesSchemaValues.decode` in the main entry point. It also holds
 * {@link GesChangeBase.of}, the base a writer sends with a change operation, which builds on the encoding.
 * @packageDocumentation
 */

import { GesBitWriter } from "./bits.js";
import type { GesChangeBase as ChangeBase } from "./change-base.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { GesApiError, GesMessageFormatError, GesWireError } from "./errors.js";
import { encodeValueObject } from "./json.js";
import { Kind } from "./kinds.js";
import type { GesValueMap } from "./map.js";
import type { GameEventScriptMessage } from "./message.js";
import { NodeKind, NodeShape, type GesBoundSchema, type GesSchemaLayout, type LayoutObject, type SchemaNode } from "./schema-layout.js";
import { utf8Encode } from "./utf8.js";
import { countOf, durationParts, temporalTypes, type GesTemporal } from "./temporal.js";
import { GesValue, temporalValue } from "./value.js";
import { GesWireRules } from "./wire-rules.js";

// The label of the argument that carries the message of a message set with parameters.
const messageLabel = "message";
const twoTo53 = 2 ** 53;
const twoTo63 = 2 ** 63;

// The scalars of specs/Semantics/Text.md#white-space, each one UTF-16 unit.
const whiteSpace = /[\t-\r \x85\xa0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]/;

/**
 * Encodes GES values through bound types (specs/Schemas.md#record-values), as C# `GesSchemaValues.Encode` and Swift
 * `SchemaValues.encode`: a Record or Map through a schema, a Message through a message, and a Message through a message
 * set, which selects the member by the message name; a set with parameters takes a Message of the set's name with its
 * parameters and the carried Message as the argument `message`.
 *
 * Record and Map fields are matched by name; a field the value leaves out takes its default, and keys without a field,
 * such as computed fields, are not transmitted, except that a field an open schema does not declare is refused with
 * `wire.typeMismatch`, since added fields have no encoding. A Message gives every argument in signature order under its label and
 * may carry only the message's declared tags. Units do not convert, and a value selects a union alternative by its kind
 * with unit, or a Record by its type name. Box, Disc and Poly fields have no value in the TypeScript client and reject
 * every value with `wire.typeMismatch`.
 */
const GesSchemaEncoder = {
    /**
     * Returns a Text without the white space at both ends; white space inside stays, and a Text of only white space becomes
     * empty. The set is that of GES (specs/Semantics/Text.md#white-space), not the one of `String.trim`. A form calls it when it
     * takes a value whose type is not untrimmed.
     */
    trimText(text: string): string {
        let start = 0;
        let end = text.length;
        while (start < end && whiteSpace.test(text[start]!)) start++;
        while (end > start && whiteSpace.test(text[end - 1]!)) end--;
        return text.slice(start, end);
    },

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
            const fields = value.asMap ?? mismatch("");
            refuseAdded(schema.open, "", fields);
            encodeFields(writer, nodes, 0, nodes.length, fields, false);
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
        case "text": {
            // A date and time field's default is its canonical text.
            const temporal = nodes[index]?.temporal ?? 0;
            return temporal === 0 ? GesValue.text(value as string) : temporalValue(temporalTypes[temporal - Kind.Instant]![0].parse(value as string)!);
        }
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

// The alternatives of a union, or the node itself.
function alternativesOf(nodes: readonly SchemaNode[], index: number): number[] {
    const node = nodes[index]!;
    if (node.kind !== NodeKind.Union) return [index];
    const alternatives: number[] = [];
    for (let alternative = index + 1; alternative < node.next; alternative = nodes[alternative]!.next) alternatives.push(alternative);
    return alternatives;
}

function acceptsNothing(nodes: readonly SchemaNode[], index: number): boolean {
    return nodes[index]!.optional || alternativesOf(nodes, index).some((alternative) => nodes[alternative]!.kind === NodeKind.Nothing);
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

// The `:Failure` alternative that a failure takes; undefined where it is a nothing like any other (specs/Schemas.md#failures).
function failureNode(nodes: readonly SchemaNode[], index: number, value: GesValue): number | undefined {
    return value.isFailure ? alternativesOf(nodes, index).find((alternative) => nodes[alternative]!.shape === NodeShape.Failure) : undefined;
}

// Strict encoding is the trial of a Map against a union alternative: a key without a field means that the alternative does not hold.
function encodeNode(writer: GesBitWriter, nodes: readonly SchemaNode[], index: number, value: GesValue, strict: boolean): void {
    const node = nodes[index]!;
    const path = node.path;
    if (value.isNothing && failureNode(nodes, index, value) === undefined) {
        if (node.optional || node.kind !== NodeKind.Union) {
            if (!node.optional) throw new GesWireError(GesWireError.nothingValue, path);
            writer.write(0, 1);
            return;
        }
        value = GesValue.nothing;
    }
    if (node.optional) writer.write(1, 1);
    if (node.shape === NodeShape.Failure) {
        // The tag of the closed set, then the details, which only a type that names them takes.
        const details = value.failureDetails;
        value = GesValue.tag(value.failureTag!);
        if (node.kind === NodeKind.Group)
            value = GesValue.map([
                ["tag", value],
                ["details", details],
            ]);
        else if (!details.isNothing) mismatch(path);
    }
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
            if (node.isTagText) GesWireRules.writeTagName(writer, value.asText, node.width, node.maxCount, path);
            else if (!node.isBytes) GesWireRules.writeText(writer, value.asText, node.width, node.maxCount, path);
            else {
                const bytes = value.asBytes;
                // A hash has exactly its length; one of another algorithm is another type.
                if (node.fixed && bytes.length < node.maxCount) mismatch(path);
                GesWireRules.writeBytes(writer, bytes, node.width, node.maxCount, path);
            }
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
    if (node.temporal !== 0) {
        // The count of a date and time value, an integer over the field's range.
        if (value.k !== node.temporal) mismatch(path);
        writeInteger(writer, node, BigInt(countOf(value.o as GesTemporal)));
        return;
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
        if (isRecord(candidate) && value.k === Kind.Map) {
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
    if (candidate.shape === NodeShape.Failure) return value.isFailure;
    switch (candidate.kind) {
        case NodeKind.Nothing:
            return kind === Kind.Nothing && !value.isFailure;
        case NodeKind.Boolean:
            return kind === Kind.Boolean;
        case NodeKind.Tag:
            return kind === Kind.Tag;
        case NodeKind.Text:
            return kind === (candidate.isBytes ? Kind.Bytes : candidate.isTagText ? Kind.Tag : Kind.Text);
        case NodeKind.Flags:
            return typeof flagMask(candidate, value) !== "string";
        case NodeKind.List:
            if (candidate.shape === NodeShape.HandleMap) return kind === Kind.Map && value.asMap?.textCount === 0;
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
                case NodeShape.Duration:
                    return kind === Kind.Duration;
            }
            return value.customTypeName === candidate.schemaName;
    }
    if (candidate.temporal !== 0) return kind === candidate.temporal;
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
    if (node.shape === NodeShape.Duration) {
        // The parts the form holds; a part it leaves out must be zero, and an exact Duration's milliseconds lie in the
        // field's range.
        const duration = value.durationValue ?? mismatch(path);
        const parts = [duration.months, duration.days, duration.milliseconds];
        const held = [false, false, false];
        for (let part = index + 1; part < node.next; part = nodes[part]!.next) held[durationParts.indexOf(nodes[part]!.name)] = true;
        if (parts.some((part, position) => !held[position] && part !== 0)) throw new GesWireError(GesWireError.outOfRange, path);
        for (let part = index + 1; part < node.next; part = nodes[part]!.next) writeInteger(writer, nodes[part]!, BigInt(parts[durationParts.indexOf(nodes[part]!.name)]!));
        return;
    }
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
    refuseAdded(node.open, path, fields);
    encodeFields(writer, nodes, index + 1, node.next, fields, strict);
}

// An added field of an open schema has no encoding, so it is refused rather than lost (specs/Schemas.md#added-fields).
function refuseAdded(names: ReadonlySet<string> | undefined, path: string, fields: GesValueMap): void {
    if (names === undefined) return;
    for (const [key, value] of fields) if (!names.has(key) && (!value.isNothing || value.isFailure)) mismatch(path.length === 0 ? key : path + "." + key);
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

/** The base of a change operation; see the type of the same name in the main entry point. */
type GesChangeBase = ChangeBase;

/**
 * Computes change bases (specs/HostRuntime.md#change-bases) as C# `GesChangeBase.Of` and Swift
 * `GesChangeBase(of:state:path:)`, and as a host computes them for the operations it routes.
 */
const GesChangeBase = {
    /**
     * The base of an entry of a handle type or of a place in it from the state the writer read, for the `base` of a change
     * operation (`GesChangeOperation` of `@gameeventscript/network`). The state is the value read before the change, not the
     * edited copy, and always the whole state: defaults, sibling defaults and the filling of fixed Lists come from it. The
     * base of a path also comes from a copy that holds only some fields, such as a projection's Record, for a top-level field
     * the copy takes by its bare name; a whole-entry base needs the full state as the owner holds it: a Map or Record that
     * holds every stored field of the state schema, where only an optional field may be left out. Below a List element the
     * base is that of the whole element, which this function finds itself: pass the path of the operation. Which operations
     * carry a base remains the caller's choice: none does whose
     * place an earlier operation of the request already replaced.
     *
     * The layout is a generation layout that holds the handle type and its state schema as a type, as
     * `ges schema layout --root <Network> --root <State>` writes it. A state schema that reaches parameters gives the hash
     * of the normalized state's value JSON, as it does in every port.
     * @param typeName The handle type's name, without `@`.
     * @param state The state the writer read; Nothing for an entry it read as missing, which gives `absent`.
     * @param path The `path` of the operation, such as `card.bio`; absent for the whole entry.
     * @returns The base, `absent` also below an optional record the state does not hold; undefined when the state has no base
     * there: a name that is no stored field, such as a computed field, a path through something other than a record or one
     * element of a List, an element beyond the List, or a value that cannot be encoded.
     * @throws {@link GesApiError} when the layout holds no such handle type or not its state schema, the type has no state,
     * the path is no change path, or a whole-entry base is asked of a Record of another type, such as a projection's, or of a Map or Record that lacks a stored field that is not optional, such as a draft of
     * the edited fields, either of which would give a base that never matches.
     */
    of(layout: GesSchemaLayout, typeName: string, state: GesValue, path?: string): GesChangeBase | undefined {
        if (path !== undefined && !isChangePath(path)) throw new GesApiError("The text is no change path.");
        const stateName = layout.handleType(typeName).state;
        if (stateName === "") throw new GesApiError("'@" + typeName + "' has no state.");
        if (!layout.hasType(stateName)) throw new GesApiError("The layout holds no state ':" + stateName + "' of '@" + typeName + "'; generate it with --root " + stateName + ".");
        if (state.isNothing) return { kind: "absent" };
        const name = state.customTypeName;
        if (path === undefined && name !== undefined && name !== stateName)
            throw new GesApiError("A whole-entry base needs the state ':" + stateName + "', not a value of ':" + name + "'.");
        const schema = layout.schema(stateName);
        // A whole-entry base encodes the state as the owner holds it, with every stored field present; a field a partial Map
        // or Record leaves out would take its default here and give a base the owner never computes.
        const fields = state.asMap;
        if (path === undefined && fields !== undefined)
            for (let node = 0; node < schema.nodes.length; node = schema.nodes[node]!.next) {
                const declared = schema.nodes[node]!;
                if (!declared.optional && !fields.containsKey(declared.name))
                    throw new GesApiError("A whole-entry base needs every stored field of ':" + stateName + "'; the state lacks '" + declared.name + "'.");
            }
        // The parameterless binding encodes exactly as the layout's binding when the state reaches no parameter; one that
        // does has no parameterless binding, and its bases hash the normalized state's JSON.
        const json = (layout.type(stateName)["bindingHashDepends"] as unknown[] | undefined ?? []).length > 0;
        try {
            return json ? jsonBase(schema, state, path) : wireBase(schema, state, path);
        } catch (error) {
            if (error instanceof GesWireError || error instanceof GesMessageFormatError) return undefined;
            throw error;
        }
    },
};

// Whether a text is the one spelling of a change path (specs/HostRuntime.md#change-paths): at most 16 names and indices, the
// indices from 1 to 2^31 - 1. A part after "[" starts with an index, the first one with a name.
function isChangePath(path: string): boolean {
    return /^(?:(?:^|\.)[a-z][A-Za-z\d]*(?:\[[1-9]\d*\])?)+$/.test(path) && path.split(/[.[]/).length <= 16 && !path.split("[").some((part) => parseInt(part) > 0x7fffffff);
}

// Whether a node is a record of one schema, through which a change path goes on.
function isRecord(node: SchemaNode): boolean {
    return node.kind === NodeKind.Group && node.shape === NodeShape.Plain && node.schemaName !== "";
}

interface Place {
    readonly node: number;
    /** The value the state holds there, or Nothing. */
    readonly value: GesValue;
    /** Whether the state holds neither a value nor a default. */
    readonly missing: boolean;
    /** The one-based element of the List there; 0 without one. */
    readonly index: number;
}

// The place whose base a path has: the first List element on the path, else its end, which only records precede. Absent below
// an optional record the state lacks, undefined without such a place.
function basePlace(nodes: readonly SchemaNode[], state: GesValue, path: string): Place | "absent" | undefined {
    const [names, element] = path.split("[") as [string, string?];
    const index = element === undefined ? 0 : parseInt(element);
    let start = 0;
    let end = nodes.length;
    let node = -1;
    let value = state;
    let missing = false;
    let absent = false;
    for (const name of names.split(".")) {
        if (node >= 0) {
            const record = nodes[node]!;
            if (!isRecord(record)) return undefined;
            if (!absent && value.isNothing) {
                if (!record.optional) return undefined;
                absent = true;
            }
            start = node + 1;
            end = record.next;
        }
        for (node = start; node < end && nodes[node]!.name !== name; ) node = nodes[node]!.next;
        if (node >= end) return undefined;
        if (absent) continue;
        const fields = value.asMap;
        if (fields === undefined) return undefined;
        const [last, held_] = held(nodes, start, end, fields, node);
        missing = last >= 0;
        value = missing ? GesValue.nothing : held_;
    }
    if (index > 0 && nodes[node]!.kind !== NodeKind.List) return undefined;
    return absent ? "absent" : { node, value, missing, index };
}

function wireBase(schema: GesBoundSchema, state: GesValue, path: string | undefined): GesChangeBase | undefined {
    const nodes = schema.nodes;
    let node = -1;
    let value = state;
    if (path !== undefined) {
        const place = basePlace(nodes, state, path);
        if (place === undefined) return undefined;
        if (place === "absent") return { kind: "absent" };
        ({ node, value } = place);
        const index = place.index;
        if (index > 0) {
            if (value.k !== Kind.List) return undefined;
            // A fixed List that holds fewer elements is filled with its default, as its encoding is.
            const items = filledState(nodes, node, value).asList;
            if (index > items.length) return undefined;
            value = items[index - 1]!;
            node++;
        }
    }
    // A field or element is encoded on its own from bit 0, padded to whole bytes.
    for (let size = 64; ; size *= 2) {
        const buffer = new Uint8Array(Math.min(size, Math.max(schema.maxByteCount, 1)));
        try {
            let length: number;
            if (node < 0) length = GesSchemaEncoder.encodeInto(schema, value, buffer);
            else {
                const writer = new GesBitWriter(buffer);
                encodeNode(writer, nodes, node, value, false);
                length = writer.finish();
            }
            return length <= 8 ? { kind: "bytes", bytes: buffer.slice(0, length) } : { kind: "hash", hash: fnv(buffer.subarray(0, length)) };
        } catch (error) {
            if (!(error instanceof GesWireError) || error.code !== GesWireError.bufferTooSmall || buffer.length >= schema.maxByteCount) throw error;
        }
    }
}

function jsonBase(schema: GesBoundSchema, state: GesValue, path: string | undefined): GesChangeBase | undefined {
    const nodes = schema.nodes;
    let value: GesValue;
    if (path === undefined) value = normalized(nodes, 0, nodes.length, state.asMap ?? mismatch(""), schema.name);
    else {
        // The field alone normalizes as the whole state would, so that a copy with only some fields gives the same base.
        const place = basePlace(nodes, state, path);
        if (place === undefined) return undefined;
        if (place === "absent") return { kind: "absent" };
        const { node, index } = place;
        if (place.missing && !nodes[node]!.optional) return undefined;
        value = element(nodes, node, place.value);
        if (index > 0) {
            if (value.k !== Kind.List || index > value.asList.length) return undefined;
            value = value.asList[index - 1]!;
        }
    }
    return { kind: "hash", hash: fnv(utf8Encode(encodeValueObject(value))) };
}

function fnv(bytes: Uint8Array): bigint {
    let hash = 0xcbf29ce484222325n;
    for (const byte of bytes) hash = ((hash ^ BigInt(byte)) * 0x100000001b3n) & 0xffffffffffffffffn;
    return hash;
}

// The Record of a schema's fields as C# GesSchemaValues.NormalizeState writes it: defaults applied, absent or nothing
// optional fields, computed fields and undeclared keys left out.
function normalized(nodes: readonly SchemaNode[], start: number, end: number, fields: GesValueMap, name: string): GesValue {
    const entries: [string, GesValue][] = [];
    for (let index = start; index < end; index = nodes[index]!.next) {
        const node = nodes[index]!;
        const [last, given] = held(nodes, start, end, fields, index);
        const value = element(nodes, index, given);
        if (last >= 0 || (value.isNothing && !value.isFailure && node.optional)) {
            if (node.optional) continue;
            throw new GesWireError(GesWireError.missingField, node.path);
        }
        entries.push([node.name, value]);
    }
    return GesValue.record(name, entries);
}

// A fixed List with a literal default fills a shorter List at its end.
function filledState(nodes: readonly SchemaNode[], index: number, value: GesValue): GesValue {
    const node = nodes[index]!;
    const fallback = node.fallback;
    if (node.kind !== NodeKind.List || !node.fixed || fallback === undefined || fallback["kind"] === "field" || value.k !== Kind.List || value.asList.length >= node.maxCount)
        return value;
    return filled(value.asList, node.maxCount, fillElement(nodes, index, fallback));
}

// Whether a Map fits an alternative of a union, as its encoding tries it.
function holds(nodes: readonly SchemaNode[], alternative: number, map: GesValue): boolean {
    for (let size = 1024; ; size *= 4)
        try {
            encodeNode(new GesBitWriter(new Uint8Array(size)), nodes, alternative, map, true);
            return true;
        } catch (error) {
            if (!(error instanceof GesWireError)) throw error;
            if (error.code !== GesWireError.bufferTooSmall) return false;
        }
}

// Nested Records normalize against their schema, chosen by the Record's name among the alternatives; Lists and handle
// Map values normalize element by element. A Map without a type name takes the first alternative that holds it.
function element(nodes: readonly SchemaNode[], index: number, value: GesValue): GesValue {
    if (value.isNothing) {
        const reasons = failureNode(nodes, index, value);
        if (reasons === undefined) return GesValue.nothing;
        const details = value.failureDetails;
        return details.isNothing || nodes[reasons]!.kind !== NodeKind.Group ? value : GesValue.failure(value.failureTag!, element(nodes, reasons + 2, details));
    }
    const node = nodes[index]!;
    const alternatives = alternativesOf(nodes, index);
    value = filledState(nodes, index, value);
    const holding = value.k === Kind.Map && alternatives.length > 1 ? alternatives.find((alternative) => holds(nodes, alternative, value)) : undefined;
    for (const alternative of holding === undefined ? alternatives : [holding]) {
        const candidate = nodes[alternative]!;
        const map = value.asMap;
        if (isRecord(candidate) && map !== undefined) {
            const name = value.customTypeName;
            const chosen = name === undefined ? alternative : (alternatives.find((other) => isRecord(nodes[other]!) && nodes[other]!.schemaName === name) ?? alternative);
            return normalized(nodes, chosen + 1, nodes[chosen]!.next, map, nodes[chosen]!.schemaName);
        }
        if (candidate.kind === NodeKind.List && candidate.shape === NodeShape.Plain && candidate.depthLimit === 0 && value.k === Kind.List)
            return GesValue.list(value.asList.map((item) => element(nodes, alternative + 1, item)));
        if (candidate.kind === NodeKind.List && candidate.shape === NodeShape.HandleMap && map !== undefined && value.customTypeName === undefined) {
            const keys: GesValue[] = [];
            const values: GesValue[] = [];
            for (let position = 0; position < map.length; position++) {
                const handle = map.handleKey(position);
                keys.push(handle === undefined ? GesValue.text(map.key(position)) : GesValue.handle(handle));
                values.push(element(nodes, nodes[alternative + 2]!.next, map.value(position)));
            }
            return GesValue.mapOfKeys(keys, values);
        }
    }
    // A field that only takes Records accepts no other value; other values are hashed as they are.
    if (value.asMap === undefined && alternatives.every((alternative) => isRecord(nodes[alternative]!))) mismatch(node.path);
    return value;
}

export { GesChangeBase, GesSchemaEncoder };
