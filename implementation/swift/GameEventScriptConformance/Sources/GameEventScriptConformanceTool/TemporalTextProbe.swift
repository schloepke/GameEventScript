// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime

// Executable-only interoperability adapter for date and time text. Writing and reading run through the VM.
enum TemporalTextProbe {
    private static let types = ["Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth", "Duration"]

    private struct Parts: Decodable {
        let type: String
        let epoch: Int64?
        let day: Int64?
        let hour: Int?
        let minute: Int?
        let second: Int?
        let millisecond: Int?
        let weekYear: Int?
        let week: Int?
        let year: Int?
        let month: Int?
        let months: Int64?
        let days: Int64?
        let milliseconds: Int64?
    }

    private struct Request: Decodable {
        let value: Parts?
        let text: String?
        let literal: String?
    }

    private struct Response: Encodable {
        let source: String
        let iso: String?
        let formatted: String
        let reads: [String: String]
        let parsed: String
    }

    private final class Capture: GesNativeMessageHandler {
        var message: GameEventScriptMessage?
        var count = 0

        func handle(_ message: GameEventScriptMessage, context: GesContext) {
            self.message = message
            count += 1
        }
    }

    static func run(input: String, output: String) throws {
        let requests = try JSONDecoder().decode([Request].self, from: Data(contentsOf: URL(fileURLWithPath: input)))
        let program = try GesProgramBuilder().addScript(
            "on Probe(value, text, literal) { emit Result(iso: value.iso, formatted: value as :Text, instant: text as :Instant, dateTime: text as :DateTime, "
                + "date: text as :Date, time: text as :Time, yearWeek: text as :YearWeek, yearMonth: text as :YearMonth, duration: text as :Duration, parsed: parse strict literal) }"
        ).compile()
        let host = try GameEventScriptHost.makeBuilder().withRandomSeed(0).build()
        let capture = Capture()
        _ = try host.subscribe(.init(name: "Result", parameters: ["iso", "formatted", "instant", "dateTime", "date", "time", "yearWeek", "yearMonth", "duration", "parsed"]), handler: capture)
        _ = try host.load(program)
        guard try host.start().state == .ready else { throw ToolError.invalidFixture("Probe host failed to start") }
        var responses: [Response] = []
        for row in requests {
            let value = try row.value.map(value) ?? .nothing
            capture.message = nil
            capture.count = 0
            try host.receive(.init(name: "Probe", arguments: [.init(name: "value", value: value), .init(name: "text", value: .text(row.text ?? "")), .init(name: "literal", value: .text(row.literal ?? "nothing"))]))
            guard try host.runToCompletion().state == .completed, capture.count == 1, let result = capture.message else { throw ToolError.invalidFixture("Probe did not produce exactly one result") }
            var reads: [String: String] = [:]
            for (index, type) in types.enumerated() { reads[type] = describe(result.arguments[2 + index]) }
            let iso = result.arguments[0]
            responses.append(Response(source: describe(value), iso: iso.isNothing ? nil : iso.asText, formatted: result.arguments[1].asText, reads: reads, parsed: describe(result.arguments[9])))
        }
        try JSONEncoder().encode(responses).write(to: URL(fileURLWithPath: output))
    }

    private static func required<Value>(_ value: Value?) throws -> Value {
        guard let value else { throw ToolError.invalidFixture("Missing temporal part") }
        return value
    }

    private static func time(_ parts: Parts) throws -> GesTime {
        try GesTime(hour: required(parts.hour), minute: required(parts.minute), second: required(parts.second), millisecond: required(parts.millisecond))
    }

    // Builds the value from its parts through the public initializers only.
    private static func value(_ parts: Parts) throws -> GesValue {
        switch parts.type {
        case "Instant": return .instant(try GesInstant(epochMilliseconds: required(parts.epoch)))
        case "DateTime": return .dateTime(GesDateTime(try GesDate(dayCount: required(parts.day)), try time(parts)))
        case "Date": return .date(try GesDate(dayCount: required(parts.day)))
        case "Time": return .time(try time(parts))
        case "YearWeek": return .yearWeek(try GesYearWeek(weekYear: required(parts.weekYear), week: required(parts.week)))
        case "YearMonth": return .yearMonth(try GesYearMonth(year: required(parts.year), month: required(parts.month)))
        case "Duration": return .duration(try GesDuration(months: required(parts.months), days: required(parts.days), milliseconds: required(parts.milliseconds)))
        default: throw ToolError.invalidFixture("Unknown temporal input type")
        }
    }

    // `Type:count`, a Duration `Duration:months:days:milliseconds`, from the public accessors.
    private static func describe(_ value: GesValue) -> String {
        if value.isNothing { return "nothing" }
        if let instant = value.instantValue { return "Instant:\(instant.epochMilliseconds)" }
        if let dateTime = value.dateTimeValue { return "DateTime:\(dateTime.millisecondCount)" }
        if let date = value.dateValue { return "Date:\(date.dayCount)" }
        if let time = value.timeValue { return "Time:\(time.millisecondOfDay)" }
        if let week = value.yearWeekValue { return "YearWeek:\(week.weekCount)" }
        if let month = value.yearMonthValue { return "YearMonth:\(month.monthCount)" }
        if let duration = value.durationValue { return "Duration:\(duration.months):\(duration.days):\(duration.milliseconds)" }
        return "other:\(value.valueKind)"
    }
}
