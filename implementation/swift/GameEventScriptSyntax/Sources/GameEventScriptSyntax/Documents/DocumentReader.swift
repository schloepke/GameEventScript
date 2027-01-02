// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Reads GES document text: a bracket-free root of entries, an optional schema header, comments and line-break
/// separators around the data literals of `parse`. Reading stops at the first error, except where all are asked for. Store
/// files and the references of their documents are read only on request (specs/Documents.md#stores).
@_spi(Syntax) public struct GesDocumentReader {
    typealias Code = GesDocumentDiagnostic

    /// The limits of a document unless its reader is given others, which are those of the literal parsing API.
    @_spi(Syntax) public static let maximumInputScalars = 1_048_576

    /// The most entries and items of a document unless its reader is given another limit.
    @_spi(Syntax) public static let maximumItems = 65_536

    let bytes: [UInt8]
    private let maximumItems: Int
    // Whether store references and pinned handles may appear, as in the documents of a store.
    private var references: Bool
    // Whether a value that is no literal may be a bare name a schema check reads (specs/Documents.md#type-directed-names).
    private let names: Bool
    // How many explicit forms enclose the value being read; their arguments take no bare names.
    private var forms = 0
    // How many block bodies enclose the value being read; there `}` also ends a token.
    private var bodies = 0
    // How many block parts enclose the value being read; there, at any depth, a word starts no block (specs/Documents.md#blocks).
    private var parts = 0
    private var hasNames = false
    var position = 0, items = 0
    var error: GesDocumentDiagnostic?
    private var blockHeads: [Int] = []
    private var hasReadableHeader = true
    // What reading on behind an error needs, where all errors are asked for; nil where the first one ends reading.
    var recovery: Recovery?

    private init(_ bytes: [UInt8], references: Bool, names: Bool = false, maximumItems: Int = Self.maximumItems) {
        self.bytes = bytes
        self.maximumItems = maximumItems
        self.references = references
        self.names = names
    }

    /// Reads a document; with `references`, a state document of a store entry, whose values may be references. With
    /// `names`, for a schema check, a value that is no literal but a bare name becomes a name node and a block a block
    /// node (specs/Documents.md#blocks). Only the files of a store take other limits than the literal parsing ones.
    @_spi(Syntax) public static func read(
        _ text: String,
        references: Bool = false,
        names: Bool = false,
        maximumInputScalars: Int = maximumInputScalars,
        maximumItems: Int = maximumItems
    ) -> GesDocumentSyntax {
        let bytes = Array(text.utf8)
        if isTooLong(bytes, text, maximumInputScalars) {
            return GesDocumentSyntax(bytes: bytes, root: nil, schema: .none, diagnostic: inputLimit(maximumInputScalars))
        }
        var reader = Self(bytes, references: references, names: names, maximumItems: maximumItems)
        let (root, schema) = reader.document()
        let diagnostic = reader.error ?? (root == nil ? reader.diagnostic(Code.invalidLiteral, reader.position) : nil)
        return GesDocumentSyntax(bytes: bytes, root: diagnostic == nil ? root : nil, schema: schema, diagnostic: diagnostic, hasNames: reader.hasNames, blockHeads: reader.blockHeads)
    }

    /// Reads a document as ``read(_:references:names:maximumInputScalars:maximumItems:)`` does, with all its errors and error
    /// nodes in place of what could not be read.
    @_spi(Syntax) public static func readAll(
        _ text: String,
        references: Bool = false,
        names: Bool = false,
        maximumInputScalars: Int = maximumInputScalars,
        maximumItems: Int = maximumItems
    ) -> GesDocumentSyntax {
        let bytes = Array(text.utf8)
        if isTooLong(bytes, text, maximumInputScalars) {
            let limit = inputLimit(maximumInputScalars)
            var syntax = GesDocumentSyntax(bytes: bytes, root: nil, schema: .none, diagnostic: limit)
            syntax.diagnostics = [limit]
            return syntax
        }
        var reader = Self(bytes, references: references, names: names, maximumItems: maximumItems)
        reader.recovery = Recovery(bytes)
        let (root, schema) = reader.document()
        let errors = reader.errors()
        var syntax = GesDocumentSyntax(bytes: bytes, root: root, schema: schema, diagnostic: errors.first, hasNames: reader.hasNames, blockHeads: reader.blockHeads)
        syntax.diagnostics = errors
        syntax.broken = reader.recovery!.broken
        syntax.hasReadableHeader = reader.hasReadableHeader
        return syntax
    }

    /// The schema header alone, which a text of any length has and which decides how the rest is read; `.none` for a text without
    /// a readable one.
    @_spi(Syntax) public static func readHeader(_ text: String) -> GesDocumentSchemaSyntax {
        var reader = Self(Array(text.utf8), references: false)
        return reader.documentHeader().schema
    }

    /// The type names of a store file's header, or nil for a text that is no store file, whatever its length.
    @_spi(Syntax) public static func readStoreTypes(_ text: String) -> [String]? {
        var reader = Self(Array(text.utf8), references: true)
        reader.skipStart()
        guard reader.isStoreHeader() else { return nil }
        var typeNames: [String] = []
        _ = reader.storeHeader(&typeNames)
        return typeNames
    }

    // A text has no more scalars than bytes, so only a longer one is counted.
    private static func isTooLong(_ bytes: [UInt8], _ text: String, _ maximum: Int) -> Bool { bytes.count > maximum && text.unicodeScalars.count > maximum }

    private static func inputLimit(_ maximum: Int) -> GesDocumentDiagnostic { Code(Code.limitExceeded, 0, 0, limitName: "MaxLiteralInputScalars", limitValue: maximum) }

    /// Reads a store file. A text without a `:Store` header is no store file, however long it is; reading reports no error for
    /// it. Of a store file that is too long only the header is read, so that its types are known. Its entries are checked
    /// against their state schemas, so a value that is no literal but a bare name becomes a name node and a block a block node.
    @_spi(Syntax) public static func readStore(_ text: String, maximumInputScalars: Int = maximumInputScalars, maximumItems: Int = maximumItems) -> GesStoreSyntax {
        let bytes = Array(text.utf8)
        var reader = Self(bytes, references: true, names: true, maximumItems: maximumItems)
        var items: [GesStoreItem] = []
        var typeNames: [String] = []
        let (isStore, headerOffset) = reader.storeFile(&items, &typeNames, text, maximumInputScalars)
        return GesStoreSyntax(
            bytes: bytes,
            isStore: isStore,
            typeNames: typeNames,
            headerOffset: headerOffset,
            items: items,
            diagnostic: reader.error,
            blockHeads: reader.blockHeads
        )
    }

    /// Reads a store file as ``readStore(_:maximumInputScalars:maximumItems:)`` does, with all its errors and the items it could
    /// read.
    @_spi(Syntax) public static func readStoreAll(_ text: String, maximumInputScalars: Int = maximumInputScalars, maximumItems: Int = maximumItems) -> GesStoreSyntax {
        let bytes = Array(text.utf8)
        var reader = Self(bytes, references: true, names: true, maximumItems: maximumItems)
        reader.recovery = Recovery(bytes)
        var items: [GesStoreItem] = []
        var typeNames: [String] = []
        let (isStore, headerOffset) = reader.storeFile(&items, &typeNames, text, maximumInputScalars)
        let errors = reader.errors()
        var syntax = GesStoreSyntax(bytes: bytes, isStore: isStore, typeNames: typeNames, headerOffset: headerOffset, items: items, diagnostic: errors.first, blockHeads: reader.blockHeads)
        syntax.diagnostics = errors
        syntax.broken = reader.recovery!.broken
        syntax.hasReadableHeader = reader.hasReadableHeader
        return syntax
    }

    /// The items a whole text of any kind has, a store file or a document, whatever its size: what the limits of every read of it
    /// compare. With the error that ends reading, the count is that of what stands before it.
    @_spi(Syntax) public static func countItems(_ text: String) -> (items: Int, error: (diagnostic: GesDocumentDiagnostic, line: Int, column: Int)?) {
        let bytes = Array(text.utf8)
        var reader = Self(bytes, references: true, names: true, maximumItems: .max)
        var items: [GesStoreItem] = []
        var typeNames: [String] = []
        if !reader.storeFile(&items, &typeNames, text, .max).isStore {
            reader.position = 0
            if reader.document().0 == nil && reader.error == nil { reader.error = reader.diagnostic(Code.invalidLiteral, reader.position) }
        }
        guard let diagnostic = reader.error else { return (reader.items, nil) }
        let (line, column) = GesDocumentSyntax.location(bytes, diagnostic.start)
        return (reader.items, (diagnostic, line, column))
    }

    private mutating func storeFile(_ items: inout [GesStoreItem], _ typeNames: inout [String], _ text: String, _ maximumInputScalars: Int) -> (isStore: Bool, headerOffset: Int) {
        skipStart()
        let headerOffset = position
        guard isStoreHeader() else { return (false, headerOffset) }
        let readable = storeHeader(&typeNames)
        let tooLong = Self.isTooLong(bytes, text, maximumInputScalars)
        if tooLong { error = Self.inputLimit(maximumInputScalars) }
        hasReadableHeader = false
        guard readable && !tooLong else { return (true, headerOffset) }
        spacesAndComments()
        if position < bytes.count && !atLineBreak {
            fail(Code.unexpectedToken, position)
            return (true, headerOffset)
        }
        hasReadableHeader = true
        whitespace()
        storeItems(typeNames.count == 1 ? typeNames[0] : nil, &items)
        return (true, headerOffset)
    }

