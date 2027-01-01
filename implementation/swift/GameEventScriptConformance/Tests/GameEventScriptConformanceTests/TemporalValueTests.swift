// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// The Swift value types of the date and time values: their errors, Codable form and the GesValue factories, which the
/// value-based corpus cannot observe.
final class TemporalValueTests: XCTestCase {
    func testDayNumbersCountFromTheFirstDay() throws {
        for (text, dayNumber) in [("0001-01-01", 0), ("1969-12-31", 719_161), ("1970-01-01", 719_162), ("2024-02-29", 738_944), ("9999-12-31", 3_652_058)] {
            let date = try XCTUnwrap(GesDate(text))
            XCTAssertEqual(dayNumber, date.dayNumber)
            XCTAssertEqual(date, try GesDate(dayNumber: dayNumber))
            XCTAssertEqual(text, date.description)
        }
        XCTAssertThrowsError(try GesDate(dayNumber: -1))
        XCTAssertThrowsError(try GesDate(year: 2026, month: 2, day: 29))
        XCTAssertThrowsError(try GesDuration(months: 1, days: -1, milliseconds: 0))
        XCTAssertThrowsError(try GesDuration(months: .min, days: 0, milliseconds: 0))
        XCTAssertThrowsError(try GesDuration(months: 0, days: .min, milliseconds: 0))
        XCTAssertThrowsError(try GesDuration(months: 0, days: 0, milliseconds: .min))
        XCTAssertThrowsError(try GesTime(hour: 24, minute: 0))
        XCTAssertThrowsError(try GesYearWeek(weekYear: 2025, week: 53))
    }

    func testDurationsCompareOnlyWithOneNonzeroPart() throws {
        let month = try XCTUnwrap(GesDuration("P1M"))
        XCTAssertEqual(-1, month.compare(try XCTUnwrap(GesDuration("P2M"))))
        XCTAssertNil(month.compare(try XCTUnwrap(GesDuration("P30D"))))
        XCTAssertEqual(1, month.compare(try GesDuration(months: 0, days: 0, milliseconds: 0)))
        XCTAssertNotEqual(GesDuration("P1D"), GesDuration("PT24H"))
        XCTAssertEqual(GesDuration("P1Y"), GesDuration("P12M"))
        XCTAssertTrue(try XCTUnwrap(GesDuration("PT1H")).isExact)
        XCTAssertTrue(try XCTUnwrap(GesDuration("P1D")).isCalendar)
    }

    func testValuesRoundTripTheirTypes() throws {
        let instant = try XCTUnwrap(GesInstant("2026-12-16T10:30+01:00"))
        let values: [GesValue] = [
            .instant(instant),
            .dateTime(try XCTUnwrap(GesDateTime("2026-12-16T10:30"))),
            .date(try GesDate(year: 2026, month: 12, day: 16)),
            .time(try GesTime(hour: 9, minute: 0)),
            .yearWeek(try GesYearWeek(weekYear: 2026, week: 53)),
            .yearMonth(try GesYearMonth(year: 2026, month: 5)),
            .duration(try XCTUnwrap(GesDuration("-P1Y2M3DT4H"))),
        ]
        XCTAssertEqual(instant, values[0].instantValue)
        XCTAssertEqual(":Instant(\"2026-12-16T09:30Z\")", values[0].toText)
        XCTAssertEqual(GesDuration("-P14M3DT4H"), values[6].durationValue)
        XCTAssertNil(values[2].timeValue)
        XCTAssertEqual([.instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration], values.map(\.valueKind))
        for value in values {
            let parsed = try XCTUnwrap(try GesValue(strictLiteral: value.toText))
            XCTAssertEqual(value, parsed)
            XCTAssertEqual(value.hashValue, parsed.hashValue)
        }
    }

    func testCodableUsesTheCanonicalText() throws {
        let date = try GesDate(year: 2026, month: 12, day: 16)
        XCTAssertEqual("[\"2026-12-16\"]", String(decoding: try JSONEncoder().encode([date]), as: UTF8.self))
        XCTAssertEqual([date], try JSONDecoder().decode([GesDate].self, from: Data("[\"20261216\"]".utf8)))
        XCTAssertThrowsError(try JSONDecoder().decode([GesDate].self, from: Data("[\"2026-02-30\"]".utf8)))
        let duration = try XCTUnwrap(GesDuration("PT36H"))
        XCTAssertEqual(duration, try JSONDecoder().decode([GesDuration].self, from: JSONEncoder().encode([duration]))[0])
    }

    func testArithmeticGivesNilForNothing() throws {
        let january = try GesDate(year: 2026, month: 1, day: 31)
        XCTAssertEqual(try GesDate(year: 2026, month: 2, day: 28), january.adding(try XCTUnwrap(GesDuration("P1M"))))
        XCTAssertNil(january.adding(try XCTUnwrap(GesDuration("PT1H"))))
        XCTAssertNil(try GesInstant(epochMilliseconds: 0).adding(try XCTUnwrap(GesDuration("P1D"))))
        XCTAssertEqual(GesDuration("P349D"), try GesDate(year: 2026, month: 12, day: 16).subtracting(try GesDate(year: 2026, month: 1, day: 1)))
        XCTAssertEqual(GesInstant("2026-12-16T09:00Z"), try XCTUnwrap(GesDateTime("2026-12-16T10:00")).atOffset(minutes: 60))
        XCTAssertNil(try XCTUnwrap(GesDateTime("0001-01-01T00:30")).atOffset(minutes: 60))
        XCTAssertEqual(try GesYearWeek(weekYear: 2026, week: 51), GesYearWeek(containing: try GesDate(year: 2026, month: 12, day: 16)))
        XCTAssertEqual(try XCTUnwrap(GesDuration("P2D")).multiplied(by: 3), GesDuration("P6D"))
        XCTAssertEqual(try XCTUnwrap(GesDuration("P2D")).negated(), GesDuration("-P2D"))
    }
}
