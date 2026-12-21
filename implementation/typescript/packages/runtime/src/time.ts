// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The full ISO 8601 reader and the arithmetic of the date and time values (specs/Semantics/Time.md), apart from the core
 * runtime, which reads and writes only the canonical text: the basic format, week and ordinal dates and offsets, and the
 * rules of the virtual machine for `+`, `-`, `*`, comparison, `min`, `max` and `clamp`. Every result is range-checked, and
 * a result outside its range or a combination the language does not define is undefined, the language's `nothing`.
 * Importing it also lets the schema value codec compute fields that compare date and time fields or read their parts
 * (specs/Schemas.md#computed-date-and-time).
 * @packageDocumentation
 */

import { computedTime } from "./computed.js";
import { GesApiError } from "./errors.js";
import {
    civilDay,
    civilFromDays,
    countOf,
    daysFromCivil,
    daysInMonth,
    durationBounds,
    floorDiv,
    floorMod,
    isDuration,
    isLeapYear,
    isMillisecond,
    isoWeek,
    maxDay,
    maxMonth,
    minMonth,
    monthOf,
    msPerDay,
    refused,
    weekOf,
    weekday as weekdayOf,
    GesDate,
    GesDateTime,
    GesDuration,
    GesInstant,
    GesTime,
    GesYearMonth,
    GesYearWeek,
} from "./temporal.js";

/** One of the seven date and time values. */
type GesTemporal = GesInstant | GesDateTime | GesDate | GesTime | GesYearWeek | GesYearMonth | GesDuration;

// The value of `count` ASCII digits at `start`, or undefined when one is missing or no digit.
function digits(text: string, start: number, count: number): number | undefined {
    if (start < 0 || start + count > text.length) return undefined;
    let value = 0;
    for (let i = start; i < start + count; i++) {
        const code = text.charCodeAt(i) - 48;
        if (code < 0 || code > 9) return undefined;
        value = value * 10 + code;
    }
    return value;
}

// Days since 1970-01-01 of an ISO week date, or undefined when it is none of years 0001 to 9999.
function weekDay(weekYear: number, week: number, day: number): number | undefined {
    if (day < 1 || day > 7) return undefined;
    const count = weekOf(weekYear, week);
    const days = count === undefined ? undefined : count * 7 - 3 + day - 1;
    return days !== undefined && days <= maxDay ? days : undefined;
}

function ordinalDay(year: number, dayOfYear: number): number | undefined {
    return year >= 1 && year <= 9999 && dayOfYear >= 1 && dayOfYear <= (isLeapYear(year) ? 366 : 365) ? daysFromCivil(year, 1, 1) + dayOfYear - 1 : undefined;
}

// [days, extended] of `2026-12-16`, `2026-W51-3`, `2026-350` or their basic forms.
function date(text: string, start: number, end: number): [number, boolean] | undefined {
    const length = end - start;
    const year = length < 7 ? undefined : digits(text, start, 4);
    if (year === undefined) return undefined;
    const p = start + 4;
    let days: number | undefined;
    let extended = true;
    if (length === 10 && text[p] === "-" && text[p + 1] === "W" && text[p + 4] === "-") {
        const week = digits(text, p + 2, 2);
        const day = digits(text, p + 5, 1);
        days = week === undefined || day === undefined ? undefined : weekDay(year, week, day);
    } else if (length === 10 && text[p] === "-" && text[p + 3] === "-") {
        const month = digits(text, p + 1, 2);
        const day = digits(text, p + 4, 2);
        days = month === undefined || day === undefined ? undefined : civilDay(year, month, day);
    } else if (length === 8 && text[p] === "-") {
        const ordinal = digits(text, p + 1, 3);
        days = ordinal === undefined ? undefined : ordinalDay(year, ordinal);
    } else {
        extended = false;
        if (length === 8 && text[p] === "W") {
            const week = digits(text, p + 1, 2);
            const day = digits(text, p + 3, 1);
            days = week === undefined || day === undefined ? undefined : weekDay(year, week, day);
        } else if (length === 8) {
            const month = digits(text, p, 2);
            const day = digits(text, p + 2, 2);
            days = month === undefined || day === undefined ? undefined : civilDay(year, month, day);
        } else if (length === 7) {
            const ordinal = digits(text, p, 3);
            days = ordinal === undefined ? undefined : ordinalDay(year, ordinal);
        }
    }
    return days === undefined ? undefined : [days, extended];
}

// [milliseconds, extended] of `17:30`, `17:30:15`, `17:30:15.250` (or `,250`) or their basic forms.
function time(text: string, start: number, end: number): [number, boolean] | undefined {
    const extended = end - start > 2 && text[start + 2] === ":";
    const separator = extended ? 1 : 0;
    const hours = end - start < 4 + separator ? undefined : digits(text, start, 2);
    const minutes = digits(text, start + 2 + separator, 2);
    if (hours === undefined || minutes === undefined) return undefined;
    let position = start + 4 + separator;
    let seconds = 0;
    let fraction = 0;
    if (position < end) {
        if (extended && text[position++] !== ":") return undefined;
        const second = position + 2 > end ? undefined : digits(text, position, 2);
        if (second === undefined) return undefined;
        seconds = second;
        position += 2;
        if (position < end) {
            if (text[position] !== "." && text[position] !== ",") return undefined;
            const count = end - position - 1;
            const value = count < 1 || count > 3 ? undefined : digits(text, position + 1, count);
            if (value === undefined) return undefined;
            fraction = value * 10 ** (3 - count);
        }
    }
    if (hours > 23 || minutes > 59 || seconds > 59) return undefined;
    return [hours * 3_600_000 + minutes * 60_000 + seconds * 1000 + fraction, extended];
}

// [milliseconds, extended] of a date `T` a time, both extended or both basic.
function dateTime(text: string, start: number, end: number): [number, boolean] | undefined {
    const t = text.indexOf("T", start);
    if (t < 0 || t >= end) return undefined;
    const day = date(text, start, t);
    const clock = day === undefined ? undefined : time(text, t + 1, end);
    return clock === undefined || day![1] !== clock[1] ? undefined : [day![0] * msPerDay + clock[0], day![1]];
}

// [minutes east of UTC, extended or undefined for `±hh`] of `±hh:mm`, `±hhmm` or `±hh`; −00 and hours above 23 are none.
function offset(text: string, start: number, end: number): [number, boolean | undefined] | undefined {
    const length = end - start;
    const hours = (length === 3 || length === 5 || length === 6) && (text[start] === "+" || text[start] === "-") ? digits(text, start + 1, 2) : undefined;
    if (hours === undefined || hours > 23) return undefined;
    let minutes: number | undefined = 0;
    let extended: boolean | undefined;
    if (length === 6) {
        minutes = text[start + 3] === ":" ? digits(text, start + 4, 2) : undefined;
        extended = true;
    } else if (length === 5) {
        minutes = digits(text, start + 3, 2);
        extended = false;
    }
    if (minutes === undefined || minutes > 59) return undefined;
    const total = hours * 60 + minutes;
    if (text[start] === "-" && total === 0) return undefined;
    return [text[start] === "-" ? -total : total, extended];
}

/** Reads an instant: a date-time followed by `Z`, an offset `±hh:mm` (basic `±hhmm`) or `±hh`; undefined for other text. */
export function readInstant(text: string): GesInstant | undefined {
    let end = text.length;
    let shift = 0;
    let extended: boolean | undefined;
    if (text.endsWith("Z")) end--;
    else {
        const sign = Math.max(text.lastIndexOf("+"), text.lastIndexOf("-"));
        const t = text.indexOf("T");
        const zone = t < 0 || sign <= t ? undefined : offset(text, sign, end);
        if (zone === undefined) return undefined;
        [shift, extended] = zone;
        end = sign;
    }
    const local = dateTime(text, 0, end);
    if (local === undefined || (extended !== undefined && extended !== local[1])) return undefined;
    const instant = local[0] - shift * 60_000;
    return isMillisecond(instant) ? new GesInstant(instant) : undefined;
}

/** Reads a date-time: a date `T` a time of day, both in the extended or both in the basic format; undefined for other text. */
export function readDateTime(text: string): GesDateTime | undefined {
    const value = dateTime(text, 0, text.length);
    return value === undefined ? undefined : new GesDateTime(value[0]);
}

/** Reads a date: `2026-12-16`, the week date `2026-W51-3`, the ordinal date `2026-350` or their basic forms; undefined otherwise. */
export function readDate(text: string): GesDate | undefined {
    const value = date(text, 0, text.length);
    return value === undefined ? undefined : new GesDate(value[0]);
}

/** Reads a time of day: `17:30`, `17:30:15`, `17:30:15.250` (or `,250`) or their basic forms; undefined otherwise. */
export function readTime(text: string): GesTime | undefined {
    const value = time(text, 0, text.length);
    return value === undefined ? undefined : new GesTime(value[0]);
}

/** Reads an ISO week: `2026-W21` or `2026W21`; undefined otherwise. */
export function readYearWeek(text: string): GesYearWeek | undefined {
    const year = text.length === 8 || text.length === 7 ? digits(text, 0, 4) : undefined;
    if (year === undefined) return undefined;
    let position = 4;
    if (text.length === 8 && text[position++] !== "-") return undefined;
    const week = text[position] === "W" ? digits(text, position + 1, 2) : undefined;
    const count = week === undefined ? undefined : weekOf(year, week);
    return count === undefined ? undefined : new GesYearWeek(count);
}

/** Reads a month of a year: `2026-05`; ISO 8601 has no basic form. Undefined otherwise. */
export function readYearMonth(text: string): GesYearMonth | undefined {
    return GesYearMonth.parse(text);
}

/**
 * Reads a Duration `[-]P[nY][nM][nW][nD][T[nH][nM][n[.f]S]]` with at least one part; only the seconds take a fraction of 1
 * to 3 digits. Each part lies within its bound. Undefined otherwise.
 */
export function readDuration(text: string): GesDuration | undefined {
    const match = /^(-?)P(?:(\d+)Y)?(?:(\d+)M)?(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)(?:[.,](\d{1,3}))?S)?)?$/.exec(text);
    // `P` alone and a `T` without a time part are no durations; no number has more than 18 digits.
    if (match === null || match.slice(2, 9).every((part) => part === undefined) || (text.includes("T") && match.slice(6, 9).every((part) => part === undefined))) return undefined;
    if (match.slice(2, 9).some((part) => part !== undefined && part.length > 18)) return undefined;
    const part = (index: number): number => Number(match[index] ?? 0);
    const months = part(2) * 12 + part(3);
    const days = part(4) * 7 + part(5);
    const milliseconds = part(6) * 3_600_000 + part(7) * 60_000 + part(8) * 1000 + Number((match[9] ?? "0").padEnd(3, "0"));
    if (months > durationBounds[0] || days > durationBounds[1] || milliseconds > durationBounds[2]) return undefined;
    const sign = match[1] === "-" ? -1 : 1;
    return new GesDuration(sign * months, sign * days, sign * milliseconds);
}

