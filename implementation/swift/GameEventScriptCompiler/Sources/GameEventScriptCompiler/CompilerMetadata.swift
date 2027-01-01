// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Stable implementation identity written to every Program's BuildMetadata section.
enum GesCompilerMetadata {
    static let compilerID = "steph.ges.compiler.swift"
    static let compilerVersion = "0.1.0"
}
