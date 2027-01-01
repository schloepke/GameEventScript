// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Builds the semantic module of one source from its lossless syntax tree. Each node's tokens are read in the order the
// parser consumed them; a semantic node ranges over the tokens of its syntax, except where noted.
@_spi(Syntax) public final class GesSyntaxBinder {
    // The tree does not have the form the binder expects at this token.
    struct Mismatch: Error {
        let token: Int
    }

    // Reads the elements of one node: its own tokens and its children, in source order.
    struct Cursor {
        let tokens: [GesToken]
        let children: [GesSyntaxNode]
        let end: Int
        var position: Int
        var child = 0
        var previousIndex: Int

        init(_ tokens: [GesToken], _ node: GesSyntaxNode) {
            self.tokens = tokens
            children = node.children
            end = node.endToken
            position = node.firstToken
            previousIndex = node.firstToken - 1
        }

        // The token at the cursor, also where a child starts; past the node's end it is the next token of the source.
        var current: GesToken { tokens[min(position, tokens.count - 1)] }

        // The last token consumed, as the parser's previous token.
        var previous: GesToken { tokens[max(previousIndex, 0)] }

        // The indices of `current` and `previous`, which recursive binding passes instead of token copies.
        var currentIndex: Int { min(position, tokens.count - 1) }

        var previousToken: Int { max(previousIndex, 0) }

        var atEnd: Bool { position >= end }

        var node: GesSyntaxNode? { child < children.count && children[child].firstToken == position ? children[child] : nil }

        func isNode(_ kind: GesSyntaxNodeKind) -> Bool { node?.kind == kind }

        // Whether the cursor is at a token of this node itself rather than at a child.
        var isOwnToken: Bool { position < end && node == nil }

        func `is`(_ kind: GesTokenKind) -> Bool { isOwnToken && tokens[position].kind == kind }

        func isWord(_ word: String) -> Bool { isOwnToken && tokens[position].isIdentifier(word) }

        // The own token `offset` significant tokens ahead; endOfFile where a child or the node's end comes first.
        func peekSignificant(_ offset: Int) -> GesToken {
            let limit = min(end, child < children.count ? children[child].firstToken : Int.max)
            var seen = 0
            var index = position
            while index < limit {
                if tokens[index].kind != .newLine {
                    if seen == offset { return tokens[index] }
                    seen += 1
                }
                index += 1
            }
            return tokens[tokens.count - 1]
        }

        @discardableResult mutating func advance() throws -> GesToken {
            guard isOwnToken else { throw Mismatch(token: position) }
            previousIndex = position
            position += 1
            return tokens[previousIndex]
        }

        mutating func takeNode() throws -> GesSyntaxNode {
            guard let node else { throw Mismatch(token: position) }
            child += 1
            if node.endToken > node.firstToken {
                position = node.endToken
                previousIndex = node.endToken - 1
            }
            return node
        }

        mutating func takeNode(_ kind: GesSyntaxNodeKind) throws -> GesSyntaxNode {
            guard isNode(kind) else { throw Mismatch(token: position) }
            return try takeNode()
        }

        @discardableResult mutating func expect(_ kind: GesTokenKind) throws -> GesToken {
            guard self.is(kind) else { throw Mismatch(token: position) }
            return try advance()
        }

        mutating func match(_ kind: GesTokenKind) throws -> Bool {
            guard self.is(kind) else { return false }
            try advance()
            return true
        }

        mutating func matchWord(_ word: String) throws -> Bool {
            guard isWord(word) else { return false }
            try advance()
            return true
        }

        mutating func matchSelector(_ text: String) throws -> Bool {
            guard isOwnToken, tokens[position].kind == .selector, tokens[position].text == text else { return false }
            try advance()
            return true
        }

        mutating func expectWord(_ word: String) throws {
            guard try matchWord(word) else { throw Mismatch(token: position) }
        }

        mutating func identifier() throws -> String {
            guard self.is(.identifier) else { throw Mismatch(token: position) }
            return try advance().text
        }

        // A record field name, which may be one of the keyword-like words of an argument label.
        mutating func fieldName() throws -> String {
            guard self.is(.identifier) || isOwnToken && GesSyntaxParser.labelKeywords.contains(current.kind) else { throw Mismatch(token: position) }
            return try advance().text
        }

        mutating func newlines() throws {
            while self.is(.newLine) { try advance() }
        }

        mutating func separators() throws {
            while self.is(.newLine) || self.is(.semicolon) { try advance() }
        }
    }

    let tree: GesSyntaxTree
    let tokens: [GesToken]
    let source: GesSource
    // What the message checks and the check of extension calls read.
    let notes: GesExchangeNotes?
    var module = ""
    // Whether the blocks of the current declaration may be other ones, because of a syntax error in or beside it.
    var isBroken = false

    static let builtinTypeNames: Set<String> = [
        "Nothing", "Number", "Boolean", "Percentage", "Vector", "Point", "Series", "Tag", "Text", "List", "Range", "Message", "Handler", "HandlerSet", "Type", "Map", "Dice", "Bytes", "Record", "Instant", "DateTime", "Date", "Time", "YearWeek",
        "YearMonth", "Duration", "Failure",
    ]

    static let mathConstants: [GesTokenKind: Double] = [.mathConstantPi: Double.pi, .mathConstantE: 2.718281828459045, .mathConstantTau: Double.pi * 2, .mathConstantInfinity: Double.infinity]

    static let prefixOperators: Set<GesTokenKind> = [.operatorMinus, .operatorNot, .keywordParse, .empty]

    static let combinedSelectors: Set<String> = [":cartesian", ":lockstep", ":zip", ":union", ":intersect", ":difference"]

