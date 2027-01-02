// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Tool) import GameEventScriptCompiler
import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Discovery and atomic replacement belong to the executable, never the portable libraries.
enum ToolFiles {
    static func fullPath(_ path: String) throws -> String {
        guard !path.contains("\0") else { throw ToolError.usage("Paths must not contain NUL.") }
        return URL(fileURLWithPath: path).standardizedFileURL.path
    }

    static func expand(_ arguments: [String]) throws -> [String] {
        var paths: [String] = []
        var seen = Set<[UInt8]>()

        func add(_ path: String) throws { if seen.insert(Array(try fullPath(path).utf8)).inserted { paths.append(path) } }

        for argument in arguments {
            _ = try fullPath(argument)
            if !argument.contains(where: { $0 == "*" || $0 == "?" }) || FileManager.default.fileExists(atPath: argument) {
                try add(argument)
                continue
            }
            let directory = (argument as NSString).deletingLastPathComponent
            let pattern = (argument as NSString).lastPathComponent
            guard !directory.contains(where: { $0 == "*" || $0 == "?" }), !pattern.contains("**") else { throw ToolError.usage("Wildcards are supported only in file names; recursive patterns are not supported.") }
            let expression = "\\A" + pattern.map { character in character == "*" ? ".*" : character == "?" ? "." : NSRegularExpression.escapedPattern(for: String(character)) }.joined() + "\\z"
            let regex = try NSRegularExpression(pattern: expression, options: [.dotMatchesLineSeparators])
            let matches = try FileManager.default.contentsOfDirectory(atPath: directory.isEmpty ? "." : directory).filter { name in
                guard regex.firstMatch(in: name, range: NSRange(name.startIndex..., in: name)) != nil else { return false }
                var isDirectory: ObjCBool = false
                let path = directory.isEmpty ? name : (directory as NSString).appendingPathComponent(name)
                return FileManager.default.fileExists(atPath: path, isDirectory: &isDirectory) && !isDirectory.boolValue
            }.sorted(by: GesText.scalarLess)
            guard !matches.isEmpty else { throw ToolError.io("No source files match '\(argument)'.") }
            for name in matches { try add(directory.isEmpty ? name : (directory as NSString).appendingPathComponent(name)) }
        }
        return paths
    }

    static func source(_ path: String) throws -> String {
        let data = try Data(contentsOf: URL(fileURLWithPath: path))
        guard let text = String(data: data, encoding: .utf8) else { throw ToolError.encoding(path) }
        return text
    }

    // The text of a file with its byte order mark, which Foundation drops.
    static func exactSource(_ path: String) throws -> String {
        let data = try Data(contentsOf: URL(fileURLWithPath: path))
        let text = String(decoding: data, as: UTF8.self)
        guard text.utf8.elementsEqual(data) else { throw ToolError.encoding(path) }
        return text
    }

    // The UTF-8 sources of `--schema`, each named by its path as given or expanded; nil without the option.
    static func schemaSources(_ arguments: [String], activePath: inout String) throws -> [GesSchemaSource]? {
        if arguments.isEmpty { return nil }
        var sources: [GesSchemaSource] = []
        for path in try expand(arguments) {
            activePath = path
            sources.append(GesSchemaSource(name: path, text: try source(path)))
        }
        return sources
    }

    // The messages of the CLI (`ges.cli`), which its sources handle and send without an import of their own.
    private static let cliImports = ["inbound Main from ges.cli", "outbound Console by name from ges.cli"]

    // A compilation with the schemas and imports of the options. The CLI's own messages come with them unless `--import` names all
    // imports; `run` exchanges them with every program and brings them always. Their module can be imported in any case. Messages are
    // judged only for `check`, `compile` and a run of Main: programs that a scenario, the console or another program meets exchange
    // further ones.
    static func builder(_ schemas: ToolSchemaSet?, messages: GesMessageStrictness = .off, isRun: Bool = true) -> GesProgramBuilder {
        let builder = GesProgramBuilder().withHostSchemas(ToolBuiltinSchemas.cli).withMessageStrictness(messages)
        schemas?.apply(to: builder)
        if isRun || schemas?.imports == nil { builder.withImports(cliImports) }
        return builder
    }

