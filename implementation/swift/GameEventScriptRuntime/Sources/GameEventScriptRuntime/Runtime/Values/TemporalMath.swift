// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The arithmetic of the date and time values on their counts (specs/Semantics/Time.md#arithmetic), shared by the VM and
// the public value types. A result outside its range is nil.
enum GesTemporalMath {
    // Whether three Duration parts lie within their bounds and all nonzero parts share one sign.
    static func isDuration(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Bool {
        months.magnitude <= GesCalendar.maxDurationMonths.magnitude && days.magnitude <= GesCalendar.maxDurationDays.magnitude
            && milliseconds.magnitude <= GesCalendar.maxDurationMilliseconds.magnitude
            && !((months > 0 || days > 0 || milliseconds > 0) && (months < 0 || days < 0 || milliseconds < 0))
    }

    // A date plus a Duration with only months and days: months first, clamped to the end of the month, then days.
    static func addToDate(_ days: Int64, _ months: Int64, _ durationDays: Int64, _ milliseconds: Int64) -> Int64? {
        if milliseconds != 0 { return nil }
        guard let moved = months == 0 ? days : GesCalendar.addMonths(days, months) else { return nil }
        let result = moved + durationDays
        return GesCalendar.isDay(result) ? result : nil
    }

    // A date-time plus a Duration: months (clamped), then days, then milliseconds, which carry into the date.
    static func addToDateTime(_ value: Int64, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Int64? {
        let date = GesCalendar.floorDivide(value, GesCalendar.millisecondsPerDay)
        let time = value - date * GesCalendar.millisecondsPerDay
        guard let moved = months == 0 ? date : GesCalendar.addMonths(date, months) else { return nil }
        let result = (moved + days) * GesCalendar.millisecondsPerDay + time + milliseconds
        return GesCalendar.isMillisecond(result) ? result : nil
    }

    // An instant plus an exact Duration.
    static func addToInstant(_ value: Int64, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Int64? {
        if months != 0 || days != 0 { return nil }
        let result = value + milliseconds
        return GesCalendar.isMillisecond(result) ? result : nil
    }

    // A time of day plus an exact Duration, wrapping around midnight.
    static func addToTime(_ value: Int64, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Int64? {
        months != 0 || days != 0 ? nil : GesCalendar.floorModulo(value + milliseconds, GesCalendar.millisecondsPerDay)
    }

    // A week plus a Duration whose only part is days, a multiple of 7.
    static func addToYearWeek(_ value: Int64, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Int64? {
        if months != 0 || milliseconds != 0 || days % 7 != 0 { return nil }
        let result = value + days / 7
        return GesCalendar.isWeek(result) ? result : nil
    }

    // A month plus a Duration whose only part is months.
    static func addToYearMonth(_ value: Int64, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Int64? {
        if days != 0 || milliseconds != 0 { return nil }
        let result = value + months
        return GesCalendar.isMonth(result) ? result : nil
    }

    // The Duration of a date-time difference: days and milliseconds with one sign, |milliseconds| below one day.
    static func dateTimeDifference(_ left: Int64, _ right: Int64) -> (days: Int64, milliseconds: Int64) {
        let difference = left - right
        let days = difference / GesCalendar.millisecondsPerDay
        return (days, difference - days * GesCalendar.millisecondsPerDay)
    }

    // Each part times n, or nil when a part leaves its bound.
    static func multiply(_ months: Int64, _ days: Int64, _ milliseconds: Int64, _ factor: Int64) -> GesTemporalText.DurationParts? {
        guard let resultMonths = scale(months, factor, GesCalendar.maxDurationMonths), let resultDays = scale(days, factor, GesCalendar.maxDurationDays),
            let resultMilliseconds = scale(milliseconds, factor, GesCalendar.maxDurationMilliseconds), isDuration(resultMonths, resultDays, resultMilliseconds)
        else { return nil }
        return (resultMonths, resultDays, resultMilliseconds)
    }

    private static func scale(_ part: Int64, _ factor: Int64, _ bound: Int64) -> Int64? {
        if part == 0 || factor == 0 { return 0 }
        if factor == Int64.min || factor.magnitude > UInt64(bound) / part.magnitude { return nil }
        return part * factor
    }

    // R11: two Durations compare only when, taken together, at most one of their parts is nonzero; nil otherwise.
    static func compareDurations(_ leftMonths: Int64, _ leftDays: Int64, _ leftMilliseconds: Int64, _ rightMonths: Int64, _ rightDays: Int64, _ rightMilliseconds: Int64) -> Int? {
        let months = leftMonths != 0 || rightMonths != 0
        let days = leftDays != 0 || rightDays != 0
        let milliseconds = leftMilliseconds != 0 || rightMilliseconds != 0
        if (months ? 1 : 0) + (days ? 1 : 0) + (milliseconds ? 1 : 0) > 1 { return nil }
        return months ? compare(leftMonths, rightMonths) : days ? compare(leftDays, rightDays) : compare(leftMilliseconds, rightMilliseconds)
    }

    // The total order of sorting: months, then days, then milliseconds; it agrees with compareDurations wherever that compares.
    static func sortDurations(_ leftMonths: Int64, _ leftDays: Int64, _ leftMilliseconds: Int64, _ rightMonths: Int64, _ rightDays: Int64, _ rightMilliseconds: Int64) -> Int {
        var comparison = compare(leftMonths, rightMonths)
        if comparison == 0 { comparison = compare(leftDays, rightDays) }
        return comparison != 0 ? comparison : compare(leftMilliseconds, rightMilliseconds)
    }

    static func compare(_ left: Int64, _ right: Int64) -> Int { left < right ? -1 : left > right ? 1 : 0 }
}
