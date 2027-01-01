// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// Ends a part of a declaration that needs a broken one, which is the error; it is never given out.
struct GesSchemaHidden: Error {}

/// The errors of a schema set while it loads. Each part of a declaration that is judged on its own gives at most one
/// (specs/Schemas.md#parts-of-a-declaration): an error is thrown inside the part, caught around it and noted here.
final class GesSchemaFindings {
    private var found: [(sequence: Int, finding: GesSchemaError.Finding)] = []

    var isEmpty: Bool { found.isEmpty }

    func add(_ finding: GesSchemaError.Finding) { found.append((found.count, finding)) }

    /// Notes the error of a part, or nothing for a part that only needs a broken one.
    func add(_ error: any Error) {
        if let error = error as? GesSchemaError { add(error.first) }
    }

    /// Throws all errors, or nothing without one.
    func throwAll() throws {
        if !found.isEmpty { throw GesSchemaError(ordered().map(\.finding)) }
    }

    /// All errors by source, place and code, each once: a field that ten schemas take is wrong in one place. `sequence` counts them as they were noted.
    func ordered() -> [(sequence: Int, finding: GesSchemaError.Finding)] {
        found.sort { left, right in
            if Self.isBefore(left.finding, right.finding) { return true }
            return !Self.isBefore(right.finding, left.finding) && left.sequence < right.sequence
        }
        var result: [(sequence: Int, finding: GesSchemaError.Finding)] = []
        for entry in found where result.isEmpty || Self.isBefore(result[result.count - 1].finding, entry.finding) { result.append(entry) }
        return result
    }

    private static func isBefore(_ left: GesSchemaError.Finding, _ right: GesSchemaError.Finding) -> Bool {
        let (first, second) = (left.location!, right.location!)
        if left.source != right.source { return left.source < right.source }
        if first.line! != second.line! { return first.line! < second.line! }
        if first.column! != second.column! { return first.column! < second.column! }
        return GesText.scalarLess(left.code, right.code)
    }
}

/// The groups of things that reach each other, for one error per group (specs/Schemas.md#hidden-errors). Looked for only once a cycle is
/// known to exist.
struct GesSchemaCycles {
    /// For each node the first one of its group, or -1 for a node in no cycle; a node that reaches only itself is a group too.
    private let first: [Int]

    /// Finds the groups of `count` nodes, of which each leads to those that `next` gives.
    init(_ count: Int, _ next: (Int) -> [Int]) {
        let component = GesSchemaSet.components(count, next)
        var firsts: [Int: Int] = [:]
        var sizes: [Int: Int] = [:]
        for node in 0..<count {
            if firsts[component[node]] == nil { firsts[component[node]] = node }
            sizes[component[node], default: 0] += 1
        }
        first = (0..<count).map { sizes[component[$0]]! > 1 || next($0).contains($0) ? firsts[component[$0]]! : -1 }
    }

    /// The same for objects, of which others than those of `nodes` do not count.
    init<Node: AnyObject>(_ nodes: [Node], _ next: (Node) -> [Node]) {
        var index: [ObjectIdentifier: Int] = [:]
        for (position, node) in nodes.enumerated() where index[ObjectIdentifier(node)] == nil { index[ObjectIdentifier(node)] = position }
        self.init(nodes.count) { node in next(nodes[node]).compactMap { index[ObjectIdentifier($0)] } }
    }

    func contains(_ node: Int) -> Bool { first[node] >= 0 }

    /// The group of a node, named by its first one.
    func group(_ node: Int) -> Int { first[node] }

    func isFirst(_ node: Int) -> Bool { first[node] == node }

    /// Whether both nodes stand in one group.
    func joins(_ node: Int, _ other: Int) -> Bool { first[node] >= 0 && first[node] == first[other] }
}

/// The names that the sources of a set declare, each where it stands first. A broken declaration takes part with the name its head gives
/// (specs/Schemas.md#hidden-errors).
struct GesSchemaNames {
    /// The namespace of a name.
    enum Kind: Hashable {
        case constant
        case parameter
        case handle
        /// Messages, message sets and sets of imports.
        case message
        /// Schemas, projections, tag sets, named types, external types and networks.
        case data
    }

    private struct Key: Hashable {
        /// The source for a name known only there.
        let scope: Int?
        let kind: Kind
        let name: String
    }

    private var first: [Key: (scope: GesFileScope, offset: Int)] = [:]

    /// Where the name stood before, or nil for its first declaration, which is then known.
    mutating func declare(onlyHere: Bool, _ kind: Kind, _ name: String, _ scope: GesFileScope, _ offset: Int) -> (scope: GesFileScope, offset: Int)? {
        let key = Key(scope: onlyHere ? scope.index : nil, kind: kind, name: name)
        if let before = first[key] { return before }
        first[key] = (scope, offset)
        return nil
    }

    func shared(_ constant: String) -> (scope: GesFileScope, offset: Int)? { first[Key(scope: nil, kind: .constant, name: constant)] }
}

