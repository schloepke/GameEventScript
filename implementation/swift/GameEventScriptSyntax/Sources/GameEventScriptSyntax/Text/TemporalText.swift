// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The ISO 8601 text of the date and time values (specs/Semantics/Time.md#text-forms): every type reads the extended and
/// the basic format of its own forms and nothing else, and writes one extended form. Readers return the value's count,
/// or nil for text that is not one of the type's forms or lies outside the range. Readers work on the UTF-8 bytes: every
/// form is ASCII, so a text with any other scalar is none.
@_spi(Syntax) public enum GesTemporalText {
    /// The months, days and milliseconds of a Duration.
    @_spi(Syntax) public typealias DurationParts = (months: Int64, days: Int64, milliseconds: Int64)

    /// Days since 1970-01-01 of `2026-12-16`, `2026-W51-3`, `2026-350` or their basic forms.
    @_spi(Syntax) public static func readDate(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        return readDate(bytes, 0, bytes.count)?.value
    }

    /// Milliseconds since midnight of `17:30`, `17:30:15`, `17:30:15.250` or their basic forms.
    @_spi(Syntax) public static func readTime(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        return readTime(bytes, 0, bytes.count)?.value
    }

    /// Milliseconds since 1970-01-01T00:00 of a date `T` a time, both extended or both basic.
    @_spi(Syntax) public static func readDateTime(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        return readDateTime(bytes, 0, bytes.count)?.value
    }

    /// Milliseconds since 1970-01-01T00:00Z of a date-time followed by `Z`, an offset `±hh:mm` (basic `±hhmm`) or `±hh`.
    @_spi(Syntax) public static func readInstant(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        var end = bytes.count
        if end == 0 { return nil }
        let offset: Int64
        let extended: Bool?
        if bytes[end - 1] == UInt8(ascii: "Z") {
            offset = 0
            extended = nil
            end -= 1
        } else {
            guard let sign = bytes.lastIndex(where: { $0 == UInt8(ascii: "+") || $0 == UInt8(ascii: "-") }), let t = bytes.firstIndex(of: UInt8(ascii: "T")), sign > t,
                let read = readOffset(bytes, sign, end)
            else { return nil }
            offset = read.minutes * GesCalendar.millisecondsPerMinute
            extended = read.extended
            end = sign
        }
        guard let local = readDateTime(bytes, 0, end) else { return nil }
        if let extended, extended != local.extended { return nil }
        let instant = local.value - offset
        return GesCalendar.isMillisecond(instant) ? instant : nil
    }

    /// Weeks since the week of 1970-01-01 of `2026-W21` or `2026W21`.
    @_spi(Syntax) public static func readYearWeek(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        guard bytes.count == 8 || bytes.count == 7, let year = digits(bytes, 0, 4) else { return nil }
        var position = 4
        if bytes.count == 8 {
            if bytes[position] != UInt8(ascii: "-") { return nil }
            position += 1
        }
        guard bytes[position] == UInt8(ascii: "W"), let week = digits(bytes, position + 1, 2) else { return nil }
        return GesCalendar.week(year, week)
    }

    /// Months since 1970-01 of `2026-05`; ISO 8601 has no basic form `YYYYMM`.
    @_spi(Syntax) public static func readYearMonth(_ text: String) -> Int64? {
        let bytes = Array(text.utf8)
        guard bytes.count == 7, bytes[4] == UInt8(ascii: "-"), let year = digits(bytes, 0, 4), let month = digits(bytes, 5, 2) else { return nil }
        return GesCalendar.month(year, month)
    }