// A part of `from`: 0 when absent, else an integer.
function integral(value: unknown): number {
    if (value === undefined) return 0;
    if (typeof value !== "number" || !Number.isInteger(value)) throw new GesApiError(refused);
    return value;
}

/**
 * Makes the date of an object with `year`, `month` and `day`, such as a `Temporal.PlainDate`.
 * @throws {@link GesApiError} for parts that are no date of years 0001 to 9999.
 */
export function dateFrom(parts: { readonly year: number; readonly month: number; readonly day: number }): GesDate {
    return new GesDate(civilDay(integral(parts.year), integral(parts.month), integral(parts.day)) ?? NaN);
}

/**
 * Makes the time of an object with `hour`, `minute` and optional `second` and `millisecond`, such as a
 * `Temporal.PlainTime`.
 * @throws {@link GesApiError} for parts that are no time of day.
 */
export function timeFrom(parts: { readonly hour: number; readonly minute: number; readonly second?: number; readonly millisecond?: number }): GesTime {
    const [hour, minute, second, millisecond] = [integral(parts.hour), integral(parts.minute), integral(parts.second), integral(parts.millisecond)];
    const valid = hour >= 0 && hour < 24 && minute >= 0 && minute < 60 && second >= 0 && second < 60 && millisecond >= 0 && millisecond < 1000;
    return new GesTime(valid ? hour * 3_600_000 + minute * 60_000 + second * 1000 + millisecond : NaN);
}

