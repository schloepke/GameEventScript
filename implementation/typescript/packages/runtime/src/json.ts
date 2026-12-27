// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Message and value JSON V1 (specs/MessageFormat.md): a bounded JSON syntax layer and the value-object codec. Every
// failure is a GesMessageFormatError with a stable code; the checks run in the same order as in the C# reference, so
// that each invalid input reports the same code.

import { GesMessageFormatError } from "./errors.js";
import { GesHandle } from "./handle.js";
import { Kind } from "./kinds.js";
import { GameEventScriptMessage, GesHandlerSet, GesMessageSignature, trustedMessage } from "./message.js";
import { formatFloat, readNumberText } from "./number.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { GesSeries, type GesFloatRange, type GesIntegerRange } from "./ranges.js";
import { isLowerName, isUpperName, isWellFormed, scalarCompare } from "./text.js";
import { GesTypeReference } from "./type-reference.js";
import { GesQuantityUnits } from "./units.js";
import { temporalTypes } from "./temporal.js";
import { GesValue, temporalValue } from "./value.js";

/** A JSON node: null, a Boolean, an integer, a string, an array or an object. */
type Json = null | boolean | bigint | string | Json[] | JsonObject;
/** A JSON object; its keys are written in Unicode scalar order. */
type JsonObject = Map<string, Json>;

const maxJsonLength = 4194304;
const maxJsonDepth = 256;
const maxJsonItems = 524288;
const maxDataDepth = 64;
const maxDataItems = 65536;

function fail(code = "message.invalidValue"): never {
    throw new GesMessageFormatError(code);
}

function object(...fields: [string, Json][]): JsonObject {
    return new Map(fields);
}

// ---- JSON syntax ----

