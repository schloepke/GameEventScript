// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { GesApiError } from "./errors.js";
import { GesHandle } from "./handle.js";
import { decodeValue, encodeValue } from "./json.js";
import { GesBytecodeTypeKind, Kind } from "./kinds.js";
import { GesValueMap } from "./map.js";
import { GameEventScriptMessage, GesHandlerSet, GesMessageSignature } from "./message.js";
import { exactInteger, floatWords, formatFloat, int64Max, int64Min, isInt64 } from "./number.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { GesFloatRange, GesIntegerRange, GesSeries } from "./ranges.js";
import { isLowerName, isWellFormed, mix, mixText, quoted, scalarCount } from "./text.js";
import { GesTypeReference } from "./type-reference.js";
import { GesQuantityUnits } from "./units.js";
import { GesDate, GesDateTime, GesDuration, GesInstant, GesTime, GesYearMonth, GesYearWeek, refused, temporalTypes, type GesTemporal } from "./temporal.js";

/** The coordinates of a Vector or Point. */
interface Spatial {
    readonly x: number;
    readonly y: number;
    readonly z: number;
}

/** The type name and fields of a Record. */
type FailurePayload = readonly [tag: string, details: GesValue];

interface RecordPayload {
    readonly name: string;
    readonly fields: GesValueMap;
}

const emptyMap = new GesValueMap([], []);
const emptyRange = new GesIntegerRange(0n, 0n, 0n);
const int32Max = 2147483647;

/**
 * An immutable GameEventScript value: Nothing, Boolean, Number with exact Int64 (`bigint`) or binary64 (`number`)
 * storage and an optional quantity unit, Percentage, Text, Tag, Vector, Point, Range, built-in Series, Dice, Bytes,
 * List, Map, Record, Message, Handler, handler set, type, handle, or a date and time value.
 *
 * Factories normalize as every port does: a NaN Number, Vector or Point is Nothing; an integral binary64 in the Int64
 * range is stored exactly; zeroes lose their sign; an infinite Percentage becomes a unitless infinite Number; Dice
 * sort descending; Maps sort their keys by Unicode scalar and keep the last value of a repeated key. Equality is
 * structural over the exact storage kind, unit and payload, and {@link hashCode} is consistent with it.
 */
export class GesValue {
    /** The canonical absence value. */
    static readonly nothing: GesValue = new GesValue(Kind.Nothing, GesQuantityUnit.none, 0, undefined);

    /** @internal The storage kind. */
    readonly k: Kind;
    /** @internal The unit id. */
    readonly u: GesQuantityUnit;
    /** @internal The numeric word: the bigint of an Integer or Dice sum, the number of a Float or Percentage, 1 or 0 for a Boolean. */
    readonly n: number | bigint;
    /** @internal The payload object. */
    readonly o: unknown;
    private hash: number | undefined;

    private constructor(kind: Kind, unit: GesQuantityUnit, numeric: number | bigint, payload: unknown) {
        this.k = kind;
        this.u = unit;
        this.n = numeric;
        this.o = payload;
    }

    /** Creates a Boolean. */
    static boolean(value: boolean): GesValue {
        return value ? trueValue : falseValue;
    }

    /**
     * Creates a Number with exact Int64 storage and an optional unit.
     * @throws {@link GesApiError} for a value outside the Int64 range.
     */
    static integer(value: bigint, unit: GesQuantityUnit = GesQuantityUnit.none): GesValue {
        if (!isInt64(value)) throw new GesApiError("An integer Number lies in the Int64 range.");
        return new GesValue(Kind.Integer, checkUnit(unit), value, undefined);
    }

    /**
     * Creates a Number from a binary64: NaN gives Nothing, a finite integral value in the Int64 range is stored exactly
     * and negative zero becomes zero.
     */
    static float(value: number, unit: GesQuantityUnit = GesQuantityUnit.none): GesValue {
        if (value !== value) return GesValue.nothing;
        const integer = exactInteger(value);
        if (integer !== undefined) return new GesValue(Kind.Integer, checkUnit(unit), integer, undefined);
        return new GesValue(Kind.Float, checkUnit(unit), value, undefined);
    }

    /** Creates a Percentage from its ratio, such as 0.25 for 25%; NaN gives Nothing and an infinite ratio a Number. */
    static percentage(ratio: number): GesValue {
        if (!Number.isFinite(ratio)) return GesValue.float(ratio);
        return new GesValue(Kind.Percentage, GesQuantityUnit.none, ratio + 0, undefined);
    }

