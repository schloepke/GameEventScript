// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Stable pipeline stage in which a diagnostic originated.
public enum GesDiagnosticPhase: Int, Sendable {
    /// Source tokenization or grammar recognition.
    case parse = 1
    /// Source semantic validation.
    case validate = 2
    /// Bytecode generation: limits of the whole Program and inline assembly.
    case compile = 3
    /// Portable binary decoding or validation.
    case decode = 4
    /// Resolving a Program against a host.
    case link = 5
    /// Execution of script or native callbacks.
    case runtime = 6
    /// Reading, validating or binding schema sources, or checking a document against them; most codes begin with `schema.`.
    case schema = 7
    /// Reading a GES document; codes begin with `document.`.
    case document = 8
}
