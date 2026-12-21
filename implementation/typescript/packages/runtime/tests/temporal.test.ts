// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The date and time values of the client (specs/Semantics/Time.md): the core classes with their canonical text, parts and
// value JSON, and the entry point @gameeventscript/runtime/time with the full reader and the arithmetic. The shared corpus
// checks the schema values and JSON forms too (capability temporal).

import assert from "node:assert/strict";
import test from "node:test";
import { GesApiError, GesBytecodeTypeKind, GesDate, GesDateTime, GesDuration, GesInstant, GesMessageFormatError, GesTime, GesValue, GesYearMonth, GesYearWeek } from "../src/index.js";
import {
    abs,
    add,
    at,
    clamp,
    compare,
    dateFrom,
    dateTimeFrom,
    dayOfYear,
    durationFrom,
    end,
    max,
    min,
    multiply,
    negate,
    readDate,
    readDateTime,
    readDuration,
    readInstant,
    readTime,
    readYearMonth,
    readYearWeek,
    start,
    subtract,
    timeFrom,
    week,
    weekYear,
    weekday,
    yearMonthFrom,
    yearWeekFrom,
    yearWeekOf,
} from "../src/time.js";

test("the canonical text reads and writes every type", () => {
    const texts: [(text: string) => { toString(): string } | undefined, string][] = [
        [GesInstant.parse, "2026-12-16T09:00Z"],
        [GesInstant.parse, "0001-01-01T00:00Z"],
        [GesInstant.parse, "9999-12-31T23:59:59.999Z"],
        [GesDateTime.parse, "2026-12-16T10:30:15.250"],
        [GesDate.parse, "2024-02-29"],
        [GesTime.parse, "17:00"],
        [GesTime.parse, "17:00:01"],
        [GesYearWeek.parse, "2020-W53"],
        [GesYearMonth.parse, "0001-01"],
        [GesDuration.parse, "PT0S"],
        [GesDuration.parse, "-P1Y2M3DT4H5M6.7S"],
        [GesDuration.parse, "P3652058D"],
    ];
    for (const [parse, text] of texts) assert.equal(parse(text)?.toString(), text, text);
});

test("the core refuses every other text, which the full reader of the time entry point takes", () => {
    const forms: [(text: string) => unknown, (text: string) => { toString(): string } | undefined, string, string][] = [
        [GesDate.parse, readDate, "20261216", "2026-12-16"],
        [GesDate.parse, readDate, "2026-W51-3", "2026-12-16"],
        [GesDate.parse, readDate, "2026W513", "2026-12-16"],
        [GesDate.parse, readDate, "2026-350", "2026-12-16"],
        [GesDate.parse, readDate, "2026350", "2026-12-16"],
        [GesTime.parse, readTime, "1700", "17:00"],
        [GesTime.parse, readTime, "17:00:00", "17:00"],
        [GesTime.parse, readTime, "17:00:15,5", "17:00:15.500"],
        [GesDateTime.parse, readDateTime, "20261216T103015.25", "2026-12-16T10:30:15.250"],
        [GesInstant.parse, readInstant, "2026-12-16T10:00+01:00", "2026-12-16T09:00Z"],
        [GesInstant.parse, readInstant, "20261216T0500-04", "2026-12-16T09:00Z"],
        [GesInstant.parse, readInstant, "20261216T0530-0330", "2026-12-16T09:00Z"],
        [GesYearWeek.parse, readYearWeek, "2026W51", "2026-W51"],
        [GesDuration.parse, readDuration, "P2W", "P14D"],
        [GesDuration.parse, readDuration, "P12M", "P1Y"],
        [GesDuration.parse, readDuration, "PT90M", "PT1H30M"],
        [GesDuration.parse, readDuration, "PT0.50S", "PT0.5S"],
    ];
    for (const [core, full, text, canonical] of forms) {
        assert.equal(core(text), undefined, text);
        assert.equal(full(text)?.toString(), canonical, text);
    }
    assert.equal(readYearMonth("2026-05")?.toString(), "2026-05");
});

