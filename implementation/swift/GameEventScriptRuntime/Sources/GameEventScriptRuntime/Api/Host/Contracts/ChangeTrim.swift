// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Trims the Texts in the operand of a change request by the types of the state's schema (specs/Network.md#trimmed-text).
enum GesChangeTrim {
    // The value with its Texts trimmed as its declared types say, matched to one of them as encoding matches it; nil when nothing
    // changes, so also for a value that fits no type, an unknown field and a handle.
    static func value(_ alternatives: [GesResolvedType], _ value: GesValue) -> GesValue? {
        if value.valueKind == .text {
            guard let type = alternatives.first(where: { $0.kind == .text }), !type.untrimmed, let text = value.textValue else { return nil }
            let scalars = text.unicodeScalars
            guard let first = scalars.first, let last = scalars.last, GesTextSplit.whitespace(first) || GesTextSplit.whitespace(last) else { return nil }
            return .text(GesSchemaValues.trimText(text))
        }
        if value.valueKind == .list {
            guard let list = alternatives.first(where: { $0.kind == .list && $0.element != nil }) else { return nil }
            let items = value.asList
            var changed: [GesValue]?
            for index in items.indices {
                guard let item = Self.value(list.element!, items[index]) else { continue }
                if changed == nil { changed = Array(items) }
                changed![index - items.startIndex] = item
            }
            return changed.map { .list($0) }
        }
        if value.isFailure {
            // A failure keeps its tag; the Texts of its details follow the schema that its alternative names for them.
            guard !value.failureDetails.isNothing, let details = GesSchemaRules.failureType(alternatives)?.details else { return nil }
            return Self.value(details, value.failureDetails).map { .makeFailure(value.failureTagName!, $0) }
        }
        if value.externalValue != nil { return nil }
        guard let fields = value.asMap else { return nil }
        if value.customTypeName == nil && fields.textCount == 0 {
            guard let map = alternatives.first(where: { $0.kind == .map && $0.handle != nil && $0.element != nil }) else { return nil }
            var changed: [GesValue]?
            for index in 0..<fields.length { change(&changed, fields, index, Self.value(map.element!, fields.value(at: index))) }
            return changed.map { rebuilt(value, fields, $0) }
        }
        for type in alternatives where type.kind == .reference {
            // Only one schema fits a Record; of several a Map takes the first that declares each of its keys.
            if let name = value.customTypeName {
                if !GesText.scalarEqual(name, type.referenceName) { continue }
            } else if alternatives.count > 1 && !declaresAll(type.reference!, fields) {
                continue
            }
            return record(type.reference!, value)
        }
        return nil
    }

    // The same for an element of the List among the types of its field.
    static func element(_ alternatives: [GesResolvedType], _ value: GesValue) -> GesValue? {
        guard let list = alternatives.first(where: { $0.kind == .list && $0.element != nil }) else { return nil }
        return Self.value(list.element!, value)
    }

    // The same for a Record of the schema or a Map of its fields.
    static func record(_ schema: GesResolvedDeclaration, _ value: GesValue) -> GesValue? {
        if value.externalValue != nil { return nil }
        guard let fields = value.asMap else { return nil }
        if let name = value.customTypeName, !GesText.scalarEqual(name, schema.name) { return nil }
        var changed: [GesValue]?
        for field in schema.fields {
            if let index = fields.indexOfKey(field.name) { change(&changed, fields, index, Self.value(field.alternatives, fields.value(at: index))) }
        }
        return changed.map { rebuilt(value, fields, $0) }
    }

    private static func change(_ changed: inout [GesValue]?, _ map: GesValueMap, _ index: Int, _ value: GesValue?) {
        guard let value else { return }
        if changed == nil { changed = (0..<map.length).map { map.value(at: $0) } }
        changed![index] = value
    }

    private static func rebuilt(_ value: GesValue, _ map: GesValueMap, _ values: [GesValue]) -> GesValue {
        if let name = value.customTypeName { return .record(typeName: name, fields: map.withValues(values)) }
        return .map(map.withValues(values))
    }

    private static func declaresAll(_ schema: GesResolvedDeclaration, _ fields: GesValueMap) -> Bool {
        if fields.textCount < fields.length { return false }
        for index in 0..<fields.length where !schema.fields.contains(where: { GesText.scalarEqual($0.name, fields.key(at: index)) }) { return false }
        return true
    }
}
