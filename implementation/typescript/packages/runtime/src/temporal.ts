// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The date and time values of the client runtime (specs/Semantics/Time.md): seven immutable classes over counts in
// milliseconds, days, weeks or months, which all fit in ±2^53 and so are numbers. The core reads and writes only the
// canonical extended text, which product JSON, layouts and documents use; the entry point
// `@gameeventscript/runtime/time` adds the full reader and the arithmetic.

import { GesApiError } from "./errors.js";
import { mix } from "./text.js";

/** @internal */
export const msPerDay = 86_400_000;
/** @internal Days since 1970-01-01 of 0001-01-01 and 9999-12-31. */
export const minDay = -719_162;
/** @internal */
export const maxDay = 2_932_896;
/** @internal Weeks since the week of 1970-01-01 (Monday 1969-12-29) of 0001-W01 and 9999-W52. */
export const minWeek = -102_737;
/** @internal */
export const maxWeek = 418_985;
/** @internal Months since 1970-01 of 0001-01 and 9999-12. */
export const minMonth = -23_628;
/** @internal */
export const maxMonth = 96_359;
/** @internal The bounds of a Duration's months, days and milliseconds: the span of the value range. */
export const durationBounds = [119_987, 3_652_058, 315_537_897_599_999] as const;
/** @internal The names of a Duration's parts in a layout. */
export const durationParts = ["months", "days", "milliseconds"];

/** @internal The remainder of a floor division, exact for integers below 2^53. */
export function floorMod(value: number, divisor: number): number {
    return ((value % divisor) + divisor) % divisor;
}

/** @internal */
export function floorDiv(value: number, divisor: number): number {
    return (value - floorMod(value, divisor)) / divisor;
}

/** @internal */
export function isMillisecond(value: number): boolean {
    return value >= minDay * msPerDay && value < (maxDay + 1) * msPerDay;
}

/** @internal */
export function isLeapYear(year: number): boolean {
    return year % 4 === 0 && (year % 100 !== 0 || year % 400 === 0);
}

/** @internal */
export function daysInMonth(year: number, month: number): number {
    return month === 2 ? (isLeapYear(year) ? 29 : 28) : month === 4 || month === 6 || month === 9 || month === 11 ? 30 : 31;
}

/** @internal Days since 1970-01-01 of a valid year, month and day (Howard Hinnant's days_from_civil). */
export function daysFromCivil(year: number, month: number, day: number): number {
    year -= month <= 2 ? 1 : 0;
    const era = floorDiv(year, 400);
    const yearOfEra = year - era * 400;
    const dayOfYear = Math.floor((153 * (month + (month > 2 ? -3 : 9)) + 2) / 5) + day - 1;
    return era * 146_097 + yearOfEra * 365 + Math.floor(yearOfEra / 4) - Math.floor(yearOfEra / 100) + dayOfYear - 719_468;
}

/** @internal The year, month and day of days since 1970-01-01 (Howard Hinnant's civil_from_days). */
export function civilFromDays(days: number): [number, number, number] {
    days += 719_468;
    const era = floorDiv(days, 146_097);
    const dayOfEra = days - era * 146_097;
    const yearOfEra = Math.floor((dayOfEra - Math.floor(dayOfEra / 1_460) + Math.floor(dayOfEra / 36_524) - Math.floor(dayOfEra / 146_096)) / 365);
    const dayOfYear = dayOfEra - (365 * yearOfEra + Math.floor(yearOfEra / 4) - Math.floor(yearOfEra / 100));
    const shifted = Math.floor((5 * dayOfYear + 2) / 153);
    const month = shifted < 10 ? shifted + 3 : shifted - 9;
    return [yearOfEra + era * 400 + (month <= 2 ? 1 : 0), month, dayOfYear - Math.floor((153 * shifted + 2) / 5) + 1];
}

