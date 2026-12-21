// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The TypeScript party of scripts/test-temporal-text-roundtrip.py: builds each value from its parts through the public
// constructors, writes its text and reads a text with every reader of @gameeventscript/runtime/time. The client has no
// literal parsing, so the response has no `parsed`, which the script compares only for C# and Swift.

import { readFileSync, writeFileSync } from "node:fs";
import { GesDate, GesDateTime, GesDuration, GesInstant, GesTime, GesValue } from "../../packages/runtime/src/index.js";
import {
    readDate,
    readDateTime,
    readDuration,
    readInstant,
    readTime,
    readYearMonth,
    readYearWeek,
    timeFrom,
    yearMonthFrom,
    yearWeekFrom,
} from "../../packages/runtime/src/time.js";

interface Parts {
    readonly type: string;
    readonly epoch?: number;
    readonly day?: number;
    readonly hour?: number;
    readonly minute?: number;
    readonly second?: number;
    readonly millisecond?: number;
    readonly weekYear?: number;
    readonly week?: number;
    readonly year?: number;
    readonly month?: number;
    readonly months?: number;
    readonly days?: number;
    readonly milliseconds?: number;
}

interface Request {
    readonly value?: Parts | null;
    readonly text?: string;
}

const readers: readonly [string, (text: string) => GesValue | undefined][] = [
    ["Instant", (text) => wrap(readInstant(text), GesValue.instant)],
    ["DateTime", (text) => wrap(readDateTime(text), GesValue.dateTime)],
    ["Date", (text) => wrap(readDate(text), GesValue.date)],
    ["Time", (text) => wrap(readTime(text), GesValue.time)],
    ["YearWeek", (text) => wrap(readYearWeek(text), GesValue.yearWeek)],
    ["YearMonth", (text) => wrap(readYearMonth(text), GesValue.yearMonth)],
    ["Duration", (text) => wrap(readDuration(text), GesValue.duration)],
];

function wrap<T>(value: T | undefined, make: (value: T) => GesValue): GesValue | undefined {
    return value === undefined ? undefined : make(value);
}

function required(value: number | undefined): number {
    if (value === undefined) throw new Error("Missing temporal part.");
    return value;
}

function time(parts: Parts): GesTime {
    return timeFrom({ hour: required(parts.hour), minute: required(parts.minute), second: required(parts.second), millisecond: required(parts.millisecond) });
}

function value(parts: Parts): GesValue {
    switch (parts.type) {
        case "Instant":
            return GesValue.instant(new GesInstant(required(parts.epoch)));
        case "DateTime":
            return GesValue.dateTime(new GesDateTime(new GesDate(required(parts.day)).dayCount * 86_400_000 + time(parts).millisecondOfDay));
        case "Date":
            return GesValue.date(new GesDate(required(parts.day)));
        case "Time":
            return GesValue.time(time(parts));
        case "YearWeek":
            return GesValue.yearWeek(yearWeekFrom({ weekYear: required(parts.weekYear), week: required(parts.week) }));
        case "YearMonth":
            return GesValue.yearMonth(yearMonthFrom({ year: required(parts.year), month: required(parts.month) }));
        case "Duration":
            return GesValue.duration(new GesDuration(required(parts.months), required(parts.days), required(parts.milliseconds)));
    }
    throw new Error("Unknown temporal input type.");
}

// `Type:count`, a Duration `Duration:months:days:milliseconds`, from the public accessors.
function describe(value: GesValue | undefined): string {
    if (value === undefined || value.isNothing) return "nothing";
    if (value.instantValue) return "Instant:" + value.instantValue.epochMilliseconds;
    if (value.dateTimeValue) return "DateTime:" + value.dateTimeValue.millisecondCount;
    if (value.dateValue) return "Date:" + value.dateValue.dayCount;
    if (value.timeValue) return "Time:" + value.timeValue.millisecondOfDay;
    if (value.yearWeekValue) return "YearWeek:" + value.yearWeekValue.weekCount;
    if (value.yearMonthValue) return "YearMonth:" + value.yearMonthValue.monthCount;
    const duration = value.durationValue;
    if (duration) return "Duration:" + duration.months + ":" + duration.days + ":" + duration.milliseconds;
    return "other:" + value.valueKind;
}

/** Answers the requests of `--temporal-text <input> <output>`. */
export function temporalText(input: string, output: string): void {
    const requests = JSON.parse(readFileSync(input, "utf8")) as Request[];
    const responses = requests.map((request) => {
        const made = request.value ? value(request.value) : GesValue.nothing;
        const text = request.text ?? "";
        const iso = made.isNothing ? null : String(made.instantValue ?? made.dateTimeValue ?? made.dateValue ?? made.timeValue ?? made.yearWeekValue ?? made.yearMonthValue ?? made.durationValue);
        return { source: describe(made), iso, formatted: made.toText(), reads: Object.fromEntries(readers.map(([name, read]) => [name, describe(read(text))])) };
    });
    writeFileSync(output, JSON.stringify(responses));
}
