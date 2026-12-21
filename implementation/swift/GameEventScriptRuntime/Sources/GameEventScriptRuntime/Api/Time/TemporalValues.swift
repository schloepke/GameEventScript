// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The public value types of the seven date and time types (specs/Semantics/Time.md, specs/PublicApi.md#date-and-time-values).
// Each holds one checked count, or the three parts of a Duration, so every instance is a value of its type.

// Codable through the canonical text: encoding writes `description`, decoding reads every text form and refuses others.
private func decodeTemporal<Value>(_ decoder: any Decoder, _ name: String, _ read: (String) -> Value?) throws -> Value {
    let container = try decoder.singleValueContainer()
    let text = try container.decode(String.self)
    guard let value = read(text) else { throw DecodingError.dataCorruptedError(in: container, debugDescription: "No \(name) text: \(text)") }
    return value
}

/// A moment in time: milliseconds since 1970-01-01T00:00Z, within years 0001 to 9999 in UTC.
///
/// Its text is the extended ISO 8601 form with `Z`, such as `2026-12-16T09:00Z`; it orders by its count.
public struct GesInstant: Hashable, Comparable, Sendable, Codable, CustomStringConvertible {
    /// Milliseconds since 1970-01-01T00:00Z.
    public let epochMilliseconds: Int64

    init(checked epochMilliseconds: Int64) { self.epochMilliseconds = epochMilliseconds }

    /// Creates 1970-01-01T00:00Z, the instant of count zero, which C#'s default value holds.
    public init() { epochMilliseconds = 0 }

    static func checked(_ epochMilliseconds: Int64?) -> Self? { epochMilliseconds.flatMap { GesCalendar.isMillisecond($0) ? Self(checked: $0) : nil } }

    /// Creates the instant of a count of milliseconds since 1970-01-01T00:00Z.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside years 0001 to 9999.
    public init(epochMilliseconds: Int64) throws(GesApiError) {
        guard GesCalendar.isMillisecond(epochMilliseconds) else { throw .invalidArgument("The milliseconds lie outside years 0001 to 9999.") }
        self.epochMilliseconds = epochMilliseconds
    }

    /// Reads every text form of an Instant (specs/Semantics/Time.md#reading): a date-time with `Z` or an offset; nil for
    /// any other text or a moment outside the range.
    public init?(_ text: String) {
        guard let value = GesTemporalText.readInstant(text) else { return nil }
        epochMilliseconds = value
    }

    /// Decodes the instant from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no Instant.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "Instant", Self.init) }

    /// Encodes the instant as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical extended text with `Z`, such as `2026-12-16T09:00Z`.
    public var description: String { GesTemporalText.writeInstant(epochMilliseconds) }

    /// Orders two instants by their count.
    public static func < (left: Self, right: Self) -> Bool { left.epochMilliseconds < right.epochMilliseconds }

    /// The local date-time at an offset of whole minutes east of UTC, or nil when the offset is 24 hours or more or the
    /// result leaves the range.
    public func atOffset(minutes: Int) -> GesDateTime? {
        minutes > -1440 && minutes < 1440 ? .checked(epochMilliseconds + Int64(minutes) * GesCalendar.millisecondsPerMinute) : nil
    }

    /// The instant moved by an exact Duration, or nil for a calendar Duration or a result outside the range.
    public func adding(_ duration: GesDuration) -> Self? { GesTemporalMath.addToInstant(epochMilliseconds, duration.months, duration.days, duration.milliseconds).map(Self.init(checked:)) }

    /// The instant moved back by an exact Duration, or nil for a calendar Duration or a result outside the range.
    public func subtracting(_ duration: GesDuration) -> Self? { adding(duration.negated()) }

    /// The exact Duration from `other` to this instant.
    public func subtracting(_ other: Self) -> GesDuration { GesDuration(checked: 0, 0, epochMilliseconds - other.epochMilliseconds) }
}

/// A date and time of day without a zone: milliseconds since 1970-01-01T00:00, within years 0001 to 9999.
///
/// Its text is the extended ISO 8601 form, such as `2026-12-16T10:30`; it orders by its count.
public struct GesDateTime: Hashable, Comparable, Sendable, Codable, CustomStringConvertible {
    /// Milliseconds since 1970-01-01T00:00.
    public let millisecondCount: Int64

