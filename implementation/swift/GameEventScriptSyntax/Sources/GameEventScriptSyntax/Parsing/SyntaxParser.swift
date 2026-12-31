// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A syntax error of one source, with the module name declared before it. Lines and columns are one-based; a range
/// built from an expression without a range of its own has no start or end.
@_spi(Syntax) public struct GesSyntaxDiagnostic: Sendable {
    /// `parse.syntax`, `parse.ambiguousUnit` or `parse.sourceNestingExceeded`.
    @_spi(Syntax) public let code: String
    /// A message for people; its wording is not stable.
    @_spi(Syntax) public let message: String
    /// The first line of the range, if it has one.
    @_spi(Syntax) public let line: Int?
    /// The first column of the range, if it has one.
    @_spi(Syntax) public let column: Int?
    /// The last line of the range, if it has one.
    @_spi(Syntax) public let endLine: Int?
    /// The column after the range, if it has one.
    @_spi(Syntax) public let endColumn: Int?
    /// The module name declared before the error, or empty.
    @_spi(Syntax) public let moduleName: String
    /// The name the diagnostic is about, if any.
    @_spi(Syntax) public let symbol: String?
    /// The kind of declaration the symbol names.
    @_spi(Syntax) public let symbolKind: GesSyntaxSymbolKind

    init(code: String, message: String, line: Int?, column: Int?, endLine: Int?, endColumn: Int?, moduleName: String, symbol: String? = nil, symbolKind: GesSyntaxSymbolKind = .unknown) {
        self.code = code
        self.message = message
        self.line = line
        self.column = column
        self.endLine = endLine
        self.endColumn = endColumn
        self.moduleName = moduleName
        self.symbol = symbol
        self.symbolKind = symbolKind
    }

    static let syntax = "parse.syntax"
    static let sourceNestingExceeded = "parse.sourceNestingExceeded"
    static let ambiguousUnit = "parse.ambiguousUnit"
}

/// The kind of declaration a diagnostic's symbol names; the Compiler maps it to its diagnostic symbol kinds.
@_spi(Syntax) public enum GesSyntaxSymbolKind: Sendable {
    /// No particular kind.
    case unknown
    /// A type.
    case type
    /// A predicate.
    case predicate
    /// A function.
    case function
    /// A handler or handler literal.
    case handler
    /// A message literal.
    case message
    /// A binding, parameter, field, member or key.
    case variable
    /// A program-wide definition such as a call target.
    case globalDefinition
}

/// Parses one source into its lossless syntax tree and reports its syntax errors. After an error, parsing resumes at the
/// next declaration or statement, and the skipped tokens form an error node.
// The parser keeps of each expression only what the syntax rules test: its source nesting depth, its range for a
// nesting diagnostic, and a few literal shapes.
@_spi(Syntax) public final class GesSyntaxParser {
    // A failure that ends the current declaration or statement, or, for the nesting limit, the whole parse.
    struct Failure: Error {
        let diagnostic: GesSyntaxDiagnostic
    }

    // Literal shapes that syntax rules test: unitless literals before implicit multiplication, literals in constants.
    enum Shape {
        case none
        case number
        case boolean
        case quantity
        case scalar
        case negated
        case negatedOther
    }

    // The nesting of a map literal and of the values of its entries, for the depth limit of object patterns.
    final class Pattern {
        let depth: Int
        let start: Int
        let end: Int
        let entries: [Pattern]?

        init(depth: Int, start: Int, end: Int, entries: [Pattern]?) {
            self.depth = depth
            self.start = start
            self.end = end
            self.entries = entries
        }
    }

    // An expression as the parser keeps it: its depth, the tokens its range spans (-1 for a missing start or end), its
    // literal shape and, for a map literal, its pattern nesting.
    struct Expression {
        var depth: Int
        var start: Int
        var end: Int
        var shape = Shape.none
        var pattern: Pattern?
    }

    let text: String
    var tokens: [GesToken] = []
    var index = 0, expressionDepth = 0, statementDepth = 0
    // The token start and depth of each expression completed but not yet counted by an enclosing node.
    var completedDepths: [(start: Int, depth: Int)] = []
    var delimiterDepth = 0
    // Whether the parser reads a bound, the default or the computed value of a record field.
    var inFieldValue = false
    // The contextual word that follows the value being read, which a line break may stand before when the value ends in a test.
    var wordAfterValue: String?
    var forSourceDepth: Int?
    var choiceConditionDepth: Int?
    var module = ""
    var fragment = false
    // Whether an import may still stand here, and whether the declaration being read is an import where none may.
    var importsAllowed = true
    var isLateImport = false
    // Whether the parser is inside the body of a change request handler, where `accept` and `reject` are statements.
    var inChangeRequest = false
    // Whether the parser is inside the body of a function or a predicate, where `fail` also stands before a parenthesis or a choice.
    var inFunction = false
    var diagnostics: [GesSyntaxDiagnostic] = []
    var tree = GesSyntaxTreeBuilder()
    var roles: [GesSyntaxRole] = []
    // Where the open declarations and statements start; a failure turns the innermost one into an error node.
    var recoveryPoints: [(depth: Int, start: GesSyntaxTreeBuilder.Checkpoint)] = []
    var completedInfixKind = GesSyntaxNodeKind.binaryExpression
    // The tightest operator precedence that may follow the step just completed, as in the C# level structure: after `as`
    // or `is` only type operations and looser operators, after `has value` only membership and looser, after a power
    // only multiplication and looser.
    var completedCeiling = Int.max
    // Whether the unary intrinsic just completed took its operand in parentheses, which makes it a power base.
    var intrinsicParenthesized = false
    // Set while the brackets after `:has` form an object pattern rather than a collection literal.
    var objectPattern = false

    init(_ text: String) {
        self.text = text
        var lexer = GesLexer(text)
        repeat { tokens.append(lexer.read()) } while tokens.last!.kind != .endOfFile
        roles = Array(repeating: .none, count: tokens.count)
    }

    // Records the role of the token consumed last.
    func role(_ role: GesSyntaxRole) { roles[previousIndex] = role }

    /// Parses one source into its lossless syntax tree, whose diagnostics report its syntax errors in source order. A
    /// fragment may also hold statements outside a handler, as editor input does; the Compiler never parses fragments.
    @_spi(Syntax) public static func parse(_ text: String, fragment: Bool = false) -> GesSyntaxTree {
        let parser = GesSyntaxParser(text)
        parser.fragment = fragment
        do { try parser.parseModule() } catch let failure as Failure {
            // The nesting limit ends parsing; the syntax errors found before it stay reported. The innermost open
            // statement or declaration and the rest of the source form one error node.
            parser.diagnostics.append(failure.diagnostic)
            let (depth, start) = parser.recoveryPoints[parser.recoveryPoints.count - 1]
            parser.tree.discard(to: depth, start)
            parser.startNode(at: start, .error)
            while parser.currentKind != .endOfFile { parser.advance() }
        } catch {}
        return parser.completeTree()
    }

