// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The tokens of schemas and documents. Their readers keep none, so the formatter reads the text beside them, which judge it and say where
// entries start.
extension GesLayoutSource {
    // Schemas.

    mutating func readSchema() {
        let schema = GesSchemaSourceReader.read(text)
        errors = schema.errors.map { GesFormatError(code: $0.code, message: $0.message, start: $0.offset, end: $0.end) }
        if !errors.isEmpty { return }
        var offsets: [Int] = schema.module.isEmpty ? [] : [schema.moduleOffset]
        for declaration in schema.declarations { Self.addItems(declaration, &offsets) }
        offsets.sort()
        let items = Set(offsets)
        // Where a declaration starts that may have words before its offset, such as its role.
        var depth = 0
        var position = skipTrivia(GesTextBytes.start(bytes))
        while position < bytes.count {
            let start = position
            let kind = schemaToken(&position)
            var flags: GesLayoutFlags = []
            if items.contains(start) || breaks > 0 && startsNetworkLine(start) || depth == 0 && kind == .word && (breaks > 0 || tokens.isEmpty) && startsDeclaration(start, offsets) { flags.insert(.item) }
            if kind.opens {
                depth += 1
                if kind == .openBrace || !isFixedBracket(isDocument: false) { flags.insert(.breaks) }
            } else if kind.closes {
                depth -= 1
            } else if kind == .joint {
                // An entry goes on behind a line break only with these two.
                if bytes[start] == 124 { flags.insert(.breaks) } else if word(start, position) == "otherwise" { flags.formUnion([.breaks, .arm]) }
            }
            if flags.contains(.item) { shape.append(Part(kind: .item, start: tokens.count, count: 0)) }
            add(kind, start, position, flags)
            position = skipTrivia(position)
        }
    }

    private static func addItems(_ declaration: GesSchemaDeclarationSyntax, _ items: inout [Int]) {
        items.append(declaration.offset)
        for field in declaration.fields { add(field, &items) }
        for field in declaration.computed { add(field, &items) }
        items += declaration.lets.map(\.offset)
        items += declaration.withs.map(\.offset)
        for member in declaration.extensionMembers {
            items.append(member.offset)
            for argument in member.arguments { add(argument, &items) }
        }
        for constructor in declaration.constructors {
            items.append(constructor.offset)
            for argument in constructor.arguments { add(argument, &items) }
        }
        items += declaration.importEntries.map(\.offset)
        items += declaration.parties.map(\.offset)
        items += declaration.taken.map(\.offset)
        for route in declaration.routes {
            items.append(route.offset)
            if route.block { items += route.lines.map(\.offset) }
        }
        for type in declaration.union { add(type, &items) }
    }

    private static func add(_ field: GesSchemaFieldSyntax, _ items: inout [Int]) {
        items.append(field.offset)
        for type in field.alternatives { add(type, &items) }
    }

    private static func add(_ type: GesSchemaTypeSyntax, _ items: inout [Int]) {
        items += (type.axes ?? []).map(\.offset)
        for element in type.element ?? [] { add(element, &items) }
    }

    // Whether the offset of a declaration stands on the line that starts here.
    private func startsDeclaration(_ start: Int, _ offsets: [Int]) -> Bool {
        var (low, high) = (0, offsets.count)
        while low < high {
            let middle = (low + high) / 2
            if offsets[middle] < start { low = middle + 1 } else { high = middle }
        }
        return low < offsets.count && offsets[low] <= GesTextBytes.lineEnd(bytes, start)
    }

    // Whether a line `party name: :Type` or `trim text from client` of a network starts here, whose words have no offset of their own. In an
    // expression a dot follows `party`.
    private func startsNetworkLine(_ start: Int) -> Bool {
        for word in ["party", "trim"] where bytes[start...].starts(with: word.utf8) {
            let end = start + word.utf8.count
            return end < bytes.count && GesTextBytes.isInlineSpace(bytes[end])
        }
        return false
    }

    // Whether the bracket behind the last word takes no line break, as in `wire(world)` of a schema and the types a document holds as values.
    private func isFixedBracket(isDocument: Bool) -> Bool {
        guard let last = tokens.last, last.kind == .word, !hasSpace, last.end - last.start <= 9 else { return false }
        switch word(last.start, last.end) {
        case "wire", "model", "packed", "hash": return true
        case ":List", ":Type", ":Quantity": return isDocument
        default: return false
        }
    }

