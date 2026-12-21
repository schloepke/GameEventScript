// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The counts of the date and time types in schemas (specs/Schemas.md#date-and-time): each scalar type is an integer with a
/// range, the count of specs/Semantics/Time.md; a Duration holds months, days and milliseconds, each signed over its bound.
enum GesSchemaTemporal {
    /// The parts of a Duration in wire order, with the largest magnitude of each.
    static let partNames = ["months", "days", "milliseconds"]
    static let partBounds = [GesCalendar.maxDurationMonths, GesCalendar.maxDurationDays, GesCalendar.maxDurationMilliseconds]

    /// The full range of the count of a scalar type, which a field without `between` takes.
    static func lower(_ kind: GesSchemaTypeKind) -> Int64 {
        switch kind {
        case .instant, .dateTime: GesCalendar.minMillisecond
        case .date: GesCalendar.minDay
        case .time: 0
        case .yearWeek: GesCalendar.minWeek
        case .yearMonth: GesCalendar.minMonth
        default: -GesCalendar.maxDurationMilliseconds
        }
    }

    static func upper(_ kind: GesSchemaTypeKind) -> Int64 {
        switch kind {
        case .instant, .dateTime: GesCalendar.maxMillisecond
        case .date: GesCalendar.maxDay
        case .time: GesCalendar.millisecondsPerDay - 1
        case .yearWeek: GesCalendar.maxWeek
        case .yearMonth: GesCalendar.maxMonth
        default: GesCalendar.maxDurationMilliseconds
        }
    }

    /// The count a bound holds; a decimal keeps trailing zeros in its exponent.
    static func count(_ value: GesSchemaDecimal) -> Int64 { count(value.significand, value.exponent) }

    static func count(_ significand: Int64, _ exponent: Int) -> Int64 {
        var result = significand
        for _ in 0..<max(exponent, 0) { result *= 10 }
        return result
    }

    /// Whether a Duration field of the form holds the part.
    static func holds(_ form: GesSchemaDurationForm, _ part: Int) -> Bool {
        switch form {
        case .exact: part == 2
        case .calendar: part < 2
        case .full: true
        }
    }

    /// The count of a text in any form the type reads (specs/Semantics/Time.md#text-forms), or nil; a Duration reads as an
    /// exact Duration's milliseconds and is nil when it has months or days.
    static func read(_ kind: GesSchemaTypeKind, _ text: String) -> Int64? {
        switch kind {
        case .instant: return GesTemporalText.readInstant(text)
        case .dateTime: return GesTemporalText.readDateTime(text)
        case .date: return GesTemporalText.readDate(text)
        case .time: return GesTemporalText.readTime(text)
        case .yearWeek: return GesTemporalText.readYearWeek(text)
        case .yearMonth: return GesTemporalText.readYearMonth(text)
        default:
            guard let parts = GesTemporalText.readDuration(text), parts.months == 0 && parts.days == 0 else { return nil }
            return parts.milliseconds
        }
    }

    /// The canonical text of a count; a Duration's count is an exact Duration's milliseconds.
    static func write(_ kind: GesSchemaTypeKind, _ count: Int64) -> String {
        switch kind {
        case .instant: GesTemporalText.writeInstant(count)
        case .dateTime: GesTemporalText.writeDateTime(count)
        case .date: GesTemporalText.writeDate(count)
        case .time: GesTemporalText.writeTime(count)
        case .yearWeek: GesTemporalText.writeYearWeek(count)
        case .yearMonth: GesTemporalText.writeYearMonth(count)
        default: GesTemporalText.writeDuration(0, 0, count)
        }
    }

    /// The canonical text of a default of a field of the type, or nil when the text is in none of the type's forms. A Duration
    /// default of every form reads its three parts.
    static func canonical(_ kind: GesSchemaTypeKind, _ text: String) -> String? {
        if kind != .duration { return read(kind, text).map { write(kind, $0) } }
        guard let parts = GesTemporalText.readDuration(text) else { return nil }
        return GesTemporalText.writeDuration(parts.months, parts.days, parts.milliseconds)
    }

    /// Whether a Duration's parts break the field: a part its form does not hold is not zero, or the milliseconds lie outside
    /// the range of an exact Duration with `between`.
    static func breaks(_ form: GesSchemaDurationForm, _ lower: Int64?, _ upper: Int64?, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Bool {
        if !holds(form, 0) && months != 0 || !holds(form, 1) && days != 0 || !holds(form, 2) && milliseconds != 0 { return true }
        if let lower, milliseconds < lower { return true }
        if let upper, milliseconds > upper { return true }
        return false
    }

    /// Whether nonzero parts have different signs, which no Duration has.
    static func mixedSigns(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Bool {
        let positive = months > 0 || days > 0 || milliseconds > 0
        let negative = months < 0 || days < 0 || milliseconds < 0
        return positive && negative
    }
}