    func startNode(_ kind: GesSyntaxNodeKind) { tree.startNode(kind, at: index) }

    func finishNode() { tree.finishNode(at: index) }

    func finishNode<T>(_ value: T) -> T {
        tree.finishNode(at: index)
        return value
    }

    // Completes an expression node with the expression's diagnostic range.
    func finishNode(_ value: Expression) -> Expression {
        tree.finishNode(at: index, range: (value.start, value.end))
        return value
    }

    func mark() -> GesSyntaxTreeBuilder.Checkpoint { tree.mark(index) }

    func startNode(at checkpoint: GesSyntaxTreeBuilder.Checkpoint, _ kind: GesSyntaxNodeKind) { tree.startNode(at: checkpoint, kind) }

    // Wraps everything parsed since the checkpoint into one node, for nodes whose kind is known only at their end.
    func wrap<T>(_ checkpoint: GesSyntaxTreeBuilder.Checkpoint, _ kind: GesSyntaxNodeKind, _ value: T) -> T {
        tree.startNode(at: checkpoint, kind)
        tree.finishNode(at: index)
        return value
    }

    func wrap(_ checkpoint: GesSyntaxTreeBuilder.Checkpoint, _ kind: GesSyntaxNodeKind, _ value: Expression) -> Expression {
        tree.startNode(at: checkpoint, kind)
        return finishNode(value)
    }

    // Recovery skips tokens until a synchronization point. The failed declaration or statement, from its start, and the
    // skipped tokens form one error node, whatever part of it was parsed before the failure.
    @discardableResult func recover(_ synchronize: () -> Bool) -> Bool {
        let (depth, start) = recoveryPoints[recoveryPoints.count - 1]
        tree.discard(to: depth, start)
        startNode(at: start, .error)
        let result = synchronize()
        finishNode()
        return result
    }

    func enterRecoveryPoint() { recoveryPoints.append((tree.depth, mark())) }

    func leaveRecoveryPoint() { recoveryPoints.removeLast() }

    // Closes the open nodes, attaches the tokens a failure left unread as an error node and ends with endOfFile.
    func completeTree() -> GesSyntaxTree {
        tree.finish(to: 1, at: index)
        if currentKind != .endOfFile {
            startNode(.error)
            while currentKind != .endOfFile { advance() }
            finishNode()
        }
        return tree.finish(text: text, tokens: tokens, diagnostics: diagnostics, roles: roles)
    }

    var current: GesToken { tokens[index] }
    // Only the kind, so that a recursive parse function does not hold a copy of the whole token for each test.
    var currentKind: GesTokenKind { tokens[index].kind }
    var previous: GesToken { tokens[max(0, index - 1)] }
    var previousIndex: Int { max(0, index - 1) }

    // Returns nothing, so that callers do not reserve space for a token they discard; `take` returns it.
    func advance() {
        let kind = currentKind
        switch kind {
        case .leftParen, .leftBracket, .leftBrace: delimiterDepth += 1
        case .rightParen, .rightBracket, .rightBrace: delimiterDepth -= 1
        default: break
        }
        if kind != .endOfFile { index += 1 }
    }

    func take() -> GesToken {
        let t = current
        advance()
        return t
    }

    func peek(_ distance: Int = 1) -> GesToken {
        var i = index
        var count = 0
        while i < tokens.count - 1 {
            if tokens[i].kind != .newLine {
                if count == distance { return tokens[i] }
                count += 1
            }
            i += 1
        }
        return tokens[i]
    }

    func peekKind(_ distance: Int = 1) -> GesTokenKind { peek(distance).kind }

    func match(_ kind: GesTokenKind) -> Bool {
        if currentKind == kind {
            advance()
            return true
        }
        return false
    }

    // Returns nothing, so that callers do not reserve space for a token they discard.
    func expect(_ kind: GesTokenKind) throws {
        if currentKind != kind { throw failure("Expected \(kind) but found \(currentKind).") }
        advance()
    }

    // Contextual words are identifiers compared by spelling.
    func matchWord(_ word: String) -> Bool {
        if current.isIdentifier(word) {
            advanceKeyword()
            return true
        }
        return false
    }

    func expectWord(_ word: String) throws {
        if !current.isIdentifier(word) { throw failure("Expected '\(word)'.") }
        advanceKeyword()
    }

    // Consumes an identifier the grammar reads as a contextual keyword, such as `between` or `from`.
    func advanceKeyword() {
        advance()
        role(.keyword)
    }

    func matchSelector(_ name: String) -> Bool {
        if currentKind == .selector && current.text == name {
            advance()
            return true
        }
        return false
    }

    func newlines() { while currentKind == .newLine { advance() } }

    func separators() { while currentKind == .newLine || currentKind == .semicolon { advance() } }

    func diagnostic(_ code: String, _ message: String, start: Int, end: Int) -> GesSyntaxDiagnostic {
        let first = start >= 0 ? tokens[start] : nil
        let last = end >= 0 ? tokens[end] : nil
        return .init(code: code, message: message, line: first?.line, column: first?.column, endLine: last?.endLine, endColumn: last?.endColumn, moduleName: module)
    }

    // Every syntax failure at an ambiguous data literal such as `5KB` reports it with its hint, whatever was expected there.
    func failure(_ message: String, _ token: GesToken? = nil, code: String = GesSyntaxDiagnostic.syntax) -> Failure {
        let token = token ?? current
        if code == GesSyntaxDiagnostic.syntax, let ambiguous = Self.ambiguousUnitSpelling(token) {
            return .init(
                diagnostic: .init(
                    code: GesSyntaxDiagnostic.ambiguousUnit,
                    message: "The unit '\(ambiguous)' is ambiguous; write \(GesQuantityUnit.ambiguousSpellingHint(ambiguous)).",
                    line: token.line,
                    column: token.column,
                    endLine: token.endLine,
                    endColumn: token.endColumn,
                    moduleName: module,
                    symbol: ambiguous
                )
            )
        }
        return .init(diagnostic: .init(code: code, message: message, line: token.line, column: token.column, endLine: token.endLine, endColumn: token.endColumn, moduleName: module))
    }

    // The ambiguous data spelling that ends an illegal number word such as `5KB`, or nil.
    static func ambiguousUnitSpelling(_ token: GesToken) -> String? {
        guard token.kind == .illegal, let first = token.text.unicodeScalars.first, ("0"..."9").contains(first) else { return nil }
        let scalars = Array(token.text.unicodeScalars)
        var index = 0
        while index < scalars.count && (("0"..."9").contains(scalars[index]) || scalars[index] == "_" || scalars[index] == ".") { index += 1 }
        guard let spelling = GesQuantityUnit.ambiguousSpelling(scalars, at: index, end: scalars.count), index + spelling.unicodeScalars.count == scalars.count else { return nil }
        return spelling
    }