    init(checked millisecondCount: Int64) { self.millisecondCount = millisecondCount }

    /// Creates 1970-01-01T00:00, the date-time of count zero, which C#'s default value holds.
    public init() { millisecondCount = 0 }

    /// Creates the date-time of a count of milliseconds since 1970-01-01T00:00.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside years 0001 to 9999.
    public init(millisecondCount: Int64) throws(GesApiError) {
        guard GesCalendar.isMillisecond(millisecondCount) else { throw .invalidArgument("The milliseconds lie outside years 0001 to 9999.") }
        self.millisecondCount = millisecondCount
    }

    static func checked(_ millisecondCount: Int64?) -> Self? { millisecondCount.flatMap { GesCalendar.isMillisecond($0) ? Self(checked: $0) : nil } }

    /// Creates the date-time of a date at a time of day.
    public init(_ date: GesDate, _ time: GesTime) { millisecondCount = date.dayCount * GesCalendar.millisecondsPerDay + time.millisecondOfDay }

    /// Reads every text form of a DateTime (specs/Semantics/Time.md#reading); nil for any other text.
    public init?(_ text: String) {
        guard let value = GesTemporalText.readDateTime(text) else { return nil }
        millisecondCount = value
    }

    /// Decodes the date-time from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no DateTime.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "DateTime", Self.init) }

    /// Encodes the date-time as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical extended text, such as `2026-12-16T10:30`.
    public var description: String { GesTemporalText.writeDateTime(millisecondCount) }

    /// Orders two date-times by their count.
    public static func < (left: Self, right: Self) -> Bool { left.millisecondCount < right.millisecondCount }

    /// The date part.
    public var date: GesDate { GesDate(checked: GesCalendar.floorDivide(millisecondCount, GesCalendar.millisecondsPerDay)) }

    /// The time of day part.
    public var time: GesTime { GesTime(checked: GesCalendar.floorModulo(millisecondCount, GesCalendar.millisecondsPerDay)) }

    /// The date-time moved by a Duration: months first, clamped to the end of the month, then days, then milliseconds;
    /// nil when the result leaves the range.
    public func adding(_ duration: GesDuration) -> Self? { GesTemporalMath.addToDateTime(millisecondCount, duration.months, duration.days, duration.milliseconds).map(Self.init(checked:)) }

    /// The date-time moved back by a Duration; nil when the result leaves the range.
    public func subtracting(_ duration: GesDuration) -> Self? { adding(duration.negated()) }

    /// The Duration of days and milliseconds from `other` to this date-time.
    public func subtracting(_ other: Self) -> GesDuration {
        let (days, milliseconds) = GesTemporalMath.dateTimeDifference(millisecondCount, other.millisecondCount)
        return GesDuration(checked: 0, days, milliseconds)
    }

    /// The instant of this local date-time at an offset of whole minutes east of UTC, or nil when the offset is 24 hours
    /// or more or the result leaves the range.
    public func atOffset(minutes: Int) -> GesInstant? {
        minutes > -1440 && minutes < 1440 ? .checked(millisecondCount - Int64(minutes) * GesCalendar.millisecondsPerMinute) : nil
    }
}

/// A calendar day without a zone: days since 1970-01-01, within years 0001 to 9999.
///
/// Its text is the extended ISO 8601 form, such as `2026-12-16`; it orders by its count.
public struct GesDate: Hashable, Comparable, Sendable, Codable, CustomStringConvertible {
    /// Days since 1970-01-01.
    public let dayCount: Int64

    init(checked dayCount: Int64) { self.dayCount = dayCount }

    /// Creates 1970-01-01, the date of count zero, which C#'s default value holds.
    public init() { dayCount = 0 }

    static func checked(_ dayCount: Int64?) -> Self? { dayCount.flatMap { GesCalendar.isDay($0) ? Self(checked: $0) : nil } }

    /// Creates the date of a year, month and day.
    ///
    /// - Throws: `GesApiError.invalidArgument` when they name no date of years 0001 to 9999.
    public init(year: Int, month: Int, day: Int) throws(GesApiError) {
        guard let days = GesCalendar.day(Int64(year), Int64(month), Int64(day)) else { throw .invalidArgument("The year, month and day name no date of years 0001 to 9999.") }
        dayCount = days
    }