    /**
     * Creates a Text, kept verbatim; equality compares Unicode scalars without canonical normalization.
     * @throws {@link GesApiError} for text with an unpaired UTF-16 surrogate.
     */
    static text(value: string): GesValue {
        if (!isWellFormed(value)) throw new GesApiError("Text is well-formed Unicode.");
        return new GesValue(Kind.Text, GesQuantityUnit.none, 0, value);
    }

    /**
     * Creates a Tag from its name without `#`.
     * @throws {@link GesApiError} for a name that is no lowercase-starting ASCII name of letters and digits.
     */
    static tag(name: string): GesValue {
        if (!isLowerName(name)) throw new GesApiError("'" + name + "' is no tag name.");
        return new GesValue(Kind.Tag, GesQuantityUnit.none, 0, name);
    }

    /**
     * Creates a failure: a Nothing with a reason (specs/Language.md#failures), the tag name without `#`, and a Map or a Record
     * with details, or Nothing for none. {@link isNothing} holds for it too, and equality ignores the reason.
     * @throws {@link GesApiError} for an invalid tag name or details of another kind.
     */
    static failure(tag: string, details: GesValue = GesValue.nothing): GesValue {
        if (!details.isNothing && details.asMap === undefined) throw new GesApiError("Failure details are a Map or a Record.");
        return new GesValue(Kind.Nothing, GesQuantityUnit.none, 0, [GesValue.tag(tag).asText, details.isNothing ? GesValue.nothing : details]);
    }

    /** Creates a binary64 Vector with an optional unit; a NaN coordinate gives Nothing and signed zeroes are normalized. */
    static vector(x: number, y = 0, z = 0, unit: GesQuantityUnit = GesQuantityUnit.none): GesValue {
        return spatial(Kind.Vector, x, y, z, unit);
    }

    /** Creates a binary64 Point with an optional unit; a NaN coordinate gives Nothing and signed zeroes are normalized. */
    static point(x: number, y = 0, z = 0, unit: GesQuantityUnit = GesQuantityUnit.none): GesValue {
        return spatial(Kind.Point, x, y, z, unit);
    }

    /**
     * Creates Dice from rolls, copied and sorted descending; the numeric value is their sum.
     * @throws {@link GesApiError} for a roll that is no Int32.
     */
    static dice(rolls: Iterable<number>): GesValue {
        const sorted = Array.from(rolls);
        let sum = 0n;
        for (const roll of sorted) {
            if (!Number.isInteger(roll) || roll < -2147483648 || roll > int32Max) throw new GesApiError("A roll is an Int32.");
            sum += BigInt(roll);
        }
        sorted.sort((a, b) => b - a);
        return new GesValue(Kind.Dice, GesQuantityUnit.none, sum, Object.freeze(sorted));
    }

    /** Creates immutable Bytes from a copy of the input. */
    static bytes(bytes: ArrayLike<number>): GesValue {
        return new GesValue(Kind.Bytes, GesQuantityUnit.none, 0, Uint8Array.from(bytes));
    }

    /** Creates an immutable List from a copy of the values. */
    static list(values: Iterable<GesValue>): GesValue {
        return new GesValue(Kind.List, GesQuantityUnit.none, 0, Object.freeze(Array.from(values)));
    }

    /**
     * Creates a Map from `[key, value]` entries in any order; keys sort by Unicode scalar and the last value of a
     * repeated key wins.
     * @throws {@link GesApiError} for a key with an unpaired surrogate.
     */
    static map(entries: Iterable<readonly [string, GesValue]>): GesValue {
        return new GesValue(Kind.Map, GesQuantityUnit.none, 0, textMap(Array.from(entries)));
    }

    /**
     * Creates a Map whose keys are Text or handle values, in any order; the last value of an equal key wins. Text keys
     * come first in scalar order, then handle keys in handle order.
     * @throws {@link GesApiError} when the counts differ or a key is neither a Text nor a handle.
     */
    static mapOfKeys(keys: readonly GesValue[], values: readonly GesValue[]): GesValue {
        if (keys.length !== values.length) throw new GesApiError("Keys and values differ in length.");
        const texts: [string, GesValue][] = [];
        const handles: [GesHandle, GesValue][] = [];
        keys.forEach((key, index) => {
            if (key.k === Kind.Text) texts.push([key.o as string, values[index]!]);
            else if (key.k === Kind.Handle) {
                const handle = key.o as GesHandle;
                const existing = handles.findIndex(([other]) => other.equals(handle));
                if (existing >= 0) handles[existing] = [handles[existing]![0], values[index]!];
                else handles.push([handle, values[index]!]);
            } else throw new GesApiError("A Map key is a Text or a handle.");
        });
        if (handles.length === 0) return new GesValue(Kind.Map, GesQuantityUnit.none, 0, GesValueMap.fromEntries(texts));
        handles.sort(([a], [b]) => GesHandle.compare(a, b));
        const sorted = GesValueMap.fromEntries(texts);
        const allKeys: string[] = [];
        const allValues: GesValue[] = [];
        for (const [key, value] of sorted) {
            allKeys.push(key);
            allValues.push(value);
        }
        for (const [handle, value] of handles) {
            allKeys.push(handle.toString());
            allValues.push(value);
        }
        return new GesValue(Kind.Map, GesQuantityUnit.none, 0, new GesValueMap(allKeys, allValues, handles.map(([handle]) => handle)));
    }

