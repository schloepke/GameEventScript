// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A value of a read document. Scalars carry their recognized value; Runtime builds the values of forms, messages
/// and handlers.
@_spi(Syntax) public indirect enum GesDocumentNode: Sendable, Hashable {
    case text(String)
    case boolean(Bool)
    case nothing
    case tag(String)
    case number(GesNumberLiteral)
    /// A List with the UTF-8 offset of each item, which schema checks report.
    case list([GesDocumentNode], offsets: [Int])
    /// A Map with the UTF-8 offsets of its keys and values, which schema checks report. `handleKeys` marks the keys
    /// written as handles, whose text form is the key; it is empty when no key is a handle.
    case map(keys: [String], values: [GesDocumentNode], keyOffsets: [Int], valueOffsets: [Int], handleKeys: [Bool])
    /// A handle such as `@Drone:7~120` in its text form as written; Runtime parses it. In a store's document, `pinned`
    /// marks a trailing `~`, which the text leaves out and which pins the handle to the named entry's hash. `offset` is
    /// the UTF-8 offset of its `@`.
    case handle(String, pinned: Bool = false, offset: Int = 0)
    /// A store reference such as `@hull.light~` by its name, whether a `~` pins it, and the UTF-8 offset of its `@`; a
    /// store replaces it by a handle (specs/Documents.md#references).
    case reference(String, pinned: Bool, offset: Int)
    case dice([Int32])
    case bytes([UInt8])
    case spatial(point: Bool, x: Double, y: Double, z: Double, unit: GesQuantityUnit)
    /// An explicit form such as `:Range(1, 5)` with its lowercase type, labels (`_` when unlabeled), arguments and
    /// the UTF-8 offset of its `:`, where construction errors point. `offsets` holds those of the arguments, which schema
    /// checks report, and is empty for a form that no source holds.
    case form(type: String, labels: [String], arguments: [GesDocumentNode], offset: Int, offsets: [Int] = [])
    /// The message of `:Message(Done(v: 1))` before its tags.
    case message(name: String, labels: [String], arguments: [GesDocumentNode], offset: Int)
    case handler(name: String, labels: [String])
    /// The type value of `:Type(:Quantity(m))` with its canonical reference text.
    case typeValue(String)
    /// The handler set of `:HandlerSet(Stop(), Go(x))`, its `handler` nodes in their order.
    case handlerSet([GesDocumentNode])
    /// A bare name that only a field type gives a value, such as `fault.text` or `SetLevel(level)`, read against a schema
    /// (specs/Documents.md#type-directed-names): how it is written, its name or canonical type reference text, the labels
    /// of a signature, the error plain reading reports for it, and the UTF-8 offset where it starts, which identifies it.
    case name(form: GesDocumentNameForm, name: String, labels: [String], pending: GesDocumentDiagnostic, offset: Int)
    /// A block `head positional, label: value { body }` read against a schema (specs/Documents.md#blocks).
    case block(Block)
    /// A part that could not be read, with the UTF-8 offset where it starts, in a document whose errors are all reported
    /// (specs/Documents.md#all-errors).
    case error(Int)

    /// A block of a document read against a schema: a neutral spelling of a record that only a schema check gives a value
    /// (specs/Documents.md#blocks).
    @_spi(Syntax) public struct Block: Sendable, Hashable {
        /// The head word, a tag name without `#`.
        @_spi(Syntax) public let head: String
        /// The positional value after the head, or nil.
        @_spi(Syntax) public let positional: GesDocumentNode?
        /// The UTF-8 offset of the positional value, or -1.
        @_spi(Syntax) public let positionalOffset: Int
        /// The labels of the labelled values in written order.
        @_spi(Syntax) public let labels: [String]
        /// The labelled values in written order.
        @_spi(Syntax) public let values: [GesDocumentNode]
        /// The UTF-8 offsets of the labels and of their values.
        @_spi(Syntax) public let labelOffsets: [Int]
        @_spi(Syntax) public let valueOffsets: [Int]
        /// The body as a List node, or nil without braces.
        @_spi(Syntax) public let body: GesDocumentNode?
        /// The UTF-8 offset of the body's `{`, or -1.
        @_spi(Syntax) public let open: Int
        /// The error reading reported for the text before blocks were read.
        @_spi(Syntax) public let pending: GesDocumentDiagnostic
        /// The UTF-8 offset of the head word, which identifies the block.
        @_spi(Syntax) public let offset: Int

        /// A copy with other parts, which a store uses to replace references.
        @_spi(Syntax) public func with(positional: GesDocumentNode?, values: [GesDocumentNode], body: GesDocumentNode?) -> Block {
            Block(
                head: head,
                positional: positional,
                positionalOffset: positionalOffset,
                labels: labels,
                values: values,
                labelOffsets: labelOffsets,
                valueOffsets: valueOffsets,
                body: body,
                open: open,
                pending: pending,
                offset: offset
            )
        }
    }

    /// The first bare name or block of a value in reading order, or nil; a block comes before its parts.
    @_spi(Syntax) public static func firstName(_ node: GesDocumentNode) -> GesDocumentNode? {
        switch node {
        case .name, .block: return node
        case .list(let items, _), .handlerSet(let items): return firstName(items)
        case .map(_, let values, _, _, _): return firstName(values)
        case .form(_, _, let arguments, _, _), .message(_, _, let arguments, _): return firstName(arguments)
        default: return nil
        }
    }

    private static func firstName(_ nodes: [GesDocumentNode]) -> GesDocumentNode? {
        for node in nodes {
            if let name = firstName(node) { return name }
        }
        return nil
    }

    /// Whether the value could not be read.
    @_spi(Syntax) public var isError: Bool {
        if case .error = self { return true }
        return false
    }

    /// Whether a part of the value at `offset` could not be read; `broken` holds where the containers begin that lack a part.
    @_spi(Syntax) public func holdsErrors(_ broken: Set<Int>, at offset: Int) -> Bool {
        switch self {
        case .error: return true
        case .list(let items, let offsets): return broken.contains(offset) || Self.holdErrors(items, broken, offsets)
        case .map(_, let values, _, let offsets, _): return broken.contains(offset) || Self.holdErrors(values, broken, offsets)
        case .form(_, _, let arguments, _, let offsets): return broken.contains(offset) || Self.holdErrors(arguments, broken, offsets)
        case .message: return broken.contains(offset)
        case .block(let block):
            return broken.contains(offset) || block.positional?.holdsErrors(broken, at: block.positionalOffset) == true || Self.holdErrors(block.values, broken, block.valueOffsets)
                || block.body?.holdsErrors(broken, at: block.open) == true
        default: return false
        }
    }

    private static func holdErrors(_ nodes: [GesDocumentNode], _ broken: Set<Int>, _ offsets: [Int]) -> Bool {
        zip(nodes, offsets).contains { $0.holdsErrors(broken, at: $1) }
    }

    /// A Map without some of its entries, in order.
    @_spi(Syntax) public func without(_ entries: Set<Int>) -> GesDocumentNode {
        guard case .map(var keys, var values, var keyOffsets, var valueOffsets, var handleKeys) = self else { return self }
        for index in keys.indices.reversed() where entries.contains(index) {
            keys.remove(at: index)
            values.remove(at: index)
            keyOffsets.remove(at: index)
            valueOffsets.remove(at: index)
            if index < handleKeys.count { handleKeys.remove(at: index) }
        }
        return .map(keys: keys, values: values, keyOffsets: keyOffsets, valueOffsets: valueOffsets, handleKeys: handleKeys)
    }
}

