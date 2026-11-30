// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The stores of `document check file.gesd [--store @Type]...`. Every given store file is a root of one read: without
// --store the read covers every handle type its headers name, in the order they first appear; with --store exactly the
// named types, each of which every root must hold (specs/Documents.md#reading-a-store). A root is named by its path as
// given and its imports are read relative to its directory. Pins between the read types resolve within the read.
enum ToolStores {
    static let option = "--store"

    // The handle type names of a `:Store(...)` header in written order, or nil when the text is no store file.
    static func storeTypes(_ text: String) -> [String]? {
        let syntax = GesDocumentReader.readStore(text)
        return syntax.isStore ? syntax.typeNames : nil
    }

    // Reads the stores of the given root files and reports each error as `path(line,column): error code: message`;
    // returns the number of failures.
    static func check(_ files: [(path: String, types: [String])], _ selected: [String], _ schemas: ToolDocumentSchemas, quiet: Bool, _ io: ToolIO) throws -> Int {
        var names = selected
        if names.isEmpty {
            for (_, header) in files {
                for name in header where !names.contains(where: { $0.utf8.elementsEqual(name.utf8) }) { names.append(name) }
            }
        }
        var failed = 0
        var types: [GesHandleType] = []
        for name in names {
            if let type = schemas.handleType(name) {
                types.append(type)
            } else {
                io.line("\(files[0].path): error schema.unknownName: The schemas of --schema declare no handle type @\(name).", toError: true)
                failed += 1
            }
        }
        if types.isEmpty { return failed }
        let roots = files.map { GesStoreRoot(name: $0.path, path: fileName($0.path)) }
        do {
            let stores = try GesStore.read(types, roots: roots, files: Files())
            if !quiet { for store in stores { io.line("Checked store @\(store.type.name): \(count(store.entries.count)).") } }
        } catch let error as GesStoreError {
            for diagnostic in error.diagnostics { io.line("\(place(diagnostic.location)): error \(diagnostic.code): \(diagnostic.message)", toError: true) }
            failed += 1
        } catch GesApiError.invalidArgument(let message) {
            // The parameter suffix matches the C# CLI, whose argument errors name the types parameter.
            io.line("\(files[0].path): error cli.usage: \(message) (Parameter 'types')", toError: true)
            failed += 1
        }
        return failed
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
