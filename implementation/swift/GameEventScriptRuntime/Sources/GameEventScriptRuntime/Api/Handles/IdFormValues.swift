// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The value side of the form: the canonical text of a value and the value of a text. Accepting a text needs no value.
extension GesIdForm {
    /// The canonical text of a value.
    /// - Throws: `GesIdError` when the form does not take it.
    func text(_ value: GesValue) throws -> String {
        var output = ""
        if isSet {
            try writeSet(0, value, &output)
            return output
        }
        if let name = value.customTypeName, name != recordName { throw GesIdError("a :\(name) is no :\(recordName)") }
        guard value.externalValue == nil, let given = try value.materializedMap() else { throw GesIdError("it takes a Map or a :\(recordName)") }
        try checkNames(given)
        output = "{"
        var index = 0
        while index < nodes.count {
            let value = held(given, index)
            if !value.isNothing {
                if output.utf8.count > 1 { output += "," }
                output += "\"" + infos[index].name + "\":"
                if nodes[index].kind == .list { try writeSet(index, value, &output) } else { try writeScalar(index, value, &output) }
            } else if !nodes[index].optional {
                throw GesIdError("'\(infos[index].path)' is missing")
            }
            index = nodes[index].next
        }
        return output + "}"
    }

    private func checkNames(_ given: GesValueMap) throws {
        for key in 0..<given.length {
            let name = given.key(at: key)
            if field(name) == nil { throw GesIdError("':\(recordName)' has no field '\(name)'") }
        }
    }

    // The node of a field; an element of a List is none.
    private func field(_ name: String) -> Int? {
        var index = 0
        while index < nodes.count {
            if GesText.scalarEqual(infos[index].name, name) { return index }
            index = nodes[index].next
        }
        return nil
    }

    private func given(_ map: GesValueMap, _ name: String) -> GesValue? {
        for key in 0..<map.length where GesText.scalarEqual(map.key(at: key), name) { return map.value(at: key) }
        return nil
    }

    // The value a Map gives a field, or for none and nothing its default: a literal, or the value of the sibling it names.
    private func held(_ map: GesValueMap, _ index: Int) -> GesValue {
        if let value = given(map, infos[index].name), !value.isNothing { return value }
        guard let fallback = infos[index].defaultValue else { return .nothing }
        if fallback.kind != .field {
            return GesSchemaValues.literal(fallback, integer: nodes[index].kind == .integer, percentage: infos[index].valueKind == .percentage, unit: infos[index].unit)
        }
        return field(fallback.name).map { held(map, $0) } ?? .nothing
    }

    private func writeSet(_ index: Int, _ value: GesValue, _ output: inout String) throws {
        guard value.valueKind == .list else { throw GesIdError("\(place(index)) takes a List") }
        let element = index + 1
        var count: Int64 = 0
        output += "["
        if nodes[element].kind == .text || nodes[element].kind == .tag {
            let names = try value.asList.map { try name(element, $0) }.sorted(by: GesText.scalarLess)
            for (position, name) in names.enumerated() where position == 0 || !GesText.scalarEqual(names[position - 1], name) {
                if count > 0 { output += "," }
                output += GesJson.quoted(name)
                count += 1
            }
        } else {
            let steps = try value.asList.map { try order(element, $0) }.sorted()
            for (position, step) in steps.enumerated() where position == 0 || steps[position - 1] != step {
                if count > 0 { output += "," }
                output += number(element, step)
                count += 1
            }
        }
        if count > nodes[index].maxCount { throw GesIdError("\(place(index)) holds \(count) different elements, more than \(nodes[index].maxCount)") }
        output += "]"
    }

    private func writeScalar(_ index: Int, _ value: GesValue, _ output: inout String) throws {
        switch nodes[index].kind {
        case .boolean:
            guard value.valueKind == .boolean else { throw GesIdError("\(place(index)) takes a Boolean") }
            output += value.asBoolean ? "true" : "false"
        case .text, .tag: output += GesJson.quoted(try name(index, value))
        default: output += number(index, try order(index, value))
        }
    }

