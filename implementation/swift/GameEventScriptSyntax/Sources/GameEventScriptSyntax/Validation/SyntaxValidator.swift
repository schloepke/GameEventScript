// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Checks the rules of one source that need no other source, store or runtime: the spelling of names and labels,
/// repeated parameters, arguments, fields and bindings, shadowing, variables without a visible binding, the forms of
/// system endpoints and removed type names.
/// The diagnostics come in source order, at one position in the order of the checks.
@_spi(Syntax) public enum GesSyntaxValidator {
    static let invalidIdentifierCase = "validate.invalidIdentifierCase"
    static let invalidMessageCase = "validate.invalidMessageCase"
    static let invalidTypeConstructor = "validate.invalidTypeConstructor"
    static let duplicateVariable = "validate.duplicateVariable"
    static let duplicateType = "validate.duplicateType"
    static let shadowedVariable = "validate.shadowedVariable"
    static let duplicateDefinitionParameter = "validate.duplicateDefinitionParameter"
    static let duplicateHandlerParameter = "validate.duplicateHandlerParameter"
    static let duplicatePublishArgument = "validate.duplicatePublishArgument"
    static let unresolvedVariable = "validate.unresolvedVariable"
    static let invalidTagFilter = "validate.invalidTagFilter"
    static let verbOutsideTransaction = "validate.verbOutsideTransaction"
    static let forbiddenInTransaction = "validate.forbiddenInTransaction"
    static let boundEntryArgument = "validate.boundEntryArgument"
    static let forbiddenInChangeRequest = "validate.forbiddenInChangeRequest"
    static let undecidedChangeRequest = "validate.undecidedChangeRequest"
    static let invalidChangeRequestHandler = "validate.invalidChangeRequestHandler"
    static let functionEffect = "validate.functionEffect"
    static let returnOutsideFunction = "validate.returnOutsideFunction"
    static let unreachableStatement = "validate.unreachableStatement"
    static let failOutsideFunction = "validate.failOutsideFunction"
    static let invalidTry = "validate.invalidTry"
    static let invalidPredicate = "validate.invalidPredicate"

    /// Where a name stands.
    @_spi(Syntax) public struct Position: Hashable, Sendable {
        let line: Int
        let column: Int

        @_spi(Syntax) public init(line: Int, column: Int) {
            self.line = line
            self.column = column
        }
    }

    /// The validation diagnostics of a source, in source order. The error nodes of one with syntax errors report nothing, and what one of
    /// them may explain is left out.
    @_spi(Syntax) public static func validate(_ tree: GesSyntaxTree) -> [GesSyntaxDiagnostic] { Walker(tree).run() }

    /// Also adds the positions of the variables and of the targets of calls that name no visible binding to `unbound`, with true for those
    /// that a syntax error may explain; a variable that a broken statement may bind counts as one too.
    @_spi(Syntax) public static func validate(_ tree: GesSyntaxTree, unbound: inout [Position: Bool]) -> [GesSyntaxDiagnostic] {
        let walker = Walker(tree)
        let found = walker.run()
        unbound = walker.unbound
        return found
    }

    /// Whether an instruction of inline assembly draws from the host's random generator or changes it.
    @_spi(Syntax) public static func isRandomInstruction(_ name: String) -> Bool {
        ["Chance", "RandomTake", "RandomTakeFloat", "RandomPush", "RandomPushConstant", "RandomPop", "CreateDice", "OneRandom", "TakeRandom", "OneWeighted", "TakeWeighted", "Shuffle"].contains(name)
    }

    // A scope of the binding rules: a let binding repeats only within its own scope, and a binding shadows any visible one.
    final class Scope {
        let parent: Scope?
        private var names: Set<String> = []

        init(_ parent: Scope? = nil) { self.parent = parent }

        func declare(_ name: String) { names.insert(name) }

        func containsCurrent(_ name: String) -> Bool { names.contains(name) }

        func containsVisible(_ name: String) -> Bool {
            var scope: Scope? = self
            while let current = scope {
                if current.names.contains(name) { return true }
                scope = current.parent
            }
            return false
        }

        func containsInAncestor(_ name: String) -> Bool { parent?.containsVisible(name) == true }
    }

    typealias Anchor = (start: Int, end: Int)
    typealias Parameter = (node: GesSyntaxNode, name: Int, labeled: Bool, messageName: Bool)

    // Walks the declarations of one tree; the recursion over expressions stays in small functions.
    final class Walker {
        let tree: GesSyntaxTree
        let tokens: [GesToken]
        let roles: [GesSyntaxRole]
        var found: [(diagnostic: GesSyntaxDiagnostic, line: Int, column: Int, order: Int)] = []
        private(set) var unbound: [Position: Bool] = [:]
        var module = ""
        // The transaction blocks around the current statement; a block admits no send, cancel or nested block.
        var transactionDepth = 0
        // Whether the current statement is in a change request handler, whose forbidden statements report only that.
        var changeRequest = false
        // Whether the walk is in a function, a predicate or a record, where effects report only that.
        var effectFree = false
        // Whether the walk is in the body of a function or a predicate, which `fail` ends.
        var callable = false
        // What syntax errors leave unknown about the current declaration, nil without one in or beside it.
        var broken: GesBrokenDeclaration?

        init(_ tree: GesSyntaxTree) {
            self.tree = tree
            tokens = tree.tokens
            roles = tree.roles
        }

        func run() -> [GesSyntaxDiagnostic] {
            module = tree.moduleName
            for (index, declaration) in tree.root.children.enumerated() {
                broken = GesBrokenDeclaration(tree, at: index)
                switch declaration.kind {
                case .recordDefinition: record(declaration)
                case .predicateDefinition: callable(declaration, "Predicate", .predicate)
                // An exported function starts with the word `export`.
                case .functionDefinition: callable(declaration, "Function", .function, exported: tokens[declaration.firstToken].kind != .function)
                case .eventHandler: handler(declaration)
                case .changeRequestHandler: changeRequestHandler(declaration)
                default: break
                }
            }
            found.sort {
                if $0.line != $1.line { return $0.line < $1.line }
                if $0.column != $1.column { return $0.column < $1.column }
                return $0.order < $1.order
            }
            return found.map(\.diagnostic)
        }

        // MARK: Diagnostics

        func report(_ code: String, _ message: String, _ symbol: String?, _ kind: GesSyntaxSymbolKind, _ anchor: Anchor) {
            if broken != nil && Self.dependsOnBlocks(code) { return }
            // A node without a range of its own reports at the whole source.
            let anchor: Anchor = anchor.start < 0 ? (0, tokens.count > 1 ? tokens.count - 2 : 0) : anchor
            let start = tokens[anchor.start]
            let end = tokens[anchor.end]
            let diagnostic = GesSyntaxDiagnostic(
                code: code,
                message: message,
                line: start.line,
                column: start.column,
                endLine: end.endLine,
                endColumn: end.endColumn,
                moduleName: module,
                symbol: symbol?.isEmpty == false ? symbol : nil,
                symbolKind: kind
            )
            found.append((diagnostic, start.line, start.column, found.count))
        }

