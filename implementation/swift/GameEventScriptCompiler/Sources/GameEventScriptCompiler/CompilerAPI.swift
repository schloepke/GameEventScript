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
    private let validator = GesScriptValidator()
    private var options = GesCompileOptions()

    /// The warnings of the last validation, that of `validate()` or `compile(options:)`, in the order of its findings and also when it found
    /// errors; empty before the first one.
    public private(set) var warnings: [GesDiagnostic] = []

    /// Creates an empty source builder with default compile options. `GameEventScriptProgram.makeBuilder()` is
    /// equivalent.
    public init() {}

    /// Adds source text in input order, strips an initial BOM and uses UnknownSource when no name is supplied. Returns
    /// this builder; performs no file I/O.
    @discardableResult public func addScript(_ text: String, sourceName: String? = nil) -> Self {
        validator.addScript(text, sourceName: sourceName)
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

    /// Gives the compiler the schemas that imports name, those written in the sources and those of `withImports(_:)`
    /// (specs/Language.md#imports). A compilation has one set; a later call replaces it and its open list. The set alone brings nothing
    /// into the sources. The modules `ges.geometry` and `ges.host` need no set. Neither a host nor an extension registry is needed to compile with it.
    ///
    /// - Parameters:
    ///   - schemas: The schema set.
    ///   - open: What the sources may import themselves, each entry spelled as an import without the word `import`, such as `engine.damage`,
    ///     `@Target` or `inbound DamageEvents leading (drone)`. An entry opens exactly what the same import brings. nil opens everything,
    ///     the modules that GES ships included, unless a standard import names a set of imports (`GesSchemaSet.importSets`): then the
    ///     sets say what is open. A list, also an empty one that opens nothing, replaces what they say. An entry with an error is reported
    ///     by `validate()` at source `open`, its line being the place in the list.
    /// - Returns: This builder.
    @discardableResult public func withSchemas(_ schemas: GesSchemaSet, open: [String]? = nil) -> Self {
        validator.withSchemas(schemas, open: open)
        return self
    }

    /// Adds standard imports, which count as if every source had written them (specs/Language.md#imports). Each is spelled as an import
    /// without the word `import`: `engine.damage`, `:SensorContact, @Target from engine.perception` or
    /// `inbound DamageEvents leading (drone)`. The name of a set of imports, such as `DroneScripts`, stands for what its block in the
    /// schemas lists (specs/Schemas.md#sets-of-imports); errors in it are located there. They are not bound by the open list of
    /// `withSchemas(_:open:)`. An error in one is reported by `validate()` at source `imports`, its line being the place among all standard imports. Returns this builder.
    @discardableResult public func withImports(_ imports: String...) -> Self { withImports(imports) }

    /// Adds standard imports as `withImports(_:)` with single arguments does. Returns this builder.
    @discardableResult public func withImports(_ imports: some Sequence<String>) -> Self {
        validator.withImports(imports)
        return self
    }

    /// Gives the compiler a second set, with the messages that a tool exchanges with every script, such as `ges.cli`. It stands beside that of
    /// `withSchemas(_:open:)`, which is searched first, and brings nothing by itself either.
    @_spi(Tool) @discardableResult public func withHostSchemas(_ schemas: GesSchemaSet) -> Self {
        validator.withHostSchemas(schemas)
        return self
    }

    /// Says how the validation judges the messages that the sources exchange with the host and with each other (specs/Language.md#message-checks):
    /// a handler that no message reaches (`validate.unreachableHandler`) and a send that nothing takes (`validate.undeliverableSend`). Without
    /// this call they are warnings. The compiled Program is the same at every level. Returns this builder.
    @discardableResult public func withMessageStrictness(_ strictness: GesMessageStrictness) -> Self {
        validator.withMessageStrictness(strictness)
        return self
    }

    /// Tells the compiler what the sources may do with the stores of external handle types (specs/Language.md#ownership): a transaction
    /// block that writes a type marked `.readOnly` or `.cached` is a `validate.invalidVerb` error, while a block on any other type
    /// compiles and the host decides when it runs. A mark applies to the named type, not to its roots, whether `withImports(_:)` or a
    /// source imports it. The mark of a type that the compilation does not import has no effect. A later call replaces the marks of the
    /// names it gives and keeps all others. Names are written without `@`. Returns this builder.
    @discardableResult public func withHandleAccess(_ access: GesHandleAccess, for names: [String]) -> Self {
        validator.withHandleAccess(access, for: names)
        return self
    }

    /// Tells the compiler which handle types the host enumerates (`GesHandleResolver.handles(root:)`), so that a store
    /// read of any other declared type, which reads as nothing, reports a `validate.handleTypeNotEnumerable` warning in
    /// `warnings`. Without this call the compiler does not know and warns about none; each call replaces the previous
    /// set. Names are written without `@`. Returns this builder.
    @discardableResult public func withEnumerableHandleTypes(_ names: some Sequence<String>) -> Self {
        validator.withEnumerableHandleTypes(names)
        return self
    }

    /// Checks the sources with their imports and gives every error and warning, also those beside syntax errors
    /// (specs/Diagnostics.md#hidden-findings). It never fails: what a source, an import or an entry of the open list says wrong becomes a
    /// diagnostic of the result.
    public func validate() -> GesScriptValidation {
        let validation = validator.validate()
        warnings = validation.diagnostics.filter { $0.severity == .warning }
        return validation
    }

    /// Validates and compiles all accumulated sources into one immutable, validated Program. Explicit options override builder options for
    /// this call.
    ///
    /// - Throws: `GesCompileError` with every error that `validate()` finds, without its warnings, or as `compile(_:options:)` says.
    public func compile(options: GesCompileOptions? = nil) throws -> GameEventScriptProgram { try compile(validate(), options: options) }

    /// Compiles what `validate()` checked, without checking it again. Later changes of this builder, except for the options, have no effect
    /// on it.
    ///
    /// - Parameters:
    ///   - validation: A result of this builder's `validate()`.
    ///   - options: Options that override those of the builder for this call.
    /// - Throws: `GesCompileError` with the errors of `validation`, if it has any. A valid source fails only when the whole Program exceeds a
    ///   limit of its format (`GesDiagnosticCodes.compileNumericLimitExceeded`) or its inline assembly is wrong
    ///   (`GesDiagnosticCodes.compileInvalidAssembly`, `GesDiagnosticCodes.compileUnresolvedSymbol`). An API error reports unsupported debug
    ///   option bits or the validation of another builder.
    public func compile(_ validation: GesScriptValidation, options: GesCompileOptions? = nil) throws -> GameEventScriptProgram {
        guard validation.validator === validator else { throw GesApiError.invalidArgument("The validation comes from another builder.") }
        let configuration = options ?? self.options
        guard configuration.debugInfo.rawValue & ~GesDebugInfoOptions.all.rawValue == 0 else { throw GesApiError.invalidArgument("Unknown debug information option") }
        guard let model = validation.model else { throw GesCompileError(diagnostics: validation.diagnostics.filter { $0.severity == .error }) }
        do { return try GesCompiler(model, sources: validation.sources, options: configuration).compile() } catch let error as GesProgramFormatError {
            // Only a defect of the compiler makes a Program its own validator refuses.
            let message = "The compiler made an invalid Program, which is a defect of the compiler: \(error.message)"
            throw GesCompileError(diagnostics: [.init(phase: .compile, code: GesDiagnosticCodes.compileInvariantViolation, message: message, programName: model.moduleName)])
        }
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
