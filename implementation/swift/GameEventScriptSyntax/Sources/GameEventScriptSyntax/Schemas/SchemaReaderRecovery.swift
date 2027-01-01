// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

// How reading goes on after a syntax error (specs/Schemas.md#reading-on-after-a-syntax-error): with the next entry of the list the error is in,
// else with the next line that begins like a declaration. Nothing here runs before reading has failed, so no valid source is read differently.
extension GesSchemaSourceReader {
    /// What an entry of a list begins with.
    enum EntryKind {
        /// A field, `let` or `with :Name` of a schema or extend block.
        case field
        /// `name:` or `_ name:` of a message or message set.
        case argument
        /// The name of a message in a message set.
        case member
        /// The name of a taken field of a projection.
        case taken
        /// `client`, `server`, `party` or `trim` of a network.
        case route
        /// `as` or `attached` of an owns block.
        case ownsLine
        /// `function` or `predicate` of an extension.
        case function
        /// A field or `constructor (` of an external type.
        case external
        /// An import of a set of imports.
        case `import`
    }

    struct Finding {
        let offset: Int
        let end: Int
        let code: String
        let message: String
    }

    mutating func report(_ offset: Int, _ code: String, _ message: String) { report(offset, end: GesSchemaPlaces.tokenEnd(bytes, offset), code, message) }

    private mutating func report(_ offset: Int, end: Int, _ code: String, _ message: String) {
        // A finding mostly stands behind all others; the few that name the start of what they judge go a short way back.
        var index = findings.count
        while index > 0 && (findings[index - 1].offset > offset || findings[index - 1].offset == offset && code.utf8.lexicographicallyPrecedes(findings[index - 1].code.utf8)) { index -= 1 }
        if index > 0 && findings[index - 1].offset == offset && findings[index - 1].code == code { return }
        findings.insert(Finding(offset: offset, end: end, code: code, message: message), at: index)
    }

    /// The findings with their places, found in one walk through the text.
    func diagnostics() -> [GesSchemaDiagnostic] {
        var place = GesDocumentLines.start(bytes)
        return findings.map { finding in
            GesDocumentLines.walk(bytes, to: finding.offset, &place)
            var end = place
            GesDocumentLines.walk(bytes, to: finding.end, &end)
            return GesSchemaDiagnostic(code: finding.code, offset: finding.offset, end: finding.end, place: (place.line, place.column), endPlace: (end.line, end.column), message: finding.message)
        }
    }

    private func failure(_ error: any Error) -> Failure { error as? Failure ?? failure("Invalid schema source.") }

    /// Notes why the entry that begins at `start` was not read, and goes to the next entry of its list or to the closing bracket. False when a
    /// declaration or the end of the text comes first and ends the list, where the reader then stands.
    mutating func nextEntry(_ error: any Error, from start: Int, closing: UInt8, _ kind: EntryKind) -> Bool {
        if entryBefore >= 0 && kind != .ownsLine && mayGoOn(start, closing, kind) { skipped.append(entryBefore..<start) }
        let isFound = findEntry(error, from: start, closing: closing, kind)
        skipped.append(start..<position)
        return isFound
    }

    /// Whether what stands at `start` may belong to the entry in front of it: a line that begins like no entry, a sign behind a comma, or what
    /// stands in parentheses that it has not opened.
    private mutating func mayGoOn(_ start: Int, _ closing: UInt8, _ kind: EntryKind) -> Bool {
        if !isEntry(start, kind) && (atLineStart(start) || start < bytes.count && !GesNames.lower(bytes[start]) && !GesNames.upper(bytes[start])) { return true }
        return closing == 125 && !atLineStart(start) && isInside(start)
    }

    /// Where the next entry of a list begins, which is here.
    mutating func nextStart() -> Int {
        entryBefore = entry
        entry = position
        return position
    }

