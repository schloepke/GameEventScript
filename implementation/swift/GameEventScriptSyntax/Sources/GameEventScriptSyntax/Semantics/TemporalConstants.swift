// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The constructors and casts of date and time values whose arguments are constants (specs/Semantics/Time.md). They give what the runtime
/// gives, which the tests of both ports compare.
@_spi(Syntax) public enum GesTemporalConstants {
    /// The kind of a date or time form name such as `dateTime`; nil for every other name.
    static func kind(of type: String) -> GesConstantKind? {
        switch type {
        case "instant": .instant
        case "dateTime": .dateTime
        case "date": .date
        case "time": .time
        case "yearWeek": .yearWeek
        case "yearMonth": .yearMonth
        case "duration": .duration
        default: nil
        }
    }

    /// The source type name of a date or time form name, such as `DateTime`; nil for every other name.
    static func typeName(_ type: String) -> String? { kind(of: type) == nil ? nil : type.prefix(1).uppercased() + type.dropFirst() }

    /// The value of a date or time constructor or cast whose arguments are all constants; nil when one is not.
    static func evaluate(_ e: GesExpression) -> GesConstant? {
        switch e.kind {
        case .cast(let source, let type):
            guard let kind = kind(of: type), let value = operand(source) else { return nil }
            return cast(value, kind)
        case .constructor(let type, let args):
            guard let kind = kind(of: type) else { return nil }
            var values: [GesConstant] = []
            for argument in args {
                guard let value = operand(argument.value) else { return nil }
                values.append(value)
            }
            return construct(kind, type, args.map(\.label), values)
        default: return nil
        }
    }

    private static func operand(_ e: GesExpression) -> GesConstant? { GesConstantFolding.evaluate(e) ?? evaluate(e) }

    /// `value as :T` for a date or time kind T.
    @_spi(Syntax) public static func cast(_ value: GesConstant, _ kind: GesConstantKind) -> GesConstant {
        if value.kind == kind { return value }
        if value.kind == .text { return read(kind, value.textValue!) }
        switch (kind, value.kind) {
        case (.date, .dateTime): return .temporal(.date, GesCalendar.floorDivide(value.temporalCount!, GesCalendar.millisecondsPerDay))
        case (.time, .dateTime): return .temporal(.time, GesCalendar.floorModulo(value.temporalCount!, GesCalendar.millisecondsPerDay))
        case (.yearWeek, .date): return .temporal(.yearWeek, GesCalendar.weekOfDay(value.temporalCount!))
        case (.yearMonth, .date): return .temporal(.yearMonth, GesCalendar.monthOfDay(value.temporalCount!))
        case (.duration, _): return milliseconds(value).map { .duration(months: 0, days: 0, milliseconds: $0) } ?? .nothing
        default: return .nothing
        }
    }

    private static func read(_ kind: GesConstantKind, _ text: String) -> GesConstant {
        switch kind {
        case .instant: .temporal(kind, GesTemporalText.readInstant(text))
        case .dateTime: .temporal(kind, GesTemporalText.readDateTime(text))
        case .date: .temporal(kind, GesTemporalText.readDate(text))
        case .time: .temporal(kind, GesTemporalText.readTime(text))
        case .yearWeek: .temporal(kind, GesTemporalText.readYearWeek(text))
        case .yearMonth: .temporal(kind, GesTemporalText.readYearMonth(text))
        default: GesTemporalText.readDuration(text).map { .duration(months: $0.months, days: $0.days, milliseconds: $0.milliseconds) } ?? .nothing
        }
    }

    // The whole milliseconds of a seconds Quantity (specs/Semantics/Time.md#exact-durations-and-time-quantities), or nil.
    private static func milliseconds(_ value: GesConstant) -> Int64? {
        guard value.unit == .second else { return nil }
        if let seconds = value.integerValue { return seconds.magnitude <= UInt64(GesCalendar.maxDurationMilliseconds / 1000) ? seconds * 1000 : nil }
        guard value.number.isFinite else { return nil }
        // The nearest integer m to q·1000 must give m/1000 = q within the two ULPs of `=`.
        let rounded = (value.number * 1000).rounded(.toNearestOrEven)
        if rounded.magnitude > Double(GesCalendar.maxDurationMilliseconds) { return nil }
        return GesNumber.near(rounded / 1000, value.number) ? Int64(rounded) : nil
    }

    /// The minutes of an offset: ISO Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours; nil for any other value.
    @_spi(Syntax) public static func offset(_ value: GesConstant) -> Int64? {
        if value.kind == .text { return GesTemporalText.readOffset(value.textValue!) }
        let exact: Int64?
        if let parts = value.durationParts { exact = parts.months == 0 && parts.days == 0 ? parts.milliseconds : nil } else { exact = milliseconds(value) }
        guard let exact, exact.magnitude < UInt64(GesCalendar.millisecondsPerDay), exact % GesCalendar.millisecondsPerMinute == 0 else { return nil }
        return exact / GesCalendar.millisecondsPerMinute
    }

    // A unitless whole number within the range, else nil. A whole number outside the exact integers is in no range.
    private static func part(_ value: GesConstant?, _ range: ClosedRange<Int64>) -> Int64? {
        guard let value, !value.hasUnit, let integer = value.integerValue, range.contains(integer) else { return nil }
        return integer
    }

