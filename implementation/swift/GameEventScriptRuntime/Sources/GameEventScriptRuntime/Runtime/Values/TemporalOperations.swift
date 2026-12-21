// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The operators, parts, casts and constructors of the date and time values on GES values (specs/Semantics/Time.md).
// Every result that is no value of its type is Nothing; none of them throws.
enum GesTemporalOperations {
    // The parts of a Duration or of a seconds Quantity, which counts as an exact Duration (R9).
    static func readDuration(_ value: GesValue) -> GesTemporalText.DurationParts? {
        if value.kind == .duration {
            let parts = value.durationParts
            return (parts.months, parts.days, value.temporalCount)
        }
        guard let exact = secondsToMilliseconds(value) else { return nil }
        return (0, 0, exact)
    }

    // The whole milliseconds of a seconds Quantity: exact for Int64 storage, and for binary64 when the nearest whole
    // millisecond equals it within the two ULPs of `=`; nil for any other value or one beyond the Duration bound.
    static func secondsToMilliseconds(_ value: GesValue) -> Int64? {
        guard value.unit == .second else { return nil }
        if let seconds = value.integerValue { return seconds.magnitude <= UInt64(GesCalendar.maxDurationMilliseconds / 1000) ? seconds * 1000 : nil }
        guard value.kind == .float, let float = value.floatValue, float.isFinite else { return nil }
        // The nearest integer m to q·1000 must give m/1000 = q within the two ULPs of `=` (specs/Semantics/Time.md#exact-durations-and-time-quantities).
        let rounded = (float * 1000).rounded(.toNearestOrEven)
        if rounded.magnitude > Double(GesCalendar.maxDurationMilliseconds) { return nil }
        return GesComparison.near(rounded / 1000, float) ? Int64(rounded) : nil
    }

    // `a + b` where either side is a date or time value; the caller has handled Text, List and Nothing partners.
    static func add(_ a: GesValue, _ b: GesValue) -> GesValue { add(a, b, negate: false) }

    // `a - b` where either side is a date or time value.
    static func subtract(_ a: GesValue, _ b: GesValue) -> GesValue {
        if a.kind == b.kind {
            let difference = a.temporalCount &- b.temporalCount
            switch a.kind {
            case .date: return .durationOrNothing(0, difference, 0)
            case .dateTime:
                let (days, milliseconds) = GesTemporalMath.dateTimeDifference(a.temporalCount, b.temporalCount)
                return .durationOrNothing(0, days, milliseconds)
            case .instant, .time: return .durationOrNothing(0, 0, difference)
            case .yearMonth: return .durationOrNothing(difference, 0, 0)
            case .yearWeek: return .durationOrNothing(0, difference * 7, 0)
            default: break
            }
        }
        return add(a, b, negate: true)
    }

    private static func add(_ a: GesValue, _ b: GesValue, negate: Bool) -> GesValue {
        guard var (months, days, milliseconds) = readDuration(b) else { return .nothing }
        if negate {
            months = -months
            days = -days
            milliseconds = -milliseconds
        }
        let count = a.temporalCount
        switch a.kind {
        case .date: return .temporalOrNothing(.date, GesTemporalMath.addToDate(count, months, days, milliseconds))
        case .dateTime: return .temporalOrNothing(.dateTime, GesTemporalMath.addToDateTime(count, months, days, milliseconds))
        case .instant: return .temporalOrNothing(.instant, GesTemporalMath.addToInstant(count, months, days, milliseconds))
        case .time: return .temporalOrNothing(.time, GesTemporalMath.addToTime(count, months, days, milliseconds))
        case .yearWeek: return .temporalOrNothing(.yearWeek, GesTemporalMath.addToYearWeek(count, months, days, milliseconds))
        case .yearMonth: return .temporalOrNothing(.yearMonth, GesTemporalMath.addToYearMonth(count, months, days, milliseconds))
        default: break
        }
        // Duration ± Duration, a seconds Quantity on either side, part by part.
        guard b.kind == .duration || a.kind == .duration, let left = readDuration(a) else { return .nothing }
        return .durationOrNothing(left.months + months, left.days + days, left.milliseconds + milliseconds)
    }

    // `Date + Time` and `Time + Date` give a DateTime; nil when the operands are not this pair.
    static func join(_ a: GesValue, _ b: GesValue) -> GesValue? {
        if a.kind == .date && b.kind == .time { return .temporalOrNothing(.dateTime, a.temporalCount * GesCalendar.millisecondsPerDay + b.temporalCount) }
        if a.kind == .time && b.kind == .date { return .temporalOrNothing(.dateTime, b.temporalCount * GesCalendar.millisecondsPerDay + a.temporalCount) }
        return nil
    }