/** @internal Days since 1970-01-01 of a calendar date, or undefined when it is none of years 0001 to 9999. */
export function civilDay(year: number, month: number, day: number): number | undefined {
    // A day beyond the month's end comes back as a day of the next month.
    const days = daysFromCivil(year, month, day);
    return year >= 1 && year <= 9999 && month >= 1 && month <= 12 && day >= 1 && civilFromDays(days)[2] === day ? days : undefined;
}

/** @internal 1 for Monday to 7 for Sunday; 1970-01-01 was a Thursday. */
export function weekday(days: number): number {
    return floorMod(days + 3, 7) + 1;
}

/** @internal The ISO week-numbering year and week of a day: the week belongs to the year of its Thursday. */
export function isoWeek(days: number): [number, number] {
    const thursday = days - weekday(days) + 4;
    const weekYear = civilFromDays(thursday)[0];
    return [weekYear, Math.floor((thursday - daysFromCivil(weekYear, 1, 1)) / 7) + 1];
}

/** @internal The week count of an ISO week, or undefined when the week does not exist. */
export function weekOf(weekYear: number, week: number): number | undefined {
    if (weekYear < 1 || weekYear > 9999 || week < 1) return undefined;
    const january4 = daysFromCivil(weekYear, 1, 4);
    const monday = january4 - weekday(january4) + 1 + (week - 1) * 7;
    const count = floorDiv(monday + 3, 7);
    return isoWeek(monday)[0] === weekYear && count >= minWeek && count <= maxWeek ? count : undefined;
}

/** @internal The month count of a year and month, or undefined for none of years 0001 to 9999. */
export function monthOf(year: number, month: number): number | undefined {
    return year >= 1 && year <= 9999 && month >= 1 && month <= 12 ? (year - 1970) * 12 + month - 1 : undefined;
}

/** @internal Whether three Duration parts are integers within their bounds and all nonzero parts share one sign. */
export function isDuration(months: number, days: number, milliseconds: number): boolean {
    return (
        Number.isInteger(months) &&
        Number.isInteger(days) &&
        Number.isInteger(milliseconds) &&
        Math.abs(months) <= durationBounds[0] &&
        Math.abs(days) <= durationBounds[1] &&
        Math.abs(milliseconds) <= durationBounds[2] &&
        !((months > 0 || days > 0 || milliseconds > 0) && (months < 0 || days < 0 || milliseconds < 0))
    );
}

function pad(value: number, width: number): string {
    return String(value).padStart(width, "0");
}

function writeDate(days: number): string {
    const [year, month, day] = civilFromDays(days);
    return pad(year, 4) + "-" + pad(month, 2) + "-" + pad(day, 2);
}

// `09:00`, `09:00:15` or `09:00:15.250`: seconds only when not zero, and then 3 fraction digits only when not zero.
function writeTime(milliseconds: number): string {
    const seconds = Math.floor(milliseconds / 1000) % 60;
    const fraction = milliseconds % 1000;
    const text = pad(Math.floor(milliseconds / 3_600_000), 2) + ":" + pad(Math.floor(milliseconds / 60_000) % 60, 2);
    return seconds === 0 && fraction === 0 ? text : text + ":" + pad(seconds, 2) + (fraction === 0 ? "" : "." + pad(fraction, 3));
}

function writeDateTime(milliseconds: number): string {
    return writeDate(floorDiv(milliseconds, msPerDay)) + "T" + writeTime(floorMod(milliseconds, msPerDay));
}