    // The items of a store file after its header. With one type the root is that type's body (`body`); with several only
    // sections and imports stand there.
    private mutating func storeItems(_ body: String?, _ items: inout [GesStoreItem]) {
        while position < bytes.count {
            let itemStart = position
            var hasKey = false
            if storeItem(body, &items, &hasKey) && endEntry() { continue }
            if recover(itemStart, key: !hasKey, close: 0, open: -1) < 0 { return }
        }
    }

    // An item at the root of a store file; false after a failure. `hasKey` tells whether an entry gave its key.
    private mutating func storeItem(_ body: String?, _ items: inout [GesStoreItem], _ hasKey: inout Bool) -> Bool {
        let itemStart = position
        if isSchemaHeader() || isStoreHeader() { return fail(Code.misplacedSchemaHeader, itemStart) != nil }
        if self.items >= maximumItems { return setLimit("MaxLiteralItems", maximumItems, itemStart) != nil }
        self.items += 1
        if bytes[position] == 64 { return section(&items) }
        if isItemWord("import") { return storeImport(body ?? "", &items) }
        guard let body else {
            return (isItemWord("module") ? fail(Code.unexpectedModule, itemStart, end: itemStart + 6) : fail(Code.unexpectedToken, itemStart)) != nil
        }
        return isItemWord("module") ? module(body, &items) : storeEntry(body, "", -1, &items, &hasKey)
    }

    // Ends an entry at the root and goes on to the next one; false without a separator or with one too many.
    private mutating func endEntry() -> Bool {
        spacesAndComments()
        if position == bytes.count { return true }
        if !consume(44) && !atLineBreak { return fail(Code.unexpectedToken, position) != nil }
        whitespace()
        return position == bytes.count || bytes[position] != 44 || fail(Code.unexpectedToken, position) != nil
    }

    private func isStoreHeader() -> Bool { startsWord(":Store") }

    // The distinct names of a list that grows: a short list is searched, a longer one has a set of them.
    private struct LabelSet {
        private var names: Set<String> = []
        private var count = 0

        mutating func contains(_ label: String, in labels: [String]) -> Bool {
            if labels.count <= 16 { return labels.contains(label) }
            while count < labels.count {
                names.insert(labels[count])
                count += 1
            }
            return names.contains(label)
        }
    }

    // `:Store(@TypeName, ...)` with distinct type names; false after a failure.
    private mutating func storeHeader(_ typeNames: inout [String]) -> Bool {
        position += 6
        whitespace()
        let open = position
        var known = LabelSet()
        if !consume(40) { return fail(Code.invalidSchemaHeader, position) != nil }
        while true {
            whitespace()
            if position == bytes.count { return fail(Code.unclosedBracket, open) != nil }
            let argument = position
            guard consume(64), let name = name(), GesNames.type(name), !known.contains(name, in: typeNames) else { return fail(Code.invalidSchemaHeader, argument) != nil }
            typeNames.append(name)
            whitespace()
            if position == bytes.count { return fail(Code.unclosedBracket, open) != nil }
            if consume(41) { return true }
            if !consume(44) { return fail(Code.invalidSchemaHeader, position) != nil }
        }
    }

    // `import 'path'` in the body of `section`, or with an empty section at the root of a file of several types.
    private mutating func storeImport(_ section: String, _ items: inout [GesStoreItem]) -> Bool {
        let itemStart = position
        position += 6
        spacesAndComments()
        guard let (path, pathOffset) = importPath() else { return false }
        items.append(GesStoreItem(kind: .import, section: section, module: "", key: "", keyOffset: itemStart, value: nil, valueOffset: -1, path: path, pathOffset: pathOffset))
        return true
    }

    // `@TypeName { body }`; sections do not nest. Whether the type belongs to the header is the store reader's check.
    private mutating func section(_ items: inout [GesStoreItem]) -> Bool {
        let sectionStart = position
        position += 1
        guard let name = name(), GesNames.type(name) else { return fail(Code.invalidKey, sectionStart) != nil }
        spacesAndComments()
        let open = position
        if !consume(123) { return fail(Code.unexpectedToken, position) != nil }
        items.append(GesStoreItem(kind: .section, section: name, module: "", key: name, keyOffset: sectionStart, value: nil, valueOffset: -1, path: "", pathOffset: -1))
        whitespace()
        if consume(125) { return true }
        if position == bytes.count { return fail(Code.unclosedBracket, open) != nil }
        while true {
            let itemStart = position
            var hasKey = false
            var next = sectionItem(name, &items, &hasKey) ? separator(125, open) : -1
            if next < 0 { next = recover(itemStart, key: !hasKey, close: 125, open: open) }
            if next != 0 { return next > 0 }
        }
    }

    private mutating func sectionItem(_ section: String, _ items: inout [GesStoreItem], _ hasKey: inout Bool) -> Bool {
        let itemStart = position
        if isSchemaHeader() || isStoreHeader() { return fail(Code.misplacedSchemaHeader, itemStart) != nil }
        if bytes[position] == 64 { return fail(Code.unexpectedToken, itemStart) != nil }
        if self.items >= maximumItems { return setLimit("MaxLiteralItems", maximumItems, itemStart) != nil }
        self.items += 1
        if isItemWord("import") { return storeImport(section, &items) }
        return isItemWord("module") ? module(section, &items) : storeEntry(section, "", -1, &items, &hasKey)
    }

    // Whether the text continues with the item word `import` or `module` and no `:` follows it, which would make the
    // word a key.
    private mutating func isItemWord(_ word: String) -> Bool {
        if !starts(word) { return false }
        let end = position + word.utf8.count
        if end < bytes.count && (Self.storeKeyByte(bytes[end]) || bytes[end] == 46 || bytes[end] == 47 || bytes[end] == 39) { return false }
        let saved = position
        position = end
        spacesAndComments()
        let isWord = position == bytes.count || bytes[position] != 58
        position = saved
        return isWord
    }

    // `module name { entries }`; module blocks do not nest and hold no imports. False after a failure.
    private mutating func module(_ section: String, _ items: inout [GesStoreItem]) -> Bool {
        position += 6
        spacesAndComments()
        let nameStart = position
        guard let nameEnd = storeNameEnd(position) else { return fail(Code.invalidKey, nameStart) != nil }
        let name = String(decoding: bytes[nameStart..<nameEnd], as: UTF8.self)
        position = nameEnd
        spacesAndComments()
        let open = position
        if !consume(123) { return fail(Code.unexpectedToken, position) != nil }
        whitespace()
        if consume(125) { return true }
        if position == bytes.count { return fail(Code.unclosedBracket, open) != nil }
        while true {
            let entryStart = position
            var hasKey = false
            var next = moduleEntry(section, name, nameStart, &items, &hasKey) ? separator(125, open) : -1
            if next < 0 { next = recover(entryStart, key: !hasKey, close: 125, open: open) }
            if next != 0 { return next > 0 }
        }
    }

    private mutating func moduleEntry(_ section: String, _ module: String, _ moduleOffset: Int, _ items: inout [GesStoreItem], _ hasKey: inout Bool) -> Bool {
        let entryStart = position
        if isItemWord("module") { return fail(Code.unexpectedModule, entryStart, end: entryStart + 6) != nil }
        if isItemWord("import") { return fail(Code.unexpectedToken, entryStart, end: entryStart + 6) != nil }
        if isSchemaHeader() || isStoreHeader() { return fail(Code.misplacedSchemaHeader, entryStart) != nil }
        if self.items >= maximumItems { return setLimit("MaxLiteralItems", maximumItems, entryStart) != nil }
        self.items += 1
        return storeEntry(section, module, moduleOffset, &items, &hasKey)
    }

    // `key: value` or `key: import 'path'`, whose key is an id and an optional `/part`, each quoted or bare
    // (specs/Documents.md#store-files); false after a failure.
    private mutating func storeEntry(_ section: String, _ module: String, _ moduleOffset: Int, _ items: inout [GesStoreItem], _ hasKey: inout Bool) -> Bool {
        let keyStart = position
        guard let id = GesHandleLiteral.scanSegment(bytes, keyStart, isPart: false) else {
            return fail(keyStart < bytes.count && bytes[keyStart] == 39 ? Code.unclosedText : Code.invalidKey, keyStart) != nil
        }
        let key = id.value
        var keyEnd = id.end
        var part: (value: String, quoted: Bool)?
        if keyEnd < bytes.count && bytes[keyEnd] == 47 && !GesHandleLiteral.isComment(bytes, keyEnd) {
            let partStart = keyEnd + 1
            guard let scanned = GesHandleLiteral.scanSegment(bytes, partStart, isPart: true) else {
                return fail(partStart < bytes.count && bytes[partStart] == 39 ? Code.unclosedText : Code.invalidKey, partStart) != nil
            }
            keyEnd = scanned.end
            part = (scanned.value, scanned.quoted)
        }
        position = keyEnd
        spacesAndComments()
        if !consume(58) { return fail(Code.missingColon, position) != nil }
        hasKey = true
        spacesAndComments()
        let valueStart = position
        let name = GesStoreKey(id: key, idQuoted: id.quoted, part: part?.value, partQuoted: part?.quoted ?? false, moduleOffset: moduleOffset)
        if starts("import") && (position + 6 == bytes.count || !Self.storeKeyByte(bytes[position + 6])) {
            position += 6
            spacesAndComments()
            guard let (path, pathOffset) = importPath() else {
                unread()
                return false
            }
            add(nil, -1, path, pathOffset)
            return true
        }
        let implied = keyOnly()
        whitespaceBeforeValue(implied)
        let offset = position
        // An entry's value is a Map literal, never a block.
        guard let value = implied ? .boolean(true) : self.value(depth: 0) else {
            unread()
            return false
        }
        if recovery != nil && (value.isError || unbalanced(at: keyStart)) {
            unread()
            return true
        }
        guard case .map = value else {
            fail(Code.unexpectedToken, valueStart)
            unread()
            return false
        }
        add(value, offset)
        return true

        func add(_ value: GesDocumentNode?, _ valueOffset: Int, _ path: String = "", _ pathOffset: Int = -1) {
            let kind: GesStoreItemKind = value == nil ? .entryImport : .entry
            items.append(GesStoreItem(kind: kind, section: section, module: module, key: key, keyOffset: keyStart, value: value, valueOffset: valueOffset, path: path, pathOffset: pathOffset, name: name))
        }

        // An entry whose value could not be read keeps its key, so that references find it, but not one that may stand in another entry.
        func unread() {
            if recovery != nil && !unbalanced(at: keyStart) { add(.error(valueStart), valueStart) }
        }
    }

