// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What a finding did not find, so that an error which may hide it leaves the finding out.
@_spi(Syntax) public enum GesMissing: Sendable {
    /// A function, predicate or constant.
    case name
    case type
    case handleType
    /// An extension function, named by its path.
    case `extension`
    /// What sends a message to a handler.
    case sender
    /// What takes a sent message.
    case receiver
    /// A message, message set or set of imports of a schema.
    case message
}

/// What the errors of a program may hide (specs/Diagnostics.md#hidden-findings): the declarations and words in the parts of the sources
/// that do not parse, and what failed imports would have brought. A finding that something does not exist is left out when it may be there.
/// Schemas use it alike for the declarations they could not read (specs/Schemas.md#hidden-errors).
@_spi(Syntax) public final class GesHiddenNames {
    private var declarations: Set<String> = []
    private var words: Set<String> = []
    private var handleTypes: Set<String> = []
    private var namespaces: Set<String> = []
    private var allNames = false
    private var allTypes = false
    private var allHandleTypes = false
    private var allExtensions = false
    private var allSenders = false
    private var allReceivers = false
    private var allMessages = false
    /// Where the keyword of a broken declaration of a schema stands, which a field named like one cannot be.
    private var firstWord = 0

    @_spi(Syntax) public init() {}

    @_spi(Syntax) public func hides(_ missing: GesMissing, _ name: String) -> Bool {
        switch missing {
        case .name: return allNames || declarations.contains(name)
        case .type: return allTypes || declarations.contains(name)
        case .handleType: return allHandleTypes || handleTypes.contains(name) || declarations.contains(name)
        case .extension:
            guard let dot = name.lastIndex(of: ".") else { return allExtensions || declarations.contains(name) }
            return allExtensions || namespaces.contains(String(name[..<dot])) || declarations.contains(String(name[name.index(after: dot)...]))
        case .sender: return allSenders
        case .receiver: return allReceivers || words.contains(name)
        case .message: return allMessages || declarations.contains(name)
        }
    }

    /// Whether a broken part may declare this very name, which another declaration has.
    func mayDeclare(_ name: String) -> Bool { declarations.contains(name) }

    /// A name that is declared, but not in a way that tells what it is.
    func hideDeclaration(_ name: String) { declarations.insert(name) }

    /// All declarations of a kind, of which one has no legible name.
    func hideAll(_ missing: GesMissing) {
        switch missing {
        case .name: allNames = true
        case .type: allTypes = true
        case .handleType: allHandleTypes = true
        case .message: allMessages = true
        default: break
        }
    }

    /// A handle type whose declaration is wrong for a reason that is reported there.
    @_spi(Syntax) public func hideHandleType(_ name: String) { handleTypes.insert(name) }

    @_spi(Syntax) public func hideTypes() {
        allTypes = true
        allHandleTypes = true
    }

    @_spi(Syntax) public func hideExtensions() { allExtensions = true }

    @_spi(Syntax) public func hideNamespace(_ name: String) { namespaces.insert(name) }

    /// The messages of a failed import: inbound ones reach handlers, outbound ones take sends.
    @_spi(Syntax) public func hideMessages(_ direction: GesImportDirection) {
        if direction != .outbound { allSenders = true }
        if direction != .inbound { allReceivers = true }
    }

    /// An import that cannot be read could have brought anything.
    @_spi(Syntax) public func hideImports() {
        hideTypes()
        hideExtensions()
        hideMessages(.none)
    }

    @_spi(Syntax) public func add(_ tree: GesSyntaxTree) {
        if tree.diagnostics.isEmpty { return }
        // A broken part may send any message, for example with a misspelled `emit` or a name.
        allSenders = true
        var mayImport = true
        for node in tree.root.children {
            if node.kind == .error {
                // A broken line above the declarations may be an import with a misspelled keyword.
                if mayImport && !Self.startsDeclaration(tree.tokens[node.firstToken]) { hideImports() }
                addError(tree, node, isDeclaration: true)
            } else {
                addErrors(in: node, tree)
            }
            if node.kind != .error && node.kind != .moduleDeclaration && node.kind != .importDeclaration { mayImport = false }
        }
    }

    private static func startsDeclaration(_ token: GesToken) -> Bool {
        switch token.kind {
        case .on, .constant, .record, .predicate, .function: true
        default: token.isIdentifier("handle") || token.isIdentifier("export")
        }
    }

