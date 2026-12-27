// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime

enum ConformanceExecutionError: Error { case invalidInput(String) }

extension Input {
    func required(_ key: String) throws -> Input {
        guard let value = self[key] else { throw ConformanceExecutionError.invalidInput("Missing \(key)") }
        return value
    }

    func text(_ key: String) throws -> String {
        guard let value = self[key]?.stringValue ?? self[key]?.numberValue else { throw ConformanceExecutionError.invalidInput("Expected scalar \(key)") }
        return value
    }

    func values(_ key: String) -> [Input] { self[key]?.arrayValue ?? [] }
}

enum RuntimeValues {
    static func unit(_ node: Input) throws -> GesQuantityUnit {
        switch node["unit"]?.stringValue?.replacingOccurrences(of: ":", with: "") {
        case nil, "none": return .none
        case "m": return .meter
        case "s": return .second
        case "°": return .degree
        case let name?:
            guard let unit = GesQuantityUnit(rawValue: name) else { throw ConformanceExecutionError.invalidInput("Unknown unit") }
            return unit
        }
    }

    static func parseNumber(_ text: String) throws -> Double {
        switch text {
        case "NaN": return .nan
        case "Infinity": return .infinity
        case "-Infinity": return -.infinity
        default:
            guard let value = Double(text) else { throw ConformanceExecutionError.invalidInput("Invalid Binary64") }
            return value
        }
    }

    static func integer(_ text: String) throws -> Int64 {
        guard let value = Int64(text) else { throw ConformanceExecutionError.invalidInput("Invalid Int64") }
        return value
    }

    static func signature(_ node: Input) throws -> GesMessageSignature { try GesMessageSignature(name: node.text("name"), parameters: node.values("parameters").map { $0.stringValue }) }

    static func decodeMessage(_ node: Input) throws -> GameEventScriptMessage {
        let arguments = try node.values("args").map { argument in try GesMessageArgument(name: argument["name"]?.stringValue, value: decode(argument.required("value"))) }
        return try GameEventScriptMessage(name: node.text("name"), arguments: arguments, tags: node.values("tags").compactMap(\.stringValue))
    }

    // A lowercase hexadecimal digit of the Bytes transport.
    private static func hexDigit(_ byte: UInt8) throws -> UInt8 {
        switch byte {
        case 48...57: return byte - 48
        case 97...102: return byte - 87
        default: throw ConformanceExecutionError.invalidInput("Invalid bytes")
        }
    }

    // Validation reads handle text without importing the Runtime.
    static func checkHandle(_ text: String) throws { _ = try GesHandle(parsing: text) }

    // The value of a date or time transport value's ISO text.
    private static func temporal<Value>(_ node: Input, _ name: String, _ read: (String) -> Value?) throws -> Value {
        guard let value = read(try node.text("value")) else { throw ConformanceExecutionError.invalidInput("Invalid \(name) text.") }
        return value
    }

