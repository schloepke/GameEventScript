// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A schema source or a binding that breaks a rule. Callers branch on `code`, a stable `schema.*` code; a document check
/// reports a `document.*` code. The message is informative text. Of sources with several errors, `diagnostics` has all and the other members
/// describe the first.
public struct GesSchemaError: Error, Sendable, Equatable {
    /// The stable code.
    public var code: String { first.code }
    /// The name of the source the error is in.
    public var sourceName: String { first.location?.sourceName ?? "" }
    /// The one-based line, or 0 when the error has no position.
    public var line: Int { first.location?.line ?? 0 }
    /// The one-based Unicode-scalar column, or 0 when the error has no position.
    public var column: Int { first.location?.column ?? 0 }
    /// Informative text, not a portable comparison value.
    public var message: String { first.message }
    /// The other declaration a conflict involves, such as the first of two shared constants of one name, or `nil`; its
    /// `moduleName` is empty.
    public var other: GesSourceLocation? { first.other }
    /// Every error, each in the phase `.schema`: source by source in the order given, each by place, then code. A binding or a document
    /// check reports one.
    public var diagnostics: [GesDiagnostic] {
        ([first] + further).map { GesDiagnostic(phase: .schema, code: $0.code, message: $0.message, sourceLocation: $0.location, other: $0.other) }
    }

    private let first: Finding
    private let further: [Finding]

    struct Finding: Sendable, Equatable {
        let code: String
        let message: String
        let location: GesSourceLocation?
        var other: GesSourceLocation?
    }

    @_spi(Syntax) public init(code: String, sourceName: String, line: Int, column: Int, message: String, other: GesSourceLocation? = nil, end: (line: Int, column: Int)? = nil) {
        let location =
            line > 0
            ? GesSourceLocation(sourceName: sourceName, line: line, column: column, endLine: end?.line, endColumn: end?.column, moduleName: "")
            : sourceName.isEmpty ? nil : GesSourceLocation(sourceName: sourceName, moduleName: "")
        first = Finding(code: code, message: message, location: location, other: other)
        further = []
    }

    /// The errors of sources, at least one, in their order.
    init(_ findings: [Finding]) {
        first = findings[0]
        further = Array(findings.dropFirst())
    }
}
