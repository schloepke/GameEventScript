// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

/// Compiler output configuration; no host state or file-system paths are required.
public struct GesCompileOptions: Sendable {
    /// Optional debug sections to emit; all are enabled by default.
    public var debugInfo: GesDebugInfoOptions
    /// Application-controlled Program version, independent of the binary format version.
    public var programVersion: UInt64

    /// Creates compilation options with all debug sections and program version zero unless overridden.
    public init(debugInfo: GesDebugInfoOptions = .all, programVersion: UInt64 = 0) {
        self.debugInfo = debugInfo
        self.programVersion = programVersion
    }
}

/// Structured source diagnostics from parsing, validation, or lowering.
public struct GesCompileError: Error, Sendable {
    /// Structured parse, validation or compilation diagnostics.
    public let diagnostics: [GesDiagnostic]

    /// Creates a compilation failure carrying the supplied diagnostics.
    public init(diagnostics: [GesDiagnostic]) { self.diagnostics = diagnostics }
}

/// Compiles one or more source texts into a reusable immutable Program.
public final class GesProgramBuilder {
    var sources: [GesSource] = []
    var options = GesCompileOptions()
    var catalog: (any GesExternalTypeCatalog)?
    var handleTypes: [String: GesHandleType] = [:]
    // The handle type names in first declaration order, as C#'s Dictionary enumerates them; a replacement keeps its place.
    var handleTypeOrder: [String] = []
    var enumerableHandleTypes: Set<String>?
    // What the sources may do with the stores of external types, by name; a type without a mark is unknown.
    var handleAccess: [String: GesHandleAccess] = [:]

    private var schemas: GesSchemaSet?
    private var open: [String]?
    private var imports: [String] = []
    // The messages a host without schemas delivers and takes, such as those of `ges run`; they are known, not imported, so they turn no
    // check on. Those it takes are known by name, with any arguments.
    private(set) var hostReceived: [GesMessageSignature] = []
    private(set) var hostTaken: [String] = []

    /// What the imports of the last `compile(options:)` call brought, the standard ones and those of all sources together; empty before
    /// the first call. After a failed compilation it holds what the valid imports bring, which an editor can offer while a source has
    /// errors.
    public private(set) var imported = GesImports.empty

    /// The warnings of the last `compile(options:)` call, in report order; empty before the first call. Warnings do not
    /// fail a compilation, and a failed compilation reports them as of its validation.
    public private(set) var warnings: [GesDiagnostic] = []

    /// Creates an empty source builder with default compile options. `GameEventScriptProgram.makeBuilder()` is
    /// equivalent.
    public init() {}

    /// Adds source text in input order, strips an initial BOM and uses UnknownSource when no name is supplied. Returns
    /// this builder; performs no file I/O.
    @discardableResult public func addScript(_ text: String, sourceName: String? = nil) -> Self {
        let prepared = text.unicodeScalars.first?.value == 0xfeff ? String(text.unicodeScalars.dropFirst()) : text
        sources.append(GesSource(text: prepared, name: sourceName ?? "UnknownSource", id: UInt32(sources.count)))
        return self
    }

    /// Selects debug sections for subsequent compilation. Returns this builder.
    @discardableResult public func withDebugInfo(_ options: GesDebugInfoOptions = .all) -> Self {
        self.options.debugInfo = options
        return self
    }

    /// Sets the application Program version. Returns this builder.
    @discardableResult public func withProgramVersion(_ version: UInt64) -> Self {
        options.programVersion = version
        return self
    }

    /// Sets declarative external types for semantic validation. Returns this builder; executable bindings belong to the
    /// host.
    @discardableResult public func withExternalTypeCatalog(_ catalog: any GesExternalTypeCatalog) -> Self {
        self.catalog = catalog
        return self
    }