/// How a bare name of a document is written.
@_spi(Syntax) public enum GesDocumentNameForm: Sendable, Hashable {
    /// `fault.text` or `GeneratorActions`: names joined by `.`.
    case word
    /// `SetLevel(level, _)`: a message name with its labels.
    case signature
    /// `@Generator`, `@Generator(:P)`, `:Navigation` or `:Quantity(m)`: a type reference, in its canonical text.
    case type
}

/// The schema reference of a read document.
@_spi(Syntax) public enum GesDocumentSchemaSyntax: Sendable, Equatable {
    case none
    /// `:Schema(:DriveUnit)`: the root is a Record of that type.
    case type(String)
    /// `:Schema('DriveUnit.gess')`: the root is a Map carrying the path.
    case file(String)
}

/// The error of an unreadable document: its stable code and its UTF-8 range, which starts at the position the code
/// reports. A limit error also names the limit and its value.
@_spi(Syntax) public struct GesDocumentDiagnostic: Sendable, Hashable {
    @_spi(Syntax) public let code: String
    @_spi(Syntax) public let start: Int
    @_spi(Syntax) public let end: Int
    @_spi(Syntax) public let limitName: String?
    @_spi(Syntax) public let limitValue: Int

    /// A diagnostic of a code over a UTF-8 range, with the limit it exceeds.
    @_spi(Syntax) public init(_ code: String, _ start: Int, _ end: Int, limitName: String? = nil, limitValue: Int = 0) {
        self.code = code
        self.start = start
        self.end = end
        self.limitName = limitName
        self.limitValue = limitValue
    }

