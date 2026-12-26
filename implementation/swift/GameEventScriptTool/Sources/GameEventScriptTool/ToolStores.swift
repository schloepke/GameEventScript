// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Tool) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The stores of `document check file.gesd [--store @Type]...`. Every given store file is a root of one read: without
// --store the read covers every handle type its headers name, in the order they first appear; with --store exactly the
// named types, each of which every root must hold (specs/Documents.md#reading-a-store). A root is named by its path as
// given and its imports are read relative to its directory. Pins between the read types resolve within the read. An
// internal type of a Program of --program is read against that Program on a loading host, as the host loads it. Every
// file is read with the store document limits a host has by default (specs/HostRuntime.md#store-document-limits), so what a
// host loads the tools read.
enum ToolStores {
    static let option = "--store"

    // The handle type names of a `:Store(...)` header in written order, or nil when the text is no store file.
    static func storeTypes(_ text: String) -> [String]? { GesDocumentReader.readStoreTypes(text) }

    // Reads the stores of the given root files and reports each error as `path(line,column): error code: message`;
    // returns the number of failures.
    static func check(_ files: [(path: String, types: [String])], _ selected: [String], _ schemas: ToolDocumentSchemas?, _ host: GameEventScriptHost?, quiet: Bool, _ io: ToolIO) throws -> (Int, [GesStore]?) {
        let (failed, stores) = try read(files, selected, schemas, host, io)
        if !quiet, let stores { for store in stores { io.line("Checked store @\(store.type.name): \(count(store.entries.count)).") } }
        return (failed, stores)
    }

    // Reads a document of the state of a store's type against the stores read (specs/Documents.md#state-documents) and
    // reports each error as `path(line,column): error code: message`; returns whether it reads.
    static func checkState(_ path: String, _ text: String, _ owner: GesStore, _ stores: [GesStore], _ io: ToolIO) -> Bool {
        do {
            _ = try GesStore.readState(owner.type, text: text, stores: stores, limits: .stores)
            return true
        } catch let error as GesStoreError {
            for diagnostic in error.diagnostics {
                let location = diagnostic.location
                let place = (location.line ?? 0) > 0 ? "\(path)(\(location.line!),\(location.column!))" : path
                io.line("\(place): error \(diagnostic.code): \(diagnostic.message)", toError: true)
                note(diagnostic, io)
            }
            return false
        } catch {
            io.report(error)
            return false
        }
    }

    // Reads the stores of the given root files: without selected types every type their headers name, in the order they
    // first appear. Reports each error as `path(line,column): error code: message` and returns the number of failures;
    // the stores are nil when the read failed or no type was known.
    static func read(_ files: [(path: String, types: [String])], _ selected: [String], _ schemas: ToolDocumentSchemas?, _ host: GameEventScriptHost?, _ io: ToolIO) throws -> (Int, [GesStore]?) {
        var names = selected
        if names.isEmpty {
            for (_, header) in files {
                for name in header where !names.contains(where: { $0.utf8.elementsEqual(name.utf8) }) { names.append(name) }
            }
        }
        var failed = 0
        var types: [GesHandleType] = []
        for name in names {
            if let type = host?.internalHandleType(name) ?? schemas?.handleType(name) {
                types.append(type)
            } else {
                let declares = host == nil ? "The schemas of --schema declare no" : "Neither --schema nor --program declares a"
                io.line("\(files[0].path): error schema.unknownName: \(declares) handle type @\(name).", toError: true)
                failed += 1
            }
        }
        if types.isEmpty { return (failed, nil) }
        let roots = files.map { GesStoreRoot(name: $0.path, path: fileName($0.path)) }
        do {
            return (failed, try host.map { try $0.readStores(types, roots: roots, files: Files()) } ?? GesStore.read(types, roots: roots, files: Files(), limits: .stores))
        } catch let error as GesStoreError {
            for diagnostic in error.diagnostics {
                io.line("\(place(diagnostic.location)): error \(diagnostic.code): \(diagnostic.message)", toError: true)
                note(diagnostic, io)
            }
        } catch GesApiError.invalidArgument(let message) {
            // The parameter suffix matches the C# CLI, whose argument errors name the types parameter.
            io.line("\(files[0].path): error cli.usage: \(message) (Parameter 'types')", toError: true)
        }
        return (failed + 1, nil)
    }