/** @internal Writes compact JSON with object keys in Unicode scalar order. */
export function writeJson(root: Json): string {
    const parts: string[] = [];
    let length = 0;
    let items = 0;
    const append = (text: string): void => {
        parts.push(text);
        length += text.length;
    };
    const write = (node: Json, depth: number): void => {
        if (depth > maxJsonDepth || ++items > maxJsonItems || length > maxJsonLength) fail("message.resourceLimit");
        if (node === null) append("null");
        else if (typeof node === "boolean") append(node ? "true" : "false");
        else if (typeof node === "bigint") append(String(node));
        else if (typeof node === "string") quote(node);
        else if (Array.isArray(node)) {
            append("[");
            node.forEach((item, i) => {
                if (i > 0) append(",");
                write(item, depth + 1);
            });
            append("]");
        } else {
            append("{");
            Array.from(node.keys())
                .sort(scalarCompare)
                .forEach((key, i) => {
                    if (i > 0) append(",");
                    quote(key);
                    append(":");
                    write(node.get(key)!, depth + 1);
                });
            append("}");
        }
        if (length > maxJsonLength) fail("message.resourceLimit");
    };
    const quote = (text: string): void => {
        if (text.length > maxJsonLength) fail("message.resourceLimit");
        append(
            '"' +
                text.replace(/["\\\u0000-\u001f]/g, (c) => (c === '"' || c === "\\" ? "\\" + c : "\\u00" + (c.charCodeAt(0) < 16 ? "0" : "") + c.charCodeAt(0).toString(16))) +
                '"',
        );
    };
    write(root, 0);
    return parts.join("");
}

/**
 * @internal Reads strict bounded JSON: only integer numbers, no duplicate keys, no trailing content. Unlimited, it keeps
 * only the nesting limit, for documents that embed value objects.
 */
export function readJson(text: string, limited = true): Json {
    if (limited && text.length > maxJsonLength) fail("message.resourceLimit");
    let position = 0;
    let items = 0;
    const invalid = (): never => fail("message.invalidJson");
    const space = (): void => {
        while (position < text.length) {
            const c = text.charCodeAt(position);
            if (c !== 32 && c !== 9 && c !== 10 && c !== 13) break;
            position++;
        }
    };
    const take = (c: string): boolean => {
        if (text[position] !== c) return false;
        position++;
        return true;
    };
    const string = (): string => {
        if (!take('"')) invalid();
        let result = "";
        let start = position;
        while (position < text.length) {
            const c = text.charCodeAt(position);
            if (c === 34) {
                result += text.slice(start, position++);
                if (!isWellFormed(result)) invalid();
                return result;
            }
            if (c < 32) invalid();
            if (c !== 92) {
                position++;
                continue;
            }
            result += text.slice(start, position);
            position++;
            if (position === text.length) invalid();
            const escape = text[position++]!;
            switch (escape) {
                case '"':
                case "\\":
                case "/":
                    result += escape;
                    break;
                case "b":
                    result += "\b";
                    break;
                case "f":
                    result += "\f";
                    break;
                case "n":
                    result += "\n";
                    break;
                case "r":
                    result += "\r";
                    break;
                case "t":
                    result += "\t";
                    break;
                case "u": {
                    const digits = text.slice(position, position + 4);
                    if (!/^[0-9A-Fa-f]{4}$/.test(digits)) invalid();
                    result += String.fromCharCode(parseInt(digits, 16));
                    position += 4;
                    break;
                }
                default:
                    invalid();
            }
            start = position;
        }
        return invalid();
    };
    const value = (depth: number): Json => {
        if (depth > maxJsonDepth || (++items > maxJsonItems && limited)) fail("message.resourceLimit");
        space();
        if (position === text.length) invalid();
        if (text[position] === '"') return string();
        if (take("[")) {
            const values: Json[] = [];
            space();
            if (take("]")) return values;
            do {
                values.push(value(depth + 1));
                space();
                if (take("]")) return values;
            } while (take(","));
            return invalid();
        }
        if (take("{")) {
            const fields: JsonObject = new Map();
            space();
            if (take("}")) return fields;
            do {
                space();
                const key = string();
                if (fields.has(key)) invalid();
                space();
                if (!take(":")) invalid();
                fields.set(key, value(depth + 1));
                space();
                if (take("}")) return fields;
            } while (take(","));
            return invalid();
        }
        for (const [token, result] of [["true", true], ["false", false], ["null", null]] as const) {
            if (text.startsWith(token, position)) {
                position += token.length;
                return result;
            }
        }
        // Envelope versions are integer JSON numbers; all GES numeric data uses strings.
        const match = /-?(?:0|[1-9][0-9]*)/y;
        match.lastIndex = position;
        const number = match.exec(text);
        if (number === null) invalid();
        position += number![0].length;
        const integer = BigInt(number![0]);
        if (integer < -(2n ** 63n) || integer >= 2n ** 63n) invalid();
        return integer;
    };
    const root = value(0);
    space();
    if (position !== text.length) invalid();
    return root;
}

// ---- Value objects ----

function isObject(node: Json): node is JsonObject {
    return node instanceof Map;
}

function get(node: Json, key: string): Json {
    if (!isObject(node) || !node.has(key)) fail();
    return node.get(key)!;
}

function str(node: Json): string {
    return typeof node === "string" ? node : fail();
}

function list(node: Json): Json[] {
    return Array.isArray(node) ? node : fail();
}

function fields(node: Json, ...names: string[]): void {
    if (!isObject(node) || node.size !== names.length) fail();
    for (const name of names) if (!node.has(name)) fail();
}

function messageName(node: Json): string {
    const name = str(node);
    return isUpperName(name) ? name : fail();
}

function unit(node: Json): GesQuantityUnit {
    return GesQuantityUnits.parseSymbol(str(node)) ?? fail();
}

function unitName(unit: GesQuantityUnit): string {
    return GesQuantityUnits.toSuffix(unit);
}

// A Number value text: decimal or hexadecimal, `Infinity`, without unit or percent sign.
function number(node: Json): GesValue {
    const text = str(node);
    if (text.includes("%")) fail();
    const read = readNumberText(text);
    if (read === undefined) fail();
    return typeof read === "bigint" ? GesValue.integer(read) : GesValue.float(read);
}

function numberText(value: GesValue): string {
    return value.k === Kind.Integer ? String(value.n) : formatFloat(value.n as number);
}

function signatureLabels(signature: GesMessageSignature): Json[] {
    return signature.parameters.slice();
}

function decodeSignature(node: Json): GesMessageSignature {
    const labels = list(get(node, "labels")).map((label) => {
        const name = str(label);
        return name === "_" || isLowerName(name) ? name : fail();
    });
    const name = messageName(get(node, "name"));
    try {
        return new GesMessageSignature(name, labels);
    } catch {
        return fail();
    }
}

function handleKey(key: GesValue): GesValue {
    return key.k === Kind.Text || (key.k === Kind.Integer && key.u === GesQuantityUnit.none) ? key : fail();
}

const base64Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

function base64(bytes: Uint8Array): string {
    let text = "";
    for (let i = 0; i < bytes.length; i += 3) {
        const word = (bytes[i]! << 16) | ((bytes[i + 1] ?? 0) << 8) | (bytes[i + 2] ?? 0);
        text += base64Alphabet[word >> 18]! + base64Alphabet[(word >> 12) & 63]!;
        text += i + 1 < bytes.length ? base64Alphabet[(word >> 6) & 63]! : "=";
        text += i + 2 < bytes.length ? base64Alphabet[word & 63]! : "=";
    }
    return text;
}

// Only the canonical padded spelling without whitespace reads.
function fromBase64(text: string): Uint8Array {
    if (text.length % 4 !== 0 || !/^[A-Za-z0-9+/]*={0,2}$/.test(text)) fail();
    const padding = text.endsWith("==") ? 2 : text.endsWith("=") ? 1 : 0;
    const bytes = new Uint8Array((text.length / 4) * 3 - padding);
    let index = 0;
    for (let i = 0; i < text.length; i += 4) {
        let word = 0;
        for (let j = 0; j < 4; j++) word = (word << 6) | Math.max(0, base64Alphabet.indexOf(text[i + j]!));
        for (let j = 0; j < 3 && index < bytes.length; j++) bytes[index++] = (word >> (16 - 8 * j)) & 255;
    }
    if (base64(bytes) !== text) fail();
    return bytes;
}

class Codec {
    private items = 0;

    private enter(depth: number): void {
        if (depth > maxDataDepth || ++this.items > maxDataItems) fail("message.resourceLimit");
    }

    encodeMessage(message: GameEventScriptMessage, depth: number): Json {
        this.enter(depth);
        messageName(message.name);
        const args: Json[] = [];
        for (let i = 0; i < message.arguments.count; i++) {
            args.push(object(["name", message.arguments.nameAt(i)], ["value", this.encode(message.arguments.valueAt(i), depth + 1)]));
        }
        return object(["name", message.name], ["args", args], ["tags", message.tags.slice()]);
    }

    decodeMessage(node: Json, depth: number): GameEventScriptMessage {
        this.enter(depth);
        fields(node, "name", "args", "tags");
        const names: string[] = [];
        const values: GesValue[] = [];
        for (const argument of list(get(node, "args"))) {
            fields(argument, "name", "value");
            const label = str(get(argument, "name"));
            if (label !== "_" && !isLowerName(label)) fail();
            names.push(label);
            values.push(this.decode(get(argument, "value"), depth + 1));
        }
        const tags = list(get(node, "tags")).map((tag) => {
            const name = str(tag);
            return isLowerName(name) ? name : fail();
        });
        const name = messageName(get(node, "name"));
        try {
            return trustedMessage(name, names, values, tags);
        } catch {
            return fail();
        }
    }

    encode(value: GesValue, depth: number): Json {
        this.enter(depth);
        const typed = (type: string, ...rest: [string, Json][]): JsonObject => object(["type", type], ...rest);
        switch (value.k) {
            case Kind.Nothing:
                if (value.failureTag === undefined) return typed("Nothing");
                return value.failureDetails.isNothing
                    ? typed("Failure", ["tag", value.failureTag])
                    : typed("Failure", ["tag", value.failureTag], ["details", this.encode(value.failureDetails, depth + 1)]);
            case Kind.Integer:
            case Kind.Float:
                return typed("Number", ["value", numberText(value)], ["unit", unitName(value.u)]);
            case Kind.Percentage:
                return typed("Percentage", ["value", formatFloat(value.n as number)]);
            case Kind.Boolean:
                return typed("Boolean", ["value", value.asBoolean]);
            case Kind.Text:
                return typed("Text", ["value", value.textValue!]);
            case Kind.Tag:
                return typed("Tag", ["value", value.textValue!]);
            case Kind.List:
                return typed("List", ["items", value.asList.map((item) => this.encode(item, depth + 1))]);
            case Kind.Map:
            case Kind.Record: {
                const map = value.asMap!;
                const entries: Json[] = [];
                for (let i = 0; i < map.length; i++) {
                    const handle = map.handleKey(i);
                    const key = handle !== undefined ? this.encodeHandle(handle, depth + 1) : map.key(i);
                    entries.push(object(["key", key], ["value", this.encode(map.value(i), depth + 1)]));
                }
                if (value.k === Kind.Map) return typed("Map", ["entries", entries]);
                const name = value.customTypeName!;
                if (!isUpperName(name)) fail();
                return typed("Record", ["name", name], ["entries", entries]);
            }
            case Kind.Vector:
            case Kind.Point:
                return typed(
                    value.k === Kind.Vector ? "Vector" : "Point",
                    ["x", formatFloat(value.x)],
                    ["y", formatFloat(value.y)],
                    ["z", formatFloat(value.z)],
                    ["unit", unitName(value.u)],
                );
            case Kind.Dice:
                return typed("Dice", ["rolls", value.asDice.map((roll) => (roll > 0 ? String(roll) : fail()))]);
            case Kind.Bytes:
                return typed("Bytes", ["base64", base64(value.asBytes)]);
            case Kind.IntegerRange: {
                const range = value.o as GesIntegerRange;
                return typed("Range", ["from", String(range.from)], ["to", String(range.to)], ["step", String(range.step)]);
            }
            case Kind.FloatRange: {
                const range = value.o as GesFloatRange;
                return typed("Range", ["from", formatFloat(range.from)], ["to", formatFloat(range.to)], ["step", formatFloat(range.step)]);
            }
            case Kind.Series: {
                const series = value.o as GesSeries;
                return typed("Series", ["kind", series.kind], ["offset", String(series.offset)]);
            }
            case Kind.Handler: {
                const handler = value.signatureValue!;
                return typed("Handler", ["name", messageName(handler.name)], ["labels", signatureLabels(handler)]);
            }
            case Kind.HandlerSet:
                return typed("HandlerSet", [
                    "handlers",
                    value.handlerSetValue!.signatures.map((signature) => object(["name", messageName(signature.name)], ["labels", signatureLabels(signature)])),
                ]);
            case Kind.Type:
                return typed("Type", ["value", value.typeReference!.text]);
            case Kind.Message:
                return typed("Message", ["value", this.encodeMessage(value.messageValue!, depth + 1)]);
            case Kind.Handle:
                return this.encodeHandle(value.handleValue!, depth);
            case Kind.Instant:
            case Kind.DateTime:
            case Kind.Date:
            case Kind.Time:
            case Kind.YearWeek:
            case Kind.YearMonth:
            case Kind.Duration:
                return typed(temporalTypes[value.k - Kind.Instant]![1], ["value", String(value.o)]);
        }
        return fail();
    }

    // A handle object; a ref is never written. A keyed handle with a part is marked, since it writes its own version.
    private encodeHandle(handle: GesHandle, depth: number): Json {
        if (!handle.ref.isNothing) fail();
        const result = object(["type", "Handle"], ["name", handle.typeName], ["id", this.encode(handle.id, depth + 1)]);
        if (handle.hasPart) result.set("part", this.encode(handle.part, depth + 1));
        if (handle.isKeyed) result.set("keyed", true);
        if (handle.hasVersion) result.set("version", this.encode(handle.version, depth + 1));
        return result;
    }

    private decodeHandle(node: Json, depth: number): GesHandle {
        const map = isObject(node) ? node : undefined;
        const hasPart = map?.has("part") === true;
        const hasVersion = map?.has("version") === true;
        const keyed = hasPart && map?.has("keyed") === true;
        const names = ["type", "name", "id"];
        if (hasPart) names.push("part");
        if (keyed) names.push("keyed");
        if (hasVersion) names.push("version");
        fields(node, ...names);
        const name = str(get(node, "name"));
        if (!isUpperName(name)) fail();
        const id = handleKey(this.decode(get(node, "id"), depth + 1));
        const version = hasVersion ? this.decode(get(node, "version"), depth + 1) : GesValue.nothing;
        let handle: GesHandle;
        try {
            handle = GesHandle.create(name, id, version);
        } catch {
            return fail();
        }
        if (!hasPart) return handle;
        const part = handleKey(this.decode(get(node, "part"), depth + 1));
        if (!keyed) return GesHandle.createAttached(name, handle, part);
        if (get(node, "keyed") !== true) fail();
        return GesHandle.createKeyed(name, handle, part, version);
    }

    decode(node: Json, depth: number): GesValue {
        this.enter(depth);
        const type = str(get(node, "type"));
        switch (type) {
            case "Nothing":
                fields(node, "type");
                return GesValue.nothing;
            case "Failure": {
                const described = isObject(node) && node.has("details");
                fields(node, "type", "tag", ...(described ? ["details"] : []));
                const tag = str(get(node, "tag"));
                const details = described ? this.decode(get(node, "details"), depth + 1) : GesValue.nothing;
                return isLowerName(tag) && (!described || details.asMap !== undefined) ? GesValue.failure(tag, details) : fail();
            }
            case "Number": {
                fields(node, "type", "value", "unit");
                const value = number(get(node, "value"));
                const u = unit(get(node, "unit"));
                return value.k === Kind.Integer ? GesValue.integer(value.n as bigint, u) : GesValue.float(value.n as number, u);
            }
            case "Percentage": {
                fields(node, "type", "value");
                const ratio = number(get(node, "value")).asNumber;
                if (ratio === Infinity || ratio === -Infinity) fail();
                return GesValue.percentage(ratio);
            }
            case "Text":
                fields(node, "type", "value");
                return GesValue.text(str(get(node, "value")));
            case "Tag": {
                fields(node, "type", "value");
                const tag = str(get(node, "value"));
                return isLowerName(tag) ? GesValue.tag(tag) : fail();
            }
            case "Boolean": {
                fields(node, "type", "value");
                const value = get(node, "value");
                return typeof value === "boolean" ? GesValue.boolean(value) : fail();
            }
            case "List":
                fields(node, "type", "items");
                return GesValue.list(list(get(node, "items")).map((item) => this.decode(item, depth + 1)));
            case "Map":
            case "Record": {
                if (type === "Map") fields(node, "type", "entries");
                else fields(node, "type", "entries", "name");
                const entries = list(get(node, "entries"));
                const keys: GesValue[] = [];
                const values: GesValue[] = [];
                const seen = new Set<string>();
                const handles: GesHandle[] = [];
                for (const entry of entries) {
                    fields(entry, "key", "value");
                    const key = get(entry, "key");
                    if (type === "Map" && isObject(key)) {
                        // A handle key has no version (specs/MessageFormat.md#value-objects).
                        const handle = this.decodeHandle(key, depth + 1);
                        if (handle.hasVersion || handles.some((other) => other.equals(handle))) fail();
                        handles.push(handle);
                        keys.push(GesValue.handle(handle));
                    } else {
                        const text = str(key);
                        if (seen.has(text)) fail();
                        seen.add(text);
                        keys.push(GesValue.text(text));
                    }
                    values.push(this.decode(get(entry, "value"), depth + 1));
                }
                if (handles.length > 0) return GesValue.mapOfKeys(keys, values);
                const pairs = keys.map((key, i) => [key.textValue!, values[i]!] as const);
                if (type === "Map") return GesValue.map(pairs);
                const name = str(get(node, "name"));
                return isUpperName(name) ? GesValue.record(name, pairs) : fail();
            }
            case "Vector":
            case "Point": {
                fields(node, "type", "x", "y", "z", "unit");
                const x = number(get(node, "x")).asNumber;
                const y = number(get(node, "y")).asNumber;
                const z = number(get(node, "z")).asNumber;
                const u = unit(get(node, "unit"));
                return type === "Vector" ? GesValue.vector(x, y, z, u) : GesValue.point(x, y, z, u);
            }
            case "Bytes":
                fields(node, "type", "base64");
                return GesValue.bytes(fromBase64(str(get(node, "base64"))));
            case "Dice": {
                fields(node, "type", "rolls");
                return GesValue.dice(
                    list(get(node, "rolls")).map((item) => {
                        const roll = number(item);
                        return roll.k === Kind.Integer && (roll.n as bigint) > 0n && (roll.n as bigint) <= 2147483647n ? Number(roll.n) : fail();
                    }),
                );
            }
            case "Range": {
                fields(node, "type", "from", "to", "step");
                const from = number(get(node, "from"));
                const to = number(get(node, "to"));
                const step = number(get(node, "step"));
                if ([from, to, step].some((part) => part.asNumber === Infinity || part.asNumber === -Infinity)) fail();
                return from.k === Kind.Integer && to.k === Kind.Integer && step.k === Kind.Integer
                    ? GesValue.integerRange(from.n as bigint, to.n as bigint, step.n as bigint)
                    : GesValue.floatRange(from.asNumber, to.asNumber, step.asNumber);
            }
            case "Series": {
                fields(node, "type", "kind", "offset");
                const kind = str(get(node, "kind"));
                const offset = number(get(node, "offset"));
                if (offset.k !== Kind.Integer || (offset.n as bigint) < 0n) fail();
                if (kind !== "fibonacci" && kind !== "factorial") fail("message.unsupportedSeries");
                return GesValue.series(new GesSeries(kind, offset.n as bigint));
            }
            case "Handler":
                fields(node, "type", "name", "labels");
                return GesValue.handler(decodeSignature(node));
            case "HandlerSet": {
                fields(node, "type", "handlers");
                const signatures = list(get(node, "handlers")).map((handler) => {
                    fields(handler, "name", "labels");
                    return decodeSignature(handler);
                });
                // A repeated signature is no handler set.
                try {
                    return GesValue.handlerSet(new GesHandlerSet(signatures));
                } catch {
                    return fail();
                }
            }
            case "Type": {
                fields(node, "type", "value");
                const text = str(get(node, "value"));
                // Only the canonical text reads, as for every other value object.
                const reference = GesTypeReference.read(text);
                return reference !== undefined && reference.text === text ? GesValue.type(reference) : fail();
            }
            case "Message":
                fields(node, "type", "value");
                return GesValue.message(this.decodeMessage(get(node, "value"), depth + 1));
            case "Handle":
                return GesValue.handle(this.decodeHandle(node, depth));
            case "Instant":
            case "DateTime":
            case "Date":
            case "Time":
            case "YearWeek":
            case "YearMonth":
            case "Duration": {
                // Only the canonical text: the core readers take nothing else.
                fields(node, "type", "value");
                const parsed = temporalTypes.find(([, name]) => name === type)![0].parse(str(get(node, "value")));
                return parsed === undefined ? fail() : temporalValue(parsed);
            }
        }
        return fail();
    }
}

function envelope(root: Json, content: string): Json {
    fields(root, "version", content);
    if (get(root, "version") !== 1n) fail("message.unsupportedVersion");
    return get(root, content);
}

/** @internal Writes message JSON V1. */
export function encodeMessage(message: GameEventScriptMessage): string {
    return writeJson(object(["version", 1n], ["message", new Codec().encodeMessage(message, 0)]));
}

/** @internal Reads message JSON V1. */
export function decodeMessage(json: string): GameEventScriptMessage {
    return new Codec().decodeMessage(envelope(readJson(json), "message"), 0);
}

/** @internal Writes value JSON V1. */
export function encodeValue(value: GesValue): string {
    return writeJson(object(["version", 1n], ["value", new Codec().encode(value, 0)]));
}

/** @internal Writes the compact product JSON value object of a value, without the envelope: the content hash input. */
export function encodeValueObject(value: GesValue): string {
    return writeJson(new Codec().encode(value, 0));
}

/** @internal Reads value JSON V1. */
export function decodeValue(json: string): GesValue {
    return new Codec().decode(envelope(readJson(json), "value"), 0);
}

/** A JSON node as {@link GesValueJson.read} gives it: objects are Maps, numbers are integers as bigint. */
export type GesJsonNode = null | boolean | bigint | string | GesJsonNode[] | Map<string, GesJsonNode>;

/**
 * The syntax layer of value JSON V1 (specs/MessageFormat.md) for documents that embed value objects, such as a store
 * export (specs/Documents.md#store-exports): the document is read with the same strict rules, and each embedded value
 * object is decoded on its own under the value limits.
 */
export const GesValueJson = {
    /**
     * Reads a strict JSON document without the length and value limits of value JSON: integer numbers only, no duplicate
     * keys, no trailing content, at most 256 levels.
     * @throws {@link GesMessageFormatError} `message.invalidJson`, or `message.resourceLimit` for deeper nesting.
     */
    read(text: string): GesJsonNode {
        return readJson(text, false);
    },

    /**
     * Decodes one value object, such as a node of {@link GesValueJson.read}, as value JSON V1 decodes its `value`.
     * @throws {@link GesMessageFormatError} with a stable `message.*` code for an invalid or over-limit value object.
     */
    decode(node: GesJsonNode): GesValue {
        return new Codec().decode(node, 0);
    },
};