    @_spi(Syntax) public static let invalidKey = "document.invalidKey"
    @_spi(Syntax) public static let missingColon = "document.missingColon"
    @_spi(Syntax) public static let duplicateKey = "document.duplicateKey"
    @_spi(Syntax) public static let unquotedText = "document.unquotedText"
    @_spi(Syntax) public static let unknownUnit = "document.unknownUnit"
    @_spi(Syntax) public static let ambiguousUnit = "document.ambiguousUnit"
    @_spi(Syntax) public static let invalidLiteral = "document.invalidLiteral"
    @_spi(Syntax) public static let unknownType = "document.unknownType"
    @_spi(Syntax) public static let unexpectedToken = "document.unexpectedToken"
    @_spi(Syntax) public static let unclosedBracket = "document.unclosedBracket"
    @_spi(Syntax) public static let unclosedText = "document.unclosedText"
    @_spi(Syntax) public static let invalidSchemaHeader = "document.invalidSchemaHeader"
    @_spi(Syntax) public static let misplacedSchemaHeader = "document.misplacedSchemaHeader"
    @_spi(Syntax) public static let limitExceeded = "document.limitExceeded"
    @_spi(Syntax) public static let invalidHandle = "document.invalidHandle"
    @_spi(Syntax) public static let unexpectedModule = "document.unexpectedModule"

    // The English explanation of an error code for highlighters and tools; it is not part of the contract.
    @_spi(Syntax) public static func explain(_ code: String, limitName: String?, limitValue: Int) -> String {
        switch code {
        case invalidKey: return "An entry must start with a key; a record field must be a field name."
        case missingColon: return "A key must be followed by ':' on its line."
        case duplicateKey: return "This key is already used in its container."
        case unquotedText: return "Text values must be quoted."
        case unknownUnit: return "The number has an unknown unit."
        case ambiguousUnit: return "The data unit is ambiguous; write kB or KiB, or kB/s or KiB/s for a rate."
        case invalidLiteral: return "This is not a valid literal."
        case unknownType: return "Documents know only the built-in types."
        case unexpectedToken: return "An entry, separator or closing bracket is expected here."
        case unclosedBracket: return "This bracket is never closed."
        case unclosedText: return "This Text is never closed."
        case invalidSchemaHeader: return "A schema header names one record type or a schema file; a store header one or more distinct handle types."
        case misplacedSchemaHeader: return "The schema header must come before the first entry."
        case invalidHandle: return "This is not a handle, or a handle key has a version."
        case unexpectedModule: return "Module blocks belong only in the body of one store type."
        case limitExceeded: return "The document exceeds \(limitName ?? "a limit") (\(limitValue))."
        default: return "This is not a valid document."
        }
    }
}

/// A read document: the Map root of its entries and its schema reference, or the first error that stops reading.
/// Construction of explicit forms and the Range materialization total are left to Runtime.
@_spi(Syntax) public struct GesDocumentSyntax: Sendable {
    /// The UTF-8 bytes of the text, which diagnostic and form offsets index.
    @_spi(Syntax) public let bytes: [UInt8]
    /// The entries as a Map node, absent when reading failed.
    @_spi(Syntax) public let root: GesDocumentNode?
    @_spi(Syntax) public let schema: GesDocumentSchemaSyntax
    @_spi(Syntax) public let diagnostic: GesDocumentDiagnostic?
    /// Whether a value is a bare name, which only a schema check gives a value.
    @_spi(Syntax) public let hasNames: Bool
    /// The UTF-8 offsets of the head words of the blocks read before any error, in text order.
    @_spi(Syntax) public let blockHeads: [Int]
    /// Every reading error where all were asked for, which leaves a root with error nodes unless a limit or the header ended
    /// reading; else empty.
    @_spi(Syntax) public internal(set) var diagnostics: [GesDocumentDiagnostic] = []
    /// Where the containers begin in which an entry failed to read, so that they may lack what the text holds.
    @_spi(Syntax) public internal(set) var broken: Set<Int> = []
    /// Whether the schema header could be read, or none stands there.
    @_spi(Syntax) public internal(set) var hasReadableHeader = true
    // The locations of the text's offsets where many nodes of one text are read on their own.
    private let lines: GesDocumentLines?

    /// The 1-based line and column of a UTF-8 offset, in Unicode scalars; CRLF is one line break and a leading byte
    /// order mark is not counted.
    @_spi(Syntax) public func location(_ offset: Int) -> (line: Int, column: Int) { lines?.location(offset) ?? Self.location(bytes, offset) }