    /// Gives the compiler the schemas that imports name, those written in the sources and those of `withImports(_:)`
    /// (specs/Language.md#imports). A compilation has one set; a later call replaces it and its open list. The set alone brings nothing
    /// into the sources. Neither a host nor an extension registry is needed to compile with it.
    ///
    /// - Parameters:
    ///   - schemas: The schema set.
    ///   - open: What the sources may import themselves, each entry spelled as an import without the word `import`, such as `engine.damage`,
    ///     `@Target` or `inbound DamageEvents leading (drone)`. An entry opens exactly what the same import brings. nil opens everything,
    ///     an empty list nothing. An entry with an error is reported by `compile(options:)` at source `open`, its line being the place in the
    ///     list.
    /// - Returns: This builder.
    @discardableResult public func withSchemas(_ schemas: GesSchemaSet, open: [String]? = nil) -> Self {
        self.schemas = schemas
        self.open = open
        return self
    }

    /// Adds standard imports, which count as if every source had written them (specs/Language.md#imports). Each is spelled as an import
    /// without the word `import`: `engine.damage`, `:SensorContact, @Target from engine.perception` or
    /// `inbound DamageEvents leading (drone)`. They are not bound by the open list of `withSchemas(_:open:)`. An error in one is reported
    /// by `compile(options:)` at source `imports`, its line being the place among all standard imports. Returns this builder.
    @discardableResult public func withImports(_ imports: String...) -> Self { withImports(imports) }

    /// Adds standard imports as `withImports(_:)` with single arguments does. Returns this builder.
    @discardableResult public func withImports(_ imports: some Sequence<String>) -> Self {
        self.imports += imports
        return self
    }

    /// Names the messages a host without schemas delivers, and by name those it takes. They are not imported.
    @_spi(Tool) @discardableResult public func withHostMessages(received: [GesMessageSignature], taken: [String]) -> Self {
        hostReceived = received
        hostTaken = taken
        return self
    }

    /// Declares the handle types the sources may name as `@Name`, usually from `GesSchemaSet.handleTypes`. A later
    /// declaration of the same name replaces an earlier one; the roots of attached and keyed types are known through
    /// `GesHandleType.root` and need not be declared separately. They count as imported, beside the imports of
    /// `withImports(_:)` and of the sources. Returns this builder.
    @discardableResult public func withHandleTypes(_ types: some Sequence<GesHandleType>) -> Self { withHandleTypes(types, access: .unknown) }

    /// Declares handle types as `withHandleTypes(_:)` does and tells the compiler what the sources may do with their
    /// stores (specs/Language.md#ownership): a transaction block that writes a type marked `.readOnly` or `.cached` is a
    /// `validate.invalidVerb` error, while a block on any other type compiles and the host decides when it runs. The mark applies to the given types, not to their roots; a later declaration of a name
    /// replaces its mark. Returns this builder.
    @discardableResult public func withHandleTypes(_ types: some Sequence<GesHandleType>, access: GesHandleAccess) -> Self {
        for type in types {
            handleAccess[type.name] = access
            var current: GesHandleType? = type
            while let handle = current {
                if handleTypes[handle.name] == nil { handleTypeOrder.append(handle.name) }
                if handle === type || handleTypes[handle.name] == nil { handleTypes[handle.name] = handle }
                current = handle.root
            }
        }
        return self
    }

    /// Tells the compiler which handle types the host enumerates (`GesHandleResolver.handles(root:)`), so that a store
    /// read of any other declared type, which reads as nothing, reports a `validate.handleTypeNotEnumerable` warning in
    /// `warnings`. Without this call the compiler does not know and warns about none; each call replaces the previous
    /// set. Names are written without `@`. Returns this builder.
    @discardableResult public func withEnumerableHandleTypes(_ names: some Sequence<String>) -> Self {
        enumerableHandleTypes = Set(names)
        return self
    }