    /**
     * Creates a Record of a type name from `[field, value]` entries in any order; fields sort by Unicode scalar and the
     * last value of a repeated field wins.
     * @throws {@link GesApiError} for a field name with an unpaired surrogate.
     */
    static record(typeName: string, entries: Iterable<readonly [string, GesValue]>): GesValue {
        const payload: RecordPayload = { name: typeName, fields: textMap(Array.from(entries)) };
        return new GesValue(Kind.Record, GesQuantityUnit.none, 0, payload);
    }

    /** Creates an exact lazy Int64 Range; a zero step or a direction against the bounds gives the canonical empty range. */
    static integerRange(from: bigint, to: bigint, step = 1n): GesValue {
        if (!isInt64(from) || !isInt64(to) || !isInt64(step)) throw new GesApiError("Range components lie in the Int64 range.");
        const range = new GesIntegerRange(from, to, step);
        return new GesValue(Kind.IntegerRange, GesQuantityUnit.none, 0, range.count === 0n ? emptyRange : range);
    }

    /**
     * Creates a lazy Range: exact Int64 when all three components are integral and representable, Nothing for a
     * non-finite component, and the canonical empty integer range when it has no terms.
     */
    static floatRange(from: number, to: number, step = 1): GesValue {
        if (!Number.isFinite(from) || !Number.isFinite(to) || !Number.isFinite(step)) return GesValue.nothing;
        const exact = [exactInteger(from), exactInteger(to), exactInteger(step)];
        if (exact[0] !== undefined && exact[1] !== undefined && exact[2] !== undefined) return GesValue.integerRange(exact[0], exact[1], exact[2]);
        const range = new GesFloatRange(from, to, step);
        return range.count === 0n ? GesValue.integerRange(0n, 0n, 0n) : new GesValue(Kind.FloatRange, GesQuantityUnit.none, 0, range);
    }

    /** Wraps a message. */
    static message(value: GameEventScriptMessage): GesValue {
        return new GesValue(Kind.Message, GesQuantityUnit.none, 0, value);
    }

    /** Wraps a handle. */
    static handle(value: GesHandle): GesValue {
        return new GesValue(Kind.Handle, GesQuantityUnit.none, 0, value);
    }

    /** Wraps a message signature as a Handler. */
    static handler(value: GesMessageSignature): GesValue {
        return new GesValue(Kind.Handler, GesQuantityUnit.none, 0, value);
    }

    /** Wraps a type reference as a type value. */
    static type(reference: GesTypeReference): GesValue {
        return new GesValue(Kind.Type, GesQuantityUnit.none, 0, reference);
    }

    /**
     * Creates a handler set value of distinct signatures in their order.
     * @throws {@link GesApiError} when a signature repeats.
     */
    static handlerSet(signatures: GesHandlerSet | Iterable<GesMessageSignature>): GesValue {
        return new GesValue(Kind.HandlerSet, GesQuantityUnit.none, 0, signatures instanceof GesHandlerSet ? signatures : new GesHandlerSet(signatures));
    }

    /** Creates an Instant. */
    static instant(value: GesInstant): GesValue {
        return temporalValue(value);
    }

    /** Creates a DateTime. */
    static dateTime(value: GesDateTime): GesValue {
        return temporalValue(value);
    }

    /** Creates a Date. */
    static date(value: GesDate): GesValue {
        return temporalValue(value);
    }

    /** Creates a Time. */
    static time(value: GesTime): GesValue {
        return temporalValue(value);
    }

    /** Creates a YearWeek. */
    static yearWeek(value: GesYearWeek): GesValue {
        return temporalValue(value);
    }

    /** Creates a YearMonth. */
    static yearMonth(value: GesYearMonth): GesValue {
        return temporalValue(value);
    }

    /** Creates a Duration. */
    static duration(value: GesDuration): GesValue {
        return temporalValue(value);
    }

    /** Wraps a built-in Series descriptor without computing terms. */
    static series(value: GesSeries): GesValue {
        return new GesValue(Kind.Series, GesQuantityUnit.none, 0, value);
    }