    // A non-empty quoted import path on the import's line and the offset of its opening quote; nil after a failure.
    private mutating func importPath() -> (String, Int)? {
        let pathOffset = position
        guard position < bytes.count, bytes[position] == 39 || bytes[position] == 34 else {
            fail(Code.unexpectedToken, position)
            return nil
        }
        guard let path = quoted() else {
            fail(Code.unclosedText, pathOffset)
            return nil
        }
        if path.isEmpty {
            fail(Code.invalidLiteral, pathOffset, end: position)
            return nil
        }
        return (path, pathOffset)
    }

    static func storeKeyByte(_ byte: UInt8) -> Bool { GesNames.alnum(byte) || byte == 95 || byte == 45 }

    // The end of a store name, keys joined by `.`, from `start`; nil when no key starts there or a `.` ends it.
    private func storeNameEnd(_ start: Int) -> Int? {
        var position = start
        while true {
            let keyStart = position
            while position < bytes.count && Self.storeKeyByte(bytes[position]) { position += 1 }
            if position == keyStart { return nil }
            if position == bytes.count || bytes[position] != 46 { return position }
            position += 1
        }
    }

    // Reads a handle, or with references a reference or pinned handle, at the `@` at `start`. A reference's identity is
    // its name. Returns nil when no well-formed handle or reference that a delimiter follows is there.
    private func scanHandle(_ start: Int) -> (end: Int, reference: Bool, identity: [Unicode.Scalar], versioned: Bool, pin: Int?)? {
        guard references else {
            guard let read = GesHandleLiteral.read(bytes, start, braces: bodies > 0) else { return nil }
            return (read.end, false, read.identity, read.versioned, nil)
        }
        let nameEnd = storeNameEnd(start + 1)
        if let nameEnd, nameEnd + 1 < bytes.count, bytes[nameEnd] == 58, GesHandleLiteral.isIdStart(bytes[nameEnd + 1]),
            GesNames.type(String(decoding: bytes[(start + 1)..<nameEnd], as: UTF8.self))
        {
            guard let read = GesHandleLiteral.read(bytes, start, allowPin: true, braces: bodies > 0) else { return nil }
            return (read.end, false, read.identity, read.versioned, read.pin)
        }
        guard let nameEnd else { return nil }
        var end = nameEnd
        var pin: Int?
        if end < bytes.count && bytes[end] == 126 {
            pin = end
            end += 1
        }
        if end < bytes.count && !GesHandleLiteral.isDelimiter(bytes, end, braces: bodies > 0) { return nil }
        return (end, true, Array(String(decoding: bytes[(start + 1)..<nameEnd], as: UTF8.self).unicodeScalars), false, pin)
    }

    // The header, if any, up to the first entry; not readable after a failure.
    private mutating func documentHeader() -> (readable: Bool, schema: GesDocumentSchemaSyntax) {
        skipStart()
        guard isSchemaHeader() else { return (true, .none) }
        var schema = GesDocumentSchemaSyntax.none
        guard schemaHeader(&schema) else { return (false, schema) }
        spacesAndComments()
        if position < bytes.count && !atLineBreak {
            fail(Code.unexpectedToken, position)
            return (false, schema)
        }
        whitespace()
        return (true, schema)
    }

    // A leading byte order mark and what may precede the first item.
    private mutating func skipStart() {
        if bytes.starts(with: [0xEF, 0xBB, 0xBF]) { position = 3 }
        whitespace()
    }

    private mutating func document() -> (GesDocumentNode?, GesDocumentSchemaSyntax) {
        let (readable, schema) = documentHeader()
        var broken = false
        if !readable {
            if recover(0, key: true, close: 0, open: -1) < 0 { return (nil, schema) }
            broken = true
            hasReadableHeader = false
            // Nobody knows whether it is a document of a store.
            references = true
        }
        var record = false
        if case .type = schema { record = true }
        var entries = MapEntries()
        while position < bytes.count {
            let entryStart = position
            let count = entries.values.count
            let read = rootEntry(record, &entries)
            if read { settle(&entries, count, entryStart) }
            if read && endEntry() { continue }
            guard recovery != nil else { return (nil, schema) }
            // Text before the first entry that is none may have been meant as the header.
            if !broken && schema == .none && count == 0 && entries.values.isEmpty { (hasReadableHeader, references) = (false, true) }
            let keyless = entries.values.count == count
            let extra = atExtraComma
            spoilLine(&entries)
            if recover(entryStart, key: keyless, close: 0, open: -1) < 0 { return (nil, schema) }
            if !extra { spoil(&entries, count, entryStart) }
            broken = true
        }
        contained(0, broken)
        return (entries.map(), schema)
    }

    // The entries of a Map while they are read.
    struct MapEntries {
        private var keys: [String] = []
        private(set) var keyOffsets: [Int] = []
        private var handleKeys: [Bool] = []
        fileprivate var seen: Set<[Unicode.Scalar]> = []
        var values: [GesDocumentNode] = []
        var valueOffsets: [Int] = []

        fileprivate mutating func add(_ key: String, _ keyOffset: Int, _ isHandle: Bool, _ value: GesDocumentNode, _ valueOffset: Int) {
            keys.append(key)
            keyOffsets.append(keyOffset)
            handleKeys.append(isHandle)
            valueOffsets.append(valueOffset)
            values.append(value)
        }

        mutating func dropLast() {
            keys.removeLast()
            keyOffsets.removeLast()
            handleKeys.removeLast()
            valueOffsets.removeLast()
            values.removeLast()
        }

        fileprivate func map() -> GesDocumentNode {
            .map(keys: keys, values: values, keyOffsets: keyOffsets, valueOffsets: valueOffsets, handleKeys: GesDocumentReader.handleKeyFlags(handleKeys))
        }
    }

    private mutating func rootEntry(_ record: Bool, _ entries: inout MapEntries) -> Bool {
        let entryStart = position
        if isSchemaHeader() { return fail(Code.misplacedSchemaHeader, entryStart) != nil }
        // Store headers and module blocks belong only to store files.
        if isStoreHeader() { return fail(Code.invalidSchemaHeader, entryStart) != nil }
        if isItemWord("module") { return fail(Code.unexpectedModule, entryStart, end: entryStart + 6) != nil }
        if items >= maximumItems { return setLimit("MaxLiteralItems", maximumItems, entryStart) != nil }
        items += 1
        if record && bytes[entryStart] == 64 { return fail(Code.invalidKey, entryStart) != nil }
        return mapEntry(depth: 0, record: record, &entries)
    }

    // Reads a Map entry, one whose value could not be read only where all errors are asked for; false without a value.
    private mutating func mapEntry(depth: Int, record: Bool, _ entries: inout MapEntries) -> Bool {
        let keyStart = position
        guard let (key, isHandle) = mapKey(&entries.seen, record: record) else { return false }
        let implied = keyOnly()
        whitespaceBeforeValue(implied)
        let valueStart = position
        if let value = implied ? .boolean(true) : value(depth: depth, block: true) {
            entries.add(key, keyStart, isHandle, value, valueStart)
            return true
        }
        if recovery != nil { entries.add(key, keyStart, isHandle, .error(keyStart), keyStart) }
        return false
    }

    fileprivate static func handleKeyFlags(_ flags: [Bool]) -> [Bool] { flags.contains(true) ? flags : [] }

    // A Map key: a Text key, or a handle without a version or ref, or a reference without a pin. `identity` compares
    // keys; a handle's never equals a Text's or a reference's. A malformed handle records its error.
    private mutating func entryKey() -> (key: String, isHandle: Bool, identity: [Unicode.Scalar])? {
        whitespace()
        guard position < bytes.count, bytes[position] == 64 else {
            guard let key = key() else { return nil }
            return (key, false, ["t"] + Array(key.unicodeScalars))
        }
        let start = position
        let scanned = scanHandle(start)
        guard let handle = scanned, !handle.versioned, handle.pin == nil else {
            fail(Code.invalidHandle, start, end: scanned?.end ?? start + 1)
            return nil
        }
        position = handle.end
        return (String(decoding: bytes[start..<handle.end], as: UTF8.self), true, [handle.reference ? "r" : "h"] + handle.identity)
    }

