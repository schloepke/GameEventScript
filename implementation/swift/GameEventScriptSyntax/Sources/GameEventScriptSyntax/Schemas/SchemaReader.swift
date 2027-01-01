// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Reads schema source text (`.gess`) into its declarations and finds all its syntax errors. The rules across declarations
/// belong to `GesSchemaSet`.
@_spi(Syntax) public struct GesSchemaSourceReader {
    private typealias Code = GesSchemaDiagnostic

    struct Failure: Error {
        let offset: Int
        let message: String
        var code = GesSchemaDiagnostic.syntax
        /// Where the next entry may begin: behind an entry that was read whole and then refused; nil for at the error.
        var resume: Int?
    }

    private static let maximumTypeNesting = 32
    static let maximumRoutes = 64

    let bytes: [UInt8]
    var position = 0
    var typeNesting = 0
    /// Whether an `extension` or `external` block is being read, whose types take no limits, anchors or field markers.
    var inInterface = false
    var expressionNesting = 0
    /// The keyword of the declaration being read and its name, which ends at `nameEnd`; empty and -1 before them.
    var keyword = ""
    var declaredName = ""
    var nameEnd = -1
    /// Whether the declaration being read began with `shared`.
    var isSharedDeclaration = false
    /// Where the last entry of its block or parentheses begins and where the one in front of it does, or -1 without one.
    var entry = -1
    var entryBefore = -1
    /// Where the last import began, from which the place of the next is counted.
    private var importPlace: GesDocumentLines.Place = (0, 1, 1)
    /// The findings by offset, then code; of several with the same offset and code the first stays.
    var findings: [Finding] = []
    /// Whether a declaration or the end of the text ended the list being read without its bracket, so that nothing else of its declaration follows.
    var hasEnded = false
    /// The broken entries of the declaration being read, each from its start to where reading went on.
    var skipped: [Range<Int>] = []
    /// From where to where the last look of `isInside` went.
    var line = (start: 0, end: -1)

    private init(_ bytes: [UInt8]) { self.bytes = bytes }

    @_spi(Syntax) public static func read(_ text: String) -> GesSchemaSourceSyntax {
        let bytes = Array(text.utf8)
        if text.unicodeScalars.count > 1_048_576 {
            return GesSchemaSourceSyntax(bytes: bytes, declarations: [], errors: [Code(code: Code.tooLarge, offset: 0, end: 0, place: (1, 1), endPlace: (1, 1), message: "The schema source is too long.")])
        }
        var reader = Self(bytes)
        return reader.source()
    }

    private mutating func source() -> GesSchemaSourceSyntax {
        var declarations: [GesSchemaDeclarationSyntax] = []
        // The declaration directly in front of the one being read, which text that is no declaration may belong to.
        var before: Int?
        var lastEntry = -1
        var module = ""
        var moduleEnd = 0
        position = GesDocumentLines.start(bytes).index
        skipTrivia()
        let moduleOffset = position
        if atWord("module") {
            do {
                module = try moduleName()
                moduleEnd = position
            } catch {
                nextDeclaration(error, from: moduleOffset)
                keyword = ""
                declaredName = ""
                declarations.append(broken(moduleOffset))
            }
            skipTrivia()
        }
        while position < bytes.count {
            let start = position
            (keyword, declaredName, nameEnd, isSharedDeclaration, entry, entryBefore) = ("", "", -1, false, -1, -1)
            hasEnded = false
            skipped.removeAll(keepingCapacity: true)
            do {
                var read = try declaration()
                read.nameEnd = nameEnd
                read.isIncomplete = hasEnded || !skipped.isEmpty
                if !skipped.isEmpty { read.skip(skipped) }
                before = declarations.count
                lastEntry = entry
                declarations.append(read)
            } catch {
                nextDeclaration(error, from: start)
                if let before, mayContinue(declarations[before], start) {
                    // On the same line it may belong to the last entry, which a bracket too many closed, or to a declaration without entries.
                    if atLineStart(start) { lastEntry = start } else if lastEntry < 0 { declarations[before].isBroken = true }
                    declarations[before].skip([(lastEntry < 0 ? start : lastEntry)..<position])
                    declarations[before].isIncomplete = true
                }
                declarations.append(broken(start))
                before = nil
            }
            skipTrivia()
        }
        return GesSchemaSourceSyntax(bytes: bytes, declarations: declarations, errors: diagnostics(), module: module, moduleOffset: moduleOffset, moduleEnd: moduleEnd)
    }

    /// `module engine.damage`, which only stands before every other declaration. The name is contiguous and one a script's
    /// `module` takes too, so no segment is a GES keyword.
    private mutating func moduleName() throws -> String {
        _ = word()
        skipSpaces()
        var written = try moduleSegment()
        while consume(46) { written += "." + (try moduleSegment()) }
        return written
    }

    private mutating func moduleSegment() throws -> String {
        let start = position
        let segment = try name(GesNames.module, "module name of lowercase letters and digits")
        if !Self.isPlainName(segment) { throw Failure(offset: start, message: "'\(segment)' is a GES keyword or constant and no part of a module name.") }
        return segment
    }

