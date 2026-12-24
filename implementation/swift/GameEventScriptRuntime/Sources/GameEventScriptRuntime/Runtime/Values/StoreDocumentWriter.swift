// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Writes a store document (specs/HostRuntime.md#printing-stores) entry by entry, straight from the fields of the stores: the
// header names the types in order; one type writes its entries at the root, several write a section per type that has entries.
// What every entry of a type shares, such as the text of its keys and the types of its fields, is worked out once.
struct GesStoreDocumentWriter {
    // A written field: its index in the store, its key with the colon, and its schema types in a type with a state schema.
    private struct Column {
        let field: Int
        let key: [UInt8]
        let types: [GesResolvedType]?
    }

    private var output = GesDocumentFormatter.Output()
    private let format: GesDocumentFormat
    private let sections: Bool
    private let level: Int
    private var section = ""
    private var columns: [Column] = []
    private var defaults: [GesValue]?
    private var names: GesSchemaSet.Names?
    // Whether the entries of the current section have begun.
    private var opened = false

    init(typeNames: [String], _ format: GesDocumentFormat) {
        self.format = format
        sections = typeNames.count > 1
        level = sections ? 1 : 0
        if !typeNames.isEmpty { output += ":Store(" + typeNames.map { "@" + $0 }.joined(separator: ", ") + ")\n" }
    }

    // Starts the entries of a store. A type with a state schema writes the values its fields read by name bare, and its nested
    // records as Maps; `names` are the names of its schema set. `written` says which fields a document writes; computed ones
    // are never written (specs/Schemas.md#computed-fields).
    mutating func begin(_ store: GesInternalStore, written: [Bool], state: GesResolvedDeclaration?, names: GesSchemaSet.Names?) {
        end()
        section = store.type.name
        self.names = state == nil ? nil : names
        defaults = store.hasDefaults ? store.defaults : nil
        columns.removeAll()
        var next = 0
        for field in 0..<store.fieldCount where written[field] {
            let name = store.fieldName(field)
            if GesDocumentFormatter.isComputed(state, name) { continue }
            let key = GesText.isLowerName(name) ? name : GesText.quoted(name)
            columns.append(Column(field: field, key: Array((key + ": ").utf8), types: state.flatMap { GesDocumentFormatter.fieldTypes($0, name, &next) }))
        }
    }

    // Writes an entry: its key, and the Map of the written fields that hold a value other than their default. The value stays
    // a Map literal; its fields may hold blocks.
    mutating func write(_ key: GesHandle, _ fields: [GesValue]) {
        if sections && !opened { output += "@" + section + " {\n" }
        opened = true
        output.indent(level, format)
        let start = output.count
        key.writeStoreKey(to: &output)
        output.literal(": ")
        if output.startMeasuring(max(format.lineWidth, 1) - level * format.spaces - output.scalars(from: start)) {
            let fits = inline(fields)
            output.endMeasuring(keep: fits)
            if fits {
                output.literal("\n")
                return
            }
        }
        block(fields)
        output.literal("\n")
    }

    mutating func finish() -> String {
        end()
        return output.text
    }

    private mutating func end() {
        if sections && opened { output.literal("}\n") }
        opened = false
    }

    private func isWritten(_ column: Column, _ fields: [GesValue]) -> Bool {
        let field = column.field
        if fields[field].isNothing { return false }
        return defaults.map { $0[field] != fields[field] } ?? true
    }

    private mutating func inline(_ fields: [GesValue]) -> Bool {
        let place = GesDocumentFormatter.places(format, names)
        var first = true
        for column in columns where isWritten(column, fields) {
            output.literal(first ? "[" : ", ")
            first = false
            output.append(column.key)
            if !GesDocumentFormatter.inline(&output, fields[column.field], format, names, column.types, nil, place) { return false }
        }
        output.literal(first ? "[:]" : "]")
        return output.fits()
    }

    private mutating func block(_ fields: [GesValue]) {
        let place = GesDocumentFormatter.places(format, names)
        var first = true
        for column in columns where isWritten(column, fields) {
            if first { output.literal("[\n") }
            first = false
            output.indent(level + 1, format)
            let start = output.count
            output.append(column.key)
            let indented = (level + 1) * format.spaces + output.scalars(from: start)
            GesDocumentFormatter.write(&output, fields[column.field], level: level + 1, column: indented, format, commas: false, names, column.types, nil, place)
            output.literal("\n")
        }
        if first {
            output.literal("[:]")
            return
        }
        output.indent(level, format)
        output.literal("]")
    }
}