        // Whether a finding depends on the block a statement stands in, which nobody knows beside a syntax error.
        static func dependsOnBlocks(_ code: String) -> Bool {
            [
                duplicateVariable, shadowedVariable, unreachableStatement, functionEffect, returnOutsideFunction, failOutsideFunction, verbOutsideTransaction, forbiddenInTransaction, forbiddenInChangeRequest,
                undecidedChangeRequest,
            ].contains(code)
        }

        // The messages are autoclosures, so a valid name builds none.
        func identifierCase(_ name: String, _ message: @autoclosure () -> String, _ symbol: String, _ kind: GesSyntaxSymbolKind, _ anchor: Anchor) {
            if !GesNames.identifier(name) { report(invalidIdentifierCase, message(), symbol, kind, anchor) }
        }

        func callableCase(_ name: String, _ message: @autoclosure () -> String, _ symbol: String, _ kind: GesSyntaxSymbolKind, _ anchor: Anchor) {
            if !GesNames.plain(name) { report(invalidIdentifierCase, message(), symbol, kind, anchor) }
        }

        func labelCase(_ name: String, _ message: @autoclosure () -> String, _ symbol: String, _ kind: GesSyntaxSymbolKind, _ anchor: Anchor) {
            if !GesNames.plain(name) { report(invalidIdentifierCase, message(), symbol, kind, anchor) }
        }

        func messageCase(_ name: String, _ message: @autoclosure () -> String, _ symbol: String, _ kind: GesSyntaxSymbolKind, _ anchor: Anchor) {
            if !GesNames.type(name) { report(invalidMessageCase, message(), symbol, kind, anchor) }
        }

        func shadow(_ name: String, _ anchor: Anchor) {
            report(shadowedVariable, "Binding '\(name)' shadows a binding from an enclosing scope", name, .variable, anchor)
        }

        // Integer and float are numeric checks or casts, never type references.
        func removedType(_ typeName: String, _ anchor: Anchor) {
            let message: String? =
                switch typeName {
                case "optional": "Type ':optional' is not supported; use nothing to represent absence."
                case "set": "Type ':set' is not supported; use lists or key-only maps."
                case "uuid": "Type ':Uuid' is not supported; use ':Text' or ':Number' ids in scripts."
                case "Integer", "Float": "Type ':\(typeName)' is not a type; use 'as :Number' to convert or 'is integer' / 'is fractional' to check."
                case "ref": "Type ':ref' is not supported."
                default: nil
                }
            if let message { report(invalidTypeConstructor, message, typeName, .type, anchor) }
        }

        // MARK: Tree access

        func text(_ token: Int) -> String { tokens[token].text }

        // The tokens of a node from its first to its last.
        func span(_ node: GesSyntaxNode) -> Anchor { (node.firstToken, node.endToken - 1) }

        // The diagnostic range of an expression node.
        func range(_ node: GesSyntaxNode) -> Anchor { (node.rangeStart, node.rangeEnd) }

        // The diagnostic range of an expression node, or every token of a statement, which has none.
        func anchor(_ node: GesSyntaxNode) -> Anchor { node.rangeStart < 0 ? span(node) : range(node) }

        func ownTokens(_ node: GesSyntaxNode, _ role: GesSyntaxRole) -> [Int] {
            var result: [Int] = []
            var child = 0
            for token in node.firstToken..<node.endToken {
                while child < node.children.count && node.children[child].endToken <= token { child += 1 }
                if child < node.children.count && node.children[child].firstToken <= token { continue }
                if roles[token] == role { result.append(token) }
            }
            return result
        }

        func ownToken(_ node: GesSyntaxNode, _ role: GesSyntaxRole) -> Int { ownTokens(node, role).first ?? -1 }

        func child(_ node: GesSyntaxNode, _ kind: GesSyntaxNodeKind) -> GesSyntaxNode? { node.children.first { $0.kind == kind } }

        static let nonExpressions: Set<GesSyntaxNodeKind> = [
            .typeReference, .argument, .tagClause, .choiceBranch, .collectionSelector, .mapEntry, .objectPattern, .objectPatternEntry, .dicePattern, .parameter, .parameterList,
            .block, .error,
        ]

        func isExpression(_ node: GesSyntaxNode) -> Bool { !Self.nonExpressions.contains(node.kind) }

        // Calls `visit` with each element of a node in source order: a child node, or an own token.
        func elements(_ node: GesSyntaxNode, from first: Int? = nil, before limit: Int? = nil, _ visit: (GesSyntaxNode?, Int) -> Void) {
            var child = 0
            var token = node.firstToken
            let end = min(limit ?? node.endToken, node.endToken)
            while token < end {
                if child < node.children.count && node.children[child].firstToken == token {
                    let element = node.children[child]
                    child += 1
                    if first.map({ element.firstToken > $0 }) ?? true { visit(element, token) }
                    token = element.endToken
                    continue
                }
                if first.map({ token > $0 }) ?? true { visit(nil, token) }
                token += 1
            }
        }

        // MARK: Declarations

        func record(_ node: GesSyntaxNode) {
            let reference = child(node, .typeReference)!
            let written = String(text(reference.firstToken).dropFirst())
            let typeName = GesSyntaxValidator.canonicalTypeName(written)
            removedType(typeName, span(node))
            // A built-in type, such as `:Tag` or `:Quantity(m)`, already defines its name.
            if typeName != written || reference.endToken > reference.firstToken + 1 { report(duplicateType, "Type ':\(written)' is a built-in type", written, .type, span(node)) }
            effects(node, "A record's computed fields, defaults and bounds")
            effectFree = true
            defer { effectFree = false }
            var fields: [(node: GesSyntaxNode, name: String)] = []
            let scope = Scope()
            for field in node.children where field.kind == .recordField {
                var nameToken = ownToken(field, .field)
                if nameToken < 0 { nameToken = ownToken(field, .unlabeledField) }
                fields.append((field, text(nameToken)))
                scope.declare(text(nameToken))
            }
            for (index, (field, name)) in fields.enumerated() {
                labelCase(name, "Field names must start with a lowercase ASCII letter and contain only ASCII letters or digits", name, .variable, span(field))
                if fields[..<index].contains(where: { $0.name == name }) {
                    report(duplicateVariable, "Record ':\(typeName)' declares field '\(name)' more than once", name, .variable, span(field))
                }
                elements(field, scope, validate: true, shadow: true)
            }
        }

