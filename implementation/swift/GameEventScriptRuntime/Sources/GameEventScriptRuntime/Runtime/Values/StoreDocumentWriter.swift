// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The text of one entry in a store document, from its indentation through its line break, with what the store document limits need
// to know of it: its scalars, the upper bound of its items and the nesting of its deepest value outside a short line.
struct GesEntryText: Equatable {
    // Nil where a store keeps no text.
    let text: String?
    let scalars: Int
    let itemBound: Int
    let depth: Int64

    static let none = GesEntryText(text: nil, scalars: 0, itemBound: 0, depth: 0)

    init(text: String?, scalars: Int, itemBound: Int, depth: Int64) {
        self.text = text
        self.scalars = scalars
        self.itemBound = itemBound
        self.depth = depth
    }

    init(_ output: GesDocumentFormatter.Output, blocks: Bool, depth: Int64) {
        self.init(text: output.text, scalars: output.scalars(from: 0), itemBound: output.itemBound(blocks: blocks), depth: depth)
    }

    static func == (left: GesEntryText, right: GesEntryText) -> Bool {
        left.text.map { Array($0.utf8) } == right.text.map { Array($0.utf8) } && left.scalars == right.scalars && left.itemBound == right.itemBound && left.depth == right.depth
    }
}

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
    // What the text of an entry depends on beside its key and fields.
    let format: GesDocumentFormat
    let level: Int
    private let sections: Bool
    private var section = ""
    private var columns: [Column] = []
    private var defaults: [GesValue]?
    private var names: GesSchemaSet.Names?
    // Whether the entries of the current section have begun.
    private var opened = false

    // A print with kept texts joins the document once from these pieces, which come before what `output` holds; nil without one.
    // The sums count in them what the limits do.
    private var pieces: [String]?
    private var length = 0
    private var scalars = 0
    private var itemBound = 0

    // The nesting of the deepest value that is no part of a short line. A reader counts the entry's Map, at most two levels for each
    // level of a value (`:Record("Name", [...])`) and two more for a leaf in its explicit form: 63 of its 64 levels for a value of
    // 30. Each level takes an opening and a closing character, so an entry on a line of up to 127 never has more than 63 either.
    private var deepest: Int64 = 0
    private static let surelyReadDepth = 30
    private let isWide: Bool

    // Debug builds read texts up to this length again to check the bounds; longer ones would slow each commit too much.
    private static let checkedLength = 16_384

    init(typeNames: [String], _ format: GesDocumentFormat) {
        self.format = format
        sections = typeNames.count > 1
        level = sections ? 1 : 0
        isWide = format.lineWidth > 127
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
        open()
        output.indent(level, format)
        let start = output.count
        key.writeStoreKey(to: &output)
        output.literal(": ")
        if output.startMeasuring(max(format.lineWidth, 1) - level * format.spaces - output.scalars(from: start)) {
            let fits = inline(fields)
            output.endMeasuring(keep: fits)
            if fits {
                if isWide { deepen(fields) }
                output.literal("\n")
                return
            }
        }
        deepen(fields)
        block(fields)
        output.literal("\n")
    }

    // Writes an entry by the text its store kept.
    mutating func write(_ text: GesEntryText) {
        open()
        flush()
        join(text)
    }

    // Writes an entry and gives its text for the store to keep.
    mutating func writeKept(_ key: GesHandle, _ fields: [GesValue]) -> GesEntryText {
        let text = printed(key, fields)
        join(text)
        return text
    }

    // The text of an entry, which the document does not get yet.
    private mutating func printed(_ key: GesHandle, _ fields: [GesValue]) -> GesEntryText {
        open()
        flush()
        let others = deepest
        deepest = 0
        write(key, fields)
        let text = GesEntryText(output, blocks: format.blocks, depth: deepest)
        output.clear()
        deepest = others
        return text
    }

    #if DEBUG
        // Whether a kept text is what the entry prints now.
        mutating func prints(_ key: GesHandle, _ fields: [GesValue], _ kept: GesEntryText) -> Bool { printed(key, fields) == kept }
    #endif

    private mutating func open() {
        if sections && !opened { output += "@" + section + " {\n" }
        opened = true
    }

    private mutating func flush() {
        if output.count == 0 { return }
        join(GesEntryText(output, blocks: format.blocks, depth: 0))
        output.clear()
    }

    private mutating func join(_ text: GesEntryText) {
        if pieces == nil { pieces = [] }
        pieces!.append(text.text!)
        length += text.text!.utf8.count
        scalars += text.scalars
        itemBound += text.itemBound
        deepest = max(deepest, text.depth)
    }

    // The printed text, whose size nothing checks.
    mutating func finish() -> String {
        end()
        if pieces == nil {
            length = output.count
            return output.text
        }
        flush()
        var text = ""
        text.reserveCapacity(length)
        for piece in pieces! { text += piece }
        return text
    }

    // The same document as UTF-8 bytes, joined from the bytes of the kept texts without building the text.
    private mutating func finishUtf8() -> [UInt8] {
        end()
        guard pieces != nil else {
            length = output.count
            return output.bytes
        }
        flush()
        // Locals, because the loop is twice as slow on the members of the writer and on the count of the buffer.
        let pieces = pieces!
        return [UInt8](unsafeUninitializedCapacity: length) { document, count in
            var end = 0
            for piece in pieces { end = document[end...].update(fromContentsOf: piece.utf8) }
            count = end
        }
    }

    // The printed text, which the store reader takes with these limits (specs/HostRuntime.md#store-document-limits): cheap upper
    // bounds say when it surely does, and otherwise the reader itself decides. Throws its limit error.
    mutating func finish(_ limits: GesDocumentLimits) throws(GesDocumentError) -> String {
        let text = finish()
        if surelyReads(limits) {
            assert(length > Self.checkedLength || Self.refusal(text, limits) == nil, "The bounds let a store document through that the reader refuses.")
            return text
        }
        try Self.require(text, limits)
        return text
    }

    // The same document as UTF-8 bytes, under the same limits, which count its scalars and items and never its bytes.
    mutating func finishUtf8(_ limits: GesDocumentLimits) throws(GesDocumentError) -> [UInt8] {
        let document = finishUtf8()
        if surelyReads(limits) {
            assert(length > Self.checkedLength || Self.refusal(String(decoding: document, as: UTF8.self), limits) == nil, "The bounds let a store document through that the reader refuses.")
            return document
        }
        try Self.require(String(decoding: document, as: UTF8.self), limits)
        return document
    }

    // Throws the limit error of the reader, if it has one.
    private static func require(_ text: String, _ limits: GesDocumentLimits) throws(GesDocumentError) {
        guard let (syntax, refusal) = refusal(text, limits) else { return }
        let (line, column) = GesDocumentSyntax.location(syntax.bytes, refusal.start)
        throw GesDocumentError(code: refusal.code, line: line, column: column, limitName: refusal.limitName, limit: refusal.limitValue)
    }

    // The limit that keeps the reader from taking the text. Its other errors are no matter of size.
    private static func refusal(_ text: String, _ limits: GesDocumentLimits) -> (GesStoreSyntax, GesDocumentDiagnostic)? {
        let syntax = GesDocumentReader.readStore(text, maximumInputScalars: limits.scalars, maximumItems: limits.items)
        guard let diagnostic = syntax.diagnostic, diagnostic.limitName != nil else { return nil }
        return (syntax, diagnostic)
    }

    // A text has no more scalars than bytes and no more items than characters, so a text within both limits by its length alone
    // needs no look at it.
    private func surelyReads(_ limits: GesDocumentLimits) -> Bool {
        if deepest > Self.surelyReadDepth { return false }
        if length > limits.scalars && (pieces == nil ? output.scalars(from: 0) : scalars) > limits.scalars { return false }
        return length <= limits.items || (pieces == nil ? output.itemBound(blocks: format.blocks) : itemBound) <= limits.items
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

    private mutating func deepen(_ fields: [GesValue]) {
        for column in columns { deepest = max(deepest, fields[column.field].nestingDepth) }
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