    /// The months, days and milliseconds of `[-]P[nY][nM][nW][nD][T[nH][nM][n[.f]S]]` with at least one part; only the
    /// seconds take a fraction of 1 to 3 digits. All nonzero parts share the sign, and each lies within its bound.
    @_spi(Syntax) public static func readDuration(_ text: String) -> DurationParts? {
        let bytes = Array(text.utf8)
        var months: Int64 = 0
        var days: Int64 = 0
        var milliseconds: Int64 = 0
        var position = 0
        let negative = position < bytes.count && bytes[position] == UInt8(ascii: "-")
        if negative { position += 1 }
        if position >= bytes.count || bytes[position] != UInt8(ascii: "P") { return nil }
        position += 1
        var parts = 0
        var time = false
        // The designators in their order: Y M W D, then after T: H M S.
        var order = 0
        while position < bytes.count {
            if bytes[position] == UInt8(ascii: "T") {
                if time { return nil }
                time = true
                position += 1
                if position >= bytes.count { return nil }
                continue
            }
            let start = position
            while position < bytes.count && isDigit(bytes[position]) { position += 1 }
            if position == start || position - start > 18 { return nil }
            let number = digits(bytes, start, position - start)!
            var fraction: Int64 = 0
            if position < bytes.count && (bytes[position] == UInt8(ascii: ".") || bytes[position] == UInt8(ascii: ",")) {
                position += 1
                let fractionStart = position
                while position < bytes.count && isDigit(bytes[position]) { position += 1 }
                let count = position - fractionStart
                if count < 1 || count > 3 { return nil }
                fraction = digits(bytes, fractionStart, count)!
                for _ in count..<3 { fraction *= 10 }
                if position >= bytes.count || bytes[position] != UInt8(ascii: "S") || !time { return nil }
            }
            if position >= bytes.count { return nil }
            let designator = bytes[position]
            position += 1
            let rank: Int
            if time {
                switch designator {
                case UInt8(ascii: "H"): rank = 5
                case UInt8(ascii: "M"): rank = 6
                case UInt8(ascii: "S"): rank = 7
                default: rank = 0
                }
            } else {
                switch designator {
                case UInt8(ascii: "Y"): rank = 1
                case UInt8(ascii: "M"): rank = 2
                case UInt8(ascii: "W"): rank = 3
                case UInt8(ascii: "D"): rank = 4
                default: rank = 0
                }
            }
            if rank <= order { return nil }
            order = rank
            parts += 1
            // The bounds keep every product far below the Int64 range.
            if number > 1_000_000_000_000_000 { return nil }
            switch rank {
            case 1:
                if number > GesCalendar.maxDurationMonths { return nil }
                months += number * 12
            case 2: months += number
            case 3:
                if number > GesCalendar.maxDurationDays { return nil }
                days += number * 7
            case 4: days += number
            case 5:
                if number > GesCalendar.maxDurationMilliseconds { return nil }
                milliseconds += number * GesCalendar.millisecondsPerHour
            case 6:
                if number > GesCalendar.maxDurationMilliseconds { return nil }
                milliseconds += number * GesCalendar.millisecondsPerMinute
            default:
                if number > GesCalendar.maxDurationMilliseconds { return nil }
                milliseconds += number * GesCalendar.millisecondsPerSecond + fraction
            }
            if months > GesCalendar.maxDurationMonths || days > GesCalendar.maxDurationDays || milliseconds > GesCalendar.maxDurationMilliseconds { return nil }
        }
        // `P` alone and a `T` without a time part are no durations.
        if parts == 0 || time && order < 5 { return nil }
        return negative ? (-months, -days, -milliseconds) : (months, days, milliseconds)
    }

    /// Minutes east of UTC of an offset text `Z`, `±hh:mm`, `±hhmm` or `±hh`; a negative zero and hours above 23 are none.
    @_spi(Syntax) public static func readOffset(_ text: String) -> Int64? {
        if text == "Z" { return 0 }
        let bytes = Array(text.utf8)
        return readOffset(bytes, 0, bytes.count)?.minutes
    }

    private static func readOffset(_ text: [UInt8], _ start: Int, _ end: Int) -> (minutes: Int64, extended: Bool?)? {
        var extended: Bool?
        let length = end - start
        guard length == 3 || length == 5 || length == 6, text[start] == UInt8(ascii: "+") || text[start] == UInt8(ascii: "-"), let hours = digits(text, start + 1, 2), hours <= 23 else { return nil }
        var minutes: Int64 = 0
        if length == 6 {
            guard text[start + 3] == UInt8(ascii: ":"), let value = digits(text, start + 4, 2) else { return nil }
            minutes = value
            extended = true
        } else if length == 5 {
            guard let value = digits(text, start + 3, 2) else { return nil }
            minutes = value
            extended = false
        }
        if minutes > 59 { return nil }
        var total = hours * 60 + minutes
        if text[start] == UInt8(ascii: "-") {
            if total == 0 { return nil }
            total = -total
        }
        return (total, extended)
    }

    private static func readDate(_ text: [UInt8], _ start: Int, _ end: Int) -> (value: Int64, extended: Bool)? {
        let length = end - start
        guard length >= 7, let year = digits(text, start, 4) else { return nil }
        let p = start + 4
        let dash = UInt8(ascii: "-")
        if length == 10 && text[p] == dash && text[p + 1] == UInt8(ascii: "W") && text[p + 4] == dash {
            guard let week = digits(text, p + 2, 2), let weekday = digits(text, p + 5, 1), let days = GesCalendar.weekDay(year, week, weekday) else { return nil }
            return (days, true)
        }
        if length == 10 && text[p] == dash && text[p + 3] == dash {
            guard let month = digits(text, p + 1, 2), let day = digits(text, p + 4, 2), let days = GesCalendar.day(year, month, day) else { return nil }
            return (days, true)
        }
        if length == 8 && text[p] == dash {
            guard let ordinal = digits(text, p + 1, 3), let days = GesCalendar.ordinalDay(year, ordinal) else { return nil }
            return (days, true)
        }
        if length == 8 && text[p] == UInt8(ascii: "W") {
            guard let week = digits(text, p + 1, 2), let weekday = digits(text, p + 3, 1), let days = GesCalendar.weekDay(year, week, weekday) else { return nil }
            return (days, false)
        }
        if length == 8 {
            guard let month = digits(text, p, 2), let day = digits(text, p + 2, 2), let days = GesCalendar.day(year, month, day) else { return nil }
            return (days, false)
        }
        if length == 7 {
            guard let ordinal = digits(text, p, 3), let days = GesCalendar.ordinalDay(year, ordinal) else { return nil }
            return (days, false)
        }
        return nil
    }