        func parameters(_ list: GesSyntaxNode?) -> [Parameter] {
            guard let list else { return [] }
            return list.children.filter { $0.kind == .parameter }.map { parameter in
                let name = ownToken(parameter, .parameter)
                return name >= 0 ? (parameter, name, true, false) : (parameter, ownToken(parameter, .unlabeledParameter), false, false)
            }
        }

        func checkParameters(_ parameters: [Parameter], _ kind: String, _ name: String, _ symbolKind: GesSyntaxSymbolKind, _ duplicateCode: String) {
            for parameter in parameters {
                let local = text(parameter.name)
                let anchor = parameter.messageName ? (parameter.name, parameter.node.endToken - 1) : span(parameter.node)
                identifierCase(local, "\(kind) '\(name)' declares an invalid parameter name '\(local)'", name, symbolKind, anchor)
                if parameter.labeled { labelCase(local, "\(kind) '\(name)' declares an invalid external parameter label '\(local)'", name, symbolKind, anchor) }
            }
            var seen: Set<String> = []
            var reported: Set<String> = []
            for parameter in parameters {
                let local = text(parameter.name)
                if seen.insert(local).inserted || !reported.insert(local).inserted { continue }
                report(duplicateCode, "\(kind) '\(name)' declares parameter '\(local)' more than once", name, symbolKind, parameter.messageName ? (parameter.name, parameter.node.endToken - 1) : span(parameter.node))
            }
        }

        func callable(_ node: GesSyntaxNode, _ kind: String, _ symbolKind: GesSyntaxSymbolKind, exported: Bool = false) {
            let name = text(ownToken(node, .callable))
            callableCase(name, "\(kind) names must start with a lowercase ASCII letter and contain only ASCII letters or digits", name, symbolKind, span(node))
            // `x is failure` asks for a failure, so no test could call such a predicate.
            if name == "failure" && symbolKind == .predicate { report(invalidPredicate, "A predicate cannot be named 'failure'; 'is failure' asks for a failure", name, symbolKind, span(node)) }
            let parameters = self.parameters(child(node, .parameterList))
            checkParameters(parameters, kind, name, symbolKind, duplicateDefinitionParameter)
            let scope = Scope()
            for parameter in parameters { scope.declare(text(parameter.name)) }
            // Only the application calls an exported function, which may do what a handler may.
            if !exported { effects(node, kind == "Function" ? "A function" : "A predicate") }
            effectFree = !exported
            callable = true
            defer {
                effectFree = false
                callable = false
            }
            guard let block = child(node, .block) else { return elements(node, scope, validate: true, shadow: true) }
            let shadow = Scope()
            for parameter in parameters { shadow.declare(text(parameter.name)) }
            statements(block, scope, shadow)
        }

        // Reports the outermost statements and expressions that send, change timers or subscriptions or write stores, which only
        // a handler does (specs/Language.md#functions-and-predicates).
        func effects(_ node: GesSyntaxNode, _ owner: String) {
            for child in node.children {
                let effect: String?
                switch child.kind {
                case .transactionBlock, .verbStatement: effect = "write stores"
                case .emitStatement, .publishStatement, .sendExpression: effect = "send messages"
                case .cancelExpression: effect = "cancel sends"
                case .subscribeExpression: effect = "subscribe"
                default: effect = nil
                }
                if let effect {
                    self.effect(owner, effect, anchor(child))
                } else if child.kind == .assemblyBlock {
                    assemblyEffects(child, owner)
                } else {
                    effects(child, owner)
                }
            }
        }

        // The instructions of an assembly block with an effect, each at its name.
        func assemblyEffects(_ node: GesSyntaxNode, _ owner: String) {
            for token in instructions(node) { if let effect = assemblyEffect(token) { self.effect(owner, effect, (token, token)) } }
        }

        // The names of the instructions of an assembly block.
        func instructions(_ node: GesSyntaxNode) -> [Int] {
            var result: [Int] = []
            var child = 0
            for token in node.firstToken..<node.endToken {
                while child < node.children.count && node.children[child].endToken <= token { child += 1 }
                if child < node.children.count && node.children[child].firstToken <= token { continue }
                if roles[token] == .opcode || tokens[token].kind == .emit || tokens[token].kind == .publish { result.append(token) }
            }
            return result
        }

        func assemblyEffect(_ token: Int) -> String? {
            let name = text(token)
            if name == "CancelTimers" { return "cancel sends" }
            if name == "Subscribe" || name == "Unsubscribe" { return "subscribe" }
            return tokens[token].kind == .emit || tokens[token].kind == .publish || name.hasPrefix("Emit") || name.hasPrefix("Publish") ? "send messages" : nil
        }

        func effect(_ owner: String, _ effect: String, _ anchor: Anchor) {
            report(functionEffect, "\(owner) cannot \(effect); only a handler has effects", nil, .variable, anchor)
        }

        func handler(_ node: GesSyntaxNode) {
            let message = text(ownToken(node, .messageName))
            let asParameter = child(node, .parameter)
            let parameters = asParameter.map { [($0, ownToken($0, .parameter), false, true)] } ?? self.parameters(child(node, .parameterList))
            checkTagFilters(node, message)
            if message == "initialization" {
                if asParameter != nil || !parameters.isEmpty {
                    report(invalidMessageCase, "System endpoint 'initialization' must use parameterless syntax", message, .handler, span(node))
                } else if child(node, .handlerTagFilter) != nil {
                    report(invalidMessageCase, "System endpoint 'initialization' cannot use tag filters", message, .handler, span(node))
                }
            } else if message == "undeliverable" {
                if asParameter == nil { report(invalidMessageCase, "System endpoint 'undeliverable' must use 'as message' syntax", message, .handler, span(node)) }
            } else {
                messageCase(message, "Handler message names must be segments of ASCII letters or digits that start uppercase, joined by single underscores", message, .handler, span(node))
            }
            checkParameters(parameters, "Handler", message, .handler, duplicateHandlerParameter)
            let validation = Scope()
            let shadow = Scope()
            for parameter in parameters {
                validation.declare(text(parameter.name))
                shadow.declare(text(parameter.name))
            }
            statements(child(node, .block)!, validation, shadow)
        }

        // A change request handler takes one labeled parameter without a type, only decides and decides on every path
        // (specs/Language.md#change-requests).
        func changeRequestHandler(_ node: GesSyntaxNode) {
            let name = "changeRequest"
            let parameters = self.parameters(child(node, .parameterList))
            if parameters.count != 1 || !parameters[0].labeled || hasToken(parameters[0].node, .`as`) {
                report(invalidChangeRequestHandler, "A change request handler takes exactly one parameter, without a type: on changeRequest(request) for @Type", name, .handler, span(node))
            }
            checkParameters(parameters, "Handler", name, .handler, duplicateHandlerParameter)
            let body = child(node, .block)!
            forbiddenInRequest(body)
            if !Self.decides(body) { report(undecidedChangeRequest, "Every path through a change request handler must end in 'accept' or 'reject'", name, .handler, span(node)) }
            let validation = Scope()
            let shadow = Scope()
            for parameter in parameters {
                validation.declare(text(parameter.name))
                shadow.declare(text(parameter.name))
            }
            changeRequest = true
            statements(body, validation, shadow)
            changeRequest = false
        }