    /**
     * Reads value JSON V1 (specs/MessageFormat.md).
     * @throws {@link GesMessageFormatError} with a stable `message.*` code for invalid, unsupported or over-limit input.
     */
    static fromJson(json: string): GesValue {
        return decodeValue(json);
    }

    /**
     * Writes compact value JSON V1.
     * @throws {@link GesMessageFormatError} for a value without a portable JSON form, such as a handle with a ref, or
     * over-limit data.
     */
    toJson(): string {
        return encodeValue(this);
    }

    /** The portable value kind; integer and binary64 Ranges are both `range` and Records are `custom`. */
    get valueKind(): GesBytecodeTypeKind {
        return (this.k === Kind.FloatRange ? Kind.IntegerRange : this.k) as number as GesBytecodeTypeKind;
    }

    /** The quantity unit; `none` without one. */
    get unit(): GesQuantityUnit {
        return this.u;
    }

    /** Whether the value takes part in numeric conversion: Boolean, Number, Percentage or Dice. */
    get isNumeric(): boolean {
        const k = this.k;
        return k === Kind.Boolean || k === Kind.Integer || k === Kind.Float || k === Kind.Percentage || k === Kind.Dice;
    }

    /** Whether the value is Nothing, a failure included. */
    get isNothing(): boolean {
        return this.k === Kind.Nothing;
    }

    /** Whether the value is a failure, a Nothing with a reason. */
    get isFailure(): boolean {
        return this.failureTag !== undefined;
    }

    /** The tag name of a failure's reason without `#`, otherwise undefined. */
    get failureTag(): string | undefined {
        return this.k === Kind.Nothing ? (this.o as FailurePayload | undefined)?.[0] : undefined;
    }

    /** The details of a failure, a Map or a Record; Nothing for a failure without any and every other value. */
    get failureDetails(): GesValue {
        return (this.k === Kind.Nothing && (this.o as FailurePayload | undefined)?.[1]) || GesValue.nothing;
    }

    /** Whether a unit other than `none` is attached. */
    get hasUnit(): boolean {
        return this.u !== GesQuantityUnit.none;
    }

    /** False for Nothing and an empty Text, Bytes, Dice, List, Map, Record or Range; true otherwise, also for false and zero. */
    get hasValue(): boolean {
        switch (this.k) {
            case Kind.Nothing:
                return false;
            case Kind.Text:
            case Kind.Bytes:
            case Kind.Dice:
            case Kind.List:
            case Kind.Map:
            case Kind.Record:
                return this.length !== 0;
            case Kind.IntegerRange:
                return (this.o as GesIntegerRange).count !== 0n;
            default:
                return true;
        }
    }

    /**
     * The portable Boolean conversion: a Boolean's value, a non-zero Number or Percentage, a Text `1` or ASCII
     * case-insensitive `true`, and a Vector or Point with a non-zero coordinate are true; everything else is false.
     */
    get asBoolean(): boolean {
        switch (this.k) {
            case Kind.Boolean:
            case Kind.Integer:
            case Kind.Float:
            case Kind.Percentage:
                return this.n !== 0 && this.n !== 0n;
            case Kind.Text: {
                const text = this.o as string;
                return text === "1" || (text.length === 4 && text.replace(/[A-Z]/g, (c) => c.toLowerCase()) === "true");
            }
            case Kind.Vector:
            case Kind.Point: {
                const { x, y, z } = this.o as Spatial;
                return x !== 0 || y !== 0 || z !== 0;
            }
            default:
                return false;
        }
    }

    /** The numeric projection of a Boolean, Number, Percentage or the sum of Dice; NaN for every other value. */
    get asNumber(): number {
        switch (this.k) {
            case Kind.Boolean:
            case Kind.Integer:
            case Kind.Dice:
            case Kind.Float:
            case Kind.Percentage:
                return Number(this.n);
            default:
                return NaN;
        }
    }

    /** The exact Int64 of a Boolean, integer Number or Dice; otherwise {@link asNumber} truncated and saturated, NaN as 0. */
    get asInteger(): bigint {
        if (typeof this.n === "bigint") return this.n;
        const number = this.asNumber;
        if (number !== number) return 0n;
        if (number >= 9223372036854775807) return int64Max;
        if (number <= -9223372036854775808) return int64Min;
        return BigInt(Math.trunc(number));
    }

    /**
     * The number of Unicode scalars of a Text or Tag, the items of a List, Dice or Bytes, the entries of a Map or
     * Record, or the terms of a Range saturated at Int32.max; 0 for every other value.
     */
    get length(): number {
        switch (this.k) {
            case Kind.Text:
            case Kind.Tag:
                return scalarCount(this.o as string);
            case Kind.List:
            case Kind.Dice:
            case Kind.Bytes:
                return (this.o as ArrayLike<unknown>).length;
            case Kind.Map:
            case Kind.Record:
                return this.asMap!.length;
            case Kind.IntegerRange:
            case Kind.FloatRange: {
                const count = (this.o as GesIntegerRange | GesFloatRange).count;
                return count > BigInt(int32Max) ? int32Max : Number(count);
            }
            default:
                return 0;
        }
    }

