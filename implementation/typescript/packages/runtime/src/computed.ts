// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The computed fields of schemas (specs/Schemas.md#computed-fields) over the checked expressions that the generation layout
// carries, as C# GesSchemaComputed and Swift SchemaComputed.swift evaluate them: Int64 stays exact and falls back to binary64
// on overflow, `=` compares within two ULPs, `and`, `or`, `default` and a choice evaluate only what decides, and the result
// is converted to the field's type. Records hold their computed fields after their stored ones, each reading the fields and
// the computed fields before it, and nested records are derived first.

import { GesApiError } from "./errors.js";
import { GesBox, GesDisc, GesPoint, GesPoly, GesVector } from "./geometry.js";
import { Kind } from "./kinds.js";
import { exactInteger } from "./number.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { GesQuantityUnits } from "./units.js";
import { GesValue } from "./value.js";
import { GesWireRules } from "./wire-rules.js";

/** A percentage ratio, which the computed values tell apart from a binary64. */
class Ratio {
    constructor(readonly r: number) {}
}

/** A Tag, which only `=`, `<>` and `has value` read. */
class Tag {
    constructor(readonly name: string) {}
}

// A value as computed fields see it: nothing (undefined), an exact Int64 (bigint), a binary64 that is no Int64 (number), a
// percentage, a Boolean, a spatial value, a Tag, or a handle or date and time value, which stays its GesValue. A Vector or
// Point holds no NaN and +0 for zero.
type Value = undefined | bigint | number | Ratio | boolean | GesVector | GesPoint | GesBox | GesDisc | GesPoly | Tag | GesValue;

/**
 * @internal What computed fields read of date and time values beyond equality: the number a value orders by, its count or an
 * exact Duration's milliseconds, and with a name a numeric part as an Int64. The `time` entry point installs it, so that the
 * client's main bundle stays without it.
 */
export const computedTime: { t?: (value: GesValue, name?: string) => number | bigint } = {};

/**
 * @internal An expression node as the generation layout writes it (specs/Schemas.md#generation-layout): the operation, its
 * static type and unit, a literal's value, a path, the unit checks of the arithmetic and the operands.
 */
export interface ComputedNode {
    readonly op: string;
    readonly type: string;
    readonly unit: string;
    readonly value?: string;
    readonly integer?: boolean;
    readonly path?: readonly string[];
    readonly first?: boolean;
    readonly second?: boolean;
    readonly third?: boolean;
    readonly children?: readonly ComputedNode[];
}

/** @internal A computed field of a record type as the generation layout writes it: name, declared type, unit and expression. */
export interface ComputedField {
    readonly name: string;
    readonly type: string;
    readonly unit: string;
    readonly expression: ComputedNode;
}

/** @internal The failure of a Box, Disc or Poly value, which the TypeScript client does not hold. */
export const geometryUnsupported = "Box, Disc and Poly values are not supported by the TypeScript client.";

// The value of a literal: an exact decimal, an Int64 where the layout marks it integer.
function literal(node: ComputedNode): Value {
    const text = node.value!;
    if (node.type === "Boolean") return text === "true";
    if (node.type === "Tag") return new Tag(text);
    if (node.type === "Percentage") return ratio(Number(text));
    if (!node.integer) return float(Number(text));
    const exponent = text.indexOf("e");
    return BigInt(text.slice(0, exponent)) * 10n ** BigInt(text.slice(exponent + 1));
}

const minimum = -(1n << 63n);
const maximum = (1n << 63n) - 1n;
const finite = Number.isFinite;

// Whether any of the values is nothing.
function absent(...values: Value[]): boolean {
    return values.includes(undefined);
}

// A binary64 result: NaN is nothing and an integral value within Int64 an integer.
function float(value: number): Value {
    return value !== value ? undefined : (exactInteger(value) ?? value);
}

// A percentage result: NaN is nothing, zero is positive and an infinite ratio a plain number.
function ratio(value: number): Value {
    return value !== value ? undefined : finite(value) ? new Ratio(value + 0) : value;
}

function plain(value: Value): value is bigint | number {
    return typeof value === "bigint" || typeof value === "number";
}

// A date and time value orders by the number the `time` entry point gives it.
function numeric(value: Value): number {
    return typeof value === "bigint" ? Number(value) : typeof value === "number" ? value : ((value as Ratio).r ?? (computedTime.t!(value as GesValue) as number));
}

// A rounded number is an Int64, saturated at its bounds.
function saturated(value: number): bigint {
    return value >= 9223372036854775808 ? maximum : value < -9223372036854775808 ? minimum : BigInt(value);
}