    private static func readTime(_ text: [UInt8], _ start: Int, _ end: Int) -> (value: Int64, extended: Bool)? {
        let extended = end - start > 2 && text[start + 2] == UInt8(ascii: ":")
        let separator = extended ? 1 : 0
        guard end - start >= 4 + separator, let hours = digits(text, start, 2), let minutes = digits(text, start + 2 + separator, 2) else { return nil }
        var position = start + 4 + separator
        var seconds: Int64 = 0
        var fraction: Int64 = 0
        if position < end {
            if extended {
                if text[position] != UInt8(ascii: ":") { return nil }
                position += 1
            }
            guard let secondValue = digits(text, position, 2), position + 2 <= end else { return nil }
            seconds = secondValue
            position += 2
            if position < end {
                if text[position] != UInt8(ascii: ".") && text[position] != UInt8(ascii: ",") { return nil }
                let count = end - position - 1
                guard count >= 1 && count <= 3, let fractionValue = digits(text, position + 1, count) else { return nil }
                fraction = fractionValue
                for _ in count..<3 { fraction *= 10 }
            }
        }
        if hours > 23 || minutes > 59 || seconds > 59 { return nil }
        return (hours * GesCalendar.millisecondsPerHour + minutes * GesCalendar.millisecondsPerMinute + seconds * GesCalendar.millisecondsPerSecond + fraction, extended)
    }

    private static func readDateTime(_ text: [UInt8], _ start: Int, _ end: Int) -> (value: Int64, extended: Bool)? {
        guard let t = text[start..<end].firstIndex(of: UInt8(ascii: "T")), let date = readDate(text, start, t), let time = readTime(text, t + 1, end), date.extended == time.extended else { return nil }
        return (date.value * GesCalendar.millisecondsPerDay + time.value, date.extended)
    }

    // The value of `count` ASCII digits at `start`, or nil when one is missing or no digit.
    private static func digits(_ text: [UInt8], _ start: Int, _ count: Int) -> Int64? {
        if start < 0 || start + count > text.count { return nil }
        var value: Int64 = 0
        for i in start..<start + count {
            if !isDigit(text[i]) { return nil }
            value = value * 10 + Int64(text[i] - UInt8(ascii: "0"))
        }
        return value
    }

    private static func isDigit(_ c: UInt8) -> Bool { c >= UInt8(ascii: "0") && c <= UInt8(ascii: "9") }

    /// `2026-12-16`.
    @_spi(Syntax) public static func writeDate(_ days: Int64) -> String {
        var text: [UInt8] = []
        text.reserveCapacity(10)
        appendDate(&text, days)
        return String(decoding: text, as: UTF8.self)
    }

    /// `09:00`, `09:00:15` or `09:00:15.250`: seconds only when not zero, and then 3 fraction digits only when not zero.
    @_spi(Syntax) public static func writeTime(_ milliseconds: Int64) -> String {
        var text: [UInt8] = []
        text.reserveCapacity(12)
        appendTime(&text, milliseconds)
        return String(decoding: text, as: UTF8.self)
    }

    /// `2026-12-16T10:30`.
    @_spi(Syntax) public static func writeDateTime(_ milliseconds: Int64) -> String {
        var text: [UInt8] = []
        text.reserveCapacity(23)
        appendDateTime(&text, milliseconds)
        return String(decoding: text, as: UTF8.self)
    }

    /// `2026-12-16T09:00Z`, always with `Z`.
    @_spi(Syntax) public static func writeInstant(_ milliseconds: Int64) -> String {
        var text: [UInt8] = []
        text.reserveCapacity(24)
        appendDateTime(&text, milliseconds)
        text.append(UInt8(ascii: "Z"))
        return String(decoding: text, as: UTF8.self)
    }

    /// `2026-W21`.
    @_spi(Syntax) public static func writeYearWeek(_ weeks: Int64) -> String {
        let (weekYear, week) = GesCalendar.isoWeek(GesCalendar.mondayOfWeek(weeks))
        var text: [UInt8] = []
        append(&text, weekYear, 4)
        text.append(contentsOf: "-W".utf8)
        append(&text, week, 2)
        return String(decoding: text, as: UTF8.self)
    }

