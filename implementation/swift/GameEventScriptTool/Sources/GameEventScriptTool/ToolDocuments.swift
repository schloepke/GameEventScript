// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Compiler) @_spi(Tool) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Reads GES documents for the document commands and :show, with the Syntax module's explanation of an error.
enum ToolDocuments {
    struct Failure {
        let line: Int
        let column: Int
        let code: String
        let message: String
    }

    // The document, or nil with the error of reading it; other errors propagate.
    static func read(_ text: String, _ limits: GesDocumentLimits) throws -> (GesDocument?, Failure?) {
        do {
            return (try GesDocument(parsing: text, limits: limits), nil)
        } catch let error as GesDocumentError {
            return (nil, failure(error))
        }
    }

    // The document printed in the recommended layout in the entry order of its text, or nil with the error of reading it;
    // other errors propagate.
    static func formatText(_ text: String) throws -> (String?, Failure?) {
        do {
            return (try GesDocument.format(text, format: GesDocumentFormat(), limits: .stores), nil)
        } catch let error as GesDocumentError {
            return (nil, failure(error))
        }
    }

    // Checks a document whose header names a built-in schema against it (specs/Build.md#built-in-schemas): nil when the
    // header names none, so the document is only read, else the first error or none.
    static func checkBuiltin(_ text: String, _ limits: GesDocumentLimits) throws -> Failure?? {
        guard case .type(let name) = ToolDocumentSchemas.header(text), let provider = try ToolBuiltinSchemas.find(name) else { return nil }
        do {
            try provider.set.checkDocument(text, parameters: nil, limits: limits)
            return .some(nil)
        } catch let error as GesSchemaError {
            return Failure(line: max(1, error.line), column: max(1, error.column), code: error.code, message: error.message)
        }
    }

    private static func failure(_ error: GesDocumentError) -> Failure {
        let message = GesDocumentDiagnostic.explain(error.code, limitName: error.limitName, limitValue: error.limit ?? 0)
        return Failure(line: error.line, column: error.column, code: error.code, message: message)
    }

    static func format(_ path: String, _ failure: Failure) -> String { "\(path)(\(failure.line),\(failure.column)): error \(failure.code): \(failure.message)" }
}