        func hasToken(_ node: GesSyntaxNode, _ kind: GesTokenKind) -> Bool {
            for token in node.firstToken..<node.endToken where tokens[token].kind == kind { return true }
            return false
        }

        // Reports the outermost statements and expressions that write stores, send or draw random values.
        func forbiddenInRequest(_ node: GesSyntaxNode) {
            for child in node.children {
                let message: String?
                switch child.kind {
                case .transactionBlock, .verbStatement: message = "A change request handler cannot write stores"
                case .emitStatement, .publishStatement, .sendExpression, .cancelExpression: message = "A change request handler cannot send messages"
                case .subscribeExpression: message = "A change request handler cannot subscribe"
                case .randomExpression, .seededRandomExpression, .seededRandomStatement, .diceExpression: message = "A change request handler cannot draw random values"
                case .collectionSelector where isRandomSelector(child): message = "A change request handler cannot draw random values"
                case .assemblyBlock:
                    forbiddenInRequestAssembly(child)
                    continue
                default: message = tokens[child.firstToken].kind == .intrinsicChance && ownsFirstToken(child) ? "A change request handler cannot draw random values" : nil
                }
                if let message {
                    report(forbiddenInChangeRequest, message, nil, .variable, anchor(child))
                } else {
                    forbiddenInRequest(child)
                }
            }
        }

        // The instructions of an assembly block that send, subscribe or draw random values, each at its name.
        func forbiddenInRequestAssembly(_ node: GesSyntaxNode) {
            for token in instructions(node) {
                let what: String
                switch assemblyEffect(token) {
                case "subscribe": what = "subscribe"
                case .some: what = "send messages"
                case nil where isRandomInstruction(text(token)): what = "draw random values"
                case nil: continue
                }
                report(forbiddenInChangeRequest, "A change request handler cannot \(what)", nil, .variable, (token, token))
            }
        }

        // Whether a selector starts with a selector word of its own; an index expression may start with one too, as
        // `:count.words(text)` does.
        func ownsFirstToken(_ node: GesSyntaxNode) -> Bool { node.children.first?.firstToken != node.firstToken }

        // `:shuffle`, `:choose … at random` and `:choose … weighted by` draw from the host's random generator.
        func isRandomSelector(_ node: GesSyntaxNode) -> Bool {
            let first = ownsFirstToken(node) ? text(node.firstToken) : ""
            if first == ":shuffle" { return true }
            if first != ":choose" { return false }
            var child = 0
            for token in node.firstToken..<node.endToken {
                while child < node.children.count && node.children[child].endToken <= token { child += 1 }
                if child < node.children.count && node.children[child].firstToken <= token { continue }
                if tokens[token].kind == .keywordRandom || tokens[token].isIdentifier("weighted") { return true }
            }
            return false
        }

        // Whether every path through the statements ends in `accept` or `reject`: one statement that decides suffices,
        // an `if` decides only with an `else` and when all of its branches decide, and a loop or a `refuse` never decides.
        static func decides(_ block: GesSyntaxNode) -> Bool { block.children.contains { statementDecides($0) } }

        static func statementDecides(_ statement: GesSyntaxNode) -> Bool {
            switch statement.kind {
            case .decisionStatement: return true
            case .block: return decides(statement)
            case .ifStatement:
                var hasElse = false
                for child in statement.children where child.kind != .ifCondition {
                    if child.kind == .elseClause {
                        hasElse = true
                        if !child.children.allSatisfy({ statementDecides($0) }) { return false }
                    } else if !statementDecides(child) {
                        return false
                    }
                }
                return hasElse
            default: return false
            }
        }

        // Alternatives with `|` belong to `matching`; a `without` filter lists excluded tags with commas only.
        func checkTagFilters(_ node: GesSyntaxNode, _ message: String) {
            for filter in node.children where filter.kind == .handlerTagFilter && tokens[filter.firstToken].kind == .without {
                for token in filter.firstToken..<filter.endToken where tokens[token].kind == .operatorCollectionUnion {
                    report(invalidTagFilter, "A 'without' filter cannot use '|' alternatives; separate excluded tags with ','", message, .handler, (token, token))
                }
            }
        }

        // MARK: Statements

        func statements(_ block: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            var ended: String?
            var reported = false
            for statement in block.children {
                // Only the first statement no path reaches reports; those behind it follow from it.
                if let ended, !reported {
                    report(unreachableStatement, "No path reaches this statement after '\(ended)'", ended, .variable, span(statement))
                    reported = true
                }
                self.statement(statement, validation, shadow)
                if callable && ended == nil && (statement.kind == .returnStatement || statement.kind == .failStatement) { ended = statement.kind == .failStatement ? "fail" : "return" }
            }
        }

        // A body, braced or a single statement, opens a scope of its own.
        func body(_ body: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            if body.kind == .block {
                statements(body, Scope(validation), Scope(shadow))
            } else {
                statement(body, Scope(validation), Scope(shadow))
            }
        }

        func statement(_ node: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            switch node.kind {
            case .emitStatement, .publishStatement:
                if transactionDepth > 0 { forbidden(node, "A transaction block cannot send messages") }
                elements(node, shadow, validate: true, shadow: true)
            case .expressionStatement: elements(node, shadow, validate: true, shadow: true)
            case .decisionStatement: break
            case .returnStatement:
                if callable {
                    leavesTransaction(node, "return")
                } else if !effectFree {
                    report(returnOutsideFunction, "'return' ends a function or a predicate; a handler has no result", nil, .variable, span(node))
                }
                elements(node, shadow, validate: true, shadow: true)
            case .failStatement:
                if callable { leavesTransaction(node, "fail") } else { failOutside(node) }
                elements(node, shadow, validate: true, shadow: true)
            case .tryStatement: tryStatement(node, validation, shadow)
            case .refusalStatement:
                // The entry and the indexes are expressions; the place's names are fields of the state.
                elements(node, shadow, validate: true, shadow: true)
            case .verbStatement:
                if transactionDepth == 0 && !changeRequest && !effectFree { report(verbOutsideTransaction, "A store verb is written only inside a transaction block", nil, .variable, span(node)) }
                elements(node, shadow, validate: true, shadow: true)
            case .transactionBlock: transaction(node, validation, shadow)
            case .assemblyBlock: assembly(node, validation, shadow)
            case .letStatement:
                if let block = child(node, .transactionBlock) {
                    transaction(block, validation, shadow)
                } else {
                    elements(node, shadow, validate: true, shadow: true)
                }
                binding(text(ownToken(node, .letBinding)), span(node), validation, shadow)
            case .ifStatement: condition(node, validation, shadow)
            case .forStatement: loop(node, validation, shadow, nested: false)
            case .seededRandomStatement:
                // The seed comes before the body, which is the last element.
                let body = node.children[node.children.count - 1]
                elements(node, before: body.firstToken) { element, token in
                    if let element {
                        if self.isExpression(element) { self.expression(element, shadow, validate: true, shadow: true) }
                    } else {
                        self.token(token, shadow)
                    }
                }
                self.body(body, validation, shadow)
            default: break
            }
        }

