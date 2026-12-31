// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Tells whether a diagnostic keeps a script from compiling; the raw values are stable.
public enum GesDiagnosticSeverity: Int, Sendable {
    /// The source, Program or execution is wrong; every diagnostic that is not of a script's validation has it.
    case error = 1
    /// The source compiles, but probably does not do what it says.
    case warning = 2
}