    // With `findingsTo` the warnings are printed there, and a failed validation throws all its findings, so that the caller prints one list.
    static func compile(_ paths: [String], schemas: ToolSchemaSet? = nil, debug: Bool = true, messages: GesMessageStrictness = .off, isRun: Bool = true, findingsTo io: ToolIO? = nil) throws -> GameEventScriptProgram {
        let builder = builder(schemas, messages: messages, isRun: isRun).withDebugInfo(debug ? .all : .none)
        for path in paths { builder.addScript(try source(path), sourceName: path) }
        let validation = builder.validate()
        if validation.hasErrors { throw GesCompileError(diagnostics: io == nil ? validation.diagnostics.filter { $0.severity == .error } : validation.diagnostics) }
        io?.warnings(validation.diagnostics)
        io?.messageNote(validation.diagnostics)
        return try builder.compile(validation)
    }

    static func isBinary(_ path: String) -> Bool { (path as NSString).pathExtension.lowercased() == "gesb" }

    static func read(_ path: String, schemas: ToolSchemaSet? = nil) throws -> GameEventScriptProgram {
        if isBinary(path) { return try readBinary(path, schemas: schemas) }
        return try compile([path], schemas: schemas)
    }

    // A binary Program carries the handle types it was compiled with; they must match the schemas of `--schema`.
    static func readBinary(_ path: String, schemas: ToolSchemaSet?) throws -> GameEventScriptProgram {
        let program = try GameEventScriptProgram.read(Array(Data(contentsOf: URL(fileURLWithPath: path))))
        try checkImports(program, schemas: schemas)
        return program
    }

    // Checks every handle type a binary Program imports against the schemas of `--schema`. A type the schemas declare
    // links on a throwaway host whose resolvers are never called, so the comparison is the runtime's own; a type they
    // do not declare fails with the same code. Without `--schema` nothing is checked.
    static func checkImports(_ program: GameEventScriptProgram, schemas: ToolSchemaSet?) throws {
        guard let schemas, schemas.set != nil else { return }
        var builder: GesHostBuilder?
        for entry in program.bindings where entry.kind == .handleType {
            let name = program.stringConstants.resolve(entry.name)
            guard let type = schemas.handleType(name) else {
                throw ToolError.link(
                    GesDiagnostic(
                        phase: .link,
                        code: GesDiagnosticCodes.linkMismatchedHandleType,
                        message: "The schemas declare no handle type @\(name), which the Program was compiled with.",
                        symbol: name,
                        programName: program.moduleName
                    )
                )
            }
            builder = try (builder ?? hostBuilder()).withHandleResolver(UnusedResolver(), for: type)
        }
        if let builder { _ = try builder.build().load(program) }
    }

    // A host with the native parts of the modules that GES ships, so that it loads what a compilation with `ges.geometry` and `ges.host`
    // accepts.
    static func hostBuilder() -> GesHostBuilder {
        GameEventScriptHost.makeBuilder().withExternalTypeRegistry(GesGeometryLibrary.externalTypes()).withExtensionRegistry(GesHostLibrary.extensions(next: GesGeometryLibrary.extensions()))
    }

    struct UnusedResolver: GesHandleResolver {
        func resolve(_ call: GesHandleResolveCall) throws { throw ToolError.io("The import check reads no state.") }
    }

    static func ensureDistinct(_ output: String, from inputs: [String]) throws {
        let destination = try fullPath(output)
        for input in inputs {
            let source = try fullPath(input)
            #if os(macOS)
                let same = source.lowercased() == destination.lowercased()
            #else
                let same = source == destination
            #endif
            if same { throw ToolError.usage("Input and output must be different files.") }
        }
    }

    static func write(_ data: Data, to path: String) throws {
        let destination = URL(fileURLWithPath: try fullPath(path))
        try FileManager.default.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
        try data.write(to: destination, options: .atomic)
    }

    // Replaces a file as a whole or not at all and keeps its permissions; of a symbolic link it replaces the file it points to.
    static func replace(_ data: Data, at path: String) throws {
        let target = URL(fileURLWithPath: path).resolvingSymlinksInPath()
        let temporary = target.deletingLastPathComponent().appendingPathComponent(".ges-\(UUID().uuidString).tmp")
        defer { try? FileManager.default.removeItem(at: temporary) }
        try data.write(to: temporary, options: .withoutOverwriting)
        if let mode = try FileManager.default.attributesOfItem(atPath: target.path)[.posixPermissions] { try FileManager.default.setAttributes([.posixPermissions: mode], ofItemAtPath: temporary.path) }
        if rename(temporary.path, target.path) != 0 { throw ToolError.io(String(cString: strerror(errno))) }
    }
}
