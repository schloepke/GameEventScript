// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

// The forms of an input Record the runner may name (specs/Conformance/MarkdownFormat.md#portable-message-and-value-shape): `lazy` builds a
// lazy Record over an adapter-owned source of the entries, with `absent` naming declared fields without a value; `external`
// wraps the eager Record as an external value whose definition has its type name and fields.
enum RecordForms {
    static func build(_ form: Input, absent: Input?, typeName: String, keys: [String], values: [GesValue]) throws -> GesValue {
        switch form.stringValue {
        case "external":
            guard absent == nil else { throw ConformanceExecutionError.invalidInput("Only a lazy Record has absent fields.") }
            return .external(try ApiObservations.ExternalRecord(.record(typeName: typeName, keys: keys, values: values)))
        case "lazy":
            let names = try (absent?.arrayValue ?? []).map { name in
                guard let text = name.stringValue else { throw ConformanceExecutionError.invalidInput("Invalid absent field") }
                return text
            }
            return try .record(TransportSource(typeName: typeName, keys: keys, values: values, absent: names))
        default:
            throw ConformanceExecutionError.invalidInput("Unknown record form")
        }
    }

    // A lazy Record of the fields of an eager one, in its canonical order.
    static func lazy(_ record: GesValue) -> GesValue {
        let map = record.asMap!
        // The fields come from a checked Record literal, so the shape and count are valid.
        return try! .record(TransportSource(typeName: record.customTypeName!, keys: (0..<map.length).map { map.key(at: $0) }, values: (0..<map.length).map { map.value(at: $0) }, absent: []))
    }

    // The entries in their given order, then the absent fields; each field's kind follows its value, as a generated source's
    // would follow its schema type.
    private final class TransportSource: GesRecordSource {
        let shape: GesRecordShape
        let presentFieldCount: Int
        private let values: [GesValue]

        init(typeName: String, keys: [String], values: [GesValue], absent: [String]) throws {
            self.values = values
            presentFieldCount = values.filter { !$0.isNothing }.count
            shape = try GesRecordShape(typeName: typeName, fieldNames: keys + absent, fieldKinds: values.map(Self.kind) + absent.map { _ in .cached })
        }

        func field(_ index: Int) -> GesValue { index < values.count ? values[index] : .nothing }

        private static func kind(_ value: GesValue) -> GesRecordFieldKind {
            switch value.valueKind {
            case .list, .map, .custom, .message: .nested
            case .handle: .handle
            case .nothing, .boolean, .integer, .float, .percentage: .plain
            default: .cached
            }
        }
    }
}