    // An expression that exceeds the depth limit reports at its own range.
    func nestingLimit(_ start: Int, _ end: Int) -> Failure { .init(diagnostic: diagnostic(GesSyntaxDiagnostic.sourceNestingExceeded, "Expression nesting limit exceeded.", start: start, end: end)) }

    func identifier() throws -> String {
        guard current.isName else { throw failure("Expected an identifier.") }
        return take().text
    }

    // A record field name in a declaration or after `.`: a name or one of the keyword-like words of an argument label.
    func fieldName() throws -> String {
        guard current.isName || Self.labelKeywords.contains(currentKind) else { throw failure("Expected an identifier.") }
        return take().text
    }

    static let builtinTypeNames: Set<String> = [
        "Nothing", "Number", "Boolean", "Percentage", "Vector", "Point", "Series", "Tag", "Text", "List", "Range", "Message", "Handler", "HandlerSet", "Type", "Map", "Dice", "Bytes", "Record", "Instant", "DateTime", "Date", "Time", "YearWeek",
        "YearMonth", "Duration", "Failure",
    ]

    // What starts a quantity unit: uppercase unit symbols such as N or Hz read as message-name tokens, and `deg` is the only
    // keyword that names a unit.
    static let quantityUnitStartKinds: Set<GesTokenKind> = [.identifier, .message, .intrinsicDeg]

    // A unit number covers `3/s` in `m^3/s`.
    static let quantityUnitKinds: Set<GesTokenKind> = [.identifier, .message, .operatorDivide, .operatorMultiply, .operatorPower, .superscriptInteger, .float, .unitNumber]

    // A handle type keeps its `@` and `~`, and a union of parameter and field types joins further alternatives with `|`; a
    // union without any handle alternative is no type.
    @discardableResult func typeName(allowHandle: Bool = false, allowUnion: Bool = false) throws -> String {
        guard currentKind == .typeName || allowHandle && currentKind == .handleTypeName else { throw failure("Expected a type name.") }
        startNode(.typeReference)
        let first = current
        let name = currentKind == .handleTypeName ? take().text : try typeNameCore()
        guard allowUnion && currentKind == .operatorCollectionUnion else { return finishNode(name) }
        var handles = name.unicodeScalars.first == "@"
        while match(.operatorCollectionUnion) {
            newlines()
            if currentKind == .handleTypeName {
                handles = true
                advance()
            } else {
                guard currentKind == .typeName else { throw failure("Expected a type name.") }
                _ = try typeNameCore()
            }
        }
        if !handles { throw failure("A type union is written only of handle types.", first) }
        return finishNode(name)
    }

    // The canonical type name: built-in types are lowercase, a quantity type names its unit.
    func typeNameCore() throws -> String {
        let typeToken = take()
        var name = String(typeToken.text.dropFirst())
        if name == "Numeric" { throw failure("The numeric type helper is a keyword; use numeric without ':'.", typeToken) }
        if Self.builtinTypeNames.contains(name) { name = GesLiteralForms.formName(name) }
        if name == "Quantity", currentKind == .leftParen, Self.quantityUnitStartKinds.contains(peekKind()), quantityUnitAhead() {
            advance()
            newlines()
            var depth = 0
            while currentKind != .rightParen || depth > 0 {
                if currentKind == .leftParen { depth += 1 } else if currentKind == .rightParen { depth -= 1 }
                advance()
                newlines()
            }
            try expect(.rightParen)
            name = "quantity"
        }
        return name
    }

    // A quantity unit is a name optionally followed by `/`, `*` and further unit parts, such as `m/s`, `m/s^2`, `°/s`,
    // `N·m` or `J/(kg·K)`; parentheses inside the unit nest.
    func quantityUnitAhead() -> Bool {
        var depth = 0
        for offset in 2..<12 {
            let kind = peekKind(offset)
            if kind == .rightParen {
                if depth == 0 { return true }
                depth -= 1
            } else if kind == .leftParen {
                depth += 1
            } else if !Self.quantityUnitKinds.contains(kind) {
                return false
            }
        }
        return false
    }

    // A handler literal's parameters have no list node of their own.
    func parameters(_ allowType: Bool = true, listNode: Bool = true) throws {
        if listNode { startNode(.parameterList) }
        defer { if listNode { finishNode() } }
        try expect(.leftParen)
        newlines()
        if match(.rightParen) { return }
        repeat {
            newlines()
            startNode(.parameter)
            let unlabeled = match(.underscore)
            newlines()
            _ = try identifier()
            role(unlabeled ? .unlabeledParameter : .parameter)
            newlines()
            if allowType && match(.`as`) {
                newlines()
                try typeName(allowHandle: true, allowUnion: true)
                // `resolved` marks a handle parameter whose state must be current before the handler runs; the
                // validator restricts it to handler parameters of handle types.
                if current.isIdentifier("resolved") { advanceKeyword() }
                newlines()
            }
            finishNode()
        } while match(.comma)
        try expect(.rightParen)
    }

    func parseModule() throws {
        startNode(.compilationUnit)
        separators()
        enterRecoveryPoint()
        do {
            if currentKind == .module {
                startNode(.moduleDeclaration)
                advance()
                newlines()
                module = try identifier()
                while match(.dot) { module += "." + (try identifier()) }
                if !module.split(separator: ".").allSatisfy({ $0.unicodeScalars.allSatisfy { GesLexer.lower($0) || GesLexer.digit($0) } }) { throw failure("Invalid module name.", previous) }
                finishNode()
            }
        } catch let error as Failure {
            try record(error)
            recover {
                synchronizeTopLevel()
                return true
            }
        }
        leaveRecoveryPoint()
        separators()
        // Imports precede every declaration but the module; one after another declaration is reported as late.
        importsAllowed = true
        while currentKind != .endOfFile {
            if fragment && !isImportStart() && !Self.declarationKinds.contains(currentKind) && !isHandleDefinitionStart() && !isExportStart() && currentKind != .illegal {
                try fragmentStatement()
                importsAllowed = false
                continue
            }
            let declarationStart = index
            enterRecoveryPoint()
            let isImport = current.isIdentifier("import")
            isLateImport = isImport && !importsAllowed
            importsAllowed = importsAllowed && (isImport || currentKind == .module)
            do { try declaration() } catch let error as Failure {
                try record(error)
                recover {
                    // A declaration that fails on its first token must still move on, or recovery would stop there again.
                    if index == declarationStart { advance() }
                    synchronizeTopLevel()
                    return true
                }
            }
            leaveRecoveryPoint()
        }
    }

