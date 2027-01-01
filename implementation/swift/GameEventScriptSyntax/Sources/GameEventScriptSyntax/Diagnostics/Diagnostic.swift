// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Stable phase/code and structured context for a source, binary, linking or runtime failure.
public struct GesDiagnostic: Sendable {
    /// Pipeline stage that owns this diagnostic.
    public let phase: GesDiagnosticPhase
    /// Stable machine-readable classification; use with phase rather than matching English text.
    public let code: String
    /// Human-readable explanation, not a stable comparison key.
    public let message: String
    /// Affected symbol name when available.
    public let symbol: String?
    /// Role of the affected symbol.
    public let symbolKind: GesDiagnosticSymbolKind
    /// Optional original source span.
    public let sourceLocation: GesSourceLocation?
    /// Affected Program name; runtime boundaries may fill missing context.
    public var programName: String?
    /// Affected handler signature; runtime boundaries may fill missing context.
    public var handlerName: String?
    /// Optional implementation-specific details for troubleshooting.
    public let technicalDetails: String?
    /// Whether the diagnostic keeps a script from compiling.
    public let severity: GesDiagnosticSeverity
    /// The earlier declaration that an error of a schema source conflicts with, such as the first of two with one name, or `nil`; its
    /// `moduleName` is empty.
    public let other: GesSourceLocation?

    /// Creates a diagnostic from a stable phase/code pair and optional structured context.
    public init(
        phase: GesDiagnosticPhase,
        code: String,
        message: String = "",
        symbol: String? = nil,
        symbolKind: GesDiagnosticSymbolKind = .unknown,
        sourceLocation: GesSourceLocation? = nil,
        programName: String? = nil,
        handlerName: String? = nil,
        technicalDetails: String? = nil,
        severity: GesDiagnosticSeverity = .error,
        other: GesSourceLocation? = nil
    ) {
        self.phase = phase
        self.code = code
        self.message = message
        self.symbol = symbol
        self.symbolKind = symbolKind
        self.sourceLocation = sourceLocation
        self.programName = programName
        self.handlerName = handlerName
        self.technicalDetails = technicalDetails
        self.severity = severity
        self.other = other
    }
}