    /// The value of a date or time constructor; nothing when the arguments make none. A single unlabeled argument is the cast.
    @_spi(Syntax) public static func construct(_ kind: GesConstantKind, _ type: String, _ labels: [String], _ arguments: [GesConstant]) -> GesConstant {
        guard let positions = GesLiteralForms.positions(type, labels) else { return .nothing }
        if positions == [0] { return cast(arguments[0], kind) }
        var values = [GesConstant?](repeating: nil, count: 9)
        for (index, position) in positions.enumerated() { values[position] = arguments[index] }
        switch kind {
        case .date: return values[3].map { localPart(.date, values[0], $0) } ?? .temporal(.date, day(values))
        case .time: return values[4].map { localPart(.time, values[0], $0) } ?? .temporal(.time, timeOfDay(values, 0))
        case .dateTime:
            if let offset = values[7] { return localPart(.dateTime, values[0], offset) }
            if arguments.count == 2, let date = values[0], let time = values[1] { return join(date, time) }
            guard let day = day(values), let time = timeOfDay(values, 3) else { return .nothing }
            return .temporal(.dateTime, day * GesCalendar.millisecondsPerDay + time)
        case .instant:
            if let epoch = values[3] { return .temporal(.instant, part(epoch, GesCalendar.minMillisecond...GesCalendar.maxMillisecond)) }
            guard let at = values[0], let zone = values[2], let minutes = offset(zone) else { return .nothing }
            let local = values[1].map { join(at, $0) } ?? at
            guard local.kind == .dateTime, let count = local.temporalCount else { return .nothing }
            let instant = count - minutes * GesCalendar.millisecondsPerMinute
            return GesCalendar.isMillisecond(instant) ? .temporal(.instant, instant) : .nothing
        case .yearWeek:
            guard let year = part(values[0], 1...9999), let week = part(values[1], 1...53) else { return .nothing }
            return .temporal(.yearWeek, GesCalendar.week(year, week))
        case .yearMonth:
            guard let year = part(values[0], 1...9999), let month = part(values[1], 1...12) else { return .nothing }
            return .temporal(.yearMonth, GesCalendar.month(year, month))
        default: return duration(values)
        }
    }

    // Years, months, weeks, days, hours, minutes, seconds and milliseconds, each a whole number, all of one sign.
    private static func duration(_ values: [GesConstant?]) -> GesConstant {
        let factors: [Int64] = [12, 1, 7, 1, GesCalendar.millisecondsPerHour, GesCalendar.millisecondsPerMinute, GesCalendar.millisecondsPerSecond, 1]
        let limits = [GesCalendar.maxDurationMonths, GesCalendar.maxDurationDays, GesCalendar.maxDurationMilliseconds]
        var totals: [Int64] = [0, 0, 0]
        for (index, factor) in factors.enumerated() {
            guard let value = values[index + 1] else { continue }
            let total = min(index / 2, 2)
            let limit = limits[total]
            guard let part = part(value, -limit / factor...limit / factor) else { return .nothing }
            totals[total] += part * factor
            if totals[total].magnitude > UInt64(limit) { return .nothing }
        }
        if totals.contains(where: { $0 < 0 }) && totals.contains(where: { $0 > 0 }) { return .nothing }
        return .duration(months: totals[0], days: totals[1], milliseconds: totals[2])
    }

    private static func join(_ date: GesConstant, _ time: GesConstant) -> GesConstant {
        guard date.kind == .date, time.kind == .time else { return .nothing }
        return .temporal(.dateTime, date.temporalCount! * GesCalendar.millisecondsPerDay + time.temporalCount!)
    }

    private static func day(_ values: [GesConstant?]) -> Int64? {
        guard let year = part(values[0], 1...9999), let month = part(values[1], 1...12), let day = part(values[2], 1...31) else { return nil }
        return GesCalendar.day(year, month, day)
    }

    // The milliseconds of a time of day from hour and minute at `start` and optional second and millisecond behind them.
    private static func timeOfDay(_ values: [GesConstant?], _ start: Int) -> Int64? {
        guard let hour = part(values[start], 0...23), let minute = part(values[start + 1], 0...59) else { return nil }
        guard let second = part(values[start + 2] ?? .integer(0), 0...59), let millisecond = part(values[start + 3] ?? .integer(0), 0...999) else { return nil }
        return hour * GesCalendar.millisecondsPerHour + minute * GesCalendar.millisecondsPerMinute + second * GesCalendar.millisecondsPerSecond + millisecond
    }

    // `:DateTime(at, offset:)`, `:Date(at, offset:)` and `:Time(at, offset:)` of an Instant.
    private static func localPart(_ kind: GesConstantKind, _ at: GesConstant?, _ zone: GesConstant) -> GesConstant {
        guard let at, at.kind == .instant, let minutes = offset(zone) else { return .nothing }
        let local = at.temporalCount! + minutes * GesCalendar.millisecondsPerMinute
        guard GesCalendar.isMillisecond(local) else { return .nothing }
        return kind == .dateTime ? .temporal(kind, local) : cast(.temporal(.dateTime, local), kind)
    }
}