    init(tree: GesSyntaxTree, source: GesSource, notes: GesExchangeNotes?) {
        self.tree = tree
        self.notes = notes
        tokens = tree.tokens
        self.source = source
    }

    // Parses one source and adds its syntax errors and the findings of its own rules.
    static func parse(_ source: GesSource, _ findings: GesFindings, unbound: inout [GesSyntaxValidator.Position: Bool]) -> GesSyntaxTree {
        let tree = GesSyntaxParser.parse(source.text)
        findings.hidden.add(tree)
        for diagnostic in tree.diagnostics { findings.add(convert(diagnostic, .parse, source)) }
        for diagnostic in GesSyntaxValidator.validate(tree, unbound: &unbound) { findings.add(convert(diagnostic, .validate, source)) }
        return tree
    }

    static func convert(_ diagnostic: GesSyntaxDiagnostic, _ phase: GesDiagnosticPhase, _ source: GesSource) -> GesDiagnostic {
        let location = GesSourceLocation(
            sourceName: source.name,
            line: diagnostic.line,
            column: diagnostic.column,
            endLine: diagnostic.endLine,
            endColumn: diagnostic.endColumn,
            moduleName: diagnostic.moduleName,
            sourceID: source.id
        )
        let kind: GesDiagnosticSymbolKind =
            switch diagnostic.symbolKind {
            case .unknown: .unknown
            case .type: .type
            case .predicate: .predicate
            case .function: .function
            case .handler: .handler
            case .message: .message
            case .variable: .variable
            case .globalDefinition: .globalDefinition
            }
        return GesDiagnostic(phase: phase, code: diagnostic.code, message: diagnostic.message, symbol: diagnostic.symbol, symbolKind: kind, sourceLocation: location, programName: diagnostic.moduleName)
    }

    // Declarations with a syntax error are left out; a statement with one becomes a node that says nothing. A tree of another form is a
    // defect of the compiler.
    static func bind(_ tree: GesSyntaxTree, _ source: GesSource, notes: GesExchangeNotes, _ findings: GesFindings) -> GesModule {
        let binder = GesSyntaxBinder(tree: tree, source: source, notes: notes)
        do {
            return try binder.bindModule()
        } catch {
            let place = binder.location(tree.tokens[min((error as? Mismatch)?.token ?? 0, tree.tokens.count - 1)])
            findings.add(.init(phase: .compile, code: GesDiagnosticCodes.compileInvariantViolation, message: "The syntax tree has another form here than the compiler expects.", sourceLocation: place, programName: place.moduleName))
            return .init(name: "", definitions: [], constants: [], records: [], location: place)
        }
    }

    func cursor(_ node: GesSyntaxNode) -> Cursor { Cursor(tokens, node) }

    func location(_ start: GesToken, _ end: GesToken? = nil) -> GesSourceLocation {
        let last = end ?? start
        return .init(sourceName: source.name, line: start.line, column: start.column, endLine: last.endLine, endColumn: last.endColumn, moduleName: module, sourceID: source.id)
    }

    func node(_ kind: GesExpression.Kind, _ start: GesToken, _ end: GesToken) -> GesExpression { .init(kind, location(start, end)) }

    // From the token at index `start` to the token at index `end`.
    func location(from start: Int, to end: Int) -> GesSourceLocation { location(tokens[start], tokens[end]) }

    func node(_ kind: GesExpression.Kind, from start: Int, to end: Int) -> GesExpression { .init(kind, location(from: start, to: end)) }

    // A node without a source range, as the parser's unranged nodes.
    func unranged(_ kind: GesExpression.Kind, _ start: GesToken, _ end: GesToken) -> GesExpression { .init(kind, location(start, end).withoutRange) }

    // A node with exactly the range of `node`, such as a member access with the range of its target.
    func ranged(_ kind: GesExpression.Kind, _ node: GesExpression) -> GesExpression { .init(kind, node.location) }

    // From the start of `first` to the end of `last`, or to `previous` without `last`.
    func combined(_ kind: GesExpression.Kind, _ first: GesExpression, _ last: GesExpression?, _ previous: GesToken) -> GesExpression {
        let a = first.location
        let b = last?.location ?? location(previous)
        // Without the range of either side, the whole has none.
        if a.line == nil || b.endLine == nil { return .init(kind, a.withoutRange) }
        let range = GesSourceLocation(sourceName: a.sourceName, line: a.line, column: a.column, endLine: b.endLine, endColumn: b.endColumn, moduleName: module, sourceID: source.id)
        return .init(kind, range)
    }

    func bindModule() throws -> GesModule {
        var c = cursor(tree.root)
        try c.separators()
        let start = c.current
        var definitions: [GesDefinition] = []
        var constants: [(name: String, value: GesExpression, location: GesSourceLocation)] = []
        var records: [GesRecord] = []
        var handleDefinitions: [GesHandleDefinition] = []
        var index = 0
        while let declaration = c.node {
            _ = try c.takeNode()
            isBroken = GesBrokenDeclaration(tree, at: index) != nil
            index += 1
            switch declaration.kind {
            case .constantDefinition: constants.append(try bindConstant(declaration))
            case .recordDefinition: records.append(try bindRecord(declaration))
            case .handleDefinition: handleDefinitions.append(try bindHandleDefinition(declaration))
            case .predicateDefinition, .functionDefinition: definitions.append(try bindRoutine(declaration))
            case .eventHandler: definitions.append(try bindHandler(declaration))
            case .changeRequestHandler: definitions.append(try bindChangeRequestHandler(declaration))
            case .moduleDeclaration: try bindModuleName(declaration)
            // The imports are read apart (GesImportSyntax).
            case .importDeclaration, .error: break
            default: throw Mismatch(token: declaration.firstToken)
            }
            notes?.endDeclaration(tree, declaration, isBroken: isBroken)
            try c.separators()
        }
        guard c.is(.endOfFile) else { throw Mismatch(token: c.position) }
        return .init(name: module, definitions: definitions, constants: constants, records: records, handleDefinitions: handleDefinitions, location: location(start, c.previous))
    }