    private func word(_ start: Int, _ end: Int) -> String { String(decoding: bytes[start..<end], as: UTF8.self) }

    private func byte(_ position: Int) -> UInt8 { position < bytes.count ? bytes[position] : 0 }

    private func isLetter(_ byte: UInt8) -> Bool { GesNames.lower(byte) || GesNames.upper(byte) }

    private func isNamePart(_ byte: UInt8) -> Bool { GesNames.alnum(byte) || byte == 95 }

    private mutating func schemaToken(_ position: inout Int) -> GesLayoutKind {
        let start = position
        let first = bytes[position]
        let next = byte(position + 1)
        if let punctuation = Self.punctuation(first), first != 58 || isLabelEnd(start) && !GesNames.upper(next) && !endsWith("extension") || !isLetter(next) {
            position += 1
            return punctuation
        }
        switch first {
        case 34, 39:  // " '
            position = textEnd(position, isInLine: true)
            return .word
        case 96:  // `
            position += 1
            while position < bytes.count && bytes[position] != 96 { position += 1 }
            position += 1
            return .word
        case 48...57:
            position = numberEnd(position)
            return .word
        case 45 where next != 62:  // - but not ->
            position += 1
            // Behind a name with a space on its left side only it may be either, and stays as it is.
            let isApart = hasSpace && position < bytes.count && !GesTextBytes.isSpace(bytes[position]) && !GesTextBytes.isComment(bytes, position)
            return endsOperand() && !(isApart && GesNames.lower(bytes[tokens[tokens.count - 1].start])) ? .operator : .prefix
        case 126:  // ~
            position += 1
            return .suffix
        case 0xC2 where next == 0xB2 || next == 0xB3:  // ² ³
            position += 2
            return .suffix
        case 124:  // |
            position += 1
            return .joint
        case 46:  // .
            position += 1
            return .dot
        case 43, 42, 47, 94, 61, 60, 62, 45:  // + * / ^ = < > ->
            let isPair = first == 60 && (next == 61 || next == 62) || first == 62 && next == 61 || first == 61 && next == 62 || first == 45
            position += isPair ? 2 : 1
            return .operator
        case 0xE2 where next == 0x86 && byte(position + 2) == 0x92:  // →
            position += 3
            return .operator
        case 58, 64, 35, 36: position += 1  // : @ # $
        default: break
        }
        while position < bytes.count && isNamePart(bytes[position]) { position += 1 }
        if position == start { position = GesTextBytes.scalarEnd(bytes, position) }
        if first == 64 && byte(position) == 126 { position += 1 }
        if first == 58 {
            switch word(start, position) {
            case ":Quantity", ":Point", ":Vector", ":Box", ":Poly", ":Disc": position = unitEnd(position)
            default: break
            }
            return .word
        }
        switch word(start, position) {
        case "when", "otherwise", "or": return .joint
        case "and": return continuesRange() ? .keyword : .joint
        case "as", "not", "where", "by", "unless", "default": return .keyword
        default: return .word
        }
    }

    // Whether the last token ends an operand, so that a minus behind it subtracts. It is a sign behind the words of a type and of a function.
    private func endsOperand() -> Bool {
        guard let last = tokens.last else { return false }
        if last.kind == .close || last.kind == .suffix { return true }
        if last.kind != .word { return false }
        switch word(last.start, last.end) {
        case "between", "step", "max", "be", "of", "div", "mod", "rem", "sqrt", "cbrt", "√", "∛", "sin", "cos", "tan", "asin", "acos", "atan", "exp", "ln", "floor", "ceil", "truncate", "even", "up", "down", "rad", "deg":
            return false
        default: return true
        }
    }

    // Whether an `and` belongs to `between a and b` or `min of a and b` before it, inside the same brackets.
    private func continuesRange() -> Bool {
        var depth = 0
        for token in tokens.reversed() {
            if token.kind.closes {
                depth += 1
            } else if token.kind.opens {
                depth -= 1
                if depth < 0 { return false }
            }
            if depth != 0 { continue }
            if token.kind == .joint || token.kind == .comma || token.kind == .colon { return false }
            if token.kind == .word && (token.end - token.start == 7 || token.end - token.start == 2) {
                let word = word(token.start, token.end)
                if word == "between" || word == "of" { return true }
            }
            if token.flags.contains(.item) { return false }
        }
        return false
    }