// `[-]P[nY][nM][nD][T[nH][nM][n[.fff]S]]`: months from 12 split into years, days never become weeks, hours never fold into
// days, the fraction drops trailing zeros, and zero is `PT0S`.
function writeDuration(months: number, days: number, milliseconds: number): string {
    if (months === 0 && days === 0 && milliseconds === 0) return "PT0S";
    const negative = months < 0 || days < 0 || milliseconds < 0;
    months = Math.abs(months);
    days = Math.abs(days);
    milliseconds = Math.abs(milliseconds);
    let text = (negative ? "-P" : "P") + (months >= 12 ? Math.floor(months / 12) + "Y" : "") + (months % 12 !== 0 ? (months % 12) + "M" : "") + (days !== 0 ? days + "D" : "");
    if (milliseconds === 0) return text;
    const hours = Math.floor(milliseconds / 3_600_000);
    const minutes = Math.floor(milliseconds / 60_000) % 60;
    const seconds = Math.floor(milliseconds / 1000) % 60;
    const fraction = milliseconds % 1000;
    text += "T" + (hours !== 0 ? hours + "H" : "") + (minutes !== 0 ? minutes + "M" : "");
    if (seconds !== 0 || fraction !== 0) text += seconds + (fraction === 0 ? "" : "." + pad(fraction, 3).replace(/0+$/, "")) + "S";
    return text;
}

// The canonical readers: each takes the one extended form its type writes and gives the count, or undefined for any other
// text. They read the form's numbers and accept the text only when writing the count gives it back.
const datePattern = /^(\d{4})-(\d\d)-(\d\d)$/;
const timePattern = /^(\d\d):(\d\d)(?::(\d\d)(?:\.(\d{3}))?)?$/;

function readDate(text: string): number | undefined {
    const match = datePattern.exec(text);
    return match === null ? undefined : civilDay(+match[1]!, +match[2]!, +match[3]!);
}

function readTime(text: string): number | undefined {
    // Writing the count again rejects a minute or second above 59 and every spelling but the canonical one.
    const match = timePattern.exec(text);
    const count = match === null ? msPerDay : +match[1]! * 3_600_000 + +match[2]! * 60_000 + +(match[3] ?? 0) * 1000 + +(match[4] ?? 0);
    return count < msPerDay && writeTime(count) === text ? count : undefined;
}

function readDateTime(text: string): number | undefined {
    const separator = text.indexOf("T");
    const days = separator < 0 ? undefined : readDate(text.slice(0, separator));
    const time = days === undefined ? undefined : readTime(text.slice(separator + 1));
    return time === undefined ? undefined : days! * msPerDay + time;
}

// Bounds and writing the parts again reject what the loose pattern lets through.
function readDuration(text: string): GesDuration | undefined {
    const match = /^(-?)P(?:(\d+)Y)?(?:(\d+)M)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)(?:\.(\d+))?S)?)?$/.exec(text);
    if (match === null) return undefined;
    const sign = match[1] === "" ? 1 : -1;
    const part = (index: number): number => +(match[index] ?? 0);
    const months = sign * (part(2) * 12 + part(3));
    const days = sign * part(4);
    const milliseconds = sign * (part(5) * 3_600_000 + part(6) * 60_000 + part(7) * 1000 + +(match[8] ?? "0").padEnd(3, "0"));
    return isDuration(months, days, milliseconds) && writeDuration(months, days, milliseconds) === text ? new GesDuration(months, days, milliseconds) : undefined;
}

/** @internal The message of every value the constructors refuse: a count or part that is no integer, outside its range
 * or of another sign than the other parts of a Duration. */
export const refused = "No date or time value of this type.";

/**
 * The common part of the six date and time values over one count: equality, order, hash and JSON by the count.
 */
export abstract class GesTemporalCount {
    /** @internal The count. */
    protected readonly c: number;

    /** @internal */
    protected constructor(count: number, valid: boolean) {
        if (!valid || !Number.isInteger(count)) throw new GesApiError(refused);
        this.c = count + 0;
    }

    /** Whether the other value is of the same type and count. */
    equals(other: unknown): boolean {
        return other instanceof GesTemporalCount && other.constructor === this.constructor && other.c === this.c;
    }

    /** Orders by the count: negative, zero or positive. */
    compareTo(other: this): number {
        return Math.sign(this.c - other.c);
    }

    /** A hash consistent with {@link equals}. */
    hashCode(): number {
        return mix(this.c | 0, Math.floor(this.c / 4_294_967_296));
    }

    /** The canonical text, which `JSON.stringify` writes. */
    toJSON(): string {
        return this.toString();
    }
}

