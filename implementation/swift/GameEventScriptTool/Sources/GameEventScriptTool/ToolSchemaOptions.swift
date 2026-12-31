// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Tool) import GameEventScriptCompiler
import GameEventScriptRuntime

// The schema set of `--schema`, nil without the option, with what the sources of a command import: what a host registers of the set
// (nil), or with `--import` just what that names, and what `--open` lets them import themselves; nil opens everything. Imports of
// `--import` also replace those of the CLI's own messages.
struct ToolSchemaSet {
    let set: GesSchemaSet?
    var imports: [String]?
    var open: [String]?

    func handleType(_ name: String) -> GesHandleType? { set?.handleTypes.first { $0.name == name } }

    func apply(to builder: GesProgramBuilder) {
        if let set { builder.withSchemas(set, open: open) }
        builder.withImports(imports ?? registered)
    }

    // Every handle type, external type and extension namespace of the set. Messages stay out, because their direction is unknown.
    private var registered: [String] {
        guard let set else { return [] }
        var namespaces: Set<String> = []
        let extensions = set.extensions.map(\.namespace).filter { namespaces.insert($0).inserted }
        return set.handleTypes.map { "@" + $0.name } + set.externalTypes.map { ":" + $0.name } + extensions.map { ":" + $0 }
    }
}

// The options `--schema`, `--import`, `--open` and `--messages` of the commands that compile. The given schema sources are read as one schema
// set. The CLI registers no resolver, so only programs that do not read handle state can load.
struct ToolSchemaOptions {
    private var schemas: [String] = []
    private var imports: [String]?
    private var open: [String]?

    // The level of `--messages`, or nil without the option.
    private(set) var messages: GesMessageStrictness?

    // Reads one of the options at `index` and its value; false for any other argument.
    mutating func read(_ arguments: [String], at index: inout Int) throws -> Bool {
        let option = arguments[index]
        if option == "--messages" {
            guard messages == nil else { throw ToolError.usage("Specify --messages only once.") }
            let levels: [String: GesMessageStrictness] = ["off": .off, "warn": .warn, "error": .error]
            guard index + 1 < arguments.count, let level = levels[arguments[index + 1]] else { throw ToolError.usage("Specify off, warn or error after --messages.") }
            messages = level
            index += 1
            return true
        }
        guard ["--schema", "--import", "--open"].contains(option) else { return false }
        let value = index + 1 < arguments.count ? arguments[index + 1] : "-"
        let isBlank = value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        guard !value.hasPrefix("-"), option != "--schema" || !isBlank else {
            throw ToolError.usage(
                option == "--schema"
                    ? "Specify a schema path after --schema; prefix a path starting with '-' with './'."
                    : "Specify an import after \(option), such as '@Target' or 'inbound DamageEvents'."
            )
        }
        index += 1
        switch option {
        case "--schema": schemas.append(value)
        // An empty text imports or opens nothing, which only a list without entries says.
        case "--import": imports = (imports ?? []) + (isBlank ? [] : [value])
        default: open = (open ?? []) + (isBlank ? [] : [value])
        }
        return true
    }

    // Fails when an option needs another one. `--import` alone names the modules that GES ships.
    func check() throws {
        guard schemas.isEmpty, open != nil else { return }
        throw ToolError.usage("--open needs the schemas of --schema.")
    }

    // What the sources import, or nil without `--schema` and `--import`.
    func load() throws -> ToolSchemaSet? {
        var activePath = ""
        return try load(activePath: &activePath)
    }

    func load(activePath: inout String) throws -> ToolSchemaSet? {
        if let sources = try ToolFiles.schemaSources(schemas, activePath: &activePath) { return ToolSchemaSet(set: try ToolBuiltinSchemas.parse(sources), imports: imports, open: open) }
        return imports == nil ? nil : ToolSchemaSet(set: nil, imports: imports, open: open)
    }
}