test("neither reader takes text outside the forms or the range", () => {
    const refused: [(text: string) => unknown, string][] = [
        [readDate, "2026-02-29"],
        [readDate, "0000-12-31"],
        [readDate, "2026-1216"],
        [readDate, "2020-W54-1"],
        [readDate, "2025-W53-1"],
        [readDate, "9999-W52-6"],
        [readTime, "24:00"],
        [readTime, "17:60"],
        [readTime, "17:00:00.1234"],
        [readTime, "17:0000"],
        [readDateTime, "2026-12-16T1030"],
        [readInstant, "2026-12-16T09:00"],
        [readInstant, "2026-12-16T09:00-00:00"],
        [readInstant, "2026-12-16T09:00+0100"],
        [readInstant, "0001-01-01T00:30+01:00"],
        [readYearMonth, "202605"],
        [readYearWeek, "2026-W00"],
        [readDuration, "P"],
        [readDuration, "PT"],
        [readDuration, "P1DT"],
        [readDuration, "P1D2M"],
        [readDuration, "P1.5D"],
        [readDuration, "P3652059D"],
        [readDuration, "P-1D"],
        [GesTime.parse, "7:00"],
        [GesDuration.parse, "PT0.500S"],
    ];
    for (const [read, text] of refused) assert.equal(read(text), undefined, text);
});

test("constructors and the from functions check their parts", () => {
    assert.equal(new GesDate().toString(), "1970-01-01");
    assert.equal(new GesDuration().toString(), "PT0S");
    assert.equal(dateFrom({ year: 2026, month: 12, day: 16 }).dayCount, 20803);
    assert.equal(timeFrom({ hour: 9, minute: 5, second: 3, millisecond: 7 }).toString(), "09:05:03.007");
    assert.equal(durationFrom({ years: 1, weeks: 2, seconds: 1, milliseconds: 500 }).toString(), "P1Y14DT1.5S");
    for (const make of [
        () => new GesDate(2_932_897),
        () => new GesDate(1.5),
        () => new GesTime(86_400_000),
        () => new GesYearWeek(418_986),
        () => new GesYearMonth(-23_629),
        () => new GesInstant(253_402_300_800_000),
        () => new GesDuration(1, -1, 0),
        () => new GesDuration(119_988, 0, 0),
        () => dateFrom({ year: 2026, month: 2, day: 29 }),
        () => yearWeekFrom({ weekYear: 2025, week: 53 }),
        () => timeFrom({ hour: 24, minute: 0 }),
    ])
        assert.throws(make, GesApiError);
});

test("the parts follow the calendar", () => {
    const date = GesDate.parse("2027-01-01")!;
    assert.deepEqual([date.year, date.month, date.day, weekday(date), dayOfYear(date), week(date), weekYear(date), yearWeekOf(date).toString()], [2027, 1, 1, 5, 1, 53, 2026, "2026-W53"]);
    const last = GesYearWeek.parse("2026-W53")!;
    assert.deepEqual([start(last).toString(), end(last).toString(), weekYear(last), week(last)], ["2026-12-28", "2027-01-03", 2026, 53]);
    const february = GesYearMonth.parse("2024-02")!;
    assert.deepEqual([start(february).toString(), end(february).toString()], ["2024-02-01", "2024-02-29"]);
    assert.equal(dateTimeFrom({ year: 2026, month: 12, day: 16, hour: 10, minute: 30 }).toString(), "2026-12-16T10:30");
    assert.equal(yearMonthFrom({ year: 2026, month: 5 }).toString(), "2026-05");
    const local = GesDateTime.parse("1969-12-31T23:59:59.999")!;
    assert.deepEqual([local.date.toString(), local.time.toString()], ["1969-12-31", "23:59:59.999"]);
    const time = GesTime.parse("17:30:15.250")!;
    assert.deepEqual([time.hour, time.minute, time.second, time.millisecond], [17, 30, 15, 250]);
    const month = GesYearMonth.parse("1969-12")!;
    assert.deepEqual([month.monthCount, month.year, month.month], [-1, 1969, 12]);
    assert.ok(GesDuration.parse("PT1H")!.isExact && GesDuration.parse("P1M")!.isCalendar && !GesDuration.parse("P1DT1H")!.isExact);
});