    // `Duration × n` and `n × Duration` with a unitless whole number n.
    static func multiply(_ a: GesValue, _ b: GesValue) -> GesValue {
        let duration = a.kind == .duration ? a : b
        let factor = a.kind == .duration ? b : a
        guard duration.kind == .duration, factor.unit == .none, let n = wholeNumber(factor),
            let result = GesTemporalMath.multiply(duration.durationMonths, duration.durationDays, duration.temporalCount, n)
        else { return .nothing }
        return .durationOf(result.months, result.days, result.milliseconds)
    }

    private static func wholeNumber(_ value: GesValue) -> Int64? {
        if let integer = value.integerValue { return integer }
        guard value.kind == .float, let float = value.floatValue, !float.isNaN, float.rounded(.down) == float, float.magnitude <= 9_007_199_254_740_992 else { return nil }
        return Int64(float)
    }

    // `-d` of a Duration.
    static func negate(_ value: GesValue) -> GesValue {
        value.kind == .duration ? .durationOf(-value.durationMonths, -value.durationDays, -value.temporalCount) : .nothing
    }

    // `abs d` of a Duration.
    static func abs(_ value: GesValue) -> GesValue {
        guard value.kind == .duration else { return .nothing }
        return value.temporalCount < 0 || value.durationMonths < 0 || value.durationDays < 0 ? negate(value) : value
    }

    // R11: the order of two values of one date or time type; nil when they do not compare.
    static func compare(_ a: GesValue, _ b: GesValue) -> Int? {
        if a.kind != b.kind || !a.isTemporalValue { return nil }
        if a.kind != .duration { return GesTemporalMath.compare(a.temporalCount, b.temporalCount) }
        return GesTemporalMath.compareDurations(a.durationMonths, a.durationDays, a.temporalCount, b.durationMonths, b.durationDays, b.temporalCount)
    }

    // R12: the total order of sorting among date and time values: by kind, then by count, Durations by their parts.
    static func sortCompare(_ a: GesValue, _ b: GesValue) -> Int {
        if a.kind != b.kind { return GesTemporalMath.compare(Int64(a.valueKind.rawValue), Int64(b.valueKind.rawValue)) }
        if a.kind != .duration { return GesTemporalMath.compare(a.temporalCount, b.temporalCount) }
        return GesTemporalMath.sortDurations(a.durationMonths, a.durationDays, a.temporalCount, b.durationMonths, b.durationDays, b.temporalCount)
    }

    // R5: a named part of a date or time value; Nothing for an unknown name.
    static func member(_ value: GesValue, _ name: String) -> GesValue {
        if name == "iso" { return .text(value.temporalIso) }
        let count = value.temporalCount
        switch value.kind {
        case .instant:
            return name == "epochMilliseconds" ? .integer(count) : .nothing
        case .dateTime:
            let days = GesCalendar.floorDivide(count, GesCalendar.millisecondsPerDay)
            let time = count - days * GesCalendar.millisecondsPerDay
            if name == "date" { return .temporal(.date, days) }
            if name == "time" { return .temporal(.time, time) }
            if let part = datePart(days, name) ?? timePart(time, name) { return .integer(part) }
            return .nothing
        case .date:
            return datePart(count, name).map { .integer($0) } ?? .nothing
        case .time:
            return timePart(count, name).map { .integer($0) } ?? .nothing
        case .yearWeek:
            let monday = GesCalendar.mondayOfWeek(count)
            let (weekYear, week) = GesCalendar.isoWeek(monday)
            switch name {
            case "weekYear": return .integer(weekYear)
            case "week": return .integer(week)
            case "start": return .temporal(.date, monday)
            case "end": return .temporal(.date, monday + 6)
            default: return .nothing
            }
        case .yearMonth:
            let (year, month) = GesCalendar.yearMonthOf(count)
            let length = GesCalendar.daysInMonth(year, month)
            switch name {
            case "year": return .integer(year)
            case "month": return .integer(month)
            case "days": return .integer(length)
            case "start": return .temporal(.date, GesCalendar.daysFromCivil(year, month, 1))
            case "end": return .temporal(.date, GesCalendar.daysFromCivil(year, month, length))
            default: return .nothing
            }
        case .duration:
            switch name {
            case "months": return .integer(value.durationMonths)
            case "days": return .integer(value.durationDays)
            case "milliseconds": return .integer(count)
            default: return .nothing
            }
        default:
            return .nothing
        }
    }