    private mutating func findEntry(_ error: any Error, from start: Int, closing: UInt8, _ kind: EntryKind) -> Bool {
        typeNesting = 0
        if atLineStart(start) && isDeclaration(start) {
            // The bracket in front of this declaration is missing.
            report(start, Code.syntax, "Expected '\(Character(Unicode.Scalar(closing)))'.")
            position = start
            hasEnded = true
            return false
        }
        let failure = failure(error)
        report(failure.offset, failure.code, failure.message)
        let resume = failure.resume ?? failure.offset
        // How many parentheses and brackets were open before each open brace.
        var braces: [Int] = []
        var open = 0
        var isLine = false
        var isComma = false
        var index = start
        while index < bytes.count {
            let byte = bytes[index]
            if byte == 32 || byte == 9 {
                index += 1
                continue
            }
            if byte == 13 || byte == 10 {
                isLine = true
                index += 1
                continue
            }
            if byte == 47 && index + 1 < bytes.count && bytes[index + 1] == 47 {
                index = lineEnd(index)
                continue
            }
            if isLine && isDeclaration(index) {
                position = index
                hasEnded = true
                return false
            }
            if (isLine || isComma && (closing == 41 || !isInside(index))) && index >= resume && open == 0 && braces.isEmpty && isEntry(index, kind) {
                position = index
                return true
            }
            isLine = false
            isComma = false
            switch byte {
            case 34, 39:
                index = GesSchemaPlaces.textEnd(bytes, index)
                continue
            case 44:
                isComma = true
            case 40, 91:
                open += 1
            case 123:
                braces.append(open)
                open = 0
            case 125 where !braces.isEmpty:
                // It closes everything that was opened behind its brace.
                open = braces.removeLast()
            case 41, 93:
                if open > 0 {
                    open -= 1
                } else if byte == closing && braces.isEmpty {
                    position = index
                    return true
                }
            default:
                if byte == closing && braces.isEmpty && !(byte == 125 && isSurplus(index, failure.offset)) {
                    position = index
                    return true
                }
            }
            index += 1
        }
        position = bytes.count
        hasEnded = true
        return false
    }

    /// Whether what follows a comma at `index` stands in parentheses or brackets whose opening one is missing, because one of them closes on the
    /// same line without being opened: then `y:` is no field but a part of `:Point(x: 0m, y: 0m)`.
    private mutating func isInside(_ index: Int) -> Bool {
        // One look serves every entry up to the place where it ended.
        if index < line.start || index > line.end {
            var open = 0
            var end = index
            scan: while end < bytes.count {
                switch bytes[end] {
                case 13, 10: break scan
                case 40, 91: open += 1
                case 41, 93:
                    open -= 1
                    if open < 0 { break scan }
                case 47 where end + 1 < bytes.count && bytes[end + 1] == 47: end = lineEnd(end) - 1
                case 34, 39: end = GesSchemaPlaces.textEnd(bytes, end) - 1
                default: break
                }
                end += 1
            }
            line = (index, end)
        }
        return line.end < bytes.count && (bytes[line.end] == 41 || bytes[line.end] == 93)
    }

    /// Whether the brace at `index` is one too many: reading failed at it or right in front of it, and what follows a closing one
    /// on its line is a comma, another one or a declaration.
    private mutating func isSurplus(_ index: Int, _ failed: Int) -> Bool {
        for before in min(failed, index)..<index where bytes[before] == 32 || bytes[before] == 9 || bytes[before] == 13 || bytes[before] == 10 { return false }
        var next = index + 1
        while next < bytes.count && (bytes[next] == 32 || bytes[next] == 9) { next += 1 }
        return next < bytes.count && ![13, 10, 44, 125, 47].contains(bytes[next]) && !isDeclaration(next)
    }