/**
 * Makes the date-time of an object with `year`, `month`, `day` and optional `hour`, `minute`, `second` and
 * `millisecond`, such as a `Temporal.PlainDateTime`.
 * @throws {@link GesApiError} for parts that are no date and time of years 0001 to 9999.
 */
export function dateTimeFrom(parts: {
    readonly year: number;
    readonly month: number;
    readonly day: number;
    readonly hour?: number;
    readonly minute?: number;
    readonly second?: number;
    readonly millisecond?: number;
}): GesDateTime {
    return at(dateFrom(parts), timeFrom({ hour: integral(parts.hour), minute: integral(parts.minute), second: integral(parts.second), millisecond: integral(parts.millisecond) }));
}

/**
 * Makes the ISO week of an object with `weekYear` and `week`.
 * @throws {@link GesApiError} for a week that does not exist in years 0001 to 9999.
 */
export function yearWeekFrom(parts: { readonly weekYear: number; readonly week: number }): GesYearWeek {
    return new GesYearWeek(weekOf(integral(parts.weekYear), integral(parts.week)) ?? NaN);
}

/**
 * Makes the month of an object with `year` and `month`, such as a `Temporal.PlainYearMonth`.
 * @throws {@link GesApiError} unless the year is 1 to 9999 and the month 1 to 12.
 */