    func fragmentStatement() throws {
        enterRecoveryPoint()
        do {
            try statement()
            if currentKind != .endOfFile && currentKind != .newLine && currentKind != .semicolon { throw failure("Expected a statement separator.") }
            separators()
        } catch let error as Failure {
            try record(error)
            recover { synchronizeStatement(until: .endOfFile) }
        }
        leaveRecoveryPoint()
    }

    // Keeps a syntax error, an ambiguous unit included, and continues; the nesting limit ends parsing.
    func record(_ error: Failure) throws {
        guard error.diagnostic.code != GesSyntaxDiagnostic.sourceNestingExceeded else { throw error }
        diagnostics.append(error.diagnostic)
    }

    static let declarationKinds: Set<GesTokenKind> = [.module, .constant, .record, .predicate, .function, .on]

    func synchronizeTopLevel() {
        while currentKind != .endOfFile {
            if Self.declarationKinds.contains(currentKind) || isExportStart() || isImportStart() && (previous.kind == .newLine || previous.kind == .semicolon || isImportEnd()) { return }
            advance()
        }
    }

    // Skips to the next statement; false when the block or the source ends first.
    func synchronizeStatement(until closing: GesTokenKind = .rightBrace) -> Bool {
        while currentKind != .endOfFile {
            if currentKind == closing { return false }
            if match(.semicolon) || match(.newLine) {
                separators()
                return true
            }
            advance()
        }
        return false
    }

    func declaration() throws {
        if current.isIdentifier("import") {
            startNode(.importDeclaration)
        } else if isHandleDefinitionStart() {
            startNode(.handleDefinition)
        } else if isChangeRequestHandlerStart() {
            startNode(.changeRequestHandler)
        } else if isExportStart() {
            startNode(.functionDefinition)
        } else {
            declarationNode()
        }
        if currentKind == .illegal {
            let token = take()
            throw failure("Illegal token '\(token.text)'.", token)
        }
        if match(.module) { throw failure("A module declaration must precede all other declarations and appear once.", previous) }
        if current.isIdentifier("import") {
            try importDeclaration()
        } else if match(.constant) {
            try constantDeclaration()
        } else if match(.record) {
            try recordDeclaration()
        } else if isHandleDefinitionStart() {
            try handleDeclaration()
        } else if isExportStart() {
            advanceKeyword()
            newlines()
            try routineDeclaration()
        } else if currentKind == .function || currentKind == .predicate {
            try routineDeclaration()
        } else if current.isIdentifier("export") {
            throw failure("Only a function can be exported: export function name(...)")
        } else if isChangeRequestHandlerStart() {
            try changeRequestHandlerDeclaration()
        } else {
            try handlerDeclaration()
        }
        finishNode()
        if currentKind != .endOfFile && currentKind != .newLine && currentKind != .semicolon { throw failure("Expected a declaration separator.") }
        separators()
    }

    // The next token, a line break included, where `peek` passes over line breaks.
    var nextToken: GesToken { tokens[min(index + 1, tokens.count - 1)] }

    // Whether an import certainly starts here: `import` with what it names on the same line. Only this form ends the recovery
    // of a declaration or stands in a fragment, where `import` may also be a name.
    func isImportStart() -> Bool {
        guard current.isIdentifier("import") else { return false }
        let next = nextToken
        if next.kind == .message || next.kind == .typeName || next.kind == .handleTypeName || next.kind.isSelector || next.isName && !next.isQuotedName { return true }
        return Self.isModuleSegment(next) && index + 2 < tokens.count && tokens[index + 2].kind == .dot
    }

    // `import` of a module, of names or of messages with their direction (specs/Language.md#imports). It ends at the line, but for a
    // list, which goes on after a comma. Whether the words fit the names is for the Compiler to decide.
    func importDeclaration() throws {
        advanceKeyword()
        if isLateImport { throw failure("An import must follow the module declaration and precede all other declarations.", previous) }
        if currentKind == .illegal { throw failure("Illegal token '\(current.text)'.") }
        if isImportDirection() { advanceKeyword() }
        if Self.isModuleSegment(current) {
            try importModule()
            if !isImportEnd() { throw failure("Expected the end of the import but found \(currentKind). An import names one module, and a direction stands before message names.") }
            return
        }

        try importItem()
        while match(.comma) {
            newlines()
            try importItem()
        }
        _ = matchWord("partial")
        if matchWord("leading") {
            try expect(.leftParen)
            repeat {
                guard current.isName || Self.labelKeywords.contains(currentKind) else { throw failure("Expected an identifier.") }
                advance()
                role(.parameter)
            } while match(.comma)
            try expect(.rightParen)
        }
        if matchWord("by") && !matchWord("name") { throw failure("Expected 'name' after 'by' but found \(currentKind).") }
        if matchWord("from") { try importModule() }
        if !isImportEnd() { throw failure("Expected the end of the import but found \(currentKind). After the names stand 'partial', 'leading (...)', 'by name' and 'from', in this order.") }
    }

    // Behind an unclosed parenthesis of an earlier declaration line ends are no tokens, so the line decides too.
    func isImportEnd() -> Bool { currentKind == .endOfFile || currentKind == .newLine || currentKind == .semicolon || previous.endLine < current.line }

    // `inbound` and `outbound` are directions only before a name with an uppercase letter or a sigil, so a module may be called that.
    func isImportDirection() -> Bool {
        guard current.isIdentifier("inbound") || current.isIdentifier("outbound") else { return false }
        let next = nextToken.kind
        return next == .message || next == .typeName || next == .handleTypeName || next.isSelector
    }

    func importItem() throws {
        if match(.message) {
            role(.messageName)
            return
        }
        if match(.typeName) || match(.handleTypeName) { return }
        guard currentKind.isSelector else { throw failure("Expected a module, message, type, handle type or extension namespace but found \(currentKind).") }
        let start = take()
        var last = start
        while match(.dot) {
            let dot = previous
            guard currentKind == .identifier || Self.intrinsicNames.contains(currentKind) else { throw failure("Expected extension function.") }
            let segment = take()
            if !Self.isContiguous(last, dot) || !Self.isContiguous(dot, segment) { throw failure("Extension names must be contiguous.", start) }
            last = segment
        }
    }

    func importModule() throws {
        repeat {
            guard Self.isModuleSegment(current) else { throw failure("Expected a module segment but found \(currentKind).") }
            advance()
        } while match(.dot)
    }

    // A segment of an imported module: any lowercase word, those of the language included, since schema sources have others.
    static func isModuleSegment(_ token: GesToken) -> Bool {
        guard let first = token.text.utf8.first, GesNames.lower(first), token.end - token.start == token.text.utf8.count else { return false }
        return GesNames.module(token.text)
    }

