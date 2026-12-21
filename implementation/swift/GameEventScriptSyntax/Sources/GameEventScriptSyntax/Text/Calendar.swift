// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The proleptic Gregorian calendar of the date and time values (specs/Semantics/Time.md): years 0001 to 9999, counts
/// since 1970-01-01 and the ISO week date. Every count fits in ±2^53.
@_spi(Syntax) public enum GesCalendar {
    @_spi(Syntax) public static let millisecondsPerSecond: Int64 = 1_000
    @_spi(Syntax) public static let millisecondsPerMinute: Int64 = 60_000
    @_spi(Syntax) public static let millisecondsPerHour: Int64 = 3_600_000
    @_spi(Syntax) public static let millisecondsPerDay: Int64 = 86_400_000

    // Days since 1970-01-01 of 0001-01-01 and 9999-12-31.
    @_spi(Syntax) public static let minDay: Int64 = -719_162
    @_spi(Syntax) public static let maxDay: Int64 = 2_932_896
    // Milliseconds since 1970-01-01T00:00 of 0001-01-01T00:00 and 9999-12-31T23:59:59.999.
    @_spi(Syntax) public static let minMillisecond: Int64 = minDay * millisecondsPerDay
    @_spi(Syntax) public static let maxMillisecond: Int64 = (maxDay + 1) * millisecondsPerDay - 1
    // Weeks since the week of 1970-01-01 (Monday 1969-12-29) of 0001-W01 and 9999-W52.
    @_spi(Syntax) public static let minWeek: Int64 = -102_737
    @_spi(Syntax) public static let maxWeek: Int64 = 418_985
    // Months since 1970-01 of 0001-01 and 9999-12.
    @_spi(Syntax) public static let minMonth: Int64 = -23_628
    @_spi(Syntax) public static let maxMonth: Int64 = 96_359
    // The bounds of a Duration's parts: the span of the value range, so the difference of any two values fits.
    @_spi(Syntax) public static let maxDurationMonths: Int64 = 119_987
    @_spi(Syntax) public static let maxDurationDays: Int64 = 3_652_058
    @_spi(Syntax) public static let maxDurationMilliseconds: Int64 = 315_537_897_599_999

    @_spi(Syntax) public static func isDay(_ days: Int64) -> Bool { days >= minDay && days <= maxDay }

    @_spi(Syntax) public static func isMillisecond(_ milliseconds: Int64) -> Bool { milliseconds >= minMillisecond && milliseconds <= maxMillisecond }

    @_spi(Syntax) public static func isTimeOfDay(_ milliseconds: Int64) -> Bool { milliseconds >= 0 && milliseconds < millisecondsPerDay }

    @_spi(Syntax) public static func isWeek(_ weeks: Int64) -> Bool { weeks >= minWeek && weeks <= maxWeek }

    @_spi(Syntax) public static func isMonth(_ months: Int64) -> Bool { months >= minMonth && months <= maxMonth }

    @_spi(Syntax) public static func isLeapYear(_ year: Int64) -> Bool { year % 4 == 0 && (year % 100 != 0 || year % 400 == 0) }

    @_spi(Syntax) public static func daysInMonth(_ year: Int64, _ month: Int64) -> Int64 {
        month == 2 ? isLeapYear(year) ? 29 : 28 : month == 4 || month == 6 || month == 9 || month == 11 ? 30 : 31
    }

    @_spi(Syntax) public static func floorDivide(_ value: Int64, _ divisor: Int64) -> Int64 {
        let quotient = value / divisor
        return value % divisor != 0 && (value < 0) != (divisor < 0) ? quotient - 1 : quotient
    }

    @_spi(Syntax) public static func floorModulo(_ value: Int64, _ divisor: Int64) -> Int64 { value - floorDivide(value, divisor) * divisor }

    /// Days since 1970-01-01 of a valid year, month and day (Howard Hinnant's days_from_civil).
    @_spi(Syntax) public static func daysFromCivil(_ year: Int64, _ month: Int64, _ day: Int64) -> Int64 {
        let year = year - (month <= 2 ? 1 : 0)
        let era = floorDivide(year, 400)
        let yearOfEra = year - era * 400
        let dayOfYear = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1
        let dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear
        return era * 146_097 + dayOfEra - 719_468
    }