    private mutating func handle() -> GesDocumentNode? {
        let start = position
        guard let handle = scanHandle(start) else { return fail(Code.invalidHandle, start, end: start + 1) }
        position = handle.end
        let text = String(decoding: bytes[(handle.reference ? start + 1 : start)..<(handle.pin ?? handle.end)], as: UTF8.self)
        return handle.reference ? .reference(text, pinned: handle.pin != nil, offset: start) : .handle(text, pinned: handle.pin != nil, offset: start)
    }

    // A value starts after whitespace; a key-only entry has none.
    private mutating func whitespaceBeforeValue(_ implied: Bool) {
        if !implied { whitespace() }
    }

    private func isSchemaHeader() -> Bool { startsWord(":Schema") }

    private mutating func schemaHeader(_ schema: inout GesDocumentSchemaSyntax) -> Bool {
        position += 7
        whitespace()
        let open = position
        if !consume(40) {
            fail(Code.invalidSchemaHeader, position)
            return false
        }
        whitespace()
        let start = position
        if position == bytes.count {
            fail(Code.unclosedBracket, open)
            return false
        }
        if consume(58) {
            if let name = name(), GesLiteralForms.isRecordTypeName(name) { schema = .type(name) }
        } else if bytes[position] == 34 || bytes[position] == 39 {
            guard let path = quoted() else {
                fail(Code.unclosedText, start)
                return false
            }
            if !path.isEmpty { schema = .file(path) }
        }
        if schema == .none {
            fail(Code.invalidSchemaHeader, start)
            return false
        }
        switch separator(41, open) {
        case 1: return true
        case 0:
            fail(Code.invalidSchemaHeader, position)
            return false
        default: return false
        }
    }

    // Before the value after a Map or root key: true for a key-only entry, whose value is true; otherwise the value
    // starts on the key's line.
    private mutating func keyOnly() -> Bool {
        spacesAndComments()
        return position == bytes.count || atLineBreak || bytes[position] == 44 || bytes[position] == 93
    }

    // Nested values recurse through `value`, `collection`, `list`/`map`, `typed`, `typedArguments`, `messageArguments`
    // and `messageEnd`. Debug builds reserve stack for every local of a function on each call, so these stay
    // payload-free dispatchers and leave non-recursive work to their own functions: documents may nest to the
    // MaxLiteralDepth limit on a 512 KB Swift concurrency thread.
    // With `block`, the value stands at a place that takes a block (specs/Documents.md#blocks).
    private mutating func value(depth: Int, block: Bool = false) -> GesDocumentNode? {
        whitespace()
        let start = position
        let items = self.items
        let form = position < bytes.count && bytes[position] == 58
        if form { forms += 1 }
        let value = valueAtPosition(depth: depth)
        if form { forms -= 1 }
        // A value that is no literal may be a block or a bare name, which keep the error plain reading reports for them.
        if value == nil && names && forms == 0, let pending = error, pending.limitName == nil {
            if block, parts == 0, let headEnd = blockHeadEnd(start) {
                error = nil
                self.items = items
                hasNames = true
                return self.block(start, headEnd, pending, depth: depth)
            }
            return bareName(start, items, pending)
        }
        return value
    }

    // The end of a block's head word at `start`: a tag name other than true, false and nothing that `{` follows
    // directly, or spaces or tabs and then `{` or the start of a value; nil when no block starts there.
    private func blockHeadEnd(_ start: Int) -> Int? {
        guard start < bytes.count, GesNames.lower(bytes[start]) else { return nil }
        var end = start
        while end < bytes.count && Self.nameByte(bytes[end]) { end += 1 }
        let word = String(decoding: bytes[start..<end], as: UTF8.self)
        guard GesNames.plain(word), word != "true", word != "false", word != "nothing", end < bytes.count else { return nil }
        if bytes[end] == 123 { return end }
        guard bytes[end] == 32 || bytes[end] == 9 else { return nil }
        var next = end
        while next < bytes.count && (bytes[next] == 32 || bytes[next] == 9) { next += 1 }
        return next < bytes.count && (bytes[next] == 123 || startsValue(next)) ? end : nil
    }

    // Whether a value may start at `index`: a quote, `@`, `:`, `[`, `#`, a digit, a sign or `.`, a letter or `_`.
    private func startsValue(_ index: Int) -> Bool {
        let byte = bytes[index]
        if byte == 47 && index + 1 < bytes.count && bytes[index + 1] == 47 { return false }
        switch byte {
        case 39, 34, 64, 58, 91, 35, 43, 45, 46, 95: return true
        default: return GesNames.alnum(byte)
        }
    }

    // A block `head positional, label: value { body }` whose head ends at `headEnd` (specs/Documents.md#blocks). Its
    // pending error is the one reading reported before blocks were read: the plain error of a head that `{` follows
    // directly, otherwise document.unexpectedToken at the token after the head.
    private mutating func block(_ start: Int, _ headEnd: Int, _ plain: GesDocumentDiagnostic, depth: Int) -> GesDocumentNode? {
        position = headEnd
        while bytes[position] == 32 || bytes[position] == 9 { position += 1 }
        let pending = position == headEnd ? plain : diagnostic(Code.unexpectedToken, position)
        blockHeads.append(start)
        if depth >= 64 { return setLimit("MaxLiteralDepth", 64, start) }
        if items >= maximumItems { return setLimit("MaxLiteralItems", maximumItems, start) }
        items += 1
        var parts = BlockParts()
        if bytes[position] != 123 && !blockParts(&parts, depth: depth + 1) { return nil }
        var body: GesDocumentNode?
        var open = -1
        if position < bytes.count && bytes[position] == 123 {
            open = position
            if depth + 1 >= 64 { return setLimit("MaxLiteralDepth", 64, open) }
            if items >= maximumItems { return setLimit("MaxLiteralItems", maximumItems, open) }
            items += 1
            position += 1
            bodies += 1
            body = blockBody(depth: depth + 2, open: open)
            bodies -= 1
            if body == nil { return nil }
        }
        contained(start, parts.broken)
        let head = String(decoding: bytes[start..<headEnd], as: UTF8.self)
        return .block(
            GesDocumentNode.Block(
                head: head,
                positional: parts.positional,
                positionalOffset: parts.positionalOffset,
                labels: parts.labels,
                values: parts.values,
                labelOffsets: parts.labelOffsets,
                valueOffsets: parts.valueOffsets,
                body: body,
                open: open,
                pending: pending,
                offset: start
            )
        )
    }

    // The positional and labelled values of a block.
    private struct BlockParts {
        var positional: GesDocumentNode?
        var positionalOffset = -1
        var labels: [String] = []
        var known = LabelSet()
        var values: [GesDocumentNode] = []
        var labelOffsets: [Int] = []
        var valueOffsets: [Int] = []
        var broken = false
    }

    // Reads the parts of a block after its head: a positional value or a labelled one, then after each comma further
    // labelled values; a comma that no label follows belongs to the container. False after a failure.
    private mutating func blockParts(_ parts: inout BlockParts, depth: Int) -> Bool {
        while true {
            if !item() { return false }
            if let labelEnd = labelEnd() {
                let labelStart = position
                let label = String(decoding: bytes[labelStart..<labelEnd], as: UTF8.self)
                if parts.known.contains(label, in: parts.labels) {
                    fail(Code.duplicateKey, labelStart)
                    if !recoverPart(labelStart) { return false }
                    parts.broken = true
                } else {
                    position = labelEnd
                    spacesAndComments()
                    position += 1
                    let implied = partKeyOnly()
                    whitespaceBeforeValue(implied)
                    let valueStart = position
                    guard let parsed = part(implied ? .boolean(true) : partValue(depth: depth), labelStart, valueStart, &parts) else { return false }
                    parts.labels.append(label)
                    parts.labelOffsets.append(labelStart)
                    parts.valueOffsets.append(valueStart)
                    parts.values.append(parsed)
                }
            } else {
                let start = position
                parts.positionalOffset = start
                guard let parsed = part(partValue(depth: depth), start, start, &parts) else { return false }
                parts.positional = parsed
            }
            spacesAndComments()
            if position == bytes.count || bytes[position] != 44 { return true }
            let comma = position
            position += 1
            whitespace()
            if labelEnd() == nil {
                position = comma
                return true
            }
        }
    }

    // A part of a block, in the place of which an error node stands where it failed to read and all errors are asked for.
    private mutating func part(_ value: GesDocumentNode?, _ start: Int, _ valueStart: Int, _ parts: inout BlockParts) -> GesDocumentNode? {
        if recovery == nil { return value }
        if value == nil {
            if !recoverPart(start) { return nil }
            parts.broken = true
            return .error(start)
        }
        return unbalanced(at: start) || unbalanced(at: valueStart) ? .error(start) : value
    }

    // A positional or labelled value, inside which no word starts a block.
    private mutating func partValue(depth: Int) -> GesDocumentNode? {
        self.parts += 1
        defer { self.parts -= 1 }
        return value(depth: depth)
    }