    private static func datePart(_ days: Int64, _ name: String) -> Int64? {
        switch name {
        case "year": GesCalendar.civilFromDays(days).year
        case "month": GesCalendar.civilFromDays(days).month
        case "day": GesCalendar.civilFromDays(days).day
        case "weekday": GesCalendar.weekday(days)
        case "dayOfYear": GesCalendar.dayOfYear(days)
        case "week": GesCalendar.isoWeek(days).week
        case "weekYear": GesCalendar.isoWeek(days).weekYear
        default: nil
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

    // R8: `value as :T` for a date or time kind T.
    static func cast(_ value: GesValue, _ kind: GesValueKind) -> GesValue {
        if value.kind == kind { return value }
        if value.kind == .text, let text = value.textValue { return fromText(kind, text) }
        switch kind {
        case .date where value.kind == .dateTime: return .temporal(.date, GesCalendar.floorDivide(value.temporalCount, GesCalendar.millisecondsPerDay))
        case .time where value.kind == .dateTime: return .temporal(.time, GesCalendar.floorModulo(value.temporalCount, GesCalendar.millisecondsPerDay))
        case .yearWeek where value.kind == .date: return .temporal(.yearWeek, GesCalendar.weekOfDay(value.temporalCount))
        case .yearMonth where value.kind == .date: return .temporal(.yearMonth, GesCalendar.monthOfDay(value.temporalCount))
        case .duration:
            guard let milliseconds = secondsToMilliseconds(value) else { return .nothing }
            return .durationOf(0, 0, milliseconds)
        default: return .nothing
        }
    }

    // A value of a date or time kind from its ISO 8601 text, else Nothing.
    static func fromText(_ kind: GesValueKind, _ text: String) -> GesValue {
        switch kind {
        case .instant: return .temporalOrNothing(.instant, GesTemporalText.readInstant(text))
        case .dateTime: return .temporalOrNothing(.dateTime, GesTemporalText.readDateTime(text))
        case .date: return .temporalOrNothing(.date, GesTemporalText.readDate(text))
        case .time: return .temporalOrNothing(.time, GesTemporalText.readTime(text))
        case .yearWeek: return .temporalOrNothing(.yearWeek, GesTemporalText.readYearWeek(text))
        case .yearMonth: return .temporalOrNothing(.yearMonth, GesTemporalText.readYearMonth(text))
        case .duration:
            guard let parts = GesTemporalText.readDuration(text) else { return .nothing }
            return .durationOrNothing(parts.months, parts.days, parts.milliseconds)
        default: return .nothing
        }
    }

    // `:Quantity(s)` of an exact Duration: whole seconds as Int64, else binary64; a calendar Duration gives Nothing.
    static func toSeconds(_ value: GesValue) -> GesValue {
        guard value.kind == .duration, value.durationMonths == 0, value.durationDays == 0 else { return .nothing }
        let milliseconds = value.temporalCount
        return milliseconds % 1000 == 0 ? .integer(milliseconds / 1000, unit: .second) : .float(Double(milliseconds) / 1000, unit: .second)
    }

    // R6: the minutes of an offset: ISO Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours.
    static func offset(_ value: GesValue) -> Int64? {
        let milliseconds: Int64
        if value.kind == .text, let text = value.textValue { return GesTemporalText.readOffset(text) }
        if value.kind == .duration {
            if value.durationMonths != 0 || value.durationDays != 0 { return nil }
            milliseconds = value.temporalCount
        } else if let seconds = secondsToMilliseconds(value) {
            milliseconds = seconds
        } else {
            return nil
        }
        if milliseconds % GesCalendar.millisecondsPerMinute != 0 || milliseconds.magnitude >= UInt64(GesCalendar.millisecondsPerDay) { return nil }
        return milliseconds / GesCalendar.millisecondsPerMinute
    }

    // A unitless whole number within [minimum, maximum], else nil.
    private static func part(_ value: GesValue, _ minimum: Int64, _ maximum: Int64) -> Int64? {
        guard value.unit == .none, let number = wholeNumber(value), number >= minimum, number <= maximum else { return nil }
        return number
    }

    // The constructors of specs/Semantics/Time.md#constructors: `values` holds the arguments at the parameter positions
    // of GesLiteralForms, `present` which positions are given. A single unlabeled argument is the cast.
    static func construct(_ kind: GesValueKind, _ values: [GesValue], _ present: [Bool]) -> GesValue {
        let count = present.reduce(0) { $0 + ($1 ? 1 : 0) }
        if count == 1 && present[0] { return cast(values[0], kind) }
        switch kind {
        case .date:
            if present[3] { return localPart(values[0], values[3], .date) }
            guard let year = part(values[0], 1, 9999), let month = part(values[1], 1, 12), let day = part(values[2], 1, 31) else { return .nothing }
            return .temporalOrNothing(.date, GesCalendar.day(year, month, day))
        case .time:
            if present[4] { return localPart(values[0], values[4], .time) }
            guard let time = timeOfDay(values, present, 0) else { return .nothing }
            return .temporal(.time, time)
        case .dateTime:
            if present[7] { return localPart(values[0], values[7], .dateTime) }
            if count == 2 && present[0] && present[1] && !present[2] {
                return values[0].kind == .date && values[1].kind == .time ? join(values[0], values[1]) ?? .nothing : .nothing
            }
            guard let year = part(values[0], 1, 9999), let month = part(values[1], 1, 12), let day = part(values[2], 1, 31), let days = GesCalendar.day(year, month, day),
                let time = timeOfDay(values, present, 3)
            else { return .nothing }
            return .temporalOrNothing(.dateTime, days * GesCalendar.millisecondsPerDay + time)
        case .instant:
            if present[3] {
                guard let epoch = part(values[3], GesCalendar.minMillisecond, GesCalendar.maxMillisecond) else { return .nothing }
                return .temporal(.instant, epoch)
            }
            guard let minutes = offset(values[2]) else { return .nothing }
            let local: GesValue
            if present[1] {
                guard let joined = join(values[0], values[1]), values[0].kind == .date else { return .nothing }
                local = joined
            } else {
                local = values[0]
            }
            if local.kind != .dateTime { return .nothing }
            return .temporalOrNothing(.instant, local.temporalCount - minutes * GesCalendar.millisecondsPerMinute)
        case .yearWeek:
            guard let weekYear = part(values[0], 1, 9999), let week = part(values[1], 1, 53) else { return .nothing }
            return .temporalOrNothing(.yearWeek, GesCalendar.week(weekYear, week))
        case .yearMonth:
            guard let year = part(values[0], 1, 9999), let month = part(values[1], 1, 12) else { return .nothing }
            return .temporalOrNothing(.yearMonth, GesCalendar.month(year, month))
        case .duration:
            // years, months, weeks, days, hours, minutes, seconds, milliseconds; each part a whole number of one sign.
            var totalMonths: Int64 = 0
            var totalDays: Int64 = 0
            var totalMilliseconds: Int64 = 0
            let factors: [Int64] = [12, 1, 7, 1, GesCalendar.millisecondsPerHour, GesCalendar.millisecondsPerMinute, GesCalendar.millisecondsPerSecond, 1]
            for i in 0..<8 {
                if !present[i + 1] { continue }
                guard let part = part(values[i + 1], -GesCalendar.maxDurationMilliseconds, GesCalendar.maxDurationMilliseconds) else { return .nothing }
                let limit = i < 2 ? GesCalendar.maxDurationMonths : i < 4 ? GesCalendar.maxDurationDays : GesCalendar.maxDurationMilliseconds
                if part.magnitude > UInt64(limit / factors[i]) { return .nothing }
                if i < 2 {
                    totalMonths += part * factors[i]
                } else if i < 4 {
                    totalDays += part * factors[i]
                } else {
                    totalMilliseconds += part * factors[i]
                }
                if totalMonths.magnitude > UInt64(limit) && i < 2 || totalDays.magnitude > UInt64(limit) && i >= 2 && i < 4 || totalMilliseconds.magnitude > UInt64(limit) && i >= 4 { return .nothing }
            }
            return .durationOrNothing(totalMonths, totalDays, totalMilliseconds)
        default:
            return .nothing
        }
    }

    // The milliseconds of a time of day from hour and minute at `start` and optional second and millisecond after them.
    private static func timeOfDay(_ values: [GesValue], _ present: [Bool], _ start: Int) -> Int64? {
        guard let hour = part(values[start], 0, 23), let minute = part(values[start + 1], 0, 59) else { return nil }
        let second = present[start + 2] ? part(values[start + 2], 0, 59) : 0
        let millisecond = present[start + 3] ? part(values[start + 3], 0, 999) : 0
        guard let second, let millisecond else { return nil }
        return hour * GesCalendar.millisecondsPerHour + minute * GesCalendar.millisecondsPerMinute + second * GesCalendar.millisecondsPerSecond + millisecond
    }

    // R7: `:DateTime(at, offset:)`, `:Date(at, offset:)` and `:Time(at, offset:)` of an Instant.
    private static func localPart(_ at: GesValue, _ offset: GesValue, _ kind: GesValueKind) -> GesValue {
        guard at.kind == .instant, let minutes = self.offset(offset) else { return .nothing }
        let local = at.temporalCount + minutes * GesCalendar.millisecondsPerMinute
        if !GesCalendar.isMillisecond(local) { return .nothing }
        switch kind {
        case .date: return .temporal(.date, GesCalendar.floorDivide(local, GesCalendar.millisecondsPerDay))
        case .time: return .temporal(.time, GesCalendar.floorModulo(local, GesCalendar.millisecondsPerDay))
        default: return .temporal(.dateTime, local)
        }
    }
}
