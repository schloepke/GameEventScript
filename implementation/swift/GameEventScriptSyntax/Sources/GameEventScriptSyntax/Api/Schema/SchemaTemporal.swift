// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The counts of the date and time types in schemas (specs/Schemas.md#date-and-time): each scalar type is an integer with a
/// range, the count of specs/Semantics/Time.md; a Duration holds months, days and milliseconds, each signed over its bound.
@_spi(Syntax) public enum GesSchemaTemporal {
    /// The parts of a Duration in wire order, with the largest magnitude of each.
    @_spi(Syntax) public static let partNames = ["months", "days", "milliseconds"]
    @_spi(Syntax) public static let partBounds = [GesCalendar.maxDurationMonths, GesCalendar.maxDurationDays, GesCalendar.maxDurationMilliseconds]

    /// The full range of the count of a scalar type, which a field without `between` takes.
    @_spi(Syntax) public static func lower(_ kind: GesSchemaTypeKind) -> Int64 {
        switch kind {
        case .instant, .dateTime: GesCalendar.minMillisecond
        case .date: GesCalendar.minDay
        case .time: 0
        case .yearWeek: GesCalendar.minWeek
        case .yearMonth: GesCalendar.minMonth
        default: -GesCalendar.maxDurationMilliseconds
        }
    }

    @_spi(Syntax) public static func upper(_ kind: GesSchemaTypeKind) -> Int64 {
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
    @_spi(Syntax) public static func count(_ value: GesSchemaDecimal) -> Int64 { count(value.significand, value.exponent) }

    @_spi(Syntax) public static func count(_ significand: Int64, _ exponent: Int) -> Int64 {
        var result = significand
        for _ in 0..<max(exponent, 0) { result *= 10 }
        return result
    }

    /// Whether a Duration field of the form holds the part.
    @_spi(Syntax) public static func holds(_ form: GesSchemaDurationForm, _ part: Int) -> Bool {
        switch form {
        case .exact: part == 2
        case .calendar: part < 2
        case .full: true
        }
    }

    /// The count of a text in any form the type reads (specs/Semantics/Time.md#text-forms), or nil; a Duration reads as an
    /// exact Duration's milliseconds and is nil when it has months or days.
    @_spi(Syntax) public static func read(_ kind: GesSchemaTypeKind, _ text: String) -> Int64? {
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
    @_spi(Syntax) public static func write(_ kind: GesSchemaTypeKind, _ count: Int64) -> String {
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
    @_spi(Syntax) public static func breaks(_ form: GesSchemaDurationForm, _ lower: Int64?, _ upper: Int64?, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Bool {
        if !holds(form, 0) && months != 0 || !holds(form, 1) && days != 0 || !holds(form, 2) && milliseconds != 0 { return true }
        if let lower, milliseconds < lower { return true }
        if let upper, milliseconds > upper { return true }
        return false
    }

    private static let dateParts: [(name: String, lower: Int64, upper: Int64)] = [
        ("year", 1, 9999), ("month", 1, 12), ("day", 1, 31), ("weekday", 1, 7), ("dayOfYear", 1, 366), ("week", 1, 53), ("weekYear", 1, 9999),
    ]

    private static let timeParts: [(name: String, lower: Int64, upper: Int64)] = [("hour", 0, 23), ("minute", 0, 59), ("second", 0, 59), ("millisecond", 0, 999)]

    /// The numeric parts a computed field reads of a value of the type (specs/Schemas.md#computed-date-and-time), each with
    /// the fixed range of its whole numbers.
    static func parts(_ type: GesComputedType) -> [(name: String, lower: Int64, upper: Int64)] {
        switch type {
        case .instant: [("epochMilliseconds", GesCalendar.minMillisecond, GesCalendar.maxMillisecond)]
        case .dateTime: dateParts + timeParts
        case .date: dateParts
        case .time: timeParts
        case .yearWeek: [("weekYear", 1, 9999), ("week", 1, 53)]
        case .yearMonth: [("year", 1, 9999), ("month", 1, 12), ("days", 28, 31)]
        case .duration:
            [
                ("months", -GesCalendar.maxDurationMonths, GesCalendar.maxDurationMonths), ("days", -GesCalendar.maxDurationDays, GesCalendar.maxDurationDays),
                ("milliseconds", -GesCalendar.maxDurationMilliseconds, GesCalendar.maxDurationMilliseconds),
            ]
        default: []
        }
    }

    /// The range of a numeric part of the type, or nil for a name that is none.
    static func partRange(_ type: GesComputedType, _ name: String) -> (lower: Int64, upper: Int64)? {
        parts(type).first { $0.name == name }.map { (lower: $0.lower, upper: $0.upper) }
    }

    /// A numeric part of a value of the kind as the virtual machine reads it (GesTemporalOperations), or nil for another name:
    /// a Duration has its months, days and milliseconds, a DateTime the parts of its date and of its time.
    @_spi(Syntax) public static func part(_ kind: GesComputedKind, _ count: Int64, _ months: Int64, _ days: Int64, _ name: String) -> Int64? {
        switch kind {
        case .instant:
            return name == "epochMilliseconds" ? count : nil
        case .dateTime:
            let day = GesCalendar.floorDivide(count, GesCalendar.millisecondsPerDay)
            return datePart(day, name) ?? timePart(count - day * GesCalendar.millisecondsPerDay, name)
        case .date:
            return datePart(count, name)
        case .time:
            return timePart(count, name)
        case .yearWeek:
            let week = GesCalendar.isoWeek(GesCalendar.mondayOfWeek(count))
            return name == "weekYear" ? week.weekYear : name == "week" ? week.week : nil
        case .yearMonth:
            let month = GesCalendar.yearMonthOf(count)
            switch name {
            case "year": return month.year
            case "month": return month.month
            case "days": return GesCalendar.daysInMonth(month.year, month.month)
            default: return nil
            }
        case .duration:
            switch name {
            case "months": return months
            case "days": return days
            case "milliseconds": return count
            default: return nil
            }
        default:
            return nil
        }
    }

    private static func datePart(_ days: Int64, _ name: String) -> Int64? {
        switch name {
        case "year", "month", "day":
            let civil = GesCalendar.civilFromDays(days)
            return name == "year" ? civil.year : name == "month" ? civil.month : civil.day
        case "weekday": return GesCalendar.weekday(days)
        case "dayOfYear": return GesCalendar.dayOfYear(days)
        case "week", "weekYear":
            let week = GesCalendar.isoWeek(days)
            return name == "week" ? week.week : week.weekYear
        default: return nil
        }
    }

    private static func timePart(_ milliseconds: Int64, _ name: String) -> Int64? {
        switch name {
        case "hour": milliseconds / GesCalendar.millisecondsPerHour
        case "minute": milliseconds / GesCalendar.millisecondsPerMinute % 60
        case "second": milliseconds / GesCalendar.millisecondsPerSecond % 60
        case "millisecond": milliseconds % GesCalendar.millisecondsPerSecond
        default: nil
        }
    }

    /// Whether nonzero parts have different signs, which no Duration has.
    @_spi(Syntax) public static func mixedSigns(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Bool {
        let positive = months > 0 || days > 0 || milliseconds > 0
        let negative = months < 0 || days < 0 || milliseconds < 0
        return positive && negative
    }
}