// The four arithmetic operations with the unit checks binding resolved: first, second and third are the layout's flags (for
// `add` and `subtract` equal units and a left unit that takes a percentage; for `multiply` a product unit and left and right
// units that take a percentage; for `divide` a quotient unit, a left unit that takes a percentage and a unitless right side).
// Two integers stay exact unless the result leaves Int64.
function arithmetic(op: string, a: Value, b: Value, first: boolean, second: boolean, third: boolean): Value {
    if (absent(a, b)) return undefined;
    const calc = <T extends number | bigint>(x: T, y: T): T =>
        (op === "add" ? (x as number) + (y as number) : op === "subtract" ? (x as number) - (y as number) : op === "multiply" ? (x as number) * (y as number) : (x as number) / (y as number)) as T;
    const sums = op === "add" || op === "subtract";
    if (plain(a) && plain(b)) {
        if (!first) return undefined;
        if (typeof a === "bigint" && typeof b === "bigint" && op !== "divide") {
            const result = calc(a, b);
            if (result >= minimum && result <= maximum) return result;
        }
        return float(calc(numeric(a), numeric(b)));
    }
    if (plain(a)) return second ? float(sums ? calc(numeric(a), numeric(a) * numeric(b)) : calc(numeric(a), numeric(b))) : undefined;
    if (b instanceof Ratio) return op === "divide" ? float(calc(numeric(a), b.r)) : ratio(calc(numeric(a), b.r));
    return !sums && third ? (op === "divide" ? ratio : float)(calc(numeric(a), numeric(b))) : undefined;
}

function negate(a: Value, magnitude: boolean): Value {
    if (typeof a === "bigint") return a === minimum ? float(-Number(a)) : magnitude && a >= 0n ? a : -a;
    if (typeof a === "number") return float(magnitude ? Math.abs(a) : -a);
    return a instanceof Ratio ? ratio(magnitude ? Math.abs(a.r) : -a.r) : undefined;
}

// The binary64 bits in an order where adjacent values differ by one.
function ordered(value: number): bigint {
    const bits = GesWireRules.binary64Bits(value);
    return bits >= 1n << 63n ? bits ^ 0xffffffffffffffffn : bits | (1n << 63n);
}

function close(a: number, b: number): boolean {
    if (!finite(a) || !finite(b) || a === b) return a === b;
    const left = ordered(a);
    const right = ordered(b);
    return (left >= right ? left - right : right - left) <= 2n;
}

// Comparisons, min, max and clamp take operands of one unit, which binding has checked.
function equal(a: Value, b: Value): Value {
    if (absent(a, b)) return undefined;
    // Tags compare their names, handles their type and identity without the version, date and time values their kind and
    // parts; binding admits no mixed kinds.
    if (a instanceof Tag) return b instanceof Tag && a.name === b.name;
    if (a instanceof GesValue) return a.equals(b as GesValue);
    if (typeof a === "boolean" || typeof b === "boolean") return a === b;
    if (typeof a === "bigint" && typeof b === "bigint") return a === b;
    return close(numeric(a), numeric(b));
}

// Numbers to compare: exact Int64 values when all are integers, else binary64.
function ordering(values: Value[]): (bigint | number)[] {
    return values.every((value) => typeof value === "bigint") ? (values as bigint[]) : values.map(numeric);
}

function compare(a: Value, b: Value, relation: number): Value {
    if (absent(a, b)) return undefined;
    const [x, y] = ordering([a, b]);
    return relation === 0 ? x! < y! : relation === 1 ? x! <= y! : relation === 2 ? x! > y! : x! >= y!;
}

// The smaller or larger of two numbers, the left one on a tie, keeping its kind.
function extreme(a: Value, b: Value, largest: boolean): Value {
    if (absent(a, b)) return undefined;
    const [x, y] = ordering([a, b]);
    return (largest ? y! > x! : y! < x!) ? b : a;
}

function clamp(value: Value, first: Value, second: Value): Value {
    if (absent(value, first, second)) return undefined;
    const [x, a, b] = ordering([value, first, second]) as [number, number, number];
    const [lower, upper] = a <= b ? [a, b] : [b, a];
    const result = x < lower ? lower : x > upper ? upper : x;
    return typeof result === "bigint" ? result : float(result);
}

function root(value: number): number {
    return value === -Infinity ? Infinity : Math.sqrt(value);
}

function power(a: number, b: number): number {
    // The C library gives 1 for ±1 to an infinite power, ECMAScript NaN.
    return b === 0.5 ? root(a) : (a === 1 || a === -1) && !finite(b) ? 1 : Math.pow(a, b);
}

