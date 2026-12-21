// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/temporal.gess: date and time values of every type and Duration
/// forms and ranges, which generated code holds as `GesDate` and the other runtime types and writes as integers with a range.
/// The bytes are those of the C# test `GesTemporalGeneratedCodeTests` and the TypeScript model test.
final class GeneratedTemporalTests: XCTestCase {
    private static let bytes: [UInt8] = Array(
        hex: "5d01b42e1da0531064898e40b49390253ada3903ef2598baeedcdb7f1b4ab9be47008ab97796baf0dc9b0a951643a5a5cf372d727d8f68545a00"
    )

    private static let document =
        ":Schema(:Plan)\ndue: '2026-12-16'\ncreatedAt: '2026-12-16T09:00Z'\nlocal: '20261216T1030'\nweek: '2026-W51'\n"
        + "span: 'P1Y2M3DT4H'\nestimate: 'PT36H'\nrepeat: 'P1W'\nholidays: ['2026-12-24', '2026-W52-5']\nbreaks: ['PT15M']\nuntil: '2027-01-01'\n"

    func testAPlanPassesFromADocumentOverTheWireIntoTheModel() throws {
        let plan = try TemporalModel.Plan(document: Self.document)
        XCTAssertEqual(plan.due, GesDate("2026-12-16"))
        XCTAssertEqual(plan.remindAt, GesTime("17:00"))
        XCTAssertEqual(plan.month, GesYearMonth("2026-05"))
        XCTAssertEqual(plan.local, GesDateTime("2026-12-16T10:30"))
        XCTAssertEqual(plan.repeat, try GesDuration(months: 0, days: 7, milliseconds: 0))
        XCTAssertEqual(plan.holidays[1], GesDate("2026-12-25"))
        XCTAssertEqual(plan.until, .date(GesDate("2027-01-01")!))
        XCTAssertEqual(try TemporalModel.Plan(document: plan.document()), plan)

        let wire = TemporalWire.Plan()
        wire.read(model: plan)
        XCTAssertEqual(try wire.encoded(), Self.bytes)
        let read = TemporalWire.Plan()
        _ = try read.read(from: Self.bytes)
        XCTAssertEqual(read.toModel(), plan)
        XCTAssertEqual(read.estimate, GesDuration("PT36H"))

        let value = try read.toGesValue()
        XCTAssertEqual(value.asMap?.get("due"), .date(GesDate("2026-12-16")!))
        XCTAssertEqual(value.asMap?.get("span"), .duration(try GesDuration(months: 14, days: 3, milliseconds: 4 * 3_600_000)))
        XCTAssertEqual(try TemporalModel.Plan(gesValue: value), plan)
        XCTAssertEqual(try TemporalModel.Plan(gesValue: plan.toGesValue()), plan)
    }

    func testComputedFieldsReadPartsAndCompareValues() throws {
        let plan = try TemporalModel.Plan(document: Self.document)
        let wire = TemporalWire.Plan()
        wire.read(model: plan)
        XCTAssertEqual([plan.dueYear, plan.dueWeek, plan.monthDays, plan.longBreaks, plan.repeatDays], [2026, 202651, 31, 0, 7])
        XCTAssertEqual([wire.dueYear, wire.dueWeek, wire.monthDays, wire.longBreaks, wire.repeatDays], [2026, 202651, 31, 0, 7])
        XCTAssertEqual(plan.localHour, 10)
        XCTAssertEqual(wire.localHour, 10)
        XCTAssertFalse(plan.onHoliday || plan.planned || wire.onHoliday || wire.planned)

        // Without the optional fields, an absent hour is absent and a Duration falls back to the span's days.
        let other = try TemporalModel.Plan(
            document: ":Schema(:Plan)\ndue: '2026-12-24'\ncreatedAt: '2026-12-16T09:00Z'\nweek: '2026-W51'\nspan: 'PT36H'\n"
                + "estimate: 'PT1H'\nholidays: ['2026-12-24']\nbreaks: ['PT2H', 'PT30M']\nuntil: '2027-01-01'\n"
        )
        XCTAssertNil(other.localHour)
        XCTAssertTrue(other.onHoliday)
        XCTAssertEqual(other.longBreaks, 1)
        XCTAssertFalse(other.planned)
        XCTAssertEqual(other.repeatDays, 0)
        let fields = other.toGesValue().asMap
        XCTAssertEqual(fields?.get("localHour")?.isNothing, true)
        XCTAssertEqual(fields?.get("onHoliday"), .boolean(true))
    }

    func testAValueOutsideItsFieldIsRefused() throws {
        let plan = try TemporalModel.Plan(document: Self.document)
        let wire = TemporalWire.Plan()
        wire.read(model: plan)
        wire.due = GesDate("2031-01-01")!
        XCTAssertThrowsError(try wire.encoded()) { error in XCTAssertEqual((error as? GesWireError)?.code, GesWireError.outOfRange) }
        wire.read(model: plan)
        wire.estimate = try GesDuration(months: 0, days: 1, milliseconds: 0)
        XCTAssertThrowsError(try wire.encoded()) { error in XCTAssertEqual((error as? GesWireError)?.code, GesWireError.outOfRange) }
        wire.read(model: plan)
        wire.estimate = GesDuration("PT41H")!
        XCTAssertThrowsError(try wire.encoded()) { error in XCTAssertEqual((error as? GesWireError)?.path, "estimate.milliseconds") }
    }

    func testDeltasCarryTheChangedPartsOfADuration() throws {
        let baseline = TemporalWire.Plan()
        baseline.read(model: try TemporalModel.Plan(document: Self.document))
        let changed = TemporalWire.Plan()
        changed.copy(from: baseline)
        changed.span = try GesDuration(months: 14, days: 5, milliseconds: 4 * 3_600_000)
        changed.week = GesYearWeek("2026-W52")!
        let delta = try changed.deltaEncoded(against: baseline)
        let read = TemporalWire.Plan()
        read.copy(from: baseline)
        _ = try read.readDelta(from: delta, against: baseline)
        XCTAssertTrue(try read.wireEquals(changed))
        XCTAssertEqual(read.span, try GesDuration(months: 14, days: 5, milliseconds: 4 * 3_600_000))
    }
}

extension Array where Element == UInt8 {
    fileprivate init(hex: String) {
        let digits = Array(hex.utf8)
        self = stride(from: 0, to: digits.count, by: 2).map { UInt8(String(decoding: digits[$0..<$0 + 2], as: UTF8.self), radix: 16)! }
    }
}