    func declarationNode() {
        switch currentKind {
        case .constant: startNode(.constantDefinition)
        case .record: startNode(.recordDefinition)
        case .predicate: startNode(.predicateDefinition)
        case .function: startNode(.functionDefinition)
        case .module: startNode(.moduleDeclaration)
        case .illegal: startNode(.error)
        default: startNode(.eventHandler)
        }
    }

    // `export` is a word only before `function` at the top level (specs/Language.md#exported-functions).
    func isExportStart() -> Bool { current.isIdentifier("export") && peekKind(1) == .function }

    // `handle @X of :R with id <key>` or `handle @X of :R keyed by @Root [with part <key>]` declares an internal handle type
    // (specs/Language.md#internal-stores).
    func isHandleDefinitionStart() -> Bool { current.isIdentifier("handle") && peekKind(1) == .handleTypeName }

    func handleDeclaration() throws {
        advanceKeyword()
        newlines()
        try expect(.handleTypeName)
        newlines()
        try expect(.of)
        newlines()
        try typeName()
        newlines()
        if matchWord("keyed") {
            try expectWord("by")
            newlines()
            try expect(.handleTypeName)
            guard peekKind(0) == .with && peek(1).isIdentifier("part") else { return }
            newlines()
            try expect(.with)
            try expectWord("part")
            try handleKeyType()
            return
        }
        try expect(.with)
        try expectWord("id")
        try handleKeyType()
    }

    // `:Number integer between <integer> and <integer>` or `:Text max <whole number>`.
    func handleKeyType() throws {
        newlines()
        let typeToken = current
        let name = try typeName()
        newlines()
        if name == "text" {
            try expect(.max)
            role(.keyword)
            try handleKeyBound(negative: false)
            return
        }
        guard name == "number" else { throw failure("A handle key is ':Number integer between' or ':Text max'.", typeToken) }
        try expectWord("integer")
        try expectWord("between")
        try handleKeyBound(negative: true)
        try expect(.operatorAnd)
        try handleKeyBound(negative: true)
    }

    func handleKeyBound(negative: Bool) throws {
        newlines()
        if negative { _ = match(.operatorMinus) }
        let bound = current
        if bound.kind != .float || !Self.isHandleKeyBound(bound.text) { throw failure("A handle key bound is a whole number.", bound) }
        advance()
    }

    // 1 to 19 ASCII digits without a leading zero.
    static func isHandleKeyBound(_ text: String) -> Bool {
        let digits = text.utf8
        guard (1...19).contains(digits.count), digits.first != UInt8(ascii: "0") || digits.count == 1 else { return false }
        return digits.allSatisfy { $0 >= UInt8(ascii: "0") && $0 <= UInt8(ascii: "9") }
    }

    func constantDeclaration() throws {
        guard currentKind == .constantReference else { throw failure("Expected constant name.") }
        let nameToken = take()
        try expect(.be)
        newlines()
        switch try expression(15).shape {
        case .number, .boolean, .quantity, .scalar, .negated: break
        case .negatedOther: throw failure("Expected numeric literal after '-'.", nameToken)
        case .none: throw failure("Expected scalar literal.", nameToken)
        }
    }

    func recordDeclaration() throws {
        try typeName()
        try expect(.`as`)
        newlines()
        try expect(.leftBrace)
        separators()
        while currentKind != .rightBrace {
            try recordField()
            _ = match(.comma)
            separators()
        }
        try expect(.rightBrace)
    }

    func recordField() throws {
        startNode(.recordField)
        let fieldStart = current
        let unlabeled = match(.underscore)
        if unlabeled { newlines() }
        _ = try fieldName()
        role(unlabeled ? .unlabeledField : .field)
        try expect(.colon)
        newlines()
        let list = try typeName(allowHandle: true, allowUnion: true) == "list" && match(.leftParen)
        let exact = try list && listElement()
        newlines()
        // On the next line, `clamped:` and `computed:` are the names of the next field.
        if current.isIdentifier("clamped") && peekKind() != .colon {
            if list { throw failure("A List field with an element type is not clamped.") }
            advanceKeyword()
            try expectWord("between")
            try fieldValue()
            try expect(.operatorAnd)
            try fieldValue()
            newlines()
        }
        let defaultStart = current
        let hasDefault = match(.`default`)
        if hasDefault {
            newlines()
            if exact && currentKind == .leftBracket && peekKind() == .rightBracket {
                throw failure("The default of a fixed List is its fill element, not an empty List.", defaultStart)
            }
            try fieldValue()
            newlines()
        }
        var computed = false
        if peekKind() != .colon && matchWord("computed") {
            if hasDefault { throw failure("Computed field cannot have a default.", defaultStart) }
            try expectWord("by")
            inFieldValue = true
            defer { inFieldValue = false }
            _ = try assemblyOrExpression()
            computed = true
        }
        if unlabeled && computed { throw failure("Computed field cannot be a parameter.", fieldStart) }
        finishNode()
    }

    // A bound or the default of a record field.
    func fieldValue() throws {
        inFieldValue = true
        defer { inFieldValue = false }
        _ = try expression(9)
    }

    // The element type and the optional bound of a `:List(T)` field after its `(`; true for `exactly`.
    func listElement() throws -> Bool {
        newlines()
        try typeName()
        newlines()
        try expect(.rightParen)
        var exact = false
        if match(.max) {
            role(.keyword)
        } else if matchWord("exactly") {
            exact = true
        } else {
            return false
        }
        let bound = current
        if bound.kind != .float || !Self.isListBound(bound.text) { throw failure("A List bound is a positive whole number of at most 12 digits.", bound) }
        advance()
        return exact
    }

    // 1 to 12 ASCII digits without a leading zero.
    static func isListBound(_ text: String) -> Bool {
        let digits = text.utf8
        guard (1...12).contains(digits.count), digits.first != UInt8(ascii: "0") else { return false }
        return digits.allSatisfy { $0 >= UInt8(ascii: "0") && $0 <= UInt8(ascii: "9") }
    }

    func routineDeclaration() throws {
        advance()
        _ = try identifier()
        role(.callable)
        try parameters()
        inFunction = true
        defer { inFunction = false }
        try callableBody()
    }

    func callableBody() throws {
        if peekKind(0) == .leftBrace {
            newlines()
            startNode(.block)
            advance()
            try statements()
            try expect(.rightBrace)
            finishNode()
            return
        }
        try expect(.be)
        newlines()
        _ = try assemblyOrExpression()
    }

    // `on changeRequest(request) for @Type { ... }` declares a change request handler (specs/Language.md#change-requests).
    func isChangeRequestHandlerStart() -> Bool { currentKind == .on && peek(1).isIdentifier("changeRequest") }

