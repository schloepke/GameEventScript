// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Checks a read document against a schema on the document's nodes, so errors keep their positions. It needs no VM; explicit
// forms construct through document reading.
struct GesSchemaDocumentCheck {
    static let missingField = GesSchemaRules.missingField
    static let unknownField = GesSchemaRules.unknownField
    static let fieldType = GesSchemaRules.fieldType
    static let unknownName = GesSchemaRules.unknownName

    struct Failure: Error {
        let code: String
        let offset: Int
        // The value path of the field that fails, as the value path and generated code name it, such as `units[].name`.
        let path: String
        // What the value breaks beyond its code, such as `deeper than depth 3`; empty for most codes.
        var detail = ""
        // The offset of the block a label was read into, whose location the detail names; `missing` where the path ends with a missing
        // field, -1 for other failures.
        var within = -1

        static let missing = -2

        // The detail with the location of the block a label was read into.
        func detail(_ syntax: GesDocumentSyntax) -> String {
            if within < 0 { return detail }
            let (line, column) = syntax.location(within)
            return detail + " that starts at line \(line), column \(column); end the block before it or move it before the block"
        }
    }

    // An alternative asked for a value; a type with dependent fields answers within one record, since its anchors decide.
    struct Attempt: Hashable {
        let type: ObjectIdentifier
        let value: GesDocumentNode
        let start: Int
        // Equal values at other places are checked again, so that each records the alternatives of its own unions; the values of
        // an explicit form share the form's start.
        let place: GesUnionChoices
        // The record a contextual answer belongs to, held so that its identity stays unique; nil for any other answer.
        let context: Frame?

        static func == (left: Attempt, right: Attempt) -> Bool {
            left.type == right.type && left.start == right.start && left.place === right.place && left.context === right.context && left.value == right.value
        }

        // The place tells nearly every value apart, so the value itself, which may be large, is not hashed.
        func hash(into hasher: inout Hasher) {
            hasher.combine(type)
            hasher.combine(ObjectIdentifier(place))
            hasher.combine(context.map(ObjectIdentifier.init))
        }
    }

    // What an alternative answered for a value, which a cached answer repeats: why it does not hold it, or what its check chose,
    // named and found. `made` records only the unions directly inside it, whose own answers hold the deeper ones, so nesting
    // stores every choice once.
    class Answer {
        var failure: Failure?
        var made: [Made] = []
        var names: [(name: Int, value: GesDocumentNode)] = []
        var later: [Failure] = []
        var entryClauses: [EntryClause] = []

        // Whether it holds only if something unknown does.
        final var isUnsure: Bool { self is UnsureAnswer }
    }

    // A class instead of a field, which would make every answer larger.
    final class UnsureAnswer: Answer {}

    // A block or lone word by its offset, spelled for a schema.
    struct SpelledKey: Hashable {
        let offset: Int
        let schema: ObjectIdentifier
    }

    // A union that chose an alternative for a value.
    struct Made {
        let union: GesUnionChoices.Choice
        let alternative: GesResolvedType
        let answer: Answer
    }

    // One step to the value being checked, a field or an element, with its place where one was asked for.
    struct Step {
        // Nil for the element at an index or, in a handle Map, for the entry of a key.
        let name: String?
        var index = 0
        var key: String?
        var place: GesUnionChoices?
    }

    // What each alternative of a union answered, so nested unions stay linear, and how many records of each schema enclose
    // the value being checked, which a recursive List counts against its depth.
    final class Attempts {
        // Each answer holds the error for what its alternative does not take, also the too-deep failure of data deeper than a
        // recursive List's depth, which the union reports where no alternative holds, at the List where the depth runs out.
        var answers: [Attempt: Answer] = [:]
        // The places of the unions that chose, from the checked root.
        let root = GesUnionChoices()
        // Every choice in the order it was made, with the alternative it replaced, so that an alternative that fails takes
        // back the choices of the unions inside it.
        var choices: [(union: GesUnionChoices.Choice, replaced: GesResolvedType?)] = []
        // The direct unions of the alternatives being checked until their alternative answers.
        var direct: [Made] = []
        var levels: [ObjectIdentifier: Int] = [:]
        // The fixed List types of fields whose default fills them, which may be shorter.
        var filled: Set<ObjectIdentifier> = []
        // The value each bare name takes, by its offset, with the values it replaced in the order they were given, so that an
        // alternative that fails takes them back.
        var names: [Int: GesDocumentNode] = [:]
        var named: [(name: Int, replaced: GesDocumentNode?)] = []
        // The record Map each block or lone word spells for a schema, by its offset and the schema.
        var spelled: [SpelledKey: GesDocumentNode] = [:]
        // The unchecked entries of a root list that spell no record for their schema, which a lookup leaves as they stand.
        var unspelled: Set<SpelledKey> = []
        // The record being checked, inside the records that enclose it, and the caches of dependent fields
        // (SchemaDocumentDependents.swift).
        var frame: Frame?
        var typeValues: [String: [GesResolvedType]] = [:]
        // The failures of `or first` and `when` in the order they were found inside the alternatives of a union being tried,
        // which choose no alternative: the outermost union reports the first once it has chosen.
        var later: [Failure] = []
        var trying = 0
        // The clauses on names of other entries found so far, taken back with an alternative that fails and repeated with one
        // whose answer is cached (SchemaDocumentEntries.swift).
        var entryClauses: [EntryClause] = []
        // The argument each element of a covering List names, innermost List last.
        var arguments: [(anchor: String, found: [(label: String, start: Int)])] = []
        // The steps to the value being checked, from which only a failure writes a path and only a union makes places.
        var steps: [Step] = []

