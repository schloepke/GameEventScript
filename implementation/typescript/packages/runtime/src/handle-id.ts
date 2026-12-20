// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * Handles of types whose id holds several values (specs/Schemas.md#ids-of-several-values): the canonical text a List, which
 * is a set, or a record gives as the id, and the value such a text spells. It is the entry point
 * `@gameeventscript/runtime/handle-id`, so that a client without such types bundles none of it; the types come from a
 * generation layout with {@link GesSchemaLayout.handleType}.
 * @packageDocumentation
 */

import { GesApiError } from "./errors.js";
import { GesHandle } from "./handle.js";
import { Kind } from "./kinds.js";
import { formatFloat } from "./number.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import type { GesLayoutHandleType, LayoutObject, LayoutValue } from "./schema-layout.js";
import { isLowerName, isWellFormed, scalarCompare } from "./text.js";
import { GesQuantityUnits } from "./units.js";
import { GesValue } from "./value.js";
import { GesWireRules } from "./wire-rules.js";

/**
 * Creates the handle of a type with an id of a value: a List, whose order and repeats do not count, or a Record or Map of
 * the fields, whose defaults are filled in, each number rounded to its step; for a Number or Text id that value. For a type
 * with a root and without a part it is the root's id. The handle has no version; its id is the canonical text.
 * @throws {@link GesApiError} when the id does not take the value, or for a type with a part, whose handles come from one of
 * its root with {@link GesHandle.createKeyed} or {@link GesHandle.createAttached}.
 */
export function createHandle(type: GesLayoutHandleType, value: GesValue): GesHandle {
    if (type.part !== undefined) fail("@" + type.name + " has a part, so a handle of it is created from one of its root.");
    const form = formOf(type);
    let id = value;
    if (form !== undefined) {
        try {
            id = GesValue.text(text(form, value));
        } catch (error) {
            if (error instanceof Refusal) fail("The id of @" + type.name + " does not take the value: " + error.message + ".");
            throw error;
        }
    } else {
        // A whole binary64 is an integer, as in an integer field.
        const number = value.floatValue;
        if (number !== undefined && Number.isInteger(number) && Math.abs(number) < 1e18) id = GesValue.integer(BigInt(number), value.unit);
        if (id.hasUnit || !takes(type, id)) fail("The id of @" + type.name + " does not take the value.");
    }
    return type.form === "keyed" ? GesHandle.createKeyed(type.name, GesHandle.create(type.root, id)) : GesHandle.create(type.name, id);
}

/**
 * The value of the id of a handle of a type: the sorted List or the Record its text stands for, whose absent fields are
 * Nothing, or the Number or Text id itself; for a type with a root the value of the root's id. {@link createHandle} gives
 * the same id from it.
 * @throws {@link GesApiError} when the handle has another type or no id of it, such as a text that spells the value in
 * another way.
 */
export function idValue(type: GesLayoutHandleType, handle: GesHandle): GesValue {
    if (handle.typeName !== type.name) fail(handle + " is no handle of @" + type.name + ".");
    const form = formOf(type);
    if (form === undefined) {
        if (!takes(type, handle.id)) fail(handle + " has no id of @" + type.name + ".");
        return handle.id;
    }
    const written = handle.id.textValue;
    try {
        if (written !== undefined && GesWireRules.utf8Length(written) <= type.id.maxLength) {
            const value = form.record === "" ? typed(form.nodes[0]!, read(written)) : record(form, read(written));
            if (text(form, value) === written) return value;
        }
    } catch (error) {
        if (!(error instanceof Refusal)) throw error;
    }
    return fail(handle + " has no id of @" + type.name + ".");
}

// ---- The form ----

// A value of the form: a set or its element, or a field of a record, as the layout describes it.
interface Node {
    readonly name: string;
    readonly path: string;
    readonly kind: string;
    readonly optional: boolean;
    readonly fallback: LayoutObject | undefined;
    readonly maxCount: number;
    readonly tags: readonly string[];
    readonly percent: boolean;
    readonly unit: GesQuantityUnit;
    readonly lower: bigint;
    readonly maxIndex: bigint;
    readonly numerator: number;
    readonly tenPower: number;
    readonly lowerValue: number;
    readonly upperValue: number;
    readonly element: Node | undefined;
}

