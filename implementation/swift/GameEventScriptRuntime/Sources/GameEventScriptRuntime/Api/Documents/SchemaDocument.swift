// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// A GES document read against the schema its header names, as generated models read their documents.
///
/// The header `:Schema(:Name)` names one of the expected schemas, the document passes the schema's check, and its entries
/// are the plain value that a model converts. Errors carry their position and field path.
public struct GesSchemaDocument {
    /// The code of a document whose header names no expected schema.
    public static let schemaMismatch = "document.schemaMismatch"

    /// The schema the header names.
    public let schema: String

    /// The document's entries as a Record of ``schema``, which a model of it converts.
    public let value: GesValue

    private let syntax: GesDocumentSyntax

    // The values the check gave bare names and blocks, by offset: a block's or lone word's record Map.
    private let given: [Int: GesDocumentNode]

    /// Reads document text whose header names one of the expected schemas and checks it against that schema.
    /// - Parameters:
    ///   - text: The document text.
    ///   - schemas: The schema set that declares the expected schemas.
    ///   - expected: The schemas the header may name.
    /// - Throws: `GesDocumentError` when the text is no document, its header names no expected schema or one that is no
    ///   concrete schema of the set (``schemaMismatch``), or it breaks the schema, with the `document.*` code, its position and the field path.
    public init(_ text: String, schemas: GesSchemaSet, expected: [String]) throws(GesDocumentError) {
        let syntax = GesDocumentReader.read(text, names: true)
        // Bare names have their values once the check gave them.
        var value = GesValue.nothing
        do {
            if syntax.hasNames { try GesDocumentReading.validate(syntax) } else { value = try GesDocumentReading.read(syntax).0 }
        } catch let error as GesDocumentError {
            throw error
        } catch {
            throw GesDocumentError(code: "document.invalidLiteral", line: 1, column: 1)
        }
        var named: String?
        if case .type(let name) = syntax.schema { named = name }
        guard let name = named, expected.contains(where: { GesText.scalarEqual($0, name) }) else {
            let wanted = expected.map { ":" + $0 }.joined(separator: " or ")
            throw GesDocumentError(code: Self.schemaMismatch, line: 1, column: 1, message: "The document names \(named.map { ":" + $0 } ?? "no schema") where \(wanted) is expected.")
        }
        let failure: GesDocumentError?
        let declaration: GesResolvedDeclaration
        do {
            declaration = try schemas.typeDeclaration(name)
        } catch {
            throw GesDocumentError(code: Self.schemaMismatch, line: 1, column: 1, message: "The schema set declares no :\(name).")
        }
        // Only a concrete schema of the set describes a document, as for GesSchemaSet.checkDocument.
        if declaration.kind != .schema || declaration.isAbstract {
            throw GesDocumentError(code: Self.schemaMismatch, line: 1, column: 1, message: "The document names :\(name), which is no schema that describes a document.")
        }
        let chosen: GesUnionChoices?
        let names: [Int: GesDocumentNode]
        do {
            (failure, chosen, names, _) = try GesSchemaDocumentCheck.choosing(syntax, declaration, nil, names: schemas.names)
        } catch {
            throw GesDocumentError(code: Self.schemaMismatch, line: 1, column: 1, message: "The schema set cannot check :\(name): \(error).")
        }
        if let failure { throw failure }
        if syntax.hasNames {
            do {
                value = try GesDocumentReading.read(syntax, names: names).0
            } catch let error as GesDocumentError {
                throw error
            } catch {
                throw GesDocumentError(code: "document.invalidLiteral", line: 1, column: 1)
            }
        }
        schema = name
        var shaped = GesSchemaValues.keptFailures(declaration, GesSchemaValues.documentShapes(declaration, value, chosen: chosen))
        // An added field is a Record of its schema with every default, since no model fills it in; the whole value is then as a store
        // keeps it (specs/Schemas.md#added-fields).
        if declaration.reachesOpen {
            do {
                shaped = try GesSchemaValues.normalizeState(declaration, shaped, schemas.names.schemas, chosen: chosen)
            } catch {
                throw GesDocumentError(code: Self.schemaMismatch, line: 1, column: 1, message: "The document does not fit :\(name).")
            }
        }
        self.value = shaped
        self.syntax = syntax
        given = names
    }