extension GesFileScope {
    func place(_ offset: Int) -> (line: Int, column: Int) {
        if findings == nil { return GesDocumentSyntax.location(syntax.bytes, offset) }
        if lines == nil { lines = GesDocumentLines(syntax.bytes) }
        return lines!.location(offset)
    }

    func declaration(at offset: Int) -> GesSchemaDeclarationSyntax? {
        var low = 0
        var high = syntax.declarations.count
        while low < high {
            let middle = (low + high) / 2
            if syntax.declarations[middle].offset < offset { low = middle + 1 } else { high = middle }
        }
        return low < syntax.declarations.count && syntax.declarations[low].offset == offset ? syntax.declarations[low] : nil
    }

    func report(_ error: any Error) { findings!.add(error) }

    /// The error that a name is not declared or not as what is needed; none when a broken declaration may be it, or when the name is declared
    /// twice, so that nobody knows which of the two is meant.
    func missing(_ missing: GesMissing, _ name: String, _ code: String, _ offset: Int, _ message: String, other: GesSourceLocation? = nil) -> any Error {
        hidden.hides(missing, name) || missing == .name && hiddenHere?.hides(missing, name) == true ? GesSchemaHidden() : error(code, offset, message, other: other)
    }

    /// The error that what a name declares is not what is needed; none when a broken declaration may have the name too.
    func mismatch(_ name: String, _ code: String, _ offset: Int, _ message: String, other: GesSourceLocation? = nil) -> any Error {
        hidden.mayDeclare(name) ? GesSchemaHidden() : error(code, offset, message, other: other)
    }

    /// The error that a declaration has no such field or let; none when one of its broken parts may declare it.
    func missingField(_ declaration: GesResolvedDeclaration?, _ name: String, _ code: String, _ offset: Int, _ message: String) -> any Error {
        declaration?.mayHave(name) == true ? GesSchemaHidden() : error(code, offset, message)
    }

    /// Connects the source with the set, and adds what its skipped text may declare. A constant or parameter that is not shared is known
    /// only here.
    func begin(_ findings: GesSchemaFindings, _ hidden: GesHiddenNames) {
        self.findings = findings
        self.hidden = hidden
        for error in syntax.errors {
            let location = GesSourceLocation(sourceName: sourceName, line: error.line, column: error.column, endLine: error.endLine, endColumn: error.endColumn, moduleName: "")
            findings.add(GesSchemaError.Finding(code: error.code, message: error.message, location: location, source: index))
            if error.code != Code.tooLarge || !syntax.declarations.isEmpty { continue }
            hidden.hideAll(.name)
            hidden.hideAll(.type)
            hidden.hideAll(.handleType)
            hidden.hideAll(.message)
        }
        if syntax.errors.isEmpty { return }
        for declaration in syntax.declarations {
            for range in declaration.skipped {
                let tokens = GesSchemaPlaces.tokens(syntax.bytes, range)
                if let first = tokens.first, first.text == "constant" || first.text == "parameter" {
                    if hiddenHere == nil { hiddenHere = GesHiddenNames() }
                    hiddenHere!.addSchema(tokens, isDeclaration: declaration.isBroken)
                } else {
                    hidden.addSchema(tokens, isDeclaration: declaration.isBroken)
                }
            }
        }
    }

    /// Adds the fields that the skipped text of a declaration may declare: the first two names of each part and every `name:` and `let name`
    /// in it; in a list of names every name. A part without a name, or with a `with`, may declare any.
    func addPossible(_ syntax: GesSchemaDeclarationSyntax, _ declaration: GesResolvedDeclaration) {
        if !syntax.isIncomplete && !syntax.isBroken { return }
        declaration.setIncomplete()
        if syntax.isBroken { declaration.addAnyPossible() }
        for range in syntax.skipped {
            let tokens = GesSchemaPlaces.tokens(self.syntax.bytes, range)
            guard var first = tokens.firstIndex(where: { !["(", ")", "[", "]", "{", "}", ","].contains($0.text) }) else { continue }
            if tokens[first].isIdentifier("let") || tokens[first].isIdentifier("party") { first += 1 }
            let second = first + 1
            if first == tokens.count || tokens[first].kind != .identifier && tokens[first].kind != .message || tokens[first].isIdentifier("be")
                || tokens[first].kind == .message && declaration.kind != .messages
                || second < tokens.count && tokens[second].kind == .typeName && !GesSchemaTypeNames.isBuiltIn(String(tokens[second].text.dropFirst()))
            {
                declaration.addAnyPossible()
            }
            var names = 0
            for index in first..<max(first, tokens.count) {
                let token = tokens[index]
                if token.isIdentifier("with") { declaration.addAnyPossible() }
                if token.kind != .identifier && token.kind != .message { continue }
                let isNamed = index + 1 < tokens.count && tokens[index + 1].text == ":" || index > 0 && tokens[index - 1].isIdentifier("let")
                if names < 2 || declaration.isProjection || declaration.kind == .messages || isNamed { declaration.addPossible(token.text) }
                names += 1
            }
        }
    }
}