    /// Creates the date of a count of days since 1970-01-01.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside years 0001 to 9999.
    public init(dayCount: Int64) throws(GesApiError) {
        guard GesCalendar.isDay(dayCount) else { throw .invalidArgument("The days lie outside years 0001 to 9999.") }
        self.dayCount = dayCount
    }

    /// Creates the date of a count of days since 0001-01-01, the day number of other calendars.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside years 0001 to 9999.
    public init(dayNumber: Int) throws(GesApiError) { try self.init(dayCount: Int64(dayNumber) + GesCalendar.minDay) }

    /// Reads every text form of a Date (specs/Semantics/Time.md#reading): calendar, week and ordinal dates, extended or
    /// basic; nil for any other text.
    public init?(_ text: String) {
        guard let value = GesTemporalText.readDate(text) else { return nil }
        dayCount = value
    }

    /// Decodes the date from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no Date.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "Date", Self.init) }

    /// Encodes the date as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical extended text, such as `2026-12-16`.
    public var description: String { GesTemporalText.writeDate(dayCount) }

    /// Orders two dates by their count.
    public static func < (left: Self, right: Self) -> Bool { left.dayCount < right.dayCount }

    /// Days since 0001-01-01.
    public var dayNumber: Int { Int(dayCount - GesCalendar.minDay) }
    /// The year, 1 to 9999.
    public var year: Int { Int(GesCalendar.civilFromDays(dayCount).year) }
    /// The month, 1 to 12.
    public var month: Int { Int(GesCalendar.civilFromDays(dayCount).month) }
    /// The day of the month, 1 to 31.
    public var day: Int { Int(GesCalendar.civilFromDays(dayCount).day) }
    /// The ISO weekday, 1 for Monday to 7 for Sunday.
    public var weekday: Int { Int(GesCalendar.weekday(dayCount)) }
    /// The day of the year, 1 to 366.
    public var dayOfYear: Int { Int(GesCalendar.dayOfYear(dayCount)) }
    /// The ISO week, 1 to 53.
    public var week: Int { Int(GesCalendar.isoWeek(dayCount).week) }
    /// The ISO week-numbering year, the year of the week's Thursday.
    public var weekYear: Int { Int(GesCalendar.isoWeek(dayCount).weekYear) }

    /// The date moved by a Duration of months and days: months first, clamped to the end of the month, then days; nil
    /// for a Duration with milliseconds or a result outside the range.
    public func adding(_ duration: GesDuration) -> Self? { GesTemporalMath.addToDate(dayCount, duration.months, duration.days, duration.milliseconds).map(Self.init(checked:)) }

    /// The date moved back by a Duration of months and days; nil as for `adding(_:)`.
    public func subtracting(_ duration: GesDuration) -> Self? { adding(duration.negated()) }

    /// The Duration of days from `other` to this date.
    public func subtracting(_ other: Self) -> GesDuration { GesDuration(checked: 0, dayCount - other.dayCount, 0) }

    /// The date-time of this date at a time of day.
    public func at(_ time: GesTime) -> GesDateTime { GesDateTime(self, time) }
}

/// A time of day without a zone: milliseconds since midnight, below one day.
///
/// Its text is the extended ISO 8601 form, such as `09:00` or `09:00:15.250`; it orders by its count.
public struct GesTime: Hashable, Comparable, Sendable, Codable, CustomStringConvertible {
    /// Milliseconds since midnight.
    public let millisecondOfDay: Int64

    init(checked millisecondOfDay: Int64) { self.millisecondOfDay = millisecondOfDay }

    /// Creates midnight, the time of count zero, which C#'s default value holds.
    public init() { millisecondOfDay = 0 }

    /// Creates the time of a count of milliseconds since midnight.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside 0 to 86,399,999.
    public init(millisecondOfDay: Int64) throws(GesApiError) {
        guard GesCalendar.isTimeOfDay(millisecondOfDay) else { throw .invalidArgument("The milliseconds lie outside the day.") }
        self.millisecondOfDay = millisecondOfDay
    }