    func bindModuleName(_ declaration: GesSyntaxNode) throws {
        var c = cursor(declaration)
        try c.expect(.module)
        try c.newlines()
        module = try c.identifier()
        while try c.match(.dot) { module += "." + (try c.identifier()) }
    }

    func bindHandleDefinition(_ declaration: GesSyntaxNode) throws -> GesHandleDefinition {
        var c = cursor(declaration)
        let begin = try c.advance()
        try c.newlines()
        let name = try c.expect(.handleTypeName).text
        try c.newlines()
        try c.expect(.of)
        try c.newlines()
        let record = try typeName(c.takeNode(.typeReference))
        try c.newlines()
        if try c.matchWord("keyed") {
            try c.expectWord("by")
            try c.newlines()
            let root = try c.expect(.handleTypeName).text
            var part: GesHandleKeyDefinition?
            try c.newlines()
            if try c.match(.with) {
                try c.expectWord("part")
                part = try bindHandleKey(&c)
            }
            return .init(name: name, record: record, root: root, key: part, location: location(begin, c.previous))
        }
        try c.expect(.with)
        try c.expectWord("id")
        let id = try bindHandleKey(&c)
        return .init(name: name, record: record, root: nil, key: id, location: location(begin, c.previous))
    }

    func bindHandleKey(_ c: inout Cursor) throws -> GesHandleKeyDefinition {
        try c.newlines()
        let start = c.current
        let type = try typeName(c.takeNode(.typeReference))
        try c.newlines()
        if type == "text" {
            try c.expect(.max)
            let length = try handleKeyBound(&c)
            return .init(isText: true, minimum: 0, maximum: 0, maximumLength: length, location: location(start, c.previous))
        }
        try c.expectWord("integer")
        try c.expectWord("between")
        let minimum = try handleKeyBound(&c)
        try c.expect(.operatorAnd)
        let maximum = try handleKeyBound(&c)
        return .init(isText: false, minimum: minimum, maximum: maximum, maximumLength: 0, location: location(start, c.previous))
    }

    // A whole-number bound; one beyond Int64 saturates, which the validator rejects as out of range.
    func handleKeyBound(_ c: inout Cursor) throws -> Int64 {
        try c.newlines()
        let negative = try c.match(.operatorMinus)
        let text = try c.expect(.float).text
        let value = text.utf8.allSatisfy { $0 >= 48 && $0 <= 57 } ? UInt64(text) ?? UInt64.max : UInt64.max
        if negative { return value > UInt64(Int64.max) + 1 ? Int64.min : Int64(truncatingIfNeeded: 0 &- value) }
        return value > UInt64(Int64.max) ? Int64.max : Int64(value)
    }

    func bindConstant(_ declaration: GesSyntaxNode) throws -> (name: String, value: GesExpression, location: GesSourceLocation) {
        var c = cursor(declaration)
        let begin = try c.expect(.constant)
        let name = String(try c.expect(.constantReference).text.dropFirst())
        try c.expect(.be)
        try c.newlines()
        let value = try expression(&c)
        return (name, value, location(begin, c.previous))
    }

    func bindRecord(_ declaration: GesSyntaxNode) throws -> GesRecord {
        var c = cursor(declaration)
        let begin = try c.expect(.record)
        let name = try typeName(c.takeNode(.typeReference))
        try c.expect(.as)
        try c.newlines()
        try c.expect(.leftBrace)
        try c.separators()
        var fields: [GesField] = []
        while c.isNode(.recordField) {
            fields.append(try bindField(c.takeNode()))
            _ = try c.match(.comma)
            try c.separators()
        }
        try c.expect(.rightBrace)
        let place = location(begin, c.previous)
        notes?.endRoutine(isBroken, .record, name, GesRoutine.typeTarget(name), place)
        return .init(name: name, fields: fields, location: place)
    }

    func bindField(_ field: GesSyntaxNode) throws -> GesField {
        var c = cursor(field)
        let fieldStart = c.current
        let unlabeled = try c.match(.underscore)
        if unlabeled { try c.newlines() }
        let name = try c.fieldName()
        try c.expect(.colon)
        try c.newlines()
        let type = try calledType(c.takeNode(.typeReference))
        var elementType: String?
        var listBound: Int64 = 0
        var listExact = false
        if try c.match(.leftParen) {
            try c.newlines()
            elementType = try calledType(c.takeNode(.typeReference))
            try c.newlines()
            try c.expect(.rightParen)
            listExact = try c.matchWord("exactly")
            if try listExact || c.match(.max) { listBound = Int64(try c.expect(.float).text)! }
        }
        try c.newlines()
        var low: GesExpression?
        var high: GesExpression?
        var computed: GesExpression?
        if try c.matchWord("clamped") {
            try c.expectWord("between")
            low = try expression(&c)
            try c.expect(.operatorAnd)
            high = try expression(&c)
            try c.newlines()
        }
        var fallback: GesExpression?
        if try c.match(.`default`) {
            try c.newlines()
            fallback = try expression(&c)
            try c.newlines()
        }
        if try c.matchWord("computed") {
            try c.expectWord("by")
            computed = try assemblyOrExpression(&c, name)
        }
        return .init(
            name: name,
            type: type,
            label: computed == nil ? (unlabeled ? "_" : name) : nil,
            minimum: low,
            maximum: high,
            computed: computed,
            fallback: fallback,
            elementType: elementType,
            listBound: listBound,
            listExact: listExact,
            location: location(fieldStart, c.previous)
        )
    }