    /// Compiles all accumulated sources into one immutable, validated Program. Explicit options override builder
    /// options for this call.
    ///
    /// - Throws: `GesCompileError` for source diagnostics, or an API error for unsupported debug option
    /// bits.
    public func compile(options: GesCompileOptions? = nil) throws -> GameEventScriptProgram {
        let configuration = options ?? self.options
        guard configuration.debugInfo.rawValue & ~GesDebugInfoOptions.all.rawValue == 0 else { throw GesApiError.invalidArgument("Unknown debug information option") }
        warnings = []
        imported = .empty
        // The lists of the host come before every source; then each source's own rules report, in source order, and the program-wide
        // rules follow.
        var listErrors: [GesDiagnostic] = []
        let openImports = open.map { Self.readImports($0, GesImportResolver.openSource, &listErrors) }
        let standardImports = Self.readImports(imports, GesImportResolver.importsSource, &listErrors)
        var failure: (any Error)? = listErrors.isEmpty ? nil : GesCompileError(diagnostics: listErrors)
        var sourceImports: [GesImportResolver.SourceImports] = []
        var sourceDiagnostics: [GesDiagnostic] = []
        var trees: [(tree: GesSyntaxTree?, imports: [GesImportSyntax])] = []
        for source in sources {
            var imports: [GesImportSyntax] = []
            var tree: GesSyntaxTree?
            do { tree = try GesSyntaxBinder.parse(source, validation: &sourceDiagnostics, imports: &imports) } catch { failure = failure ?? error }
            trees.append((tree, imports))
        }
        // The warnings of imports read what the binder notes; without an import it notes nothing.
        let hasImports = !standardImports.isEmpty || trees.contains { !$0.imports.isEmpty }
        let notes: [GesExchangeNotes]? = failure == nil && hasImports ? sources.map { _ in GesExchangeNotes() } : nil
        var modules: [GesModule] = []
        for (index, source) in sources.enumerated() {
            var name = ""
            if let tree = trees[index].tree {
                do {
                    let module = try GesSyntaxBinder.bind(tree, source, notes: notes?[index])
                    name = module.name
                    modules.append(module)
                } catch { failure = failure ?? error }
            }
            sourceImports.append(.init(source: source, module: name, imports: trees[index].imports))
        }
        let resolver = GesImportResolver(schemas, given: handleTypes, givenOrder: handleTypeOrder, open: openImports, standard: standardImports, sources: sourceImports)
        imported = resolver.describe()
        if let failure { throw failure }
        sourceDiagnostics += resolver.diagnostics
        let (declaredTypes, declaredOrder) = resolver.declaredHandleTypes()
        let validator = GesAstValidator(
            modules: modules,
            catalog: catalog,
            handleTypes: declaredTypes,
            handleTypeOrder: declaredOrder,
            imports: resolver,
            enumerableHandleTypes: enumerableHandleTypes,
            handleAccess: handleAccess,
            hostLibrary: catalog.map(GesHostLibrary.isOffered) ?? false,
            diagnostics: sourceDiagnostics
        )
        defer { warnings = validator.warnings + warnings }
        try validator.validate()
        if let notes { warnings = GesImportCheck.warnings(resolver, catalog: catalog, received: hostReceived, taken: hostTaken, modules: modules, notes: notes) }
        return try GesCompiler(validator, sources: sources, options: configuration).compile()
    }

    // Reads the texts of a list of the host; those with a syntax error are reported and left out.
    private static func readImports(_ texts: [String], _ sourceName: String, _ errors: inout [GesDiagnostic]) -> [GesImportResolver.HostImport] {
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
                errors.append(GesDiagnostic(phase: .parse, code: error.code, message: error.message, symbol: error.symbol, sourceLocation: location, programName: error.moduleName))
            case (nil, nil): break
            }
        }
        return result
    }
}

extension GameEventScriptProgram {
    /// Creates an empty source builder with default compile options; equivalent to `GesProgramBuilder()`. Available
    /// when the Compiler module is imported.
    public static func makeBuilder() -> GesProgramBuilder { .init() }
}

extension GesProgramBuilder {
    /// The lossless syntax tree of one source, also when the source has syntax errors.
    @_spi(Syntax) public static func syntaxTree(_ text: String) -> GesSyntaxTree {
        GesSyntaxParser.parse(text)
    }
}