    static func decode(_ node: Input, mutateSource: Bool = false) throws -> GesValue {
        let type = try node.text("type")
        let unit = try unit(node)
        switch type {
        case ":Nothing": return .nothing
        case ":Failure": return try .failure(node.text("tag"), details: node["details"].map { try decode($0) } ?? .nothing)
        case ":Boolean": return .boolean(node["value"]?.boolValue == true || node["value"]?.stringValue == "true")
        case ":Number.int64", ":Quantity.int64": return try .integer(integer(node.text("value")), unit: unit)
        case ":Number.binary64", ":Quantity.binary64": return try .float(parseNumber(node.text("value")), unit: unit)
        case ":Percentage": return try .percentage(parseNumber(node.text("value")))
        case ":Text": return try .text(node.text("value"))
        case ":Tag": return try .tag(node.text("value"))
        case ":Handle": return .handle(try GesHandle(parsing: node.text("value")))
        case ":Type": return .type(try GesTypeReference(parsing: node.text("value")))
        case ":Instant": return .instant(try temporal(node, "Instant", GesInstant.init))
        case ":DateTime": return .dateTime(try temporal(node, "DateTime", GesDateTime.init))
        case ":Date": return .date(try temporal(node, "Date", GesDate.init))
        case ":Time": return .time(try temporal(node, "Time", GesTime.init))
        case ":YearWeek": return .yearWeek(try temporal(node, "YearWeek", GesYearWeek.init))
        case ":YearMonth": return .yearMonth(try temporal(node, "YearMonth", GesYearMonth.init))
        case ":Duration": return .duration(try temporal(node, "Duration", GesDuration.init))
        case ":HandlerSet":
            guard let set = try GesValue(strictLiteral: node.text("value")), set.valueKind == .handlerSet else { throw ConformanceExecutionError.invalidInput("Invalid handler set text.") }
            return set
        case ":Handler":
            guard let handler = try GesValue(strictLiteral: node.text("value")), handler.valueKind == .handler else { throw ConformanceExecutionError.invalidInput("Invalid handler text.") }
            return handler
        case ":Vector": return try .vector(x: parseNumber(node.text("x")), y: parseNumber(node.text("y")), z: parseNumber(node.text("z")), unit: unit)
        case ":Point": return try .point(x: parseNumber(node.text("x")), y: parseNumber(node.text("y")), z: parseNumber(node.text("z")), unit: unit)
        case ":List":
            var items = try node.values("items").map { try decode($0) }
            let result = GesValue.list(items)
            if mutateSource && !items.isEmpty { items[0] = .nothing }
            return result
        case ":Bytes":
            let text = Array(try node.text("value").utf8)
            guard text.count % 2 == 0 else { throw ConformanceExecutionError.invalidInput("Invalid bytes") }
            return .bytes(try stride(from: 0, to: text.count, by: 2).map { try hexDigit(text[$0]) << 4 | hexDigit(text[$0 + 1]) })
        case ":Dice":
            var rolls = try node.values("rolls").map { value in
                guard let result = Int32(value.numberValue ?? value.stringValue ?? "") else { throw ConformanceExecutionError.invalidInput("Invalid roll") }
                return result
            }
            let result = GesValue.dice(rolls)
            if mutateSource && !rolls.isEmpty { rolls[0] = .min }
            return result
        case ":Range.int64": return try .integerRange(from: integer(node.text("from")), to: integer(node.text("to")), step: integer(node.text("step")))
        case ":Range.binary64": return try .floatRange(from: parseNumber(node.text("from")), to: parseNumber(node.text("to")), step: parseNumber(node.text("step")))
        case ":Message": return try .message(decodeMessage(node.required("message")))
        case ":Box" where node["entries"] == nil:
            // A shape of the geometry library: unitless Points and the unit of the whole shape. A Record of that name has entries.
            return GesBox(try unitlessPoint(node.required("lower")), try unitlessPoint(node.required("upper"))).value(unit: unit)
        case ":Poly" where node["entries"] == nil:
            return GesPoly(try node.values("points").map(unitlessPoint)).value(unit: unit)
        case ":Disc" where node["entries"] == nil:
            return GesDisc(center: try unitlessPoint(node.required("center")), radius: try parseNumber(node.text("radius"))).value(unit: unit)
        case ":Map" where node.values("entries").contains(where: { $0["handle"] != nil }):
            // A Map with handle keys; Text keys may accompany them.
            let nodes = node.values("entries")
            var handles = Set<GesHandle>()
            let keys = try nodes.map { entry -> GesValue in
                guard let text = entry["handle"]?.stringValue else { return .text(try entry.text("key")) }
                let handle = try GesHandle(parsing: text)
                guard handles.insert(handle).inserted else { throw ConformanceExecutionError.invalidInput("Duplicate map key") }
                return .handle(handle)
            }
            return try .map(keyValues: keys, values: nodes.map { try decode($0.required("value")) })
        default:
            let nodes = node.values("entries")
            var keys = try nodes.map { try $0.text("key") }
            var values = try nodes.map { try decode($0.required("value")) }
            if type != ":Map", let form = node["form"] { return try RecordForms.build(form, absent: node["absent"], typeName: String(type.dropFirst()), keys: keys, values: values) }
            let result = type == ":Map" ? GesValue.map(keys: keys, values: values) : GesValue.record(typeName: String(type.dropFirst()), keys: keys, values: values)
            if mutateSource && !keys.isEmpty {
                keys[0] = "mutated"
                values[0] = .nothing
            }
            return result
        }
    }

}

extension RuntimeValues {
    static func numberText(_ value: Double) -> String {
        if value.isNaN { return "NaN" }
        if value == .infinity { return "Infinity" }
        if value == -.infinity { return "-Infinity" }
        return String(value)
    }

    static func encodeMessage(_ value: GameEventScriptMessage) throws -> [String: Any] {
        ["name": value.name, "tags": value.tags, "args": try (0..<value.arguments.count).map { ["name": value.arguments.nameAt($0), "value": try encode(value.arguments[$0])] as [String: Any] }]
    }

    private static func unitlessPoint(_ node: Input) throws -> GesPoint {
        guard try node.text("type") == ":Point", node["unit"] == nil else { throw ConformanceExecutionError.invalidInput("A geometry point is a unitless :Point.") }
        return GesPoint(x: try parseNumber(node.text("x")), y: try parseNumber(node.text("y")), z: try parseNumber(node.text("z")))
    }

