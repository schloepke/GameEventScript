// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// What `GesDocument.validate(_:)` or `GesSchemaSet.validateDocument(_:parameters:)` found in a GES document.
public struct GesDocumentValidation: Sendable {
    // The findings of one document that are reported one by one; the one behind them tells how many more there are.
    static let maximumDiagnostics = 100

    static let moreErrors = "document.moreErrors"

    /// Every finding, each an error, in the order of the text: reading errors in the phase `.document` and errors against a schema in
    /// the phase `.schema` (specs/Documents.md#all-errors). One without a place tells why no schema could be used. Behind 100 errors
    /// `document.moreErrors` tells how many more there are, at the first of them.
    public let diagnostics: [GesDiagnostic]

    /// Whether the document has an error.
    public var hasErrors: Bool { !diagnostics.isEmpty }

    static func more(_ count: Int) -> String { count == 1 ? "There is 1 more error, here." : "There are \(count) more errors, the first of them here." }

    // The findings of a document in the order of its text.
    struct Collecting {
        private let bytes: [UInt8]
        private var found: [(offset: Int, phase: GesDiagnosticPhase, code: String, message: String, end: Int)] = []

        init(_ bytes: [UInt8]) { self.bytes = bytes }

        mutating func add(_ errors: [GesDocumentDiagnostic]) {
            for error in errors { found.append((error.start, .document, error.code, GesDocumentDiagnostic.explain(error.code, limitName: error.limitName, limitValue: error.limitValue), error.end)) }
        }

        // An error of the document as a whole against a schema, such as a header that names none.
        mutating func add(_ error: GesSchemaError) { found.append((-1, .schema, error.code, error.message, -1)) }

        mutating func add(_ errors: [GesSchemaDocumentCheck.Found]) {
            for (index, error) in errors.enumerated() {
                // Two parts of one constructed value, whose paths the text does not tell. Those behind the reported ones have no path.
                if index > 0 && !error.path.isEmpty, case let last = errors[index - 1], last.offset == error.offset && last.code == error.code && last.detail == error.detail { continue }
                found.append((error.offset, .schema, error.code, error.detail, GesDocumentLines.tokenEnd(bytes, error.offset)))
            }
        }

        func result() -> GesDocumentValidation {
            let order = found.indices.sorted { found[$0].offset != found[$1].offset ? found[$0].offset < found[$1].offset : $0 < $1 }
            let lines = GesDocumentLines(bytes)
            var diagnostics: [GesDiagnostic] = []
            for (index, position) in order.prefix(maximumDiagnostics + 1).enumerated() {
                var (offset, phase, code, message, end) = found[position]
                var location: GesSourceLocation?
                if offset >= 0 {
                    let (line, column) = lines.location(offset)
                    let (endLine, endColumn) = lines.location(max(offset, end))
                    location = GesSourceLocation(sourceName: "", line: line, column: column, endLine: endLine, endColumn: endColumn, moduleName: "")
                    if phase == .schema { message = GesSchemaDocumentCheck.message(code, line, column, message) }
                }
                if index == maximumDiagnostics { (phase, code, message) = (.document, moreErrors, GesDocumentValidation.more(order.count - maximumDiagnostics)) }
                diagnostics.append(GesDiagnostic(phase: phase, code: code, message: message, sourceLocation: location))
            }
            return GesDocumentValidation(diagnostics: diagnostics)
        }
    }
}