    private func addErrors(in node: GesSyntaxNode, _ tree: GesSyntaxTree) {
        for child in node.children {
            if child.kind != .error {
                addErrors(in: child, tree)
                continue
            }
            addError(tree, child, isDeclaration: false)
            // The arguments of a message right in front of the error may stand in it.
            var before = child.firstToken - 1
            while before > node.firstToken && tree.tokens[before].kind == .newLine { before -= 1 }
            if before >= node.firstToken && tree.tokens[before].kind == .message { words.insert(tree.tokens[before].text) }
        }
    }

    private func addError(_ tree: GesSyntaxTree, _ node: GesSyntaxNode, isDeclaration: Bool) {
        addNames(tree.tokens, node.firstToken..<node.endToken, isDeclaration: isDeclaration, keyword: addKeyword)
    }

    // A broken declaration may declare its first two names, of which one may be its misspelled keyword. An unclosed brace also swallows
    // the declarations behind it, so a name behind each declaration keyword counts as well; `keyword` looks for it. One whose name is not
    // what stands there could be any of its kind.
    private func addNames(_ tokens: [GesToken], _ range: Range<Int>, isDeclaration: Bool, keyword: ([GesToken], Int, Bool) -> Void) {
        var names = isDeclaration ? 2 : 0
        for index in range {
            let token = tokens[index]
            if token.kind == .newLine { continue }
            keyword(tokens, index, isDeclaration)
            guard let name = Self.name(of: token) else { continue }
            words.insert(name)
            if token.kind == .selector { continue }
            // `$name be` stands only in a constant, whose misspelled keyword may belong to the line above.
            if names > 0 || token.kind == .constantReference && index + 1 < tokens.count && Self.isBe(tokens[Self.significant(tokens, index + 1)]) { declarations.insert(name) }
            names -= 1
        }
    }

    private static func isBe(_ token: GesToken) -> Bool { token.kind == .be || token.isIdentifier("be") }

    private func addKeyword(_ tokens: [GesToken], _ index: Int, _ isDeclaration: Bool) {
        let token = tokens[index]
        if token.isIdentifier("import") { hideImports() }
        switch token.kind {
        case .predicate, .function: if !declares(tokens, index, .identifier, before: .leftParen) { allNames = true }
        case .constant: if !declares(tokens, index, .constantReference, before: .be) { allNames = true }
        case .record: if !declares(tokens, index, .typeName, before: .as) { allTypes = true }
        case .on: if !Self.isHandler(tokens, index) { allReceivers = true }
        default: if isDeclaration && token.isIdentifier("handle") && !declares(tokens, index, .handleTypeName, before: nil) { allHandleTypes = true }
        }
    }

    /// The declarations in a part of a schema source that was not read, in the same way.
    func addSchema(_ tokens: [GesToken], isDeclaration: Bool) {
        // The words in front of a keyword that say more about it are no names.
        var first = 0
        while isDeclaration && first < tokens.count
            && (["wire", "model", "packed", "shared", "open", "abstract", "(", ")"].contains(tokens[first].text) || first > 0 && tokens[first - 1].text == "(")
        { first += 1 }
        firstWord = first
        addNames(tokens, first..<tokens.count, isDeclaration: isDeclaration, keyword: addSchemaKeyword)
    }

    private func addSchemaKeyword(_ tokens: [GesToken], _ index: Int, _ isDeclaration: Bool) {
        if tokens[index].kind != .identifier { return }
        let (missing, name): (GesMissing, GesTokenKind)
        switch tokens[index].text {
        case "schema", "tags", "type", "network", "external", "projection": (missing, name) = (.type, .typeName)
        case "message", "messages", "imports": (missing, name) = (.message, .message)
        case "handle": (missing, name) = (.handleType, .handleTypeName)
        case "constant": (missing, name) = (.name, .constantReference)
        case "parameter": (missing, name) = (.name, .identifier)
        default:
            // A declaration behind the broken one whose own keyword is misspelled.
            if isDeclaration, index + 2 < tokens.count, ["as", "of", "with", "("].contains(tokens[index + 2].text), [.typeName, .handleTypeName, .message].contains(tokens[index + 1].kind) {
                declarations.insert(Self.name(of: tokens[index + 1])!)
            }
            return
        }
        // A field may be named like a keyword.
        if (!isDeclaration || index > firstWord) && index + 1 < tokens.count && tokens[index + 1].text == ":" { return }
        // The sign in front of the name may be what is missing.
        if index + 1 < tokens.count && (declares(tokens, index, name, before: nil) || missing != .name && declares(tokens, index, .message, before: nil)) { return }
        if isDeclaration { hideAll(missing) }
    }