        func failOutside(_ node: GesSyntaxNode) { report(failOutsideFunction, "'fail' ends a function or a predicate; write ':Failure(...)' for the value", nil, .variable, span(node)) }

        // A `try` statement: its `let` binds in the scope around the statement, the reason and the details only in its block.
        func tryStatement(_ node: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            let block = node.children[node.children.count - 1]
            var behind = node.firstToken
            if node.children.count > 1 {
                let tested = node.children[0]
                behind = tested.endToken
                if tested.kind == .letStatement {
                    for value in tested.children { invalidTried(value) }
                    statement(tested, validation, shadow)
                } else {
                    invalidTried(tested)
                    if isExpression(tested) && ![.transactionBlock, .emitStatement, .publishStatement].contains(tested.kind) {
                        expression(tested, shadow, validate: true, shadow: true)
                    } else {
                        statement(tested, validation, shadow)
                    }
                }
            }
            for token in behind..<max(behind, block.firstToken) { self.token(token, shadow) }
            let bodyValidation = Scope(validation)
            let bodyShadow = Scope(shadow)
            for name in ownTokens(node, .failureBinding) { binding(text(name), (name, name), bodyValidation, bodyShadow) }
            statements(block, Scope(bodyValidation), Scope(bodyShadow))
        }

        // What a transaction or a send gives is no failure, so `try` cannot test it.
        func invalidTried(_ node: GesSyntaxNode) {
            var value = node
            while value.kind == .parenthesizedExpression && value.children.count == 1 { value = value.children[0] }
            let what: String
            switch value.kind {
            case .transactionBlock: what = "a transaction; read its '@Transaction' instead"
            case .emitStatement, .publishStatement, .sendExpression: what = "a send"
            default: return
            }
            report(invalidTry, "'try' cannot test \(what)", nil, .variable, span(value))
        }

        // A transaction block: its body opens a scope of its own and admits only data work.
        func transaction(_ node: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            if transactionDepth > 0 { forbidden(node, "Transaction blocks cannot be nested") }
            transactionDepth += 1
            if let block = child(node, .block) { statements(block, Scope(validation), Scope(shadow)) }
            transactionDepth -= 1
        }

        // In a change request handler or a function, the block itself is already forbidden.
        func forbidden(_ node: GesSyntaxNode, _ message: String) {
            if !changeRequest && !effectFree { report(forbiddenInTransaction, message, nil, .variable, span(node)) }
        }

        // A transaction block commits or is rejected as a whole, so an exported function cannot end inside one.
        func leavesTransaction(_ node: GesSyntaxNode, _ word: String) {
            if transactionDepth > 0 { forbidden(node, "'\(word)' cannot leave a transaction block; end the function behind it") }
        }

        // A let binding: its name, a repetition within its scope and the shadowing of an enclosing binding.
        func binding(_ name: String, _ anchor: Anchor, _ validation: Scope, _ shadow: Scope) {
            identifierCase(name, "Variable '\(name)' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix", name, .variable, anchor)
            if validation.containsCurrent(name) {
                report(duplicateVariable, "Variable '\(name)' is already declared in the current scope", name, .variable, anchor)
            } else {
                validation.declare(name)
            }
            if shadow.containsInAncestor(name) { self.shadow(name, anchor) }
            shadow.declare(name)
        }

        func assembly(_ node: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            elements(node, shadow, validate: true, shadow: false)
            for token in node.firstToken..<node.endToken where roles[token] == .assemblyDeclaration {
                var line = token
                while tokens[line].kind != .let && tokens[line].kind != .dot { line -= 1 }
                let name = text(token)
                let anchor = (line, token)
                if shadow.containsVisible(name) { self.shadow(name, anchor) }
                guard tokens[line].kind == .let else { continue }
                shadow.declare(name)
                identifierCase(name, "Variable '\(name)' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix", name, .variable, anchor)
                if validation.containsCurrent(name) {
                    report(duplicateVariable, "Variable '\(name)' is already declared in the current scope", name, .variable, anchor)
                } else {
                    validation.declare(name)
                }
            }
        }

        func condition(_ node: GesSyntaxNode, _ validation: Scope, _ shadow: Scope) {
            let conditionValidation = Scope(validation)
            let conditionShadow = Scope(shadow)
            for child in node.children {
                switch child.kind {
                case .ifCondition:
                    elements(child, conditionShadow, validate: true, shadow: true)
                    let binding = ownToken(child, .conditionBinding)
                    if binding >= 0 { self.binding(text(binding), span(child), conditionValidation, conditionShadow) }
                case .block: statements(child, conditionValidation, conditionShadow)
                case .elseClause:
                    let elseValidation = Scope(validation)
                    let elseShadow = Scope(shadow)
                    for body in child.children {
                        if body.kind == .block { statements(body, elseValidation, elseShadow) } else { statement(body, elseValidation, elseShadow) }
                    }
                default: statement(child, conditionValidation, conditionShadow)
                }
            }
        }

        func loop(_ node: GesSyntaxNode, _ validation: Scope, _ shadow: Scope, nested: Bool) {
            let names = ownTokens(node, .loopBinding)
            var start = node.firstToken
            // A nested clause ranges from the last line break after its `and`.
            if nested { while tokens[start + 1].kind == .newLine { start += 1 } }
            let anchor = (start, node.endToken - 1)
            // The source is the range or the first element after `in`; the body follows it.
            var bodyNode: GesSyntaxNode?
            var afterIn = false
            var afterSource = false
            elements(node) { element, token in
                if let element {
                    if afterSource {
                        bodyNode = element
                    } else if self.isExpression(element) {
                        self.expression(element, shadow, validate: true, shadow: true)
                        afterSource = true
                    }
                } else if !afterSource && self.tokens[token].kind != .newLine {
                    if self.tokens[token].kind == .in {
                        afterIn = true
                    } else if afterIn {
                        self.token(token, shadow)
                        afterSource = true
                    }
                }
            }
            let identifier = text(names[0])
            identifierCase(identifier, "Loop variable '\(identifier)' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix", identifier, .variable, anchor)
            let loopValidation = Scope(validation)
            loopValidation.declare(identifier)
            let loopShadow = binderScope(shadow, names, anchor)
            guard let bodyNode else { return }
            if bodyNode.kind == .forStatement { loop(bodyNode, loopValidation, loopShadow, nested: true) } else { body(bodyNode, loopValidation, loopShadow) }
        }