/**
 * A moment in time: milliseconds since 1970-01-01T00:00Z, within years 0001 to 9999 in UTC. Its text is the extended ISO
 * 8601 form with `Z`, such as `2026-12-16T09:00Z`; it orders by its count.
 */
export class GesInstant extends GesTemporalCount {
    /** Milliseconds since 1970-01-01T00:00Z. */
    get epochMilliseconds(): number {
        return this.c;
    }

    /**
     * Creates the instant of a count of milliseconds since 1970-01-01T00:00Z; zero is 1970-01-01T00:00Z.
     * @throws {@link GesApiError} for a count that is no integer or lies outside years 0001 to 9999.
     */
    constructor(epochMilliseconds = 0) {
        super(epochMilliseconds, isMillisecond(epochMilliseconds));
    }

    /** Reads the canonical text, such as `2026-12-16T09:00Z`; undefined for any other text. The `time` entry point reads every form. */
    static parse(text: string): GesInstant | undefined {
        const count = text.endsWith("Z") ? readDateTime(text.slice(0, -1)) : undefined;
        return count === undefined ? undefined : new GesInstant(count);
    }

    /** The canonical text, such as `2026-12-16T09:00Z`. */
    override toString(): string {
        return writeDateTime(this.c) + "Z";
    }
}

/**
 * A date and time of day without a zone: milliseconds since 1970-01-01T00:00, within years 0001 to 9999. Its text is the
 * extended ISO 8601 form, such as `2026-12-16T10:30`; it orders by its count.
 */
export class GesDateTime extends GesTemporalCount {
    /** Milliseconds since 1970-01-01T00:00. */
    get millisecondCount(): number {
        return this.c;
    }

    /**
     * Creates the date-time of a count of milliseconds since 1970-01-01T00:00; zero is 1970-01-01T00:00.
     * @throws {@link GesApiError} for a count that is no integer or lies outside years 0001 to 9999.
     */
    constructor(millisecondCount = 0) {
        super(millisecondCount, isMillisecond(millisecondCount));
    }

    /** Reads the canonical text, such as `2026-12-16T10:30`; undefined for any other text. The `time` entry point reads every form. */
    static parse(text: string): GesDateTime | undefined {
        const count = readDateTime(text);
        return count === undefined ? undefined : new GesDateTime(count);
    }

    /** The date. */
    get date(): GesDate {
        return new GesDate(floorDiv(this.c, msPerDay));
    }

    /** The time of day. */
    get time(): GesTime {
        return new GesTime(floorMod(this.c, msPerDay));
    }

    /** The canonical text, such as `2026-12-16T10:30`. */
    override toString(): string {
        return writeDateTime(this.c);
    }
}

/**
 * A date of the proleptic Gregorian calendar: days since 1970-01-01, within 0001-01-01 and 9999-12-31. Its text is the
 * extended ISO 8601 form, such as `2026-12-16`; it orders by its count. The entry point `@gameeventscript/runtime/time` makes
 * it from its parts (`dateFrom`) and gives its weekday, day of the year and ISO week.
 */
export class GesDate extends GesTemporalCount {
    /** Days since 1970-01-01. */
    get dayCount(): number {
        return this.c;
    }

    /**
     * Creates the date of a count of days since 1970-01-01; zero is 1970-01-01.
     * @throws {@link GesApiError} for a count that is no integer or lies outside years 0001 to 9999.
     */
    constructor(dayCount = 0) {
        super(dayCount, dayCount >= minDay && dayCount <= maxDay);
    }

    /** Reads the canonical text, such as `2026-12-16`; undefined for any other text. The `time` entry point reads every form. */
    static parse(text: string): GesDate | undefined {
        const count = readDate(text);
        return count === undefined ? undefined : new GesDate(count);
    }

    /** The year, 1 to 9999. */
    get year(): number {
        return civilFromDays(this.c)[0];
    }

    /** The month, 1 to 12. */
    get month(): number {
        return civilFromDays(this.c)[1];
    }