    /// Notes why the declaration that begins at `start` was not read, and goes to the next line that begins like one.
    mutating func nextDeclaration(_ error: any Error, from start: Int) {
        typeNesting = 0
        inInterface = false
        let failure = failure(error)
        report(failure.offset, end: failure.offset == start && nameEnd >= 0 ? nameEnd : GesSchemaPlaces.tokenEnd(bytes, failure.offset), failure.code, failure.message)
        var index = failure.offset > start && atLineStart(failure.offset) ? failure.offset : lineEnd(max(failure.offset, start))
        while index < bytes.count {
            while index < bytes.count && (bytes[index] == 32 || bytes[index] == 9 || bytes[index] == 13 || bytes[index] == 10) { index += 1 }
            if isDeclaration(index) { break }
            index = lineEnd(index)
        }
        position = index
    }

    /// What is known of a declaration that was not read: its kind and name, if its head got so far, and its text.
    mutating func broken(_ start: Int) -> GesSchemaDeclarationSyntax {
        var result = GesSchemaDeclarationSyntax()
        result.kind = Self.kind(of: keyword)
        // `schema :Name with` has lost its `extend`, and declares nothing.
        if result.kind == .schema && nameEnd >= 0 && isWord("with", at: nameEnd) { result.kind = .extend }
        result.name = declaredName
        result.nameEnd = nameEnd
        result.offset = start
        result.isShared = isSharedDeclaration
        result.isBroken = true
        result.skipped = [start..<position]
        return result
    }

    private static func kind(of keyword: String) -> GesSchemaDeclarationKind {
        switch keyword {
        case "constant": .constant
        case "parameter": .parameter
        case "schema": .schema
        case "message": .message
        case "messages": .messages
        case "tags": .tagSet
        case "type": .union
        case "network": .network
        case "handle": .handle
        case "projection": .projection
        case "extension": .extension
        case "external": .external
        case "extend": .extend
        case "imports": .imports
        default: .none
        }
    }

    /// Whether text at `start` that is no declaration may belong to the declaration in front of it, as behind a bracket too many. What follows a
    /// constant or parameter on a line of its own is rather a declaration with a misspelled keyword.
    mutating func mayContinue(_ declaration: GesSchemaDeclarationSyntax, _ start: Int) -> Bool {
        !isDeclaration(start) && (declaration.kind != .constant && declaration.kind != .parameter || !GesNames.lower(bytes[start]) || !atLineStart(start))
    }

    private func lineEnd(_ start: Int) -> Int {
        var index = start
        while index < bytes.count && bytes[index] != 13 && bytes[index] != 10 { index += 1 }
        return index
    }

    /// Whether only spaces stand between the start of a line and `offset`.
    func atLineStart(_ offset: Int) -> Bool {
        var index = offset
        while index > 0 && (bytes[index - 1] == 32 || bytes[index - 1] == 9) { index -= 1 }
        return index <= GesDocumentLines.start(bytes).index || bytes[index - 1] == 13 || bytes[index - 1] == 10
    }

    /// Whether what stands at `index` begins an entry of such a list.
    mutating func isEntry(_ index: Int, _ kind: EntryKind) -> Bool {
        let start = position
        position = index
        defer { position = start }
        switch kind {
        case .field: return atLabel() || atWithType() || atLet()
        case .argument: return atLabel() || atUnlabeled()
        case .member: return index < bytes.count && GesNames.upper(bytes[index])
        case .taken: return atTaken()
        case .route: return atWord("client") || atWord("server") || atWord("trim") || skipWord("party") && position < bytes.count && bytes[position] != 46
        case .ownsLine: return atWord("as") || atWord("attached")
        case .function: return atWord("function") || atWord("predicate")
        case .external: return atConstructor || atLabel()
        case .import: return index < bytes.count && (GesNames.lower(bytes[index]) || Self.startsName(bytes[index]))
        }
    }

    /// Whether the word stands at `index`, behind any spaces.
    private mutating func isWord(_ word: String, at index: Int) -> Bool {
        let start = position
        position = index
        defer { position = start }
        skipSpaces()
        return atWord(word)
    }

    // `name:`
    private mutating func atLabel() -> Bool {
        let start = position
        defer { position = start }
        return skipName(upper: false) && colonFollows(0)
    }

