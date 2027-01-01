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
        findings.map { GesDiagnostic(phase: .schema, code: $0.code, message: $0.message, sourceLocation: $0.location, other: $0.other) }
    }

    /// At least one. A single reference, because every place that throws one would copy a larger value, which costs 48 KB of code.
    private let findings: [Finding]

    var first: Finding { findings[0] }

    /// For each of `diagnostics` the position of its source.
    var diagnosticSources: [Int] { findings.map(\.source) }

    struct Finding: Sendable, Equatable {
        let code: String
        let message: String
        let location: GesSourceLocation?
        var other: GesSourceLocation?
        /// The position of the source in its set, which orders the errors of a set that loads and tells no two errors apart.
        var source = 0

        static func == (left: Self, right: Self) -> Bool {
            left.code == right.code && left.message == right.message && left.location == right.location && left.other == right.other
        }
    }

    @_spi(Syntax) public init(code: String, sourceName: String, line: Int, column: Int, message: String, other: GesSourceLocation? = nil, end: (line: Int, column: Int)? = nil, source: Int = 0) {
        let location =
            line > 0
            ? GesSourceLocation(sourceName: sourceName, line: line, column: column, endLine: end?.line, endColumn: end?.column, moduleName: "")
            : sourceName.isEmpty ? nil : GesSourceLocation(sourceName: sourceName, moduleName: "")
        findings = [Finding(code: code, message: message, location: location, other: other, source: source)]
    }

    /// The errors of sources, at least one, in their order.
    init(_ findings: [Finding]) { self.findings = findings }
}
