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
        let schema: GesResolvedDeclaration
        switch syntax.schema {
        case .type(let name): schema = try typeDeclaration(name)
        case .file(let source): schema = try rootSchema(source)
        case .none: throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "The document names no schema.")
        }
        try Self.check(syntax, schema, parameters, names)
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
            // Reads the values too, so that a form that constructs nothing is an error here as well.
            _ = try GesDocumentReading.read(syntax)
        } catch let error as GesDocumentError {
            throw GesSchemaError(code: error.code, sourceName: "", line: error.line, column: error.column, message: GesDocumentDiagnostic.explain(error.code, limitName: error.limitName, limitValue: error.limit ?? 0))
        }
        return syntax
    }

    static func check(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names) throws {
        if schema.kind != .schema { throw GesSchemaError(code: Code.unknownName, sourceName: "", line: 0, column: 0, message: "'\(schema.name)' is no schema.") }
        if schema.isAbstract {
            throw GesSchemaError(code: Code.invalidAbstract, sourceName: "", line: 0, column: 0, message: "'\(schema.name)' is abstract and describes no document.")
        }
        try GesSchemaAnchors.checkRoot(schema)
        try GesSchemaDocumentCheck.check(syntax, schema, parameters, names)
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
}