    private mutating func declaration() throws -> GesSchemaDeclarationSyntax {
        let offset = position
        var wire: String?
        var model: String?
        var wordOffset = position
        var written = word()
        while written == "wire" || written == "model" {
            var group = "default"
            if consume(40) {
                let groupOffset = position
                group = word()
                if !GesNames.plain(group) { throw Failure(offset: groupOffset, message: "A role group is a lowercase name.", code: Code.invalidRole) }
                try expect(41)
            }
            if (written == "wire" ? wire : model) != nil {
                throw Failure(offset: wordOffset, message: "The declaration is already a \(written) root.", code: Code.duplicateRole)
            }
            if written == "wire" { wire = group } else { model = group }
            skipSpaces()
            wordOffset = position
            written = word()
        }
        if written == "module" { throw Failure(offset: wordOffset, message: "A module declaration stands before all other declarations and only once.") }
        // `shared constant` makes a constant visible in every source of the schema set.
        var isShared = false
        if written == "shared" && position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) {
            if wire != nil || model != nil {
                throw Failure(offset: offset, message: "Only a schema, message or message set can be a root.", code: Code.invalidRole)
            }
            isShared = true
            skipSpaces()
            wordOffset = position
            written = word()
            if written != "constant" { throw Failure(offset: wordOffset, message: "Expected 'constant' after 'shared'.") }
        }
        // `open` lets `extend schema` blocks add fields to a schema (specs/Schemas.md#added-fields).
        var isOpen = false
        if written == "open" && position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) {
            isOpen = true
            let openOffset = wordOffset
            skipSpaces()
            wordOffset = position
            written = word()
            if written == "abstract" || written == "packed" || written == "projection" {
                let message = written == "projection" ? "A projection is not open; its source can be." : "No schema is open and \(written)."
                throw Failure(offset: openOffset, message: message, code: Code.invalidExtend)
            }
            if written != "schema" { throw Failure(offset: wordOffset, message: "Expected 'schema' after 'open'.") }
        }
        var isAbstract = false
        if written == "abstract" && position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) {
            if wire != nil || model != nil {
                throw Failure(offset: offset, message: "An abstract schema only lends its fields and takes no role.", code: Code.invalidRole)
            }
            isAbstract = true
            skipSpaces()
            wordOffset = position
            written = word()
            if written == "open" { throw Failure(offset: wordOffset, message: "No schema is open and abstract.", code: Code.invalidExtend) }
            if written != "schema" { throw Failure(offset: wordOffset, message: "Expected 'schema' after 'abstract'.") }
        }
        // `packed` or `packed(width)` makes a schema one machine word of 8, 16, 32 or 64 bits.
        var isPacked = false
        var packedWidth = 0
        var packedOffset = 0
        if written == "packed" && position < bytes.count && (bytes[position] == 32 || bytes[position] == 9 || bytes[position] == 40) {
            if isAbstract { throw Failure(offset: wordOffset, message: "An abstract schema is not packed.") }
            isPacked = true
            packedOffset = wordOffset
            if consume(40) {
                skipSpaces()
                let widthOffset = position
                switch word() {
                case "8": packedWidth = 8
                case "16": packedWidth = 16
                case "32": packedWidth = 32
                case "64": packedWidth = 64
                default: throw Failure(offset: widthOffset, message: "A packed width is 8, 16, 32 or 64.")
                }
                skipSpaces()
                try expect(41)
            }
            skipSpaces()
            wordOffset = position
            written = word()
            if written == "open" { throw Failure(offset: wordOffset, message: "No schema is open and packed.", code: Code.invalidExtend) }
            if written != "schema" { throw Failure(offset: wordOffset, message: "Expected 'schema' after 'packed'.") }
        }
        if wire != nil || model != nil {
            if written == "handle" {
                throw Failure(offset: offset, message: "A handle type takes no role; the schemas that name it reach it.", code: Code.invalidHandle)
            }
            if ["constant", "parameter", "tags", "type", "network", "extension", "external", "extend", "imports"].contains(written) {
                throw Failure(offset: offset, message: "Only a schema, message or message set can be a root.", code: Code.invalidRole)
            }
            if model != nil && written == "message" {
                throw Failure(offset: offset, message: "A model root is a schema or message set.", code: Code.invalidRole)
            }
        } else if !written.isEmpty && !["constant", "parameter", "schema", "message", "messages", "tags", "type", "network", "handle", "projection", "extension", "external", "extend", "imports"].contains(written) && atRoleEnd() {
            throw Failure(offset: offset, message: "'\(written)' is no role; a root is marked wire or model.", code: Code.invalidRole)
        }
        isSharedDeclaration = isShared
        var result = try declaration(offset: offset, wordOffset: wordOffset, word: written)
        result.isAbstract = isAbstract
        result.isOpen = isOpen
        result.isShared = isShared
        result.isPacked = isPacked
        result.packedWidth = packedWidth
        result.packedOffset = packedOffset
        result.wireGroup = wire
        result.modelGroup = model
        return result
    }

    /// Whether an unknown word stands where a role does: before a group or a declaration keyword.
    private mutating func atRoleEnd() -> Bool {
        if position < bytes.count && bytes[position] == 40 { return true }
        let start = position
        skipSpaces()
        let role = position > start && (atWord("schema") || atWord("message") || atWord("messages") || atWord("abstract") || atWord("open") || atWord("packed") || atWord("shared") || atWord("projection"))
        position = start
        return role
    }

    private mutating func declaration(offset: Int, wordOffset: Int, word written: String) throws -> GesSchemaDeclarationSyntax {
        var result = GesSchemaDeclarationSyntax()
        result.offset = offset
        keyword = written
        switch written {
        case "constant":
            skipSpaces()
            if !consume(36) { throw failure("Expected a constant name.") }
            result.kind = .constant
            result.name = try name(GesNames.plain, "constant name")
            skipSpaces()
            try expectWord("be")
            skipSpaces()
            result.value = try literal()
        case "parameter":
            skipSpaces()
            result.kind = .parameter
            result.name = try name(GesNames.plain, "parameter name")
            skipSpaces()
            try expect(58)
            skipSpaces()
            let start = position
            let type = try self.type()
            if type.kind != .number && type.kind != .percentage && type.kind != .quantity {
                throw Failure(offset: start, message: "A parameter is a Number, Percentage or Quantity.")
            }
            let constraints = type.constraints
            if constraints.integer || constraints.lower != nil || constraints.step != nil || constraints.delta != nil {
                throw Failure(offset: start, message: "A parameter has only a kind and a unit; its value comes with the binding.")
            }
            result.type = type
        case "schema":
            result.kind = .schema
            result.name = try typeName()
            skipSpaces()
            try expectWord("as")
            skipTrivia()
            try expect(123)
            skipSeparators()
            var sequence = 0
            while !consume(125) {
                let start = nextStart()
                do {
                    if let declared = try letDeclaration() {
                        try endEntry(125)
                        result.lets.append(declared)
                    } else if var with = try withEntry(result.fields.count) {
                        try endEntry(125)
                        with.sequence = sequence
                        result.withs.append(with)
                    } else {
                        var entry = try field(message: false)
                        try endEntry(125)
                        entry.sequence = sequence
                        if entry.computed == nil { result.fields.append(entry) } else { result.computed.append(entry) }
                    }
                    skipSeparators()
                } catch {
                    if !nextEntry(error, from: start, closing: 125, .field) { break }
                }
                sequence += 1
            }
        case "message":
            skipSpaces()
            result.kind = .message
            result.name = try name(GesNames.type, "message name")
            skipSpaces()
            try expect(40)
            result.fields = arguments()
            skipSpaces()
            if !hasEnded && atWord("tags") {
                _ = word()
                skipSpaces()
                result.tags = try tagSet()
            }
        case "messages":
            skipSpaces()
            if position < bytes.count && bytes[position] == 58 {
                throw Failure(offset: position, message: "A message set is named without ':', as a message is: messages Name as (...).")
            }
            result.kind = .messages
            result.name = try name(GesNames.type, "message set name")
            skipSpaces()
            if consume(40) { result.fields = arguments() }
            if !hasEnded {
                skipSpaces()
                try expectWord("as")
                skipTrivia()
                try expect(40)
                members(&result)
            }
        case "tags":
            result.kind = .tagSet
            result.name = try typeName()
            skipSpaces()
            try expectWord("as")
            skipSpaces()
            result.tags = try tagSet()
        case "type":
            result.kind = .union
            result.name = try typeName()
            skipSpaces()
            try expectWord("as")
            skipSpaces()
            result.union = try union()
        case "network":
            result.kind = .network
            result.name = try typeName()
            skipSpaces()
            try expectWord("as")
            skipTrivia()
            try expect(123)
            skipSeparators()
            if position < bytes.count && bytes[position] == 125 { throw failure("A network has at least one route.") }
            // Owns and subscribes routes carry no payload and do not count towards the route limit.
            var carrying = 0
            var isBroken = false
            while !consume(125) {
                let routeOffset = nextStart()
                do {
                    // A route starts with its side, so `party` declares a party value.
                    if atWord("party") {
                        let party = try party()
                        try endEntry(125)
                        result.parties.append(party)
                    } else if atWord("trim") {
                        try trim()
                        if result.trimIndex != nil { throw Failure(offset: routeOffset, message: "A network says 'trim text from client' once.", code: Code.duplicateRoute) }
                        try endEntry(125)
                        result.trimIndex = result.routes.count
                    } else {
                        let route = try route()
                        if hasEnded { break }
                        if !route.owns && !route.subscribes {
                            carrying += 1
                            // One route too many says it for all behind it.
                            if carrying == Self.maximumRoutes + 1 { throw Failure(offset: routeOffset, message: "A network has at most 64 routes.", code: Code.tooLarge) }
                        }
                        try endEntry(125)
                        result.routes.append(route)
                    }
                    skipSeparators()
                } catch {
                    isBroken = true
                    if !nextEntry(error, from: routeOffset, closing: 125, .route) { break }
                }
            }
            if carrying == 0 && !isBroken && !hasEnded { throw Failure(offset: offset, message: "A network has at least one route that sends or publishes.") }
        case "handle":
            return try handle(offset)
        case "projection":
            return try projection(offset)
        case "extension":
            return try extensionBlock(offset)
        case "external":
            return try externalBlock(offset)
        case "extend":
            return try extendBlock(offset)
        case "imports":
            return try importsBlock(offset)
        default:
            throw Failure(offset: wordOffset, message: "Expected constant, parameter, tags, type, schema, message, messages, network, handle, projection, extension, external, extend or imports.")
        }
        return result
    }

    /// The arguments of a message or the parameters of a message set after `(`, through `)`.
    private mutating func arguments() -> [GesSchemaFieldSyntax] {
        var fields: [GesSchemaFieldSyntax] = []
        skipTrivia()
        // Whether a comma or the parenthesis stands in front of the next argument.
        var isSeparated = true
        while !consume(41) {
            var start = nextStart()
            do {
                if !isSeparated {
                    // Only a comma is missing where another argument begins, which is read all the same.
                    if !consume(44) {
                        // Whatever stands there may belong to the argument in front.
                        skipped.append(fields[fields.count - 1].offset..<start)
                        if !isEntry(start, .argument) || atLineStart(start) && isDeclaration(start) { throw failure("Expected ','.") }
                        report(start, Code.syntax, "Expected ','.")
                    }
                    skipTrivia()
                    start = position
                }
                fields.append(try field(message: true))
                skipTrivia()
                isSeparated = false
            } catch {
                if !nextEntry(error, from: start, closing: 41, .argument) { break }
                isSeparated = true
            }
        }
        return fields
    }

    /// The names of a message set after `(`, through `)`; at least one.
    private mutating func members(_ result: inout GesSchemaDeclarationSyntax) {
        while true {
            skipTrivia()
            let start = nextStart()
            do {
                let name = try name(GesNames.type, "message name")
                skipTrivia()
                let hasMore = consume(44)
                if !hasMore { try expect(41) }
                result.members.append(name)
                result.memberOffsets.append(start)
                if !hasMore { return }
            } catch {
                if !nextEntry(error, from: start, closing: 41, .member) || consume(41) { return }
            }
        }
    }

    /// `extend schema :Name with { field ... }` with at least one field. An added field says that it may be absent and nothing else
    /// about its record: whatever a value or document without it would have to hold is refused (specs/Schemas.md#added-fields).
    private mutating func extendBlock(_ offset: Int) throws -> GesSchemaDeclarationSyntax {
        skipSpaces()
        try expectWord("schema")
        skipSpaces()
        var result = GesSchemaDeclarationSyntax()
        result.kind = .extend
        result.offset = offset
        result.targetOffset = position
        result.name = try typeName()
        skipSpaces()
        try expectWord("with")
        skipTrivia()
        try expect(123)
        skipSeparators()
        if position < bytes.count && bytes[position] == 125 { throw failure("An extend block adds at least one field.") }
        while !consume(125) {
            let start = nextStart()
            do {
                if try letDeclaration() != nil {
                    throw Failure(offset: start, message: "An extend block holds no let; a constant of the file names a value.", code: Code.invalidExtend, resume: position)
                }
                if try withEntry(0) != nil {
                    throw Failure(offset: start, message: "An extend block takes no fields with 'with'; it writes the fields it adds.", code: Code.invalidExtend, resume: position)
                }
                let added = try field(message: false)
                let refused =
                    added.computed != nil ? "is computed" : added.defaultValue != nil ? "has a default" : added.block != .none ? "fills a part of a block" : added.marker == .key ? "is a key" : nil
                if let refused { throw Failure(offset: start, message: "An added field is only optional, so none \(refused).", code: Code.invalidExtend, resume: position) }
                if added.marker != .optional {
                    throw Failure(offset: start, message: "An added field is optional, since values and documents without it stay valid.", code: Code.invalidExtend, resume: position)
                }
                try endEntry(125)
                result.fields.append(added)
                skipSeparators()
            } catch {
                if !nextEntry(error, from: start, closing: 125, .field) { break }
            }
        }
        return result
    }

    /// `extension :namespace { function name(...) -> result [optional], predicate name(...) }` with at least one member. The
    /// namespace is contiguous, as in a call; its first segment cannot be a word after which a script reads no call.
    private mutating func extensionBlock(_ offset: Int) throws -> GesSchemaDeclarationSyntax {
        skipSpaces()
        let start = position
        try expect(58)
        var namespace = try name(GesNames.plain, "namespace")
        if namespace == "integer" || namespace == "degree" {
            throw Failure(offset: start, message: "A script cannot call a namespace that begins with '\(namespace)'.", code: Code.invalidExtension)
        }
        while consume(46) { namespace += "." + (try name(GesNames.plain, "namespace segment")) }
        (declaredName, nameEnd) = (namespace, position)
        skipTrivia()
        try expect(123)
        inInterface = true
        var result = GesSchemaDeclarationSyntax()
        result.kind = .extension
        result.name = namespace
        result.offset = offset
        skipSeparators()
        if position < bytes.count && bytes[position] == 125 { throw failure("An extension declares at least one function or predicate.") }
        while !consume(125) {
            let start = nextStart()
            do {
                let member = try extensionMember()
                try endEntry(125)
                result.extensionMembers.append(member)
                skipSeparators()
            } catch {
                if !nextEntry(error, from: start, closing: 125, .function) { break }
            }
        }
        inInterface = false
        return result
    }

    /// `external :Name as { field, constructor (a, b: :Type) }` with any number of fields and constructors, also none.
    private mutating func externalBlock(_ offset: Int) throws -> GesSchemaDeclarationSyntax {
        var result = GesSchemaDeclarationSyntax()
        result.kind = .external
        result.offset = offset
        result.name = try typeName()
        skipSpaces()
        try expectWord("as")
        skipTrivia()
        try expect(123)
        inInterface = true
        skipSeparators()
        while !consume(125) {
            let start = nextStart()
            do {
                if atConstructor {
                    let constructor = try constructor()
                    try endEntry(125)
                    result.constructors.append(constructor)
                } else {
                    let field = try field(message: false)
                    try endEntry(125)
                    result.fields.append(field)
                }
                skipSeparators()
            } catch {
                if !nextEntry(error, from: start, closing: 125, .external) { break }
            }
        }
        inInterface = false
        return result
    }

    /// `imports Name { import, open import }` with any number of entries. An entry is the text of an import of the host and goes on over a
    /// comma as an import does. `open` holds for the entries after it up to the end of its line.
    private mutating func importsBlock(_ offset: Int) throws -> GesSchemaDeclarationSyntax {
        var result = GesSchemaDeclarationSyntax()
        result.kind = .imports
        result.offset = offset
        skipSpaces()
        result.name = try name(GesNames.type, "name of a set of imports")
        skipTrivia()
        try expect(123)
        if importPlace.index == 0 { importPlace = GesDocumentLines.start(bytes) }
        var open = false
        var start = position
        skipSeparators()
        while !consume(125) {
            if bytes[start..<position].contains(where: { $0 == 10 || $0 == 13 }) { open = false }
            start = nextStart()
            if atOpen {
                open = true
                _ = word()
                skipSpaces()
            }
            let first = position
            GesDocumentLines.walk(bytes, to: first, &importPlace)
            do {
                position = importEnd()
                let (syntax, error) = GesImportSyntax.parse(String(decoding: bytes[first..<position], as: UTF8.self), line: importPlace.line, column: importPlace.column)
                guard let syntax else {
                    let (line, column) = (error?.line ?? importPlace.line, error?.column ?? importPlace.column)
                    var failed = importPlace
                    while failed.index < position && (failed.line < line || failed.line == line && failed.column < column) { GesDocumentLines.walk(bytes, to: failed.index + 1, &failed) }
                    // The rest of a character belongs to it.
                    while failed.index < position && bytes[failed.index] & 0xC0 == 0x80 { failed.index += 1 }
                    throw Failure(offset: failed.index, message: "Expected an import such as 'game.maps', 'inbound Ping from game.maps' or ':Tile'.", resume: position)
                }
                try endEntry(125)
                result.importEntries.append(.init(syntax: syntax, isOpen: open, offset: start))
                skipSeparators()
            } catch {
                if !nextEntry(error, from: start, closing: 125, .import) { break }
            }
        }
        return result
    }

    /// `open` is a word only before an import on its line; otherwise it is the module of that name.
    private var atOpen: Bool {
        if !atWord("open") { return false }
        let end = position + "open".utf8.count
        var at = end
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at > end && at < bytes.count && (GesNames.lower(bytes[at]) || Self.startsName(bytes[at]))
    }

    // An uppercase letter, `:` or `@`, with which every name in a list of an import starts.
    static func startsName(_ byte: UInt8) -> Bool { GesNames.upper(byte) || byte == 58 || byte == 64 }

    /// Where the import that starts here ends: with its line, unless parentheses are open, or before a comma or brace. A comma goes on
    /// with a list of names, whatever the line, where another name follows and the list has neither `from` nor a form yet.
    private func importEnd() -> Int {
        var reader = self
        var end = position
        var depth = 0
        var isList = false
        var isFirst = true
        while reader.position < bytes.count {
            let byte = bytes[reader.position]
            if byte == 32 || byte == 9 || byte == 47 && reader.position + 1 < bytes.count && bytes[reader.position + 1] == 47 {
                reader.skipSpacesAndComments()
                continue
            }
            if byte == 10 || byte == 13 {
                if depth == 0 { break }
                reader.position += 1
                continue
            }
            // No import holds a brace, so an open parenthesis does not reach over one.
            if byte == 125 || byte == 123 && depth > 0 { break }
            if byte == 44 && depth == 0 {
                if !isList { break }
                reader.position += 1
                reader.skipTrivia()
                if reader.position == bytes.count || !Self.startsName(bytes[reader.position]) { break }
                continue
            }
            let start = reader.position
            let word = reader.word()
            if !word.isEmpty {
                // A list starts with a name, or with a direction before one.
                if isFirst {
                    var next = reader
                    next.skipSpaces()
                    isList = GesNames.upper(byte) || (word == "inbound" || word == "outbound") && next.position < bytes.count && Self.startsName(bytes[next.position])
                } else if (word == "from" || word == "partial" || word == "leading" || word == "by") && bytes[start - 1] != 58 && bytes[start - 1] != 46 {
                    isList = false
                }
            } else {
                if isFirst { isList = byte == 58 || byte == 64 }
                if byte == 40 { depth += 1 } else if byte == 41 && depth > 0 { depth -= 1 }
                reader.position += 1
            }
            isFirst = false
            end = reader.position
        }
        return end
    }

    /// `constructor` is a word only before `(`; before `:` it names a field.
    var atConstructor: Bool {
        if !atWord("constructor") { return false }
        var at = position + "constructor".utf8.count
        while at < bytes.count && (bytes[at] == 32 || bytes[at] == 9) { at += 1 }
        return at < bytes.count && bytes[at] == 40
    }

    private mutating func constructor() throws -> GesSchemaConstructorSyntax {
        var result = GesSchemaConstructorSyntax()
        result.offset = position
        _ = word()
        skipSpaces()
        try expect(40)
        skipTrivia()
        while !consume(41) {
            if !result.arguments.isEmpty {
                try expect(44)
                skipTrivia()
            }
            let start = position
            let label = try name(GesNames.plain, "field name")
            if colonFollows(0) {
                position = start
                result.arguments.append(try field(message: false))
            } else {
                result.arguments.append(GesSchemaFieldSyntax(name: label, offset: start))
            }
            skipTrivia()
        }
        return result
    }

    private mutating func extensionMember() throws -> GesSchemaExtensionMemberSyntax {
        var member = GesSchemaExtensionMemberSyntax()
        member.offset = position
        if !atWord("function") && !atWord("predicate") { throw failure("Expected 'function' or 'predicate'.") }
        member.isPredicate = word() == "predicate"
        skipSpaces()
        member.name = try name(GesNames.plain, member.isPredicate ? "predicate name" : "function name")
        skipSpaces()
        try expect(40)
        skipTrivia()
        while !consume(41) {
            if !member.arguments.isEmpty {
                try expect(44)
                skipTrivia()
            }
            member.arguments.append(try field(message: true))
            skipTrivia()
        }
        skipSpaces()
        let arrow = position
        let hasArrow = consumeArrow()
        if member.isPredicate {
            if hasArrow { throw Failure(offset: arrow, message: "A predicate names no result: it gives a Boolean or nothing.") }
            return member
        }
        if !hasArrow { throw Failure(offset: arrow, message: "Expected '->' and the result, ':Nothing' for a function called for its effect.") }
        skipSpaces()
        member.resultOffset = position
        member.result = try union()
        member.resultOptional = try atFieldClause("optional")
        if member.resultOptional { _ = word() }
        try refuseClauses()
        return member
    }

    /// Reads `->` or `→`; the reader stays where neither stands.
    private mutating func consumeArrow() -> Bool {
        for arrow in ["->", "→"] where bytes[position...].starts(with: arrow.utf8) {
            position += arrow.utf8.count
            return true
        }
        return false
    }

    /// The clauses and markers of a field that say how it is encoded, written or related to its record, which nothing around
    /// the value of an extension or external type could keep (specs/Schemas.md#extensions). `integer`, `exact`, `calendar` and `optional` stay.
    private static let refusedClauses = ["max", "exactly", "depth", "untrimmed", "covering", "between", "wrapping", "step", "delta", "key", "block", "default", "computed"]

    private func refusedClause(_ clause: String) -> Failure {
        Failure(offset: position, message: "An extension or external type names the kinds and units of its values; '\(clause)' belongs to a field or a named type.", code: Code.invalidExtension)
    }

    /// Refuses a clause after a complete type or `optional` in an extension or external type; `atFieldClause` fails on each.
    private mutating func refuseClauses() throws {
        if !inInterface { return }
        for written in Self.refusedClauses { _ = try atFieldClause(written) }
        _ = try atFieldClause("path", "in")
        _ = try atFieldClause("name", "in")
        _ = try atFieldClause("argument", "of")
        if atWord("in") { throw refusedClause("in") }
    }

    /// `projection :Name of :Source [as { name, alias: path.to.field }] [where rule]`: the fields a projection takes, separated
    /// like fields, and the rule an entry of a filtered projection meets; at least one of them.
    private mutating func projection(_ offset: Int) throws -> GesSchemaDeclarationSyntax {
        var result = GesSchemaDeclarationSyntax()
        result.kind = .projection
        result.offset = offset
        result.name = try typeName()
        skipSpaces()
        try expectWord("of")
        skipSpaces()
        result.stateOffset = position
        result.state = try typeName()
        skipSpaces()
        let hasTaken = atWord("as")
        if hasTaken {
            result.taken = try projectionTaken()
            skipSpaces()
        }
        if hasEnded || !atClause("where") {
            if !hasTaken { throw failure("Expected 'as' or 'where'.") }
            return result
        }
        result.filterOffset = nextStart()
        _ = word()
        skipTrivia()
        expressionNesting = 0
        result.filter = try readExpression()
        result.takesAll = !hasTaken
        return result
    }

    /// `as { name, alias: path.to.field }` of a projection.
    private mutating func projectionTaken() throws -> [GesSchemaTakenSyntax] {
        var result: [GesSchemaTakenSyntax] = []
        try expectWord("as")
        skipTrivia()
        try expect(123)
        skipSeparators()
        while !consume(125) {
            let start = nextStart()
            do {
                var taken = GesSchemaTakenSyntax()
                taken.offset = start
                taken.name = try name(GesNames.plain, "field name")
                skipSpaces()
                taken.path = [taken.name]
                taken.pathOffsets = [taken.offset]
                if consume(58) {
                    skipSpaces()
                    taken.path = []
                    taken.pathOffsets = []
                    repeat {
                        taken.pathOffsets.append(position)
                        taken.path.append(try name(GesNames.plain, "field name"))
                    } while consume(46)
                    skipSpaces()
                }
                try endEntry(125)
                result.append(taken)
                skipSeparators()
            } catch {
                if !nextEntry(error, from: start, closing: 125, .taken) { break }
            }
        }
        return result
    }

    /// `handle @Name [of :State] (with id <type> | attached to @Root | keyed by @Root) [with part <type>] [versioned by <kind>]`
    /// with the owner's policies, or `handle @Name of :State leases @Root idle <time> [grace <time>]`; a clause may follow a line break. The removed block, `composite`, `:Store(@Type)` and the old version types name the
    /// new form.
    private mutating func handle(_ offset: Int) throws -> GesSchemaDeclarationSyntax {
        var result = GesSchemaDeclarationSyntax()
        result.kind = .handle
        result.offset = offset
        skipSpaces()
        result.name = try handleName()
        skipSpaces()
        if atWord("of") {
            _ = word()
            skipSpaces()
            result.stateOffset = position
            if atWord("nothing") { throw Failure(offset: result.stateOffset, message: "A handle type without state omits 'of'.") }
            result.state = try typeName()
            if result.state == "Nothing" { throw Failure(offset: result.stateOffset, message: "A handle type without state omits 'of'.") }
            if position < bytes.count && bytes[position] == 40 {
                if result.state == "Store" {
                    throw Failure(offset: result.stateOffset, message: "Store file types are removed: a store is read from root handles and the path of each root file.")
                }
                throw Failure(offset: result.stateOffset, message: "Type ':\(result.state)(...)' is not declared.", code: Code.unknownName)
            }
            skipSpaces()
        }

        if atWord("as") {
            throw Failure(offset: position, message: "A handle type is declared with clauses, such as 'with id :Text max 64 versioned by revision'.")
        }
        if atWord("composite") { throw Failure(offset: position, message: "'composite @Root' is written 'attached to @Root'.") }
        if atClause("with") {
            let clauseOffset = position
            _ = word()
            skipSpaces()
            if atWord("part") {
                throw Failure(offset: clauseOffset, message: "Only a type attached to or keyed by a root has 'with part'; any other has 'with id'.")
            }
            try expectWord("id")
            skipSpaces()
            result.id = try handleKey("id")
            if atClause("attached") || atClause("keyed") || atClause("leases") {
                throw Failure(offset: position, message: "A type with a root has no 'with id'; its identity is the root's id and its part.")
            }
        } else if atClause("attached") || atClause("keyed") {
            result.form = atWord("attached") ? .attached : .keyed
            _ = word()
            skipSpaces()
            try expectWord(result.form == .attached ? "to" : "by")
            skipSpaces()
            result.rootOffset = position
            result.root = try handleName()
            skipSpaces()
            if atClause("with") {
                let withOffset = position
                _ = word()
                skipSpaces()
                if atWord("id") {
                    throw Failure(offset: withOffset, message: "A type attached to or keyed by a root has no 'with id'; its identity is the root's id and its part.")
                }
                try expectWord("part")
                skipSpaces()
                result.id = try handleKey("part")
            }
        } else if atClause("leases") {
            _ = word()
            skipSpaces()
            result.form = .lease
            result.rootOffset = position
            result.root = try handleName()
            skipSpaces()
            if !atClause("idle") { throw Failure(offset: position, message: Self.leaseRule) }
            result.idle = try leaseTime()
            if atClause("grace") { result.grace = try leaseTime() }
            if atClause("with") || atClause("versioned") || atClause("conflicts") || atClause("without") || atClause("on") {
                throw Failure(offset: position, message: Self.leaseRule)
            }
            return result
        } else {
            throw Failure(offset: position, message: "A handle type has 'with id <type>', 'attached to @Root', 'keyed by @Root' or 'leases @Root'.")
        }

        if atClause("versioned") {
            if result.form == .attached {
                throw Failure(offset: position, message: "A type attached to a root has its root's version and no 'versioned by'.")
            }
            _ = word()
            skipSpaces()
            try expectWord("by")
            skipSpaces()
            result.versionOffset = position
            (result.version, result.revision) = try versionKind(result.versionOffset)
        }
        if atClause("conflicts") {
            result.conflictsOffset = position
            _ = word()
            skipSpaces()
            let policyOffset = position
            let policy = atWord("keep") || atWord("reject") ? word() : ""
            if policy.isEmpty { throw Failure(offset: policyOffset, message: "A conflict policy is 'conflicts reject' or 'conflicts keep [max n]'.") }
            skipSpaces()
            if policy == "keep" {
                result.conflicts = .keep
                if atWord("max") {
                    _ = word()
                    skipSpaces()
                    result.maxConflicts = try maxConflicts()
                }
            }
        }
        if atClause("without") {
            _ = word()
            skipSpaces()
            try expectWord("overwrite")
            skipSpaces()
            result.withoutOverwrite = true
        }
        if atClause("on") {
            result.onRemoveOffset = position
            _ = word()
            skipSpaces()
            try expectWord("remove")
            skipSpaces()
            let policyOffset = position
            switch atWord("keep") || atWord("cascade") || atWord("restrict") ? word() : "" {
            case "keep": result.onRemove = .keep
            case "cascade": result.onRemove = .cascade
            case "restrict": result.onRemove = .restrict
            default: throw Failure(offset: policyOffset, message: "A removal policy is 'on remove keep', 'on remove cascade' or 'on remove restrict'.")
            }
            skipSpaces()
        }
        return result
    }

    private static let leaseRule = "A lease type has 'leases @Root idle <time> [grace <time>]' and no other clause."

    /// The word `idle` or `grace` and its time, a literal or a constant, whose unit and bounds the set checks.
    private mutating func leaseTime() throws -> GesSchemaValueSyntax {
        _ = word()
        skipSpaces()
        if position < bytes.count && GesNames.lower(bytes[position]) { throw failure("The time of a lease is a literal or a constant.") }
        let time = try value()
        skipSpaces()
        return time
    }

    /// The n of `conflicts keep max n`: a decimal integer literal from 1 to 2147483647.
    private mutating func maxConflicts() throws -> Int {
        let start = position
        var value: Int64 = 0
        while position < bytes.count && bytes[position] >= 48 && bytes[position] <= 57 && value <= Int64(Int32.max) {
            value = value * 10 + Int64(bytes[position] - 48)
            position += 1
        }
        let next = position < bytes.count ? bytes[position] : 0
        let follows = next >= 65 && next <= 90 || next >= 97 && next <= 122 || next >= 48 && next <= 57 || next == 46 || next == 95
        if position == start || value < 1 || value > Int64(Int32.max) || follows {
            throw Failure(offset: start, message: "The most conflicts are an integer literal from 1 to 2147483647.", code: Code.invalidHandle)
        }
        skipSpaces()
        return Int(value)
    }

    /// `revision`, `revision max n`, `hash(#ges)`, `hash(#sha1)` or `hash(#sha256)`; the old version types name their new
    /// spelling.
    private mutating func versionKind(_ offset: Int) throws -> (GesHandleVersionKind, GesSchemaTypeSyntax?) {
        if position < bytes.count && bytes[position] == 58 {
            let type = try typeName()
            let spelling =
                switch type {
                case "ContentHash": "'hash(#ges)'"
                case "Hash": "'hash(#sha256)' or 'hash(#sha1)'"
                case "Number": "'revision' or 'revision max n'"
                case "Nothing": "no 'versioned by' clause"
                default: "'revision', 'revision max n', 'hash(#ges)', 'hash(#sha256)' or 'hash(#sha1)'"
                }
            throw Failure(offset: offset, message: "A version kind ':\(type)' is written \(spelling).")
        }
        switch word() {
        case "revision":
            skipSpaces()
            var constraints = GesSchemaConstraintsSyntax()
            constraints.integer = true
            if atWord("max") {
                _ = word()
                skipSpaces()
                let upper = try value()
                if !upper.name.isEmpty { throw Failure(offset: upper.offset, message: "A revision's maximum is a literal or a constant.", code: Code.invalidHandle) }
                skipSpaces()
                var zero = GesSchemaValueSyntax()
                zero.text = "0"
                zero.offset = offset
                constraints.lower = zero
                constraints.upper = upper
            }
            var revision = GesSchemaTypeSyntax()
            revision.kind = .number
            revision.offset = offset
            revision.constraints = constraints
            return (.revision, revision)
        case "hash":
            let algorithmOffset = position
            let algorithms = position < bytes.count && bytes[position] == 40 ? try tagSet() : []
            skipSpaces()
            switch algorithms {
            case ["ges"]: return (.gesHash, nil)
            case ["sha256"]: return (.sha256, nil)
            case ["sha1"]: return (.sha1, nil)
            default: throw Failure(offset: algorithmOffset, message: "A hash version is hash(#ges), hash(#sha256) or hash(#sha1).", code: Code.invalidHandle)
            }
        default:
            throw Failure(offset: offset, message: "A version kind is 'revision', 'revision max n', 'hash(#ges)', 'hash(#sha256)' or 'hash(#sha1)'.")
        }
    }

    /// Whether a clause keyword follows, on this line or after line breaks and comments; the reader stays before it when it
    /// does.
    private mutating func atClause(_ written: String) -> Bool {
        let start = position
        skipTrivia()
        if atWord(written) { return true }
        position = start
        return false
    }

    /// Whether a clause of a field or its type follows, on this line or after line breaks and comments; the reader stays
    /// before it when it does. The clauses are `max`, `exactly`, `depth`, `covering`, `untrimmed`, `path in`, `name in`,
    /// `argument of`, `with roots`, `relative`, `or t (...)`, `or first`, `unless`, `when`, `integer`, `wrapping`, `between`, `step`, `delta`, `optional`,
    /// `key`, `block`, `default` and `computed`. On a later line a word before ':' names the next field: no clause is followed
    /// by ':', every field name is.
    private mutating func atFieldClause(_ written: String, _ second: String? = nil) throws -> Bool {
        let start = position
        if !atClause(written) { return false }
        if (position == start || !colonFollows(written.utf8.count)) && (second == nil || atWords(written, second!)) {
            if inInterface && written != "integer" && written != "exact" && written != "calendar" && written != "optional" {
                throw refusedClause(second.map { written + " " + $0 } ?? written)
            }
            return true
        }
        position = start
        return false
    }

    /// Whether ':' follows, after spaces, the word of this length at the reader.
    func colonFollows(_ length: Int) -> Bool {
        var end = position + length
        while end < bytes.count && (bytes[end] == 32 || bytes[end] == 9) { end += 1 }
        return end < bytes.count && bytes[end] == 58
    }

    /// The rule an id or part breaks, which the set repeats for a named type.
    public static func handleKeyRule(_ role: String) -> String {
        role == "id"
            ? "An id is :Number integer between two literals or constants, :Text max with a number, a :List of scalars with max, a schema of scalars, or a named type of one such alternative."
            : "A part is :Number integer between two literals or constants, :Text max with a number, or a named type of one such alternative."
    }

    /// An id or part: `:Number integer between a and b`, `:Text max n` or a named type, whose single alternative the set checks
    /// like these, for an id also a List or a schema; the bounds' values and the List's element are checked on loading.
    private mutating func handleKey(_ role: String) throws -> GesSchemaTypeSyntax {
        let start = position
        if position >= bytes.count || bytes[position] != 58 { throw failure("Expected ':'.") }
        let type = try type()
        let valid: Bool
        switch type.kind {
        case .number:
            let constraints = type.constraints
            valid =
                constraints.integer && !constraints.wrapping && constraints.lower != nil && constraints.step == nil && constraints.delta == nil
                && constraints.lower!.name.isEmpty && constraints.upper!.name.isEmpty
        case .text: valid = type.max != nil && !type.untrimmed
        case .reference: valid = true
        case .list: valid = role == "id"
        default: valid = false
        }
        if !valid { throw Failure(offset: start, message: Self.handleKeyRule(role), code: Code.invalidHandle) }
        skipSpaces()
        return type
    }

    /// `@Name` of a handle type, returned without `@`.
    private mutating func handleName() throws -> String {
        if !consume(64) { throw failure("Expected '@' and a handle type name.") }
        return try name(GesNames.type, "handle type name")
    }

    /// `client|server sends|publishes :Root|Message reliable|latest|bulk [at most every value]` or
    /// `client|server owns @Handle [as :Projection] [sending state] [accepting changes from client|server]` or
    /// `client|server subscribes @Handle` on one line.
    /// `party name: type`, a party value of a network: one type without a union, marker or default.
    private mutating func party() throws -> GesSchemaPartySyntax {
        _ = word()
        skipSpaces()
        let offset = position
        let partyName = try name(GesNames.plain, "party value name")
        skipSpaces()
        try expect(58)
        skipSpaces()
        let partyType = try type()
        skipSpaces()
        return GesSchemaPartySyntax(name: partyName, type: partyType, offset: offset)
    }

    /// `trim text from client`: what the client sends is input, whose white space at the ends of a Text does not count (specs/Network.md#trimmed-text).
    private mutating func trim() throws {
        _ = word()
        skipSpaces()
        try expectWord("text")
        skipSpaces()
        try expectWord("from")
        skipSpaces()
        if atWord("server") { throw failure("Only the Texts a client sends are trimmed, 'trim text from client'.") }
        try expectWord("client")
        skipSpaces()
    }

    /// `visible where rule` after a route that is no owns route, which has no rule.
    private func rejectVisibility() throws {
        if atWord("visible") { throw Failure(offset: position, message: "Only an owns route has a visibility rule.", code: Code.invalidRoute) }
    }

    /// `client|server sends|publishes :Root|Message reliable|latest|bulk [at most every value]`,
    /// `client|server owns @Handle [as :Projection] clauses`, `client|server owns @Handle { lines }` or
    /// `client|server subscribes @Handle[(:Projection)]`; each route and each line of a block stays on one line, only a rule may
    /// continue on later lines.
    private mutating func route() throws -> GesSchemaRouteSyntax {
        var result = GesSchemaRouteSyntax()
        result.offset = position
        let side = word()
        if side != "client" && side != "server" { throw Failure(offset: result.offset, message: "A route starts with client or server.") }
        skipSpaces()
        let verbOffset = position
        let verb = word()
        if verb == "subscribes" || verb == "owns" {
            skipSpaces()
            result.server = side == "server"
            result.rootOffset = position
            result.root = try handleName()
            if verb == "subscribes" {
                result.subscribes = true
                if position < bytes.count && bytes[position] == 40 { (result.projection, result.projectionOffset) = try handleProjection() }
                skipSpaces()
                try rejectVisibility()
                return result
            }
            skipSpaces()
            result.owns = true
            result.block = consume(123)
            result.lines = result.block ? try ownsBlock(result.root) : [try ownsLine(false)]
            return result
        }
        if verb != "sends" && verb != "publishes" { throw Failure(offset: verbOffset, message: "Expected 'sends', 'publishes', 'owns' or 'subscribes'.") }
        skipSpaces()
        result.rootOffset = position
        result.isMessage = position < bytes.count && bytes[position] != 58
        result.root = result.isMessage ? try name(GesNames.type, "type name or message name") : try typeName()
        skipSpaces()
        result.classOffset = position
        switch word() {
        case "reliable": result.routeClass = .reliable
        case "latest": result.routeClass = .latest
        case "bulk": result.routeClass = .bulk
        default: throw Failure(offset: result.classOffset, message: "Expected 'reliable', 'latest' or 'bulk'.")
        }
        skipSpaces()
        if atWord("at") {
            _ = word()
            skipSpaces()
            try expectWord("most")
            skipSpaces()
            try expectWord("every")
            skipSpaces()
            if position < bytes.count && GesNames.lower(bytes[position]) { throw failure("A rate is a literal or a constant.") }
            result.rate = try value()
            skipSpaces()
        }
        try rejectVisibility()
        result.server = side == "server"
        result.publishes = verb == "publishes"
        return result
    }

    /// The lines of an `owns` block after its `{`, through its `}`; at least one is a view.
    private mutating func ownsBlock(_ handle: String) throws -> [GesSchemaOwnsLineSyntax] {
        var lines: [GesSchemaOwnsLineSyntax] = []
        let open = position - 1
        var isBroken = false
        skipSeparators()
        while !consume(125) {
            let start = position
            do {
                let line = try ownsLine(true)
                try endEntry(125)
                lines.append(line)
                skipSeparators()
            } catch {
                isBroken = true
                if !nextEntry(error, from: start, closing: 125, .ownsLine) { return lines }
            }
        }
        skipSpaces()
        if !isBroken && lines.allSatisfy({ $0.attached }) { throw Failure(offset: open, message: "The block of '@\(handle)' has at least one view, 'as @\(handle)' or 'as :Projection'.") }
        return lines
    }

    /// A view or attached type with its clauses, the same in a block and after `owns @Handle`: `as @Handle|:Projection` or
    /// `attached @Handle`, then `[sending state] [accepting changes from client|server [where rule]] [visible where rule]`.
    /// Without a block the name is optional, `as` names a projection only, and `attached` is no line.
    private mutating func ownsLine(_ block: Bool) throws -> GesSchemaOwnsLineSyntax {
        var line = GesSchemaOwnsLineSyntax()
        line.offset = position
        line.attached = block && atWord("attached")
        if line.attached || atWord("as") {
            _ = word()
            skipSpaces()
            line.nameOffset = position
            if line.attached || block && position < bytes.count && bytes[position] == 64 { line.handle = try handleName() } else { line.projection = try typeName() }
            skipSpaces()
        } else if block {
            throw failure("Expected 'as' or 'attached'.")
        }
        if atWord("sending") {
            _ = word()
            skipSpaces()
            try expectWord("state")
            skipSpaces()
            line.sendingState = true
        }
        if atWord("accepting") {
            _ = word()
            skipSpaces()
            try expectWord("changes")
            skipSpaces()
            try expectWord("from")
            skipSpaces()
            line.changesOffset = position
            line.changesFrom = word()
            if line.changesFrom != "client" && line.changesFrom != "server" { throw Failure(offset: line.changesOffset, message: "Expected 'client' or 'server'.") }
            skipSpaces()
            if atWord("where") {
                line.changeRuleOffset = position
                line.changeRule = try rule()
            }
        }
        if atWord("visible") {
            line.visibilityOffset = position
            _ = word()
            skipSpaces()
            line.visibility = try rule()
        }
        return line
    }

    /// `where rule` of a network route.
    private mutating func rule() throws -> GesSchemaExpressionSyntax {
        try expectWord("where")
        skipTrivia()
        expressionNesting = 0
        let rule = try readExpression()
        skipSpaces()
        return rule
    }

    /// The `(:P)` of `@Name(:P)`, a handle read through the projection `:P`, and where `:P` starts.
    private mutating func handleProjection() throws -> (projection: String, offset: Int) {
        try expect(40)
        skipSpaces()
        let offset = position
        let projection = try typeName()
        skipSpaces()
        try expect(41)
        return (projection, offset)
    }

    /// `let name be value`; a field named let is followed by its colon instead of a name.
    private mutating func letDeclaration() throws -> GesSchemaLetSyntax? {
        let offset = position
        if !atWord("let") { return nil }
        _ = word()
        skipSpaces()
        if position >= bytes.count || !GesNames.lower(bytes[position]) {
            position = offset
            return nil
        }
        let letName = try name(GesNames.plain, "let name")
        skipSpaces()
        try expectWord("be")
        skipSpaces()
        if position < bytes.count && GesNames.lower(bytes[position]) { throw failure("A let is a literal or a constant.") }
        return GesSchemaLetSyntax(name: letName, value: try value(), offset: offset)
    }

    /// `with :Name [all optional] [without (a, b)]`; a field named with is followed by its colon instead of a type name.
    private mutating func withEntry(_ fieldsBefore: Int) throws -> GesSchemaWithSyntax? {
        let offset = position
        if !atWord("with") { return nil }
        _ = word()
        skipSpaces()
        if position == offset + 4 || position + 1 >= bytes.count || bytes[position] != 58 || !GesNames.upper(bytes[position + 1]) {
            position = offset
            return nil
        }
        var result = GesSchemaWithSyntax()
        result.offset = offset
        result.position = fieldsBefore
        result.name = try typeName()
        skipSpaces()
        if atWord("all") {
            _ = word()
            skipSpaces()
            try expectWord("optional")
            result.allOptional = true
            skipSpaces()
        }
        if atWord("without") {
            _ = word()
            skipSpaces()
            try expect(40)
            repeat {
                skipTrivia()
                result.withoutOffsets.append(position)
                result.without.append(try name(GesNames.plain, "field name"))
                skipTrivia()
            } while consume(44)
            try expect(41)
        }
        return result
    }

    private mutating func field(message: Bool) throws -> GesSchemaFieldSyntax {
        let offset = position
        var unlabeled = false
        if message && consume(95) {
            unlabeled = true
            skipSpaces()
        }
        let fieldName = try name(GesNames.plain, "field name")
        skipSpaces()
        try expect(58)
        skipSpaces()
        let alternatives = try union()
        skipSpaces()
        var marker = GesSchemaFieldMarker.none
        if try atFieldClause("optional") {
            _ = word()
            marker = .optional
        } else if try atFieldClause("key") {
            _ = word()
            marker = .key
        }
        // `block word`, `block value` or `block body`, only in this slot and never on a message argument or set parameter.
        var block = GesSchemaBlockPart.none
        var blockOffset = 0
        skipSpaces()
        if try !message && atFieldClause("block") {
            blockOffset = position
            _ = word()
            skipSpaces()
            if atWord("word") {
                block = .word
            } else if atWord("value") {
                block = .value
            } else if atWord("body") {
                block = .body
            } else {
                throw failure("A block marker is 'block word', 'block value' or 'block body'.")
            }
            _ = word()
        }
        var fallback: GesSchemaDefaultSyntax?
        skipSpaces()
        if try atFieldClause("computed") {
            if message { throw failure("A message argument is not computed.") }
            if block != .none {
                throw Failure(offset: blockOffset, message: "A computed field is never written in a document, so it takes no block marker.", code: GesSchemaDiagnostic.invalidBlock)
            }
            _ = word()
            skipSpaces()
            try expectWord("by")
            skipTrivia()
            expressionNesting = 0
            let expression = try readExpression()
            var result = GesSchemaFieldSyntax(name: fieldName, unlabeled: unlabeled, alternatives: alternatives, marker: marker, defaultValue: nil, offset: offset)
            result.computed = expression
            return result
        }
        if try atFieldClause("default") {
            let start = position
            _ = word()
            skipSpaces()
            fallback = try defaultValue(start)
        }
        var result = GesSchemaFieldSyntax(name: fieldName, unlabeled: unlabeled, alternatives: alternatives, marker: marker, defaultValue: fallback, offset: offset)
        result.block = block
        result.blockOffset = blockOffset
        try refuseClauses()
        return result
    }

    /// A tag, `true`, `false`, a text, a record literal, or a value: a number, a constant, or the name of a let or a sibling field.
    private mutating func defaultValue(_ offset: Int) throws -> GesSchemaDefaultSyntax {
        position < bytes.count && bytes[position] == 91 ? try recordDefault(offset, depth: 1) : try entryValue(offset)
    }

    /// `[:]`, `[]`, or `[name: value, ...]` with comma-separated entries; comments and line breaks may stand between the tokens.
    private mutating func recordDefault(_ offset: Int, depth: Int) throws -> GesSchemaDefaultSyntax {
        if depth > Self.maximumTypeNesting { throw failure("Record defaults nest at most \(Self.maximumTypeNesting) levels.") }
        try expect(91)
        skipTrivia()
        if consume(58) {
            skipTrivia()
            try expect(93)
            return GesSchemaDefaultSyntax(record: [], offset: offset)
        }
        if consume(93) { return GesSchemaDefaultSyntax(emptyList: true, offset: offset) }
        var entries: [GesSchemaRecordEntrySyntax] = []
        repeat {
            skipTrivia()
            let start = position
            let entryName = try name(GesNames.plain, "field name")
            skipTrivia()
            try expect(58)
            skipTrivia()
            let entry = position < bytes.count && bytes[position] == 91 ? try recordDefault(position, depth: depth + 1) : try entryValue(position)
            entries.append(GesSchemaRecordEntrySyntax(name: entryName, value: entry, offset: start))
            skipTrivia()
        } while consume(44)
        try expect(93)
        return GesSchemaDefaultSyntax(record: entries, offset: offset)
    }

    private mutating func entryValue(_ offset: Int) throws -> GesSchemaDefaultSyntax {
        if consume(35) { return GesSchemaDefaultSyntax(tag: try name(GesNames.plain, "tag name"), offset: offset) }
        if position < bytes.count && (bytes[position] == 34 || bytes[position] == 39) { return GesSchemaDefaultSyntax(text: try textLiteral(), offset: offset) }
        for written in ["true", "false"] where atWord(written) {
            _ = word()
            return GesSchemaDefaultSyntax(boolean: written == "true", offset: offset)
        }
        return GesSchemaDefaultSyntax(value: try value(), offset: offset)
    }

    /// A text literal as GES writes one: single or double quotes, the quote doubled inside, no other escape. A clause stays
    /// on one line, so the literal ends on the line where it starts.
    private mutating func textLiteral() throws -> String {
        let start = position
        let quote = bytes[position]
        position += 1
        var output: [UInt8] = []
        while position < bytes.count && bytes[position] != 10 && bytes[position] != 13 {
            let byte = bytes[position]
            position += 1
            if byte != quote {
                output.append(byte)
                continue
            }
            if !consume(quote) { return String(decoding: output, as: UTF8.self) }
            output.append(quote)
        }
        throw Failure(offset: start, message: "A text literal ends with its quote on the line where it starts.")
    }

    // Alternatives separated by `|`, which may end a line or start the next one; comments and blank lines may stand between.
    private mutating func union() throws -> [GesSchemaTypeSyntax] {
        var alternatives = [try alternative()]
        skipSpaces()
        while consumeBar() {
            skipTrivia()
            alternatives.append(try alternative())
            skipSpaces()
        }
        return alternatives
    }

    // A `|` on this line, or as the first token of a later line, which continues the union; a field never starts with it.
    private mutating func consumeBar() -> Bool {
        let start = position
        skipTrivia()
        if consume(124) { return true }
        position = start
        return false
    }

    // A type with an optional label in front, as in `bind: :Loadout_UnitBind`; a type itself starts with ':'.
    private mutating func alternative() throws -> GesSchemaTypeSyntax {
        guard position < bytes.count, GesNames.lower(bytes[position]), !atWords("type", "at"), !atWords("value", "of") else { return try type() }
        let offset = position
        let label = try name(GesNames.plain, "alternative label")
        skipSpaces()
        try expect(58)
        skipSpaces()
        var result = try type()
        result.label = label
        result.labelOffset = offset
        return result
    }

    private mutating func type() throws -> GesSchemaTypeSyntax {
        let result = try typeAndClauses()
        if try atFieldClause("untrimmed") {
            throw failure(result.kind == .text ? "'untrimmed' stands once, after 'max' and before 'path in', 'name in' and 'argument of'." : "Only a Text type is untrimmed.")
        }
        if try atFieldClause("exact") || atFieldClause("calendar") {
            throw Failure(offset: position, message: result.kind == .duration ? "'exact' or 'calendar' follows ':Duration' directly, once." : "Only a Duration is exact or calendar.", code: GesSchemaDiagnostic.invalidConstraint)
        }
        try refuseClauses()
        return result
    }

    private mutating func typeAndClauses() throws -> GesSchemaTypeSyntax {
        var result = GesSchemaTypeSyntax()
        result.offset = position
        // `type at f` and `value of f`: a value whose type the anchor decides (specs/Schemas.md#dependent-fields).
        for (first, second, anchor) in [("type", "at", GesSchemaAnchorKind.typeAt), ("value", "of", GesSchemaAnchorKind.valueOf)] where atWords(first, second) {
            if inInterface { throw refusedClause(first + " " + second) }
            result.kind = .dependent
            result.anchor = anchor
            (result.anchorName, result.anchorOffset) = try anchorName(first, second)
            return result
        }
        if consume(64) {
            result.kind = .handle
            result.name = try name(GesNames.type, "handle type name")
            if position < bytes.count && bytes[position] == 40 { (result.projection, result.projectionOffset) = try handleProjection() }
            result.versioned = consume(126)
            skipSpaces()
            try refuseClauses()
            // `in :P [when t (#a, ...)]`: the entry the handle names passes the rule of a filtered projection; `in :P` belongs to
            // the type and stays on its line.
            if atWord("in") {
                _ = word()
                skipSpaces()
                result.withinOffset = position
                result.within = try typeName()
                skipSpaces()
                try when(&result)
            }
            return result
        }
        try expect(58)
        let written = try name(GesNames.type, "type name")
        skipSpaces()
        switch GesSchemaTypeNames.kind(written) {
        case .boolean: result.kind = .boolean
        case .number:
            result.kind = .number
            result.constraints = try constraints()
        case .percentage:
            result.kind = .percentage
            result.constraints = try constraints()
        case .quantity:
            guard let unit = try unit(&result.freeUnit) else { throw failure("Expected a unit in parentheses.") }
            skipSpaces()
            result.unit = unit
            result.kind = unit == .none && !result.freeUnit ? .number : .quantity
            result.constraints = try constraints()
        case .point, .vector, .box, .poly, .disc:
            let kind = GesSchemaTypeNames.kind(written)!
            result.kind = kind
            if position < bytes.count && bytes[position] == 40 { result.unit = try unit(&result.freeUnit) ?? .none }
            skipSpaces()
            // A polygon lies in the plane z = 0, so it has a count and only the axes x and y; a disc lies there too and has a radius.
            if kind == .poly { try maximum(&result) }
            if inInterface && position < bytes.count && bytes[position] == 123 { throw refusedClause("{") }
            if consume(123) {
                var axes: [GesSchemaAxisSyntax] = []
                skipSeparators()
                while !consume(125) {
                    let axisOffset = position
                    let axis = word()
                    let valid =
                        switch kind {
                        case .poly: axis == "x" || axis == "y"
                        case .disc: axis == "x" || axis == "y" || axis == "radius"
                        default: axis == "x" || axis == "y" || axis == "z"
                        }
                    if !valid {
                        let message =
                            switch kind {
                            case .poly: "Expected the axis x or y of a Poly."
                            case .disc: "Expected the axis x or y or the radius of a Disc."
                            default: "Expected the axis x, y or z."
                            }
                        throw Failure(offset: axisOffset, message: message)
                    }
                    skipSpaces()
                    axes.append(GesSchemaAxisSyntax(axis: axis, constraints: try constraints(), offset: axisOffset))
                    try endEntry(125)
                    skipSeparators()
                }
                if axes.isEmpty { throw Failure(offset: result.offset, message: "An axis block names at least one axis.") }
                result.axes = axes
            }
        case .tag:
            result.kind = .tag
            if position < bytes.count && bytes[position] == 40 {
                result.tags = try tagSet()
            } else {
                try maximum(&result)
                // An open Tag may name an entry of a keyed List: `:Tag max 32 name in f`.
                if try atFieldClause("name", "in") {
                    _ = word()
                    result.anchor = .name
                    (result.anchorName, result.anchorOffset) = try anchorName("name", "in")
                    result.entryList = try entryList()
                    try conditions(&result)
                }
            }
        case .flags:
            result.kind = .flags
            result.tags = try tagSet()
        case .text:
            result.kind = .text
            try maximum(&result)
            result.untrimmed = try atFieldClause("untrimmed")
            if result.untrimmed {
                _ = word()
                skipSpaces()
            }
            try textAnchor(&result)
        case .bytes:
            result.kind = .bytes
            try maximum(&result)
        case .list:
            result.kind = .list
            if consume(40) {
                // Every pass over a type recurses, so its nesting has a limit below any stack.
                typeNesting += 1
                if typeNesting > Self.maximumTypeNesting { throw Failure(offset: result.offset, message: "List types nest at most \(Self.maximumTypeNesting) levels.", code: Code.cycle) }
                skipTrivia()
                result.element = try union()
                skipTrivia()
                try expect(41)
                typeNesting -= 1
                skipSpaces()
                // `exactly n` fixes the length where `max n` bounds it (specs/Schemas.md#fixed-lists).
                result.exact = try atFieldClause("exactly")
                try maximum(&result, result.exact ? "exactly" : "max")
                try depth(&result)
                if try atFieldClause("covering") {
                    result.anchor = .covering
                    (result.anchorName, result.anchorOffset) = try anchorName("covering", nil)
                    try coveredList(&result)
                }
            }
        case .map:
            result.kind = .map
            if consume(40) {
                // `:Map(@Name → T) max n`: a Map from handles of one type to values of the union T.
                typeNesting += 1
                if typeNesting > Self.maximumTypeNesting { throw Failure(offset: result.offset, message: "Map types nest at most \(Self.maximumTypeNesting) levels.", code: Code.cycle) }
                skipTrivia()
                result.keyOffset = position
                if position >= bytes.count || bytes[position] != 64 { throw Failure(offset: result.keyOffset, message: "A Map key is one handle type.", code: Code.invalidHandle) }
                let key = try type()
                if key.versioned { throw Failure(offset: result.keyOffset, message: "A Map key is a handle type without '~'.", code: Code.invalidHandle) }
                if !key.projection.isEmpty {
                    throw Failure(offset: key.projectionOffset, message: "A Map key is a handle type without a projection.", code: Code.invalidProjection)
                }
                if !key.within.isEmpty { throw Failure(offset: key.withinOffset, message: "A Map key is a handle type without 'in'.", code: Code.invalidProjection) }
                result.key = key.name
                skipTrivia()
                // `→` is E2 86 92.
                if position + 2 < bytes.count && bytes[position] == 0xE2 && bytes[position + 1] == 0x86 && bytes[position + 2] == 0x92 {
                    position += 3
                } else if !(consume(45) && consume(62)) {
                    throw failure("Expected '→' or '->'.")
                }
                skipTrivia()
                result.element = try union()
                skipTrivia()
                try expect(41)
                typeNesting -= 1
                skipSpaces()
                try maximum(&result)
            }
        case .range: result.kind = .range
        case .series: result.kind = .series
        case .dice:
            result.kind = .dice
            try maximum(&result)
            result.constraints = try constraints()
        case .message: result.kind = .message
        case .handler:
            result.kind = .handler
            try refuseClauses()
            if atWord("in") {
                result.anchor = .handler
                (result.anchorName, result.anchorOffset) = try anchorName("in", nil)
            }
        case .handlerSet: result.kind = .handlerSet
        case .type:
            result.kind = .type
            try typeBound(&result)
        case .nothing: result.kind = .nothing
        case .failure:
            result.kind = .failure
            try failureClauses(&result)
        case let temporal? where temporal.isTemporal: try readTemporal(temporal, &result)
        default:
            result.kind = .reference
            result.name = written
        }
        return result
    }

    /// `:Failure`, `:Failure(#a, #b)` and each with `with :Details`, which belongs to the type and stays on its line, since a line that
    /// starts with `with :Name` takes fields (specs/Schemas.md#failures).
    private mutating func failureClauses(_ result: inout GesSchemaTypeSyntax) throws {
        if position < bytes.count && bytes[position] == 40 { result.tags = try tagSet() }
        skipSpaces()
        if !atWord("with") { return }
        _ = word()
        skipSpaces()
        result.detailsOffset = position
        result.details = try typeName()
        skipSpaces()
    }

    /// A date and time type: `:Duration exact` or `:Duration calendar`, then only `between 'from' and 'to'` with ISO text bounds
    /// (specs/Schemas.md#date-and-time); a bound that is no text is the set's error.
    private mutating func readTemporal(_ kind: GesSchemaTypeKind, _ result: inout GesSchemaTypeSyntax) throws {
        result.kind = kind
        if try kind == .duration && (atFieldClause("exact") || atFieldClause("calendar")) {
            result.durationForm = word() == "exact" ? .exact : .calendar
            skipSpaces()
        }
        try refuseNumberClauses()
        if try atFieldClause("between") {
            _ = word()
            skipSpaces()
            result.constraints.lower = try temporalBound()
            skipSpaces()
            try expectWord("and")
            skipSpaces()
            result.constraints.upper = try temporalBound()
            skipSpaces()
            try refuseNumberClauses()
        }
    }

    private mutating func refuseNumberClauses() throws {
        for written in ["integer", "wrapping", "step", "delta"] {
            if try !atFieldClause(written) { continue }
            throw Failure(offset: position, message: "A date and time type takes only a range: between 'from' and 'to'.", code: GesSchemaDiagnostic.invalidConstraint)
        }
    }

    /// A quoted ISO text, or any other value, which the set refuses as a bound of a date and time type.
    private mutating func temporalBound() throws -> GesSchemaValueSyntax {
        let offset = position
        if position >= bytes.count || (bytes[position] != 34 && bytes[position] != 39) { return try value() }
        let text = try textLiteral()
        var result = GesSchemaValueSyntax()
        result.quoted = text
        result.text = String(decoding: bytes[offset..<position], as: UTF8.self)
        result.offset = offset
        return result
    }

    // `:Type`, `:Type handle`, `:Type schema`, `:Type named`, `:Type of @Name` or `:Type of :Name`; the set decides whether
    // `:Name` is a schema or a named type.
    private mutating func typeBound(_ type: inout GesSchemaTypeSyntax) throws {
        if atWord("handle") || atWord("schema") || atWord("named") {
            switch word() {
            case "handle": type.bound = .handle
            case "schema": type.bound = .schema
            default: type.bound = .named
            }
            skipSpaces()
            return
        }
        if !atWord("of") { return }
        _ = word()
        skipSpaces()
        type.boundOffset = position
        let handle = consume(64)
        if !handle && !consume(58) { throw failure("Expected '@Name' or ':Name'.") }
        type.boundName = try name(GesNames.type, handle ? "handle type name" : "type name")
        type.bound = handle ? .handle : .schema
        skipSpaces()
    }

    // At most one anchor after `:Text max n`: `path in f [with roots r, s] [relative [to [enclosing] g]]`,
    // `name in f [or first] [when t (#a, ...)]` or `argument of f`.
    private mutating func textAnchor(_ type: inout GesSchemaTypeSyntax) throws {
        let anchor: GesSchemaAnchorKind =
            try atFieldClause("path", "in") ? .path : atFieldClause("name", "in") ? .name : atFieldClause("argument", "of") ? .argument : .none
        if anchor == .none { return }
        let first = word()
        type.anchor = anchor
        (type.anchorName, type.anchorOffset) = try anchorName(first, first == "argument" ? "of" : "in")
        if anchor == .name {
            type.entryList = try entryList()
            try conditions(&type)
        }
        if anchor != .path { return }
        if try atFieldClause("with", "roots") {
            _ = word()
            skipSpaces()
            try expectWord("roots")
            repeat {
                skipSpaces()
                type.rootOffsets.append(position)
                type.roots.append(try name(GesNames.plain, "root field name"))
                skipSpaces()
            } while consume(44)
        }
        if try atFieldClause("relative") {
            _ = word()
            skipSpaces()
            type.relative = true
            if atWord("to") {
                _ = word()
                skipSpaces()
                // `enclosing` after `to` always starts the enclosing form.
                if atWord("enclosing") {
                    (type.enclosing, type.enclosingOffset) = try anchorName("enclosing", nil)
                } else {
                    (type.relativeTo, type.relativeToOffset) = try anchorName("to", nil)
                }
            }
        }
        // `or t (#a: :A, ...)` after `relative to enclosing g`: an enclosing record whose Tag t holds a listed tag starts the
        // path at the listed type.
        if try !type.enclosing.isEmpty && atFieldClause("or") { try tagStarts(&type) }
    }

    // `or first` and `when t (#a, #b)` after an anchor: a value left out stands for the first name, and the Tag field t of the own
    // record with the tags that make the anchor apply.
    private mutating func conditions(_ type: inout GesSchemaTypeSyntax) throws {
        type.orFirst = try orFirst()
        try when(&type)
    }

    private mutating func orFirst() throws -> Bool {
        if try !atFieldClause("or", "first") { return false }
        _ = word()
        skipSpaces()
        _ = word()
        skipSpaces()
        return true
    }

    // `.l` directly after the anchor `h`: a List in the entry that the handle field h names; nil without it.
    private mutating func entryList() throws -> GesSchemaEntryListSyntax? {
        if position >= bytes.count || bytes[position] != 46 || position == 0 || bytes[position - 1] == 32 || bytes[position - 1] == 9 { return nil }
        position += 1
        let offset = position
        let list = try name(GesNames.plain, "field name")
        skipSpaces()
        return GesSchemaEntryListSyntax(list: list, listOffset: offset)
    }

    // `.l by n` or `.l by t (#a: n, ...)`, `[or first] [unless b] [when t (#a, ...)]` after `covering h`; nothing after
    // `covering f`, which takes no further clause.
    private mutating func coveredList(_ type: inout GesSchemaTypeSyntax) throws {
        guard var list = try entryList() else { return }
        if !atWord("by") { throw failure("Expected 'by'.") }
        (list.by, list.byOffset) = try anchorName("by", nil)
        if consume(40) {
            repeat {
                skipTrivia()
                let offset = position
                try expect(35)
                let tag = try name(GesNames.plain, "tag name")
                skipSpaces()
                try expect(58)
                skipSpaces()
                let fieldOffset = position
                list.byTags.append(GesSchemaByTagSyntax(tag: tag, offset: offset, field: try name(GesNames.plain, "field name"), fieldOffset: fieldOffset))
                skipTrivia()
            } while consume(44)
            try expect(41)
            skipSpaces()
        }
        type.orFirst = try orFirst()
        if try atFieldClause("unless") { (list.unless, list.unlessOffset) = try anchorName("unless", nil) }
        type.entryList = list
        try when(&type)
    }

    private mutating func when(_ type: inout GesSchemaTypeSyntax) throws {
        if try !atFieldClause("when") { return }
        (type.when, type.whenOffset) = try anchorName("when", nil)
        try expect(40)
        repeat {
            skipTrivia()
            let offset = position
            try expect(35)
            type.whenTags.append(GesSchemaWhenTagSyntax(tag: try name(GesNames.plain, "tag name"), offset: offset))
            skipTrivia()
        } while consume(44)
        try expect(41)
        skipSpaces()
    }

    // `or t (#a: :A, #b: :B)`: the Tag field t and one or more pairs of a tag and the type it starts a path at.
    private mutating func tagStarts(_ type: inout GesSchemaTypeSyntax) throws {
        (type.enclosingTag, type.enclosingTagOffset) = try anchorName("or", nil)
        try expect(40)
        repeat {
            skipTrivia()
            let offset = position
            try expect(35)
            let tag = try name(GesNames.plain, "tag name")
            skipSpaces()
            try expect(58)
            skipSpaces()
            typeNesting += 1
            if typeNesting > Self.maximumTypeNesting { throw Failure(offset: offset, message: "Types nest at most \(Self.maximumTypeNesting) levels.", code: Code.cycle) }
            let start = try self.type()
            typeNesting -= 1
            type.tagStarts.append(GesSchemaTagStartSyntax(tag: tag, offset: offset, type: start))
            skipTrivia()
        } while consume(44)
        try expect(41)
        skipSpaces()
    }

    // Reads `first [second] name`, where the reader stands at `first` or just after it, and returns the field name it ends with.
    private mutating func anchorName(_ first: String, _ second: String?) throws -> (String, Int) {
        if atWord(first) { _ = word() }
        skipSpaces()
        if let second {
            try expectWord(second)
            skipSpaces()
        }
        let offset = position
        let written = try name(GesNames.plain, "field name")
        skipSpaces()
        return (written, offset)
    }

    // Whether the reader stands at the word `first`, followed by spaces and the word `second`.
    private mutating func atWords(_ first: String, _ second: String) -> Bool {
        if !atWord(first) { return false }
        var next = position + first.utf8.count
        if next >= bytes.count || (bytes[next] != 32 && bytes[next] != 9) { return false }
        while next < bytes.count && (bytes[next] == 32 || bytes[next] == 9) { next += 1 }
        let start = position
        position = next
        let at = atWord(second)
        position = start
        return at
    }

    /// A unit in parentheses, or the word `unit` for any one unit, which only an extension or external type writes.
    private mutating func unit(_ free: inout Bool) throws -> GesQuantityUnit? {
        if !consume(40) { return nil }
        let start = position
        // A unit such as `J/(kg·K)` nests parentheses; the closing one at depth zero ends it.
        var end = start
        var depth = 0
        while end < bytes.count && bytes[end] != 10 && bytes[end] != 13 && (bytes[end] != 41 || depth > 0) {
            if bytes[end] == 40 { depth += 1 } else if bytes[end] == 41 { depth -= 1 }
            end += 1
        }
        if end == bytes.count || bytes[end] != 41 { throw Failure(offset: start, message: "Expected ')'.") }
        var written: [UInt8] = []
        var index = start
        while index < end {
            // `÷` reads as `/`, `×` and `⋅` as `*`.
            if bytes[index] == 0xC3 && index + 1 < end && (bytes[index + 1] == 0xB7 || bytes[index + 1] == 0x97) {
                written.append(bytes[index + 1] == 0xB7 ? 47 : 42)
                index += 2
                continue
            }
            if bytes[index] == 0xE2 && index + 2 < end && bytes[index + 1] == 0x8B && bytes[index + 2] == 0x85 {
                written.append(42)
                index += 3
                continue
            }
            if bytes[index] != 32 && bytes[index] != 9 { written.append(bytes[index]) }
            index += 1
        }
        position = end + 1
        if written.elementsEqual("unit".utf8) {
            if !inInterface {
                throw Failure(offset: start, message: "'unit' stands for any one unit only in an extension or external type; a field names its unit.", code: Code.invalidConstraint)
            }
            free = true
            return GesQuantityUnit.none
        }
        guard let unit = GesQuantityUnit(quantityName: String(decoding: written, as: UTF8.self)) else {
            throw Failure(offset: start, message: "A type names a base unit; a prefixed spelling such as kN is only for literals.")
        }
        return unit
    }

    /// A whole number, or the name of a let that holds one.
    private mutating func maximum(_ type: inout GesSchemaTypeSyntax, _ keyword: String = "max") throws {
        if try !atFieldClause(keyword) { return }
        _ = word()
        skipSpaces()
        if position < bytes.count && GesNames.lower(bytes[position]) {
            type.maxOffset = position
            type.maxName = try name(GesNames.plain, "let name")
            skipSpaces()
            return
        }
        // A whole number below 10^12, decimal without a leading zero or hexadecimal, as in `max 10_000` or `max 0x400`.
        let start = position
        guard let value = integer(), value < Self.maximumWholeNumber else { throw Failure(offset: start, message: "Expected a whole number.") }
        skipSpaces()
        type.max = value
        type.maxOffset = start
    }

    // A written `max` stays below 10^12, the value of 12 decimal digits.
    private static let maximumWholeNumber: Int64 = 1_000_000_000_000

    /// An unsigned integer token of the number grammar: decimal digits, or `0x` and hexadecimal digits, a single `_`
    /// between two digits. The number reader gives its value; a decimal integer has no leading zero. Nil without such a
    /// token.
    private mutating func integer() -> Int64? {
        let start = position
        let hexadecimal = start + 1 < bytes.count && bytes[start] == 48 && bytes[start + 1] == 120

        func integerDigit(_ byte: UInt8) -> Bool { hexadecimal ? GesNumberLiteral.hexDigit(byte) != nil : GesNames.digit(byte) }

        var end = hexadecimal ? start + 2 : start
        while end < bytes.count && (integerDigit(bytes[end]) || (bytes[end] == 95 && end > start && end + 1 < bytes.count && integerDigit(bytes[end + 1]))) { end += 1 }
        if end == start { return nil }
        let number = bytes.withUnsafeBufferPointer { GesNumberLiteral.read(UnsafeBufferPointer(rebasing: $0[start..<end]), allowGrouping: false) }
        if number.kind != .integer || (!hexadecimal && bytes[start] == 48 && end - start > 1) { return nil }
        position = end
        return number.integerValue
    }

    /// The depth of a recursive List: a whole number from 1 to 999.
    private mutating func depth(_ type: inout GesSchemaTypeSyntax) throws {
        if try !atFieldClause("depth") { return }
        type.depthOffset = position
        _ = word()
        skipSpaces()
        let start = position
        guard let value = integer(), value >= 1, value <= 999 else { throw Failure(offset: start, message: "Expected a depth from 1 to 999.") }
        skipSpaces()
        type.depth = Int(value)
    }

    private mutating func tagSet() throws -> [String] {
        try expect(40)
        var tags: [String] = []
        repeat {
            skipTrivia()
            try expect(35)
            tags.append(try name(GesNames.plain, "tag name"))
            skipTrivia()
        } while consume(44)
        try expect(41)
        return tags
    }

    private mutating func constraints() throws -> GesSchemaConstraintsSyntax {
        var result = GesSchemaConstraintsSyntax()
        if try atFieldClause("integer") {
            _ = word()
            result.integer = true
            skipSpaces()
        }
        if try atFieldClause("wrapping") || atFieldClause("between") {
            if atWord("wrapping") {
                _ = word()
                result.wrapping = true
                skipSpaces()
            }
            try expectWord("between")
            skipSpaces()
            result.lower = try value()
            skipSpaces()
            try expectWord("and")
            skipSpaces()
            result.upper = try value()
            skipSpaces()
        }
        if try atFieldClause("step") {
            _ = word()
            skipSpaces()
            result.step = try value()
            skipSpaces()
        }
        if try atFieldClause("delta") {
            _ = word()
            skipSpaces()
            try expectWord("within")
            skipSpaces()
            result.delta = try value()
            skipSpaces()
        }
        return result
    }

    /// A literal, a constant, or the name of a let or parameter.
    private mutating func value() throws -> GesSchemaValueSyntax {
        let offset = position
        if consume(36) {
            var result = GesSchemaValueSyntax()
            result.offset = offset
            result.constant = try name(GesNames.plain, "constant name")
            return result
        }
        if position < bytes.count && GesNames.lower(bytes[position]) {
            var result = GesSchemaValueSyntax()
            result.offset = offset
            result.name = try name(GesNames.plain, "name")
            return result
        }
        return try literal()
    }

    // A number with its suffix. The value stays an exact decimal, since quantization and the hash depend on it.
    private mutating func literal() throws -> GesSchemaValueSyntax {
        let offset = position
        let end = literalEnd(from: offset, expression: false)
        if end == offset { throw failure("Expected a number.") }
        guard let read = GesSchemaLiterals.read(bytes, offset, end) else {
            throw Failure(offset: offset, message: "Expected an exact finite number with a unit known to literals.")
        }
        position = end
        var result = GesSchemaValueSyntax()
        result.value = read.value
        result.unit = read.unit
        result.isPercent = read.isPercent
        result.text = String(decoding: bytes[offset..<end], as: UTF8.self)
        result.offset = offset
        return result
    }

    // The end of a literal from `start`. A parenthesized unit part after `/`, as in `3J/(kg·K)`, belongs to the literal; in an
    // expression a `*` between letters also continues it, as in `5N*m`, and reading falls back to a shorter literal before it.
    func literalEnd(from start: Int, expression: Bool) -> Int {
        var end = start
        while end < bytes.count {
            let byte = bytes[end]
            if byte == 40 && end > start && bytes[end - 1] == 47 {
                var close = end + 1
                var depth = 1
                while close < bytes.count && depth > 0 && bytes[close] != 32 && bytes[close] != 9 && bytes[close] != 13 && bytes[close] != 10 {
                    if bytes[close] == 40 { depth += 1 } else if bytes[close] == 41 { depth -= 1 }
                    close += 1
                }
                if depth != 0 { break }
                end = close
                continue
            }
            if expression {
                let previous = end > start ? bytes[end - 1] : 0
                let letter = (previous >= 65 && previous <= 90) || (previous >= 97 && previous <= 122)
                if isExpressionLiteralEnd(start, end) && !(byte == 42 && letter) { break }
            } else if isLiteralEnd(end) {
                break
            }
            end += 1
        }
        return end
    }

    func isLiteralEnd(_ index: Int) -> Bool {
        switch bytes[index] {
        case 32, 9, 13, 10, 44, 40, 41, 123, 125, 91, 93, 124, 35: return true
        case 47: return index + 1 < bytes.count && bytes[index + 1] == 47
        default: return false
        }
    }

    private mutating func endEntry(_ closing: UInt8) throws {
        skipSpacesAndComments()
        if position == bytes.count { throw failure("Expected '\(Character(Unicode.Scalar(closing)))'.") }
        let byte = bytes[position]
        if byte == 44 || byte == 13 || byte == 10 || byte == closing { return }
        throw failure("Expected a comma, a line break or '\(Character(Unicode.Scalar(closing)))'.")
    }

    private mutating func skipSeparators() {
        skipTrivia()
        while consume(44) { skipTrivia() }
    }

    mutating func skipSpaces() {
        while position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) { position += 1 }
    }

    mutating func skipSpacesAndComments() {
        skipSpaces()
        if atComment { skipLine() }
    }

    mutating func skipLine() {
        while position < bytes.count && bytes[position] != 13 && bytes[position] != 10 { position += 1 }
    }

    mutating func skipTrivia() {
        while position < bytes.count {
            let byte = bytes[position]
            if byte == 32 || byte == 9 || byte == 13 || byte == 10 {
                position += 1
            } else if atComment {
                skipLine()
            } else {
                return
            }
        }
    }

    var atComment: Bool { position + 1 < bytes.count && bytes[position] == 47 && bytes[position + 1] == 47 }

    mutating func consume(_ byte: UInt8) -> Bool {
        guard position < bytes.count && bytes[position] == byte else { return false }
        position += 1
        return true
    }

    mutating func expect(_ byte: UInt8) throws {
        if !consume(byte) { throw failure("Expected '\(Character(Unicode.Scalar(byte)))'.") }
    }

    func atWord(_ written: String) -> Bool {
        var end = position
        for byte in written.utf8 {
            if end >= bytes.count || bytes[end] != byte { return false }
            end += 1
        }
        return end == bytes.count || !GesNames.alnum(bytes[end])
    }

    mutating func expectWord(_ written: String) throws {
        if !atWord(written) { throw failure("Expected '\(written)'.") }
        position += written.utf8.count
    }

    mutating func word() -> String {
        let start = position
        while position < bytes.count && GesNames.alnum(bytes[position]) { position += 1 }
        return String(decoding: bytes[start..<position], as: UTF8.self)
    }

    private mutating func typeName() throws -> String {
        skipSpaces()
        try expect(58)
        return try name(GesNames.type, "type name")
    }

    mutating func name(_ valid: (String) -> Bool, _ description: String) throws -> String {
        let start = position
        var written = word()
        if position > start && GesNames.upper(bytes[start]) {
            let end = GesNames.upperNameEnd(bytes, position)
            if end != position {
                position = end
                written = String(decoding: bytes[start..<end], as: UTF8.self)
            }
        }
        if !valid(written) { throw Failure(offset: start, message: "Expected a \(description).") }
        if nameEnd < 0 { (declaredName, nameEnd) = (written, position) }
        return written
    }

    func failure(_ message: String) -> Failure { Failure(offset: position, message: message) }
}