export function yearMonthFrom(parts: { readonly year: number; readonly month: number }): GesYearMonth {
    return new GesYearMonth(monthOf(integral(parts.year), integral(parts.month)) ?? NaN);
}

/**
 * Makes a Duration of an object with optional `years`, `months`, `weeks`, `days`, `hours`, `minutes`, `seconds` and
 * `milliseconds`, such as a `Temporal.Duration`: years count as 12 months, weeks as 7 days.
 * @throws {@link GesApiError} for parts that are no integers or give no Duration.
 */
export function durationFrom(parts: {
    readonly years?: number;
    readonly months?: number;
    readonly weeks?: number;
    readonly days?: number;
    readonly hours?: number;
    readonly minutes?: number;
    readonly seconds?: number;
    readonly milliseconds?: number;
}): GesDuration {
    return new GesDuration(
        integral(parts.years) * 12 + integral(parts.months),
        integral(parts.weeks) * 7 + integral(parts.days),
        integral(parts.hours) * 3_600_000 + integral(parts.minutes) * 60_000 + integral(parts.seconds) * 1000 + integral(parts.milliseconds),
    );
}

/** The ISO weekday of a date, 1 for Monday to 7 for Sunday. */
export function weekday(date: GesDate): number {
    return weekdayOf(date.dayCount);
}

/** The day of the year of a date, 1 to 366. */
export function dayOfYear(date: GesDate): number {
    return date.dayCount - daysFromCivil(date.year, 1, 1) + 1;
}

/** The ISO week that holds a date. */
export function yearWeekOf(date: GesDate): GesYearWeek {
    return new GesYearWeek(floorDiv(date.dayCount + 3, 7));
}