// The functions of one number; an angle in degrees is converted to radians before sin, cos and tan, while `rad` reads
// degrees itself.
const functions: { readonly [op: string]: (x: number) => number } = {
    sqrt: root,
    cbrt: (x) => Math.pow(x, 1 / 3),
    sin: Math.sin,
    cos: Math.cos,
    tan: Math.tan,
    asin: Math.asin,
    acos: Math.acos,
    atan: Math.atan,
    exp: Math.exp,
    ln: Math.log,
    rad: (x) => (finite(x) ? (x / 180) * Math.PI : NaN),
    deg: (x) => (finite(x) ? (x / Math.PI) * 180 : NaN),
};

// The rounding functions, whose result is an Int64 saturated at its bounds.
const rounding: { readonly [op: string]: (x: number) => number } = {
    floor: Math.floor,
    ceil: Math.ceil,
    truncate: Math.trunc,
    roundHalfEven: (x) => {
        const rounded = Math.round(x);
        return rounded - x === 0.5 && rounded % 2 !== 0 ? rounded - 1 : rounded;
    },
    roundHalfUp: (x) => (x < 0 ? -Math.round(-x) : Math.round(x)),
    roundHalfDown: (x) => {
        const floor = Math.floor(Math.abs(x));
        const rounded = Math.abs(x) - floor > 0.5 ? floor + 1 : floor;
        return x < 0 ? -rounded : rounded;
    },
};

// A Vector or Point: nothing where a component is NaN, +0 for zero.
function spatial(x: number, y: number, z: number, point: boolean): Value {
    if (x !== x || y !== y || z !== z) return undefined;
    return point ? new GesPoint(x + 0, y + 0, z + 0) : new GesVector(x + 0, y + 0, z + 0);
}

// A vector times a finite number or percentage ratio, or divided by one other than zero.
function scale(vector: Value, scalar: Value, divide: boolean): Value {
    if (absent(vector, scalar)) return undefined;
    const s = numeric(scalar);
    if (!finite(s) || (divide && s === 0)) return undefined;
    return spatial(...(components(vector).map((axis) => (divide ? axis / s : axis * s)) as [number, number, number]), false);
}

// The square root of the squares of the components added from left to right.
function length(components: number[]): Value {
    return float(Math.sqrt(components.reduce((total, axis) => total + axis * axis, 0)));
}

function components(value: Value): [number, number, number] {
    const v = value as GesVector;
    return [v.x, v.y, v.z];
}

// A part of a spatial value as a script reads it; a NaN part is nothing.
function part(value: Value, name: string): Value {
    if (value instanceof GesVector || value instanceof GesPoint) return float(components(value)["xyz".indexOf(name)]!);
    if (value instanceof GesBox) {
        const lower = components(value.min);
        const upper = components(value.max);
        if (name === "lower" || name === "upper") return spatial(...(name === "lower" ? lower : upper), true);
        return spatial(...(lower.map((axis, index) => (name === "center" ? (axis + upper[index]!) * 0.5 : upper[index]! - axis)) as [number, number, number]), name === "center");
    }
    if (value instanceof GesDisc) return name === "center" ? spatial(...components(value.center), true) : float(value.radius);
    // Any other value is a date and time value or nothing.
    return value && computedTime.t!(value as GesValue, name);
}

// What an expression reads: the fields of the record being derived, or a List element, which a path continues in.
type Scope = Map<string, GesValue> | GesValue;

function walk(scope: Scope, path: readonly string[]): GesValue | undefined {
    let current = scope instanceof Map ? scope.get(path[0]!) : scope;
    for (let index = scope instanceof Map ? 1 : 0; index < path.length; index++) current = current?.asMap?.get(path[index]!);
    return current;
}

function read(value: GesValue | undefined): Value {
    switch (value?.k) {
        case Kind.Integer:
            return value.n as bigint;
        case Kind.Float:
            return float(value.n as number);
        case Kind.Percentage:
            return ratio(value.n as number);
        case Kind.Boolean:
            return value.n === 1;
        case Kind.Vector:
        case Kind.Point:
            return spatial(value.x, value.y, value.z, value.k === Kind.Point);
        case Kind.Tag:
            return new Tag(value.o as string);
        default:
            // A handle or a date and time value stays its GesValue, which compares as one; binding lets no other kind be
            // read here, and Nothing is nothing.
            return value?.k ? value : undefined;
    }
}

