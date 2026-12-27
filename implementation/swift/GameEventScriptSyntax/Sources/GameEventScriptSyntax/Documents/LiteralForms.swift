// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The explicit data forms such as `:Range(from: 1, to: 5)`: their lowercase type names and parameters.
@_spi(Syntax) public enum GesLiteralForms {
    @_spi(Syntax) public static let types = [
        "nothing", "number", "percentage", "boolean", "text", "tag", "list", "map", "dice", "bytes", "vector", "point", "range", "series", "message", "handler", "handlerSet", "record", "type", "instant", "dateTime", "date", "time", "yearWeek",
        "yearMonth", "duration", "failure",
    ]

    /// The date and time forms (specs/Semantics/Time.md#constructors).
    @_spi(Syntax) public static func isTemporal(_ name: String) -> Bool {
        switch name {
        case "instant", "dateTime", "date", "time", "yearWeek", "yearMonth", "duration": true
        default: false
        }
    }

    /// The most parameters any form takes, so readers can reject longer label lists before decoding them.
    @_spi(Syntax) public static let maxParameters = 8

    @_spi(Syntax) public static func positions(_ type: String, _ labels: [String]) -> [Int]? {
        // `:HandlerSet(...)` takes any number of unlabeled Handlers.
        if type == "handlerSet" { return labels.allSatisfy { $0 == "_" } ? Array(labels.indices) : nil }
        if isTemporal(type) { return temporalPositions(type, labels) }
        let parameters: [String]
        switch type {
        case "number": parameters = ["value", "unit"]
        case "range": parameters = ["from", "to", "step"]
        case "series": parameters = ["kind", "offset"]
        case "record": parameters = ["type", "fields"]
        case "message": parameters = ["value", "tags"]
        case "failure": parameters = ["tag", "details"]
        // `utf8` replaces `value` for the UTF-8 conversion between Text and Bytes.
        case "text", "bytes": parameters = ["value", "utf8"]
        default: parameters = ["value"]
        }
        if labels.count > parameters.count || labels.isEmpty && type != "nothing" { return nil }
        var positions: [Int] = []
        for (i, label) in labels.enumerated() {
            guard let position = label == "_" ? i : parameters.firstIndex(of: label), !positions.contains(position) else { return nil }
            positions.append(position)
        }
        if (type == "record" || type == "range" && (labels.count > 1 || labels[0] != "_")) && (!positions.contains(0) || !positions.contains(1)) { return nil }
        if type == "text" || type == "bytes" { return positions.contains(0) != positions.contains(1) ? positions : nil }
        if type != "nothing" && !positions.contains(0) { return nil }
        return positions
    }

    // The parameters of the date and time forms: positional arguments take this order, and labels are the part names.
    // Position 0 also holds the single unlabeled argument of the cast, `:Date("2026-12-16")`, and the `at` of
    // `(at, offset:)`; parameters without a name take no label.
    private static func temporalParameters(_ type: String) -> [String] {
        switch type {
        case "instant": ["", "", "offset", "epochMilliseconds"]
        case "dateTime": ["year", "month", "day", "hour", "minute", "second", "millisecond", "offset"]
        case "date": ["year", "month", "day", "offset"]
        case "time": ["hour", "minute", "second", "millisecond", "offset"]
        case "yearWeek": ["weekYear", "week"]
        case "yearMonth": ["year", "month"]
        default: ["", "years", "months", "weeks", "days", "hours", "minutes", "seconds", "milliseconds"]
        }
    }

    // Positions of the shapes a date or time form takes beyond the single unlabeled cast (specs/Semantics/Time.md#constructors):
    // parts by position or label; `(at, offset:)`; `:DateTime(date, time)`; `:Instant(dt, offset:)`,
    // `:Instant(date, time, offset:)` and `:Instant(epochMilliseconds:)`; any labeled parts of a Duration.
    private static func temporalPositions(_ type: String, _ labels: [String]) -> [Int]? {
        // A single unlabeled argument is the cast.
        if labels.count == 1 && labels[0] == "_" { return [0] }
        let parameters = temporalParameters(type)
        if labels.isEmpty && type != "duration" || labels.count > maxParameters { return nil }
        let offset = parameters.firstIndex(of: "offset")
        var result = [Int](repeating: 0, count: labels.count)
        var used = [Bool](repeating: false, count: parameters.count)
        for (i, label) in labels.enumerated() {
            let position = label == "_" ? i : label.isEmpty ? -1 : parameters.firstIndex(of: label) ?? -1
            if position < 0 || position >= parameters.count || used[position] || type == "duration" && label == "_" { return nil }
            used[position] = true
            result[i] = position
        }
        // `(at, offset:)`: an unlabeled value and the offset, nothing else.
        if let offset, used[offset] {
            if type == "instant" { return labels.count >= 2 && labels[0] == "_" && labels[labels.count - 1] == "offset" && (labels.count == 2 || labels[1] == "_") ? result : nil }
            return labels.count == 2 && labels[0] == "_" ? result : nil
        }
        switch type {
        case "instant": return labels.count == 1 && labels[0] == "epochMilliseconds" ? result : nil
        // Any labeled parts, none included, which is zero.
        case "duration": return result
        // `:DateTime(date, time)` or at least year to minute.
        case "dateTime": return labels.count == 2 && labels[0] == "_" && labels[1] == "_" || used[0] && used[1] && used[2] && used[3] && used[4] ? result : nil
        case "date": return used[0] && used[1] && used[2] ? result : nil
        default: return used[0] && used[1] ? result : nil
        }
    }

    /// A built-in form name is the capitalized spelling of its type, such as `Range`.
    @_spi(Syntax) public static func isBuiltinName(_ name: String) -> Bool {
        let type = formName(name)
        return types.contains(type) && name == type.prefix(1).uppercased() + type.dropFirst()
    }

    /// The type name of the form a built-in name such as `Range` or `HandlerSet` writes.
    @_spi(Syntax) public static func formName(_ name: String) -> String {
        switch name {
        case "HandlerSet": "handlerSet"
        case "DateTime": "dateTime"
        case "YearWeek": "yearWeek"
        case "YearMonth": "yearMonth"
        default: name.lowercased()
        }
    }

    /// A record type name of a document schema: a type name that names no built-in type.
    @_spi(Syntax) public static func isRecordTypeName(_ name: String) -> Bool { GesNames.type(name) && !isBuiltinName(name) }
}