// The nodes of a set, its List first, or the fields of the record named.
interface Form {
    readonly record: string;
    readonly nodes: readonly Node[];
}

const forms = new WeakMap<object, Form>();

// A value that the form does not take; the message says why, as the end of a sentence.
class Refusal extends Error {}

function fail(message: string): never {
    throw new GesApiError(message);
}

function refuse(message: string): never {
    throw new Refusal(message);
}

function takes(type: GesLayoutHandleType, id: GesValue): boolean {
    const key = type.id;
    return key.isText
        ? id.valueKind === Kind.Text && GesWireRules.utf8Length(id.asText) <= key.maxLength
        : id.valueKind === Kind.Integer && !id.hasUnit && id.asInteger >= key.minimum && id.asInteger <= key.maximum;
}

function formOf(type: GesLayoutHandleType): Form | undefined {
    const layout = type.id.idValues as LayoutObject | undefined;
    if (layout === undefined) return undefined;
    let form = forms.get(layout);
    if (form === undefined) {
        const record = layout["record"];
        form =
            typeof record === "string"
                ? { record, nodes: (layout["fields"] as LayoutObject[]).map((field) => node(field, true)) }
                : { record: "", nodes: [node({ name: "", path: "", encoding: layout["set"]! }, false)] };
        forms.set(layout, form);
    }
    return form;
}

function node(field: LayoutObject, member: boolean): Node {
    const encoding = field["encoding"] as LayoutObject;
    const number = (name: string): number => Number(encoding[name] ?? 0);
    const unit = encoding["unit"];
    const lowerValue = encoding["lowerValue"];
    const upperValue = encoding["upperValue"];
    return {
        name: field["name"] as string,
        path: field["path"] as string,
        kind: encoding["kind"] as string,
        optional: member && field["optional"] === true,
        fallback: field["default"] as LayoutObject | undefined,
        maxCount: number("maxCount"),
        tags: (encoding["tags"] as string[] | undefined) ?? [],
        percent: encoding["type"] === "Percentage",
        unit: typeof unit === "string" && unit !== "none" ? GesQuantityUnits.parseTypeName(unit)! : GesQuantityUnit.none,
        lower: BigInt((encoding["lower"] as number | bigint | undefined) ?? 0),
        maxIndex: BigInt((encoding["maxIndex"] as number | bigint | undefined) ?? 0),
        numerator: number("numerator"),
        tenPower: number("tenPower"),
        lowerValue: typeof lowerValue === "string" ? GesWireRules.binary64(BigInt(lowerValue)) : 0,
        upperValue: typeof upperValue === "string" ? GesWireRules.binary64(BigInt(upperValue)) : 0,
        element: encoding["element"] === undefined ? undefined : node(encoding["element"] as LayoutObject, false),
    };
}

function place(node: Node): string {
    return node.path === "" ? "it" : node.path === "[]" ? "an element" : "'" + node.path + "'";
}

// ---- Canonical text ----

function text(form: Form, value: GesValue): string {
    if (form.record === "") return set(form.nodes[0]!, value);
    const name = value.customTypeName;
    if (name !== undefined && name !== form.record) refuse("a :" + name + " is no :" + form.record);
    const given = value.asMap;
    if (given === undefined) refuse("it takes a Map or a :" + form.record);
    for (let index = 0; index < given.length; index++) {
        if (given.handleKey(index) !== undefined || !form.nodes.some((field) => field.name === given.key(index))) refuse("':" + form.record + "' has no field '" + given.key(index) + "'");
    }
    const written: string[] = [];
    for (const field of form.nodes) {
        const held = heldValue(form, given, field);
        if (held.isNothing) {
            if (field.optional) continue;
            refuse(place(field) + " is missing");
        }
        written.push(quote(field.name) + ":" + (field.kind === "list" ? set(field, held) : scalar(field, held)));
    }
    return "{" + written.join(",") + "}";
}