        // A binder scope: one name, or several whose first is the element and the rest its components.
        func binderScope(_ parent: Scope, _ names: [Int], _ anchor: Anchor) -> Scope {
            let child = Scope(parent)
            if names.count < 2 {
                let name = text(names[0])
                if parent.containsVisible(name) { shadow(name, anchor) }
                child.declare(name)
                return child
            }
            let first = text(names[0])
            for token in names {
                let name = text(token)
                if name != first && !GesNames.identifier(name) { report(invalidIdentifierCase, "Invalid component binding name", name, .variable, anchor) }
                if parent.containsVisible(name) { shadow(name, anchor) }
                if child.containsVisible(name) && !parent.containsVisible(name) { report(duplicateVariable, "Bindings must be distinct", name, .variable, anchor) }
                child.declare(name)
            }
            return child
        }

        func binderScope(_ parent: Scope, _ name: String, _ anchor: Anchor) -> Scope {
            let child = Scope(parent)
            if parent.containsVisible(name) { shadow(name, anchor) }
            child.declare(name)
            return child
        }

        // MARK: Expressions

        // A variable reference: its spelling, then a binding visible in its scope. Only the source's own bindings can
        // declare a bare name, so one without a visible binding is unresolvable in every program. Assembly operands
        // follow the assembly rules of the compiler and pass no scope.
        func token(_ token: Int, _ scope: Scope?) {
            guard roles[token] == .variable else { return }
            let name = text(token)
            identifierCase(name, "Identifier '\(name)' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix", name, .variable, (token, token))
            guard let scope else { return }
            let isVisible = scope.containsVisible(name)
            let isHidden = broken.map { isVisible ? $0.mayBind(name) : $0.mayReach(name) } ?? false
            if isVisible && !isHidden { return }
            noteUnbound(token, isHidden)
            if !isHidden {
                report(unresolvedVariable, "Unknown variable '\(name)'. Declare it with let, a parameter or a binding before using it in this scope.", name, .variable, (token, token))
            }
        }

        // The first note of a position counts.
        func noteUnbound(_ token: Int, _ isHidden: Bool) {
            let position = Position(line: tokens[token].line, column: tokens[token].column)
            if unbound[position] == nil { unbound[position] = isHidden }
        }

        // The expressions among a node's elements: its name tokens and its expression children.
        func elements(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool, from first: Int? = nil, before limit: Int? = nil) {
            elements(node, from: first, before: limit) { element, token in
                if let element {
                    if element.kind == .tagClause || element.kind == .choiceBranch || element.kind == .argument {
                        self.elements(element, scope, validate: validate, shadow: shadow)
                    } else if self.isExpression(element) {
                        self.expression(element, scope, validate: validate, shadow: shadow)
                    }
                } else if validate {
                    self.token(token, shadow ? scope : nil)
                }
            }
        }

        func expression(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            if transactionDepth > 0 && (node.kind == .sendExpression || node.kind == .cancelExpression || node.kind == .subscribeExpression) {
                switch node.kind {
                case .cancelExpression: forbidden(node, "A transaction block cannot cancel sends")
                case .subscribeExpression: forbidden(node, "A transaction block cannot subscribe")
                default: forbidden(node, "A transaction block cannot send messages")
                }
            }
            switch node.kind {
            case .assemblyBlock: if validate { elements(node, scope, validate: true, shadow: false) }
            case .callExpression, .messageExpression: call(node, scope, validate: validate, shadow: shadow)
            case .extensionCallExpression:
                if validate {
                    arguments(node, extensionName(node, node.firstToken), .globalDefinition, Self.callLabelMessage, scope, shadow: shadow)
                } else {
                    elements(node, scope, validate: false, shadow: shadow)
                }
            case .handlerLiteralExpression: if validate { handlerLiteral(text(ownToken(node, .messageName)), range(node), parameters(node), ranged: true) }
            case .typeConstructorExpression: typeConstructor(node, scope, validate: validate, shadow: shadow)
            case .failExpression:
                if validate && !callable {
                    failOutside(node)
                } else if validate {
                    leavesTransaction(node, "fail")
                }
                elements(node, scope, validate: validate, shadow: shadow)
            case .typeOperationExpression: typeOperation(node, scope, validate: validate, shadow: shadow)
            case .memberAccessExpression:
                if validate {
                    let member = text(ownToken(node, .member))
                    // A meta member `@name` checks the spelling of its name after the `@`.
                    let spelled = member.utf8.count > 1 && member.utf8.first == 0x40 ? String(member.dropFirst()) : member
                    labelCase(spelled, "Member name '\(member)' must start with a lowercase ASCII letter and contain only ASCII letters or digits", member, .variable, range(node))
                }
                elements(node, scope, validate: validate, shadow: shadow)
            case .collectionAccessExpression: collectionAccess(node, scope, validate: validate, shadow: shadow)
            case .mapLiteralExpression:
                for entry in node.children where entry.kind == .mapEntry {
                    if validate {
                        let key = text(ownToken(entry, .mapKey))
                        labelCase(key, "Map key '\(key)' must start with a lowercase ASCII letter and contain only ASCII letters or digits", key, .variable, range(node))
                    }
                    elements(entry, scope, validate: validate, shadow: shadow)
                }
            case .collectionFactoryExpression: generated(node, scope, validate: validate, shadow: shadow)
            case .seededRandomExpression: seededRandom(node, scope, validate: validate, shadow: shadow)
            case .sendExpression where ownToken(node, .watchBinding) >= 0: watchSend(node, ownToken(node, .watchBinding), scope, validate: validate, shadow: shadow)
            default: elements(node, scope, validate: validate, shadow: shadow)
            }
        }

        // A call or message literal: its name, repeated labels, label spellings and the argument values.
        func call(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            if shadow && node.kind == .callExpression {
                let target = ownToken(node, .callTarget)
                if !scope.containsVisible(text(target)) { noteUnbound(target, broken?.mayReach(text(target)) ?? false) }
            }
            guard validate else { return elements(node, scope, validate: false, shadow: shadow) }
            if node.kind == .callExpression {
                let name = text(ownToken(node, .callTarget))
                callableCase(name, "Call target '\(name)' must use identifier casing (predicate/function names start lowercase)", name, .globalDefinition, range(node))
                arguments(node, name, .globalDefinition, Self.callLabelMessage, scope, shadow: shadow)
            } else {
                let message = text(ownToken(node, .messageName))
                messageCase(message, "Message literal '\(message)' must be segments of ASCII letters or digits that start uppercase, joined by single underscores", message, .message, range(node))
                arguments(node, message, .message, { "Message literal '\(message)' declares invalid argument name '\($0)'" }, scope, shadow: shadow)
            }
        }