    /// Creates the time of an hour, minute, second and millisecond.
    ///
    /// - Throws: `GesApiError.invalidArgument` for hours outside 0 to 23, minutes or seconds outside 0 to 59 or
    ///   milliseconds outside 0 to 999.
    public init(hour: Int, minute: Int, second: Int = 0, millisecond: Int = 0) throws(GesApiError) {
        guard (0...23).contains(hour), (0...59).contains(minute), (0...59).contains(second), (0...999).contains(millisecond) else {
            throw .invalidArgument("A time of day has hours 0 to 23, minutes and seconds 0 to 59 and milliseconds 0 to 999.")
        }
        millisecondOfDay = Int64(hour) * GesCalendar.millisecondsPerHour + Int64(minute) * GesCalendar.millisecondsPerMinute + Int64(second) * GesCalendar.millisecondsPerSecond + Int64(millisecond)
    }

    /// Reads every text form of a Time (specs/Semantics/Time.md#reading), extended or basic; nil for any other text.
    public init?(_ text: String) {
        guard let value = GesTemporalText.readTime(text) else { return nil }
        millisecondOfDay = value
    }

    /// Decodes the time from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no Time.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "Time", Self.init) }

    /// Encodes the time as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical extended text, such as `09:00`, with seconds and milliseconds only when they are not zero.
    public var description: String { GesTemporalText.writeTime(millisecondOfDay) }

    /// Orders two times by their count.
    public static func < (left: Self, right: Self) -> Bool { left.millisecondOfDay < right.millisecondOfDay }

    /// The hour, 0 to 23.
    public var hour: Int { Int(millisecondOfDay / GesCalendar.millisecondsPerHour) }
    /// The minute, 0 to 59.
    public var minute: Int { Int(millisecondOfDay / GesCalendar.millisecondsPerMinute % 60) }
    /// The second, 0 to 59.
    public var second: Int { Int(millisecondOfDay / GesCalendar.millisecondsPerSecond % 60) }
    /// The millisecond, 0 to 999.
    public var millisecond: Int { Int(millisecondOfDay % GesCalendar.millisecondsPerSecond) }

    /// The time moved by an exact Duration, wrapping around midnight; nil for a calendar Duration.
    public func adding(_ duration: GesDuration) -> Self? { GesTemporalMath.addToTime(millisecondOfDay, duration.months, duration.days, duration.milliseconds).map(Self.init(checked:)) }

    /// The time moved back by an exact Duration, wrapping around midnight; nil for a calendar Duration.
    public func subtracting(_ duration: GesDuration) -> Self? { adding(duration.negated()) }

    /// The exact Duration from `other` to this time, without wrapping.
    public func subtracting(_ other: Self) -> GesDuration { GesDuration(checked: 0, 0, millisecondOfDay - other.millisecondOfDay) }
}

/// An ISO week of an ISO week-numbering year: weeks since the week of 1970-01-01, within 0001-W01 and 9999-W52.
///
/// Its text is the extended ISO 8601 form, such as `2026-W21`; it orders by its count.
public struct GesYearWeek: Hashable, Comparable, Sendable, Codable, CustomStringConvertible {
    /// Weeks since the week of 1970-01-01.
    public let weekCount: Int64

    init(checked weekCount: Int64) { self.weekCount = weekCount }

    /// Creates 1970-W01, the week of count zero, which C#'s default value holds.
    public init() { weekCount = 0 }

    /// Creates the week of a count of weeks since the week of 1970-01-01.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside years 0001 to 9999.
    public init(weekCount: Int64) throws(GesApiError) {
        guard GesCalendar.isWeek(weekCount) else { throw .invalidArgument("The weeks lie outside years 0001 to 9999.") }
        self.weekCount = weekCount
    }

    /// Creates the week of an ISO week-numbering year.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the week does not exist in years 0001 to 9999.
    public init(weekYear: Int, week: Int) throws(GesApiError) {
        guard let weeks = GesCalendar.week(Int64(weekYear), Int64(week)) else { throw .invalidArgument("The week does not exist in years 0001 to 9999.") }
        weekCount = weeks
    }

    /// The week that holds a date.
    public init(containing date: GesDate) { weekCount = GesCalendar.weekOfDay(date.dayCount) }

    /// Reads every text form of a YearWeek, `2026-W21` or `2026W21`; nil for any other text.
    public init?(_ text: String) {
        guard let value = GesTemporalText.readYearWeek(text) else { return nil }
        weekCount = value
    }

