// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Checks scripts without compiling them, for editors and tools that need no compiler. It takes what `GesProgramBuilder` of the Compiler takes
/// and finds the same errors and warnings as its `validate()`, which uses it. Only the limits of a whole Program and the instructions of inline
/// assembly are left to the compiler.
public final class GesScriptValidator {
    private var sources: [GesSource] = []
    private var enumerableHandleTypes: Set<String>?
    // What the sources may do with the stores of external types, by name; a type without a mark is unknown.
    private var handleAccess: [String: GesHandleAccess] = [:]
    private var schemas: GesSchemaSet?
    private var open: [String]?
    private var imports: [String] = []
    private var hostSchemas: GesSchemaSet?
    private var messageStrictness = GesMessageStrictness.warn

    /// Creates a validator without sources and schemas.
    public init() {}

    /// Adds a source under a name that its diagnostics show, `UnknownSource` when nil. An initial byte order mark does not count as text.
    /// Returns this validator.
    @discardableResult public func addScript(_ text: String, sourceName: String? = nil) -> Self {
        let prepared = text.unicodeScalars.first?.value == 0xfeff ? String(text.unicodeScalars.dropFirst()) : text
        sources.append(GesSource(text: prepared, name: sourceName ?? "UnknownSource", id: UInt32(sources.count), givenText: text))
        return self
    }

    /// Gives the validator the schemas that imports name, those written in the sources and those of `withImports(_:)`
    /// (specs/Language.md#imports). A validation has one set; a later call replaces it and its open list. The set alone brings nothing
    /// into the sources. The modules `ges.geometry` and `ges.host` need no set.
    ///
    /// - Parameters:
    ///   - schemas: The schema set.
    ///   - open: What the sources may import themselves, each entry spelled as an import without the word `import`, such as `engine.damage`,
    ///     `@Target` or `inbound DamageEvents leading (drone)`. An entry opens exactly what the same import brings. nil opens everything,
    ///     the modules that GES ships included, unless a standard import names a set of imports (`GesSchemaSet.importSets`): then the
    ///     sets say what is open. A list, also an empty one that opens nothing, replaces what they say. An entry with an error is reported
    ///     by `validate()` at source `open`, its line being the place in the list.
    /// - Returns: This validator.
    @discardableResult public func withSchemas(_ schemas: GesSchemaSet, open: [String]? = nil) -> Self {
        self.schemas = schemas
        self.open = open
        return self
    }

    /// Adds standard imports, which count as if every source had written them (specs/Language.md#imports). Each is spelled as an import
    /// without the word `import`: `engine.damage`, `:SensorContact, @Target from engine.perception` or
    /// `inbound DamageEvents leading (drone)`. The name of a set of imports, such as `DroneScripts`, stands for what its block in the
    /// schemas lists (specs/Schemas.md#sets-of-imports); errors in it are located there. They are not bound by the open list of
    /// `withSchemas(_:open:)`. An error in one is reported by `validate()` at source `imports`, its line being the place among all standard imports. Returns this validator.
    @discardableResult public func withImports(_ imports: String...) -> Self { withImports(imports) }

    /// Adds standard imports as `withImports(_:)` with single arguments does. Returns this validator.
    @discardableResult public func withImports(_ imports: some Sequence<String>) -> Self {
        self.imports += imports
        return self
    }

    /// Gives the validator a second set, with the messages that a tool exchanges with every script, such as `ges.cli`. It stands beside that of
    /// `withSchemas(_:open:)`, which is searched first, and brings nothing by itself either.
    @_spi(Syntax) @discardableResult public func withHostSchemas(_ schemas: GesSchemaSet) -> Self {
        hostSchemas = schemas
        return self
    }

    /// Says how the validation judges the messages that the sources exchange with the host and with each other (specs/Language.md#message-checks):
    /// a handler that no message reaches (`validate.unreachableHandler`) and a send that nothing takes (`validate.undeliverableSend`). Without
    /// this call they are warnings. Returns this validator.
    @discardableResult public func withMessageStrictness(_ strictness: GesMessageStrictness) -> Self {
        messageStrictness = strictness
        return self
    }