        static func callLabelMessage(_ label: String) -> String { "Call argument label '\(label)' must use identifier casing" }

        // Checks the names behind the first dot of an extension reference and returns the whole name, such as
        // `navigation.core.distance`. Its segments and dots are contiguous tokens.
        @discardableResult func extensionName(_ node: GesSyntaxNode, _ first: Int) -> String {
            var name = String(text(first).dropFirst())
            var valid = true
            var dot = first + 1
            while dot + 1 < node.endToken && tokens[dot].kind == .dot {
                valid = valid && GesNames.plain(text(dot + 1))
                name += "." + text(dot + 1)
                dot += 2
            }
            if !valid { report(invalidIdentifierCase, "Extension name '\(name)' must use identifier casing (names start lowercase)", name, .globalDefinition, range(node)) }
            return name
        }

        // The first token of a type operation's extension reference. Only such a reference has a dot of its own there.
        func extensionReference(_ node: GesSyntaxNode) -> Int? {
            var found: Int?
            elements(node) { element, token in
                if element == nil && found == nil && self.tokens[token].kind == .dot { found = token - 1 }
            }
            return found
        }

        func arguments(_ node: GesSyntaxNode, _ symbol: String, _ labelKind: GesSyntaxSymbolKind, _ labelMessage: (String) -> String, _ scope: Scope, shadow: Bool) {
            let arguments = node.children.filter { $0.kind == .argument }.map { ($0, ownToken($0, .argumentLabel)) }
            var seen: Set<String> = []
            var reported: Set<String> = []
            for (argument, label) in arguments where label >= 0 {
                if seen.insert(text(label)).inserted || !reported.insert(text(label)).inserted { continue }
                report(duplicatePublishArgument, "Named argument '\(text(label))' is declared more than once", symbol, .handler, span(argument))
            }
            elements(node) { element, token in
                guard let element else { return self.token(token, shadow ? scope : nil) }
                if element.kind == .argument {
                    let label = self.ownToken(element, .argumentLabel)
                    if label >= 0 { self.labelCase(self.text(label), labelMessage(self.text(label)), symbol, labelKind, self.span(element)) }
                    self.elements(element, scope, validate: true, shadow: shadow)
                } else if element.kind == .tagClause {
                    self.elements(element, scope, validate: true, shadow: shadow)
                } else if self.isExpression(element) {
                    self.expression(element, scope, validate: true, shadow: shadow)
                }
            }
        }

        // A handler literal of the `:Handler` data form has no parameter nodes; its diagnostics point at the names.
        func handlerLiteral(_ message: String, _ anchor: Anchor, _ parameters: [Parameter], ranged: Bool) {
            messageCase(message, "Handler literal '\(message)' must be segments of ASCII letters or digits that start uppercase, joined by single underscores", message, .handler, anchor)
            for parameter in parameters {
                let name = text(parameter.name)
                labelCase(name, "Handler literal '\(message)' declares invalid parameter '\(name)'", message, .handler, ranged ? anchor : (parameter.name, parameter.name))
            }
            var seen: Set<String> = []
            var reported: Set<String> = []
            for parameter in parameters {
                let name = text(parameter.name)
                if seen.insert(name).inserted || !reported.insert(name).inserted { continue }
                report(duplicateHandlerParameter, "Handler literal '\(message)' declares parameter '\(name)' more than once", message, .handler, ranged ? span(parameter.node) : (parameter.name, parameter.name))
            }
        }

        func typeConstructor(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            let typeName = GesSyntaxValidator.canonicalTypeName(String(text(node.firstToken).dropFirst()))
            let messageToken = ownToken(node, .messageName)
            if typeName == "handler" && messageToken >= 0 {
                guard validate else { return }
                handlerLiteral(text(messageToken), (messageToken, messageToken), ownTokens(node, .parameter).map { (node, $0, true, false) }, ranged: false)
                return
            }
            if typeName == "type", let reference = child(node, .typeReference) {
                // A type value names a type and evaluates nothing.
                if validate && text(reference.firstToken).unicodeScalars.first == ":" { removedType(GesSyntaxValidator.canonicalTypeName(String(text(reference.firstToken).dropFirst())), range(node)) }
                return
            }
            guard validate else { return elements(node, scope, validate: false, shadow: shadow) }
            arguments(node, typeName, .type, { "Type constructor ':\(typeName)' declares invalid argument label '\($0)'" }, scope, shadow: shadow)
        }

        func typeOperation(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            if validate {
                let target = ownToken(node, .predicateTarget)
                let message = ownToken(node, .messageName)
                if message >= 0 {
                    // `is Hit(target, _)` checks the names of a handler literal.
                    handlerLiteral(text(message), (message, message), ownTokens(node, .parameter).map { (node, $0, true, false) }, ranged: false)
                } else if target >= 0 {
                    let name = text(target)
                    callableCase(name, "Predicate test target '\(name)' must use identifier casing (start lowercase)", name, .predicate, range(node))
                } else if let reference = extensionReference(node) {
                    extensionName(node, reference)
                } else if let type = child(node, .typeReference), text(type.firstToken).unicodeScalars.first == ":" {
                    removedType(GesSyntaxValidator.canonicalTypeName(String(text(type.firstToken).dropFirst())), range(node))
                }
            }
            elements(node, scope, validate: validate, shadow: shadow)
        }

        func generated(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            let name = text(ownToken(node, .generatedBinding))
            if validate { identifierCase(name, "Generated collection identifier '\(name)' must use identifier casing (start lowercase)", name, .variable, range(node)) }
            // The source, the range or the first element after `in`, comes before `where` or the projection; the binding
            // scopes the rest.
            var afterIn = false
            var inner: Scope?
            elements(node) { element, token in
                if let element {
                    if self.isExpression(element) { self.expression(element, inner ?? scope, validate: validate, shadow: shadow) }
                } else {
                    let kind = self.tokens[token].kind
                    if kind == .in { afterIn = true }
                    if inner == nil && !afterIn || kind == .in || kind == .newLine { return }
                    if validate { self.token(token, shadow ? inner ?? scope : nil) }
                }
                if inner == nil { inner = shadow ? self.binderScope(scope, name, self.range(node)) : Scope(scope) }
            }
        }

        func seededRandom(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            // The body has a scope of its own for shadowing.
            var seeded = false
            elements(node) { element, token in
                if let element {
                    if self.isExpression(element) { self.expression(element, seeded ? Scope(scope) : scope, validate: validate, shadow: shadow) }
                    seeded = true
                } else if self.roles[token] == .variable {
                    if validate { self.token(token, shadow ? scope : nil) }
                    seeded = true
                }
            }
        }

