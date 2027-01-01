// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) public struct GesAssembly {
    @_spi(Syntax) public let output: String?
    @_spi(Syntax) public let declarations: [(name: String, export: Bool)]
    @_spi(Syntax) public let lines: [GesAssemblyLine]
    @_spi(Syntax) public let predicate: Bool
    @_spi(Syntax) public let location: GesSourceLocation
}

@_spi(Syntax) public struct GesAssemblyLine {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let label: Bool
    @_spi(Syntax) public let operands: [GesExpression]
    @_spi(Syntax) public let location: GesSourceLocation
}