    /** The exact Int64 of an integer Number, otherwise undefined. */
    get integerValue(): bigint | undefined {
        return this.k === Kind.Integer ? (this.n as bigint) : undefined;
    }

    /** The binary64 of a binary64 Number or the ratio of a Percentage, otherwise undefined. */
    get floatValue(): number | undefined {
        return this.k === Kind.Float || this.k === Kind.Percentage ? (this.n as number) : undefined;
    }

    /** The text of a Text or the name of a Tag without `#`, otherwise undefined. */
    get textValue(): string | undefined {
        return this.k === Kind.Text || this.k === Kind.Tag ? (this.o as string) : undefined;
    }

    /** The text of a Text or the name of a Tag, otherwise the language text {@link toText}. */
    get asText(): string {
        return this.textValue ?? this.toText();
    }

    /** The x coordinate of a Vector or Point, otherwise 0. */
    get x(): number {
        return this.k === Kind.Vector || this.k === Kind.Point ? (this.o as Spatial).x : 0;
    }

    /** The y coordinate of a Vector or Point, otherwise 0. */
    get y(): number {
        return this.k === Kind.Vector || this.k === Kind.Point ? (this.o as Spatial).y : 0;
    }

    /** The z coordinate of a Vector or Point, otherwise 0. */
    get z(): number {
        return this.k === Kind.Vector || this.k === Kind.Point ? (this.o as Spatial).z : 0;
    }

    /** The items of a List, otherwise undefined. */
    get listValue(): readonly GesValue[] | undefined {
        return this.k === Kind.List ? (this.o as readonly GesValue[]) : undefined;
    }

    /** The descending rolls of Dice, otherwise undefined. */
    get diceRolls(): readonly number[] | undefined {
        return this.k === Kind.Dice ? (this.o as readonly number[]) : undefined;
    }

    /** A copy of the bytes of Bytes, otherwise undefined. */
    get bytesValue(): Uint8Array | undefined {
        return this.k === Kind.Bytes ? (this.o as Uint8Array).slice() : undefined;
    }

    /** The items of a List, otherwise empty. */
    get asList(): readonly GesValue[] {
        return this.listValue ?? [];
    }

    /** The rolls of Dice, otherwise empty. */
    get asDice(): readonly number[] {
        return this.diceRolls ?? [];
    }

    /** A copy of the bytes of Bytes, otherwise empty. */
    get asBytes(): Uint8Array {
        return this.bytesValue ?? new Uint8Array(0);
    }

    /** The entries of a Map or the fields of a Record, otherwise undefined. */
    get asMap(): GesValueMap | undefined {
        return this.k === Kind.Map ? (this.o as GesValueMap) : this.k === Kind.Record ? (this.o as RecordPayload).fields : undefined;
    }

    /** The type name of a Record, otherwise undefined. */
    get customTypeName(): string | undefined {
        return this.k === Kind.Record ? (this.o as RecordPayload).name : undefined;
    }

    /** The descriptor of an exact integer Range, otherwise undefined. */
    get integerRangeValue(): GesIntegerRange | undefined {
        return this.k === Kind.IntegerRange ? (this.o as GesIntegerRange) : undefined;
    }

    /** The descriptor of a binary64 Range, otherwise undefined. */
    get floatRangeValue(): GesFloatRange | undefined {
        return this.k === Kind.FloatRange ? (this.o as GesFloatRange) : undefined;
    }

    /** The descriptor of a built-in Series, otherwise undefined. */
    get seriesValue(): GesSeries | undefined {
        return this.k === Kind.Series ? (this.o as GesSeries) : undefined;
    }

    /** The message of a Message, otherwise undefined. */
    get messageValue(): GameEventScriptMessage | undefined {
        return this.k === Kind.Message ? (this.o as GameEventScriptMessage) : undefined;
    }

    /** The handle of a handle value, otherwise undefined. */
    get handleValue(): GesHandle | undefined {
        return this.k === Kind.Handle ? (this.o as GesHandle) : undefined;
    }

    /** The signature of a Handler, otherwise undefined. */
    get signatureValue(): GesMessageSignature | undefined {
        return this.k === Kind.Handler ? (this.o as GesMessageSignature) : undefined;
    }

    /** The reference of a type value, otherwise undefined. */
    get typeReference(): GesTypeReference | undefined {
        return this.k === Kind.Type ? (this.o as GesTypeReference) : undefined;
    }

