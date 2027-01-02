// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The check that goes on behind an error, so that all errors of a document are reported (specs/Documents.md#all-errors). It judges
// every part alone: a field, a List element, a Map entry. What an error leaves unknown fits everything and is judged by nothing.
// Only a check that asks for all errors takes this way, after the one that ends at the first has found one.
extension GesSchemaDocumentCheck {
    // An error of a document against its schema: its code, its UTF-8 offset, its field path and what it breaks beyond the code.
    struct Found: Equatable {
        let code: String
        let offset: Int
        let path: String
        let detail: String
    }

    // What a check for all errors knows of the document. Nodes have no identity, so a value is known by where it starts.
    final class Findings {
        let bytes: [UInt8]
        var errors: [Failure] = []
        // The values nobody knows, by `key`: those with an error of their own, and forms that construct nothing.
        private var unknown: Set<Int>
        // Where the containers begin that may hold more than was read.
        private let broken: Set<Int>
        // Where the forms stand that constructed the values being checked, all parts of which start there.
        private var constructed: Set<Int> = []
        // Whether the alternative being tried rests on something unknown.
        var isUnsure = false

        init(_ bytes: [UInt8], _ unknown: Set<Int>, _ broken: Set<Int>) {
            self.bytes = bytes
            self.unknown = unknown
            self.broken = broken
        }

        // The value of a label without one is a `true` that starts where the body of its block does.
        private static func key(_ value: GesDocumentNode, _ start: Int) -> Int {
            if case .boolean = value { return -1 - start }
            return start
        }

        func isUnknown(_ value: GesDocumentNode, _ start: Int) -> Bool { value.isError || !unknown.isEmpty && unknown.contains(Self.key(value, start)) }

        func isBroken(_ start: Int) -> Bool { !broken.isEmpty && broken.contains(start) }

        func construct(_ start: Int) { constructed.insert(start) }

        func forget(_ value: GesDocumentNode, _ start: Int) {
            // A part of a constructed value has no place of its own.
            if constructed.contains(start) {
                guard case .form(_, _, let arguments, _, let offsets) = value, arguments.count == offsets.count else { return }
            }
            unknown.insert(Self.key(value, start))
        }
    }

