// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

func compileError(_ phase: GesDiagnosticPhase, _ code: String, _ message: String, _ location: GesSourceLocation, symbol: String? = nil, kind: GesDiagnosticSymbolKind = .unknown) -> GesCompileError {
    .init(diagnostics: [.init(phase: phase, code: code, message: message, symbol: symbol, symbolKind: kind, sourceLocation: location, programName: location.moduleName)])
}

// A diagnostic of any compiler phase with its standard message, unless `message` replaces it.
func compileError(_ code: String, _ location: GesSourceLocation, symbol: String? = nil, kind: GesDiagnosticSymbolKind = .unknown, phase: GesDiagnosticPhase = .validate, message: String? = nil) -> GesCompileError {
    compileError(phase, code, message ?? diagnosticMessage(code, symbol: symbol), location, symbol: symbol, kind: kind)
}

// What the validation should have refused, so its diagnostic tells of a defect of the compiler rather than of the source.
func invariantViolation(_ message: String, _ location: GesSourceLocation, symbol: String? = nil) -> GesCompileError {
    compileError(.compile, GesDiagnosticCodes.compileInvariantViolation, message, location, symbol: symbol)
}