/** The ISO week-numbering year of a date or week, which differs from the calendar year around the turn of the year. */
export function weekYear(value: GesDate | GesYearWeek): number {
    return isoWeek(value instanceof GesDate ? value.dayCount : value.weekCount * 7 - 3)[0];
}

/** The ISO week of a date or week, 1 to 53. */
export function week(value: GesDate | GesYearWeek): number {
    return isoWeek(value instanceof GesDate ? value.dayCount : value.weekCount * 7 - 3)[1];
}

/** The number of days of a month, 28 to 31. */
export function days(month: GesYearMonth): number {
    return daysInMonth(month.year, month.month);
}

/** The first day of a week (its Monday) or of a month. */
export function start(value: GesYearWeek | GesYearMonth): GesDate {
    return new GesDate(value instanceof GesYearWeek ? value.weekCount * 7 - 3 : daysFromCivil(value.year, value.month, 1));
}

/** The last day of a week (its Sunday) or of a month. */
export function end(value: GesYearWeek | GesYearMonth): GesDate {
    return new GesDate(value instanceof GesYearWeek ? value.weekCount * 7 + 3 : daysFromCivil(value.year, value.month, daysInMonth(value.year, value.month)));
}

// A day moved by whole months, clamped to the end of the target month, or undefined when it leaves the range.
function addMonths(days: number, months: number): number | undefined {
    const [year, month, day] = civilFromDays(days);
    const target = (year - 1970) * 12 + month - 1 + months;
    if (target < minMonth || target > maxMonth) return undefined;
    const targetYear = floorDiv(target, 12) + 1970;
    const targetMonth = floorMod(target, 12) + 1;
    return daysFromCivil(targetYear, targetMonth, Math.min(day, daysInMonth(targetYear, targetMonth)));
}

// A date's days moved by months, then days, or undefined.
function moveDate(days: number, duration: GesDuration): number | undefined {
    const moved = duration.months === 0 ? days : addMonths(days, duration.months);
    return moved === undefined ? undefined : moved + duration.days;
}

function within<T>(make: (count: number) => T, count: number | undefined): T | undefined {
    try {
        return count === undefined ? undefined : make(count);
    } catch {
        return undefined;
    }
}

function durationOf(months: number, days: number, milliseconds: number): GesDuration | undefined {
    return isDuration(months, days, milliseconds) ? new GesDuration(months, days, milliseconds) : undefined;
}

/**
 * Adds a Duration (specs/Semantics/Time.md#arithmetic): to a Date only months and days, months first and clamped to the end
 * of the month; to a DateTime months, days, then milliseconds; to an Instant only milliseconds; to a Time only
 * milliseconds, wrapping around midnight; to a YearWeek only days that are whole weeks; to a YearMonth only months; and to
 * a Duration part by part. A Date and a Time add to a DateTime. Anything else, or a result outside its range, is undefined.
 */