    /// `2026-05`.
    @_spi(Syntax) public static func writeYearMonth(_ months: Int64) -> String {
        let (year, month) = GesCalendar.yearMonthOf(months)
        var text: [UInt8] = []
        append(&text, year, 4)
        text.append(UInt8(ascii: "-"))
        append(&text, month, 2)
        return String(decoding: text, as: UTF8.self)
    }

    /// `[-]P[nY][nM][nD][T[nH][nM][n[.fff]S]]`: months from 12 split into years, days never become weeks, hours never
    /// fold into days, the fraction drops trailing zeros, and zero is `PT0S`.
    @_spi(Syntax) public static func writeDuration(_ months: Int64, _ days: Int64, _ milliseconds: Int64) -> String {
        if months == 0 && days == 0 && milliseconds == 0 { return "PT0S" }
        var months = months
        var days = days
        var milliseconds = milliseconds
        var text: [UInt8] = []
        text.reserveCapacity(24)
        if months < 0 || days < 0 || milliseconds < 0 {
            text.append(UInt8(ascii: "-"))
            months = -months
            days = -days
            milliseconds = -milliseconds
        }
        text.append(UInt8(ascii: "P"))
        if months >= 12 {
            append(&text, months / 12, 1)
            text.append(UInt8(ascii: "Y"))
        }
        if months % 12 != 0 {
            append(&text, months % 12, 1)
            text.append(UInt8(ascii: "M"))
        }
        if days != 0 {
            append(&text, days, 1)
            text.append(UInt8(ascii: "D"))
        }
        if milliseconds == 0 { return String(decoding: text, as: UTF8.self) }
        text.append(UInt8(ascii: "T"))
        let hours = milliseconds / GesCalendar.millisecondsPerHour
        let minutes = milliseconds / GesCalendar.millisecondsPerMinute % 60
        let seconds = milliseconds / GesCalendar.millisecondsPerSecond % 60
        let fraction = milliseconds % GesCalendar.millisecondsPerSecond
        if hours != 0 {
            append(&text, hours, 1)
            text.append(UInt8(ascii: "H"))
        }
        if minutes != 0 {
            append(&text, minutes, 1)
            text.append(UInt8(ascii: "M"))
        }
        if seconds != 0 || fraction != 0 {
            append(&text, seconds, 1)
            if fraction != 0 {
                text.append(UInt8(ascii: "."))
                text.append(UInt8(ascii: "0") + UInt8(fraction / 100))
                if fraction % 100 != 0 { text.append(UInt8(ascii: "0") + UInt8(fraction / 10 % 10)) }
                if fraction % 10 != 0 { text.append(UInt8(ascii: "0") + UInt8(fraction % 10)) }
            }
            text.append(UInt8(ascii: "S"))
        }
        return String(decoding: text, as: UTF8.self)
    }

    private static func appendDate(_ text: inout [UInt8], _ days: Int64) {
        let civil = GesCalendar.civilFromDays(days)
        append(&text, civil.year, 4)
        text.append(UInt8(ascii: "-"))
        append(&text, civil.month, 2)
        text.append(UInt8(ascii: "-"))
        append(&text, civil.day, 2)
    }

    private static func appendTime(_ text: inout [UInt8], _ milliseconds: Int64) {
        append(&text, milliseconds / GesCalendar.millisecondsPerHour, 2)
        text.append(UInt8(ascii: ":"))
        append(&text, milliseconds / GesCalendar.millisecondsPerMinute % 60, 2)
        let seconds = milliseconds / GesCalendar.millisecondsPerSecond % 60
        let fraction = milliseconds % GesCalendar.millisecondsPerSecond
        if seconds == 0 && fraction == 0 { return }
        text.append(UInt8(ascii: ":"))
        append(&text, seconds, 2)
        if fraction != 0 {
            text.append(UInt8(ascii: "."))
            append(&text, fraction, 3)
        }
    }

    private static func appendDateTime(_ text: inout [UInt8], _ milliseconds: Int64) {
        let days = GesCalendar.floorDivide(milliseconds, GesCalendar.millisecondsPerDay)
        appendDate(&text, days)
        text.append(UInt8(ascii: "T"))
        appendTime(&text, milliseconds - days * GesCalendar.millisecondsPerDay)
    }

    private static func append(_ text: inout [UInt8], _ value: Int64, _ width: Int) {
        let digits = Array(String(value).utf8)
        if width > digits.count { text.append(contentsOf: repeatElement(UInt8(ascii: "0"), count: width - digits.count)) }
        text.append(contentsOf: digits)
    }
}
