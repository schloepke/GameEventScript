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

    init(_ load: () throws -> GesSchemaSet) {
        do {
            schemas = try load()
            diagnostics = []
        } catch {
            schemas = nil
            // Loading throws nothing else.
            diagnostics = (error as? GesSchemaError)?.diagnostics ?? [GesDiagnostic(phase: .schema, code: GesSchemaDiagnostic.syntax, message: "\(error)")]
        }
    }
}