    /** The handler set of a handler set value, otherwise undefined. */
    get handlerSetValue(): GesHandlerSet | undefined {
        return this.k === Kind.HandlerSet ? (this.o as GesHandlerSet) : undefined;
    }

    /** The instant of an Instant, otherwise undefined. */
    get instantValue(): GesInstant | undefined {
        return this.k === Kind.Instant ? (this.o as GesInstant) : undefined;
    }

    /** The date-time of a DateTime, otherwise undefined. */
    get dateTimeValue(): GesDateTime | undefined {
        return this.k === Kind.DateTime ? (this.o as GesDateTime) : undefined;
    }

    /** The date of a Date, otherwise undefined. */
    get dateValue(): GesDate | undefined {
        return this.k === Kind.Date ? (this.o as GesDate) : undefined;
    }

    /** The time of a Time, otherwise undefined. */
    get timeValue(): GesTime | undefined {
        return this.k === Kind.Time ? (this.o as GesTime) : undefined;
    }

    /** The week of a YearWeek, otherwise undefined. */
    get yearWeekValue(): GesYearWeek | undefined {
        return this.k === Kind.YearWeek ? (this.o as GesYearWeek) : undefined;
    }

    /** The month of a YearMonth, otherwise undefined. */
    get yearMonthValue(): GesYearMonth | undefined {
        return this.k === Kind.YearMonth ? (this.o as GesYearMonth) : undefined;
    }

    /** The Duration of a Duration, otherwise undefined. */
    get durationValue(): GesDuration | undefined {
        return this.k === Kind.Duration ? (this.o as GesDuration) : undefined;
    }

    /**
     * Reads a member by name: the field of a Record, the entry of a Map, or the binary64 coordinate `x`, `y` or `z` of a
     * Vector or Point with its unit. A missing name and every other value give Nothing.
     */
    get(name: string): GesValue {
        const map = this.asMap;
        if (map !== undefined) return map.get(name) ?? GesValue.nothing;
        if (this.k !== Kind.Vector && this.k !== Kind.Point) return GesValue.nothing;
        const coordinates = this.o as Spatial;
        return name === "x" || name === "y" || name === "z" ? GesValue.float(coordinates[name], this.u) : GesValue.nothing;
    }

    /** Whether both values have the same storage kind, unit and payload; Text compares by Unicode scalars. */
    equals(other: GesValue): boolean {
        if (this === other) return true;
        if (this.k !== other.k || this.u !== other.u) return false;
        const a = this.o;
        const b = other.o;
        switch (this.k) {
            case Kind.Nothing:
                return true;
            case Kind.Boolean:
            case Kind.Integer:
            case Kind.Float:
            case Kind.Percentage:
                return this.n === other.n;
            case Kind.Text:
            case Kind.Tag:
                return a === b;
            case Kind.Vector:
            case Kind.Point: {
                const left = a as Spatial;
                const right = b as Spatial;
                return left.x === right.x && left.y === right.y && left.z === right.z;
            }
            case Kind.Dice:
            case Kind.Bytes: {
                const left = a as ArrayLike<number>;
                const right = b as ArrayLike<number>;
                if (left.length !== right.length) return false;
                for (let i = 0; i < left.length; i++) if (left[i] !== right[i]) return false;
                return true;
            }
            case Kind.List: {
                const left = a as readonly GesValue[];
                const right = b as readonly GesValue[];
                return left.length === right.length && left.every((item, i) => item.equals(right[i]!));
            }
            case Kind.Map:
                return (a as GesValueMap).equals(b as GesValueMap);
            case Kind.Record:
                return (a as RecordPayload).name === (b as RecordPayload).name && (a as RecordPayload).fields.equals((b as RecordPayload).fields);
            default:
                return (a as { equals(other: unknown): boolean }).equals(b);
        }
    }

