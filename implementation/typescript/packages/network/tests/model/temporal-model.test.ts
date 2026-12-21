// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Date and time values in generated code: `ges schema generate --model temporal` and `--wire temporal` with
// `--language typescript` for SchemaGeneration/temporal.gess. A wire record reads the bytes the C# and Swift tests write,
// refuses values outside their fields and sends the changed parts of a Duration in a delta; the model converts to GES values
// and value JSON. test-typescript.sh type-checks this file with the model tsconfig, bundles it and runs it.

import assert from "node:assert/strict";
import test from "node:test";
import { GesDate, GesDuration, GesInstant, GesTime, GesValue, GesWireError, GesYearWeek } from "@gameeventscript/runtime";
import { dateFrom, dateTimeFrom, durationFrom, yearMonthFrom, yearWeekFrom } from "@gameeventscript/runtime/time";
import { Plan as Model, Plan_UntilAlternative } from "../../../../Generated/TemporalModel.js";
import { Plan as Wire } from "../../../../Generated/TemporalWire.js";

// GesTemporalGeneratedCodeTests.Bytes of the C# tests.
const hex = "5d01b42e1da0531064898e40b49390253ada3903ef2598baeedcdb7f1b4ab9be47008ab97796baf0dc9b0a951643a5a5cf372d727d8f68545a00";
const bytes = Uint8Array.from(hex.match(/../g)!.map((pair) => parseInt(pair, 16)));

function model(): Model {
    return new Model({
        due: GesDate.parse("2026-12-16")!,
        createdAt: GesInstant.parse("2026-12-16T09:00Z")!,
        local: dateTimeFrom({ year: 2026, month: 12, day: 16, hour: 10, minute: 30 }),
        week: yearWeekFrom({ weekYear: 2026, week: 51 }),
        span: durationFrom({ years: 1, months: 2, days: 3, hours: 4 }),
        estimate: GesDuration.parse("PT36H")!,
        repeat: durationFrom({ weeks: 1 }),
        holidays: [GesDate.parse("2026-12-24")!, dateFrom({ year: 2026, month: 12, day: 25 })],
        breaks: [durationFrom({ minutes: 15 })],
        until: Plan_UntilAlternative.date(GesDate.parse("2027-01-01")!),
    });
}

test("a plan reads the bytes of the other ports and writes them again", () => {
    const wire = new Wire();
    wire.read(bytes);
    assert.equal(wire.due.toString(), "2026-12-16");
    assert.equal(wire.remindAt.toString(), "17:00");
    assert.equal(wire.month.toString(), "2026-05");
    assert.equal(wire.span.toString(), "P1Y2M3DT4H");
    assert.equal(wire.repeat?.toString(), "P7D");
    assert.deepEqual(wire.holidays.map(String), ["2026-12-24", "2026-12-25"]);
    assert.deepEqual([wire.until, wire.untilDate.toString()], ["date", "2027-01-01"]);
    assert.deepEqual(wire.encoded(), bytes);
});

test("a model converts to GES values and value JSON", () => {
    const plan = model();
    assert.ok(plan.remindAt.equals(new GesTime(17 * 3_600_000)));
    assert.ok(plan.month.equals(yearMonthFrom({ year: 2026, month: 5 })));
    const fields = plan.toGesValue().asMap!;
    assert.ok(fields.get("due")!.equals(GesValue.date(GesDate.parse("2026-12-16")!)));
    assert.equal(fields.get("span")!.durationValue!.months, 14);
    assert.ok(Model.fromJson(plan.toJson()).equals(plan));
    assert.ok(plan.toJson().includes('{"type":"Date","value":"2026-12-16"}'));
    assert.throws(() => Model.fromGesValue(GesValue.record("Plan", [["due", GesValue.text("2026-12-16")]])), (error: unknown) => error instanceof GesWireError && error.code === GesWireError.typeMismatch);
});

test("computed fields read parts and compare values", () => {
    const plan = model();
    const wire = new Wire();
    wire.read(bytes);
    for (const record of [plan, wire]) {
        assert.deepEqual([record.dueYear, record.dueWeek, record.monthDays, record.localHour, record.longBreaks, record.repeatDays], [2026, 202651, 31, 10, 0, 7]);
        assert.deepEqual([record.onHoliday, record.planned], [false, false]);
    }
    // Without the optional fields, an absent hour is absent and a Duration falls back to the span's days.
    const other = new Model({
        due: GesDate.parse("2026-12-24")!,
        createdAt: GesInstant.parse("2026-12-16T09:00Z")!,
        week: yearWeekFrom({ weekYear: 2026, week: 51 }),
        span: GesDuration.parse("PT36H")!,
        estimate: GesDuration.parse("PT1H")!,
        holidays: [GesDate.parse("2026-12-24")!],
        breaks: [GesDuration.parse("PT2H")!, GesDuration.parse("PT30M")!],
        until: Plan_UntilAlternative.date(GesDate.parse("2027-01-01")!),
    });
    assert.deepEqual([other.localHour, other.onHoliday, other.longBreaks, other.planned, other.repeatDays], [undefined, true, 1, false, 0]);
    const fields = other.toGesValue().asMap!;
    assert.ok(fields.get("localHour")!.isNothing);
    assert.ok(fields.get("onHoliday")!.equals(GesValue.boolean(true)));
});

test("a value outside its field is refused", () => {
    const wire = new Wire();
    wire.read(bytes);
    wire.due = GesDate.parse("2031-01-01")!;
    assert.throws(() => wire.encoded(), (error: unknown) => error instanceof GesWireError && error.code === GesWireError.outOfRange && error.path === "due");
    wire.read(bytes);
    wire.estimate = new GesDuration(0, 1, 0);
    assert.throws(() => wire.encoded(), (error: unknown) => error instanceof GesWireError && error.code === GesWireError.outOfRange && error.path === "estimate");
    wire.read(bytes);
    wire.estimate = GesDuration.parse("PT41H")!;
    assert.throws(() => wire.encoded(), (error: unknown) => error instanceof GesWireError && error.path === "estimate.milliseconds");
});

test("a delta carries the changed parts of a Duration", () => {
    const baseline = new Wire();
    baseline.read(bytes);
    const changed = new Wire();
    changed.copyFrom(baseline);
    changed.span = new GesDuration(14, 5, 4 * 3_600_000);
    changed.week = GesYearWeek.parse("2026-W52")!;
    const read = new Wire();
    read.copyFrom(baseline);
    read.readDelta(changed.deltaEncoded(baseline), baseline);
    assert.ok(read.wireEquals(changed));
    assert.equal(read.span.toString(), "P1Y2M5DT4H");
});