test("values compare, hash and convert to GES values and JSON", () => {
    assert.ok(GesDate.parse("2026-12-16")!.equals(dateFrom({ year: 2026, month: 12, day: 16 })));
    assert.ok(!GesDuration.parse("P1D")!.equals(GesDuration.parse("PT24H")));
    assert.equal(GesDate.parse("2026-12-16")!.compareTo(GesDate.parse("2026-12-17")!), -1);
    const value = GesValue.date(GesDate.parse("2026-12-16")!);
    assert.equal(value.valueKind, GesBytecodeTypeKind.date);
    assert.equal(value.toText(), ':Date("2026-12-16")');
    assert.equal(value.dateValue?.dayCount, 20803);
    assert.equal(value.timeValue, undefined);
    assert.ok(value.equals(GesValue.date(new GesDate(20803))));
    assert.equal(value.hashCode(), GesValue.date(new GesDate(20803)).hashCode());
    assert.ok(!value.equals(GesValue.yearWeek(new GesYearWeek(0))));
    const values = [
        GesValue.instant(GesInstant.parse("2026-12-16T09:00Z")!),
        GesValue.dateTime(GesDateTime.parse("2026-12-16T10:30")!),
        value,
        GesValue.time(GesTime.parse("17:00")!),
        GesValue.yearWeek(GesYearWeek.parse("2026-W51")!),
        GesValue.yearMonth(GesYearMonth.parse("2026-05")!),
        GesValue.duration(GesDuration.parse("-P1DT2H")!),
    ];
    const json = GesValue.list(values).toJson();
    assert.ok(json.includes('{"type":"Duration","value":"-P1DT2H"}') && json.includes('{"type":"Instant","value":"2026-12-16T09:00Z"}'));
    assert.ok(GesValue.fromJson(json).equals(GesValue.list(values)));
    assert.equal(JSON.stringify({ due: GesDate.parse("2026-12-16") }), '{"due":"2026-12-16"}');
    for (const text of ['{"type":"Date","value":"20261216"}', '{"type":"Time","value":"17:00:00"}', '{"type":"Duration","value":"P2W"}', '{"type":"Date","value":3}', '{"type":"Date"}'])
        assert.throws(() => GesValue.fromJson('{"version":1,"value":' + text + "}"), (error: unknown) => error instanceof GesMessageFormatError && error.code === "message.invalidValue", text);
});