    // The end of a unit in parentheses behind a type, which is one word with it: `:Quantity(kJ/(kg·K))`.
    private func unitEnd(_ position: Int) -> Int {
        if byte(position) != 40 { return position }
        var depth = 0
        for index in position..<bytes.count {
            switch bytes[index] {
            case 58, 44, 13, 10, 34, 39: return position
            case 40: depth += 1
            case 41:
                depth -= 1
                if depth == 0 { return index + 1 }
            default: break
            }
        }
        return position
    }

    private func numberEnd(_ start: Int) -> Int {
        var position = start
        while GesNames.digit(byte(position)) || byte(position) == 95 { position += 1 }
        if byte(position) == 46 && GesNames.digit(byte(position + 1)) {
            position += 1
            while GesNames.digit(byte(position)) || byte(position) == 95 { position += 1 }
        }
        if byte(position) == 101 || byte(position) == 69 {
            let digits = position + (byte(position + 1) == 43 || byte(position + 1) == 45 ? 2 : 1)
            if GesNames.digit(byte(digits)) {
                position = digits
                while GesNames.digit(byte(position)) { position += 1 }
            }
        }
        for suffix in GesQuantityUnit.suffixes where bytes[position...].starts(with: suffix.utf8) { return position + suffix.utf8.count }
        while isNamePart(byte(position)) || byte(position) == 37 { position += 1 }
        return position
    }

    // Documents.

    mutating func readDocument() {
        let store = GesDocumentReader.readStoreAll(text, maximumInputScalars: .max, maximumItems: .max)
        // A document that names its schema may hold bare names and blocks.
        let names = !store.isStore && GesDocumentReader.readHeader(text) != .none
        let document = store.isStore ? nil : GesDocumentReader.readAll(text, references: true, names: names, maximumInputScalars: .max, maximumItems: .max)
        errors = (document?.diagnostics ?? store.diagnostics).map {
            GesFormatError(code: $0.code, message: GesDocumentDiagnostic.explain($0.code, limitName: $0.limitName, limitValue: $0.limitValue), start: $0.start, end: $0.end)
        }
        if !errors.isEmpty { return }
        let heads = Set(document?.blockHeads ?? store.blockHeads)
        var position = skipTrivia(GesTextBytes.start(bytes))
        while position < bytes.count {
            let start = position
            let kind = documentToken(&position)
            var flags: GesLayoutFlags = heads.contains(start) ? .head : kind.opens && !isFixedBracket(isDocument: true) ? .breaks : kind == .comma ? .parts : []
            if breaks > 0 && lastKind(before: tokens.count) != .comma { flags.insert(.item) }
            add(kind, start, position, flags)
            position = skipTrivia(position)
        }
        markEntries()
        var next = 0
        if let root = document?.root { addShape(root, at: 0, &next) }
        for item in store.items {
            shape.append(Part(kind: .store(item.kind), start: token(at: item.keyOffset, &next), count: 0))
            if let value = item.value { addShape(value, at: item.valueOffset, &next) }
        }
    }

    // Behind a comma an entry starts unless a name and its colon follow, which may go on with a block.
    private mutating func markEntries() {
        for index in tokens.indices.dropFirst() where tokens[index].kind != .comment && lastKind(before: index) == .comma {
            if index + 1 < tokens.count && tokens[index].kind == .word && tokens[index + 1].kind == .colon { continue }
            tokens[index].flags.insert(.item)
        }
    }

    // The kind of the last token before one that is no comment; a comma where none stands before it.
    private func lastKind(before index: Int) -> GesLayoutKind { tokens[..<index].last { $0.kind != .comment }?.kind ?? .comma }