    func bindRoutine(_ declaration: GesSyntaxNode) throws -> GesDefinition {
        var c = cursor(declaration)
        let begin = c.current
        let exported = try c.matchWord("export")
        if exported { try c.newlines() }
        let word = try c.advance().text
        let kind = exported ? "exportedFunction" : word
        let name = try c.identifier()
        var list = cursor(try c.takeNode(.parameterList))
        let parameters = try self.parameters(&list)
        let body = try routineBody(&c, name, begin, predicate: kind == "predicate")
        let place = location(begin, c.previous)
        // Only the application calls an exported function.
        if !exported { notes?.endRoutine(isBroken, kind == "predicate" ? .predicate : .function, name, callableSignature(name, parameters.map(\.label)), place) }
        return .init(kind: kind, name: name, parameters: parameters, statements: body, required: [], excluded: [], location: place)
    }

    // A block, or `be expression` as the one statement `return expression` with the location of the definition.
    func routineBody(_ c: inout Cursor, _ name: String, _ begin: GesToken, predicate: Bool) throws -> [GesStatement] {
        try c.newlines()
        if c.isNode(.block) { return try declarationBody(c.takeNode()) }
        try c.expect(.be)
        try c.newlines()
        let value = try assemblyOrExpression(&c, name, predicate: predicate)
        return [.init(kind: .result(value), location: location(begin, c.previous))]
    }

    // Parameters in parentheses; a handler literal's parameters have no list node of their own.
    func parameters(_ c: inout Cursor, allowType: Bool = true) throws -> [GesParameter] {
        try c.expect(.leftParen)
        try c.newlines()
        var result: [GesParameter] = []
        if try c.match(.rightParen) { return result }
        repeat {
            try c.newlines()
            var p = cursor(try c.takeNode(.parameter))
            let start = p.current
            let unlabeled = try p.match(.underscore)
            try p.newlines()
            let name = try p.identifier()
            try p.newlines()
            var type: String?
            var resolved = false
            if allowType, try p.match(.as) {
                try p.newlines()
                type = try calledType(p.takeNode(.typeReference))
                resolved = try p.matchWord("resolved")
                try p.newlines()
            }
            result.append(.init(label: unlabeled ? "_" : name, name: name, type: type, location: location(start, p.previous), resolved: resolved))
        } while try c.match(.comma)
        try c.expect(.rightParen)
        return result
    }

    func bindHandler(_ declaration: GesSyntaxNode) throws -> GesDefinition {
        var c = cursor(declaration)
        let begin = try c.expect(.on)
        try c.newlines()
        let name = try c.advance().text
        var kind = "handler"
        var parameters: [GesParameter] = []
        if c.isNode(.parameter) {
            var p = cursor(try c.takeNode())
            try p.expect(.as)
            try p.newlines()
            let token = p.current
            let local = try p.identifier()
            kind = "messageNameHandler"
            notes?.received(local)
            parameters = [.init(label: "message", name: local, type: "message", location: location(token))]
        } else if c.isNode(.parameterList) {
            var list = cursor(try c.takeNode())
            parameters = try self.parameters(&list)
        }
        var required: [String] = []
        var excluded: [String] = []
        var alternatives: [[String]] = []
        // Sets beside the ordered tag lists keep long filters linear.
        var requiredSet: Set<String> = []
        var excludedSet: Set<String> = []
        // A `matching` filter is a conjunction of groups: a single tag is required, a `|` group needs one of its tags.
        // `without` filters hold no `|`, which the syntax validator reports.
        while true {
            try c.newlines()
            guard c.isNode(.handlerTagFilter) else { break }
            var f = cursor(try c.takeNode())
            let include = try f.advance().kind == .matching
            repeat {
                var group: [String] = []
                var groupSet: Set<String> = []
                repeat {
                    try f.newlines()
                    let tag = String(try f.expect(.tag).text.dropFirst())
                    if groupSet.insert(tag).inserted { group.append(tag) }
                    try f.newlines()
                } while try f.match(.operatorCollectionUnion)
                if include && group.count > 1 {
                    alternatives.append(group)
                    continue
                }
                for tag in group {
                    if include { if requiredSet.insert(tag).inserted { required.append(tag) } } else if excludedSet.insert(tag).inserted { excluded.append(tag) }
                }
            } while try f.match(.comma)
        }
        let body = try declarationBody(c.takeNode(.block))
        return .init(
            kind: kind,
            name: name,
            parameters: parameters,
            statements: body,
            required: required,
            excluded: excluded,
            alternatives: Self.reduceTagAlternatives(required, alternatives),
            location: location(begin, c.previous)
        )
    }

    // `on changeRequest(request) for @Type`: its name is the handle type name with `@` (specs/Language.md#change-requests).
    func bindChangeRequestHandler(_ declaration: GesSyntaxNode) throws -> GesDefinition {
        var c = cursor(declaration)
        let begin = try c.expect(.on)
        try c.newlines()
        _ = try c.advance()
        try c.newlines()
        var list = cursor(try c.takeNode(.parameterList))
        let parameters = try self.parameters(&list)
        try c.newlines()
        try c.expect(.for)
        try c.newlines()
        let name = try c.expect(.handleTypeName).text
        try c.newlines()
        let body = try declarationBody(c.takeNode(.block))
        let place = location(begin, c.previous)
        notes?.endRoutine(isBroken, .changeRequestHandler, name, name, place)
        return .init(kind: "changeRequestHandler", name: name, parameters: parameters, statements: body, required: [], excluded: [], location: place)
    }

