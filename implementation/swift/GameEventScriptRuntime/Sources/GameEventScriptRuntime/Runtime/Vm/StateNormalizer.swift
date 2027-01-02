// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// One normalization of a state, whose meaning GesSchemaValues.normalizeState describes. It keeps the steps to the value it
// stands at, so that only an error writes a path, and one buffer for the fields of the records around it, so that a Record takes
// just what it holds.
final class GesStateNormalizer {
    private let declarations: [String: GesResolvedDeclaration]
    private let derive: Bool
    private let raw: GesSchemaSet.Names?
    // Field names, and nil for an element of a List or Map.
    private var path: [String?] = []
    // The values the records being built hold, and for each of their fields in schema order the place of its value there, or -1;
    // before a field is read, its place in the given Record.
    private var values: [GesValue] = []
    private var places: [Int] = []

    init(_ declarations: [String: GesResolvedDeclaration], derive: Bool, raw: GesSchemaSet.Names?) {
        self.declarations = declarations
        self.derive = derive
        self.raw = raw
        path.reserveCapacity(8)
        values.reserveCapacity(16)
        places.reserveCapacity(32)
    }

    func record(_ schema: GesResolvedDeclaration, _ value: GesValue, _ chosen: GesUnionChoices?) throws -> GesValue {
        guard let given = value.asMap else { throw error(GesWireError.typeMismatch) }
        let fields = schema.fields
        let (first, held) = (places.count, values.count)
        defer {
            places.removeSubrange(first...)
            values.removeSubrange(held...)
        }
        locate(schema, fields, given, first)
        for index in fields.indices {
            let place = places[first + index]
            places[first + index] = -1
            var state: GesValue?
            if place >= 0 {
                state = given.value(at: place)
            } else if fields[index].defaultValue != nil {
                state = GesSchemaValues.heldState(schema, fields[index], given)
            }
            let isOptional = fields[index].marker == .optional
            if state == nil {
                if isOptional { continue }
                guard raw == nil && GesSchemaRules.keepsNothing(fields[index]) else {
                    path.append(fields[index].name)
                    throw error(GesWireError.missingField)
                }
                state = .nothing
            }
            let given = state!
            if isOptional && given.isNothing && !GesSchemaValues.keepsFailure(fields[index].alternatives, given) { continue }
            path.append(fields[index].name)
            let normalized = try self.value(fields[index].alternatives, GesSchemaValues.fillState(fields[index], given), chosen?.findField(fields[index].name))
            path.removeLast()
            places[first + index] = values.count
            values.append(normalized)
        }
        let count = values.count - held
        return derive && !schema.computed.isEmpty ? derived(schema, fields, first, count) : built(schema, fields, first, count)
    }

    // Finds the fields in the given Record in one walk, as its Text keys stand in the same canonical order.
    private func locate(_ schema: GesResolvedDeclaration, _ fields: [GesResolvedField], _ given: GesValueMap, _ first: Int) {
        for _ in fields.indices { places.append(-1) }
        var key = 0
        let keys = given.textCount
        for index in schema.canonicalFieldOrder {
            while key < keys {
                if GesText.scalarEqual(given.key(at: key), fields[index].name) {
                    places[first + index] = key
                    key += 1
                    break
                }
                if !GesText.scalarLess(given.key(at: key), fields[index].name) { break }
                key += 1
            }
        }
    }

    // The fields from the buffer in the canonical order of their names.
    private func built(_ schema: GesResolvedDeclaration, _ fields: [GesResolvedField], _ first: Int, _ count: Int) -> GesValue {
        var keys: [String] = []
        var held: [GesValue] = []
        keys.reserveCapacity(count)
        held.reserveCapacity(count)
        for index in schema.canonicalFieldOrder {
            let place = places[first + index]
            if place < 0 { continue }
            keys.append(fields[index].name)
            held.append(values[place])
        }
        return .record(typeName: schema.name, fields: GesValueMap(canonicalKeys: keys, values: held))
    }