    // The end of a block label at the position, a field name that a colon follows on its line, or nil.
    private func labelEnd() -> Int? {
        var index = position
        guard index < bytes.count, GesNames.lower(bytes[index]) else { return nil }
        while index < bytes.count && GesNames.alnum(bytes[index]) { index += 1 }
        let end = index
        while index < bytes.count && (bytes[index] == 32 || bytes[index] == 9) { index += 1 }
        return index < bytes.count && bytes[index] == 58 ? end : nil
    }

    // Before the value of a block label: true for a key-only label, whose value is true.
    private mutating func partKeyOnly() -> Bool {
        spacesAndComments()
        guard position < bytes.count, !atLineBreak else { return true }
        let byte = bytes[position]
        return byte == 44 || byte == 93 || byte == 123 || byte == 125
    }

    // The elements of a block body after its `{`, separated like List items.
    private mutating func blockBody(depth: Int, open: Int) -> GesDocumentNode? {
        whitespace()
        if consume(125) { return .list([], offsets: []) }
        if position == bytes.count { return fail(Code.unclosedBracket, open) }
        var items = ListItems()
        while position < bytes.count {
            if !item() { return nil }
            whitespace()
            items.offsets.append(position)
            let next = itemEnd(value(depth: depth, block: true), &items, close: 125, open: open)
            if next < 0 { return nil }
            if next > 0 {
                contained(open, items.broken)
                return .list(items.values, offsets: items.offsets)
            }
        }
        return nil
    }

    private mutating func valueAtPosition(depth: Int) -> GesDocumentNode? {
        whitespace()
        switch valueForm() {
        case 1: return depth >= 64 ? setLimit("MaxLiteralDepth", 64, position) : collection(depth: depth + 1)
        case 2:
            let saved = position
            if let result = typed(depth: depth) { return result }
            if error != nil { return nil }
            position = saved
            return leaf(depth: depth)
        case 3: return spatial(depth: depth, point: false)
        case 4: return spatial(depth: depth, point: true)
        default: return leaf(depth: depth)
        }
    }

    /// Whether a store file reads the text as one bare name of the form, a type also as a reference `@Name`, which a place
    /// that only a `:Type` value fits reads as that type (specs/Documents.md#references).
    @_spi(Syntax) public static func readsAsStoreName(_ text: String, _ form: GesDocumentNameForm) -> Bool {
        var reader = Self(Array(text.utf8), references: true, names: true)
        guard let value = reader.value(depth: 0), reader.error == nil, reader.position == reader.bytes.count else { return false }
        switch value {
        case .name(let written, _, _, _, _): return written == form
        case .reference(let name, let pinned, _): return form == .type && !pinned && text == "@" + name
        default: return false
        }
    }

    // A bare name ending where a value ends: a type reference `@Name`, `@Name(:P)` or `:Name`, names joined by `.`, or a
    // message name with its labels, `SetLevel(level, _)`. On success the pending error is cleared and the item count
    // restored; otherwise the error stays.
    private mutating func bareName(_ start: Int, _ items: Int, _ pending: GesDocumentDiagnostic) -> GesDocumentNode? {
        guard start < bytes.count else { return nil }
        var index = start
        var name: GesDocumentNode?
        if bytes[index] == 58 || bytes[index] == 64 {
            if let reference = GesTypeReferenceText.read(bytes, &index) { name = .name(form: .type, name: reference.text, labels: [], pending: pending, offset: start) }
        } else if GesNames.lower(bytes[index]) || GesNames.upper(bytes[index]) || bytes[index] == 95 {
            while true {
                while index < bytes.count && Self.nameByte(bytes[index]) { index += 1 }
                if index + 1 >= bytes.count || bytes[index] != 46 || !(GesNames.lower(bytes[index + 1]) || GesNames.upper(bytes[index + 1]) || bytes[index + 1] == 95) { break }
                index += 1
            }
            let word = String(decoding: bytes[start..<index], as: UTF8.self)
            if index < bytes.count && bytes[index] == 40 {
                guard GesText.isUpperName(word), let labels = labels(&index) else { return nil }
                name = .name(form: .signature, name: word, labels: labels, pending: pending, offset: start)
            } else {
                name = .name(form: .word, name: word, labels: [], pending: pending, offset: start)
            }
        }
        guard let name else { return nil }
        if index < bytes.count && !Self.space(bytes[index]) && bytes[index] != 44 && bytes[index] != 93 && bytes[index] != 41 && !(bodies > 0 && bytes[index] == 125)
            && !(index + 1 < bytes.count && bytes[index] == 47 && bytes[index + 1] == 47)
        {
            return nil
        }
        position = index
        error = nil
        self.items = items
        hasNames = true
        return name
    }

    // The labels of a bare signature after its name, each a field name or `_` and none twice; nil when they are no labels.
    private func labels(_ index: inout Int) -> [String]? {
        var labels: [String] = []
        var known = LabelSet()
        index += 1
        while index < bytes.count && Self.space(bytes[index]) { index += 1 }
        if index < bytes.count && bytes[index] == 41 {
            index += 1
            return []
        }
        while index < bytes.count {
            let start = index
            while index < bytes.count && Self.nameByte(bytes[index]) { index += 1 }
            let label = String(decoding: bytes[start..<index], as: UTF8.self)
            if label != "_" && !GesText.isLowerName(label) || known.contains(label, in: labels) && label != "_" { return nil }
            labels.append(label)
            while index < bytes.count && Self.space(bytes[index]) { index += 1 }
            if index == bytes.count { return nil }
            if bytes[index] == 41 {
                index += 1
                return labels
            }
            if bytes[index] != 44 { return nil }
            index += 1
            while index < bytes.count && Self.space(bytes[index]) { index += 1 }
        }
        return nil
    }

    // 1 for a collection, 2 for an explicit `:Type(...)` form to try first, 3 and 4 for a Vector and a Point, 0 for any
    // other value.
    private func valueForm() -> Int {
        if position == bytes.count { return 0 }
        if bytes[position] == 91 { return 1 }
        if bytes[position] != 58 { return 0 }
        if startsWord(":Vector") { return 3 }
        if startsWord(":Point") { return 4 }
        return starts(":Dice[") || starts(":Bytes[") ? 0 : 2
    }

    // Text, Dice rolls, Bytes or an unquoted token; `value` dispatches Vectors and Points itself.
    private mutating func leaf(depth: Int) -> GesDocumentNode? {
        if position == bytes.count { return fail(Code.unexpectedToken, position) }
        if bytes[position] == 34 || bytes[position] == 39 { return quotedValue() }
        if bytes[position] == 64 { return handle() }
        if starts(":Bytes") { return dice(depth: depth, bytes: true) }
        return starts(":Dice") ? dice(depth: depth, bytes: false) : scalar()
    }

    private mutating func quotedValue() -> GesDocumentNode? {
        let valueStart = position
        guard let text = quoted() else { return fail(Code.unclosedText, valueStart) }
        return .text(text)
    }

    private mutating func scalar() -> GesDocumentNode? {
        let start = position
        position = GesNumberLiteral.tokenEnd(bytes, from: position, brackets: true)
        endTokenAtComment(start)
        if bodies > 0, let brace = bytes[start..<position].firstIndex(of: 125) { position = brace }
        if start == position { return fail(Code.unexpectedToken, position) }
        let token = String(decoding: bytes[start..<position], as: UTF8.self)
        switch token {
        case "true": return .boolean(true)
        case "false": return .boolean(false)
        case "nothing": return .nothing
        default: break
        }
        if token.hasPrefix("#") {
            let tag = String(token.dropFirst())
            guard GesNames.plain(tag) else { return fail(Code.invalidLiteral, start, end: position) }
            return .tag(tag)
        }
        let number = GesNumberLiteral.read(token, percentage: token.hasSuffix("%"), allowGrouping: false)
        if !number.isValid { return tokenFailure(start, position) }
        // A number token that constructs nothing, such as `NaN` or `Infinity%`, is no value in a document.
        return number.kind == .nothing ? fail(Code.invalidLiteral, start, end: position) : .number(number)
    }

    private mutating func name() -> String? {
        let start = position
        while position < bytes.count && Self.nameByte(bytes[position]) { position += 1 }
        return start == position ? nil : String(decoding: bytes[start..<position], as: UTF8.self)
    }

    static func nameByte(_ byte: UInt8) -> Bool { GesNames.lower(byte) || (65...90).contains(byte) || GesNames.digit(byte) || byte == 95 }

    // The opened form `:Type(` of a built-in data type.
    private struct TypedHead {
        enum Form { case data, handler, message }

        let type: String
        let open: Int
        let form: Form
    }

    private mutating func typed(depth: Int) -> GesDocumentNode? {
        let formStart = position
        if depth >= 64 { return setLimit("MaxLiteralDepth", 64, formStart) }
        guard let head = typedHead(formStart) else { return nil }
        if head.type == "type" { return typeValueForm(head, formStart: formStart) }
        if head.type == "handlerSet" { return handlerSetForm(head, formStart: formStart) }
        switch head.form {
        case .data: return typedArguments(depth: depth + 1, head, formStart: formStart)
        case .handler: return handlerForm(formStart: formStart, outerOpen: head.open)
        case .message:
            guard let message = messageArguments(depth: depth + 1, formStart: formStart, outerOpen: head.open) else { return nil }
            return messageEnd(depth: depth + 1, message, formStart: formStart, outerOpen: head.open)
        }
    }