    init(bytes: [UInt8], root: GesDocumentNode?, schema: GesDocumentSchemaSyntax, diagnostic: GesDocumentDiagnostic?, hasNames: Bool = false, blockHeads: [Int] = [], lines: GesDocumentLines? = nil) {
        self.bytes = bytes
        self.root = root
        self.lines = lines
        self.schema = schema
        self.diagnostic = diagnostic
        self.hasNames = hasNames
        self.blockHeads = blockHeads
    }

    /// A read document of a root in a text's UTF-8 bytes, such as a store entry's value whose references became
    /// handles; it has no schema reference and no error.
    @_spi(Syntax) public init(bytes: [UInt8], root: GesDocumentNode, lines: GesDocumentLines) { self.init(bytes: bytes, root: root, schema: .none, diagnostic: nil, lines: lines) }

    /// The 1-based line and column of a UTF-8 offset in any text, by the same rules.
    @_spi(Syntax) public static func location(_ bytes: [UInt8], _ offset: Int) -> (line: Int, column: Int) {
        var place = GesDocumentLines.start(bytes)
        GesDocumentLines.walk(bytes, to: offset, &place)
        return (place.line, place.column)
    }
}

/// The lines and columns of many offsets of one text, each exactly what ``GesDocumentSyntax/location(_:_:)`` gives for it. It
/// keeps the location of about every 256th place, so each answer walks a short way.
@_spi(Syntax) public struct GesDocumentLines: Sendable {
    typealias Place = (index: Int, line: Int, column: Int)

    static let interval = 256

    private let bytes: [UInt8]
    // The first place at or after each multiple of the interval at which a walk through the whole text stops.
    private let places: [Place]

    @_spi(Syntax) public init(_ bytes: [UInt8]) {
        self.bytes = bytes
        var places: [Place] = []
        places.reserveCapacity(bytes.count / Self.interval)
        var place = Self.start(bytes)
        while (places.count + 1) * Self.interval <= bytes.count {
            Self.walk(bytes, to: (places.count + 1) * Self.interval, &place, whole: true)
            places.append(place)
        }
        self.places = places
    }

    /// The 1-based line and column of a UTF-8 offset.
    @_spi(Syntax) public func location(_ offset: Int) -> (line: Int, column: Int) {
        var number = max(0, min(offset, bytes.count) / Self.interval)
        // A place after a line break may lie one byte behind the offset.
        if number > 0 && places[number - 1].index > offset { number -= 1 }
        var place = number > 0 ? places[number - 1] : Self.start(bytes)
        Self.walk(bytes, to: offset, &place)
        return (place.line, place.column)
    }

    /// The end of the token at an offset: a name with the `:`, `@` or `#` before it, a number, a quoted text on its line or one
    /// symbol; the offset itself at a space or the end of a line or of the text.
    @_spi(Syntax) public static func tokenEnd(_ bytes: [UInt8], _ offset: Int) -> Int {
        guard offset < bytes.count else { return offset }
        let first = bytes[offset]
        if first == 32 || first == 9 || first == 10 || first == 13 { return offset }
        var end = offset
        if first == 39 || first == 34 {
            end += 1
            while end < bytes.count && bytes[end] != 10 && bytes[end] != 13 {
                end += 1
                if bytes[end - 1] != first { continue }
                if end < bytes.count && bytes[end] == first { end += 1 } else { break }
            }
            return end
        }
        if first == 64, let handle = GesHandleLiteral.read(bytes, offset) { return handle.end }
        let isMarked = first == 58 || first == 64 || first == 35
        if isMarked { end += 1 }
        while end < bytes.count {
            let byte = bytes[end]
            if GesNames.alnum(byte) || byte == 95 || byte == 46 || byte == 37 || byte == 43 || byte == 45 {
                end += 1
            } else if byte == 0xC2 && end + 1 < bytes.count && bytes[end + 1] == 0xB0 {
                end += 2
            } else {
                break
            }
        }
        if end > offset + 1 || end > offset && !isMarked { return end }
        end = offset + 1
        while end < bytes.count && bytes[end] & 0xC0 == 0x80 { end += 1 }
        return end
    }

    // The first place that counts: after a leading byte order mark.
    static func start(_ bytes: [UInt8]) -> Place { (bytes.starts(with: [0xEF, 0xBB, 0xBF]) ? 3 : 0, 1, 1) }