    // Drops every group that a required tag or a smaller or earlier equal group already satisfies, so duplicates and
    // absorbed groups vanish; the kept groups keep their source order.
    static func reduceTagAlternatives(_ required: [String], _ alternatives: [[String]]) -> [[String]] {
        if alternatives.isEmpty { return [] }
        let requiredSet = Set(required)
        if alternatives.count == 1 { return alternatives[0].contains(where: requiredSet.contains) ? [] : alternatives }
        // Tags become dense numbers. A group satisfied by a required tag is dropped, and of equal groups the first stays.
        var ids: [String: Int] = [:]
        var counts: [Int] = []
        var groups: [(tags: [String], ids: [Int])] = []
        var unique = Set<[Int]>()
        for group in alternatives where !group.contains(where: requiredSet.contains) {
            let groupIds = group.map { tag in
                if let id = ids[tag] { return id }
                ids[tag] = counts.count
                counts.append(0)
                return counts.count - 1
            }.sorted()
            if !unique.insert(groupIds).inserted { continue }
            for id in groupIds { counts[id] += 1 }
            groups.append((group, groupIds))
        }
        // A group is absorbed by a smaller group whose tags it all contains, so it contains that group's rarest tag:
        // candidates are listed under it, and a group's shared tags do not make every group a candidate.
        var byRarestTag = [[Int]](repeating: [], count: counts.count)
        var signatures = [UInt64](repeating: 0, count: groups.count)
        for index in groups.indices {
            var rarest = groups[index].ids[0]
            for id in groups[index].ids {
                if counts[id] < counts[rarest] { rarest = id }
                signatures[index] |= 1 << UInt64(id & 63)
            }
            byRarestTag[rarest].append(index)
        }
        var marks = [Int](repeating: 0, count: counts.count)
        var kept: [[String]] = []
        for index in groups.indices {
            let group = groups[index].ids
            for id in group { marks[id] = index + 1 }
            // Distinct groups of equal size never contain each other; the signature rejects most others at once.
            let absorbed = group.contains { tag in
                byRarestTag[tag].contains { other in
                    let candidate = groups[other].ids
                    return candidate.count < group.count && signatures[other] & ~signatures[index] == 0 && candidate.allSatisfy { marks[$0] == index + 1 }
                }
            }
            if !absorbed { kept.append(groups[index].tags) }
        }
        return kept
    }

    // A type that a value is converted to, which calls the constructor of a record.
    func calledType(_ reference: GesSyntaxNode) throws -> String {
        let name = try typeName(reference)
        notes?.type(name)
        return name
    }

    func typeName(_ reference: GesSyntaxNode) throws -> String {
        var c = cursor(reference)
        // A handle type keeps its `@` and `~`; a union joins its alternatives with `|`, such as `@Drone|:Number`.
        if c.is(.handleTypeName) || c.peekSignificant(1).kind == .operatorCollectionUnion {
            var alternatives = ""
            while true {
                if c.is(.handleTypeName) {
                    alternatives += try c.advance().text
                } else {
                    let name = String(try c.expect(.typeName).text.dropFirst())
                    alternatives += Self.builtinTypeNames.contains(name) ? GesLiteralForms.formName(name) : name
                }
                if !(try c.match(.operatorCollectionUnion)) { return alternatives }
                try c.newlines()
                alternatives += "|"
            }
        }
        return try typeNameCore(&c)
    }

    func typeNameCore(_ c: inout Cursor) throws -> String {
        var name = String(try c.expect(.typeName).text.dropFirst())
        if Self.builtinTypeNames.contains(name) { name = GesLiteralForms.formName(name) }
        // Only a quantity type owns a parenthesized unit, such as `:Quantity(m/s)`.
        if name == "Quantity", c.is(.leftParen) {
            try c.advance()
            try c.newlines()
            var unit = ""
            var depth = 0
            while !c.is(.rightParen) || depth > 0 {
                if c.is(.leftParen) { depth += 1 } else if c.is(.rightParen) { depth -= 1 }
                let part = try c.advance()
                unit += part.kind == .superscriptInteger ? part.text == "2" ? "²" : "³" : part.text
                try c.newlines()
            }
            try c.expect(.rightParen)
            name = "quantity:" + unit
        }
        return name
    }

    // The body of a declaration. One whose blocks may be other ones starts with a statement that says so.
    func declarationBody(_ node: GesSyntaxNode) throws -> [GesStatement] {
        let statements = try block(node)
        return isBroken ? [.init(kind: .error, location: location(tokens[node.firstToken]))] + statements : statements
    }

    func block(_ node: GesSyntaxNode) throws -> [GesStatement] {
        var c = cursor(node)
        try c.expect(.leftBrace)
        try c.separators()
        var result: [GesStatement] = []
        while let statement = c.node {
            _ = try c.takeNode()
            if statement.kind == .tryStatement { result += try tryStatement(statement) } else { result.append(try self.statement(statement)) }
            try c.separators()
        }
        // A source that is nested too deeply ends in an error node, without the braces around it.
        if try !c.match(.rightBrace) && tree.diagnostics.isEmpty { throw Mismatch(token: node.endToken) }
        return result
    }

    func body(_ c: inout Cursor) throws -> [GesStatement] {
        try c.newlines()
        if c.isNode(.block) { return try block(c.takeNode()) }
        let node = try c.takeNode()
        return node.kind == .tryStatement ? try tryStatement(node) : [try statement(node)]
    }

    // Starts the name of a value that the source does not name, which is no debug symbol.
    @_spi(Syntax) public static let hiddenPrefix = " try "