    private func derived(_ schema: GesResolvedDeclaration, _ fields: [GesResolvedField], _ first: Int, _ count: Int) -> GesValue {
        var keys: [String] = []
        var held: [GesValue] = []
        keys.reserveCapacity(count + schema.computed.count)
        held.reserveCapacity(count + schema.computed.count)
        for index in fields.indices {
            let place = places[first + index]
            if place < 0 { continue }
            keys.append(fields[index].name)
            held.append(values[place])
        }
        for field in schema.computed { GesSchemaValues.derive(field.name, field.kind, field.unit, field.expression, &keys, &held) }
        return .record(typeName: schema.name, keys: keys, values: held)
    }

    // The value of a field that stands alone.
    func field(_ field: GesResolvedField, _ value: GesValue) throws -> GesValue {
        path.append(field.name)
        return try self.value(field.alternatives, value, nil)
    }

    // Nested Records normalize against their schema, chosen by the Record's name among the alternatives; Lists and Map
    // values normalize element by element. A value takes the alternative a check chose for it, and an unchecked Map the first
    // that holds it.
    func value(_ alternatives: [GesResolvedType], _ value: GesValue, _ chosen: GesUnionChoices?) throws -> GesValue {
        if value.isNothing {
            guard value.isFailure else { return value }
            guard let reasons = GesSchemaRules.failureType(alternatives) else { return .nothing }
            let described = value.failureDetails
            if described.isNothing { return value }
            guard let details = reasons.details else { return .makeFailure(value.failureTagName!, described.withoutFailures) }
            path.append("details")
            let normalized = try self.value(details, described, chosen?.findField("details"))
            path.removeLast()
            return .makeFailure(value.failureTagName!, normalized)
        }
        var taken = chosen?.chosen(alternatives)
        if let raw, GesSchemaValues.takesMapInSeveral(alternatives, value) { taken = alternatives.first { GesSchemaValueCheck.holds($0, value, raw) } }
        if let taken {
            if let converted = try converted(taken, value, chosen) { return converted }
        } else {
            for type in alternatives {
                if let converted = try converted(type, value, chosen) { return converted }
            }
        }
        // A field that only takes Records accepts no other value; other values are hashed as they are.
        if value.asMap == nil && alternatives.allSatisfy({ $0.kind == .reference }) { throw error(GesWireError.typeMismatch) }
        return value.withoutFailures
    }

    // The value as one type normalizes it, or nil where the type holds no values of its own or does not take this one.
    private func converted(_ type: GesResolvedType, _ value: GesValue, _ chosen: GesUnionChoices?) throws -> GesValue? {
        switch type.kind {
        case .reference:
            guard let reference = type.reference, value.asMap != nil else { return nil }
            var declaration = reference
            if let name = value.customTypeName, name != reference.name, let named = declarations[name] { declaration = named }
            return declaration.kind == .schema && !declaration.isAbstract ? try record(declaration, value, chosen) : nil
        case .list:
            guard let element = type.element, let items = value.listValue else { return nil }
            path.append(nil)
            var normalized: [GesValue] = []
            normalized.reserveCapacity(items.count)
            for item in items { normalized.append(try self.value(element, item, chosen?.findElement(normalized.count))) }
            path.removeLast()
            return .list(normalized)
        case .map:
            guard let element = type.element, value.customTypeName == nil, let map = value.asMap else { return nil }
            path.append(nil)
            var normalized: [GesValue] = []
            normalized.reserveCapacity(map.length)
            for index in 0..<map.length { normalized.append(try self.value(element, map.value(at: index), chosen?.findValue(map, index))) }
            path.removeLast()
            return .map(map.withValues(normalized))
        default:
            return nil
        }
    }

    private func error(_ code: String) -> GesWireError {
        var text = ""
        for step in path {
            guard let step else {
                text += "[]"
                continue
            }
            if !text.isEmpty { text += "." }
            text += step
        }
        return GesWireError(code: code, path: text)
    }
}

extension GesUnionChoices {
    // The value of the entry at an index of a Map.
    func findValue(_ map: GesValueMap, _ index: Int) -> GesUnionChoices? {
        (map.handleKey(at: index).map(findEntry) ?? findElement(index))?.findField("value")
    }
}
