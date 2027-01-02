// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

private typealias Code = GesSchemaDiagnostic

extension GesSchemaSet {
    /// Checks a GES document against the schema of its header: a type name, or for a file name the one schema of the source
    /// with that name that no other schema of it refers to. `GesSchema.checkDocument` ignores the header.
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    /// - Throws: `GesSchemaError` with a `document.*` code and its position, or a `schema.*` code when no schema is
    ///   determined.
    public func checkDocument(_ text: String, parameters: GesSchemaParameters? = nil) throws {
        try checkDocument(text, parameters: parameters, limits: .default)
    }

    /// Checks a document like ``checkDocument(_:parameters:)``, read with limits of its own.
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    ///   - limits: The limits of the text.
    /// - Throws: The errors of ``checkDocument(_:parameters:)``.
    @_spi(Tool)
    public func checkDocument(_ text: String, parameters: GesSchemaParameters?, limits: GesDocumentLimits) throws {
        let syntax = try Self.readDocument(text, limits)
        try Self.check(syntax, try schema(of: syntax), parameters, names)
    }

    private func schema(of syntax: GesDocumentSyntax) throws -> GesResolvedDeclaration {
        switch syntax.schema {
        case .type(let name): return try typeDeclaration(name)
        case .file(let source): return try rootSchema(source)
        case .none: throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "The document names no schema.")
        }
    }

    /// Finds every error of a GES document against the schema of its header, where ``checkDocument(_:parameters:)`` ends at the first
    /// one (specs/Documents.md#all-errors).
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    /// - Returns: The findings, none for a document that holds.
    public func validateDocument(_ text: String, parameters: GesSchemaParameters? = nil) -> GesDocumentValidation { validateDocument(text, parameters: parameters, limits: .default) }

    /// Finds every error of a GES document like ``validateDocument(_:parameters:)``, with limits of its own.
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    ///   - limits: The limits of the text read.
    /// - Returns: The findings, none for a document that holds.
    @_spi(Tool)
    public func validateDocument(_ text: String, parameters: GesSchemaParameters?, limits: GesDocumentLimits) -> GesDocumentValidation {
        do {
            try checkDocument(text, parameters: parameters, limits: limits)
            return GesDocumentValidation(diagnostics: [])
        } catch {
            return Self.errors(text, parameters, limits, names) { try schema(of: $0) }
        }
    }

    // All errors of a document: those of reading it, and of what could be read those of its forms and of its check.
    static func errors(_ text: String, _ parameters: GesSchemaParameters?, _ limits: GesDocumentLimits, _ names: GesSchemaSet.Names, schemaOf: (GesDocumentSyntax) throws -> GesResolvedDeclaration) -> GesDocumentValidation {
        let syntax = GesDocumentReader.readAll(text, names: true, maximumInputScalars: limits.scalars, maximumItems: limits.items)
        var errors = GesDocumentValidation.Collecting(syntax.bytes)
        errors.add(syntax.diagnostics)
        guard let root = syntax.root else { return errors.result() }
        var unknown: Set<Int> = []
        let forms = GesDocumentReading.errors(syntax, root, unknown: &unknown)
        errors.add(forms)
        // A limit ends the reading.
        if !syntax.hasReadableHeader || forms.last?.limitName != nil { return errors.result() }
        do {
            let schema = try schemaOf(syntax)
            try require(schema)
            if let parameters { try GesSchemaBinder.checkParameters(schema, parameters) }
            errors.add(GesSchemaDocumentCheck.errors(syntax, schema, parameters, names: names, unknown: unknown, broken: syntax.broken).errors)
        } catch {
            // Finding the schema throws nothing else.
            errors.add(error as! GesSchemaError)
        }
        return errors.result()
    }

    /// Prints a document whose header names a schema of the set in the recommended layout, the values its fields read by
    /// name written bare (specs/Documents.md#recommended-layout).
    /// - Parameters:
    ///   - text: The document text.
    ///   - format: The layout options.
    ///   - limits: The limits of the text read.
    /// - Returns: The document text in the recommended layout.
    /// - Throws: The errors of ``checkDocument(_:parameters:)``.
    @_spi(Tool)
    public func formatDocument(_ text: String, format: GesDocumentFormat, limits: GesDocumentLimits) throws -> String {
        let syntax = try Self.readDocument(text, limits)
        let schema: GesResolvedDeclaration
        let typeHeader: Bool
        let schemaName: String
        switch syntax.schema {
        case .type(let name): (schema, typeHeader, schemaName) = (try typeDeclaration(name), true, name)
        case .file(let source): (schema, typeHeader, schemaName) = (try rootSchema(source), false, source)
        case .none: throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "The document names no schema.")
        }
        try Self.check(syntax, schema, nil, names)
        let (_, chosen, given, _) = try GesSchemaDocumentCheck.choosing(syntax, schema, nil, names: names)
        let value = GesSchemaValues.documentShapes(schema, try GesDocumentReading.read(syntax, names: given).0, chosen: chosen)
        return GesDocumentFormatter.printChecked(typeHeader: typeHeader, schemaName, value, schema, names, syntax.root!, format)
    }

    static func readDocument(_ text: String, _ limits: GesDocumentLimits) throws -> GesDocumentSyntax {
        // A schema check reads bare names (specs/Documents.md#type-directed-names).
        let syntax = GesDocumentReader.read(text, names: true, maximumInputScalars: limits.scalars, maximumItems: limits.items)
        do {
            // A form that constructs nothing is an error here as well.
            try GesDocumentReading.validate(syntax)
        } catch let error as GesDocumentError {
            throw GesSchemaError(code: error.code, sourceName: "", line: error.line, column: error.column, message: GesDocumentDiagnostic.explain(error.code, limitName: error.limitName, limitValue: error.limit ?? 0))
        }
        return syntax
    }

    static func check(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names) throws {
        try require(schema)
        try GesSchemaDocumentCheck.check(syntax, schema, parameters, names)
    }

    // A document has a schema that describes one.
    private static func require(_ schema: GesResolvedDeclaration) throws {
        if schema.kind != .schema { throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "'\(schema.name)' is no schema.") }
        if schema.isAbstract {
            throw GesSchemaError(code: Code.invalidAbstract, sourceName: "", line: 0, column: 0, message: "'\(schema.name)' is abstract and describes no document.")
        }
        try GesSchemaAnchors.checkRoot(schema)
    }
}

extension GesSchema {
    /// Checks a GES document against this schema, whatever its header says.
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    /// - Throws: `GesSchemaError` with a `document.*` code and its position, or a `schema.*` code when this is no schema or a
    ///   parameter value has another kind.
    public func checkDocument(_ text: String, parameters: GesSchemaParameters? = nil) throws {
        try GesSchemaSet.check(try GesSchemaSet.readDocument(text, .default), declaration, parameters, names)
    }

    /// Finds every error of a GES document against this schema, whatever its header says.
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    /// - Returns: The findings, none for a document that holds.
    @_spi(Tool)
    public func validateDocument(_ text: String, parameters: GesSchemaParameters? = nil) -> GesDocumentValidation {
        do {
            try checkDocument(text, parameters: parameters)
            return GesDocumentValidation(diagnostics: [])
        } catch {
            return GesSchemaSet.errors(text, parameters, .default, names) { _ in declaration }
        }
    }
}