extension Tool {
    func document(_ arguments: [String]) throws -> Int {
        if arguments.isEmpty || arguments == ["--help"] || arguments == ["-h"] {
            io.line(ToolHelp.document)
            return arguments.isEmpty ? 2 : 0
        }
        guard arguments[0] == "check" || arguments[0] == "format" else { throw ToolError.usage("Unknown document command '\(arguments[0])'.") }
        let check = arguments[0] == "check"
        var paths: [String] = []
        var schemaArguments: [String] = []
        var storeTypes: [String] = []
        var programArguments: [String] = []
        var parameterArguments: [String] = []
        var output: String?
        var quiet = false
        var color = false
        var blocks = false
        var options = true
        var index = 1
        while index < arguments.count {
            let argument = arguments[index]
            if options && argument == "--" {
                options = false
            } else if options && (argument == "--help" || argument == "-h") {
                io.line(ToolHelp.document)
                return 0
            } else if options && !check && ["-o", "--output"].contains(argument) {
                guard output == nil, index + 1 < arguments.count, !arguments[index + 1].hasPrefix("-") else { throw ToolError.usage("Specify one output path after -o or --output. Prefix a path starting with '-' with './'.") }
                index += 1
                output = arguments[index]
            } else if options && check && ["-q", "--quiet"].contains(argument) {
                quiet = true
            } else if options && argument == "--schema" {
                guard index + 1 < arguments.count, !arguments[index + 1].hasPrefix("-"), !arguments[index + 1].trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                    throw ToolError.usage("Specify a schema path after --schema; prefix a path starting with '-' with './'.")
                }
                index += 1
                schemaArguments.append(arguments[index])
            } else if options && check && argument == "--param" {
                guard index + 1 < arguments.count else { throw ToolError.usage("Specify name=literal after --param.") }
                index += 1
                let parameter = arguments[index]
                guard let separator = parameter.firstIndex(of: "="), separator != parameter.startIndex else { throw ToolError.usage("A parameter is written name=literal.") }
                parameterArguments.append(parameter)
            } else if options && check && argument == "--program" {
                guard index + 1 < arguments.count, !arguments[index + 1].hasPrefix("-"), !arguments[index + 1].trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                    throw ToolError.usage("Specify a program path after --program; prefix a path starting with '-' with './'.")
                }
                index += 1
                programArguments.append(arguments[index])
            } else if options && check && argument == ToolStores.option {
                guard index + 1 < arguments.count, arguments[index + 1].hasPrefix("@"), arguments[index + 1].count > 1 else {
                    throw ToolError.usage("Specify a handle type after --store, for example '--store @Unit'.")
                }
                index += 1
                let type = String(arguments[index].dropFirst())
                if storeTypes.contains(where: { $0.utf8.elementsEqual(type.utf8) }) { throw ToolError.usage("The handle type @\(type) is given twice with --store.") }
                storeTypes.append(type)
            } else if options && !check && argument == "--blocks" {
                blocks = true
            } else if options && !check && argument == "--color" {
                color = !io.noColor
            } else if options && argument.hasPrefix("-") {
                throw ToolError.usage("Unknown document \(arguments[0]) option '\(argument)'.")
            } else {
                guard !argument.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw ToolError.usage("Document paths must not be empty.") }
                paths.append(argument)
            }
            index += 1
        }
        guard !paths.isEmpty else { throw ToolError.usage("Specify a document file.") }
        guard storeTypes.isEmpty || !schemaArguments.isEmpty || !programArguments.isEmpty else { throw ToolError.usage("--store needs --schema or --program.") }
        guard parameterArguments.isEmpty || !schemaArguments.isEmpty else { throw ToolError.usage("--param needs --schema.") }
        guard check || paths.count == 1 else { throw ToolError.usage("Format accepts exactly one document file.") }
        if let path = output {
            guard !path.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw ToolError.usage("The output path must not be empty.") }
            output = try ToolFiles.fullPath(path)
            do { try ToolFiles.ensureDistinct(path, from: paths) } catch ToolError.usage { throw ToolError.usage("Input and output must be different files.") }
        }
        if check {
            let schemas = try ToolDocumentSchemas.load(schemaArguments)
            if let schemas {
                let bound = schemas.bindParameters(parameterArguments, io)
                if bound != 0 { return bound }
            }
            let host = programArguments.isEmpty ? nil : try ToolStores.programHost(programArguments, schemas?.set.map { ToolSchemaSet(set: $0) })
            var failed = 0
            var documents: [String] = []
            var stores: [(path: String, types: [String])] = []
            // The states of the types the stores of the check hold: a document of one is read after the stores.
            let states = schemas.map { Self.storeStates(paths, storeTypes, $0, host) } ?? []
            var deferred: [(path: String, text: String, state: String)] = []
            // An unreadable file fails like an invalid one; the remaining files are still checked.
            for path in paths {
                let text: String
                do {
                    text = try ToolFiles.source(path)
                } catch {
                    io.report(error)
                    failed += 1
                    continue
                }
                if let types = ToolStores.storeTypes(text) {
                    guard schemas != nil || host != nil else { throw ToolError.usage("The store file '\(path)' needs --schema or --program.") }
                    if stores.contains(where: { $0.path.utf8.elementsEqual(path.utf8) }) { throw ToolError.usage("The store file '\(path)' is given twice.") }
                    stores.append((path, types))
                    continue
                }
                documents.append(path)
                // A document that names its schema may write bare names, which only the schema check reads
                // (specs/Documents.md#type-directed-names); it reports reading errors as well.
                // A built-in schema needs no --schema (specs/Build.md#built-in-schemas).
                let documentSchemas = try schemas ?? ToolDocumentSchemas.builtin()
                let header = ToolDocumentSchemas.header(text)
                // A state document may be as large as a store file, with or without its store in this check. Every other
                // document has the limits of `GesDocument(parsing:)`, so that a valid one reads in the application as well.
                var limits = GesDocumentLimits.default
                if case .type(let name) = header, schemas?.isState(name) == true || host?.isInternalState(name) == true { limits = .stores }
                if case .type(let name) = header, states.contains(name) {
                    deferred.append((path, text, name))
                } else if let header, try documentSchemas.checks(header) {
                    if !documentSchemas.check(path, text, header, limits, io) { failed += 1 }
                } else if try readDocument(path, text, limits) == nil {
                    failed += 1
                }
            }
            guard storeTypes.isEmpty || !stores.isEmpty else { throw ToolError.usage("--store needs a store file.") }
            guard programArguments.isEmpty || !stores.isEmpty else { throw ToolError.usage("--program needs a store file.") }
            var read: [GesStore]?
            if !stores.isEmpty {
                let (storeFailures, storesRead) = try ToolStores.check(stores, storeTypes, schemas, host, quiet: quiet, io)
                failed += storeFailures
                read = storesRead
            }
            if let read {
                for (path, text, state) in deferred {
                    let owner = read.first { !$0.type.isInternal && $0.type.stateName.utf8.elementsEqual(state.utf8) }!
                    if !ToolStores.checkState(path, text, owner, read, io) { failed += 1 }
                }
            }
            if !quiet && failed == 0 && !documents.isEmpty { io.line(documents.count == 1 ? "Checked \(documents[0])." : "Checked \(documents.count) documents.") }
            return failed == 0 ? 0 : 1
        }
        let input = try ToolFiles.source(paths[0])
        var text: String
        // With --schema or a built-in schema, a document with a schema header is formatted as its check reads it, bare
        // names included.
        let formatSchemas = try ToolDocumentSchemas.load(schemaArguments) ?? ToolDocumentSchemas.builtin()
        if let header = ToolDocumentSchemas.header(input), try formatSchemas.checks(header) {
            guard let formatted = formatSchemas.format(paths[0], input, header, GesDocumentFormat(blocks: blocks), io) else { return 1 }
            text = formatted
        } else {
            guard !blocks || !schemaArguments.isEmpty else { throw ToolError.usage("--blocks needs --schema or a document whose header names a built-in schema.") }
            let (formatted, failure) = try ToolDocuments.formatText(input)
            guard let formatted else {
                if let failure { io.line(ToolDocuments.format(paths[0], failure), toError: true) }
                return 1
            }
            text = formatted
        }
        if let output {
            try ToolFiles.write(Data(text.utf8), to: output)
            io.line("Formatted \(paths[0]) -> \(output).")
            return 0
        }
        if io.outputTerminal { text = ToolTextDisplay.expandTabs(text) }
        io.write(color && io.outputTerminal ? RunHighlighting().renderDocument(text) : text)
        return 0
    }

    // The state names of the handle types with a schema that the store files among the paths hold: the types of --store,
    // otherwise every type their headers name. Unreadable files are skipped here; the check reports them.
    private static func storeStates(_ paths: [String], _ selected: [String], _ schemas: ToolDocumentSchemas, _ host: GameEventScriptHost?) -> Set<String> {
        var states = Set<String>()
        for path in paths {
            guard let text = try? ToolFiles.source(path), let types = ToolStores.storeTypes(text) else { continue }
            for name in selected.isEmpty ? types : selected where host?.internalHandleType(name) == nil {
                if let type = schemas.handleType(name), type.hasState { states.insert(type.stateName) }
            }
        }
        return states
    }

    // Reads one document and reports its error as `path(line,column): error code: message`.
    private func readDocument(_ path: String, _ text: String, _ limits: GesDocumentLimits) throws -> GesDocument? {
        let (document, failure) = try ToolDocuments.read(text, limits)
        if let failure { io.line(ToolDocuments.format(path, failure), toError: true) }
        return document
    }
}

