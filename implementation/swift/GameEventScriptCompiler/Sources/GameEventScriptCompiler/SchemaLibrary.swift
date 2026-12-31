// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Builtin) import GameEventScriptRuntime

/// The schema modules that every compiler ships, `ges.geometry` and `ges.host` (specs/Schemas.md#modules-of-ges). They stand beside the
/// schema set of a compilation, not in it.
@_spi(Tool) public enum GesSchemaLibrary {
    /// The name of each module with its source.
    public static let modules: [(module: String, source: GesSchemaSource)] = [
        ("ges.geometry", GesSchemaSource(name: "Geometry.gess", text: geometryText)), ("ges.host", GesSchemaSource(name: "Host.gess", text: hostText)),
    ]

    // Both modules, read once per process when a compilation first needs them: Swift initializes a static once, whatever thread asks
    // first, so this needs no lock of its own. A test reads them, so they are never refused.
    static let set = try! GesSchemaSet(builtinSources: modules.map(\.source))
}