    func changeRequestHandlerDeclaration() throws {
        try expect(.on)
        newlines()
        advanceKeyword()
        newlines()
        try parameters()
        newlines()
        try expect(.`for`)
        newlines()
        try expect(.handleTypeName)
        newlines()
        startNode(.block)
        try expect(.leftBrace)
        let outer = inChangeRequest
        inChangeRequest = true
        defer { inChangeRequest = outer }
        try statements()
        try expect(.rightBrace)
        finishNode()
    }

    // Inside a change request handler, `accept` and `reject [#detail]` at the start of a statement decide the request;
    // elsewhere, and when another token follows on the line, they remain names.
    func isDecisionStatementStart() -> Bool {
        isDecision(at: index)
    }

    func isDecision(at position: Int) -> Bool {
        let word = tokens[position]
        guard inChangeRequest && word.kind == .identifier && (word.text == "accept" || word.text == "reject") else { return false }
        let next = tokens[min(position + 1, tokens.count - 1)].kind
        return next == .newLine || next == .semicolon || next == .rightBrace || next == .endOfFile || next == .tag && word.text == "reject"
    }

    func decisionStatement() {
        let reject = current.text == "reject"
        advanceKeyword()
        if reject && currentKind == .tag { advance() }
    }

    // Inside a change request handler, `refuse` starts a statement when an operand follows it on its line, as a verb does:
    // `refuse <entry> [at <place>] [with #detail]` (specs/Language.md#refusing-at-places). Elsewhere it remains a name.
    // `return` is a word at the start of a statement and a name everywhere else; the validator restricts it to functions and
    // predicates (specs/Language.md#return).
    func isReturnStatementStart() -> Bool { current.isIdentifier("return") }

    // The result starts on the line of its `return`; without one, the result is nothing.
    func returnStatement() throws {
        advanceKeyword()
        switch currentKind {
        case .newLine, .semicolon, .rightBrace, .endOfFile, .else: break
        default: _ = try expression()
        }
    }

    // `fail` is a word before a tag and otherwise a name outside functions and predicates; inside them, a name, a constant, a
    // parenthesis or a choice on its line makes it a word too (specs/Language.md#fail).
    func isFailStart() -> Bool { isFail(at: index) }

    func isFail(at position: Int) -> Bool {
        guard tokens[position].isIdentifier("fail") else { return false }
        let next = tokens[min(position + 1, tokens.count - 1)]
        switch next.kind {
        case .tag, .constantReference: return true
        case .identifier: return next.isQuotedName || !["then", "between", "where", "from", "at", "named"].contains(next.text)
        case .leftParen, .when: return inFunction
        default: return false
        }
    }

    // As a statement, the tag and the details are whole expressions, so `fail #a when x otherwise #b` chooses the tag.
    func failStatement() throws {
        advanceKeyword()
        _ = try expression()
        guard match(.with) else { return }
        newlines()
        _ = try expression()
    }

    // `try` is a word at the start of a statement before `let` or an operand on its line, and a name everywhere else.
    func isTryStatementStart() -> Bool { isTry(at: index) }

    func isTry(at position: Int) -> Bool {
        guard tokens[position].isIdentifier("try") else { return false }
        let next = tokens[min(position + 1, tokens.count - 1)]
        switch next.kind {
        case .let, .transaction, .emit, .publish, .identifier, .float, .percentage, .unitNumber: return true
        case .leftParen, .leftBracket, .operatorMinus, .has: return false
        default: return Self.extensionOperandKinds.contains(next.kind)
        }
    }

    // `try let x be E on failure [as reason[, details]] { … }` and `try E on failure … { … }` (specs/Language.md#try). A transaction
    // or a send is read here too, so that the validator can name what is wrong with it.
    func tryStatement() throws {
        advanceKeyword()
        switch currentKind {
        case .let: try triedStatement(.letStatement)
        case .transaction: try triedStatement(.transactionBlock)
        case .emit: try triedStatement(.emitStatement)
        case .publish: try triedStatement(.publishStatement)
        default: _ = try expression()
        }
        newlines()
        try expect(.on)
        newlines()
        try expectWord("failure")
        newlines()
        if match(.as) {
            newlines()
            _ = try identifier()
            role(.failureBinding)
            if match(.comma) {
                newlines()
                _ = try identifier()
                role(.failureBinding)
            }
            newlines()
        }
        guard currentKind == .leftBrace else { throw failure("Expected '{' but found \(currentKind).") }
        try body()
    }

    func triedStatement(_ kind: GesSyntaxNodeKind) throws {
        startNode(kind)
        try statementCore()
        finishNode()
    }

    func isRefusalStatementStart() -> Bool { isRefusal(at: index) }

    func isRefusal(at position: Int) -> Bool {
        inChangeRequest && tokens[position].kind == .identifier && tokens[position].text == "refuse" && Self.verbOperandKinds.contains(tokens[position + 1].kind)
    }

    // The place names fields of the state from the handler's type on; each index is an expression.
    func refusalStatement() throws {
        advanceKeyword()
        _ = try expression(before: "at")
        if matchWord("at") {
            newlines()
            repeat {
                try expect(.identifier)
                role(.member)
                guard match(.leftBracket) else { continue }
                newlines()
                _ = try expression()
                newlines()
                try expect(.rightBracket)
            } while match(.dot)
        }
        guard match(.with) else { return }
        newlines()
        try expect(.tag)
    }

    func handlerDeclaration() throws {
        try expect(.on)
        newlines()
        guard currentKind == .message || currentKind == .identifier && GesNames.systemEndpoint(current.text) else { throw failure("Expected message name.") }
        advance()
        role(.messageName)
        if currentKind == .`as` {
            startNode(.parameter)
            advance()
            newlines()
            _ = try identifier()
            role(.parameter)
            finishNode()
        } else if currentKind == .leftParen {
            try parameters()
        }
        while true {
            newlines()
            guard currentKind == .matching || currentKind == .without else { break }
            startNode(.handlerTagFilter)
            advance()
            repeat {
                newlines()
                guard currentKind == .tag else { throw failure("Expected tag literal.") }
                advance()
                newlines()
                while match(.operatorCollectionUnion) {
                    newlines()
                    guard currentKind == .tag else { throw failure("Expected tag literal.") }
                    advance()
                    newlines()
                }
            } while match(.comma)
            finishNode()
        }
        startNode(.block)
        try expect(.leftBrace)
        try statements()
        try expect(.rightBrace)
        finishNode()
    }