    // `try let x be E on failure as reason, details { … }` is `let x be E` and an `if x is failure` whose body first binds the
    // names it is given. `try E` binds its value to a name no source can write.
    func tryStatement(_ node: GesSyntaxNode) throws -> [GesStatement] {
        var c = cursor(node)
        let start = c.currentIndex
        try c.advance()
        let tested = try triedValue(&c, node)
        try c.newlines()
        let on = try c.expect(.on)
        try c.newlines()
        try c.expectWord("failure")
        let last = c.previous
        try c.newlines()
        let tried = self.node(.name(tested.name), on, last)
        var statements: [GesStatement] = []
        if try c.match(.as) {
            try c.newlines()
            statements.append(try failureBinding(&c, .failureOf, tried))
            if try c.match(.comma) {
                try c.newlines()
                statements.append(try failureBinding(&c, .failureDetailsOf, tried))
            }
            try c.newlines()
        }
        statements += try block(c.takeNode(.block))
        let condition = self.node(.unary(.isFailure, tried), on, last)
        return [tested.statement, .init(kind: .condition([(nil, condition, condition.location)], statements, []), location: location(from: start, to: c.previousToken))]
    }

    private func failureBinding(_ c: inout Cursor, _ asked: GesUnaryOperator, _ tried: GesExpression) throws -> GesStatement {
        let name = try c.expect(.identifier)
        return .init(kind: .letBinding(name.text, node(.unary(asked, tried), name, name)), location: location(name))
    }

    // The Syntax validator has rejected a transaction or a send in place of the expression; its block still binds, for the
    // diagnostics in it.
    private func triedValue(_ c: inout Cursor, _ node: GesSyntaxNode) throws -> (name: String, statement: GesStatement) {
        let first = c.current
        if c.isNode(.letStatement) {
            let statement = try self.statement(c.takeNode())
            switch statement.kind {
            case .letBinding(let name, _): return (name, statement)
            case .transaction(_, _, _, let name?): return (name, .init(kind: .letBinding(name, self.node(.literal(.nothing), first, first)), location: statement.location))
            default: throw Mismatch(token: node.firstToken)
            }
        }
        let value: GesExpression
        if c.isNode(.transactionBlock) || c.isNode(.emitStatement) || c.isNode(.publishStatement) {
            _ = try c.takeNode()
            value = self.node(.literal(.nothing), first, c.previous)
        } else {
            value = try expression(&c)
        }
        let name = Self.hiddenPrefix + String(node.firstToken)
        return (name, .init(kind: .letBinding(name, value), location: location(first, c.previous)))
    }

    // Statements nest through blocks, so each form binds in its own function to keep the frames of this path small.
    func statement(_ node: GesSyntaxNode) throws -> GesStatement {
        var c = cursor(node)
        let start = c.currentIndex
        if isDelayedSend(node) { return try delayedSend(&c, start) }
        if node.kind == .failStatement { return try failStatement(node) }
        if node.kind == .error { return errorStatement(node) }
        return finishStatement(try statementKind(&c, node, start), node, location(from: start, to: c.previousToken))
    }

    // Apart from `statement`, whose frame every nested block repeats.
    func failStatement(_ node: GesSyntaxNode) throws -> GesStatement {
        let fail = try failure(node)
        return .init(kind: .expression(fail), location: fail.location)
    }

    func errorStatement(_ node: GesSyntaxNode) -> GesStatement {
        .init(kind: .error, location: location(from: node.firstToken, to: max(node.endToken - 1, node.firstToken)))
    }

    func finishStatement(_ kind: GesStatement.Kind, _ node: GesSyntaxNode, _ place: GesSourceLocation) -> GesStatement {
        if node.kind == .seededRandomStatement { notes?.draw(place) }
        return .init(kind: kind, location: place)
    }

    func statementKind(_ c: inout Cursor, _ node: GesSyntaxNode, _ start: Int) throws -> GesStatement.Kind {
        switch node.kind {
        case .assemblyBlock: return try assemblyStatement(&c)
        case .emitStatement, .publishStatement: return try publishStatement(&c)
        case .letStatement: return try letStatement(&c)
        case .ifStatement: return try ifStatement(&c)
        case .forStatement: return try forStatement(&c, start)
        case .seededRandomStatement: return try seededStatement(&c)
        case .expressionStatement: return try expressionStatement(&c)
        case .transactionBlock: return try transactionStatement(&c, nil)
        case .verbStatement: return try verbStatement(&c)
        case .decisionStatement:
            let accept = try c.advance().text == "accept"
            let detail = !accept && c.is(.tag) ? String(try c.advance().text.dropFirst()) : nil
            return .decision(accept, detail)
        case .refusalStatement: return try refusalStatement(&c)
        case .returnStatement: return try returnStatement(&c)
        default: throw Mismatch(token: node.firstToken)
        }
    }