    private mutating func typedHead(_ formStart: Int) -> TypedHead? {
        position += 1
        guard let name = name(), GesNames.type(name) else {
            fail(Code.invalidLiteral, formStart)
            return nil
        }
        // Built-in names are case-sensitive; documents know no Program Record constructors.
        guard GesLiteralForms.isBuiltinName(name) else {
            fail(Code.unknownType, formStart)
            return nil
        }
        let type = GesLiteralForms.formName(name)
        whitespace()
        let open = position
        // `:Dice [...]` with whitespace is the Dice result literal, read after this form fails.
        guard consume(40) else {
            if type != "dice" && type != "bytes" { fail(Code.invalidLiteral, formStart) }
            return nil
        }
        whitespace()
        var form = TypedHead.Form.data
        if ["handler", "message"].contains(type), position < bytes.count, (65...90).contains(bytes[position]) {
            form = type == "handler" ? .handler : .message
        }
        return TypedHead(type: type, open: open, form: form)
    }

    // `:Type(...)` holds one type reference, never a value.
    private mutating func typeValueForm(_ head: TypedHead, formStart: Int) -> GesDocumentNode? {
        guard let reference = GesTypeReferenceText.read(bytes, &position) else { return fail(Code.invalidLiteral, formStart) }
        whitespace()
        if position == bytes.count { return fail(Code.unclosedBracket, head.open) }
        return consume(41) ? .typeValue(reference.text) : fail(Code.invalidLiteral, formStart)
    }

    // `:HandlerSet(Name(labels), ...)` after its opening parenthesis: distinct signatures, a repeated one is a duplicate key.
    private mutating func handlerSetForm(_ head: TypedHead, formStart: Int) -> GesDocumentNode? {
        var handlers: [GesDocumentNode] = []
        var seen: Set<String> = []
        if position == bytes.count { return fail(Code.unclosedBracket, head.open) }
        if consume(41) { return .handlerSet([]) }
        while position < bytes.count {
            if !item() { return nil }
            let handlerStart = position
            guard let name = name(), GesNames.type(name) else { return fail(Code.invalidLiteral, formStart) }
            whitespace()
            let handlerOpen = position
            if !consume(40) { return fail(Code.invalidLiteral, formStart) }
            whitespace()
            var labels: [String] = []
            var known = LabelSet()
            if position == bytes.count { return fail(Code.unclosedBracket, handlerOpen) }
            if !consume(41) {
                while position < bytes.count {
                    if !item() { return nil }
                    let labelStart = position
                    guard let label = self.name() else { return fail(Code.invalidLiteral, formStart) }
                    if label != "_" && !GesNames.plain(label) { return fail(Code.invalidKey, labelStart) }
                    if label != "_" && known.contains(label, in: labels) { return fail(Code.duplicateKey, labelStart) }
                    labels.append(label)
                    let next = separator(41, handlerOpen)
                    if next < 0 { return nil }
                    if next > 0 { break }
                }
            }
            if !seen.insert(name + "(" + labels.joined(separator: ",") + ")").inserted { return fail(Code.duplicateKey, handlerStart) }
            handlers.append(.handler(name: name, labels: labels))
            let next = separator(41, head.open)
            if next < 0 { return nil }
            if next > 0 { break }
        }
        return position > 0 && bytes[position - 1] == 41 ? .handlerSet(handlers) : nil
    }

    private mutating func typedArguments(depth: Int, _ head: TypedHead, formStart: Int) -> GesDocumentNode? {
        var labels: [String] = []
        var known = LabelSet()
        var args: [GesDocumentNode] = []
        var offsets: [Int] = []
        if position == bytes.count { return fail(Code.unclosedBracket, head.open) }
        if !consume(41) {
            while position < bytes.count {
                if !item() { return nil }
                guard let label = argumentLabel(labels, &known, open: head.open) else { return nil }
                offsets.append(position)
                let argument: GesDocumentNode
                if let kind = seriesKind(head.type, first: label == "kind" || (label == "_" && args.isEmpty)) {
                    argument = kind
                } else {
                    guard let parsed = value(depth: depth) else { return nil }
                    argument = parsed
                }
                labels.append(label)
                args.append(argument)
                let next = separator(41, head.open)
                if next < 0 { return nil }
                if next > 0 { break }
            }
            if position == 0 || bytes[position - 1] != 41 { return nil }
        }
        if GesLiteralForms.positions(head.type, labels) == nil { return fail(Code.invalidLiteral, formStart) }
        return .form(type: head.type, labels: labels, arguments: args, offset: formStart, offsets: offsets)
    }

    // An optional `label:` before a constructor or Message argument: "_" when unlabeled, nil after a failure.
    private mutating func argumentLabel(_ labels: [String], _ known: inout LabelSet, open: Int) -> String? {
        let saved = position
        var label = key()
        spacesAndComments()
        if label == nil || !consume(58) {
            label = "_"
            position = saved
        } else if !GesNames.plain(label!) {
            fail(Code.invalidKey, saved)
            return nil
        } else if known.contains(label!, in: labels) {
            fail(Code.duplicateKey, saved)
            return nil
        }
        whitespace()
        if position == bytes.count {
            fail(Code.unclosedBracket, open)
            return nil
        }
        return label
    }

    // The built-in sequence name as the first `:Series(...)` argument; nil, without consuming input, otherwise.
    private mutating func seriesKind(_ type: String, first: Bool) -> GesDocumentNode? {
        guard first, type == "series", position < bytes.count, GesNames.lower(bytes[position]) else { return nil }
        let valueStart = position
        let kind = name()
        if kind == "fibonacci" || kind == "factorial" { return .text(kind!) }
        position = valueStart
        return nil
    }

    // The message name and opening parenthesis inside `:Handler(` or `:Message(`.
    private mutating func messageHead(_ formStart: Int) -> (name: String, open: Int)? {
        guard let name = name(), GesNames.type(name) else {
            fail(Code.invalidLiteral, formStart)
            return nil
        }
        whitespace()
        let open = position
        guard consume(40) else {
            fail(Code.invalidLiteral, formStart)
            return nil
        }
        whitespace()
        if position == bytes.count {
            fail(Code.unclosedBracket, open)
            return nil
        }
        return (name, open)
    }

    private mutating func handlerForm(formStart: Int, outerOpen: Int) -> GesDocumentNode? {
        guard let (name, open) = messageHead(formStart) else { return nil }
        var labels: [String] = []
        var known = LabelSet()
        if !consume(41) {
            while position < bytes.count {
                if !item() { return nil }
                let labelStart = position
                guard let label = self.name() else { return fail(Code.invalidLiteral, formStart) }
                if label != "_" && !GesNames.plain(label) { return fail(Code.invalidKey, labelStart) }
                if label != "_" && known.contains(label, in: labels) { return fail(Code.duplicateKey, labelStart) }
                labels.append(label)
                let next = separator(41, open)
                if next < 0 { return nil }
                if next > 0 { break }
            }
        }
        whitespace()
        return closeMessage(.handler(name: name, labels: labels), outerOpen: outerOpen)
    }

    // The `Name(arguments)` of a Message form, before optional tags.
    private mutating func messageArguments(depth: Int, formStart: Int, outerOpen: Int) -> GesDocumentNode? {
        guard let head = messageHead(formStart) else { return nil }
        var labels: [String] = []
        var known = LabelSet()
        var args: [GesDocumentNode] = []
        if !consume(41) {
            while position < bytes.count {
                if !item() { return nil }
                guard let label = argumentLabel(labels, &known, open: head.open) else { return nil }
                guard let arg = value(depth: depth) else { return nil }
                labels.append(label)
                args.append(arg)
                let next = separator(41, head.open)
                if next < 0 { return nil }
                if next > 0 { break }
            }
        }
        if recovery != nil { markMessage(formStart, args) }
        return .message(name: head.name, labels: labels, arguments: args, offset: formStart)
    }

    // Optional `with` tags and the closing parenthesis of a Message form.
    private mutating func messageEnd(depth: Int, _ message: GesDocumentNode, formStart: Int, outerOpen: Int) -> GesDocumentNode? {
        whitespace()
        if !startsWord("with") { return closeMessage(message, outerOpen: outerOpen) }
        position += 4
        var tags: [GesDocumentNode] = []
        while true {
            guard let tag = value(depth: depth) else { return nil }
            tags.append(tag)
            let next = separator(41, outerOpen)
            if next < 0 { return nil }
            if next > 0 { break }
        }
        if recovery != nil { markMessage(formStart, tags) }
        return .form(type: "message", labels: ["_", "tags"], arguments: [message, .list(tags, offsets: [])], offset: formStart)
    }

    private mutating func closeMessage(_ result: GesDocumentNode, outerOpen: Int) -> GesDocumentNode? {
        if consume(41) { return result }
        return position == bytes.count ? fail(Code.unclosedBracket, outerOpen) : fail(Code.unexpectedToken, position)
    }