export function add(value: GesDate, duration: GesDuration): GesDate | undefined;
export function add(value: GesDateTime, duration: GesDuration): GesDateTime | undefined;
export function add(value: GesInstant, duration: GesDuration): GesInstant | undefined;
export function add(value: GesTime, duration: GesDuration): GesTime | undefined;
export function add(value: GesYearWeek, duration: GesDuration): GesYearWeek | undefined;
export function add(value: GesYearMonth, duration: GesDuration): GesYearMonth | undefined;
export function add(value: GesDuration, duration: GesDuration): GesDuration | undefined;
export function add(value: GesDate, time: GesTime): GesDateTime;
export function add(value: GesTime, date: GesDate): GesDateTime;
export function add(value: GesTemporal, other: GesDuration | GesDate | GesTime): GesTemporal | undefined;
export function add(value: GesTemporal, other: GesDuration | GesDate | GesTime): GesTemporal | undefined {
    if (value instanceof GesDate && other instanceof GesTime) return at(value, other);
    if (value instanceof GesTime && other instanceof GesDate) return at(other, value);
    if (!(other instanceof GesDuration)) return undefined;
    const { months, days, milliseconds } = other;
    if (value instanceof GesDuration) return durationOf(value.months + months, value.days + days, value.milliseconds + milliseconds);
    if (value instanceof GesDate) return milliseconds !== 0 ? undefined : within((count) => new GesDate(count), moveDate(value.dayCount, other));
    if (value instanceof GesDateTime) {
        const day = floorDiv(value.millisecondCount, msPerDay);
        const moved = moveDate(day, other);
        return within((count) => new GesDateTime(count), moved === undefined ? undefined : moved * msPerDay + (value.millisecondCount - day * msPerDay) + milliseconds);
    }
    if (value instanceof GesInstant) return months !== 0 || days !== 0 ? undefined : within((count) => new GesInstant(count), value.epochMilliseconds + milliseconds);
    if (value instanceof GesTime) return months !== 0 || days !== 0 ? undefined : new GesTime(floorMod(value.millisecondOfDay + milliseconds, msPerDay));
    if (value instanceof GesYearWeek) return months !== 0 || milliseconds !== 0 || days % 7 !== 0 ? undefined : within((count) => new GesYearWeek(count), value.weekCount + days / 7);
    return days !== 0 || milliseconds !== 0 ? undefined : within((count) => new GesYearMonth(count), (value as GesYearMonth).monthCount + months);
}

/**
 * Subtracts a Duration, which adds its negation, so 2026-03-31 − P1M is 2026-02-28; or gives the Duration between two
 * values of one type: days between Dates, days and milliseconds of one sign between DateTimes, milliseconds between
 * Instants or Times (without wrapping), months between YearMonths and days, whole weeks, between YearWeeks. Anything else
 * is undefined.
 */
export function subtract(value: GesDate, other: GesDuration): GesDate | undefined;
export function subtract(value: GesDateTime, other: GesDuration): GesDateTime | undefined;
export function subtract(value: GesInstant, other: GesDuration): GesInstant | undefined;
export function subtract(value: GesTime, other: GesDuration): GesTime | undefined;
export function subtract(value: GesYearWeek, other: GesDuration): GesYearWeek | undefined;
export function subtract(value: GesYearMonth, other: GesDuration): GesYearMonth | undefined;
export function subtract(value: GesDuration, other: GesDuration): GesDuration | undefined;
export function subtract(value: GesDate, other: GesDate): GesDuration;
export function subtract(value: GesDateTime, other: GesDateTime): GesDuration;
export function subtract(value: GesInstant, other: GesInstant): GesDuration;
export function subtract(value: GesTime, other: GesTime): GesDuration;
export function subtract(value: GesYearWeek, other: GesYearWeek): GesDuration;
export function subtract(value: GesYearMonth, other: GesYearMonth): GesDuration;
export function subtract(value: GesTemporal, other: GesTemporal): GesTemporal | undefined;
export function subtract(value: GesTemporal, other: GesTemporal): GesTemporal | undefined {
    if (other instanceof GesDuration) return add(value, negate(other));
    if (value.constructor !== other.constructor) return undefined;
    const difference = countOf(value) - countOf(other);
    if (value instanceof GesDate) return new GesDuration(0, difference, 0);
    if (value instanceof GesYearWeek) return new GesDuration(0, difference * 7, 0);
    if (value instanceof GesYearMonth) return new GesDuration(difference, 0, 0);
    if (value instanceof GesDateTime) {
        const days = Math.trunc(difference / msPerDay);
        return new GesDuration(0, days, difference - days * msPerDay);
    }
    return new GesDuration(0, 0, difference);
}