function items(node: ComputedNode, scope: Scope, item: GesValue | undefined): readonly GesValue[] {
    return walk(node.op === "item" ? item! : scope, node.path ?? [])?.listValue ?? [];
}

function evaluate(node: ComputedNode, scope: Scope, item: GesValue | undefined): Value {
    const c = node.children ?? [];
    const at = (index: number): Value => evaluate(c[index]!, scope, item);
    const relation = ["less", "lessOrEqual", "greater", "greaterOrEqual"].indexOf(node.op);
    if (relation >= 0) return compare(at(0), at(1), relation);
    switch (node.op) {
        case "literal":
            return literal(node);
        case "field":
            return read(walk(scope, node.path!));
        case "item":
            return read(walk(item!, node.path!));
        case "negate":
            // A vector negates as it scales by -1, which is exact.
            return node.type === "Vector" ? scale(at(0), -1n, false) : negate(at(0), false);
        case "not": {
            const value = at(0);
            return typeof value === "boolean" ? !value : undefined;
        }
        case "abs":
            if (c[0]!.type === "Vector") {
                // The length is the correctly rounded square root of the squares added from left to right.
                const v = at(0);
                return v === undefined ? undefined : length(components(v));
            }
            return negate(at(0), true);
        case "add":
        case "subtract": {
            const a = at(0);
            const b = at(1);
            const subtract = node.op === "subtract";
            if (node.type === "Vector" || node.type === "Point") {
                if (absent(a, b)) return undefined;
                const other = components(b);
                return spatial(...(components(a).map((axis, index) => (subtract ? axis - other[index]! : axis + other[index]!)) as [number, number, number]), node.type === "Point");
            }
            return arithmetic(node.op, a, b, node.first === true, node.second === true, false);
        }
        case "multiply":
        case "divide": {
            const a = at(0);
            const b = at(1);
            if (node.type === "Vector") return c[0]!.type === "Vector" ? scale(a, b, node.op === "divide") : scale(b, a, false);
            return arithmetic(node.op, a, b, node.first === true, node.second === true, node.third === true);
        }
        case "equal":
        case "notEqual": {
            const result = equal(at(0), at(1));
            return result === undefined ? undefined : result !== (node.op === "notEqual");
        }
        case "and":
        case "or": {
            // A false left side of `and` (a true one of `or`) decides without the right side.
            const deciding = node.op === "or";
            const left = at(0);
            if (left === deciding) return left;
            const right = at(1);
            return right === deciding ? deciding : left === !deciding && right === !deciding ? !deciding : undefined;
        }
        case "choice":
            for (let index = 0; index + 1 < c.length; index += 2) if (at(index + 1) === true) return at(index);
            return at(c.length - 1);
        case "min":
        case "max": {
            let result = at(0);
            for (let index = 1; index < c.length; index++) result = extreme(result, at(index), node.op === "max");
            return result;
        }
        case "clamp":
            return clamp(at(0), at(1), at(2));
        case "default": {
            const value = at(0);
            return value === undefined ? at(1) : value;
        }
        case "hasValue": {
            const child = c[0]!;
            if (child.type === "Record") {
                const value = walk(child.op === "item" ? item! : scope, child.path!);
                return value !== undefined && value.k !== Kind.Nothing;
            }
            return at(0) !== undefined;
        }
        case "sum": {
            const list = items(c[0]!, scope, item);
            let total: Value = 0n;
            list.forEach((element, index) => {
                const value = c.length > 1 ? evaluate(c[1]!, scope, element) : read(element);
                total = index === 0 ? value : arithmetic("add", total, value, true, true, false);
            });
            return total;
        }
        // A condition that gives nothing does not pass; `any` stops at the first that does, `all` at the first that does not.
        case "count":
        case "any":
        case "all": {
            const list = items(c[0]!, scope, item);
            const passes = (element: GesValue): boolean => c.length < 2 || evaluate(c[1]!, scope, element) === true;
            return node.op === "any" ? list.some(passes) : node.op === "all" ? list.every(passes) : BigInt(list.filter(passes).length);
        }
        case "power": {
            const a = at(0);
            const b = at(1);
            return absent(a, b) ? undefined : float(power(numeric(a), numeric(b)));
        }
        case "atan2": {
            const y = at(0);
            const x = at(1);
            if (absent(y, x)) return undefined;
            return float(numeric(y) === 0 && numeric(x) === 0 ? 0 : Math.atan2(numeric(y), numeric(x)));
        }
        case "hypot": {
            const values = c.map((_, index) => at(index));
            return absent(...values) ? undefined : length(values.map(numeric));
        }
        case "vector":
        case "point": {
            const values = c.map((_, index) => at(index));
            return absent(...values) ? undefined : spatial(...(values.map(numeric) as [number, number, number]), node.op === "point");
        }
        case "box":
        case "boxAround": {
            const a = at(0);
            const b = at(1);
            if (absent(a, b)) return undefined;
            if (node.op === "box") return new GesBox(a as GesPoint, b as GesPoint);
            const [x, y, z] = components(a);
            const [u, v, w] = components(b).map((axis) => axis * 0.5) as [number, number, number];
            return new GesBox(new GesPoint(x - u, y - v, z - w), new GesPoint(x + u, y + v, z + w));
        }
        case "disc":
        case "discAround": {
            const center = node.op === "disc" ? at(0) : new GesPoint();
            const radius = at(c.length - 1);
            return absent(center, radius) ? undefined : new GesDisc(center as GesPoint, numeric(radius));
        }
        case "poly":
        case "polyOf": {
            const points: Value[] =
                node.op === "poly" ? c.map((_, index) => at(index)) : items(c[0]!, scope, item).map((element) => (c.length > 1 ? evaluate(c[1]!, scope, element) : read(element)));
            return absent(...points) ? undefined : new GesPoly(points as GesPoint[]);
        }
        case "part":
            return part(at(0), node.path![0]!);
        case "pointCount": {
            const poly = at(0);
            return poly instanceof GesPoly ? BigInt(poly.points.length) : undefined;
        }
        default: {
            const value = at(0);
            if (value === undefined) return undefined;
            const x = numeric(value);
            if (node.op in rounding) return saturated(rounding[node.op]!(x));
            return float(functions[node.op]!(c[0]!.unit === "degree" && node.op !== "rad" ? (x / 180) * Math.PI : x));
        }
    }
}