    // `name` or `name: path`, and nothing else on the line but another one.
    private mutating func atTaken() -> Bool {
        let start = position
        defer { position = start }
        if !skipName(upper: false) { return false }
        skipSpaces()
        return position == bytes.count || [58, 44, 125, 13, 10, 47].contains(bytes[position])
    }

    // `_ name:`
    private mutating func atUnlabeled() -> Bool {
        if !consume(95) { return false }
        skipSpaces()
        return atLabel()
    }

    // `let name be`
    private mutating func atLet() -> Bool {
        if !skipWord("let") || !skipName(upper: false) { return false }
        skipSpaces()
        return atWord("be")
    }

    // `with :Name`
    private mutating func atWithType() -> Bool { skipWord("with") && consume(58) && skipName(upper: true) }

    /// Whether what stands at `index` begins a declaration: its role words, its keyword and what must follow it. The keyword alone does not
    /// tell, because a field may be named `message` or `type`.
    mutating func isDeclaration(_ index: Int) -> Bool {
        if index >= bytes.count || !GesNames.lower(bytes[index]) { return false }
        let start = position
        position = index
        defer { position = start }
        return atDeclaration()
    }

    private mutating func atDeclaration() -> Bool {
        while true {
            if skipWord("shared") || skipWord("open") || skipWord("abstract") { continue }
            if !skipWord("wire") && !skipWord("model") && !skipWord("packed") { break }
            if !consume(40) { continue }
            skipSpaces()
            while position < bytes.count && GesNames.alnum(bytes[position]) { position += 1 }
            skipSpaces()
            if !consume(41) { return false }
            skipSpaces()
        }
        if skipWord("schema") || skipWord("tags") || skipWord("type") || skipWord("network") || skipWord("external") { return namesType("as") }
        if skipWord("projection") { return namesType("of") }
        if skipWord("extend") { return skipWord("schema") && namesType("with") }
        if skipWord("handle") { return consume(64) && skipName(upper: true) }
        if skipWord("imports") { return skipName(upper: true) }
        if skipWord("parameter") { return atLabel() }
        if skipWord("constant") {
            if !consume(36) || !skipName(upper: false) { return false }
            skipSpaces()
            return atWord("be")
        }
        if skipWord("extension") { return consume(58) && skipName(upper: false) && !colonFollows(0) }
        let isSet = skipWord("messages")
        if !isSet && !skipWord("message") || !skipName(upper: true) { return false }
        skipSpaces()
        return position < bytes.count && bytes[position] == 40 || isSet && atWord("as")
    }

    private mutating func namesType(_ word: String) -> Bool {
        if !consume(58) || !skipName(upper: true) { return false }
        skipSpaces()
        return atWord(word)
    }

    /// Skips the word and the spaces behind it.
    private mutating func skipWord(_ word: String) -> Bool {
        if !atWord(word) { return false }
        position += word.utf8.count
        skipSpaces()
        return true
    }

    /// Skips a name that begins with such a letter.
    private mutating func skipName(upper: Bool) -> Bool {
        if position >= bytes.count || !(upper ? GesNames.upper(bytes[position]) : GesNames.lower(bytes[position])) { return false }
        while position < bytes.count && GesNames.alnum(bytes[position]) { position += 1 }
        if upper { position = GesNames.upperNameEnd(bytes, position) }
        return true
    }
}