// The value a Map gives a field, or for none and Nothing its default: a literal, or the value of the sibling it names.
function heldValue(form: Form, given: { get(key: string): GesValue | undefined }, field: Node): GesValue {
    const value = given.get(field.name);
    if (value !== undefined && !value.isNothing) return value;
    const fallback = field.fallback;
    if (fallback === undefined) return GesValue.nothing;
    const literal = fallback["value"] as LayoutValue;
    switch (fallback["kind"]) {
        case "boolean":
            return GesValue.boolean(literal === true);
        case "tag":
            return GesValue.tag(literal as string);
        case "text":
            return GesValue.text(literal as string);
        case "number": {
            const [significand, exponent] = (literal as string).split("e");
            if (field.kind === "integer") {
                const power = Number(exponent);
                const digits = BigInt(significand!);
                return GesValue.integer(power >= 0 ? digits * 10n ** BigInt(power) : digits / 10n ** BigInt(-power), field.unit);
            }
            return field.percent ? GesValue.percentage(Number(literal)) : GesValue.float(Number(literal), field.unit);
        }
        default:
            return heldValue(form, given, form.nodes.find((sibling) => sibling.name === literal)!);
    }
}

function set(list: Node, value: GesValue): string {
    const element = list.element!;
    const items = value.listValue;
    if (items === undefined) refuse(place(list) + " takes a List");
    let written: string[];
    if (element.kind === "text" || element.kind === "tag") {
        written = [...new Set(items.map((item) => name(element, item)))].sort(scalarCompare).map(quote);
    } else {
        const indices = [...new Set(items.map((item) => index(element, item)))].sort((left, right) => (left < right ? -1 : left > right ? 1 : 0));
        written = indices.map((position) => number(element, position));
    }
    if (written.length > list.maxCount) refuse(place(list) + " holds " + written.length + " different elements, more than " + list.maxCount);
    return "[" + written.join(",") + "]";
}

function scalar(node: Node, value: GesValue): string {
    if (node.kind === "boolean") {
        if (value.valueKind !== Kind.Boolean) refuse(place(node) + " takes a Boolean");
        return value.asBoolean ? "true" : "false";
    }
    return node.kind === "text" || node.kind === "tag" ? quote(name(node, value)) : number(node, index(node, value));
}

// A Text within its maximum, or the name of one of the tags.
function name(node: Node, value: GesValue): string {
    if (node.kind === "tag") {
        if (value.valueKind !== Kind.Tag) refuse(place(node) + " takes a Tag");
        if (!node.tags.includes(value.asText)) refuse(place(node) + " does not take #" + value.asText);
        return value.asText;
    }
    const given = value.textValue;
    if (value.valueKind !== Kind.Text || given === undefined || !isWellFormed(given)) refuse(place(node) + " takes a Text");
    if (GesWireRules.utf8Length(given) > node.maxCount) refuse(place(node) + " is longer than " + node.maxCount + " bytes");
    return given;
}

// The index of a number in its range, rounded to the step as a field of the type is; an integer's as a bigint.
function index(node: Node, value: GesValue): bigint | number {
    const kind = value.valueKind;
    const percent = kind === Kind.Percentage;
    if (!(kind === Kind.Integer || kind === Kind.Float || percent) || percent !== node.percent || value.unit !== node.unit)
        refuse(place(node) + " takes a " + (node.unit !== GesQuantityUnit.none ? "Quantity in " + GesQuantityUnits.toSuffix(node.unit) : node.percent ? "Percentage" : "Number without a unit"));
    if (node.kind === "integer") {
        let whole = value.integerValue;
        if (whole === undefined) {
            const number = value.asNumber;
            if (!Number.isInteger(number) || number >= 9223372036854775808 || number < -9223372036854775808) refuse(place(node) + " takes a whole number");
            whole = BigInt(number);
        }
        if (whole < node.lower || whole - node.lower > node.maxIndex) refuse(place(node) + " lies outside its range");
        return whole - node.lower;
    }
    const number = value.asNumber;
    if (!(number >= node.lowerValue && number <= node.upperValue)) refuse(place(node) + " lies outside its range");
    return GesWireRules.quantizedIndex(number, node.lowerValue, node.upperValue, node.tenPower, node.numerator, Number(node.lower), "");
}