    /// Decodes the week from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no YearWeek.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "YearWeek", Self.init) }

    /// Encodes the week as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical extended text, such as `2026-W21`.
    public var description: String { GesTemporalText.writeYearWeek(weekCount) }

    /// Orders two weeks by their count.
    public static func < (left: Self, right: Self) -> Bool { left.weekCount < right.weekCount }

    /// The Monday of the week.
    public var start: GesDate { GesDate(checked: GesCalendar.mondayOfWeek(weekCount)) }
    /// The Sunday of the week.
    public var end: GesDate { GesDate(checked: GesCalendar.mondayOfWeek(weekCount) + 6) }
    /// The ISO week-numbering year.
    public var weekYear: Int { start.weekYear }
    /// The week, 1 to 53.
    public var week: Int { start.week }

    /// The week moved by a Duration of whole weeks; nil for any other Duration or a result outside the range.
    public func adding(_ duration: GesDuration) -> Self? { GesTemporalMath.addToYearWeek(weekCount, duration.months, duration.days, duration.milliseconds).map(Self.init(checked:)) }

    /// The week moved back by a Duration of whole weeks; nil as for `adding(_:)`.
    public func subtracting(_ duration: GesDuration) -> Self? { adding(duration.negated()) }

    /// The Duration of days, a multiple of 7, from `other` to this week.
    public func subtracting(_ other: Self) -> GesDuration { GesDuration(checked: 0, (weekCount - other.weekCount) * 7, 0) }
}

/// A month of a year: months since 1970-01, within 0001-01 and 9999-12.
///
/// Its text is the extended ISO 8601 form, such as `2026-05`; it orders by its count.
public struct GesYearMonth: Hashable, Comparable, Sendable, Codable, CustomStringConvertible {
    /// Months since 1970-01.
    public let monthCount: Int64

    init(checked monthCount: Int64) { self.monthCount = monthCount }

    /// Creates 1970-01, the month of count zero, which C#'s default value holds.
    public init() { monthCount = 0 }

    /// Creates the month of a count of months since 1970-01.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the count lies outside years 0001 to 9999.
    public init(monthCount: Int64) throws(GesApiError) {
        guard GesCalendar.isMonth(monthCount) else { throw .invalidArgument("The months lie outside years 0001 to 9999.") }
        self.monthCount = monthCount
    }

    /// Creates the month of a year.
    ///
    /// - Throws: `GesApiError.invalidArgument` unless the year is 1 to 9999 and the month 1 to 12.
    public init(year: Int, month: Int) throws(GesApiError) {
        guard let months = GesCalendar.month(Int64(year), Int64(month)) else { throw .invalidArgument("The year is 1 to 9999 and the month 1 to 12.") }
        monthCount = months
    }

    /// The month that holds a date.
    public init(containing date: GesDate) { monthCount = GesCalendar.monthOfDay(date.dayCount) }

    /// Reads the text of a YearMonth, `2026-05`; nil for any other text.
    public init?(_ text: String) {
        guard let value = GesTemporalText.readYearMonth(text) else { return nil }
        monthCount = value
    }

    /// Decodes the month from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no YearMonth.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "YearMonth", Self.init) }

    /// Encodes the month as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical extended text, such as `2026-05`.
    public var description: String { GesTemporalText.writeYearMonth(monthCount) }

    /// Orders two months by their count.
    public static func < (left: Self, right: Self) -> Bool { left.monthCount < right.monthCount }

    /// The year, 1 to 9999.
    public var year: Int { Int(GesCalendar.yearMonthOf(monthCount).year) }
    /// The month, 1 to 12.
    public var month: Int { Int(GesCalendar.yearMonthOf(monthCount).month) }
    /// The number of days of the month.
    public var days: Int { Int(GesCalendar.daysInMonth(Int64(year), Int64(month))) }
    /// The first day of the month.
    public var start: GesDate { GesDate(checked: GesCalendar.daysFromCivil(Int64(year), Int64(month), 1)) }
    /// The last day of the month.
    public var end: GesDate { GesDate(checked: GesCalendar.daysFromCivil(Int64(year), Int64(month), Int64(days))) }

    /// The month moved by a Duration of months only; nil for any other Duration or a result outside the range.
    public func adding(_ duration: GesDuration) -> Self? { GesTemporalMath.addToYearMonth(monthCount, duration.months, duration.days, duration.milliseconds).map(Self.init(checked:)) }