    private mutating func spatial(depth: Int, point: Bool) -> GesDocumentNode? {
        let formStart = position
        position += point ? 6 : 7
        whitespace()
        let open = position
        if !consume(40) { return fail(Code.invalidLiteral, formStart) }
        if depth >= 64 { return setLimit("MaxLiteralDepth", 64, formStart) }
        var components = [Double](repeating: 0, count: 3)
        var unit: GesQuantityUnit?
        var labeled: Bool?
        var previous = -1
        whitespace()
        if position == bytes.count { return fail(Code.unclosedBracket, open) }
        if consume(41) { return .spatial(point: point, x: 0, y: 0, z: 0, unit: .none) }
        while position < bytes.count {
            if !item() { return nil }
            let hasLabel = (120...122).contains(bytes[position])
            if let labeled, labeled != hasLabel { return fail(Code.invalidLiteral, formStart) }
            labeled = hasLabel
            var index = previous + 1
            let labelStart = position
            if hasLabel {
                index = Int(bytes[position] - 120)
                position += 1
                spacesAndComments()
                if !consume(58) { return fail(Code.invalidLiteral, formStart) }
                whitespace()
                if position == bytes.count { return fail(Code.unclosedBracket, open) }
            }
            if hasLabel && index == previous { return fail(Code.duplicateKey, labelStart) }
            if index > 2 || index <= previous || (previous >= 0 && index != previous + 1) { return fail(Code.invalidLiteral, formStart) }
            previous = index
            let start = position
            position = GesNumberLiteral.tokenEnd(bytes, from: position, brackets: false)
            endTokenAtComment(start)
            if start == position { return fail(Code.unexpectedToken, position) }
            let token = String(decoding: bytes[start..<position], as: UTF8.self)
            let number = GesNumberLiteral.read(token, percentage: token.hasSuffix("%"), allowGrouping: false)
            guard number.isValid else { return tokenFailure(start, position) }
            guard number.kind != .nothing else { return fail(Code.invalidLiteral, formStart) }
            if let unit, unit != number.unit { return fail(Code.invalidLiteral, formStart) }
            unit = number.unit
            components[index] = number.kind == .integer ? Double(number.integerValue) : number.floatValue
            let next = separator(41, open)
            if next < 0 { return nil }
            if next > 0 { return .spatial(point: point, x: components[0], y: components[1], z: components[2], unit: unit!) }
        }
        return nil
    }

    // `:Dice` or `:Bytes` followed by its bracketed values, after the explicit `:Dice(...)` or `:Bytes(...)` form did
    // not apply.
    private mutating func dice(depth: Int, bytes isBytes: Bool) -> GesDocumentNode? {
        let valueStart = position
        position += isBytes ? 6 : 5
        whitespace()
        if position == bytes.count || bytes[position] != 91 { return fail(Code.invalidLiteral, valueStart) }
        if depth >= 64 { return setLimit("MaxLiteralDepth", 64, position) }
        return isBytes ? readBytes(formStart: valueStart) : readDice(formStart: valueStart)
    }

    // `:Bytes[...]` holds integer literals from 0 to 255.
    private mutating func readBytes(formStart: Int) -> GesDocumentNode? {
        let open = position
        position += 1
        whitespace()
        if consume(93) { return .bytes([]) }
        if position == bytes.count { return fail(Code.unclosedBracket, open) }
        var values: [UInt8] = []
        while position < bytes.count {
            if !item() { return nil }
            if !GesNames.digit(bytes[position]) { return fail(Code.invalidLiteral, formStart) }
            guard let item = value(depth: 0) else { return nil }
            guard case .number(let number) = item, number.kind == .integer, number.unit == .none, number.integerValue >= 0, number.integerValue <= 255 else {
                return fail(Code.invalidLiteral, formStart)
            }
            values.append(UInt8(number.integerValue))
            let next = separator(93, open)
            if next < 0 { return nil }
            if next > 0 { return .bytes(values) }
        }
        return nil
    }

    private mutating func readDice(formStart: Int) -> GesDocumentNode? {
        let open = position
        position += 1
        whitespace()
        if consume(93) { return .dice([]) }
        if position == bytes.count { return fail(Code.unclosedBracket, open) }
        var rolls: [Int32] = []
        while position < bytes.count {
            if !item() { return nil }
            if !GesNames.digit(bytes[position]) { return fail(Code.invalidLiteral, formStart) }
            guard let roll = value(depth: 0) else { return nil }
            guard case .number(let number) = roll, number.kind == .integer, number.unit == .none, number.integerValue > 0, number.integerValue <= Int32.max else {
                return fail(Code.invalidLiteral, formStart)
            }
            rolls.append(Int32(number.integerValue))
            let next = separator(93, open)
            if next < 0 { return nil }
            if next > 0 { return .dice(rolls) }
        }
        return nil
    }

    private mutating func collection(depth: Int) -> GesDocumentNode? {
        let open = position
        switch collectionStart() {
        case 0: return .list([], offsets: [])
        case 1: return .map(keys: [], values: [], keyOffsets: [], valueOffsets: [], handleKeys: [])
        case 2: return recovery == nil ? list(depth: depth, open: open) : allOfList(depth: depth, open: open)
        case 3: return recovery == nil ? map(depth: depth, open: open) : allOfMap(depth: depth, open: open)
        default: return nil
        }
    }

    // Opens a collection: 0 and 1 for the closed empty List and Map, 2 and 3 for a List or Map with entries, -1 on failure.
    private mutating func collectionStart() -> Int {
        let open = position
        position += 1
        whitespace()
        if consume(93) { return 0 }
        let contentStart = position
        if consume(58) {
            whitespace()
            if consume(93) { return 1 }
            position = contentStart
        }
        if position == bytes.count {
            fail(Code.unclosedBracket, open)
            return -1
        }
        let saved = position
        let isMap: Bool
        if bytes[position] == 64 {
            let end = scanHandle(position)?.end
            if let end { position = end }
            spacesAndComments()
            isMap = end != nil && consume(58)
        } else {
            let firstKey = key()
            spacesAndComments()
            isMap = firstKey != nil && consume(58)
        }
        position = saved
        return isMap ? 3 : 2
    }

    private mutating func list(depth: Int, open: Int) -> GesDocumentNode? {
        var values: [GesDocumentNode] = []
        var offsets: [Int] = []
        while position < bytes.count {
            if !item() { return nil }
            whitespace()
            offsets.append(position)
            guard let parsed = value(depth: depth, block: true) else { return nil }
            values.append(parsed)
            let next = separator(93, open)
            if next < 0 { return nil }
            if next > 0 { return .list(values, offsets: offsets) }
        }
        return nil
    }

    private mutating func map(depth: Int, open: Int) -> GesDocumentNode? {
        var keys: [String] = []
        var values: [GesDocumentNode] = []
        var keyOffsets: [Int] = []
        var valueOffsets: [Int] = []
        var handleKeys: [Bool] = []
        var seen: Set<[Unicode.Scalar]> = []
        while position < bytes.count {
            if !item() { return nil }
            whitespace()
            let keyStart = position
            guard let (key, isHandle) = mapKey(&seen) else { return nil }
            let implied = keyOnly()
            whitespaceBeforeValue(implied)
            let valueStart = position
            guard let parsed = implied ? .boolean(true) : value(depth: depth, block: true) else { return nil }
            keys.append(key)
            keyOffsets.append(keyStart)
            handleKeys.append(isHandle)
            valueOffsets.append(valueStart)
            values.append(parsed)
            let next = separator(93, open)
            if next < 0 { return nil }
            if next > 0 { return .map(keys: keys, values: values, keyOffsets: keyOffsets, valueOffsets: valueOffsets, handleKeys: Self.handleKeyFlags(handleKeys)) }
        }
        return nil
    }

    // The collections where all errors are asked for stand apart, because their state would cost every collection about 4 %.
    private mutating func allOfList(depth: Int, open: Int) -> GesDocumentNode? {
        var items = ListItems()
        while position < bytes.count {
            if !item() { return nil }
            whitespace()
            items.offsets.append(position)
            let next = itemEnd(value(depth: depth, block: true), &items, close: 93, open: open)
            if next < 0 { return nil }
            if next > 0 { return listEnd(items, open) }
        }
        return nil
    }

    // The items of a List or body while they are read.
    struct ListItems {
        var values: [GesDocumentNode] = []
        var offsets: [Int] = []
        var broken = false
        // Whether an entry was of the other kind, so that nobody knows whether the collection is a List or a Map.
        var mixed = false
    }

    // Adds an item, in the place of which an error node stands where it failed to read, and gives its end as `separator` does.
    private mutating func itemEnd(_ item: GesDocumentNode?, _ items: inout ListItems, close: UInt8, open: Int) -> Int {
        if let item {
            items.values.append(item)
            if recovery != nil { spoilItem(item, &items) }
            let next = separator(close, open)
            if next >= 0 { return next }
        }
        return recovery == nil ? -1 : recoverItem(item == nil, &items, close: close, open: open)
    }

    private mutating func listEnd(_ items: ListItems, _ open: Int) -> GesDocumentNode {
        // One of which no item could be read may be a List or a Map.
        if items.mixed || zip(items.values, items.offsets).allSatisfy({ tellsNothing($0, at: $1) }) { return .error(open) }
        contained(open, items.broken)
        return .list(items.values, offsets: items.offsets)
    }

    private mutating func allOfMap(depth: Int, open: Int) -> GesDocumentNode? {
        var entries = MapEntries()
        var state = MapState()
        while position < bytes.count {
            if !item() { return nil }
            whitespace()
            let start = position
            let count = entries.values.count
            let read = mapEntry(depth: depth, record: false, &entries)
            let next = mapEntryEnd(read, &entries, count, start, open, &state)
            if next < 0 { return nil }
            if next > 0 { return mapEnd(entries, open, state) }
        }
        return nil
    }