    // A block's statements up to its closing brace; an error resumes at the next statement of the same block.
    func statements() throws {
        separators()
        while currentKind != .rightBrace {
            if currentKind == .endOfFile {
                try record(failure("Expected '}' before end of input."))
                return
            }
            enterRecoveryPoint()
            do {
                try statement()
                if currentKind != .rightBrace && currentKind != .newLine && currentKind != .semicolon { throw failure("Expected a statement separator.") }
                separators()
            } catch let error as Failure {
                try record(error)
                if !recover({ synchronizeStatement() }) {
                    leaveRecoveryPoint()
                    return
                }
            }
            leaveRecoveryPoint()
        }
    }

    func body() throws {
        if statementDepth >= 32 { throw failure("Statement nesting limit exceeded.", code: GesSyntaxDiagnostic.sourceNestingExceeded) }
        statementDepth += 1
        defer { statementDepth -= 1 }
        newlines()
        if currentKind == .leftBrace {
            startNode(.block)
            advance()
            try statements()
            try expect(.rightBrace)
            finishNode()
            return
        }
        try statement()
    }

    // Nested blocks recurse through `statement`, `body` and `statements`, so each statement form parses in its own
    // function, as nested expressions do.
    func statement() throws {
        if current.isIdentifier("asm") {
            startNode(.assemblyBlock)
        } else if isDecisionStatementStart() {
            startNode(.decisionStatement)
        } else if isRefusalStatementStart() {
            startNode(.refusalStatement)
        } else if isReturnStatementStart() {
            startNode(.returnStatement)
        } else if isFailStart() {
            startNode(.failStatement)
        } else if isTryStatementStart() {
            startNode(.tryStatement)
        } else if currentKind == .keywordRandom && peekKind() == .with {
            startNode(.seededRandomStatement)
        } else if isVerbStatementStart() {
            startNode(.verbStatement)
        } else {
            switch currentKind {
            case .transaction: startNode(.transactionBlock)
            case .emit: startNode(.emitStatement)
            case .publish: startNode(.publishStatement)
            case .`let`: startNode(.letStatement)
            case .`if`: startNode(.ifStatement)
            case .`for`: startNode(.forStatement)
            default: startNode(.expressionStatement)
            }
        }
        try statementCore()
        finishNode()
    }

    func statementCore() throws {
        let start = index
        if matchWord("asm") {
            try assemblyBlock()
        } else if isDecisionStatementStart() {
            decisionStatement()
        } else if isRefusalStatementStart() {
            try refusalStatement()
        } else if isReturnStatementStart() {
            try returnStatement()
        } else if isFailStart() {
            try failStatement()
        } else if isTryStatementStart() {
            try tryStatement()
        } else if currentKind == .emit || currentKind == .publish {
            if peek().isIdentifier("after") || peek().isIdentifier("every") || peek().kind == .on {
                advance()
                // As in C#, the send node starts at `after`, after any line break.
                newlines()
                _ = try sendExpression(start, mark())
                return
            }
            try publishStatement()
        } else if match(.`let`) {
            _ = try identifier()
            role(.letBinding)
            try expect(.be)
            if peekKind(0) == .transaction {
                newlines()
                startNode(.transactionBlock)
                try transactionBlock()
                finishNode()
                return
            }
            _ = try assemblyOrExpression()
        } else if match(.`if`) {
            try conditionStatement()
        } else if match(.`for`) {
            try forClause()
        } else if currentKind == .keywordRandom && peekKind() == .with {
            advance()
            newlines()
            try expect(.with)
            _ = try expression()
            try body()
        } else if currentKind == .transaction {
            try transactionBlock()
        } else if isVerbStatementStart() {
            try verbStatement()
        } else {
            _ = try expression()
        }
    }

    // `transaction [overwrite] [keyed by key] { … }`: the statements of one transaction (specs/Language.md#transactions).
    func transactionBlock() throws {
        try expect(.transaction)
        newlines()
        _ = matchWord("overwrite")
        newlines()
        if matchWord("keyed") {
            try expectWord("by")
            newlines()
            _ = try expression()
            newlines()
        }
        guard currentKind == .leftBrace else { throw failure("Expected '{' but found \(currentKind).") }
        if statementDepth >= 32 { throw failure("Statement nesting limit exceeded.", code: GesSyntaxDiagnostic.sourceNestingExceeded) }
        statementDepth += 1
        defer { statementDepth -= 1 }
        startNode(.block)
        advance()
        try statements()
        try expect(.rightBrace)
        finishNode()
    }

    // The verbs of a transaction are contextual: a verb word starts a verb statement only when an operand follows it on the
    // same line, so a variable named like a verb still reads as an expression.
    func isVerbStatementStart() -> Bool { isVerb(at: index) }

    func isVerb(at position: Int) -> Bool {
        guard tokens[position].kind == .identifier && Self.isVerbWord(tokens[position]) else { return false }
        return Self.verbOperandKinds.contains(tokens[position + 1].kind)
    }

    // Whether the line break ahead ends an extension call without arguments: the next line starts a statement other than an
    // expression, a declaration or the next field of a record, which no argument and no operator starts.
    func isLineBreakBeforeStatement() -> Bool {
        if currentKind != .newLine { return false }
        var position = index
        while tokens[position].kind == .newLine { position += 1 }
        let first = tokens[position]
        switch first.kind {
        case .`let`, .`if`, .`for`, .emit, .publish, .on, .constant, .record, .predicate, .function, .module: return true
        case .transaction: return peekKind(1) != .colon
        case .keywordRandom: return peekKind(1) == .with
        default:
            if isVerb(at: position) || isDecision(at: position) || isRefusal(at: position) || isFail(at: position) || isTry(at: position) { return true }
            if first.isIdentifier("return") && peekKind(1) != .colon { return true }
            if first.isIdentifier("asm") && peekKind(1) == .leftBrace || first.isIdentifier("handle") && peekKind(1) == .handleTypeName { return true }
            if first.isIdentifier("export") && peekKind(1) == .function { return true }
            return isRecordFieldAhead(first)
        }
    }

    // Whether the line break ahead ends the test `is value`: the next line neither continues the test with `or less` or
    // `or more` nor its expression with an operator or whatever else may stand behind an expression, none of which starts a
    // statement (specs/Language.md#tests-at-the-end-of-a-line).
    func isLineBreakAfterTest() -> Bool {
        if currentKind != .newLine { return false }
        let first = peek(0)
        if (first.kind == .identifier || Self.labelKeywords.contains(first.kind)) && peekKind(1) == .colon { return isRecordFieldAhead(first) }
        if let wordAfterValue, first.isIdentifier(wordAfterValue) { return false }
        return !Self.testContinuationKinds.contains(first.kind)
    }

    static let testContinuationKinds: Set<GesTokenKind> = [
        .operatorOr, .operatorAnd, .operatorXor, .operatorEqual, .operatorNotEqual, .operatorImplication, .operatorCollectionUnion, .operatorCollectionIntersect,
        .zip, .`default`, .`is`, .`as`, .has, .`in`, .notIn, .starts, .ends, .when, .comma, .with, .to,
    ]