    private mutating func addShape(_ node: GesDocumentNode, at offset: Int, _ next: inout Int) {
        func part(_ kind: Int, _ count: Int = 0) { shape.append(Part(kind: .value(kind), start: token(at: offset, &next), count: count)) }

        switch node {
        case .text: part(0)
        case .boolean: part(1)
        case .nothing: part(2)
        case .tag: part(3)
        case .number: part(4)
        case .list(let items, let offsets):
            part(5, items.count)
            for (item, offset) in zip(items, offsets) { addShape(item, at: offset, &next) }
        case .map(_, let values, _, let offsets, _):
            part(6, values.count)
            for (value, offset) in zip(values, offsets) { addShape(value, at: offset, &next) }
        case .handle: part(7)
        case .reference: part(8)
        case .dice: part(9)
        case .bytes: part(10)
        case .spatial: part(11)
        case .form(_, _, let arguments, _, let offsets):
            part(12, arguments.count)
            for (argument, offset) in zip(arguments, offsets) { addShape(argument, at: offset, &next) }
        case .message(_, _, let arguments, _): part(13, arguments.count)
        case .handler: part(14)
        case .typeValue: part(15)
        case .handlerSet(let handlers): part(16, handlers.count)
        case .name: part(17)
        case .block(let block):
            part(18, block.values.count)
            if let positional = block.positional { addShape(positional, at: block.positionalOffset, &next) }
            for (value, offset) in zip(block.values, block.valueOffsets) { addShape(value, at: offset, &next) }
            if let body = block.body { addShape(body, at: block.open, &next) }
        case .error: part(19)
        }
    }

    // The number of the token at an offset, which is rarely before that of the last one asked for.
    private func token(at offset: Int, _ next: inout Int) -> Int {
        if next >= tokens.count || tokens[next].start > offset { next = 0 }
        while next < tokens.count && tokens[next].end <= offset { next += 1 }
        return next
    }

    private func documentToken(_ position: inout Int) -> GesLayoutKind {
        let start = position
        let first = bytes[position]
        if let punctuation = Self.punctuation(first), first != 58 || isLabelEnd(start) || !isLetter(byte(position + 1)) {
            position += 1
            return punctuation
        }
        if first == 34 || first == 39 {
            position = textEnd(position, isInLine: false)
            return .word
        }
        if first == 64, let handle = GesHandleLiteral.read(bytes, start, allowPin: true, braces: true) {
            position = handle.end
            return .word
        }
        // Everything else ends at a space, a bracket, a comma, a quote, a comment or the colon of a label; one between digits belongs to a time.
        position += 1
        while position < bytes.count {
            let other = bytes[position]
            if GesTextBytes.isSpace(other) || other == 34 || other == 39 || GesTextBytes.isComment(bytes, position) { break }
            if Self.punctuation(other) != nil && (other != 58 || !GesNames.digit(first) && first != 45 || !GesNames.digit(byte(position + 1))) { break }
            position += 1
        }
        return .word
    }

    // What both have in common.

    private mutating func skipTrivia(_ start: Int) -> Int {
        var position = start
        while position < bytes.count {
            if GesTextBytes.isSpace(bytes[position]) { position += 1 } else if GesTextBytes.isComment(bytes, position) { position = GesTextBytes.lineEnd(bytes, position) } else { break }
        }
        addTrivia(start, position)
        return position
    }

    private static func punctuation(_ byte: UInt8) -> GesLayoutKind? {
        switch byte {
        case 40, 91: return .open
        case 41, 93: return .close
        case 123: return .openBrace
        case 125: return .closeBrace
        case 44: return .comma
        case 58: return .colon
        default: return nil
        }
    }

    // The end of a quoted text, in which a doubled quote stands for itself; that of its line where it may not go on.
    private func textEnd(_ start: Int, isInLine: Bool) -> Int {
        var position = start + 1
        while position < bytes.count && !(isInLine && GesTextBytes.isLineBreak(bytes[position])) {
            position += 1
            if bytes[position - 1] != bytes[start] { continue }
            if byte(position) != bytes[start] { return position }
            position += 1
        }
        return position
    }

    private func endsWith(_ word: String) -> Bool { tokens.last.map { bytes[$0.start..<$0.end].elementsEqual(word.utf8) } ?? false }

    // Whether a colon stands directly behind a name or text, whose label it then ends.
    private func isLabelEnd(_ start: Int) -> Bool {
        guard let last = tokens.last, last.end == start, last.kind == .word || last.kind == .keyword || last.kind == .joint else { return false }
        return bytes[last.start] != 58 && bytes[last.start] != 35 && bytes[last.start] != 36
    }
}