/// Finds where a place in a schema source ends.
enum GesSchemaPlaces {
    /// The names and signs of a text without comments, also those in quotes, of which one may be missing, as the words of a script: a name after
    /// `:`, `@` or `$` with its sign.
    static func tokens(_ bytes: [UInt8], _ range: Range<Int>) -> [GesToken] {
        var tokens: [GesToken] = []
        var index = range.lowerBound
        while index < range.upperBound {
            let byte = bytes[index]
            if byte == 47 && index + 1 < bytes.count && bytes[index + 1] == 47 {
                while index < range.upperBound && bytes[index] != 13 && bytes[index] != 10 { index += 1 }
                continue
            }
            let next = tokenEnd(bytes, index)
            if next == index || byte == 34 || byte == 39 {
                index += 1
                continue
            }
            var first = index
            // `_ name` is an argument without a label.
            if byte == 95 { while first < next - 1 && (bytes[first] == 95 || bytes[first] == 32 || bytes[first] == 9) { first += 1 } }
            let name = byte == 58 || byte == 64 || byte == 36 ? index + 1 : first
            let isUpper = name < next && GesNames.upper(bytes[name])
            let kind: GesTokenKind
            if name == next || !letter(bytes[name]) {
                kind = .illegal
            } else {
                switch byte {
                case 58: kind = isUpper ? .typeName : .selector
                case 64: kind = isUpper ? .handleTypeName : .illegal
                case 36: kind = isUpper ? .illegal : .constantReference
                default: kind = isUpper ? .message : .identifier
                }
            }
            let text = String(decoding: bytes[first..<next], as: UTF8.self)
            tokens.append(GesToken(kind: kind, text: text, isWord: false, line: 0, column: 0, endLine: 0, endColumn: 0, fullStart: first, start: first, end: next))
            index = next
        }
        return tokens
    }

    /// The end of the token that starts at `offset`: a name with its `:`, `@`, `$`, `#` or `_`, a number, a quoted text or a symbol. A place
    /// where no token starts, such as a space, the end of a line or of the text, has no length.
    static func tokenEnd(_ bytes: [UInt8], _ offset: Int) -> Int {
        if offset >= bytes.count { return bytes.count }
        let byte = bytes[offset]
        let next = offset + 1 < bytes.count ? bytes[offset + 1] : 0
        switch byte {
        case 32, 9, 13, 10: return offset
        case 47 where next == 47: return offset
        case 95:
            var name = offset + 1
            while name < bytes.count && (bytes[name] == 32 || bytes[name] == 9) { name += 1 }
            return name < bytes.count && letter(bytes[name]) ? nameEnd(bytes, name) : offset + 1
        case 34, 39: return textEnd(bytes, offset)
        case 48...57: return numberEnd(bytes, offset + 1)
        case 45 where (48...57).contains(next): return numberEnd(bytes, offset + 1)
        case 58, 64, 36, 35: return letter(next) ? nameEnd(bytes, offset + 1) : offset + 1
        case 60 where next == 61 || next == 62: return offset + 2
        case 62 where next == 61: return offset + 2
        case 45 where next == 62: return offset + 2
        default:
            if letter(byte) { return nameEnd(bytes, offset) }
            var end = offset + 1
            while end < bytes.count && bytes[end] & 0xC0 == 0x80 { end += 1 }
            return end
        }
    }

    /// The end of a text literal: after its closing quote, where a doubled quote stays inside, or at the end of its line.
    static func textEnd(_ bytes: [UInt8], _ start: Int) -> Int {
        let quote = bytes[start]
        var position = start + 1
        while position < bytes.count && bytes[position] != 13 && bytes[position] != 10 {
            position += 1
            if bytes[position - 1] != quote { continue }
            if position < bytes.count && bytes[position] == quote {
                position += 1
            } else {
                return position
            }
        }
        return position
    }

    private static func letter(_ byte: UInt8) -> Bool { GesNames.lower(byte) || GesNames.upper(byte) }

    private static func nameEnd(_ bytes: [UInt8], _ start: Int) -> Int {
        var end = start
        while end < bytes.count && GesNames.alnum(bytes[end]) { end += 1 }
        return GesNames.upper(bytes[start]) ? GesNames.upperNameEnd(bytes, end) : end
    }

    private static func numberEnd(_ bytes: [UInt8], _ start: Int) -> Int {
        var end = start
        while end < bytes.count
            && (GesNames.alnum(bytes[end]) || bytes[end] == 95 || bytes[end] == 37 || bytes[end] == 46 && end + 1 < bytes.count && (48...57).contains(bytes[end + 1]))
        { end += 1 }
        return end
    }
}