    /** A 32-bit hash consistent with {@link equals}: equal values hash equally. */
    hashCode(): number {
        if (this.hash !== undefined) return this.hash;
        let hash = mix(mix(0x2545f491, this.k), this.u);
        const payload = this.o;
        switch (this.k) {
            case Kind.Nothing:
                break;
            case Kind.Boolean:
            case Kind.Integer:
            case Kind.Dice: {
                const word = BigInt.asUintN(64, BigInt(this.n));
                hash = mix(mix(hash, Number(word & 0xffffffffn)), Number(word >> 32n));
                if (this.k === Kind.Dice) for (const roll of payload as readonly number[]) hash = mix(hash, roll);
                break;
            }
            case Kind.Float:
            case Kind.Percentage: {
                const [high, low] = floatWords(this.n as number);
                hash = mix(mix(hash, high), low);
                break;
            }
            case Kind.Text:
            case Kind.Tag:
                hash = mixText(hash, payload as string);
                break;
            case Kind.Vector:
            case Kind.Point: {
                const { x, y, z } = payload as Spatial;
                for (const coordinate of [x, y, z]) {
                    const [high, low] = floatWords(coordinate);
                    hash = mix(mix(hash, high), low);
                }
                break;
            }
            case Kind.Bytes:
                for (const byte of payload as Uint8Array) hash = mix(hash, byte);
                break;
            case Kind.List:
                for (const item of payload as readonly GesValue[]) hash = mix(hash, item.hashCode());
                break;
            case Kind.Map:
            case Kind.Record: {
                if (this.k === Kind.Record) hash = mixText(hash, (payload as RecordPayload).name);
                const map = this.asMap!;
                for (let i = 0; i < map.length; i++) {
                    const handle = map.handleKey(i);
                    hash = mix(handle === undefined ? mixText(hash, map.key(i)) : mix(hash, handle.hashCode()), map.value(i).hashCode());
                }
                break;
            }
            case Kind.IntegerRange: {
                const range = payload as GesIntegerRange;
                hash = mixText(hash, range.from + ":" + range.to + ":" + range.step);
                break;
            }
            case Kind.FloatRange: {
                const range = payload as GesFloatRange;
                for (const component of [range.from, range.to, range.step]) {
                    const [high, low] = floatWords(component);
                    hash = mix(mix(hash, high), low);
                }
                break;
            }
            case Kind.Series: {
                const series = payload as GesSeries;
                hash = mixText(hash, series.kind + ":" + series.offset);
                break;
            }
            default:
                hash = mix(hash, (payload as { hashCode(): number }).hashCode());
        }
        this.hash = hash | 0;
        return this.hash;
    }

    /**
     * The language text: `nothing`, `true`, numbers with their unit symbol, `25%`, Text verbatim, `#tag`, and forms such
     * as `[1, "a"]`, `[key: 1]`, `:Vector(x: 1m, y: 0m, z: 0m)`, `:Dice[6, 3]`, `:Bytes("0aff")`, `:Range(from: 1, to: 3,
     * step: 1)` and `:Message(Hit(target: 3) with #crit)`; nested Text is quoted with doubled `"`.
     */
    toText(): string {
        const payload = this.o;
        switch (this.k) {
            case Kind.Nothing:
                return "nothing";
            case Kind.Boolean:
                return this.n === 1 ? "true" : "false";
            case Kind.Integer:
                return String(this.n) + GesQuantityUnits.toSuffix(this.u);
            case Kind.Float:
                return formatFloat(this.n as number) + GesQuantityUnits.toSuffix(this.u);
            case Kind.Percentage:
                return formatPercentage(this.n as number);
            case Kind.Text:
                return payload as string;
            case Kind.Tag:
                return "#" + (payload as string);
            case Kind.Vector:
            case Kind.Point: {
                const suffix = GesQuantityUnits.toSuffix(this.u);
                const { x, y, z } = payload as Spatial;
                return (this.k === Kind.Vector ? ":Vector" : ":Point") + "(x: " + formatFloat(x) + suffix + ", y: " + formatFloat(y) + suffix + ", z: " + formatFloat(z) + suffix + ")";
            }
            case Kind.Dice:
                return ":Dice[" + (payload as readonly number[]).join(", ") + "]";
            case Kind.Bytes:
                return ':Bytes("' + Array.from(payload as Uint8Array, (byte) => (byte < 16 ? "0" : "") + byte.toString(16)).join("") + '")';
            case Kind.List:
                return "[" + (payload as readonly GesValue[]).map(nestedText).join(", ") + "]";
            case Kind.Map: {
                const map = payload as GesValueMap;
                const entries: string[] = [];
                for (let i = 0; i < map.length; i++) {
                    const key = map.key(i);
                    entries.push((map.handleKey(i) !== undefined || isLowerName(key) ? key : quoted(key)) + ": " + nestedText(map.value(i)));
                }
                return (map.length === 0 ? "[:" : "[") + entries.join(", ") + "]";
            }
            case Kind.Record: {
                const record = payload as RecordPayload;
                return ":Record(" + quoted(record.name) + ", " + new GesValue(Kind.Map, GesQuantityUnit.none, 0, record.fields).toText() + ")";
            }
            case Kind.IntegerRange: {
                const range = payload as GesIntegerRange;
                return ":Range(from: " + range.from + ", to: " + range.to + ", step: " + range.step + ")";
            }
            case Kind.FloatRange: {
                const range = payload as GesFloatRange;
                return ":Range(from: " + formatFloat(range.from) + ", to: " + formatFloat(range.to) + ", step: " + formatFloat(range.step) + ")";
            }
            case Kind.Message: {
                const message = payload as GameEventScriptMessage;
                const arguments_: string[] = [];
                for (let i = 0; i < message.arguments.count; i++) {
                    const label = message.arguments.nameAt(i);
                    arguments_.push((label === "_" ? "" : label + ": ") + nestedText(message.arguments.valueAt(i)));
                }
                const tags = message.tags.length === 0 ? "" : " with " + message.tags.map((tag) => "#" + tag).join(", ");
                return ":Message(" + message.name + "(" + arguments_.join(", ") + ")" + tags + ")";
            }
            case Kind.Handle:
                return (payload as GesHandle).toString();
            case Kind.Handler:
                return ":Handler(" + (payload as GesMessageSignature).spacedId + ")";
            case Kind.Type:
                return ":Type(" + (payload as GesTypeReference).text + ")";
            case Kind.HandlerSet:
                return (payload as GesHandlerSet).text;
            case Kind.Series: {
                const series = payload as GesSeries;
                return ":Series(" + series.kind + ", offset: " + series.offset + ")";
            }
            default:
                // A date and time value writes its constructor form with the canonical text.
                return ":" + temporalTypes[this.k - Kind.Instant]![1] + '("' + String(payload) + '")';
        }
    }