    // In the value of a record field, `name: :Type` on the next line is a field. A type name with a parenthesis is a type only for a
    // List or Quantity; elsewhere it builds the value of a labeled argument.
    func isRecordFieldAhead(_ name: GesToken) -> Bool {
        guard inFieldValue && (name.kind == .identifier || Self.labelKeywords.contains(name.kind)) && peekKind(1) == .colon else { return false }
        let type = peek(2)
        return type.kind == .handleTypeName || type.kind == .typeName && (peekKind(3) != .leftParen || type.text == ":List" || type.text == ":Quantity")
    }

    static let verbOperandKinds: Set<GesTokenKind> = [
        .handleTypeName, .identifier, .float, .unitNumber, .percentage, .text, .true, .false, .nothing, .tag, .typeName, .constantReference, .operatorMinus,
        .mathConstantPi, .mathConstantE, .mathConstantTau, .mathConstantInfinity,
    ]

    static func isVerbWord(_ token: GesToken) -> Bool {
        switch token.text {
        case "set", "add", "subtract", "scale", "raise", "lower", "append", "remove": true
        default: false
        }
    }

    func verbStatement() throws {
        let verb = current.text
        advanceKeyword()
        switch verb {
        case "set":
            try verbPath()
            try expect(.to)
            try verbValue()
        case "add", "append":
            try verbValue()
            try expect(.to)
            try verbPath()
        case "subtract":
            newlines()
            _ = try expression(before: "from")
            try expectWord("from")
            try verbPath()
        case "scale":
            try verbPath()
            try expectWord("by")
            try verbValue()
        case "raise", "lower":
            try verbPath()
            try expect(.to)
            try expectWord("at")
            try expectWord(verb == "raise" ? "least" : "most")
            try verbValue()
        default:
            // `first` and `from` are read on one line; `first` alone, or before a line break, is the entry's binding.
            if current.isIdentifier("first") && tokens[index + 1].isIdentifier("from") {
                advanceKeyword()
                try expectWord("from")
            }
            try verbPath()
        }
    }

    func verbPath() throws {
        newlines()
        _ = try expression(15)
    }

    func verbValue() throws {
        newlines()
        _ = try expression()
    }

    func publishStatement() throws {
        advance()
        newlines()
        if currentKind == .message {
            startNode(.messageExpression)
            let messageStart = index
            advance()
            role(.messageName)
            if currentKind == .leftParen { try arguments() }
            _ = finishNode(try node(messageStart))
        } else {
            _ = try expression()
        }
        if currentKind == .with {
            startNode(.tagClause)
            advance()
            repeat { _ = try expression() } while match(.comma)
            finishNode()
        }
    }

    func conditionStatement() throws {
        var conditions = 0
        repeat {
            newlines()
            if currentKind == .leftBrace && conditions > 0 { break }
            startNode(.ifCondition)
            if match(.`let`) {
                _ = try identifier()
                role(.conditionBinding)
                try expect(.be)
            }
            _ = try expression()
            conditions += 1
            finishNode()
            newlines()
        } while match(.semicolon)
        try body()
        if peekKind(0) == .`else` {
            newlines()
            startNode(.elseClause)
            try expect(.`else`)
            try body()
            finishNode()
        }
    }

    func forClause() throws {
        _ = try bindingNames(.loopBinding)
        newlines()
        let range = current.isIdentifier("from")
        if range {
            startNode(.rangeExpression)
            advanceKeyword()
            _ = finishNode(try forSource(range: true))
        } else {
            _ = try forSource(range: false)
        }
        newlines()
        if isForClauseStart(requireSourceContext: false) {
            if statementDepth >= 32 { throw failure("Statement nesting limit exceeded.", code: GesSyntaxDiagnostic.sourceNestingExceeded) }
            // `and item in ...` continues with a nested for statement.
            startNode(.forStatement)
            advance()
            newlines()
            statementDepth += 1
            defer { statementDepth -= 1 }
            try forClause()
            finishNode()
            return
        }
        try body()
    }

    func forSource(range: Bool) throws -> Expression {
        let saved = forSourceDepth
        forSourceDepth = delimiterDepth
        defer { forSourceDepth = saved }
        if range { return try rangeExpression(previousIndex) }
        try expect(.`in`)
        newlines()
        if current.isIdentifier("from") { throw failure("Direct range requires 'from'.") }
        return try expression()
    }

    func isForClauseStart(requireSourceContext: Bool = true) -> Bool {
        if requireSourceContext && forSourceDepth != delimiterDepth || currentKind != .operatorAnd { return false }
        var offset = 1

        func binding() -> Bool {
            let token = peek(offset)
            offset += 1
            return token.isName
        }

        guard binding() else { return false }
        while peekKind(offset) == .comma {
            offset += 1
            guard binding() else { return false }
        }
        return peekKind(offset) == .in || peek(offset).isIdentifier("from")
    }

    func bindingNames(_ binding: GesSyntaxRole) throws -> Int {
        _ = try identifier()
        role(binding)
        var count = 1
        while match(.comma) {
            newlines()
            _ = try identifier()
            role(binding)
            count += 1
        }
        return count
    }

    // A single token, which contains no expression.
    func leaf(_ start: Int, shape: Shape = .none) -> Expression { .init(depth: 1, start: start, end: previousIndex, shape: shape) }

    // A node ranging from `start` to the previous token, one level deeper than its deepest contained expression, as in
    // C#. The expressions completed since `start` are the node's descendants: their depths are popped here.
    func node(_ start: Int, shape: Shape = .none) throws -> Expression {
        var deepest = 0
        while let last = completedDepths.last, last.start >= start {
            deepest = max(deepest, last.depth)
            completedDepths.removeLast()
        }
        if deepest + 1 > 32 { throw nestingLimit(start, previousIndex) }
        return .init(depth: deepest + 1, start: start, end: previousIndex, shape: shape)
    }

    // A node with exactly the range of `node`, one level deeper.
    func ranged(_ node: Expression) throws -> Expression {
        let depth = node.depth + 1
        if depth > 32 { throw nestingLimit(node.start, node.end) }
        return .init(depth: depth, start: node.start, end: node.end)
    }

    // From the start of `first` to the end of `last`, or to the previous token without `last`.
    func combined(_ first: Expression, _ last: Expression? = nil) throws -> Expression {
        let depth = max(first.depth, last?.depth ?? 0) + 1
        let end = last?.end ?? previousIndex
        if depth > 32 { throw nestingLimit(first.start, end) }
        return .init(depth: depth, start: first.start, end: end)
    }
}