    func returnStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        try c.advance()
        return .result(c.atEnd ? nil : try expression(&c))
    }

    func refusalStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        try c.advance()
        let entry = try expression(&c)
        var place: [GesRefusalStep]?
        if try c.matchWord("at") {
            try c.newlines()
            var steps: [GesRefusalStep] = []
            repeat {
                let name = try c.expect(.identifier).text
                var index: GesExpression?
                if try c.match(.leftBracket) {
                    try c.newlines()
                    index = try expression(&c)
                    try c.newlines()
                    try c.expect(.rightBracket)
                }
                steps.append(.init(name: name, index: index))
            } while try c.match(.dot)
            place = steps
        }
        var detail: String?
        if try c.match(.with) {
            try c.newlines()
            detail = String(try c.expect(.tag).text.dropFirst())
        }
        return .refusal(entry, place, detail)
    }

    func transactionStatement(_ c: inout Cursor, _ binding: String?) throws -> GesStatement.Kind {
        try c.expect(.transaction)
        try c.newlines()
        let overwrite = try c.matchWord("overwrite")
        try c.newlines()
        var key: GesExpression?
        if try c.matchWord("keyed") {
            try c.expectWord("by")
            try c.newlines()
            key = try expression(&c)
            try c.newlines()
        }
        return .transaction(overwrite, key, try block(c.takeNode(.block)), binding)
    }

    func verbStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        let start = try c.advance()
        var value: GesExpression?
        let path: GesExpression
        let verb: GesVerbKind
        switch start.text {
        case "set":
            verb = .set
            path = try verbOperand(&c)
            try c.expect(.to)
            value = try verbOperand(&c)
        case "add", "append":
            verb = start.text == "add" ? .add : .append
            value = try verbOperand(&c)
            try c.expect(.to)
            path = try verbOperand(&c)
        case "subtract":
            verb = .subtract
            value = try verbOperand(&c)
            try c.expectWord("from")
            path = try verbOperand(&c)
        case "scale":
            verb = .scale
            path = try verbOperand(&c)
            try c.expectWord("by")
            value = try verbOperand(&c)
        case "raise", "lower":
            verb = start.text == "raise" ? .raise : .lower
            path = try verbOperand(&c)
            try c.expect(.to)
            try c.expectWord("at")
            try c.expectWord(verb == .raise ? "least" : "most")
            value = try verbOperand(&c)
        default:
            verb = c.isWord("first") && c.peekSignificant(1).isIdentifier("from") ? .removeFirst : .remove
            if verb == .removeFirst {
                try c.expectWord("first")
                try c.expectWord("from")
            }
            path = try verbOperand(&c)
        }
        return .verb(verb, path, value)
    }

    func verbOperand(_ c: inout Cursor) throws -> GesExpression {
        try c.newlines()
        return try expression(&c)
    }

    // A delayed send statement is a send expression after its keyword that starts at `after`; a send expression
    // as the sent value, as in `emit emit Done()`, starts with its own keyword and binds as an ordinary value.
    func isDelayedSend(_ node: GesSyntaxNode) -> Bool {
        guard node.kind == .emitStatement || node.kind == .publishStatement, let send = node.children.first, send.kind == .sendExpression else { return false }
        return ![.emit, .publish].contains(tokens[send.firstToken].kind)
    }

    func delayedSend(_ c: inout Cursor, _ start: Int) throws -> GesStatement {
        let publish = try c.advance().kind == .publish
        try c.newlines()
        let send = try bindSend(c.takeNode(.sendExpression), publish: publish, start: tokens[start])
        return GesStatement(kind: .expression(send), location: send.location)
    }

    func assemblyStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        try c.expectWord("asm")
        return .assembly(try assemblyBlock(&c, nil))
    }

    func letStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        try c.expect(.let)
        let name = try c.identifier()
        try c.expect(.be)
        try c.newlines()
        if c.isNode(.transactionBlock) {
            var t = cursor(try c.takeNode())
            return try transactionStatement(&t, name)
        }
        let value = try assemblyOrExpression(&c, name)
        notes?.known(name, value)
        return .letBinding(name, value)
    }

    func ifStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        try c.expect(.if)
        return try condition(&c)
    }

    func forStatement(_ c: inout Cursor, _ start: Int) throws -> GesStatement.Kind {
        try c.expect(.for)
        return try forClause(&c, tokens[start])
    }

    func seededStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        try c.advance()
        try c.newlines()
        try c.expect(.with)
        let seed = try expression(&c)
        return .seeded(seed, try body(&c))
    }

    func expressionStatement(_ c: inout Cursor) throws -> GesStatement.Kind { .expression(try expression(&c)) }

    func publishStatement(_ c: inout Cursor) throws -> GesStatement.Kind {
        let start = c.current
        let publish = try c.advance().kind == .publish
        try c.newlines()
        // A message literal of a send statement starts at the emit or publish keyword, as in the parser.
        let first = c.current
        let isLiteral = c.isNode(.messageExpression)
        let message = isLiteral ? try messageLiteral(c.takeNode(), start: start) : try expression(&c)
        // Its warnings point at the message alone.
        notes?.send(message, isLiteral ? location(first, c.previous) : message.location)
        var tags: [GesExpression] = []
        if c.isNode(.tagClause) {
            var t = cursor(try c.takeNode())
            try t.expect(.with)
            repeat { tags.append(try expression(&t)) } while try t.match(.comma)
        }
        return .publish(publish, message, tags)
    }

    func condition(_ c: inout Cursor) throws -> GesStatement.Kind {
        var conditions: [(binding: String?, value: GesExpression, location: GesSourceLocation)] = []
        repeat {
            try c.newlines()
            if c.isNode(.block) && !conditions.isEmpty { break }
            conditions.append(try ifCondition(c.takeNode(.ifCondition)))
            try c.newlines()
        } while try c.match(.semicolon)
        notes?.enterGuard(conditions)
        let then = try body(&c)
        notes?.leaveGuard()
        let otherwise = try elseBody(&c)
        return .condition(conditions, then, otherwise)
    }

    func ifCondition(_ node: GesSyntaxNode) throws -> (binding: String?, value: GesExpression, location: GesSourceLocation) {
        var condition = cursor(node)
        let start = condition.currentIndex
        var binding: String?
        if try condition.match(.let) {
            binding = try condition.identifier()
            try condition.expect(.be)
        }
        let value = try expression(&condition)
        if let binding { notes?.known(binding, value) }
        return (binding, value, location(from: start, to: condition.previousToken))
    }

    func elseBody(_ c: inout Cursor) throws -> [GesStatement] {
        try c.newlines()
        guard c.isNode(.elseClause) else { return [] }
        var e = cursor(try c.takeNode())
        try e.expect(.else)
        return try body(&e)
    }

    // A for clause; a nested `and` clause starts at its `and` token.
    func forClause(_ c: inout Cursor, _ start: GesToken) throws -> GesStatement.Kind {
        let names = try bindingNames(&c)
        try c.newlines()
        let range = c.isNode(.rangeExpression)
        let sequence = range ? try forRange(&c, start) : try forSource(&c)
        try c.newlines()
        return .loop(names, sequence, range, c.isNode(.forStatement) ? try nestedFor(&c) : try body(&c))
    }

    // The parts of a loop bind in their own functions, because every nested loop repeats the frame of `forClause`.
    func forRange(_ c: inout Cursor, _ start: GesToken) throws -> GesExpression {
        var r = cursor(try c.takeNode())
        try r.expectWord("from")
        return try rangeExpression(&r, start)
    }

    func forSource(_ c: inout Cursor) throws -> GesExpression {
        try c.expect(.in)
        try c.newlines()
        return try expression(&c)
    }

    func nestedFor(_ c: inout Cursor) throws -> [GesStatement] {
        var n = cursor(try c.takeNode())
        let next = try n.advance()
        try n.newlines()
        // A nested clause's range starts at the last token before its bindings, as in the parser.
        let first = n.previous
        let inner = try forClause(&n, next)
        return [.init(kind: inner, location: location(first, n.previous))]
    }

    func bindingNames(_ c: inout Cursor) throws -> [String] {
        var result = [try c.identifier()]
        while try c.match(.comma) {
            try c.newlines()
            result.append(try c.identifier())
        }
        return result
    }

    func assemblyOrExpression(_ c: inout Cursor, _ output: String, predicate: Bool = false) throws -> GesExpression {
        guard c.isNode(.assemblyBlock) else { return try expression(&c) }
        var a = cursor(try c.takeNode())
        let start = try a.advance()
        return node(.assembly(try assemblyBlock(&a, output, predicate: predicate)), start, a.previous)
    }

    func assemblyBlock(_ c: inout Cursor, _ output: String?, predicate: Bool = false) throws -> GesAssembly {
        let start = c.previous
        try c.newlines()
        try c.expect(.leftBrace)
        try c.separators()
        var declarations: [(name: String, export: Bool)] = []
        var lines: [GesAssemblyLine] = []
        while !c.is(.rightBrace) {
            let token = c.current
            let exported = try c.match(.let)
            var declaration = exported
            if !declaration { declaration = try c.match(.dot) }
            if declaration {
                if !exported { try c.expectWord("register") }
                repeat { declarations.append((try c.identifier(), exported)) } while try c.match(.comma)
            } else if c.is(.emit) || c.is(.publish) {
                guard case .publish(let publish, let message, let tags) = try publishStatement(&c) else { throw Mismatch(token: c.position) }
                lines.append(.init(name: publish ? "publish" : "emit", label: false, operands: [message] + tags, location: location(token, c.previous)))
            } else if c.isOwnToken && c.current.isWord {
                let name = try c.identifier()
                try c.expect(.colon)
                lines.append(.init(name: name, label: true, operands: [], location: location(token, c.previous)))
            } else {
                let name = try c.expect(.message).text
                var operands: [GesExpression] = []
                if !c.is(.newLine) && !c.is(.semicolon) && !c.is(.rightBrace) {
                    repeat {
                        if c.is(.operatorMinus) {
                            // A minus of its own token is the Int64 minimum, which has no positive literal.
                            try c.advance()
                            try c.advance()
                            operands.append(node(.literal(.integer(Int64.min)), token, c.previous))
                        } else if c.is(.typeName) {
                            let type = try c.advance()
                            operands.append(node(.literal(.text(String(type.text.dropFirst()))), type, type))
                        } else if c.isNode(.messageExpression) {
                            operands.append(try messageLiteral(c.takeNode()))
                        } else {
                            operands.append(try expression(&c))
                        }
                    } while try c.match(.comma)
                }
                let place = location(token, c.previous)
                notes?.assemblyLine(name, operands, place)
                if GesSyntaxValidator.isRandomInstruction(name) { notes?.draw(place) }
                lines.append(.init(name: name, label: false, operands: operands, location: place))
            }
            try c.separators()
        }
        try c.expect(.rightBrace)
        let normalizedLines = lines.map { line in
            GesAssemblyLine(name: line.name, label: line.label, operands: line.operands.map(Self.normalizeAssemblyOperand), location: line.location)
        }
        return .init(output: output, declarations: declarations, lines: normalizedLines, predicate: predicate, location: location(start, c.previous))
    }

    // Negated numeric literals become literals, and nested call arguments and collection items are normalized alike.
    static func normalizeAssemblyOperand(_ expression: GesExpression) -> GesExpression {
        func arguments(_ args: [GesArgument]) -> [GesArgument] {
            args.map { .init(label: $0.label, value: normalizeAssemblyOperand($0.value)) }
        }

        let kind: GesExpression.Kind
        switch expression.kind {
        case .unary(.negate, let operand):
            guard case .literal(let value) = operand.kind, value.isNumeric else { return expression }
            if value.kind == .percentage {
                kind = .literal(.percentage(-value.number))
            } else if let integer = value.integerValue, integer != Int64.min {
                kind = .literal(.integer(-integer, unit: value.unit))
            } else {
                kind = .literal(.float(-value.number, unit: value.unit))
            }
        case .call(let name, let args): kind = .call(name, arguments(args))
        case .extensionCall(let namespace, let name, let args): kind = .extensionCall(namespace, name, arguments(args))
        case .constructor(let type, let args): kind = .constructor(type, arguments(args))
        case .message(let name, let args): kind = .message(name, arguments(args))
        case .list(let items): kind = .list(items.map(normalizeAssemblyOperand))
        case .map(let entries): kind = .map(entries.map { ($0.0, normalizeAssemblyOperand($0.1)) })
        default: return expression
        }
        return .init(kind, expression.location)
    }
}