    private struct MapState {
        var broken = false
        var mixed = false
    }

    private mutating func mapEntryEnd(_ read: Bool, _ entries: inout MapEntries, _ count: Int, _ start: Int, _ open: Int, _ state: inout MapState) -> Int {
        if read {
            settle(&entries, count, start)
            let next = separator(93, open)
            if next >= 0 { return next }
        }
        let other = !isKeyed(start)
        let keyless = entries.values.count == count
        let extra = atExtraComma
        spoilLine(&entries)
        let next = recover(start, key: keyless, close: 93, open: open, silent: other && state.broken)
        if !extra { spoil(&entries, count, start) }
        state.mixed = state.mixed || other
        state.broken = true
        return next
    }

    private mutating func mapEnd(_ entries: MapEntries, _ open: Int, _ state: MapState) -> GesDocumentNode {
        // One of which no entry could be read whole may be a List or a Map.
        if state.mixed || entries.values.allSatisfy(\.isError) { return .error(open) }
        contained(open, state.broken)
        return entries.map()
    }

    // A Map entry key and its colon, of a record a field name; nil after a failure.
    private mutating func mapKey(_ seen: inout Set<[Unicode.Scalar]>, record: Bool = false) -> (String, Bool)? {
        whitespace()
        let keyStart = position
        let entryKey = entryKey()
        if error != nil { return nil }
        guard let (key, isHandle, identity) = entryKey else {
            fail(keyStart < bytes.count && (bytes[keyStart] == 34 || bytes[keyStart] == 39) ? Code.unclosedText : Code.invalidKey, keyStart)
            return nil
        }
        if record && !GesNames.plain(key) {
            fail(Code.invalidKey, keyStart)
            return nil
        }
        // A key in unbalanced text may belong to another Map.
        if (recovery == nil || !unbalanced(at: keyStart)) && !seen.insert(identity).inserted {
            fail(Code.duplicateKey, keyStart)
            return nil
        }
        spacesAndComments()
        if !consume(58) {
            fail(Code.missingColon, position)
            return nil
        }
        return (key, isHandle)
    }

    private mutating func key() -> String? {
        whitespace()
        if position == bytes.count { return nil }
        if bytes[position] == 34 || bytes[position] == 39 { return quoted() }
        let start = position
        if !GesNames.lower(bytes[position]) { return nil }
        position += 1
        while position < bytes.count && GesNames.alnum(bytes[position]) { position += 1 }
        return String(decoding: bytes[start..<position], as: UTF8.self)
    }

    private mutating func quoted() -> String? {
        if let recovery, !recovery.textEnd(position).closed { return nil }
        let quote = bytes[position]
        position += 1
        var output: [UInt8] = []
        while position < bytes.count {
            let byte = bytes[position]
            position += 1
            if byte != quote {
                output.append(byte)
                continue
            }
            if position < bytes.count && bytes[position] == quote {
                output.append(quote)
                position += 1
                continue
            }
            return String(decoding: output, as: UTF8.self)
        }
        return nil
    }

    // Ends one container entry: 1 when the container closes, 0 when another entry follows, -1 on failure. Line
    // breaks also end entries, and one trailing comma is accepted.
    private mutating func separator(_ close: UInt8, _ open: Int) -> Int {
        spacesAndComments()
        if consume(close) { return 1 }
        if position == bytes.count {
            fail(Code.unclosedBracket, open)
            return -1
        }
        if !consume(44) && !atLineBreak {
            fail(Code.unexpectedToken, position)
            return -1
        }
        whitespace()
        if position == bytes.count {
            fail(Code.unclosedBracket, open)
            return -1
        }
        if consume(close) { return 1 }
        if bytes[position] == 44 {
            fail(Code.unexpectedToken, position)
            return -1
        }
        return 0
    }

    // Classifies an unreadable value token.
    private mutating func tokenFailure(_ start: Int, _ end: Int) -> GesDocumentNode? {
        let first = bytes[start]
        if (65...90).contains(first) || GesNames.lower(first) || first == 95 { return fail(Code.unquotedText, start, end: end) }
        guard let suffix = unitSuffixStart(start, end) else { return fail(Code.invalidLiteral, start, end: end) }
        let ambiguous = Self.ambiguousSpellings.contains { $0.count == end - suffix && $0.elementsEqual(bytes[suffix..<end]) }
        return fail(ambiguous ? Code.ambiguousUnit : Code.unknownUnit, start, end: end)
    }

    // The ambiguous data spellings of `GesQuantityUnit.ambiguousSpelling` as UTF-8, matched as a whole suffix.
    private static let ambiguousSpellings: [[UInt8]] = ["KB/s", "Kb/s", "kb/s", "KB", "Kb", "kb"].map { Array($0.utf8) }

    // The start of the unit suffix when a numeric prefix is followed by an ASCII letter, `°` or `/`, else nil.
    private func unitSuffixStart(_ start: Int, _ end: Int) -> Int? {
        var index = start
        if index < end && (bytes[index] == 43 || bytes[index] == 45) { index += 1 }
        // An invalid hexadecimal number has no unit suffix.
        if end - index >= 2 && bytes[index] == 48 && bytes[index + 1] == 120 { return nil }
        var digits = skipDigits(&index, end)
        if index < end && bytes[index] == 46 {
            index += 1
            if skipDigits(&index, end) { digits = true }
        }
        if !digits { return nil }
        if index < end && (bytes[index] == 101 || bytes[index] == 69) {
            var exponent = index + 1
            if exponent < end && (bytes[exponent] == 43 || bytes[exponent] == 45) { exponent += 1 }
            if skipDigits(&exponent, end) { index = exponent }
        }
        guard index < end else { return nil }
        let byte = bytes[index]
        // `°` is U+00B0, encoded as C2 B0.
        return (65...90).contains(byte) || GesNames.lower(byte) || byte == 47 || (byte == 0xC2 && index + 1 < end && bytes[index + 1] == 0xB0) ? index : nil
    }

    private func skipDigits(_ index: inout Int, _ end: Int) -> Bool {
        guard index < end, GesNames.digit(bytes[index]) else { return false }
        index += 1
        while index < end && (GesNames.digit(bytes[index]) || bytes[index] == 95) { index += 1 }
        return true
    }

    // Records the first error.
    @discardableResult
    private mutating func fail(_ code: String, _ at: Int, end: Int? = nil) -> GesDocumentNode? {
        if error == nil { error = diagnostic(code, at, end: end) }
        return nil
    }

    // Without an explicit end, the range covers the `:Name` of a form, or the scalar at the position, or nothing at a
    // line break and at the end.
    func diagnostic(_ code: String, _ at: Int, end: Int? = nil) -> GesDocumentDiagnostic {
        var end = end ?? at
        if end == at && at < bytes.count {
            if bytes[at] == 58 && at + 1 < bytes.count && (GesNames.lower(bytes[at + 1]) || GesNames.upper(bytes[at + 1])) {
                end = at + 1
                while end < bytes.count && Self.nameByte(bytes[end]) { end += 1 }
            } else if bytes[at] != 10 && bytes[at] != 13 {
                end = at + 1
                while end < bytes.count && bytes[end] & 0xC0 == 0x80 { end += 1 }
            }
        }
        return Code(code, at, end)
    }

    @discardableResult
    private mutating func setLimit(_ name: String, _ value: Int, _ at: Int) -> GesDocumentNode? {
        if error == nil { error = Code(Code.limitExceeded, at, at, limitName: name, limitValue: value) }
        return nil
    }

    private mutating func item() -> Bool {
        if items >= maximumItems {
            setLimit("MaxLiteralItems", maximumItems, position)
            return false
        }
        items += 1
        return true
    }

    private mutating func consume(_ byte: UInt8) -> Bool {
        if position >= bytes.count || bytes[position] != byte { return false }
        position += 1
        return true
    }

    private var atComment: Bool { position + 1 < bytes.count && bytes[position] == 47 && bytes[position + 1] == 47 }

    private var atLineBreak: Bool { position < bytes.count && (bytes[position] == 10 || bytes[position] == 13) }

    mutating func whitespace() {
        spacesAndComments()
        while atLineBreak {
            position += 1
            spacesAndComments()
        }
    }

    // A comment ends an unquoted token.
    private mutating func endTokenAtComment(_ start: Int) {
        var index = start
        while index + 1 < position {
            if bytes[index] == 47 && bytes[index + 1] == 47 {
                position = index
                return
            }
            index += 1
        }
    }

    // Trivia between a key or label and its colon or value: documents keep both on one line.
    private mutating func spacesAndComments() {
        while position < bytes.count {
            if bytes[position] == 32 || bytes[position] == 9 {
                position += 1
            } else if atComment {
                while position < bytes.count && bytes[position] != 10 && bytes[position] != 13 { position += 1 }
            } else {
                return
            }
        }
    }

    static func space(_ byte: UInt8) -> Bool { byte == 32 || byte == 9 || byte == 10 || byte == 13 }

    private func starts(_ token: String) -> Bool { bytes[position...].starts(with: token.utf8) }

    // Whether the text continues with `word` and no further name character.
    private func startsWord(_ word: String) -> Bool {
        let end = position + word.utf8.count
        return starts(word) && (end == bytes.count || !Self.nameByte(bytes[end]))
    }
}