// The GES value of a computed field: the value converted to the field's type as a record converts it, with the field's unit.
function value(field: ComputedField, result: Value): GesValue {
    const unit = GesQuantityUnits.parseTypeName(field.unit) ?? GesQuantityUnit.none;
    if (field.type === "Percentage" && plain(result)) result = finite(numeric(result)) ? ratio(numeric(result)) : undefined;
    if (field.type === "Boolean") return GesValue.boolean(result === true);
    if (result === undefined) return GesValue.nothing;
    if (typeof result === "bigint") return GesValue.integer(result, unit);
    if (typeof result === "number") return GesValue.float(result, unit);
    if (result instanceof Ratio) return GesValue.percentage(result.r);
    if (result instanceof GesVector) return GesValue.vector(result.x, result.y, result.z, unit);
    if (result instanceof GesPoint) return GesValue.point(result.x, result.y, result.z, unit);
    throw new GesApiError(geometryUnsupported);
}

/**
 * @internal A value with the computed fields of every Record of a type that `computed` names, at every depth: nested
 * values first, then each field in order. A value without such a Record is returned as it is.
 */
export function withComputed(input: GesValue, computed: (name: string) => readonly ComputedField[] | undefined): GesValue {
    switch (input.k) {
        case Kind.List: {
            const list = input.listValue!;
            const derived = list.map((item) => withComputed(item, computed));
            return derived.some((item, index) => item !== list[index]) ? GesValue.list(derived) : input;
        }
        case Kind.Map: {
            const map = input.asMap!;
            const keys: GesValue[] = [];
            const values: GesValue[] = [];
            let changed = false;
            for (let index = 0; index < map.length; index++) {
                const handle = map.handleKey(index);
                keys.push(handle === undefined ? GesValue.text(map.key(index)) : GesValue.handle(handle));
                values.push(withComputed(map.value(index), computed));
                changed ||= values[index] !== map.value(index);
            }
            return changed ? GesValue.mapOfKeys(keys, values) : input;
        }
        case Kind.Record: {
            const name = input.customTypeName!;
            const fields = computed(name);
            const scope = new Map<string, GesValue>();
            let changed = false;
            for (const [key, entry] of input.asMap!) {
                const derived = withComputed(entry, computed);
                changed ||= derived !== entry;
                scope.set(key, derived);
            }
            if (fields === undefined || fields.length === 0) return changed ? GesValue.record(name, scope) : input;
            for (const field of fields) scope.set(field.name, value(field, evaluate(field.expression, scope, undefined)));
            return GesValue.record(name, scope);
        }
        case Kind.Nothing: {
            const details = input.failureDetails;
            const derived = details.isNothing ? details : withComputed(details, computed);
            return derived === details ? input : GesValue.failure(input.failureTag!, derived);
        }
        default:
            return input;
    }
}