    // The second position of an error, on a line of its own: the entry that a name or handle does not fit. The message of a repeated
    // id names its first position itself.
    private static func note(_ diagnostic: GesStoreDiagnostic, _ io: ToolIO) {
        guard let other = diagnostic.other, diagnostic.code != GesStoreError.duplicateId else { return }
        io.line("\(place(other)): note: The entry is declared here.", toError: true)
    }

    // The store export of the stores (specs/Documents.md#store-exports): compact JSON with properties in code-point order,
    // the stores in code-point order of their type names and the entries in id order, followed by a line feed.
    static func export(_ stores: [GesStore]) throws -> String {
        let ordered = stores.sorted { GesText.scalarLess($0.type.name, $1.type.name) }
        var output = "{\"stores\":["
        for (storeIndex, store) in ordered.enumerated() {
            if storeIndex > 0 { output += "," }
            output += "{\"entries\":["
            for (index, entry) in store.entries.enumerated() {
                if index > 0 { output += "," }
                do {
                    output += "{\"contentHash\":\"\(try GesSchemaValues.contentHash(store.type, state: entry.value).description)\""
                    output += ",\"handle\":\(try GesValue.handle(entry.handle).jsonValueObject())"
                    output += ",\"state\":\(try entry.value.jsonValueObject())}"
                } catch let error as GesMessageFormatError {
                    throw ToolError.export(error.code, entry.handle.description)
                }
            }
            // Type names are ASCII names, which JSON writes unescaped.
            output += "]"
            if let root = store.type.root { output += ",\"root\":\"\(root.name)\"" }
            output += ",\"type\":\"\(store.type.name)\"}"
        }
        return output + "],\"version\":1}\n"
    }

    // The Programs of --program on a loading host: sources are compiled together with the handle types of --schema,
    // .gesb files are read and loaded in order; both kinds cannot be mixed, as for run. A handle type a Program imports
    // links to a resolver that is never called, as for the import check.
    static func programHost(_ arguments: [String], _ handles: [GesHandleType]?) throws -> GameEventScriptHost {
        let paths = try ToolFiles.expand(arguments)
        let binaries = paths.filter(ToolFiles.isBinary).count
        guard binaries == 0 || binaries == paths.count else {
            throw ToolError.usage("--program accepts either source files compiled together or binary files; inputs cannot be mixed.")
        }
        let programs = binaries == 0 ? [try ToolFiles.compile(paths, handles: handles)] : try paths.map { try ToolFiles.readBinary($0, handles: handles) }
        let builder = GameEventScriptHost.makeBuilder()
        var linked = Set<String>()
        for program in programs {
            for entry in program.bindings where entry.kind == .handleType {
                let name = program.stringConstants.resolve(entry.name)
                if let type = handles?.first(where: { $0.name == name }), linked.insert(name).inserted {
                    try builder.withHandleResolver(ToolFiles.UnusedResolver(), for: type)
                }
            }
        }
        let host = try builder.build()
        for program in programs { _ = try host.load(program) }
        return host
    }

    private static func count(_ entries: Int) -> String { entries == 1 ? "1 entry" : "\(entries) entries" }

    // A location as a file path: the root's directory joined with the root-relative path.
    private static func place(_ location: GesSourceLocation) -> String {
        let path = join(location.moduleName, location.sourceName)
        guard let line = location.line, line > 0 else { return path }
        return "\(path)(\(line),\(location.column.map(String.init) ?? ""))"
    }

    private static func fileName(_ path: String) -> String {
        guard let slash = path.lastIndex(of: "/") else { return path }
        return String(path[path.index(after: slash)...])
    }

    private static func join(_ root: String, _ path: String) -> String {
        guard let slash = root.lastIndex(of: "/") else { return path }
        let directory = slash == root.startIndex ? "/" : String(root[..<slash])
        return directory.hasSuffix("/") ? directory + path : directory + "/" + path
    }

    // Reads a root-relative path below the directory of the root file; a missing, unreadable or invalid UTF-8 file is
    // absent.
    private struct Files: GesStoreFiles {
        func read(root: String, path: String) -> String? { try? ToolFiles.source(join(root, path)) }
    }
}