/** Multiplies each part of a Duration by an integer; undefined when the factor is no integer or a part leaves its bound. */
export function multiply(duration: GesDuration, factor: number | bigint): GesDuration | undefined {
    const n = typeof factor === "bigint" ? Number(factor) : factor;
    if (!Number.isInteger(n) || (typeof factor === "bigint" && BigInt(n) !== factor)) return undefined;
    const scale = (part: number, bound: number): number | undefined => (part === 0 || n === 0 ? 0 : Math.abs(n) > bound / Math.abs(part) ? undefined : part * n);
    const months = scale(duration.months, durationBounds[0]);
    const days = scale(duration.days, durationBounds[1]);
    const milliseconds = scale(duration.milliseconds, durationBounds[2]);
    return months === undefined || days === undefined || milliseconds === undefined ? undefined : durationOf(months, days, milliseconds);
}

/** The Duration with every part negated. */
export function negate(duration: GesDuration): GesDuration {
    return new GesDuration(-duration.months, -duration.days, -duration.milliseconds);
}

/** The Duration with every part made non-negative. */
export function abs(duration: GesDuration): GesDuration {
    return new GesDuration(Math.abs(duration.months), Math.abs(duration.days), Math.abs(duration.milliseconds));
}

/** The DateTime of a date at a time of day. */
export function at(date: GesDate, time: GesTime): GesDateTime {
    return new GesDateTime(date.dayCount * msPerDay + time.millisecondOfDay);
}

/**
 * Compares two values of one type by their count: negative, zero or positive. Two Durations compare only when, taken
 * together, at most one of their parts is nonzero, so P1M and P30D do not. Undefined where they do not compare.
 */
export function compare(left: GesTemporal, right: GesTemporal): number | undefined {
    if (left.constructor !== right.constructor) return undefined;
    if (left instanceof GesDuration) {
        const other = right as GesDuration;
        const months = left.months !== 0 || other.months !== 0;
        const days = left.days !== 0 || other.days !== 0;
        const milliseconds = left.milliseconds !== 0 || other.milliseconds !== 0;
        if (Number(months) + Number(days) + Number(milliseconds) > 1) return undefined;
        return Math.sign(months ? left.months - other.months : days ? left.days - other.days : left.milliseconds - other.milliseconds);
    }
    return Math.sign(countOf(left) - countOf(right));
}

/** The smallest of values of one type that all compare; undefined for none or where two do not compare. */
export function min<T extends GesTemporal>(...values: readonly T[]): T | undefined {
    return extreme(values, -1);
}

/** The largest of values of one type that all compare; undefined for none or where two do not compare. */
export function max<T extends GesTemporal>(...values: readonly T[]): T | undefined {
    return extreme(values, 1);
}

/** A value limited to lie between a lower and an upper bound of its type; undefined where they do not compare or lower > upper. */
export function clamp<T extends GesTemporal>(value: T, lower: T, upper: T): T | undefined {
    const ordered = compare(lower, upper);
    const below = compare(value, lower);
    const above = compare(value, upper);
    if (ordered === undefined || ordered > 0 || below === undefined || above === undefined) return undefined;
    return below < 0 ? lower : above > 0 ? upper : value;
}

function extreme<T extends GesTemporal>(values: readonly T[], direction: number): T | undefined {
    let result = values[0];
    for (const value of values.slice(1)) {
        const order = compare(value, result!);
        if (order === undefined) return undefined;
        if (order * direction > 0) result = value;
    }
    return result;
}

// The order and numeric parts of date and time values in computed fields (specs/Schemas.md#computed-date-and-time), which the
// codec of the main entry point leaves to this one: a value orders by its count, and an exact Duration, the only one binding
// lets compare in order, by its milliseconds; a part is an Int64, a DateTime's of its date or time.
computedTime.t = (temporal, name) => {
    let value = temporal.o as GesTemporal;
    if (name === undefined) return value instanceof GesDuration ? value.milliseconds : countOf(value);
    if (value instanceof GesDateTime) value = name in GesTime.prototype ? value.time : value.date;
    const parts: Record<string, (value: never) => number> = { days, weekday, dayOfYear, week, weekYear };
    return BigInt(name in value ? (value as unknown as Record<string, number>)[name]! : parts[name]!(value as never));
};