    /** The language text, the same as {@link toText}. */
    toString(): string {
        return this.toText();
    }
}

const trueValue = new (GesValue as unknown as new (k: Kind, u: GesQuantityUnit, n: number, o: unknown) => GesValue)(Kind.Boolean, GesQuantityUnit.none, 1, undefined);
const falseValue = new (GesValue as unknown as new (k: Kind, u: GesQuantityUnit, n: number, o: unknown) => GesValue)(Kind.Boolean, GesQuantityUnit.none, 0, undefined);

function checkUnit(unit: GesQuantityUnit): GesQuantityUnit {
    if (unit !== GesQuantityUnit.none && !GesQuantityUnits.isNumericUnit(unit)) throw new GesApiError("Unknown quantity unit " + unit + ".");
    return unit;
}

function spatial(kind: Kind.Vector | Kind.Point, x: number, y: number, z: number, unit: GesQuantityUnit): GesValue {
    if (x !== x || y !== y || z !== z) return GesValue.nothing;
    const coordinates: Spatial = Object.freeze({ x: x + 0, y: y + 0, z: z + 0 });
    return new (GesValue as unknown as new (k: Kind, u: GesQuantityUnit, n: number, o: unknown) => GesValue)(kind, checkUnit(unit), 0, coordinates);
}

/** @internal A date and time value of one of the seven classes. */
export function temporalValue(value: GesTemporal): GesValue {
    const index = temporalTypes.findIndex(([type]) => value instanceof type);
    if (index < 0) throw new GesApiError(refused);
    return new (GesValue as unknown as new (k: Kind, u: GesQuantityUnit, n: number, o: unknown) => GesValue)(Kind.Instant + index, GesQuantityUnit.none, 0, value);
}

function textMap(entries: ReadonlyArray<readonly [string, GesValue]>): GesValueMap {
    if (entries.length === 0) return emptyMap;
    for (const [key] of entries) if (!isWellFormed(key)) throw new GesApiError("A key is well-formed Unicode.");
    return GesValueMap.fromEntries(entries);
}

function nestedText(value: GesValue): string {
    return value.k === Kind.Text ? quoted(value.o as string) : value.toText();
}

/** Formats a ratio as a Percentage by moving the decimal point of its Number spelling, without binary arithmetic. */
export function formatPercentage(ratio: number): string {
    if (ratio !== ratio) return "nothing";
    if (!Number.isFinite(ratio)) return formatFloat(ratio);
    if (ratio === 0) return "0%";
    const integer = exactInteger(ratio);
    const text = integer !== undefined ? String(integer) : formatFloat(ratio);
    const marker = text.indexOf("e");
    if (marker >= 0) return text.slice(0, marker) + "e" + (+text.slice(marker + 1) + 2) + "%";
    const negative = text[0] === "-";
    const magnitude = negative ? text.slice(1) : text;
    const point = magnitude.indexOf(".");
    if (point < 0) return text + "00%";
    let digits = magnitude.slice(0, point) + magnitude.slice(point + 1);
    const newPoint = point + 2;
    while (digits.length < newPoint) digits += "0";
    const integerPart = digits.slice(0, newPoint).replace(/^0+(?=\d)/, "");
    const fraction = digits.slice(newPoint).replace(/0+$/, "");
    return (negative ? "-" : "") + integerPart + (fraction === "" ? "" : "." + fraction) + "%";
}