/// Reads schema literals exactly, with the number grammar and spelling table of GES literals.
@_spi(Syntax) public enum GesSchemaLiterals {
    @_spi(Syntax) public struct Literal: Sendable {
        @_spi(Syntax) public let value: GesSchemaDecimal
        @_spi(Syntax) public let unit: GesQuantityUnit
        @_spi(Syntax) public let isPercent: Bool
    }

    /// Reads a complete literal such as `5km`, `10%` or `0xff`.
    @_spi(Syntax) public static func read(_ text: String) -> Literal? { read(Array(text.utf8), 0, text.utf8.count) }

    // A literal has no surrounding spaces and no digit grouping. NaN, Infinity, an exponent beyond four digits and digits
    // too exact for Int64 are no exact schema value; a hexadecimal literal is an integer.
    static func read(_ bytes: [UInt8], _ start: Int, _ end: Int) -> Literal? {
        if start == end || bytes[start] == 32 || bytes[start] == 9 || bytes[end - 1] == 32 || bytes[end - 1] == 9 { return nil }
        return bytes.withUnsafeBufferPointer { buffer -> Literal? in
            let text = UnsafeBufferPointer(rebasing: buffer[start..<end])
            let token = GesNumberLiteral.scan(text, allowGrouping: false)
            guard token.exponent <= maximumExponent, token.exponent >= -maximumExponent, let (significand, exponent) = GesNumberLiteral.exact(text, token) else { return nil }
            return Literal(value: GesSchemaDecimal(significand, exponent), unit: token.unit, isPercent: token.percent)
        }
    }

    private static let maximumExponent: Int64 = 9999
}