    // Whether the name that a declaration keyword needs stands behind it, with what follows a name; then it counts as declared.
    private func declares(_ tokens: [GesToken], _ keyword: Int, _ name: GesTokenKind, before next: GesTokenKind?) -> Bool {
        let index = Self.significant(tokens, keyword + 1)
        if tokens[index].kind != name { return false }
        if let next, tokens[Self.significant(tokens, index + 1)].kind != next { return false }
        declarations.insert(Self.name(of: tokens[index])!)
        return true
    }

    // Whether a message name stands behind `on`, with what follows one.
    private static func isHandler(_ tokens: [GesToken], _ keyword: Int) -> Bool {
        let name = significant(tokens, keyword + 1)
        if tokens[name].kind != .message { return false }
        let next = significant(tokens, name + 1)
        switch tokens[next].kind {
        case .as: return tokens[significant(tokens, next + 1)].kind == .identifier
        case .leftParen, .leftBrace, .matching, .without: return true
        default: return false
        }
    }

    // The next token that is no line break, at most the last one of the source.
    private static func significant(_ tokens: [GesToken], _ start: Int) -> Int {
        let last = tokens.count - 1
        var index = start
        while index < last && tokens[index].kind == .newLine { index += 1 }
        return min(index, last)
    }

    // The name a token spells, without the sign of its kind.
    private static func name(of token: GesToken) -> String? {
        switch token.kind {
        case .identifier, .message: return token.text
        case .typeName, .constantReference, .selector: return String(token.text.dropFirst())
        case .handleTypeName: return token.text.filter { $0 != "@" && $0 != "~" }
        default: return nil
        }
    }
}

/// A declaration whose blocks may be other ones than those that were read: one of its statements does not parse, or what stands beside it
/// does not, because a brace is missing or too many (specs/Diagnostics.md#hidden-findings).
@_spi(Syntax) public struct GesBrokenDeclaration {
    private var words: Set<String> = []
    private var bound: Set<String> = []
    private var bindsAny = false

    /// Whether a broken statement may bind the name, so that nobody knows what it is, even if another binding is visible.
    func mayBind(_ name: String) -> Bool { bindsAny || words.contains(name) }

    /// Whether a binding of the name may be visible when the blocks are repaired.
    func mayReach(_ name: String) -> Bool { mayBind(name) || bound.contains(name) }

    /// The declaration at an index of the source, nil when nothing in or beside it is broken.
    @_spi(Syntax) public init?(_ tree: GesSyntaxTree, at index: Int) {
        if tree.diagnostics.isEmpty { return nil }
        let siblings = tree.root.children
        let node = siblings[index]
        if node.kind == .error { return nil }
        // A declaration may have ended too early, and a misspelled word may stand before its keyword.
        let isBroken = index + 1 < siblings.count && siblings[index + 1].kind == .error || index > 0 && siblings[index - 1].kind == .error && siblings[index - 1].endToken == node.firstToken
        if !addErrors(tree, node) && !isBroken { return nil }
        for token in node.firstToken..<node.endToken {
            switch tree.roles[token] {
            case .letBinding, .conditionBinding, .loopBinding, .selectorBinding, .weightBinding, .foldAccumulator, .generatedBinding, .watchBinding, .failureBinding, .assemblyDeclaration:
                bound.insert(tree.tokens[token].text)
            default:
                // `y in values` on a line of its own may be a clause of the loop above it that lost its `and`.
                if tree.tokens[token].kind == .newLine, token + 2 < node.endToken, tree.tokens[token + 1].kind == .identifier, tree.tokens[token + 2].kind == .in { bound.insert(tree.tokens[token + 1].text) }
            }
        }
    }

    // Adds the words of the error statements; one without the name it binds, or with a text that does not end, could bind any.
    private mutating func addErrors(_ tree: GesSyntaxTree, _ node: GesSyntaxNode) -> Bool {
        var found = false
        for child in node.children {
            if child.kind != .error {
                if addErrors(tree, child) { found = true }
                continue
            }
            found = true
            for index in child.firstToken..<child.endToken {
                let token = tree.tokens[index]
                if token.kind == .identifier { words.insert(token.text) }
                if token.kind == .illegal { bindsAny = true }
                if token.kind != .let && token.kind != .for { continue }
                let name = tree.tokens[min(index + 1, tree.tokens.count - 1)]
                if name.kind != .identifier || name.isIdentifier("from") { bindsAny = true }
            }
        }
        return found
    }
}
