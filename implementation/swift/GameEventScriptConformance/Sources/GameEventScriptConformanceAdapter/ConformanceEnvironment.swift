// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime

/// What a case's compiler knows without schemas of its own: the declarations of `conformance/fixtures/Environment/environment.gess` and
/// the modules that GES ships, all as standard imports.
enum ConformanceEnvironment {
    // The standard imports of the modules that GES ships, which a case with handle types also gets.
    static let modules = ["ges.geometry", "ges.host"]

    // The adapter runs in the checkout it was built in.
    private static let schemas = Result {
        var root = URL(fileURLWithPath: #filePath)
        for _ in 0..<6 { root.deleteLastPathComponent() }
        let text = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/Environment/environment.gess"), encoding: .utf8)
        return try GesSchemaSet(sources: [GesSchemaSource(name: "environment.gess", text: text)])
    }

    static func configure(_ builder: GesProgramBuilder) throws { builder.withSchemas(try schemas.get()).withImports(["conformance.environment"] + modules) }

    static func configure(_ validator: GesScriptValidator) throws { validator.withSchemas(try schemas.get()).withImports(["conformance.environment"] + modules) }

    /// The setup of a case with handle types: all of them and the modules that GES ships.
    static func configure(_ builder: GesProgramBuilder, handles: GesSchemaSet) { builder.withSchemas(handles).withImports(handles.handleTypes.map { "@" + $0.name } + modules) }

    static func configure(_ validator: GesScriptValidator, handles: GesSchemaSet) { validator.withSchemas(handles).withImports(handles.handleTypes.map { "@" + $0.name } + modules) }
}