    // Every error of a document whose values `unknown` and containers `broken` could not be read whole. `entries` compares the names
    // that other entries declare, as for `choosing`.
    static func errors(
        _ syntax: GesDocumentSyntax,
        _ schema: GesResolvedDeclaration,
        _ parameters: GesSchemaParameters?,
        names: GesSchemaSet.Names,
        unknown: Set<Int>,
        broken: Set<Int>,
        rootStart: Int = 0,
        facts: SchemaFacts = SchemaFacts()
    ) -> (errors: [Found], entries: GesSchemaDocumentCheck?) {
        let findings = Findings(syntax.bytes, unknown, broken)
        var check = Self(parameters: parameters, names: names, facts: facts)
        check.findings = findings
        guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _)? = syntax.root else { return ([], nil) }
        // Nothing but a failure of the check ends it, and `part` notes that.
        try? check.part { try check.fields(keys, values, keyOffsets, valueOffsets, start: rootStart, at: rootStart, schema) }
        let errors = findings.errors.enumerated().sorted { $0.element.offset != $1.element.offset ? $0.element.offset < $1.element.offset : $0.offset < $1.offset }.map { $0.element }
        var found: [Found] = []
        found.reserveCapacity(errors.count)
        for (position, error) in errors.enumerated() {
            func same(_ other: Int) -> Bool { errors.indices.contains(other) && errors[other].code == error.code && errors[other].offset == error.offset }

            // The errors behind the ones a document reports are only counted.
            let isShown = found.count < GesDocumentValidation.maximumDiagnostics
            var detail = isShown ? error.detail(syntax) : ""
            // Of several fields missing at one place each is named.
            if isShown, error.code == missingField, error.within == GesSchemaDocumentCheck.Failure.missing, same(position - 1) || same(position + 1) {
                let field = error.path.split(separator: ".").last ?? ""
                detail = "'\(field)' is missing"
            }
            let next = Found(code: error.code, offset: error.offset, path: isShown ? error.path : "", detail: detail)
            if !isShown || found.last != next { found.append(next) }
        }
        return (found, check.attempts.entryClauses.isEmpty ? nil : check)
    }

    // Goes on into a container with a wrong count where all errors are asked for: one that may hold more than was read has no known count.
    func counts(_ failure: String?, _ start: Int) throws {
        guard let failure else { return }
        if isBroken(start) { return unsure() }
        try part { throw fail(failure, start) }
    }

    // Goes on behind a part that does not hold: its error is noted, and its value is unknown from then on. The first error alone
    // and one inside an alternative that is only tried go further, which then does not hold.
    func part(_ value: GesDocumentNode? = nil, _ start: Int = 0, _ check: () throws -> Void) throws {
        guard let findings, attempts.trying == 0 else { return try check() }
        do {
            try check()
        } catch let failure as Failure {
            findings.errors.append(failure)
            if let value { findings.forget(value, start) }
        }
    }

    // Whether nobody knows a value, because it could not be read or has an error of its own.
    func isUnknown(_ value: GesDocumentNode, _ start: Int) -> Bool { findings?.isUnknown(value, start) == true }

    // Whether something nobody knows stands in a form, so that it constructs nothing.
    func holdsUnknown(_ value: GesDocumentNode, _ start: Int) -> Bool {
        if isUnknown(value, start) || isBroken(start) { return true }

        func holds(_ nodes: [GesDocumentNode], _ offsets: [Int]) -> Bool { nodes.indices.contains { $0 < offsets.count ? holdsUnknown(nodes[$0], offsets[$0]) : nodes[$0].isError } }

        switch value {
        case .list(let items, let offsets): return holds(items, offsets)
        case .map(_, let values, _, let offsets, _): return holds(values, offsets)
        case .form(_, _, let arguments, _, let offsets): return holds(arguments, offsets)
        case .message(_, _, let arguments, _): return holds(arguments, [])
        case .block(let block): return holds(block.values, block.valueOffsets)
        default: return false
        }
    }

    // Whether nobody knows what a record holds in a field: its value, or that it has none because text of the record could not be read,
    // a required field is missing, which is an error of its own, or the field takes its value from such a one.
    func isOpen(_ record: Written, _ schema: GesResolvedDeclaration, _ name: String) -> Bool {
        guard findings != nil else { return false }
        var name = name
        while true {
            if let index = record.keys.firstIndex(of: name) { return isUnknown(record.values[index], record.offsets[index]) }
            if isBroken(record.start) { return true }
            guard let field = schema.fields.first(where: { $0.name == name }) else { return false }
            guard let standing = field.defaultValue, standing.kind == .field else { return GesSchemaRules.required(field) }
            name = standing.name
        }
    }

    // Whether nobody knows if the `when` clause of a type applies in a record.
    func isWhenOpen(_ type: GesResolvedType, _ frame: Frame) -> Bool { findings != nil && !type.when.isEmpty && isOpen(frame.written, frame.schema, type.when) }

    func isBroken(_ start: Int) -> Bool { findings?.isBroken(start) == true }

    // Whether an entry may belong to another one: to a block in one before it that could not be read and that commas connect with it,
    // because commas separate the parts of a block too.
    func isDoubtful(_ values: [GesDocumentNode], _ keyOffsets: [Int], _ index: Int) -> Bool {
        guard let findings, let other = values[..<index].lastIndex(where: { $0.isError }) else { return false }
        return Self.isConnected(findings.bytes, keyOffsets[other], keyOffsets[index])
    }

    // Whether every line with text between two places ends with a comma.
    private static func isConnected(_ bytes: [UInt8], _ start: Int, _ end: Int) -> Bool {
        var last: UInt8 = 44
        var position = start
        while position < end {
            let next = bytes[position]
            if next == 47 && bytes[position + 1] == 47 {
                while position + 1 < end && bytes[position + 1] != 10 && bytes[position + 1] != 13 { position += 1 }
            } else if next == 10 || next == 13 {
                if last != 44 { return false }
            } else if next != 32 && next != 9 {
                last = next
            }
            position += 1
        }
        return true
    }

    // Whether a block with an error holds a label that the record around it lacks, because the comma before it is missing.
    func inBlock(_ record: Written, _ name: String) -> Bool {
        guard findings != nil else { return false }
        return record.values.indices.contains { index in
            guard case .block(let block) = record.values[index] else { return false }
            return isUnknown(record.values[index], record.offsets[index]) && block.labels.contains(name)
        }
    }

    // Takes something unknown as fitting.
    func unsure() { findings?.isUnsure = true }

    // Notes the errors that chose no alternative once the outermost union has chosen; the first error alone is thrown.
    func pastLater() throws {
        guard let findings else { throw attempts.later[0] }
        findings.errors += attempts.later
        attempts.later.removeAll()
    }

    // The only alternative that takes the form a value is written in, or nil for none or several. It is checked like the type of a
    // field of its own, so that all errors in the value are found.
    func taker(_ alternatives: [GesResolvedType], _ value: GesDocumentNode, _ start: Int) -> GesResolvedType? {
        var only: GesResolvedType?
        for alternative in alternatives where takes(alternative, value, start) {
            if only != nil { return nil }
            only = alternative
        }
        return only
    }

    // Whether a type reads values of the form, decided on the value alone: its kind, tag, type name or head word.
    private func takes(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) -> Bool {
        let kind = type.kind
        if kind == .dependent {
            guard let selected = selected(type), !selected.isEmpty else { return true }
            return selected.contains { takes($0, value, start) }
        }
        switch value {
        case .name(.type, _, _, _, _): return kind == .type
        case .name(.signature, _, _, _, _): return kind == .handler
        case .name(.word, let name, _, _, _): return kind == .handlerSet || type.takesName && (kind == .text || kind == .tag) || kind == .reference && type.reference!.headWords?.contains(name) == true
        case .block(let block): return kind == .reference && type.reference!.headWords?.contains(block.head) == true
        case .text: return kind == .text || kind.isTemporal
        case .boolean: return kind == .boolean
        case .nothing: return kind == .nothing
        case .tag(let name): return kind == .tag && GesSchemaRules.tag(type, name) == nil
        case .number(let number): return number.kind == .percentage ? kind == .percentage : number.unit == .none ? kind == .number : kind == .quantity && type.unit == number.unit
        case .list: return kind == .list || kind == .poly
        case .map: return kind == .reference || kind == .map || kind == .flags || kind == .box || kind == .disc
        case .dice: return kind == .dice
        case .bytes: return kind == .bytes
        case .spatial(let isPoint, _, _, _, let unit): return kind == (isPoint ? .point : .vector) && type.unit == unit
        case .message: return kind == .message
        case .handler: return kind == .handler
        case .typeValue: return kind == .type
        case .handlerSet: return kind == .handlerSet
        case .handle(let text, _, _): return kind == .handle && (try? GesHandle(parsing: text))?.typeName == type.handle!.name
        case .form("record", let labels, let arguments, _, let offsets):
            guard kind == .reference || kind == .box || kind == .disc else { return false }
            guard let name = recordName(labels, arguments, offsets, start) else { return true }
            return name == (kind == .reference ? type.referenceName : kind.rawValue)
        case .form(let form, _, _, _, _): return form == GesLiteralForms.formName(kind.rawValue)
        case .reference, .error: return false
        }
    }

    // The type name of a `:Record("Name", ...)`, or nil when it holds none that could be read.
    private func recordName(_ labels: [String], _ arguments: [GesDocumentNode], _ offsets: [Int], _ start: Int) -> String? {
        guard let index = GesLiteralForms.positions("record", labels)?.firstIndex(of: 0) else { return nil }
        let start = offsets.isEmpty ? start : offsets[index]
        guard !isUnknown(arguments[index], start), case .text(let name) = resolved(arguments[index], start) else { return nil }
        return name
    }

    // Checks a value against the only alternative that takes its form.
    func take(_ alternatives: [GesResolvedType], _ only: GesResolvedType, _ value: GesDocumentNode, _ start: Int, _ place: GesUnionChoices) throws {
        choose(place.choice(of: alternatives), only)
        do {
            try type(only, value, start)
        } catch let failure as Failure where isRejected(failure, value, start, attempts.path) {
            // A value the alternative does not read at all has the error of one that no alternative takes.
            try mismatch(value, start)
        }
    }
}