    /// Prints a Record of a schema of the set as document text with the header `:Schema(:Name)` of its type name, which
    /// ``init(_:schemas:expected:)`` reads back to the same Record, as generated models print their documents.
    ///
    /// The text holds its fields in Record order in the recommended layout of a checked document
    /// (specs/Documents.md#recommended-layout): nested records as Maps, the values its fields read by name bare, and a Box,
    /// Poly or Disc of the geometry library as the Map or List a document writes it as. Computed fields, which a document never
    /// writes, are left out of the Record and of every nested record whose schema is known, as a decoded value or an internal
    /// store's state holds them.
    /// - Parameters:
    ///   - record: The Record with its stored fields, as a model's `toStoredValue()` gives it, and optionally its computed fields.
    ///   - schemas: The schema set that declares the Record's schema.
    ///   - format: The layout options.
    /// - Returns: LF-terminated document text with the schema header first.
    /// - Throws: `GesApiError.invalidArgument` when `record` is no Record of a concrete schema of the set, holds a key its
    ///   schema, or an open one in it, has neither a stored nor a computed field for, or holds a value without readable literal text, such as another External value.
    public static func text(_ record: GesValue, schemas: GesSchemaSet, format: GesDocumentFormat = .init()) throws(GesApiError) -> String {
        guard record.kind == .record, let name = record.customTypeName, GesDocumentSchema.isRecordTypeName(name) else {
            throw GesApiError.invalidArgument("A document of a schema prints a Record of that schema.")
        }
        let declaration: GesResolvedDeclaration
        do {
            declaration = try schemas.typeDeclaration(name)
        } catch {
            throw GesApiError.invalidArgument("The schema set declares no :\(name).")
        }
        if declaration.kind != .schema || declaration.isAbstract {
            throw GesApiError.invalidArgument(":\(name) is no schema that describes a document.")
        }
        guard record.asMap!.keyStorage.allSatisfy(GesNames.plain) else { throw GesApiError.invalidArgument("A document Record needs field names as keys.") }
        // Reading rejects a field the schema does not declare, so printing does too; computed fields are left out.
        if let key = record.asMap!.keyStorage.first(where: { key in
            !declaration.fields.contains { GesText.scalarEqual($0.name, key) } && !GesDocumentFormatter.isComputed(declaration, key)
        }) {
            throw GesApiError.invalidArgument(":\(name) declares no field '\(key)'.")
        }
        // The same at any depth for the open schemas, so that no field another set added prints as one nobody can read.
        if GesSchemaValues.holdsAdded(declaration, record, unknown: true) {
            throw GesApiError.invalidArgument("The :\(name) holds a field that an open schema of the set does not have.")
        }
        guard GesDocumentFormatter.isPrintable(record, handles: true, geometry: true) else {
            throw GesApiError.invalidArgument("A document cannot contain External values other than geometry, Dice rolls below 1, Handlers of a system endpoint or Records without a type name.")
        }
        return GesDocumentFormatter.printChecked(typeHeader: true, name, record, declaration, schemas.names, nil, format)
    }

    /// Places an error of converting ``value`` into a model at the value of its path in the document: the deepest entry the
    /// path names, and a List for an element of it, since paths name no index.
    /// - Parameter error: The conversion error.
    /// - Returns: A document error with the error's code and path.
    public func error(for error: GesWireError) -> GesDocumentError {
        var node = syntax.root
        var offset = 0
        for segment in error.path.split(separator: ".", omittingEmptySubsequences: false) {
            let name = segment.prefix { $0 != "[" && $0 != ":" }
            guard let current = node, case .map(let keys, let values, _, let valueOffsets, _) = Self.entries(resolved(current)), let index = keys.firstIndex(where: { GesText.scalarEqual($0, String(name)) }) else { break }
            node = values[index]
            offset = valueOffsets[index]
            if segment.contains("[") { break }
        }
        let (line, column) = syntax.location(offset)
        return GesDocumentError(code: error.code, line: line, column: column, path: error.path, message: "\(error) at line \(line), column \(column).")
    }

    // The record Map a checked block or lone word spells, or the node itself.
    private func resolved(_ node: GesDocumentNode) -> GesDocumentNode {
        switch node {
        case .block(let block): given[block.offset] ?? node
        case .name(_, _, _, _, let offset): given[offset] ?? node
        default: node
        }
    }

    // The entries of a Map or of a Record form.
    static func entries(_ node: GesDocumentNode) -> GesDocumentNode? {
        if case .map = node { return node }
        guard case .form("record", let labels, let arguments, _, _) = node, let positions = GesLiteralForms.positions("record", labels), let fields = positions.firstIndex(of: 1) else { return nil }
        if case .map = arguments[fields] { return arguments[fields] }
        return nil
    }

    // Where the entries begin that `entries` gives for a node at `start`.
    static func entriesStart(_ node: GesDocumentNode, _ start: Int) -> Int {
        guard case .form("record", let labels, _, _, let offsets) = node, !offsets.isEmpty, let fields = GesLiteralForms.positions("record", labels)?.firstIndex(of: 1) else { return start }
        return offsets[fields]
    }
}
