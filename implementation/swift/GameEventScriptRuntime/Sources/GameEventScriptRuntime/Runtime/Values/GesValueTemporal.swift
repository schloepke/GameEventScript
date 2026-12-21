// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The months and days of a Duration that has them; a Duration of milliseconds only keeps no payload.
struct GesDurationParts: Hashable {
    let months: Int64
    let days: Int64
}

extension GesValue {
    /// Creates an Instant value.
    public static func instant(_ instant: GesInstant) -> Self { temporal(.instant, instant.epochMilliseconds) }

    /// Creates a DateTime value.
    public static func dateTime(_ dateTime: GesDateTime) -> Self { temporal(.dateTime, dateTime.millisecondCount) }

    /// Creates a Date value.
    public static func date(_ date: GesDate) -> Self { temporal(.date, date.dayCount) }

    /// Creates a Time value.
    public static func time(_ time: GesTime) -> Self { temporal(.time, time.millisecondOfDay) }

    /// Creates a YearWeek value.
    public static func yearWeek(_ yearWeek: GesYearWeek) -> Self { temporal(.yearWeek, yearWeek.weekCount) }

    /// Creates a YearMonth value.
    public static func yearMonth(_ yearMonth: GesYearMonth) -> Self { temporal(.yearMonth, yearMonth.monthCount) }

    /// Creates a Duration value.
    public static func duration(_ duration: GesDuration) -> Self { durationOf(duration.months, duration.days, duration.milliseconds) }

    /// The instant of an Instant value, otherwise nil.
    public var instantValue: GesInstant? { kind == .instant ? GesInstant(checked: temporalCount) : nil }
    /// The date-time of a DateTime value, otherwise nil.
    public var dateTimeValue: GesDateTime? { kind == .dateTime ? GesDateTime(checked: temporalCount) : nil }
    /// The date of a Date value, otherwise nil.
    public var dateValue: GesDate? { kind == .date ? GesDate(checked: temporalCount) : nil }
    /// The time of day of a Time value, otherwise nil.
    public var timeValue: GesTime? { kind == .time ? GesTime(checked: temporalCount) : nil }
    /// The week of a YearWeek value, otherwise nil.
    public var yearWeekValue: GesYearWeek? { kind == .yearWeek ? GesYearWeek(checked: temporalCount) : nil }
    /// The month of a YearMonth value, otherwise nil.
    public var yearMonthValue: GesYearMonth? { kind == .yearMonth ? GesYearMonth(checked: temporalCount) : nil }
    /// The Duration of a Duration value, otherwise nil.
    public var durationValue: GesDuration? {
        guard kind == .duration else { return nil }
        let parts = durationParts
        return GesDuration(checked: parts.months, parts.days, temporalCount)
    }

    static func isTemporal(_ kind: GesValueKind) -> Bool {
        switch kind {
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: true
        default: false
        }
    }

    var isTemporalValue: Bool { Self.isTemporal(kind) }

    var durationMonths: Int64 { durationParts.months }

    var durationDays: Int64 { durationParts.days }

    // A date or time value of a checked count.
    static func temporal(_ kind: GesValueKind, _ count: Int64) -> Self {
        var value = GesValue.nothing
        value.setTemporal(kind, count)
        return value
    }

    // A Duration of checked parts.
    static func durationOf(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Self {
        var value = GesValue.nothing
        value.setDuration(months: months, days: days, milliseconds: milliseconds)
        return value
    }

    // A date or time value of a count that may lie outside its range, else Nothing.
    static func temporalOrNothing(_ kind: GesValueKind, _ count: Int64?) -> Self {
        guard let count, isInRange(kind, count) else { return .nothing }
        return temporal(kind, count)
    }

    // A Duration of parts that may break the bounds or the sign rule, else Nothing.
    static func durationOrNothing(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Self {
        GesTemporalMath.isDuration(months, days, milliseconds) ? durationOf(months, days, milliseconds) : .nothing
    }

    static func isInRange(_ kind: GesValueKind, _ count: Int64) -> Bool {
        switch kind {
        case .instant, .dateTime: GesCalendar.isMillisecond(count)
        case .date: GesCalendar.isDay(count)
        case .time: GesCalendar.isTimeOfDay(count)
        case .yearWeek: GesCalendar.isWeek(count)
        case .yearMonth: GesCalendar.isMonth(count)
        default: false
        }
    }

    // The storage kind of a date or time type kind.
    static func temporalKind(_ kind: GesBytecodeTypeKind) -> GesValueKind? {
        switch kind {
        case .instant: .instant
        case .dateTime: .dateTime
        case .date: .date
        case .time: .time
        case .yearWeek: .yearWeek
        case .yearMonth: .yearMonth
        case .duration: .duration
        default: nil
        }
    }

    // The bare ISO 8601 text of a date or time value, its `iso` part.
    var temporalIso: String {
        let count = temporalCount
        switch kind {
        case .instant: return GesTemporalText.writeInstant(count)
        case .dateTime: return GesTemporalText.writeDateTime(count)
        case .date: return GesTemporalText.writeDate(count)
        case .time: return GesTemporalText.writeTime(count)
        case .yearWeek: return GesTemporalText.writeYearWeek(count)
        case .yearMonth: return GesTemporalText.writeYearMonth(count)
        default:
            let parts = durationParts
            return GesTemporalText.writeDuration(parts.months, parts.days, count)
        }
    }

    // The source type name of a date or time kind, such as `Date`.
    static func temporalTypeName(_ kind: GesValueKind) -> String {
        switch kind {
        case .instant: "Instant"
        case .dateTime: "DateTime"
        case .date: "Date"
        case .time: "Time"
        case .yearWeek: "YearWeek"
        case .yearMonth: "YearMonth"
        default: "Duration"
        }
    }

    // The constructor text, such as `:Date("2026-12-16")`.
    var temporalText: String { ":" + Self.temporalTypeName(kind) + "(\"" + temporalIso + "\")" }
}