    /// The year, month and day of days since 1970-01-01 (Howard Hinnant's civil_from_days).
    @_spi(Syntax) public static func civilFromDays(_ days: Int64) -> (year: Int64, month: Int64, day: Int64) {
        let days = days + 719_468
        let era = floorDivide(days, 146_097)
        let dayOfEra = days - era * 146_097
        let yearOfEra = (dayOfEra - dayOfEra / 1_460 + dayOfEra / 36_524 - dayOfEra / 146_096) / 365
        let dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100)
        let shifted = (5 * dayOfYear + 2) / 153
        let day = dayOfYear - (153 * shifted + 2) / 5 + 1
        let month = shifted < 10 ? shifted + 3 : shifted - 9
        return (yearOfEra + era * 400 + (month <= 2 ? 1 : 0), month, day)
    }

    /// Days since 1970-01-01 of a calendar date, or nil when it is no date of years 0001 to 9999.
    @_spi(Syntax) public static func day(_ year: Int64, _ month: Int64, _ day: Int64) -> Int64? {
        year >= 1 && year <= 9999 && month >= 1 && month <= 12 && day >= 1 && day <= daysInMonth(year, month) ? daysFromCivil(year, month, day) : nil
    }

    /// 1 for Monday to 7 for Sunday; 1970-01-01 was a Thursday.
    @_spi(Syntax) public static func weekday(_ days: Int64) -> Int64 { floorModulo(days + 3, 7) + 1 }

    @_spi(Syntax) public static func dayOfYear(_ days: Int64) -> Int64 { days - daysFromCivil(civilFromDays(days).year, 1, 1) + 1 }

    /// The ISO week-numbering year and week of a day: the week belongs to the year of its Thursday.
    @_spi(Syntax) public static func isoWeek(_ days: Int64) -> (weekYear: Int64, week: Int64) {
        let thursday = days - weekday(days) + 4
        let weekYear = civilFromDays(thursday).year
        return (weekYear, (thursday - daysFromCivil(weekYear, 1, 1)) / 7 + 1)
    }

    /// The Monday of week 1 of an ISO week-numbering year: the week that holds January 4.
    @_spi(Syntax) public static func firstMonday(_ weekYear: Int64) -> Int64 {
        let january4 = daysFromCivil(weekYear, 1, 4)
        return january4 - weekday(january4) + 1
    }

    @_spi(Syntax) public static func weeksInYear(_ weekYear: Int64) -> Int64 { (firstMonday(weekYear + 1) - firstMonday(weekYear)) / 7 }

    /// Days since 1970-01-01 of an ISO week date, or nil when it is none of years 0001 to 9999.
    @_spi(Syntax) public static func weekDay(_ weekYear: Int64, _ week: Int64, _ weekday: Int64) -> Int64? {
        if weekYear < 1 || weekYear > 9999 || week < 1 || week > weeksInYear(weekYear) || weekday < 1 || weekday > 7 { return nil }
        let days = firstMonday(weekYear) + (week - 1) * 7 + weekday - 1
        return isDay(days) ? days : nil
    }

    /// Days since 1970-01-01 of an ordinal date, or nil when it is none.
    @_spi(Syntax) public static func ordinalDay(_ year: Int64, _ dayOfYear: Int64) -> Int64? {
        year >= 1 && year <= 9999 && dayOfYear >= 1 && dayOfYear <= (isLeapYear(year) ? 366 : 365) ? daysFromCivil(year, 1, 1) + dayOfYear - 1 : nil
    }

    /// Weeks since the week of 1970-01-01 of the week that holds a day; the Monday 1969-12-29 is day −3.
    @_spi(Syntax) public static func weekOfDay(_ days: Int64) -> Int64 { floorDivide(days + 3, 7) }

    /// The Monday of a week count.
    @_spi(Syntax) public static func mondayOfWeek(_ weeks: Int64) -> Int64 { weeks * 7 - 3 }

    /// The week count of an ISO week, or nil when the week does not exist.
    @_spi(Syntax) public static func week(_ weekYear: Int64, _ week: Int64) -> Int64? { weekDay(weekYear, week, 1).map(weekOfDay) }

    /// The month count of a year and month, or nil for none of years 0001 to 9999.
    @_spi(Syntax) public static func month(_ year: Int64, _ month: Int64) -> Int64? {
        year >= 1 && year <= 9999 && month >= 1 && month <= 12 ? (year - 1970) * 12 + month - 1 : nil
    }

    @_spi(Syntax) public static func yearMonthOf(_ months: Int64) -> (year: Int64, month: Int64) { (floorDivide(months, 12) + 1970, floorModulo(months, 12) + 1) }

    /// The month count of a day.
    @_spi(Syntax) public static func monthOfDay(_ days: Int64) -> Int64 {
        let civil = civilFromDays(days)
        return (civil.year - 1970) * 12 + civil.month - 1
    }

    /// A day moved by whole months, clamped to the end of the target month, or nil when the result leaves the range.
    @_spi(Syntax) public static func addMonths(_ days: Int64, _ months: Int64) -> Int64? {
        let civil = civilFromDays(days)
        let target = (civil.year - 1970) * 12 + civil.month - 1 + months
        if !isMonth(target) { return nil }
        let (targetYear, targetMonth) = yearMonthOf(target)
        let last = daysInMonth(targetYear, targetMonth)
        return daysFromCivil(targetYear, targetMonth, civil.day < last ? civil.day : last)
    }
}