test("the arithmetic follows the rules of the virtual machine", () => {
    const date = (text: string) => GesDate.parse(text)!;
    const duration = (text: string) => GesDuration.parse(text)!;
    assert.equal(add(date("2026-01-31"), duration("P1M"))?.toString(), "2026-02-28");
    assert.equal(subtract(date("2026-03-31"), duration("P1M"))?.toString(), "2026-02-28");
    assert.equal(add(date("2026-01-31"), duration("P1M1D"))?.toString(), "2026-03-01");
    assert.equal(add(date("2026-01-31"), duration("PT1H")), undefined);
    assert.equal(add(date("9999-12-31"), duration("P1D")), undefined);
    assert.equal(add(GesDateTime.parse("2026-01-31T23:00")!, duration("P1MT2H"))?.toString(), "2026-03-01T01:00");
    assert.equal(add(GesInstant.parse("2026-12-16T09:00Z")!, duration("PT36H"))?.toString(), "2026-12-17T21:00Z");
    assert.equal(add(GesInstant.parse("2026-12-16T09:00Z")!, duration("P1D")), undefined);
    assert.equal(add(GesTime.parse("23:00")!, duration("PT2H"))?.toString(), "01:00");
    assert.equal(subtract(GesTime.parse("01:00")!, duration("PT2H"))?.toString(), "23:00");
    assert.equal(add(GesYearWeek.parse("2026-W52")!, duration("P14D"))?.toString(), "2027-W01");
    assert.equal(add(GesYearWeek.parse("2026-W52")!, duration("P1D")), undefined);
    assert.equal(add(GesYearMonth.parse("2026-12")!, duration("P1M"))?.toString(), "2027-01");
    assert.equal(add(date("2026-12-16"), GesTime.parse("17:00")!).toString(), "2026-12-16T17:00");
    assert.equal(add(GesTime.parse("17:00")!, date("2026-12-16")).toString(), "2026-12-16T17:00");
    assert.equal(at(date("2026-12-16"), GesTime.parse("17:00")!).toString(), "2026-12-16T17:00");
    assert.equal(subtract(date("2026-12-16"), date("2026-12-01")).toString(), "P15D");
    assert.equal(subtract(GesDateTime.parse("2026-12-15T22:00")!, GesDateTime.parse("2026-12-16T23:00")!).toString(), "-P1DT1H");
    assert.equal(subtract(GesTime.parse("01:00")!, GesTime.parse("23:00")!).toString(), "-PT22H");
    assert.equal(subtract(GesYearMonth.parse("2027-02")!, GesYearMonth.parse("2026-12")!).toString(), "P2M");
    assert.equal(subtract(GesYearWeek.parse("2027-W01")!, GesYearWeek.parse("2026-W52")!).toString(), "P14D");
    assert.equal(subtract(date("2026-12-16"), GesTime.parse("17:00")!), undefined);
    assert.equal(add(duration("P1M"), duration("P1D"))?.toString(), "P1M1D");
    assert.equal(add(duration("P1M"), duration("-P1D")), undefined);
    assert.equal(subtract(duration("PT2H"), duration("PT3H"))?.toString(), "-PT1H");
    assert.equal(multiply(duration("P1M2D"), 3)?.toString(), "P3M6D");
    assert.equal(multiply(duration("P1D"), -2n)?.toString(), "-P2D");
    assert.equal(multiply(duration("P1D"), 1.5), undefined);
    assert.equal(multiply(duration("P3652058D"), 2), undefined);
    assert.equal(negate(duration("P1D")).toString(), "-P1D");
    assert.equal(abs(duration("-PT1S")).toString(), "PT1S");
});

test("values compare by count and Durations only by one part", () => {
    const duration = (text: string) => GesDuration.parse(text)!;
    assert.equal(compare(GesDate.parse("2026-12-16")!, GesDate.parse("2026-12-01")!), 1);
    assert.equal(compare(GesDate.parse("2026-12-16")!, GesTime.parse("17:00")!), undefined);
    assert.equal(compare(duration("P1M"), duration("P2M")), -1);
    assert.equal(compare(duration("PT0S"), duration("P30D")), -1);
    assert.equal(compare(duration("P1M"), duration("P30D")), undefined);
    assert.equal(min(duration("PT2H"), duration("PT1H"), duration("PT3H"))?.toString(), "PT1H");
    assert.equal(max(GesTime.parse("09:00")!, GesTime.parse("17:00")!)?.toString(), "17:00");
    assert.equal(max(duration("P1M"), duration("P1D")), undefined);
    assert.equal(min(), undefined);
    assert.equal(clamp(GesTime.parse("08:00")!, GesTime.parse("09:00")!, GesTime.parse("17:00")!)?.toString(), "09:00");
    assert.equal(clamp(GesTime.parse("12:00")!, GesTime.parse("09:00")!, GesTime.parse("17:00")!)?.toString(), "12:00");
    assert.equal(clamp(GesTime.parse("12:00")!, GesTime.parse("17:00")!, GesTime.parse("09:00")!), undefined);
});
