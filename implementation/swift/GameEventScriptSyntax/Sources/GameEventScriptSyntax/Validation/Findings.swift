// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Collects what a validation finds and gives it in its one order (specs/Diagnostics.md#order-of-the-findings), without what another
// error may explain.
final class GesFindings {
    // One finding. The rank is the position of its text among those of the host, or none for a finding in a source. The ending of its
    // text is made in the final order, because only the first ones look for what is closest.
    private struct Finding {
        let diagnostic: GesDiagnostic
        let rank: Int
        let order: Int
        let missing: GesMissing?
        let name: String
        let ending: (() -> String)?
    }

    static let noRank = Int.max

    private var all: [Finding] = []

    // What the errors found so far may hide.
    let hidden = GesHiddenNames()

    // Where each source stands as a whole, by its ID: a finding at a node without a range reports there.
    private var wholes: [UInt32: GesSourceLocation] = [:]

    func addSource(_ source: GesSource, _ module: GesModule) { wholes[source.id] = module.location }

    // `missing` says what the finding did not find, by default its symbol.
    // A source without a module is named as its location documents it.
    func add(_ found: GesDiagnostic, rank: Int = noRank, missing: GesMissing? = nil, name: String? = nil, ending: (() -> String)? = nil) {
        var diagnostic = found
        if let place = found.sourceLocation, place.line == nil, let whole = place.sourceID.flatMap({ wholes[$0] }) { diagnostic = Self.placed(found, whole) }
        if diagnostic.sourceLocation?.moduleName.isEmpty == true { diagnostic = Self.nameless(diagnostic) }
        all.append(.init(diagnostic: diagnostic, rank: rank, order: all.count, missing: missing, name: name ?? diagnostic.symbol ?? "", ending: ending))
    }

    // The findings that no other error may explain, in order. They are gone afterwards, because their endings may hold what holds them.
    func finish() -> [GesDiagnostic] {
        let kept = all.filter { finding in finding.missing.map { !hidden.hides($0, finding.name) } ?? true }.sorted(by: Self.precedes)
        all = []
        return kept.map { finding in finding.ending.map { Self.extended(finding.diagnostic, $0()) } ?? finding.diagnostic }
    }

    private static func nameless(_ diagnostic: GesDiagnostic) -> GesDiagnostic {
        let location = diagnostic.sourceLocation.map {
            GesSourceLocation(sourceName: $0.sourceName, line: $0.line, column: $0.column, endLine: $0.endLine, endColumn: $0.endColumn, sourceID: $0.sourceID)
        }
        return placed(diagnostic, location)
    }

    private static func placed(_ diagnostic: GesDiagnostic, _ location: GesSourceLocation?) -> GesDiagnostic {
        .init(
            phase: diagnostic.phase,
            code: diagnostic.code,
            message: diagnostic.message,
            symbol: diagnostic.symbol,
            symbolKind: diagnostic.symbolKind,
            sourceLocation: location,
            programName: location?.moduleName,
            severity: diagnostic.severity
        )
    }

    private static func extended(_ diagnostic: GesDiagnostic, _ ending: String) -> GesDiagnostic {
        .init(
            phase: diagnostic.phase,
            code: diagnostic.code,
            message: diagnostic.message + ending,
            symbol: diagnostic.symbol,
            symbolKind: diagnostic.symbolKind,
            sourceLocation: diagnostic.sourceLocation,
            programName: diagnostic.programName,
            severity: diagnostic.severity
        )
    }

    // The texts of the host come first, in the order of its lists, and what one of them names in a schema follows it; then source by source.
    private static func precedes(_ left: Finding, _ right: Finding) -> Bool {
        if left.rank != right.rank { return left.rank < right.rank }
        let (a, b) = (left.diagnostic, right.diagnostic)
        let (from, to) = (a.sourceLocation, b.sourceLocation)
        if left.rank == noRank {
            if from?.sourceID != to?.sourceID { return isLess(from?.sourceID, to?.sourceID) }
        } else {
            let (isSchema, isOtherSchema) = (isSchema(from), isSchema(to))
            if isSchema != isOtherSchema { return isOtherSchema }
            if isSchema, let one = from?.sourceName, let other = to?.sourceName, !GesText.scalarEqual(one, other) { return GesText.scalarLess(one, other) }
        }
        if from?.line != to?.line { return isLess(from?.line, to?.line) }
        if from?.column != to?.column { return isLess(from?.column, to?.column) }
        if a.severity != b.severity { return a.severity.rawValue < b.severity.rawValue }
        if a.phase != b.phase { return a.phase.rawValue < b.phase.rawValue }
        if !GesText.scalarEqual(a.code, b.code) { return GesText.scalarLess(a.code, b.code) }
        let (one, other) = (a.symbol ?? "", b.symbol ?? "")
        return GesText.scalarEqual(one, other) ? left.order < right.order : GesText.scalarLess(one, other)
    }

    // What is unknown comes first.
    private static func isLess<Value: Comparable>(_ left: Value?, _ right: Value?) -> Bool {
        guard let right else { return false }
        return left.map { $0 < right } ?? true
    }

    private static func isSchema(_ place: GesSourceLocation?) -> Bool {
        place.map { $0.sourceName != GesImportResolver.openSource && $0.sourceName != GesImportResolver.importsSource } ?? false
    }
}