function number(node: Node, position: bigint | number): string {
    return typeof position === "bigint"
        ? String(node.lower + position)
        : formatFloat(GesWireRules.quantizedValue(position, Number(node.lower), node.numerator, node.tenPower));
}

// A JSON string that escapes exactly the quote, the backslash and U+0000 to U+001F.
function quote(value: string): string {
    return '"' + value.replace(/["\\\u0000-\u001f]/g, (c) => (c === '"' || c === "\\" ? "\\" + c : "\\u00" + (c.charCodeAt(0) < 16 ? "0" : "") + c.charCodeAt(0).toString(16))) + '"';
}

// ---- The value of a text ----

// A JSON value as it is written: a string, a Boolean, the digits of a number, an array or the members of an object.
type Json = string | boolean | { readonly digits: string } | Json[] | Map<string, Json>;

function read(text: string): Json {
    let position = 0;
    const invalid = (): never => refuse("it is no JSON");
    const take = (c: string): boolean => text[position] === c && ++position > 0;
    const string = (): string => {
        if (!take('"')) invalid();
        let result = "";
        while (position < text.length && text[position] !== '"') {
            let c = text[position++]!;
            if (c === "\\") {
                c = text[position++] ?? invalid();
                if (c === "u") {
                    const digits = text.slice(position, position + 4);
                    if (!/^[0-9A-Fa-f]{4}$/.test(digits)) invalid();
                    c = String.fromCharCode(parseInt(digits, 16));
                    position += 4;
                }
            }
            result += c;
        }
        if (!take('"')) invalid();
        return result;
    };
    const value = (depth: number): Json => {
        if (depth > 4) invalid();
        if (text[position] === '"') return string();
        if (take("[")) {
            const items: Json[] = [];
            if (take("]")) return items;
            do items.push(value(depth + 1));
            while (take(","));
            if (!take("]")) invalid();
            return items;
        }
        if (take("{")) {
            const members = new Map<string, Json>();
            if (take("}")) return members;
            do {
                const key = string();
                if (members.has(key) || !take(":")) invalid();
                members.set(key, value(depth + 1));
            } while (take(","));
            if (!take("}")) invalid();
            return members;
        }
        for (const word of ["true", "false"]) {
            if (text.startsWith(word, position)) {
                position += word.length;
                return word === "true";
            }
        }
        const start = position;
        while (position < text.length && /[-+.0-9eE]/.test(text[position]!)) position++;
        if (position === start) invalid();
        return { digits: text.slice(start, position) };
    };
    const root = value(0);
    if (position !== text.length) invalid();
    return root;
}

function record(form: Form, json: Json): GesValue {
    if (!(json instanceof Map)) refuse("it takes an object");
    for (const key of json.keys()) if (!form.nodes.some((field) => field.name === key)) refuse("':" + form.record + "' has no field '" + key + "'");
    return GesValue.record(
        form.record,
        form.nodes.map((field) => [field.name, json.has(field.name) ? typed(field, json.get(field.name)!) : GesValue.nothing] as const),
    );
}

// A JSON value as the kind and unit its node has; one of another JSON type is refused by the writer.
function typed(node: Node, json: Json): GesValue {
    if (Array.isArray(json)) return node.kind === "list" ? GesValue.list(json.map((item) => typed(node.element!, item))) : GesValue.nothing;
    if (typeof json === "string") return node.kind === "tag" && isLowerName(json) ? GesValue.tag(json) : GesValue.text(json);
    if (typeof json === "boolean") return GesValue.boolean(json);
    if (json instanceof Map) return GesValue.nothing;
    const digits = json.digits;
    const numeric = node.kind === "integer" || node.kind === "quantized";
    if (/^-?(?:0|[1-9][0-9]*)$/.test(digits) && node.kind === "integer" && !node.percent) return GesValue.integer(BigInt(digits), node.unit);
    const number = Number(digits);
    if (!numeric || Number.isNaN(number)) return GesValue.nothing;
    return node.percent ? GesValue.percentage(number) : GesValue.float(number, node.unit);
}