    /// The month moved back by a Duration of months only; nil as for `adding(_:)`.
    public func subtracting(_ duration: GesDuration) -> Self? { adding(duration.negated()) }

    /// The Duration of months from `other` to this month.
    public func subtracting(_ other: Self) -> GesDuration { GesDuration(checked: monthCount - other.monthCount, 0, 0) }
}

/// An amount of time of months, days and milliseconds, whose nonzero parts share one sign.
///
/// Months and days have no fixed length, so two Durations compare only when at most one part of both is nonzero
/// (`compare(_:)`); equality compares every part. Its text is the ISO 8601 form, such as `P1Y2M3DT4H` or `-PT0.5S`.
public struct GesDuration: Hashable, Sendable, Codable, CustomStringConvertible {
    /// The months, years counted as 12.
    public let months: Int64
    /// The days, weeks counted as 7.
    public let days: Int64
    /// The milliseconds, hours, minutes and seconds included.
    public let milliseconds: Int64

    init(checked months: Int64, _ days: Int64, _ milliseconds: Int64) {
        self.months = months
        self.days = days
        self.milliseconds = milliseconds
    }

    /// Creates the zero Duration, `PT0S`, which C#'s default value holds.
    public init() { self.init(checked: 0, 0, 0) }

    static func checked(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Self? {
        GesTemporalMath.isDuration(months, days, milliseconds) ? Self(checked: months, days, milliseconds) : nil
    }

    /// Creates a Duration of its parts.
    ///
    /// - Throws: `GesApiError.invalidArgument` when a part lies outside its bound or the nonzero parts differ in sign.
    public init(months: Int64, days: Int64, milliseconds: Int64) throws(GesApiError) {
        guard GesTemporalMath.isDuration(months, days, milliseconds) else { throw .invalidArgument("A Duration's parts lie within their bounds and share one sign.") }
        self.init(checked: months, days, milliseconds)
    }

    /// Reads the text of a Duration (specs/Semantics/Time.md#reading); nil for any other text.
    public init?(_ text: String) {
        guard let parts = GesTemporalText.readDuration(text), GesTemporalMath.isDuration(parts.months, parts.days, parts.milliseconds) else { return nil }
        self.init(checked: parts.months, parts.days, parts.milliseconds)
    }

    /// Decodes the Duration from its text.
    ///
    /// - Throws: `DecodingError.dataCorrupted` when the text is no Duration.
    public init(from decoder: any Decoder) throws { self = try decodeTemporal(decoder, "Duration", Self.init) }

    /// Encodes the Duration as its canonical text.
    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(description)
    }

    /// The canonical text, such as `P1Y2M3DT4H`; zero is `PT0S`.
    public var description: String { GesTemporalText.writeDuration(months, days, milliseconds) }

    /// Whether the Duration has no months and no days, so it has a fixed length.
    public var isExact: Bool { months == 0 && days == 0 }
    /// Whether the Duration has no milliseconds.
    public var isCalendar: Bool { milliseconds == 0 }

    /// The sum part by part, or nil when a part leaves its bound or the signs differ.
    public func adding(_ other: Self) -> Self? { .checked(months + other.months, days + other.days, milliseconds + other.milliseconds) }

    /// The difference part by part, or nil when a part leaves its bound or the signs differ.
    public func subtracting(_ other: Self) -> Self? { .checked(months - other.months, days - other.days, milliseconds - other.milliseconds) }

    /// Each part times `factor`, or nil when a part leaves its bound.
    public func multiplied(by factor: Int64) -> Self? { GesTemporalMath.multiply(months, days, milliseconds, factor).map { Self(checked: $0.months, $0.days, $0.milliseconds) } }

    /// The Duration with every part negated.
    public func negated() -> Self { Self(checked: -months, -days, -milliseconds) }

    /// -1, 0 or 1 when this Duration is shorter, as long or longer than `other`, and nil when the two do not compare
    /// because more than one part of both is nonzero (specs/Semantics/Time.md#comparison).
    public func compare(_ other: Self) -> Int? { GesTemporalMath.compareDurations(months, days, milliseconds, other.months, other.days, other.milliseconds) }
}
