// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable import GameEventScriptRuntime

// The validator judges constant dates, times and numbers without the runtime, so its values have to be those of the runtime.
final class ConstantAgreementTests: XCTestCase {
    private struct Random {
        var state: UInt64 = 4711

        mutating func below(_ count: Int) -> Int {
            state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((state >> 33) % UInt64(count))
        }

        mutating func element<T>(_ values: [T]) -> T { values[below(values.count)] }
    }

    private typealias Pair = (constant: GesConstant, value: GesValue)

    private static let types: [(String, GesConstantKind)] = [
        ("instant", .instant), ("dateTime", .dateTime), ("date", .date), ("time", .time), ("yearWeek", .yearWeek), ("yearMonth", .yearMonth), ("duration", .duration),
    ]
    private static let labels = [
        "_", "_", "_", "year", "month", "day", "hour", "minute", "second", "millisecond", "offset", "epochMilliseconds", "weekYear", "week", "years", "months", "weeks", "days", "hours", "minutes", "seconds", "milliseconds",
    ]
    private static let texts = [
        "2026-12-16", "2024-02-29", "2026-02-29", "0001-01-01", "9999-12-31", "13:45", "13:45:10.250", "24:00", "2026-12-16T13:45", "2026-12-16T13:45:10Z", "2026-12-16T13:45+02:00", "2026-W53", "2025-W53", "2026-12",
        "P1M", "P1Y2M3DT4H", "-PT30M", "PT0.5S", "+02:00", "-23:59", "+24:00", "Z", "", "12", "3.5m", "1,000", "5%", "-7", "1e400", "x",
    ]
    private static let integers: [Int64] = [0, 1, -1, 2, 5, 12, 13, 23, 24, 29, 31, 52, 53, 59, 60, 366, 999, 1000, 2024, 2026, 9999, 10000, 86400, -86400, 1_700_000_000_000, .max, .min]
    private static let floats: [Double] = [0.5, -0.5, 12, 2026, 59.9995, 0.0004, 1e18, 1e300, .infinity, 3600.25]
    private static let units: [GesQuantityUnit] = [.none, .none, .second, .second, .meter]

    func testConstantsHaveTheValuesOfTheRuntime() throws {
        var random = Random()
        var counts: [GesConstantKind: Int] = [:]
        let place = GesSourceLocation(sourceName: "test")
        for _ in 0..<100_000 {
            let (found, expected) = try draw(&random, 2)
            guard isEqual(found, expected) else { return XCTFail("\(found) is not \(expected)") }
            counts[found.kind, default: 0] += 1
            XCTAssertEqual(GesTemporalConstants.offset(found), GesTemporalOperations.offset(expected), "\(found)")
            let literal = GesExpression(.literal(found), place)
            if let cast = GesConstantFolding.evaluate(GesExpression(.cast(literal, "number"), place)) { XCTAssertTrue(isEqual(cast, GesCasts.number(expected)), "\(found)") }
            let (exponent, power) = self.literal(&random)
            if let folded = GesConstantFolding.evaluate(GesExpression(.binary(.power, literal, GesExpression(.literal(exponent), place)), place)) {
                XCTAssertTrue(isEqual(folded, GesMath.arithmetic(.power, expected, power)), "\(found) ** \(exponent)")
            }
        }
        for (_, kind) in Self.types { XCTAssertGreaterThan(counts[kind] ?? 0, 100, "\(kind)") }
    }

    private func draw(_ random: inout Random, _ depth: Int) throws -> Pair {
        if depth == 0 || random.below(4) == 0 { return literal(&random) }
        let (type, kind) = random.element(Self.types)
        if random.below(3) == 0 {
            let source = try draw(&random, depth - 1)
            return (GesTemporalConstants.cast(source.constant, kind), GesTemporalOperations.cast(source.value, GesDataConstruction.temporalKind(type)!))
        }
        // Most random label lists fit no form, so every second one is a usual one.
        let labels = random.below(2) == 0 ? (0..<random.below(5)).map { _ in random.element(Self.labels) } : usual(type, &random)
        var arguments: [Pair] = []
        for (index, label) in labels.enumerated() {
            var argument = label == "_" || label == "offset" ? try draw(&random, depth - 1) : literal(&random)
            if labels.count > 1, label != "offset", random.below(8) != 0, labels.count > 2 || type != "instant" && type != "dateTime" {
                let isYear = label == "year" || label == "weekYear" || index == 0 && type != "time" && type != "duration"
                let part = Int64(isYear ? 1 + random.below(9998) : random.below(32))
                argument = (.integer(part), .integer(part))
            }
            arguments.append(argument)
        }
        return (GesTemporalConstants.construct(kind, type, labels, arguments.map(\.constant)), try GesDataConstruction.create(type, labels, arguments.map(\.value), nil))
    }

    private func usual(_ type: String, _ random: inout Random) -> [String] {
        switch type {
        case "instant": random.element([["_", "offset"], ["_", "_", "offset"], ["epochMilliseconds"]])
        case "dateTime": random.element([["_", "_"], ["_", "offset"], ["_", "_", "_", "_", "_"], ["year", "month", "day", "hour", "minute", "second", "millisecond"]])
        case "date": random.element([["_", "_", "_"], ["year", "month", "day"], ["_", "offset"]])
        case "time": random.element([["_", "_"], ["hour", "minute", "second"], ["_", "_", "_", "_"], ["_", "offset"]])
        case "yearWeek": random.element([["_", "_"], ["weekYear", "week"]])
        case "yearMonth": random.element([["_", "_"], ["year", "month"]])
        default: random.element([["months", "days"], ["hours", "minutes", "seconds"], ["years"], ["weeks", "milliseconds"], []])
        }
    }

    private func literal(_ random: inout Random) -> Pair {
        let unit = random.element(Self.units)
        switch random.below(7) {
        case 0: return (.nothing, .nothing)
        case 1:
            let ratio = random.element(Self.floats)
            return (.percentage(ratio), .percentage(ratio))
        case 2, 3:
            let text = random.element(Self.texts)
            return (.text(text), .text(text))
        case 4:
            let number = random.element(Self.floats)
            return (.float(number, unit: unit), .float(number, unit: unit))
        default:
            let number = random.element(Self.integers)
            return (.integer(number, unit: unit), .integer(number, unit: unit))
        }
    }

    private func isEqual(_ constant: GesConstant, _ value: GesValue) -> Bool {
        guard String(describing: constant.kind) == String(describing: value.valueKind), constant.unit == value.unit else { return false }
        switch constant.kind {
        case .nothing: return true
        case .integer: return constant.integerValue == value.integerValue
        case .float, .percentage: return constant.number.bitPattern == value.asNumber.bitPattern
        case .text: return constant.textValue == value.textValue
        case .duration: return constant.durationParts! == (value.durationMonths, value.durationDays, value.temporalCount)
        default: return constant.temporalCount == value.temporalCount
        }
    }
}
