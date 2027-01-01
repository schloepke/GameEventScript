// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// What `GesScriptValidator.validate()` or `GesProgramBuilder.validate()` found in the sources. It is immutable and keeps what
/// `GesProgramBuilder.compile(_:options:)` needs to compile them without checking them again.
public final class GesScriptValidation {
    /// Every error and warning: those of the open list and the standard imports first, then source by source in the order in which
    /// they were added, each by position (specs/Diagnostics.md#order-of-the-findings).
    public let diagnostics: [GesDiagnostic]

    /// What the imports brought, the standard ones and those of all sources together. With errors it holds what the valid imports bring,
    /// which an editor can offer while a source is unfinished.
    public let imports: GesImports

    /// Whether an error keeps the sources from compiling; warnings do not.
    public var hasErrors: Bool { model == nil }

    @_spi(Syntax) public let validator: GesScriptValidator
    @_spi(Syntax) public let sources: [GesSource]
    // The model of valid sources, nil with an error.
    @_spi(Syntax) public let model: GesAstValidator?

    init(_ validator: GesScriptValidator, _ diagnostics: [GesDiagnostic], _ imports: GesImports, _ sources: [GesSource], _ model: GesAstValidator?) {
        self.validator = validator
        self.diagnostics = diagnostics
        self.imports = imports
        self.sources = sources
        self.model = model
    }
}