extension Tool {
    // `store export`: reads store files as one read, as `document check` does, and writes their entries as a store export
    // (specs/Documents.md#store-exports).
    func store(_ arguments: [String]) throws -> Int {
        if arguments.isEmpty || arguments == ["--help"] || arguments == ["-h"] {
            io.line(ToolHelp.store)
            return arguments.isEmpty ? 2 : 0
        }
        guard arguments[0] == "export" else { throw ToolError.usage("Unknown store command '\(arguments[0])'.") }
        var paths: [String] = []
        var schemaArguments: [String] = []
        var storeTypes: [String] = []
        var output: String?
        var format: String?
        var options = true
        var index = 1
        while index < arguments.count {
            let argument = arguments[index]
            if options && argument == "--" {
                options = false
            } else if options && (argument == "--help" || argument == "-h") {
                io.line(ToolHelp.store)
                return 0
            } else if options && ["-o", "--output"].contains(argument) {
                guard output == nil, index + 1 < arguments.count, !arguments[index + 1].hasPrefix("-") else { throw ToolError.usage("Specify one output path after -o or --output. Prefix a path starting with '-' with './'.") }
                index += 1
                output = arguments[index]
            } else if options && argument == "--format" {
                guard format == nil, index + 1 < arguments.count else { throw ToolError.usage("Specify one format after --format: json.") }
                index += 1
                format = arguments[index]
                guard format == "json" else { throw ToolError.usage("Unknown store export format '\(arguments[index])'; the format is json.") }
            } else if options && argument == "--schema" {
                guard index + 1 < arguments.count, !arguments[index + 1].hasPrefix("-"), !arguments[index + 1].trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                    throw ToolError.usage("Specify a schema path after --schema; prefix a path starting with '-' with './'.")
                }
                index += 1
                schemaArguments.append(arguments[index])
            } else if options && argument == ToolStores.option {
                guard index + 1 < arguments.count, arguments[index + 1].hasPrefix("@"), arguments[index + 1].count > 1 else {
                    throw ToolError.usage("Specify a handle type after --store, for example '--store @Unit'.")
                }
                index += 1
                let type = String(arguments[index].dropFirst())
                if storeTypes.contains(where: { $0.utf8.elementsEqual(type.utf8) }) { throw ToolError.usage("The handle type @\(type) is given twice with --store.") }
                storeTypes.append(type)
            } else if options && argument.hasPrefix("-") {
                throw ToolError.usage("Unknown store export option '\(argument)'.")
            } else {
                guard !argument.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw ToolError.usage("Store paths must not be empty.") }
                paths.append(argument)
            }
            index += 1
        }
        guard !paths.isEmpty else { throw ToolError.usage("Specify a store file.") }
        guard !schemaArguments.isEmpty else { throw ToolError.usage("Store export needs --schema.") }
        if let path = output {
            guard !path.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw ToolError.usage("The output path must not be empty.") }
            output = try ToolFiles.fullPath(path)
            try ToolFiles.ensureDistinct(path, from: paths)
        }
        let schemas = try ToolDocumentSchemas.load(schemaArguments)
        var files: [(path: String, types: [String])] = []
        for path in paths {
            let text = try ToolFiles.source(path)
            guard let types = ToolStores.storeTypes(text) else { throw ToolError.usage("'\(path)' is no store file; a store file starts with a :Store(@Type, ...) header.") }
            if files.contains(where: { $0.path.utf8.elementsEqual(path.utf8) }) { throw ToolError.usage("The store file '\(path)' is given twice.") }
            files.append((path, types))
        }
        let (failed, read) = try ToolStores.read(files, storeTypes, schemas, nil, io)
        guard failed == 0, let stores = read else { return 1 }
        let text = try ToolStores.export(stores)
        guard let output else {
            io.write(text)
            return 0
        }
        try ToolFiles.write(Data(text.utf8), to: output)
        let entries = stores.reduce(0) { $0 + $1.entries.count }
        io.line("Exported \(stores.count == 1 ? "1 store" : "\(stores.count) stores") with \(entries == 1 ? "1 entry" : "\(entries) entries") -> \(output).")
        return 0
    }
}