    private static func unitless(_ point: GesPoint) -> [String: Any] { ["type": ":Point", "x": numberText(point.x), "y": numberText(point.y), "z": numberText(point.z)] }

    // A Box, Poly or Disc of the geometry library; its unit is no public property, so it is read by reflection.
    private static func geometry(_ value: GesValue) -> [String: Any]? {
        guard let external = value.externalValue, let unit = Mirror(reflecting: external).children.first(where: { $0.label == "unit" })?.value as? GesQuantityUnit else { return nil }
        var result: [String: Any]
        if let box = GesBox(value, unit: unit) {
            result = ["type": ":Box", "lower": unitless(box.min), "upper": unitless(box.max)]
        } else if let poly = GesPoly(value, unit: unit) {
            result = ["type": ":Poly", "points": poly.points.map(unitless)]
        } else if let disc = GesDisc(value, unit: unit) {
            result = ["type": ":Disc", "center": unitless(disc.center), "radius": numberText(disc.radius)]
        } else {
            return nil
        }
        if unit != .none { result["unit"] = ":" + String(describing: unit) }
        return result
    }

    static func encode(_ value: GesValue) throws -> [String: Any] {
        if let geometry = geometry(value) { return geometry }
        var result: [String: Any]
        switch value.valueKind {
        case .nothing:
            guard let tag = value.failureTag else { return ["type": ":Nothing"] }
            let details = value.failureDetails
            return details.isNothing ? ["type": ":Failure", "tag": tag] : ["type": ":Failure", "tag": tag, "details": try encode(details)]
        case .boolean: return ["type": ":Boolean", "value": value.asBoolean ? "true" : "false"]
        case .text, .tag: return ["type": value.valueKind == .text ? ":Text" : ":Tag", "value": value.textValue ?? ""]
        case .handle: return ["type": ":Handle", "value": value.handleValue!.description]
        case .type: return ["type": ":Type", "value": value.typeReference!.text]
        case .instant: return ["type": ":Instant", "value": value.instantValue!.description]
        case .dateTime: return ["type": ":DateTime", "value": value.dateTimeValue!.description]
        case .date: return ["type": ":Date", "value": value.dateValue!.description]
        case .time: return ["type": ":Time", "value": value.timeValue!.description]
        case .yearWeek: return ["type": ":YearWeek", "value": value.yearWeekValue!.description]
        case .yearMonth: return ["type": ":YearMonth", "value": value.yearMonthValue!.description]
        case .duration: return ["type": ":Duration", "value": value.durationValue!.description]
        case .handlerSet: return ["type": ":HandlerSet", "value": value.toText]
        case .handler: return ["type": ":Handler", "value": value.toText]
        case .integer, .float:
            result = ["type": (value.unit == .none ? ":Number." : ":Quantity.") + (value.valueKind == .integer ? "int64" : "binary64"), "value": value.valueKind == .integer ? String(value.integerValue!) : numberText(value.asNumber)]
        case .percentage: return ["type": ":Percentage", "value": numberText(value.asNumber)]
        case .dice: return ["type": ":Dice", "rolls": value.diceRolls ?? []]
        case .bytes:
            let digits = Array("0123456789abcdef")
            return ["type": ":Bytes", "value": String((value.bytesValue ?? []).flatMap { [digits[Int($0 >> 4)], digits[Int($0 & 15)]] })]
        case .list: return ["type": ":List", "items": try (value.listValue ?? []).map(encode)]
        case .message: return ["type": ":Message", "message": try encodeMessage(value.messageValue!)]
        case .vector, .point:
            let v = (x: value.x, y: value.y, z: value.z)
            result = ["type": value.valueKind == .vector ? ":Vector" : ":Point", "x": numberText(v.x), "y": numberText(v.y), "z": numberText(v.z)]
        case .range:
            if let r = value.integerRangeValue { return ["type": ":Range.int64", "from": String(r.from), "to": String(r.to), "step": String(r.step)] }
            let r = value.floatRangeValue!
            return ["type": ":Range.binary64", "from": numberText(r.from), "to": numberText(r.to), "step": numberText(r.step)]
        default:
            return [
                "type": value.valueKind == .map ? ":Map" : ":" + (value.customTypeName ?? ""),
                "entries": try value.materializedMap().map { map in
                    try (0..<map.length).map { index -> [String: Any] in
                        if let handle = map.handleKey(at: index) { return ["handle": handle.description, "value": try encode(map.value(at: index))] }
                        return ["key": map.key(at: index), "value": try encode(map.value(at: index))]
                    }
                } ?? [],
            ]
        }
        if value.unit != .none { result["unit"] = ":" + String(describing: value.unit) }
        return result
    }
}