// The schemas of `document check --schema`: the given sources read as one schema set, against which each document with
// a header is checked. `:Schema(:Name)` names a schema of the set, or else a built-in schema (ToolBuiltinSchemas), which
// documents also name without --schema. `:Schema('file.gess')` names a file relative to the document, which must be one
// of the given sources; the set then names that source by the header's text, as the runtime matches a file header against
// source names, and every other source by its full path, so no two sources collide.
final class ToolDocumentSchemas {
    // Without --schema: only the built-in schemas.
    static func builtin() throws -> ToolDocumentSchemas { try ToolDocumentSchemas([]) }

    private struct FileKey: Hashable {
        let source: Int
        let name: String
    }

    private let sources: [GesSchemaSource]
    private let fullPaths: [String]
    let set: GesSchemaSet?
    private var fileSets: [FileKey: GesSchemaSet] = [:]
    // The values of --param, which the checks of documents against the set use.
    private var parameters: GesSchemaParameters?

    private init(_ sources: [GesSchemaSource]) throws {
        self.sources = sources
        fullPaths = try sources.map { ToolDocumentSchemas.comparable(try ToolFiles.fullPath($0.name)) }
        set = sources.isEmpty ? nil : try ToolBuiltinSchemas.parse(sources)
    }

    // The schema set of `--schema`, or nil without the option; a schema error throws as for compile.
    static func load(_ arguments: [String]) throws -> ToolDocumentSchemas? {
        var activePath = ""
        guard let sources = try ToolFiles.schemaSources(arguments, activePath: &activePath) else { return nil }
        return try ToolDocumentSchemas(sources)
    }

    // Binds the values of --param, each written name=literal (specs/Build.md#parameters): a source of the set must declare
    // the parameter, and the literal must have its kind and unit. Returns 0, or 2 after reporting the first that does not
    // fit.
    func bindParameters(_ arguments: [String], _ io: ToolIO) -> Int {
        if arguments.isEmpty { return 0 }
        var declarations: [String: (type: GesSchemaTypeSyntax, source: String)] = [:]
        for source in sources {
            for declaration in GesSchemaSourceReader.read(source.text).declarations where declaration.kind == .parameter {
                if let type = declaration.type, declarations[declaration.name] == nil { declarations[declaration.name] = (type, source.name) }
            }
        }
        let values = GesSchemaParameters()
        for argument in arguments {
            let separator = argument.firstIndex(of: "=")!
            let name = String(argument[..<separator])
            let literal = String(argument[argument.index(after: separator)...])
            guard let declared = declarations[name] else {
                io.line("error build.unknownParameter: No source of --schema declares the parameter '\(name)'.", toError: true)
                return 2
            }
            if let message = BuildContext.typeError(name, literal, "no literal", declared) {
                io.line("error build.parameterType: \(message)", toError: true)
                return 2
            }
            _ = try? values.with(name, literal: literal)
        }
        parameters = values
        return 0
    }