    /** The day of the month, 1 to 31. */
    get day(): number {
        return civilFromDays(this.c)[2];
    }

    /** The canonical text, such as `2026-12-16`. */
    override toString(): string {
        return writeDate(this.c);
    }
}

/**
 * A time of day: milliseconds since midnight, 0 to 86,399,999. Its text is the extended ISO 8601 form, such as `17:30`,
 * `17:30:15` or `17:30:15.250`; it orders by its count.
 */
export class GesTime extends GesTemporalCount {
    /** Milliseconds since midnight. */
    get millisecondOfDay(): number {
        return this.c;
    }

    /**
     * Creates the time of a count of milliseconds since midnight; zero is midnight.
     * @throws {@link GesApiError} for a count that is no integer or lies outside the day.
     */
    constructor(millisecondOfDay = 0) {
        super(millisecondOfDay, millisecondOfDay >= 0 && millisecondOfDay < msPerDay);
    }

    /** Reads the canonical text, such as `17:30`; undefined for any other text. The `time` entry point reads every form. */
    static parse(text: string): GesTime | undefined {
        const count = readTime(text);
        return count === undefined ? undefined : new GesTime(count);
    }

    /** The hour, 0 to 23. */
    get hour(): number {
        return Math.floor(this.c / 3_600_000);
    }

    /** The minute, 0 to 59. */
    get minute(): number {
        return Math.floor(this.c / 60_000) % 60;
    }

    /** The second, 0 to 59. */
    get second(): number {
        return Math.floor(this.c / 1000) % 60;
    }

    /** The millisecond, 0 to 999. */
    get millisecond(): number {
        return this.c % 1000;
    }

    /** The canonical text, such as `17:30`. */
    override toString(): string {
        return writeTime(this.c);
    }
}

/**
 * An ISO week of an ISO week-numbering year: weeks since the week of 1970-01-01, within 0001-W01 and 9999-W52. Its text is
 * the extended ISO 8601 form, such as `2026-W21`; it orders by its count. The entry point `@gameeventscript/runtime/time` makes
 * it from its parts (`yearWeekFrom`) and gives its week-numbering year, week, first and last day.
 */
export class GesYearWeek extends GesTemporalCount {
    /** Weeks since the week of 1970-01-01. */
    get weekCount(): number {
        return this.c;
    }

    /**
     * Creates the week of a count of weeks since the week of 1970-01-01; zero is 1970-W01.
     * @throws {@link GesApiError} for a count that is no integer or lies outside years 0001 to 9999.
     */
    constructor(weekCount = 0) {
        super(weekCount, weekCount >= minWeek && weekCount <= maxWeek);
    }

    /** Reads the canonical text, such as `2026-W21`; undefined for any other text. The `time` entry point reads every form. */
    static parse(text: string): GesYearWeek | undefined {
        const match = /^(\d{4})-W(\d\d)$/.exec(text);
        const count = match === null ? undefined : weekOf(+match[1]!, +match[2]!);
        return count === undefined ? undefined : new GesYearWeek(count);
    }

    /** The canonical text, such as `2026-W21`. */
    override toString(): string {
        const [weekYear, week] = isoWeek(this.c * 7 - 3);
        return pad(weekYear, 4) + "-W" + pad(week, 2);
    }
}

/**
 * A month of a year: months since 1970-01, within 0001-01 and 9999-12. Its text is the extended ISO 8601 form, such as
 * `2026-05`; it orders by its count.
 */
export class GesYearMonth extends GesTemporalCount {
    /** Months since 1970-01. */
    get monthCount(): number {
        return this.c;
    }

    /**
     * Creates the month of a count of months since 1970-01; zero is 1970-01.
     * @throws {@link GesApiError} for a count that is no integer or lies outside years 0001 to 9999.
     */
    constructor(monthCount = 0) {
        super(monthCount, monthCount >= minMonth && monthCount <= maxMonth);
    }

