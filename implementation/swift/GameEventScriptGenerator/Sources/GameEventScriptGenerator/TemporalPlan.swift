// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import GameEventScriptSyntax

// The date and time values of generated code (specs/Schemas.md#date-and-time): every language holds them as the runtime's
// GesInstant to GesDuration. A scalar type encodes its count as an integer with a range, so the emitters write and read it
// through an integer view of its encoding; a Duration holds its parts as corners, each an integer with its range.
enum GesTemporalPlan {
    static func isScalar(_ value: GesPlanValue) -> Bool { value.encoding.kind == .temporal && value.encoding.temporalKind != .duration }

    static func isDuration(_ value: GesPlanValue) -> Bool { value.encoding.kind == .temporal && value.encoding.temporalKind == .duration }

    // The type of a value in every language, which shares the runtime's names.
    static func typeName(_ kind: GesSchemaTypeKind) -> String { "Ges" + kind.rawValue }

    // The count of a scalar type as an integer with its range, at the value's node.
    static func count(_ value: GesPlanValue) -> GesPlanValue {
        let encoding = GesLayoutEncoding()
        encoding.kind = .integer
        encoding.type = "Number"
        encoding.unit = "none"
        encoding.range = true
        encoding.lower = value.encoding.lower
        encoding.maxIndex = value.encoding.maxIndex
        encoding.width = value.encoding.width
        return GesPlanValue(base: value.base, label: value.label, node: value.node, encoding: encoding)
    }

    // The member that holds the count of a scalar type, in Pascal case for C# and camel case for Swift and TypeScript.
    static func countMember(_ kind: GesSchemaTypeKind, camel: Bool) -> String {
        let name =
            switch kind {
            case .instant: "EpochMilliseconds"
            case .dateTime: "MillisecondCount"
            case .date: "DayCount"
            case .time: "MillisecondOfDay"
            case .yearWeek: "WeekCount"
            default: "MonthCount"
            }
        return camel ? GesSchemaPlanner.camel(name) : name
    }

    // The value of a checked count: C# `GesDate.FromDayCount(count)`, Swift `try! GesDate(dayCount: count)`, whose range the
    // caller has checked, and TypeScript `new GesDate(count)`.
    static func cSharpValue(_ kind: GesSchemaTypeKind, _ count: String) -> String { "\(typeName(kind)).From\(countMember(kind, camel: false))(\(count))" }

    static func swiftValue(_ kind: GesSchemaTypeKind, _ count: String) -> String { "try! \(typeName(kind))(\(countMember(kind, camel: true)): \(count))" }

    static func typeScriptValue(_ kind: GesSchemaTypeKind, _ count: String) -> String { "new \(typeName(kind))(\(count))" }

    // The name of a type in camel case, as Swift's GesValue cases and accessors and TypeScript's members spell it: `dateTime`.
    static func camel(_ kind: GesSchemaTypeKind) -> String { GesSchemaPlanner.camel(kind.rawValue) }

    // The parts that a Duration of the form does not hold, which must be zero, as their members.
    static func excluded(_ value: GesPlanValue) -> [String] {
        switch value.encoding.durationForm {
        case .exact: ["Months", "Days"]
        case .calendar: ["Milliseconds"]
        default: []
        }
    }

    // The condition that the parts of a Duration in locals `<part><node>` have different signs, or nil when it holds a single
    // part, whose sign is always its own, or for corners of other values.
    static func mixedSigns(_ value: GesPlanValue, _ node: String) -> String? {
        if value.encoding.kind != .temporal || value.corners.count < 2 { return nil }
        let positive = value.corners.map { $0.label + node + " > 0" }.joined(separator: " || ")
        let negative = value.corners.map { $0.label + node + " < 0" }.joined(separator: " || ")
        return "(\(positive)) && (\(negative))"
    }

    // The arguments of a Duration's parts in locals `<part><node>`, zero for the parts the form does not hold.
    static func parts(_ value: GesPlanValue, _ node: String, labels: Bool = false) -> String {
        func part(_ name: String) -> String { (labels ? name + ": " : "") + (value.corners.contains { $0.label == name } ? name + node : "0") }

        return "\(part("months")), \(part("days")), \(part("milliseconds"))"
    }
}
