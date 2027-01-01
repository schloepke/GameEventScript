// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Tool) import GameEventScriptCompiler
@_spi(Builtin) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// GES's own schemas that the CLI embeds (specs/Build.md#built-in-schemas): an ordered list of providers, each a name and
// the schema set that its generated code embeds. A document header `:Schema(:Name)` resolves from the set of --schema
// first, if it declares the name, and then from the providers in order. A later schema library plugs in as one more
// provider. A source the CLI reads is GES's own when its text is a provider's embedded source, so that `schema check`,
// `schema generate` and --schema accept the shipped `.gess` files; every other source may not declare names that begin
// with Ges and an uppercase letter (schema.reservedName). The modules that the compiler ships, `ges.geometry` and `ges.host`, are
// providers without schemas, like the CLI's own messages (`ges.cli`): they are listed, printed and recognized, but no document
// header finds anything in them.
enum ToolBuiltinSchemas {
    struct Provider: Sendable {
        // The name that `schema builtin` lists, which is also the name of its document root or of its module.
        let name: String
        private let load: @Sendable () throws -> GesSchemaSet

        init(_ name: String, _ load: @escaping @Sendable () throws -> GesSchemaSet) {
            self.name = name
            self.load = load
        }

        // The embedded schema set, which the generated code parses once.
        var set: GesSchemaSet { get throws { try load() } }

        // Whether the set declares a schema of this exact name.
        func declares(_ schema: String) throws -> Bool { try ToolBuiltinSchemas.declares(set, schema) }
    }

    private static let schemas = [Provider("GesBuild") { try Build.GesBuildSchemas.set }]

    // The messages that `run` exchanges with every program.
    static let cli = try! GesSchemaSet(builtinSources: [GesSchemaSource(name: "ges.cli", text: ToolCliSchema.text)])

    static let providers: [Provider] = schemas + [Provider("ges.cli") { cli }] + GesSchemaLibrary.modules.map { module in Provider(module.module) { try GesSchemaSet(builtinSources: [module.source]) } }

    // The provider whose set declares the schema, or nil; two providers that both declare it are ambiguous.
    static func find(_ schema: String) throws -> Provider? {
        var found: Provider?
        for provider in schemas where try provider.declares(schema) {
            if let found { throw ToolError.schema("schema.ambiguousName", "The built-in schemas \(found.name) and \(provider.name) both declare ':\(schema)'.") }
            found = provider
        }
        return found
    }

    // The provider of a name that `schema builtin` accepts: a provider's name or a schema that it declares.
    static func named(_ name: String) throws -> Provider? {
        let plain = name.hasPrefix(":") ? String(name.dropFirst()) : name
        if let provider = providers.first(where: { $0.name.utf8.elementsEqual(plain.utf8) }) { return provider }
        return try find(plain)
    }

    // Reads sources as one schema set: as GES's own when every text is the embedded source of a provider, otherwise with
    // the rules of every other schema.
    static func parse(_ sources: [GesSchemaSource]) throws -> GesSchemaSet {
        if !sources.isEmpty, try sources.allSatisfy({ try isBuiltin($0.text) }) { return try GesSchemaSet(builtinSources: sources) }
        return try GesSchemaSet(sources: sources)
    }

    // Reads GES's own sources whatever their text, for the test that generates the embedded code again after a change of a
    // built-in schema, which the content match no longer recognizes.
    static func parseOwn(_ sources: [GesSchemaSource]) throws -> GesSchemaSet { try GesSchemaSet(builtinSources: sources) }

    // Whether a set declares a schema of this exact name.
    static func declares(_ set: GesSchemaSet, _ schema: String) -> Bool {
        set.schemas.contains { $0.kind == .schema && $0.name.utf8.elementsEqual(schema.utf8) }
    }

    private static func isBuiltin(_ text: String) throws -> Bool {
        let normalized = text.replacingCRLF()
        if GesSchemaLibrary.modules.contains(where: { $0.source.text.utf8.elementsEqual(normalized.utf8) }) || ToolCliSchema.text.utf8.elementsEqual(normalized.utf8) { return true }
        for provider in schemas {
            for source in try provider.set.sources where source.text.utf8.elementsEqual(normalized.utf8) { return true }
        }
        return false
    }
}

extension String {
    // The text with every CRLF written as LF, as the embedded sources are.
    fileprivate func replacingCRLF() -> String {
        guard utf8.contains(13) else { return self }
        var scalars = String.UnicodeScalarView()
        var previous: Unicode.Scalar?
        for scalar in unicodeScalars {
            if scalar == "\n", previous == "\r" { scalars.removeLast() }
            scalars.append(scalar)
            previous = scalar
        }
        return String(scalars)
    }
}