    // A Text within its maximum, or the name of one of the tags.
    private func name(_ index: Int, _ value: GesValue) throws -> String {
        let text = value.asText
        if nodes[index].kind == .tag {
            guard value.valueKind == .tag else { throw GesIdError("\(place(index)) takes a Tag") }
            if !infos[index].tags.contains(text) { throw GesIdError("\(place(index)) does not take #\(text)") }
            return text
        }
        guard value.valueKind == .text else { throw GesIdError("\(place(index)) takes a Text") }
        if Int64(text.utf8.count) > nodes[index].maxCount { throw GesIdError("\(place(index)) is longer than \(nodes[index].maxCount) bytes") }
        return text
    }

    // The index of a number in its range, rounded to the step as a field of the type is.
    private func order(_ index: Int, _ value: GesValue) throws -> UInt64 {
        let node = nodes[index]
        let info = infos[index]
        let percent = value.valueKind == .percentage
        let isNumber = value.valueKind == .integer || value.valueKind == .float || percent
        if !isNumber || percent != (info.valueKind == .percentage) || value.unit != info.unit {
            let taken: String
            switch info.valueKind {
            case .quantity: taken = "Quantity in " + info.unit.suffix
            case .percentage: taken = "Percentage"
            default: taken = "Number without a unit"
            }
            throw GesIdError("\(place(index)) takes a \(taken)")
        }
        if node.kind == .integer {
            guard let whole = value.integerValue ?? GesNumber.exactInteger(value.asNumber) else { throw GesIdError("\(place(index)) takes a whole number") }
            if !Self.inRange(node, whole) { throw GesIdError("\(place(index)) lies outside its range") }
            return UInt64(bitPattern: whole) &- UInt64(bitPattern: node.lower)
        }
        if !Self.inRange(node, value.asNumber) { throw GesIdError("\(place(index)) lies outside its range") }
        return try GesSchemaNumbers.index(node, value.asNumber, "")
    }

    private func number(_ index: Int, _ order: UInt64) -> String {
        let node = nodes[index]
        if node.kind == .integer { return String(Int64(bitPattern: order &+ UInt64(bitPattern: node.lower))) }
        return GesNumber.format(GesSchemaNumbers.value(node, order).value)
    }

    private func place(_ index: Int) -> String {
        let path = infos[index].path
        return path.isEmpty ? "it" : path == "[]" ? "an element" : "'\(path)'"
    }

    /// The value an accepted text spells, as a field of the type would decode it: a List, or a Record whose absent fields are
    /// nothing.
    func value(_ text: String) throws -> GesValue {
        let json = try GesJson.read(text, decimals: true)
        return isSet ? typed(0, json) : try record(json)
    }

    /// The canonical spelling of a text that is JSON of a value the form takes in another spelling; nil for any other text.
    func spelling(_ text: String) -> String? {
        if text.utf16.count > Self.largestLength { return nil }
        return try? self.text(value(text))
    }

    private func record(_ json: GesValue) throws -> GesValue {
        guard json.valueKind == .map, let given = json.asMap else { throw GesIdError("it takes an object") }
        try checkNames(given)
        var fields: [(key: String, value: GesValue)] = []
        var index = 0
        while index < nodes.count {
            fields.append((infos[index].name, self.given(given, infos[index].name).map { typed(index, $0) } ?? .nothing))
            index = nodes[index].next
        }
        return .record(typeName: recordName, fields)
    }

    // A JSON value as the kind and unit its node has; one of another JSON type stays and is refused by the writer.
    private func typed(_ index: Int, _ json: GesValue) -> GesValue {
        let kind = nodes[index].kind
        switch json.valueKind {
        case .list where kind == .list:
            return .list(json.asList.map { typed(index + 1, $0) })
        case .text where kind == .tag:
            return (try? .tag(json.asText)) ?? json
        case .integer where infos[index].valueKind == .percentage, .float where infos[index].valueKind == .percentage:
            return .percentage(json.asNumber)
        case .integer where kind == .integer:
            return .integer(json.asInteger, unit: infos[index].unit)
        case .integer where kind == .quantized, .float where kind == .integer || kind == .quantized:
            return .float(json.asNumber, unit: infos[index].unit)
        default:
            return json
        }
    }
}

/// A value that an id form does not take; the message says why, as the end of a sentence.
struct GesIdError: Error {
    let message: String

    init(_ message: String) { self.message = message }
}
