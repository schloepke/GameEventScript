// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What `GesSchemaSet.validate(sources:)` found in schema sources.
public struct GesSchemaValidation: Sendable {
    /// Every finding, each an error in the phase `.schema`: source by source in the order given, each by place, then code
    /// (specs/Schemas.md#source-errors).
    public let diagnostics: [GesDiagnostic]

    /// Whether an error keeps the sources from being a set.
    public var hasErrors: Bool { schemas == nil }

    /// The set, or `nil` exactly with an error.
    public let schemas: GesSchemaSet?

    /// The sources as given, those of a set they extend first.
    let sources: [GesSchemaSource]

    /// For each of `diagnostics` the position of its source in `sources`.
    let diagnosticSources: [Int]

    init(_ sources: [GesSchemaSource], _ load: () throws -> GesSchemaSet) {
        self.sources = sources
        do {
            schemas = try load()
            diagnostics = []
            diagnosticSources = []
        } catch {
            schemas = nil
            // Loading throws nothing else.
            let error = error as! GesSchemaError
            diagnostics = error.diagnostics
            diagnosticSources = error.diagnosticSources
        }
    }
}
