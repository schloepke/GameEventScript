// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A schema source or a binding that breaks a rule. Callers branch on `code`, a stable `schema.*` code; a document check
/// reports a `document.*` code. The message is informative text.
public struct GesSchemaError: Error, Sendable, Equatable {
    /// The stable code.
    public let code: String
    /// The name of the source the error is in.
    public let sourceName: String
    /// The one-based line, or 0 when the error has no position.
    public let line: Int
    /// The one-based Unicode-scalar column, or 0 when the error has no position.
    public let column: Int
    /// Informative text, not a portable comparison value.
    public let message: String
    /// The other declaration a conflict involves, such as the first of two shared constants of one name, or `nil`; its
    /// `moduleName` is empty.
    public internal(set) var other: GesSourceLocation? = nil

    @_spi(Syntax) public init(code: String, sourceName: String, line: Int, column: Int, message: String, other: GesSourceLocation? = nil) {
        self.code = code
        self.sourceName = sourceName
        self.line = line
        self.column = column
        self.message = message
        self.other = other
    }
}