    /** Reads the canonical text, such as `2026-05`; undefined for any other text. */
    static parse(text: string): GesYearMonth | undefined {
        const match = /^(\d{4})-(\d\d)$/.exec(text);
        const count = match === null ? undefined : monthOf(+match[1]!, +match[2]!);
        return count === undefined ? undefined : new GesYearMonth(count);
    }

    /** The year, 1 to 9999. */
    get year(): number {
        return floorDiv(this.c, 12) + 1970;
    }

    /** The month, 1 to 12. */
    get month(): number {
        return floorMod(this.c, 12) + 1;
    }

    /** The canonical text, such as `2026-05`. */
    override toString(): string {
        return pad(this.year, 4) + "-" + pad(this.month, 2);
    }
}

/**
 * An amount of time of months, days and milliseconds, whose nonzero parts share one sign. Months and days have no fixed
 * length, so equality compares every part and the `time` entry point compares two Durations only when at most one part of
 * both is nonzero. Its text is the ISO 8601 form, such as `P1Y2M3DT4H` or `-PT0.5S`.
 */
export class GesDuration {
    /** The months, years counted as 12. */
    readonly months: number;
    /** The days, weeks counted as 7. */
    readonly days: number;
    /** The milliseconds, hours, minutes and seconds included. */
    readonly milliseconds: number;

    /**
     * Creates a Duration of its parts; without arguments the zero Duration `PT0S`.
     * @throws {@link GesApiError} when a part is no integer, lies outside its bound or the nonzero parts differ in sign.
     */
    constructor(months = 0, days = 0, milliseconds = 0) {
        if (!isDuration(months, days, milliseconds)) throw new GesApiError(refused);
        this.months = months + 0;
        this.days = days + 0;
        this.milliseconds = milliseconds + 0;
    }

    /** Reads the canonical text, such as `P1Y2M` or `PT36H`; undefined for any other text. The `time` entry point reads every form. */
    static parse(text: string): GesDuration | undefined {
        return readDuration(text);
    }

    /** Whether only the milliseconds may be nonzero: an exact Duration. */
    get isExact(): boolean {
        return this.months === 0 && this.days === 0;
    }

    /** Whether only the months and days may be nonzero: a calendar Duration. */
    get isCalendar(): boolean {
        return this.milliseconds === 0;
    }

    /** Whether the other value is a Duration of the same parts: `P1Y` equals `P12M`, `P1D` does not equal `PT24H`. */
    equals(other: unknown): boolean {
        return other instanceof GesDuration && other.months === this.months && other.days === this.days && other.milliseconds === this.milliseconds;
    }

    /** A hash consistent with {@link equals}. */
    hashCode(): number {
        return mix(mix(this.months, this.days), this.milliseconds | 0) ^ Math.floor(this.milliseconds / 4_294_967_296);
    }

    /** The canonical text, such as `P1Y2M3DT4H`. */
    toString(): string {
        return writeDuration(this.months, this.days, this.milliseconds);
    }

    /** The canonical text, which `JSON.stringify` writes. */
    toJSON(): string {
        return this.toString();
    }
}

/** @internal The date and time classes by their value kind's offset from 0x40, with their type names. */
export const temporalTypes = [
    [GesInstant, "Instant"],
    [GesDateTime, "DateTime"],
    [GesDate, "Date"],
    [GesTime, "Time"],
    [GesYearWeek, "YearWeek"],
    [GesYearMonth, "YearMonth"],
    [GesDuration, "Duration"],
] as const;

/** @internal The date and time value of a kind 0x40 to 0x45 with a count. */
export function fromCount(kind: number, count: number): GesTemporal {
    return new (temporalTypes[kind - 0x40]![0] as new (count: number) => GesTemporal)(count);
}

/** @internal The count of a date and time value other than a Duration. */
export function countOf(value: GesTemporal): number {
    return (value as unknown as { c: number }).c;
}

/** @internal One of the seven date and time values. */
export type GesTemporal = GesInstant | GesDateTime | GesDate | GesTime | GesYearWeek | GesYearMonth | GesDuration;