    // Moves a place to an offset. An offset between the two bytes of a CRLF counts the CR as a line break, unless the walk takes
    // a `whole` one.
    static func walk(_ bytes: [UInt8], to offset: Int, _ place: inout Place, whole: Bool = false) {
        bytes.withUnsafeBufferPointer { bytes in
            var (index, line, column) = place
            while index < offset && index < bytes.count {
                let byte = bytes[index]
                index += 1
                if byte == 10 || byte == 13 {
                    if byte == 13 && index < bytes.count && bytes[index] == 10 && (whole || index < offset) { index += 1 }
                    line += 1
                    column = 1
                } else if byte & 0xC0 != 0x80 {
                    column += 1
                }
            }
            place = (index, line, column)
        }
    }
}

/// What one item of a store file holds.
@_spi(Syntax) public enum GesStoreItemKind: Sendable {
    /// An `import 'path'` of a further store file, in a body or at the root of a file of several types.
    case `import`
    /// `key: value` in a body or in a module block.
    case entry
    /// `key: import 'path'`, whose state comes from a state document.
    case entryImport
    /// The opening `@Type {` of a section; its key is the type name and its key offset that of the `@`.
    case section
}

/// One item of a store file: an entry with its module, key and value, an import with its path, or the opening of a
/// section.
@_spi(Syntax) public struct GesStoreItem: Sendable {
    @_spi(Syntax) public let kind: GesStoreItemKind
    /// The type name of the body holding the item, without `@`: the section's, or the header's type at the root of a
    /// file of one type; empty for an import at the root of a file of several types.
    @_spi(Syntax) public let section: String
    /// The module name of the block holding the entry, empty at the root.
    @_spi(Syntax) public let module: String
    @_spi(Syntax) public let key: String
    /// The UTF-8 offset of the key, or of the `import` word of a root import.
    @_spi(Syntax) public let keyOffset: Int
    /// The entry's Map value, which may contain references.
    @_spi(Syntax) public let value: GesDocumentNode?
    /// The UTF-8 offset of the entry's value.
    @_spi(Syntax) public let valueOffset: Int
    /// The import path as written.
    @_spi(Syntax) public let path: String
    /// The UTF-8 offset of the import path's opening quote, or -1.
    @_spi(Syntax) public let pathOffset: Int
    /// How an entry's key is written: quoting and part; nil for an import or a section.
    @_spi(Syntax) public var name: GesStoreKey? = nil
}

extension GesStoreItem {
    /// The item of a state document read alone, outside a store file: an entry import of the type `section` at the root,
    /// without key or path.
    @_spi(Syntax) public static func standalone(_ section: String) -> GesStoreItem {
        GesStoreItem(kind: .entryImport, section: section, module: "", key: "", keyOffset: -1, value: nil, valueOffset: -1, path: "", pathOffset: -1)
    }
}

/// The written form of an entry's key: whether the id segment is quoted, the part after `/` and whether it is quoted,
/// and the offset of the module name of the block holding the entry. The store reader interprets it by the type's id
/// form.
@_spi(Syntax) public struct GesStoreKey: Sendable {
    /// The id segment's value: the text of a bare segment, the Text of a quoted one.
    @_spi(Syntax) public let id: String
    /// Whether the id segment is quoted.
    @_spi(Syntax) public let idQuoted: Bool
    /// The part's value, nil without a part.
    @_spi(Syntax) public let part: String?
    /// Whether the part is quoted.
    @_spi(Syntax) public let partQuoted: Bool
    /// The UTF-8 offset of the module name, -1 outside a module block.
    @_spi(Syntax) public let moduleOffset: Int
}

/// A read store file (specs/Documents.md#store-files): its handle types and items, or the first error. A text
/// without a `:Store` header is no store file and has no error.
@_spi(Syntax) public struct GesStoreSyntax: Sendable {
    /// The UTF-8 bytes of the text, which item and diagnostic offsets index.
    @_spi(Syntax) public let bytes: [UInt8]
    @_spi(Syntax) public let isStore: Bool
    /// The distinct handle type names of the header in written order, without `@`.
    @_spi(Syntax) public let typeNames: [String]
    /// The UTF-8 offset of the header's `:`.
    @_spi(Syntax) public let headerOffset: Int
    @_spi(Syntax) public let items: [GesStoreItem]
    @_spi(Syntax) public let diagnostic: GesDocumentDiagnostic?
    /// The UTF-8 offsets of the head words of the blocks read before any error, in text order.
    @_spi(Syntax) public var blockHeads: [Int] = []
    /// Every reading error where all were asked for, which leaves the items that could be read; else empty.
    @_spi(Syntax) public internal(set) var diagnostics: [GesDocumentDiagnostic] = []
    /// Where the containers begin in which an entry failed to read.
    @_spi(Syntax) public internal(set) var broken: Set<Int> = []
    /// False where an error hides which types the file names.
    @_spi(Syntax) public internal(set) var hasReadableHeader = true
}