    // The handle types of the set.
    var handleTypes: [GesHandleType] { self.set?.handleTypes ?? [] }

    // The handle type of the set with this name, or nil.
    func handleType(_ name: String) -> GesHandleType? { set?.handleTypes.first { $0.name.utf8.elementsEqual(name.utf8) } }

    // Whether the name is the state of a handle type the set declares.
    func isState(_ name: String) -> Bool { handleTypes.contains { scalarEqual($0.stateName, name) } }

    // The schema header of a document: the schema or file it names; nil for a document without one.
    static func header(_ text: String) -> GesDocumentSchemaSyntax? {
        let header = GesDocumentReader.readHeader(text)
        return header == .none ? nil : header
    }

    // Whether a document with this header is checked against a schema: a file header with --schema, a type header with
    // --schema or naming a built-in schema. Other documents are only read.
    func checks(_ header: GesDocumentSchemaSyntax?) throws -> Bool {
        switch header {
        case .type(let name): return try set != nil || ToolBuiltinSchemas.find(name) != nil
        case .file: return set != nil
        default: return false
        }
    }

    // Checks a document with a schema header against that schema and reports the first error, a reading error included; a
    // document without a header has nothing to check against.
    func check(_ path: String, _ text: String, _ header: GesDocumentSchemaSyntax, _ limits: GesDocumentLimits, _ io: ToolIO) -> Bool {
        run(path, header, io) { set in
            try set.checkDocument(text, parameters: set === self.set || fileSets.values.contains { $0 === set } ? parameters : nil, limits: limits)
            return ""
        } != nil
    }

    // Prints a document with a schema header in the recommended layout, its bare names written bare again, or reports the
    // first error of its check and returns nil.
    func format(_ path: String, _ text: String, _ header: GesDocumentSchemaSyntax, _ format: GesDocumentFormat, _ io: ToolIO) -> String? {
        run(path, header, io) { set in try set.formatDocument(text, format: format, limits: .stores) }
    }

    // Runs an action on the set the header names and reports its schema error; nil when it fails.
    private func run(_ path: String, _ header: GesDocumentSchemaSyntax, _ io: ToolIO, _ action: (GesSchemaSet) throws -> String) -> String? {
        do {
            switch header {
            case .none:
                return ""
            case .type(let name):
                // The set of --schema when it declares the schema, else a built-in schema, else the set's error.
                if let set, ToolBuiltinSchemas.declares(set, name) { return try action(set) }
                if let provider = try ToolBuiltinSchemas.find(name) { return try action(try provider.set) }
                return try action(set!)
            case .file(let name):
                guard let set = try fileSet(path, name) else {
                    io.line("\(path): error schema.unknownName: The schema file '\(name)' is none of the files given with --schema.", toError: true)
                    return nil
                }
                return try action(set)
            }
        } catch let error as GesSchemaError {
            for value in error.diagnostics {
                let source = value.sourceLocation?.sourceName ?? ""
                let place = value.sourceLocation?.line.map { "\(source.isEmpty ? path : source)(\($0),\(value.sourceLocation?.column ?? 0))" } ?? path
                io.line("\(place): error \(value.code): \(value.message)", toError: true)
            }
            return nil
        } catch {
            io.report(error)
            return nil
        }
    }

    // The set for a file header, or nil when the file is none of the given sources.
    private func fileSet(_ path: String, _ name: String) throws -> GesSchemaSet? {
        let directory = URL(fileURLWithPath: try ToolFiles.fullPath(path)).deletingLastPathComponent()
        let fullPath = ToolDocumentSchemas.comparable(URL(fileURLWithPath: name, relativeTo: directory).standardizedFileURL.path)
        guard set != nil, let index = fullPaths.firstIndex(of: fullPath) else { return nil }
        let key = FileKey(source: index, name: name)
        if let set = fileSets[key] { return set }
        var renamed: [GesSchemaSource] = []
        for (other, source) in sources.enumerated() {
            renamed.append(GesSchemaSource(name: other == index ? name : try ToolFiles.fullPath(source.name), text: source.text))
        }
        let set = try ToolBuiltinSchemas.parse(renamed)
        fileSets[key] = set
        return set
    }

    // Paths compare as the file system does: case-insensitively on macOS.
    private static func comparable(_ path: String) -> String {
        #if os(macOS)
            return path.lowercased()
        #else
            return path
        #endif
    }
}