        // The value path of the value being checked.
        var path: String {
            var path = ""
            for step in steps {
                if let name = step.name { path = GesSchemaDocumentCheck.join(path, name) } else { path += "[]" }
            }
            return path
        }

        // The place a number of steps lead to, without one that of the value being checked.
        func place(_ depth: Int? = nil) -> GesUnionChoices {
            let depth = depth ?? steps.count
            if depth == 0 { return root }
            if let place = steps[depth - 1].place { return place }
            let outer = place(depth - 1)
            let step = steps[depth - 1]
            let place = step.name.map(outer.field) ?? step.key.map(outer.entry) ?? outer.element(step.index)
            steps[depth - 1].place = place
            return place
        }
    }

    let parameters: GesSchemaParameters?
    // The names the schema set declares, which type values, message sets and handlers look up.
    let names: GesSchemaSet.Names
    let facts: SchemaFacts
    let attempts = Attempts()
    // What a check for all errors found and knows (SchemaDocumentErrors.swift); nil where the first error ends it.
    var findings: Findings?

    static func check(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names) throws {
        if let failure = try run(syntax, schema, parameters, names, rootStart: 0).failure {
            let (line, column) = syntax.location(failure.offset)
            throw GesSchemaError(
                code: failure.code,
                sourceName: "",
                line: line,
                column: column,
                message: message(failure.code, line, column, failure.detail(syntax))
            )
        }
    }

    static func message(_ code: String, _ line: Int, _ column: Int, _ detail: String) -> String {
        "The document breaks its schema (\(code)) at line \(line), column \(column)\(detail.isEmpty ? "" : ": " + detail)."
    }

    // The first error of a document against its schema, with its position and field path, or nil. `rootStart` is where an
    // error of the root Map itself points, such as a missing field: a store entry's value rather than the text's start.
    static func failing(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, names: GesSchemaSet.Names, rootStart: Int = 0) throws
        -> GesDocumentError?
    {
        try choosing(syntax, schema, parameters, names: names, rootStart: rootStart).failure
    }

    // The first error, or nil with the alternative that held for each union of several and the value each bare name takes,
    // by its offset (specs/Documents.md#type-directed-names), and the check of the names that other entries declare, which
    // `checkEntries` compares once those entries are checked, nil when the document holds none. A caller that checks many
    // documents passes the same facts.
    static func choosing(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, names: GesSchemaSet.Names, rootStart: Int = 0, facts: SchemaFacts = SchemaFacts()) throws -> (
        failure: GesDocumentError?, chosen: GesUnionChoices?, names: [Int: GesDocumentNode], entries: GesSchemaDocumentCheck?
    ) {
        let (failure, check) = try run(syntax, schema, parameters, names, rootStart: rootStart, facts: facts)
        guard let failure else { return (nil, check.attempts.choices.isEmpty ? nil : check.attempts.root, check.attempts.names, check.attempts.entryClauses.isEmpty ? nil : check) }
        return (error(syntax, failure), nil, [:], nil)
    }

    static func error(_ syntax: GesDocumentSyntax, _ failure: Failure) -> GesDocumentError { error(syntax, failure.code, failure.offset, failure.path, failure.detail(syntax)) }

    static func error(_ syntax: GesDocumentSyntax, _ code: String, _ offset: Int, _ path: String, _ detail: String) -> GesDocumentError {
        let (line, column) = syntax.location(offset)
        if detail.isEmpty { return GesDocumentError(code: code, line: line, column: column, path: path) }
        let field = path.isEmpty ? "" : ", field '\(path)'"
        return GesDocumentError(code: code, line: line, column: column, path: path, message: "Invalid GES document (\(code)) at line \(line), column \(column)\(field): \(detail).")
    }