        // A deferred send with `as name`: the name binds the watched entry for the message's arguments only and must be
        // used exactly once, as the complete value of one argument of the message literal.
        func watchSend(_ node: GesSyntaxNode, _ binding: Int, _ scope: Scope, validate: Bool, shadow: Bool) {
            let name = text(binding)
            let anchor = (binding, binding)
            if validate { identifierCase(name, "Watch binding '\(name)' must use identifier casing (start lowercase)", name, .variable, anchor) }
            let bound = shadow ? binderScope(scope, name, anchor) : scope
            var message: GesSyntaxNode?
            elements(node) { element, token in
                if let element {
                    let after = element.firstToken > binding
                    if after && element.kind != .tagClause { message = element }
                    if element.kind == .tagClause {
                        self.elements(element, after ? bound : scope, validate: validate, shadow: shadow)
                    } else if self.isExpression(element) {
                        self.expression(element, after ? bound : scope, validate: validate, shadow: shadow)
                    }
                } else if validate {
                    self.token(token, shadow ? token > binding ? bound : scope : nil)
                }
            }
            guard validate else { return }
            // The message is the last expression after the binding; a name key before it is the other one.
            var uses = 0
            var placed = 0
            for token in (binding + 1)..<node.endToken where roles[token] == .variable && text(token) == name {
                uses += 1
                if let message, message.kind == .messageExpression, isWholeArgument(message, token) { placed += 1 }
            }
            if uses != 1 || placed != 1 {
                report(boundEntryArgument, "Watch binding '\(name)' must be used exactly once, as the whole value of one message argument", name, .variable, anchor)
            }
        }

        // Whether the token alone is the value of a direct argument of the message literal.
        func isWholeArgument(_ message: GesSyntaxNode, _ token: Int) -> Bool {
            for argument in message.children where argument.kind == .argument && token >= argument.firstToken && token < argument.endToken {
                if !argument.children.isEmpty { return false }
                for other in argument.firstToken..<argument.endToken where other != token && roles[other] == .variable { return false }
                return argument.endToken - 1 == token
            }
            return false
        }

        func collectionAccess(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            elements(node) { element, token in
                if let element {
                    if element.kind == .collectionSelector {
                        self.selectorStep(element, scope, validate: validate, shadow: shadow)
                    } else if self.isExpression(element) {
                        self.expression(element, scope, validate: validate, shadow: shadow)
                    }
                } else if validate {
                    self.token(token, shadow ? scope : nil)
                }
            }
        }

        static let combined: Set<String> = [":cartesian", ":lockstep", ":zip", ":union", ":intersect", ":difference"]

        static let patterns: Set<String> = [":has", ":take", ":drop", ":draw", ":shuffle", ":reverse", ":sort"]

        func selectorStep(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool) {
            let keyword = tokens[node.firstToken]
            let anchor = span(node)
            let bindings = ownTokens(node, .selectorBinding)
            let weights = ownTokens(node, .weightBinding)
            let operation = ownsFirstToken(node) && keyword.kind.isSelector ? keyword.text : ""
            if operation == ":split" || Self.combined.contains(operation) { return elements(node, scope, validate: validate, shadow: shadow) }
            if Self.patterns.contains(operation) {
                // Patterns bind nothing; their face values and object values are ordinary expressions of the enclosing scope.
                if shadow { patternValues(node, scope) }
                return
            }
            if operation == ":fold" || operation == ":reduce" { return fold(node, scope, validate: validate, shadow: shadow, bindings, anchor) }
            if bindings.isEmpty && weights.isEmpty { return elements(node, scope, validate: validate, shadow: shadow) }
            let weightStart = weights.first ?? node.endToken
            if let firstBinding = bindings.first {
                let first = text(firstBinding)
                if validate && operation != ":foreach" { identifierCase(first, "Selector identifier '\(first)' must use identifier casing (start lowercase)", first, .variable, anchor) }
                let inner = shadow ? binderScope(scope, bindings, anchor) : Scope(scope)
                elements(node, inner, validate: validate, shadow: shadow, from: bindings[bindings.count - 1], before: weightStart)
            }
            guard let firstWeight = weights.first else { return }
            // A weighted choice: the weight in a binding scope of its own.
            let weightName = text(firstWeight)
            if validate { identifierCase(weightName, "Selector weight identifier '\(weightName)' must use identifier casing (start lowercase)", weightName, .variable, anchor) }
            let weightScope = shadow ? binderScope(scope, weights, anchor) : Scope(scope)
            elements(node, weightScope, validate: validate, shadow: shadow, from: weights[weights.count - 1])
        }

        func fold(_ node: GesSyntaxNode, _ scope: Scope, validate: Bool, shadow: Bool, _ bindings: [Int], _ anchor: Anchor) {
            let accumulatorName = text(ownToken(node, .foldAccumulator))
            let elementName = text(bindings[0])
            if validate {
                identifierCase(accumulatorName, "Accumulator must use identifier casing", accumulatorName, .variable, anchor)
                identifierCase(elementName, "Element must use identifier casing", elementName, .variable, anchor)
            }
            // The seed comes before the bindings; the projection is in their scope.
            var foldScope = scope
            var bound = false
            elements(node) { element, token in
                if let element {
                    if self.isExpression(element) { self.expression(element, foldScope, validate: validate, shadow: shadow) }
                    return
                }
                if self.roles[token] == .selectorBinding && !bound {
                    bound = true
                    guard shadow else { return }
                    foldScope = bindings.count > 1 && elementName == accumulatorName ? self.binderScope(scope, bindings, anchor) : self.binderScope(scope, accumulatorName, anchor)
                    if accumulatorName == elementName {
                        self.report(duplicateVariable, "Fold bindings must be distinct", elementName, .variable, anchor)
                    } else {
                        foldScope = self.binderScope(foldScope, bindings, anchor)
                    }
                    return
                }
                if validate { self.token(token, shadow ? foldScope : nil) }
            }
        }

        func patternValues(_ node: GesSyntaxNode, _ scope: Scope) {
            for child in node.children {
                switch child.kind {
                case .dicePattern: elements(child, scope, validate: true, shadow: true)
                case .objectPatternEntry:
                    elements(child, scope, validate: true, shadow: true)
                    patternValues(child, scope)
                case .objectPattern: patternValues(child, scope)
                default: break
                }
            }
        }
    }

    // The canonical name of a source type name without its colon; built-in types are lowercase, such as `number`.
    static func canonicalTypeName(_ typeName: String) -> String {
        [
            "Record", "Nothing", "Boolean", "Number", "Percentage", "Vector", "Point", "Series", "Range", "Message", "Handler", "Type", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Instant", "DateTime", "Date", "Time", "YearWeek",
            "YearMonth", "Duration", "Failure",
        ].contains(typeName)
            ? GesLiteralForms.formName(typeName) : typeName
    }
}
