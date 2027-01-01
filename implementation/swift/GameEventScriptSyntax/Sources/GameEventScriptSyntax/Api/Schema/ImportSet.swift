// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// A named set of imports that an `imports` block of a schema source declares: what a host imports for every script and what it lets
/// scripts import themselves. A host names it in place of an import, as in `withImports("DroneScripts")`; a script cannot
/// (specs/Schemas.md#sets-of-imports).
public final class GesImportSet: Sendable {
    /// The module of the source whose block declares it; empty when that source names none.
    public let module: String
    /// The name, unique among the messages, message sets and sets of imports of the schema set.
    public let name: String
    /// What the host imports, each entry the text of a standard import in one spelling, in source order. An entry may name another set.
    public let imports: [String]
    /// What scripts may import themselves, the entries after `open` without that word, in the same form.
    public let open: [String]
    /// All entries in source order.
    @_spi(Syntax) public let entries: [GesSchemaImportEntrySyntax]
    /// The name of the source that declares it.
    @_spi(Syntax) public let sourceName: String

    init(_ syntax: GesSchemaDeclarationSyntax, module: String, sourceName: String) {
        self.module = module
        self.sourceName = sourceName
        name = syntax.name
        entries = syntax.importEntries
        imports = entries.filter { !$0.isOpen }.map { $0.syntax.text }
        open = entries.filter(\.isOpen).map { $0.syntax.text }
    }
}

extension GesImportSet {
    /// The sets of imports of a schema set by name and in source order. They share the namespace of messages.
    @_spi(Syntax) public struct Names {
        private(set) var byName: [String: GesImportSet] = [:]
        private(set) var ordered: [GesImportSet] = []
        // The source of each set of `ordered` while the schema set loads.
        private var scopes: [GesFileScope] = []

        // A set whose name stands before is judged all the same, but the earlier one keeps the name.
        mutating func add(_ set: GesImportSet, _ scope: GesFileScope, isFirst: Bool) {
            if isFirst && byName[set.name] == nil { byName[set.name] = set }
            ordered.append(set)
            scopes.append(scope)
        }

        // The set that an item of an import names, which has no direction, or nil.
        private func named(_ item: GesImportItem, of syntax: GesImportSyntax) -> GesImportSet? {
            guard syntax.direction == .none, item.kind == .message, let set = byName[item.name], syntax.origin == nil || syntax.origin?.text == set.module else { return nil }
            return set
        }

        // A set may include others, but none that leads back to it, and at most 32 in a row (specs/Schemas.md#sets-of-imports). One error
        // for each group of sets that include each other, at the first of them, and one for each chain that is too long, where it passes the
        // limit.
        mutating func check() {
            defer { scopes = [] }
            if ordered.isEmpty { return }
            let maximumLevels = 32
            var positions: [String: Int] = [:]
            for (index, set) in ordered.enumerated() where positions[set.name] == nil { positions[set.name] = index }
            let included = ordered.map { set in
                set.entries.flatMap { entry in
                    entry.syntax.items.compactMap { item in named(item, of: entry.syntax).map { (set: positions[$0.name]!, item: item) } }
                }
            }
            let cycles = GesSchemaCycles(ordered.count) { included[$0].map(\.set) }

            func report(_ set: Int, _ item: GesImportItem, _ message: String) {
                let place = item.place
                scopes[set].report(
                    GesSchemaError(
                        code: Code.cycle,
                        sourceName: ordered[set].sourceName,
                        line: place.line,
                        column: place.column,
                        message: message,
                        end: (place.endLine, place.endColumn),
                        source: scopes[set].index
                    )
                )
            }

            for index in ordered.indices where cycles.isFirst(index) {
                let (set, item) = included[index].first { cycles.joins(index, $0.set) }!
                report(index, item, "The set of imports '\(ordered[set].name)' includes itself.")
            }
            // The greatest depth at which each set was visited, and the sets of the chains already reported.
            var depths: [Int: Int] = [:]
            var reported: Set<Int> = []
            var path: [Int] = []

            func visit(_ index: Int) {
                if cycles.contains(index) { return }
                if let depth = depths[index], depth >= path.count { return }
                depths[index] = path.count
                path.append(index)
                for (set, item) in included[index] {
                    if path.count < maximumLevels {
                        visit(set)
                        continue
                    }
                    if !reported.contains(set) && !path.contains(where: reported.contains) { report(index, item, "Sets of imports nest more than \(maximumLevels) levels.") }
                    reported.formUnion(path)
                    reported.insert(set)
                }
                path.removeLast()
            }

            for index in ordered.indices { visit(index) }
        }
    }
}

extension GesSchemaSet {
    /// Checks what the sets of imports name: each is resolved as a host resolves it that names it alone with `withImports` and lists nothing as
    /// open (specs/Schemas.md#check-of-sets-of-imports).
    ///
    /// Loading the set does not do it, because an entry may name what only a further source declares; so check the set that the host uses, such
    /// as in a test.
    /// - Returns: Every error, each once and located at its entry, with its `validate.*` code: source by source, each by place, then code; empty
    ///   when a host can use every set.
    public func checkImportSets() -> [GesDiagnostic] { checkImportSets(hostSchemas: nil) }

    /// The same for a tool whose own messages, such as those of `ges.cli`, every script may import.
    @_spi(Syntax) public func checkImportSets(hostSchemas: GesSchemaSet?) -> [GesDiagnostic] {
        let findings = GesSchemaFindings()
        var all: [GesDiagnostic] = []
        for set in importSets {
            let validator = GesScriptValidator().withSchemas(self).withImports(set.name)
            if let hostSchemas { validator.withHostSchemas(hostSchemas) }
            for finding in validator.validate().diagnostics {
                let source = sources.firstIndex { GesText.scalarEqual($0.name, finding.sourceLocation!.sourceName) }!
                findings.add(GesSchemaError.Finding(code: finding.code, message: "", location: finding.sourceLocation, source: source))
                all.append(finding)
            }
        }
        return findings.ordered().map { all[$0.sequence] }
    }
}