    // The first failure, or nil, with the check that ran.
    private static func run(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names, rootStart: Int, facts: SchemaFacts = SchemaFacts()) throws -> (
        failure: Failure?, check: GesSchemaDocumentCheck
    ) {
        if let parameters { try GesSchemaBinder.checkParameters(schema, parameters) }
        let check = Self(parameters: parameters, names: names, facts: facts)
        do {
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _)? = syntax.root else { return (nil, check) }
            try check.fields(keys, values, keyOffsets, valueOffsets, start: rootStart, at: rootStart, schema)
            return (nil, check)
        } catch let failure as Failure {
            return (failure, check)
        }
    }

    func fail(_ code: String, _ offset: Int, path: String? = nil, detail: String = "") -> Failure {
        Failure(code: code, offset: offset, path: path ?? attempts.path, detail: detail)
    }

    static func join(_ path: String, _ name: String) -> String { path.isEmpty ? name : path + "." + name }

    // Checks a nested value under its path segment: a field name, or `[]` for the element at an index or, in a handle Map,
    // for the entry of a key.
    func under(_ segment: String, index: Int = 0, key: String? = nil, _ check: () throws -> Void) throws {
        attempts.steps.append(segment == "[]" ? Step(name: nil, index: index, key: key) : Step(name: segment))
        defer { attempts.steps.removeLast() }
        try check()
    }

    // `start` is where a missing field is reported, `at` where the record's Map begins.
    func fields(
        _ keys: [String],
        _ values: [GesDocumentNode],
        _ keyOffsets: [Int],
        _ valueOffsets: [Int],
        start: Int,
        at: Int,
        _ schema: GesResolvedDeclaration,
        block: GesDocumentNode.Block? = nil,
        enclosing: GesResolvedDeclaration? = nil
    ) throws {
        let level = attempts.levels[ObjectIdentifier(schema)] ?? 0
        attempts.levels[ObjectIdentifier(schema)] = level + 1
        defer { attempts.levels[ObjectIdentifier(schema)] = level == 0 ? nil : level }
        let outer = attempts.frame
        let declared = schema.fields
        let frame = Frame((keys, values, valueOffsets, at), schema, outer, attempts.steps.count)
        attempts.frame = frame
        defer { attempts.frame = outer }
        // In document order, except that a field the record's own dependent fields name is checked before them
        // (specs/Schemas.md#dependent-fields).
        for index in ordered(keys, schema) {
            let key = keys[index]
            let written = values[index]
            let start = valueOffsets[index]
            guard let field = GesSchemaRules.index(of: key, in: declared) else {
                if isDoubtful(values, keyOffsets, index) { unsure() } else { try part(written, start) { throw unknown(key, keyOffsets[index], block, enclosing) } }
                continue
            }
            let name = declared[field].name
            let alternatives = declared[field].alternatives
            frame.current = name
            frame.currentValue = written
            frame.currentStart = Int32(truncatingIfNeeded: start)
            try part(written, start) {
                try under(name) {
                    if isUnknown(written, start) { return unsure() }
                    let value = resolved(written, start)
                    if try !takesFailure(alternatives, written, start) && !(declared[field].marker == .optional && value == .nothing) {
                        // A fixed List with a literal default fills a shorter List of its field (specs/Schemas.md#fixed-lists).
                        if let fixedList = GesSchemaRules.filled(declared[field]) { attempts.filled.insert(ObjectIdentifier(fixedList)) }
                        try union(alternatives, value, start)
                    }
                    if !schema.rootLists.isEmpty, schema.rootLists.contains(name), case .list = value { try declaresNames(name, alternatives, written, start) }
                }
            }
            if isUnknown(written, start) { frame.selected[name] = .failure }
            frame.values[name] = (written, start)
        }
        for field in declared.indices {
            try part {
                guard let (written, at) = frame.values[declared[field].name] else {
                    let isRequired = GesSchemaRules.required(declared[field])
                    if isBroken(frame.written.start) || inBlock(frame.written, declared[field].name) { return isRequired ? unsure() : () }
                    if isRequired {
                        var missing = fail(Self.missingField, start, path: Self.join(attempts.path, declared[field].name))
                        missing.within = Failure.missing
                        throw missing
                    }
                    return try first(declared[field].name, declared[field].alternatives, start)
                }
                let alternatives = declared[field].alternatives
                if alternatives.contains(where: { $0.readsAbsence }), resolved(written, at) == .nothing { try first(declared[field].name, alternatives, at) }
            }
        }
        // What could not be read may not fit.
        if isBroken(frame.written.start) { unsure() }
    }

    // A label that names no field. A label a block took after a comma may have been meant for the record that holds the
    // block, so when that record declares the label, the detail says where the block starts (specs/Schemas.md#block-documents).
    private func unknown(_ label: String, _ offset: Int, _ block: GesDocumentNode.Block?, _ enclosing: GesResolvedDeclaration?) -> Failure {
        let path = Self.join(attempts.path, label)
        guard let block, let enclosing, enclosing.fields.contains(where: { GesText.scalarEqual($0.name, label) }),
            offset > (block.positional != nil ? block.positionalOffset : block.labelOffsets[0])
        else { return fail(Self.unknownField, offset, path: path) }
        var failure = fail(
            Self.unknownField,
            offset,
            path: path,
            detail: "'\(label)' was read as a part of the block '\(block.head)'"
        )
        failure.within = block.offset
        return failure
    }

    // The first alternative that holds decides; a single type reports its own error.
    func union(_ alternatives: [GesResolvedType], _ written: GesDocumentNode, _ start: Int) throws {
        if isUnknown(written, start) { return unsure() }
        if try takesFailure(alternatives, written, start) { return }
        let value = resolved(written, start)
        if isUnknown(value, start) { return unsure() }
        if alternatives.count == 1 { return try type(alternatives[0], value, start) }
        try ambiguous(alternatives, start)
        // A block stands only for a block-form alternative, which its head chooses; a dependent alternative may select one.
        var form: GesResolvedType?
        var isBlock = false
        if case .block(let block) = value {
            isBlock = true
            let (alternative, forms) = GesSchemaBlocks.alternative(alternatives, block.head)
            form = alternative
            if form == nil && forms > 1 { throw fail(Self.unknownName, start, detail: "no block form of the union has the head word '\(block.head)'") }
        }
        let place = attempts.place()
        if findings != nil, attempts.trying == 0, let taker = form ?? taker(alternatives, value, start) { return try take(alternatives, taker, value, start, place) }
        // The alternatives that hold if something unknown does, of which the last one is kept.
        var unsureCount = 0
        var open: Made?
        for alternative in alternatives {
            if isBlock && alternative !== form && (form != nil || alternative.kind != .dependent) { continue }
            let attempt = attemptOf(alternative, value, start, place)
            let answer: Answer
            if let known = attempts.answers[attempt] {
                if known.failure != nil { continue }
                answer = known
                if !answer.isUnsure { repeatAnswer(answer) }
            } else {
                answer = attempted(alternative, value, start)
                attempts.answers[attempt] = answer
                if answer.failure != nil { continue }
            }
            let made = Made(union: place.choice(of: alternatives), alternative: alternative, answer: answer)
            if !answer.isUnsure { return try choose(made) }
            unsureCount += 1
            open = made
        }
        // What holds only with an unknown part is taken when nothing else is left, and decides nothing beside another one.
        if let open {
            unsure()
            if unsureCount > 1 { return }
            repeatAnswer(open.answer)
            return try choose(open)
        }
        let failures = alternatives.compactMap { attempts.answers[attemptOf($0, value, start, place)]?.failure }
        // Data deeper than a recursive List's depth is reported where the depth runs out, not as a value no alternative holds.
        if let deep = failures.first(where: { $0.code == GesSchemaRules.tooDeep }) { throw deep }
        // The alternative that got furthest into the value reports its own error at its own position and path: one that
        // took the value's kind and failed inside it, the furthest first and, at the same place, the first written. An
        // alternative that takes no bare name got no further than one of another kind.
        let path = attempts.path
        var furthest: Failure?
        for failure in failures {
            if isRejected(failure, value, start, path) { continue }
            if furthest == nil || failure.offset > furthest!.offset { furthest = failure }
        }
        if let furthest { throw furthest }
        // A bare name no alternative reads keeps the error plain reading reports.
        try mismatch(value, start)
    }

    // Checks a value against one alternative of a union. Where it fails the next one may hold, so the unions inside it chose nothing
    // and gave no name a value.
    private func attempted(_ alternative: GesResolvedType, _ value: GesDocumentNode, _ start: Int) -> Answer {
        var answer = Answer()
        let mark = attempts.choices.count
        let direct = attempts.direct.count
        let named = attempts.named.count
        let later = attempts.later.count
        let clauses = attempts.entryClauses.count
        let isUnsure = findings?.isUnsure == true
        findings?.isUnsure = false
        attempts.trying += 1
        do {
            try type(alternative, value, start)
            if findings?.isUnsure == true { answer = UnsureAnswer() }
            if attempts.direct.count > direct { answer.made = Array(attempts.direct[direct...]) }
            if attempts.named.count > named { answer.names = attempts.named[named...].map { ($0.name, attempts.names[$0.name]!) } }
            if attempts.later.count > later { answer.later = Array(attempts.later[later...]) }
            if attempts.entryClauses.count > clauses { answer.entryClauses = Array(attempts.entryClauses[clauses...]) }
        } catch {
            // The check throws nothing else.
            answer.failure = (error as! Failure)
        }
        if answer.failure != nil || answer.isUnsure {
            revert(mark)
            revertNames(named)
            attempts.later.removeSubrange(later...)
            attempts.entryClauses.removeSubrange(clauses...)
        }
        attempts.trying -= 1
        findings?.isUnsure = isUnsure
        attempts.direct.removeSubrange(direct...)
        return answer
    }

    private func repeatAnswer(_ answer: Answer) {
        repeatChoices(answer.made)
        for (name, given) in answer.names { give(name, given) }
        attempts.later += answer.later
        attempts.entryClauses += answer.entryClauses
    }

    private func choose(_ made: Made) throws {
        choose(made.union, made.alternative)
        attempts.direct.append(made)
        // The failures that choose no alternative are reported now that every union around the value has chosen.
        if attempts.trying == 0 && !attempts.later.isEmpty { try pastLater() }
    }

    // Whether an alternative failed because it reads no such value at all, and not inside the value.
    func isRejected(_ failure: Failure, _ value: GesDocumentNode, _ start: Int, _ path: String) -> Bool {
        guard failure.offset == start, failure.path == path else { return false }
        if failure.code == Self.fieldType { return true }
        switch value {
        case .name(_, _, _, let pending, _): return failure.code == pending.code
        case .block(let block): return failure.code == block.pending.code
        default: return false
        }
    }

    // Gives a bare name, by its offset, its value.
    func give(_ name: Int, _ given: GesDocumentNode) {
        attempts.named.append((name, attempts.names[name]))
        attempts.names[name] = given
    }

    // Takes back the values given since the mark, latest first.
    private func revertNames(_ mark: Int) {
        for (name, replaced) in attempts.named[mark...].reversed() { attempts.names[name] = replaced }
        attempts.named.removeSubrange(mark...)
    }

    // The failure of a value its type does not read: the error plain reading reports for a bare name, else a field type error.
    // A block that could not be read whole may be another one.
    func mismatch(_ value: GesDocumentNode, _ start: Int) throws {
        if case .name(_, _, _, let pending, _) = value { throw fail(pending.code, pending.start) }
        if case .block(let block) = value {
            if isBroken(block.offset) || block.positional.map({ isUnknown($0, block.positionalOffset) }) == true { return unsure() }
            throw fail(block.pending.code, block.pending.start)
        }
        throw fail(Self.fieldType, start)
    }

    // Repeats the choices of a cached alternative and of the unions inside it.
    private func repeatChoices(_ made: [Made]) {
        for union in made {
            choose(union.union, union.alternative)
            repeatChoices(union.answer.made)
        }
    }

    func choose(_ union: GesUnionChoices.Choice, _ alternative: GesResolvedType) {
        attempts.choices.append((union, union.alternative))
        union.alternative = alternative
    }

    // Takes back the choices made since the mark, latest first.
    private func revert(_ mark: Int) {
        for (union, replaced) in attempts.choices[mark...].reversed() { union.alternative = replaced }
        attempts.choices.removeSubrange(mark...)
    }

    // Whether a value is a failure that the alternatives take, whose tag and details it then checks; without a `:Failure`
    // alternative one is read as a nothing (specs/Schemas.md#failures).
    private func takesFailure(_ alternatives: [GesResolvedType], _ value: GesDocumentNode, _ start: Int) throws -> Bool {
        guard case .form("failure", let labels, let arguments, _, let offsets) = value, let type = GesSchemaRules.failureType(alternatives) else { return false }
        guard let positions = GesLiteralForms.positions("failure", labels), let first = positions.firstIndex(of: 0) else { throw fail(Self.fieldType, start) }
        if isUnknown(arguments[first], offsets[first]) {
            unsure()
            return true
        }
        // `:Failure(...)` in place of the tag stays that failure.
        if try takesFailure(alternatives, arguments[first], offsets[first]) { return true }
        guard case .tag(let tag) = resolved(arguments[first], offsets[first]) else { throw fail(Self.fieldType, offsets[first]) }
        if let failure = GesSchemaRules.failure(type, tag, hasDetails: false) { throw fail(failure, offsets[first]) }
        guard let second = positions.firstIndex(of: 1) else { return true }
        let details = resolved(arguments[second], offsets[second])
        if details == .nothing { return true }
        if isUnknown(details, offsets[second]) {
            unsure()
            return true
        }
        if let failure = GesSchemaRules.failure(type, tag, hasDetails: true) { throw fail(failure, offsets[second]) }
        try under("details") { try self.type(type.details![0], details, offsets[second]) }
        return true
    }

    func type(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
        if type.kind == .dependent { return try dependent(type, value, start) }
        if case .block(let block) = value { return try spelled(type, block.head, block, offset: block.offset, pending: block.pending) }
        if case .name(let form, let name, let labels, let pending, let offset) = value { return try bare(type, form, name, labels, pending, offset) }

        func require(_ holds: Bool) throws { if !holds { throw fail(Self.fieldType, start) } }

        func rule(_ failure: String?) throws { if let failure { throw fail(failure, start) } }

        switch type.kind {
        case .boolean:
            if case .boolean = value { return }
            try require(false)
        case .number, .percentage, .quantity:
            guard case .number(let number) = value else { return try require(false) }
            try rule(GesSchemaRules.number(type, parameters, percent: number.kind == .percentage, unit: number.unit, isInteger: number.kind == .integer, number.integerValue, number.floatValue))
        case .point, .vector:
            try spatial(type, value, start, point: type.kind == .point)
        case .box:
            // A document has no geometry literal: a Box is the Map of its corners, as Points, or a Record "Box" of them.
            let (fields, at) = try parts(value, start, "Box")
            if isUnknown(fields, at) { return unsure() }
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = fields else { return try require(false) }
            var seen = 0
            for (index, key) in keys.enumerated() {
                let side = key == "lower" ? 1 : key == "upper" ? 2 : 0
                seen |= side
                try part(values[index], valueOffsets[index]) {
                    if side == 0 { throw fail(Self.unknownField, keyOffsets[index], path: Self.join(attempts.path, key)) }
                    try under(key) { try corner(type, values[index], valueOffsets[index]) }
                }
            }
            if seen != 3 { try incomplete(at, start) }
        case .disc:
            // A Disc is the Map of its centre, a Point, and its radius, a number of the unit, or a Record "Disc" of them.
            let (fields, at) = try parts(value, start, "Disc")
            if isUnknown(fields, at) { return unsure() }
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = fields else { return try require(false) }
            var seen = 0
            for (index, key) in keys.enumerated() {
                let side = key == "center" ? 1 : key == "radius" ? 2 : 0
                seen |= side
                try part(values[index], valueOffsets[index]) {
                    if side == 0 { throw fail(Self.unknownField, keyOffsets[index], path: Self.join(attempts.path, key)) }
                    try under(key) {
                        if side == 1 { try corner(type, values[index], valueOffsets[index]) } else { try radius(type, resolved(values[index], valueOffsets[index]), valueOffsets[index]) }
                    }
                }
            }
            if seen != 3 { try incomplete(at, start) }
        case .poly:
            // A document has no geometry literal: a Poly is the List of its points.
            guard case .list(let items, let offsets) = value else { return try require(false) }
            try counts(GesSchemaRules.count(type, items.count), start)
            for (index, item) in items.enumerated() { try part(item, offsets[index]) { try under("[]", index: index) { try corner(type, item, offsets[index]) } } }
        case .tag:
            guard case .tag(let name) = value else { return try require(false) }
            try rule(GesSchemaRules.tag(type, name))
            if type.anchor != .none { try anchored(type, start, name) }
        case .text:
            guard case .text(let text) = value else { return try require(false) }
            try rule(GesSchemaRules.utf8(type, text))
            if type.anchor != .none { try anchored(type, start, text) }
        case .flags:
            // Each key names a member and each value is a Boolean.
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = value else { return try require(false) }
            for (index, key) in keys.enumerated() {
                try part(values[index], valueOffsets[index]) {
                    if !(type.tags ?? []).contains(where: { GesText.scalarEqual($0, key) }) { throw fail(Self.fieldType, keyOffsets[index]) }
                    let child = resolved(values[index], valueOffsets[index])
                    if isUnknown(child, valueOffsets[index]) { return unsure() }
                    guard case .boolean = child else { return try mismatch(child, valueOffsets[index]) }
                }
            }
        case .bytes:
            guard case .bytes(let bytes) = value else { return try require(false) }
            try rule(GesSchemaRules.count(type, bytes.count))
        case .list:
            guard case .list(let items, let offsets) = value else { return try require(false) }
            let reached = type.recursion.map { attempts.levels[ObjectIdentifier($0)] ?? 0 } ?? 0
            if let failure = GesSchemaRules.list(type, items.count, reached: reached, filled: attempts.filled.contains(ObjectIdentifier(type))) {
                if failure == GesSchemaRules.tooDeep { throw fail(failure, start, detail: "deeper than depth \(type.depth)") }
                try counts(failure, start)
            }
            if type.anchor == .covering && type.entryList == nil {
                try covering(type, items, offsets, start, type.element!)
            } else if let element = type.element {
                for (index, item) in items.enumerated() { try part(item, offsets[index]) { try under("[]", index: index) { try union(element, item, offsets[index]) } } }
            }
            if type.entryList != nil { collect(type, start, list: (items, offsets)) }
        case .reference:
            let (fields, at) = try parts(value, start, type.referenceName)
            if isUnknown(fields, at) { return unsure() }
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = fields else { return try require(false) }
            try self.fields(keys, values, keyOffsets, valueOffsets, start: start, at: at, type.reference!)
        case .map:
            if let key = type.handle { return try handleMap(type, key, value, start) }
            guard case .map = value else { return try require(false) }
            // Free data takes no bare names.
            try noNames(value, start)
        case .range:
            if case .form("range", _, _, _, _) = value { return }
            try require(false)
        case .series:
            if case .form("series", _, _, _, _) = value { return }
            try require(false)
        case .dice:
            guard case .dice(let rolls) = value else { return try require(false) }
            try rule(GesSchemaRules.count(type, rolls.count))
            for roll in rolls { try rule(GesSchemaRules.numeric(type.constraints, parameters, true, Int64(roll), Double(roll))) }
        case .message:
            if case .message = value { return }
            if case .form("message", _, _, _, _) = value { return }
            try require(false)
        case .handler where type.anchor == .handler:
            guard case .handler(let name, let labels) = value else { return try require(false) }
            try handlerIn(type, name, labels, start)
        case .handler:
            if case .handler = value { return }
            if case .form("handler", _, _, _, _) = value { return }
            try require(false)
        case .type:
            guard case .typeValue(let text) = value else { return try require(false) }
            try typeValue(type, text, start)
        case .handlerSet:
            if case .handlerSet = value { return }
            if case .form("handlerSet", _, _, _, _) = value { return }
            try require(false)
        case .dependent:
            // Checked against what its anchor holds before any other kind.
            return
        case .handle:
            guard case .handle(let text, _, _) = value else { return try require(false) }
            try handle(type.handle!, versioned: type.versioned, text, start)
            if type.within != nil && (type.when.isEmpty || !attempts.frame!.foreign) { collect(type, start, text: text) }
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            try temporal(type, value, start)
        case .failure, .external:
            // Only a failure, which its union has checked before, is one; no schema can name an external type.
            try require(false)
        case .nothing:
            if case .nothing = value { return }
            try require(false)
        }
    }

    // A date and time value: its quoted ISO text in a form of the type, or its explicit form, whose resolved node holds the
    // canonical text; then the range of `between` or the parts of the Duration's form (specs/Documents.md#type-directed-values).
    private func temporal(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
        let text: String
        switch value {
        case .text(let written): text = written
        case .form(let form, _, let arguments, _, _) where form == GesLiteralForms.formName(type.kind.rawValue) && arguments.count == 1:
            guard case .text(let iso) = arguments[0] else { throw fail(Self.fieldType, start) }
            text = iso
        default: throw fail(Self.fieldType, start)
        }
        if type.kind == .duration {
            guard let parts = GesTemporalText.readDuration(text) else { throw fail(GesDocumentDiagnostic.invalidLiteral, start, detail: "'\(text)' is no Duration") }
            if let failure = GesSchemaRules.duration(type, parts.months, parts.days, parts.milliseconds) { throw fail(failure, start) }
            return
        }
        guard let count = GesSchemaTemporal.read(type.kind, text) else { throw fail(GesDocumentDiagnostic.invalidLiteral, start, detail: "'\(text)' is no \(type.kind.rawValue)") }
        if let failure = GesSchemaRules.temporal(type, count) { throw fail(failure, start) }
    }

    // A bare name, which only a type that names something reads: a type, a message set, a signature, or a Text or Tag with an
    // anchor.
    private func bare(_ type: GesResolvedType, _ form: GesDocumentNameForm, _ name: String, _ labels: [String], _ pending: GesDocumentDiagnostic, _ offset: Int) throws {
        switch type.kind {
        case .type where form == .type:
            try typeValue(type, name, offset)
            give(offset, .typeValue(name))
        case .handlerSet where form == .word:
            guard !name.contains("."), let set = names.messageNamed(name) else { throw fail(Self.unknownName, offset, detail: "the set declares no message set '\(name)'") }
            if set.kind != .messages { throw fail(Self.fieldType, offset, detail: "'\(name)' is a message, not a message set") }
            let handlers = set.members.map { member in GesDocumentNode.handler(name: member.name, labels: member.fields.map { $0.unlabeled ? "_" : $0.name }) }
            give(offset, .handlerSet(handlers))
        case .handler where form == .signature:
            give(offset, .handler(name: name, labels: labels))
            if type.anchor == .handler { try handlerIn(type, name, labels, offset) }
        case .text where form == .word && type.takesName:
            if let failure = GesSchemaRules.utf8(type, name) { throw fail(failure, offset) }
            give(offset, .text(name))
            try anchored(type, offset, name, pending: pending)
        case .reference where form == .word && type.reference?.headWords != nil:
            // A lone word is a leaf block of a schema with a block form (specs/Schemas.md#block-forms).
            try spelled(type, name, nil, offset: offset, pending: pending)
        case .tag where form == .word && type.takesName:
            // A declared name written bare, `showHistory` for `#showHistory`.
            if name.contains(".") { throw fail(Self.fieldType, offset, detail: "'\(name)' is no tag name") }
            if let failure = GesSchemaRules.tag(type, name) { throw fail(failure, offset) }
            give(offset, .tag(name))
            try anchored(type, offset, name, pending: pending)
        default:
            throw fail(pending.code, pending.start)
        }
    }

    // The Map of a record written as one or as `:Record("Name", ...)`, whose labels may come in any order, and where it begins.
    private func parts(_ value: GesDocumentNode, _ start: Int, _ typeName: String) throws -> (GesDocumentNode, Int) {
        guard case .form("record", let labels, let arguments, _, let offsets) = value else { return (resolved(value, start), start) }
        guard let positions = GesLiteralForms.positions("record", labels), let typeIndex = positions.firstIndex(of: 0), let fieldsIndex = positions.firstIndex(of: 1) else { throw fail(Self.fieldType, start) }

        func offset(_ index: Int) -> Int { offsets.isEmpty ? start : offsets[index] }

        let name = resolved(arguments[typeIndex], offset(typeIndex))
        if !isUnknown(name, offset(typeIndex)) {
            guard case .text(let text) = name, text == typeName else { throw fail(Self.fieldType, start) }
        }
        let at = offset(fieldsIndex)
        return (resolved(arguments[fieldsIndex], at), at)
    }

    // A Box or Disc without one of its parts, which may have been among what could not be read.
    private func incomplete(_ at: Int, _ start: Int) throws {
        if isBroken(at) { return unsure() }
        throw fail(Self.missingField, start)
    }

    private func corner(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
        let value = resolved(value, start)
        if isUnknown(value, start) { return unsure() }
        try spatial(type, value, start, point: true)
    }

    // A block or a lone word where a schema with a block form is expected stands for the record it spells, which the check
    // gives it as its value, by its offset, and checks; anywhere else it keeps the error plain reading reports.
    private func spelled(_ type: GesResolvedType, _ head: String, _ block: GesDocumentNode.Block?, offset: Int, pending: GesDocumentDiagnostic) throws {
        guard type.kind == .reference, let schema = type.reference, schema.headWords != nil else {
            return try mismatch(block.map { .block($0) } ?? .name(form: .word, name: head, labels: [], pending: pending, offset: offset), offset)
        }
        let key = SpelledKey(offset: offset, schema: ObjectIdentifier(schema))
        let record: GesDocumentNode
        if let known = attempts.spelled[key] {
            record = known
        } else {
            var problems: [GesSchemaBlocks.Failure]? = findings != nil && attempts.trying == 0 ? [] : nil
            do {
                record = try GesSchemaBlocks.record(head, block, offset: offset, schema, &problems)
            } catch {
                throw fail(error.code, error.offset, detail: error.detail)
            }
            for problem in problems ?? [] { try part { throw fail(problem.code, problem.offset, detail: problem.detail) } }
            attempts.spelled[key] = record
        }
        give(offset, record)
        guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = record else { return }
        // A block the field of a record holds directly may have taken a label meant for that record.
        let enclosing = attempts.frame.flatMap { Int($0.currentStart) == offset ? $0.schema : nil }
        try fields(keys, values, keyOffsets, valueOffsets, start: offset, at: offset, schema, block: block, enclosing: block == nil ? nil : enclosing)
    }

    // A type value of a `:Type` field: a name the set declares, of the kind the field's bound takes.
    private func typeValue(_ type: GesResolvedType, _ text: String, _ start: Int) throws {
        if let (code, detail) = Self.typeValueFailure(type, names, text) { throw fail(code, start, detail: detail) }
    }

    // Why a type value does not fit a `:Type` field: unknownName for a name the set does not declare, fieldType for a type of
    // another kind than the bound takes; nil when it fits. Script-written values are checked the same way.
    static func typeValueFailure(_ type: GesResolvedType, _ names: GesSchemaSet.Names, _ text: String) -> (code: String, detail: String)? {
        guard let reference = GesTypeReferenceText.parse(text) else { return (fieldType, "") }
        return typeValueFailure(type, names, reference)
    }

    private static func typeValueFailure(_ type: GesResolvedType, _ names: GesSchemaSet.Names, _ reference: GesTypeReferenceParts) -> (code: String, detail: String)? {
        switch reference.category {
        case .handle:
            guard let handle = names.handleNamed(reference.name) else { return (unknownName, "the set declares no handle type '@\(reference.name)'") }
            var projection: GesResolvedDeclaration?
            if let projectionName = reference.projection {
                projection = names.schemaNamed(projectionName)
                if projection == nil { return (unknownName, "the set declares no projection ':\(projectionName)'") }
            }
            var fits = (type.bound == .any || type.bound == .handle) && (type.boundHandle == nil || type.boundHandle === handle) && (type.bound == .any || handle.state != nil)
            if fits, let projection {
                if let state = handle.state { fits = projection.isProjection && projection.narrows(state) } else { fits = false }
            }
            return fits ? nil : (fieldType, "")
        case .list:
            // A List type is no named type and no schema: only a plain `:Type` takes it, and its element is a type value of any
            // kind.
            return type.bound != .any ? (fieldType, "") : typeValueFailure(anyType, names, reference.element!)
        case .custom:
            // Schemas, named types and tag sets share the data namespace; `:Type named` takes only named types and tag sets,
            // `:Type of :Name` only that one.
            if names.namedType(reference.name) != nil || names.tagSetNamed(reference.name) != nil {
                let fits = type.bound == .any || type.bound == .named && (type.boundNamed.isEmpty || type.boundNamed == reference.name)
                return fits ? nil : (fieldType, "")
            }
            guard let schema = names.schemaNamed(reference.name) else { return (unknownName, "the set declares no schema or type ':\(reference.name)'") }
            if type.bound == .handle || type.bound == .named || type.boundNamed != "" || type.boundHandle != nil { return (fieldType, "") }
            if let bound = type.boundSchema, schema !== bound && !schema.narrows(bound) { return (fieldType, "") }
            return nil
        default:
            return type.bound != .any ? (fieldType, "") : nil
        }
    }

    // A plain `:Type` field, against which the element of a List type is checked.
    nonisolated(unsafe) private static let anyType = GesResolvedType(
        kind: .type,
        unit: .none,
        tags: nil,
        max: nil,
        element: nil,
        constraints: GesResolvedConstraints(),
        axes: nil,
        reference: nil,
        referenceName: "",
        offset: 0
    )

    // A value no type reads, whose bare names keep the errors plain reading reports.
    private func noNames(_ value: GesDocumentNode, _ start: Int) throws {
        func each(_ items: [GesDocumentNode], _ offsets: [Int]) throws {
            for (index, item) in items.enumerated() {
                let at = index < offsets.count ? offsets[index] : start
                try part(offsets.isEmpty ? nil : item, at) { try noNames(item, at) }
            }
        }

        switch value {
        case .name, .block: try mismatch(value, start)
        case .list(let items, let offsets): try each(items, offsets)
        case .map(_, let items, _, let offsets, _): try each(items, offsets)
        case .form(_, _, let arguments, _, let offsets): try each(arguments, offsets)
        case .message(_, _, let arguments, _): try each(arguments, [])
        default: return
        }
    }

    // A handle of the declared type, read from its text; the message of an id of several values in another spelling names the
    // right one.
    private func handle(_ type: GesResolvedHandle, versioned: Bool, _ text: String, _ start: Int) throws {
        guard let handle = try? GesHandle(parsing: text) else { throw fail(Self.fieldType, start) }
        if let failure = GesSchemaRules.handle(type, parameters, versioned: versioned, handle) { throw fail(failure, start, detail: GesSchemaRules.idSpelling(type, handle)) }
    }

    // A handle Map: handle keys of the key type, within the maximum count, and values of the element union.
    private func handleMap(_ type: GesResolvedType, _ key: GesResolvedHandle, _ value: GesDocumentNode, _ start: Int) throws {
        guard case .map(let keys, let values, let keyOffsets, let valueOffsets, let handleKeys) = value else { throw fail(Self.fieldType, start) }
        try counts(GesSchemaRules.count(type, keys.count), start)
        for index in keys.indices {
            let offset = index < keyOffsets.count ? keyOffsets[index] : start
            if index >= handleKeys.count || !handleKeys[index] {
                try part(values[index], valueOffsets[index]) { throw fail(Self.fieldType, offset) }
                continue
            }
            let canonical = (try? GesHandle(parsing: keys[index]))?.description ?? keys[index]
            try under("[]", index: index, key: canonical) {
                try part { try under("key") { try handle(key, versioned: false, keys[index], offset) } }
                try part(values[index], valueOffsets[index]) { try under("value") { try union(type.element!, values[index], valueOffsets[index]) } }
            }
        }
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    private func radius(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
        if isUnknown(value, start) { return unsure() }
        guard case .number(let number) = value else { return try mismatch(value, start) }
        let failure = GesSchemaRules.radius(type, parameters, percent: number.kind == .percentage, unit: number.unit, isInteger: number.kind == .integer, number.integerValue, number.floatValue)
        if let failure { throw fail(failure, start) }
    }

    private func spatial(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int, point: Bool) throws {
        guard case .spatial(let isPoint, let x, let y, let z, let unit) = value, isPoint == point, unit == type.unit else { return try mismatch(value, start) }
        if let failure = GesSchemaRules.spatial(type, parameters, x, y, z) { throw fail(failure, start) }
    }

    // A form counts as the value it constructs; these five the check accepts by their type.
    func resolved(_ value: GesDocumentNode, _ start: Int) -> GesDocumentNode {
        guard case .form(let type, _, _, _, _) = value, !["record", "range", "series", "message", "handler"].contains(type) else { return value }
        if let findings {
            if holdsUnknown(value, start) { return .error(start) }
            findings.construct(start)
        }
        return GesDocumentReading.resolve(value, start: start)
    }
}
