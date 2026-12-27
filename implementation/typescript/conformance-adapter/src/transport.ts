// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The Conformance runtime value transport (`:Number.int64`, `:Quantity.binary64`, `:Map`, ...): decoding corpus inputs
// into values and encoding observed values, as the C# adapter's RuntimeValues and value API construction do.

import {
    GameEventScriptMessage,
    GesHandle,
    GesHandlerSet,
    GesMessageArgument,
    GesMessageSignature,
    GesQuantityUnit,
    GesQuantityUnits,
    GesTypeReference,
    GesValue,
    GesBytecodeTypeKind as Kinds,
} from "../../packages/runtime/src/index.js";
import { readDate, readDateTime, readDuration, readInstant, readTime, readYearMonth, readYearWeek } from "../../packages/runtime/src/time.js";

/** A parsed JSON value of the request. */
export type Json = null | boolean | number | string | Json[] | { [key: string]: Json };
/** A parsed JSON object of the request. */
export type JsonObject = { [key: string]: Json };

/** An invalid transport input; reported as an `error` observation. */
export class TransportError extends Error {}

const typeName = /^:[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*$/;

// The date and time transports `{"type": ":Date", "value": "2026-12-16"}`, read with the full ISO reader as the C# adapter does.
const temporals: Record<string, (text: string) => GesValue | undefined> = {
    ":Instant": (text) => present(readInstant(text), GesValue.instant),
    ":DateTime": (text) => present(readDateTime(text), GesValue.dateTime),
    ":Date": (text) => present(readDate(text), GesValue.date),
    ":Time": (text) => present(readTime(text), GesValue.time),
    ":YearWeek": (text) => present(readYearWeek(text), GesValue.yearWeek),
    ":YearMonth": (text) => present(readYearMonth(text), GesValue.yearMonth),
    ":Duration": (text) => present(readDuration(text), GesValue.duration),
};
const temporalNames = [":Instant", ":DateTime", ":Date", ":Time", ":YearWeek", ":YearMonth", ":Duration"];

function present<T>(value: T | undefined, make: (value: T) => GesValue): GesValue | undefined {
    return value === undefined ? undefined : make(value);
}

/** Requires an object with exactly the given fields. */
export function fields(value: Json | undefined, ...names: string[]): JsonObject {
    if (value === null || typeof value !== "object" || Array.isArray(value)) throw new TransportError("Invalid runtime transport fields.");
    const keys = Object.keys(value);
    if (keys.length !== names.length || keys.some((key) => !names.includes(key))) throw new TransportError("Invalid runtime transport fields.");
    return value;
}

/** Requires a string. */
export function text(value: Json | undefined): string {
    if (typeof value !== "string") throw new TransportError("Text required.");
    return value;
}

/** Requires an array. */
export function array(value: Json | undefined): Json[] {
    if (!Array.isArray(value)) throw new TransportError("Array required.");
    return value;
}

function has(value: Json | undefined, key: string): boolean {
    return value !== null && typeof value === "object" && !Array.isArray(value) && Object.prototype.hasOwnProperty.call(value, key);
}

function int64(value: Json | undefined): bigint {
    const spelled = text(value);
    if (!/^[+-]?[0-9]+$/.test(spelled)) throw new TransportError("Invalid Int64 text.");
    const result = BigInt(spelled);
    if (result < -(2n ** 63n) || result >= 2n ** 63n) throw new TransportError("Int64 overflow.");
    return result;
}

/** Reads transport binary64 text: `NaN`, `Infinity`, `-Infinity` or a finite decimal. */
export function parseNumber(value: Json | undefined): number {
    const spelled = text(value);
    if (spelled === "NaN") return NaN;
    if (spelled === "Infinity") return Infinity;
    if (spelled === "-Infinity") return -Infinity;
    if (!/^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$/.test(spelled)) throw new TransportError("Invalid Binary64 text.");
    const result = Number(spelled);
    if (!Number.isFinite(result)) throw new TransportError("Binary64 decimal overflow.");
    return result;
}

function readUnit(value: JsonObject): GesQuantityUnit {
    if (!has(value, "unit")) return GesQuantityUnit.none;
    const name = value["unit"];
    const unit = typeof name === "string" && name.startsWith(":") ? GesQuantityUnits.parseTypeName(name.slice(1)) : undefined;
    if (unit === undefined) throw new TransportError("Invalid numeric unit.");
    return unit;
}

function positiveRoll(value: Json | undefined): number {
    if (typeof value !== "number" || !Number.isInteger(value) || value <= 0 || value > 2147483647) throw new TransportError("Positive roll required.");
    return value;
}

// `Name(a, _)` signatures as Handler and handler set text writes them.
function signatures(body: string): GesMessageSignature[] {
    const result: GesMessageSignature[] = [];
    const pattern = /\s*([A-Za-z_][A-Za-z0-9_]*)\(([^()]*)\)\s*(?:,|$)/y;
    while (pattern.lastIndex < body.length) {
        const match = pattern.exec(body);
        if (match === null) throw new TransportError("Invalid handler text.");
        const labels = match[2]!.trim() === "" ? [] : match[2]!.split(",").map((label) => label.trim());
        result.push(new GesMessageSignature(match[1]!, labels));
    }
    return result;
}

/** Decodes a transport message. */
export function decodeMessage(message: Json | undefined): GameEventScriptMessage {
    const input = fields(message, "name", "args", "tags");
    const name = text(input["name"]);
    if (name === "") throw new TransportError("Message name required.");
    const arguments_ = array(input["args"]).map((argument) => {
        const item = fields(argument, "name", "value");
        return new GesMessageArgument(text(item["name"]), decode(item["value"]));
    });
    return new GameEventScriptMessage(name, arguments_, array(input["tags"]).map(text));
}

/** Decodes a transport value. */
export function decode(raw: Json | undefined): GesValue {
    if (raw === null || typeof raw !== "object" || Array.isArray(raw)) throw new TransportError("Typed value required.");
    const type = raw["type"];
    if (type === ":Vector" || type === ":Point") {
        const value = has(raw, "unit") ? fields(raw, "type", "x", "y", "z", "unit") : fields(raw, "type", "x", "y", "z");
        const make = type === ":Vector" ? GesValue.vector : GesValue.point;
        return make(parseNumber(value["x"]), parseNumber(value["y"]), parseNumber(value["z"]), readUnit(value));
    }
    if ((type === ":Box" || type === ":Poly" || type === ":Disc") && !has(raw, "entries")) throw new TransportError("Geometry values are outside the TypeScript client.");
    if (type === ":Range.int64" || type === ":Range.binary64") {
        const value = fields(raw, "type", "from", "to", "step");
        return type === ":Range.int64"
            ? GesValue.integerRange(int64(value["from"]), int64(value["to"]), int64(value["step"]))
            : GesValue.floatRange(parseNumber(value["from"]), parseNumber(value["to"]), parseNumber(value["step"]));
    }
    if (type === ":Message") return GesValue.message(decodeMessage(fields(raw, "type", "message")["message"]));
    if (type !== ":Map" && typeof type === "string" && typeName.test(type) && has(raw, "entries")) {
        const value = fields(raw, "type", "entries");
        const entries = array(value["entries"]).map((entry) => fields(entry, "key", "value"));
        return GesValue.record(type.slice(1), entries.map((entry) => [text(entry["key"]), decode(entry["value"])] as const));
    }
    if (type === ":Failure") {
        const value = has(raw, "details") ? fields(raw, "type", "tag", "details") : fields(raw, "type", "tag");
        return GesValue.failure(text(value["tag"]), has(raw, "details") ? decode(value["details"]) : undefined);
    }
    let value: JsonObject;
    if (type === ":Nothing") value = fields(raw, "type");
    else if (type === ":Quantity.int64" || type === ":Quantity.binary64") value = fields(raw, "type", "value", "unit");
    else value = fields(raw, "type", type === ":List" ? "items" : type === ":Map" ? "entries" : type === ":Dice" ? "rolls" : "value");
    if (type === ":Map") {
        const keys = new Set<string>();
        const handles: GesHandle[] = [];
        const entries = array(value["entries"]);
        for (const entry of entries) {
            if (has(entry, "handle")) {
                const handle = GesHandle.parse(text(fields(entry, "handle", "value")["handle"]));
                if (handles.some((other) => other.equals(handle))) throw new TransportError("Duplicate map key.");
                handles.push(handle);
                continue;
            }
            const key = text(fields(entry, "key", "value")["key"]);
            if (keys.has(key)) throw new TransportError("Duplicate map key.");
            keys.add(key);
        }
        const objects = entries as JsonObject[];
        if (handles.length > 0) {
            return GesValue.mapOfKeys(
                objects.map((entry) => (has(entry, "handle") ? GesValue.handle(GesHandle.parse(text(entry["handle"]))) : GesValue.text(text(entry["key"])))),
                objects.map((entry) => decode(entry["value"])),
            );
        }
        return GesValue.map(objects.map((entry) => [text(entry["key"]), decode(entry["value"])] as const));
    }
    const unit = type === ":Quantity.int64" || type === ":Quantity.binary64" ? readUnit(value) : GesQuantityUnit.none;
    switch (type) {
        case ":Nothing":
            return GesValue.nothing;
        case ":Text":
            return GesValue.text(text(value["value"]));
        case ":Boolean":
            if (value["value"] === "true" || value["value"] === "false") return GesValue.boolean(value["value"] === "true");
            throw new TransportError("Invalid Boolean transport.");
        case ":Number.int64":
        case ":Quantity.int64":
            return GesValue.integer(int64(value["value"]), unit);
        case ":Number.binary64":
        case ":Quantity.binary64":
            return GesValue.float(parseNumber(value["value"]), unit);
        case ":Percentage":
            return GesValue.percentage(parseNumber(value["value"]));
        case ":List":
            return GesValue.list(array(value["items"]).map(decode));
        case ":Tag":
            return GesValue.tag(text(value["value"]));
        case ":Handle":
            return GesValue.handle(GesHandle.parse(text(value["value"])));
        case ":Handler": {
            const match = /^:Handler\((.*)\)$/s.exec(text(value["value"]));
            const parsed = match === null ? [] : signatures(match[1]!);
            if (parsed.length !== 1) throw new TransportError("Invalid handler text.");
            return GesValue.handler(parsed[0]!);
        }
        case ":HandlerSet": {
            const match = /^:HandlerSet\((.*)\)$/s.exec(text(value["value"]));
            if (match === null) throw new TransportError("Invalid handler set text.");
            return GesValue.handlerSet(new GesHandlerSet(signatures(match[1]!)));
        }
        case ":Type":
            return GesValue.type(GesTypeReference.parse(text(value["value"])));
        case ":Bytes": {
            const hex = text(value["value"]);
            if (!/^(?:[0-9A-Fa-f]{2})*$/.test(hex)) throw new TransportError("Invalid hexadecimal bytes.");
            return GesValue.bytes(Array.from({ length: hex.length / 2 }, (_, i) => parseInt(hex.slice(2 * i, 2 * i + 2), 16)));
        }
        case ":Dice":
            return GesValue.dice(array(value["rolls"]).map(positiveRoll));
    }
    const temporal = typeof type === "string" && Object.hasOwn(temporals, type) ? temporals[type]! : undefined;
    if (temporal !== undefined) {
        const read = temporal(text(value["value"]));
        if (read === undefined) throw new TransportError("Invalid " + (type as string).slice(1) + " text.");
        return read;
    }
    throw new TransportError("Unsupported runtime value transport.");
}

/**
 * Builds a value API input: Lists, Dice, Maps and Records through the public factories (so that mutating the source
 * arrays afterwards proves the defensive copy), Messages through the public constructor, everything else as decode.
 */
export function construct(raw: Json | undefined, mutate = false): GesValue {
    const input = raw as JsonObject;
    const type = input?.["type"];
    if (type === ":List") {
        const items = array(fields(raw, "type", "items")["items"]).map((item) => construct(item));
        const result = GesValue.list(items);
        if (mutate && items.length > 0) items[0] = GesValue.nothing;
        return result;
    }
    if (type === ":Dice") {
        const rolls = array(fields(raw, "type", "rolls")["rolls"]).map(positiveRoll);
        const result = GesValue.dice(rolls);
        if (mutate && rolls.length > 0) rolls[0] = -2147483648;
        return result;
    }
    if (has(raw, "entries") && !(type === ":Map" && array(input["entries"]).some((entry) => has(entry, "handle")))) {
        fields(raw, "type", "entries");
        if (typeof type !== "string" || !typeName.test(type)) throw new TransportError("Invalid collection type.");
        const entries = array(input["entries"]).map((entry) => fields(entry, "key", "value"));
        const pairs: [string, GesValue][] = entries.map((entry) => [text(entry["key"]), construct(entry["value"])]);
        const result = type === ":Map" ? GesValue.map(pairs) : GesValue.record(type.slice(1), pairs);
        if (mutate && pairs.length > 0) pairs[0] = ["mutated", GesValue.nothing];
        return result;
    }
    if (type === ":Message") {
        const message = fields(fields(raw, "type", "message")["message"], "name", "args", "tags");
        const name = text(message["name"]);
        if (name === "") throw new TransportError("Message name required.");
        const arguments_ = array(message["args"]).map((argument) => {
            const item = fields(argument, "name", "value");
            return new GesMessageArgument(text(item["name"]), construct(item["value"]));
        });
        return GesValue.message(new GameEventScriptMessage(name, arguments_, array(message["tags"]).map(text)));
    }
    return decode(raw);
}

/** Builds a Map or Record from ordered entries through the entries factory. */
export function fromEntries(raw: Json | undefined): GesValue {
    const input = raw as JsonObject;
    const type = text(input["type"]);
    const pairs = array(input["entries"]).map((entry) => [text((entry as JsonObject)["key"]), construct((entry as JsonObject)["value"])] as const);
    return type === ":Map" ? GesValue.map(pairs) : GesValue.record(type.slice(1), pairs);
}

function binary64(value: number): string {
    return Number.isFinite(value) ? String(value) : value !== value ? "NaN" : value > 0 ? "Infinity" : "-Infinity";
}

function numeric(value: GesValue, storage: string, spelled: string): Json {
    const result: JsonObject = { type: (value.hasUnit ? ":Quantity." : ":Number.") + storage, value: spelled };
    if (value.hasUnit) result["unit"] = ":" + GesQuantityUnits.toTypeName(value.unit);
    return result;
}

/** Encodes a transport message. */
export function encodeMessage(message: GameEventScriptMessage): Json {
    const args: Json[] = [];
    for (let i = 0; i < message.arguments.count; i++) args.push({ name: message.arguments.nameAt(i), value: encode(message.arguments.valueAt(i)) });
    return { name: message.name, tags: message.tags.slice(), args };
}

/** Encodes an observed value in the runtime transport. */
export function encode(value: GesValue): Json {
    switch (value.valueKind) {
        case Kinds.nothing:
            if (value.failureTag === undefined) return { type: ":Nothing" };
            return { type: ":Failure", tag: value.failureTag, ...(value.failureDetails.isNothing ? {} : { details: encode(value.failureDetails) }) };
        case Kinds.boolean:
            return { type: ":Boolean", value: value.asBoolean ? "true" : "false" };
        case Kinds.text:
            return { type: ":Text", value: value.asText };
        case Kinds.tag:
            return { type: ":Tag", value: value.asText };
        case Kinds.dice:
            return { type: ":Dice", rolls: value.asDice.slice() };
        case Kinds.handle:
            return { type: ":Handle", value: value.handleValue!.toString() };
        case Kinds.type:
            return { type: ":Type", value: value.typeReference!.text };
        case Kinds.handlerSet:
            return { type: ":HandlerSet", value: value.toString() };
        case Kinds.handler:
            return { type: ":Handler", value: value.toString() };
        case Kinds.bytes:
            return { type: ":Bytes", value: Array.from(value.asBytes, (byte) => byte.toString(16).padStart(2, "0")).join("") };
        case Kinds.integer:
            return numeric(value, "int64", String(value.asInteger));
        case Kinds.float:
            return numeric(value, "binary64", binary64(value.asNumber));
        case Kinds.percentage:
            return { type: ":Percentage", value: binary64(value.asNumber) };
        case Kinds.list:
            return { type: ":List", items: value.asList.map(encode) };
        case Kinds.vector:
        case Kinds.point: {
            const result: JsonObject = {
                type: value.valueKind === Kinds.vector ? ":Vector" : ":Point",
                x: binary64(value.x),
                y: binary64(value.y),
                z: binary64(value.z),
            };
            if (value.hasUnit) result["unit"] = ":" + GesQuantityUnits.toTypeName(value.unit);
            return result;
        }
        case Kinds.range: {
            const integer = value.integerRangeValue;
            if (integer !== undefined) return { type: ":Range.int64", from: String(integer.from), to: String(integer.to), step: String(integer.step) };
            const range = value.floatRangeValue!;
            return { type: ":Range.binary64", from: binary64(range.from), to: binary64(range.to), step: binary64(range.step) };
        }
        case Kinds.message:
            return { type: ":Message", message: encodeMessage(value.messageValue!) };
        case Kinds.instant:
        case Kinds.dateTime:
        case Kinds.date:
        case Kinds.time:
        case Kinds.yearWeek:
        case Kinds.yearMonth:
        case Kinds.duration:
            return {
                type: temporalNames[value.valueKind - Kinds.instant]!,
                value: String(value.instantValue ?? value.dateTimeValue ?? value.dateValue ?? value.timeValue ?? value.yearWeekValue ?? value.yearMonthValue ?? value.durationValue),
            };
        case Kinds.custom:
        case Kinds.map: {
            const map = value.asMap!;
            const entries: Json[] = [];
            for (let i = 0; i < map.length; i++) {
                const handle = map.handleKey(i);
                entries.push(handle !== undefined ? { handle: handle.toString(), value: encode(map.value(i)) } : { key: map.key(i), value: encode(map.value(i)) });
            }
            return { type: value.valueKind === Kinds.map ? ":Map" : ":" + value.customTypeName, entries };
        }
    }
    throw new TransportError("Unsupported observed runtime value kind: " + value.valueKind);
}
