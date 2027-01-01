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

        mutating func add(_ set: GesImportSet) {
            byName[set.name] = set
            ordered.append(set)
        }

        // The set that an item of an import names, which has no direction, or nil.
        private func named(_ item: GesImportItem, of syntax: GesImportSyntax) -> GesImportSet? {
            guard syntax.direction == .none, item.kind == .message, let set = byName[item.name], syntax.origin == nil || syntax.origin?.text == set.module else { return nil }
            return set
        }

        // A set may include others, but none that leads back to it, and at most 32 in a row (specs/Schemas.md#sets-of-imports).
        func check() throws {
            // The levels of each set: 1 when it includes none, 0 while it is being checked.
            var levels: [String: Int] = [:]

            func visit(_ set: GesImportSet, _ depth: Int) throws -> Int {
                if let known = levels[set.name] { return known }
                levels[set.name] = 0
                var own = 1
                for entry in set.entries {
                    for item in entry.syntax.items {
                        guard let included = named(item, of: entry.syntax) else { continue }
                        let below = depth < Self.maximumLevels ? try visit(included, depth + 1) : Self.maximumLevels
                        guard below > 0, below < Self.maximumLevels else {
                            throw GesSchemaError(
                                code: Code.cycle,
                                sourceName: set.sourceName,
                                line: item.place.line,
                                column: item.place.column,
                                message: below == 0 ? "The set of imports '\(included.name)' includes itself." : "Sets of imports nest more than \(Self.maximumLevels) levels.",
                                end: (item.place.endLine, item.place.endColumn)
                            )
                        }
                        own = max(own, below + 1)
                    }
                }
                levels[set.name] = own
                return own
            }

            for set in ordered { _ = try visit(set, 1) }
        }

        private static let maximumLevels = 32
    }
}