    /// Tells the validator what the sources may do with the stores of external handle types (specs/Language.md#ownership): a transaction
    /// block that writes a type marked `.readOnly` or `.cached` is a `validate.invalidVerb` error, while a block on any other type
    /// compiles and the host decides when it runs. A mark applies to the named type, not to its roots, whether `withImports(_:)` or a
    /// source imports it. The mark of a type that no import brings has no effect. A later call replaces the marks of the
    /// names it gives and keeps all others. Names are written without `@`. Returns this validator.
    @discardableResult public func withHandleAccess(_ access: GesHandleAccess, for names: [String]) -> Self {
        for name in names { handleAccess[name] = access }
        return self
    }

    /// Tells the validator which handle types the host enumerates (`GesHandleResolver.handles(root:)`), so that a store
    /// read of any other declared type, which reads as nothing, reports a `validate.handleTypeNotEnumerable` warning. Without this call it does not know and warns about none; each call replaces the previous
    /// set. Names are written without `@`. Returns this validator.
    @discardableResult public func withEnumerableHandleTypes(_ names: some Sequence<String>) -> Self {
        enumerableHandleTypes = Set(names)
        return self
    }

    /// Checks the sources with their imports and gives every error and warning, also those beside syntax errors
    /// (specs/Diagnostics.md#hidden-findings). It never fails: what a source, an import or an entry of the open list says wrong becomes a
    /// diagnostic of the result.
    public func validate() -> GesScriptValidation {
        let findings = GesFindings()
        // The lists of the host come before every source.
        let openImports = readImports(open ?? [], GesImportResolver.openSource, isOpen: true, findings)
        let standardImports = readImports(imports, GesImportResolver.importsSource, isOpen: false, findings)
        var sourceImports: [GesImportResolver.SourceImports] = []
        var modules: [GesModule] = []
        var notes: [GesExchangeNotes] = []
        var unbound: [[GesSyntaxValidator.Position: Bool]] = []
        for source in sources {
            var names: [GesSyntaxValidator.Position: Bool] = [:]
            let tree = GesSyntaxBinder.parse(source, findings, unbound: &names)
            let note = GesExchangeNotes()
            sourceImports.append(.init(source: source, module: tree.moduleName, imports: GesImportSyntax.readAll(tree)))
            let module = GesSyntaxBinder.bind(tree, source, notes: note, findings)
            modules.append(module)
            findings.addSource(source, module)
            notes.append(note)
            unbound.append(names)
        }
        let unread = (open: openImports.count < (open?.count ?? 0), standard: standardImports.count < imports.count)
        let resolver = GesImportResolver(schemas, hostSchemas, openCount: open?.count, open: openImports, standard: standardImports, sources: sourceImports, findings: findings, unread: unread)
        let model = GesAstValidator(
            modules: modules,
            notes: notes,
            unbound: unbound,
            imports: resolver,
            enumerableHandleTypes: enumerableHandleTypes,
            handleAccess: handleAccess,
            findings: findings
        )
        model.validate()
        GesImportCheck.judge(resolver, messageStrictness, modules: modules, notes: notes, findings)
        let diagnostics = findings.finish()
        return .init(self, diagnostics, resolver.describe(), sources, diagnostics.contains { $0.severity == .error } ? nil : model)
    }

    // Reads the texts of a list of the host; those with a syntax error are reported and left out.
    private func readImports(_ texts: [String], _ sourceName: String, isOpen: Bool, _ findings: GesFindings) -> [GesImportResolver.HostImport] {
        var result: [GesImportResolver.HostImport] = []
        for (index, text) in texts.enumerated() {
            switch GesImportSyntax.parse(text) {
            case (let syntax?, _): result.append(.init(syntax: syntax, line: index + 1))
            case (nil, let error?):
                let location = GesSourceLocation(
                    sourceName: sourceName,
                    line: index + 1,
                    column: error.column,
                    endLine: index + 1,
                    endColumn: error.endColumn,
                    moduleName: error.moduleName
                )
                findings.hidden.hideImports()
                findings.add(
                    GesDiagnostic(phase: .parse, code: error.code, message: error.message, symbol: error.symbol, sourceLocation: location, programName: error.moduleName),
                    rank: GesImportResolver.rank(isOpen: isOpen, line: index + 1, openCount: open?.count ?? 0)
                )
            case (nil, nil): break
            }
        }
        return result
    }
}
