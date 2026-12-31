// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Checks a read document against a schema on the document's nodes, so errors keep their positions. It needs no VM; explicit
// forms construct through document reading.
struct GesSchemaDocumentCheck {
    private static let missingField = GesSchemaRules.missingField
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
        // The offset of the block a label was read into, whose location the detail names; -1 for other failures.
        var within = -1

        // The detail with the location of the block a label was read into.
        func detail(_ syntax: GesDocumentSyntax) -> String {
            if within < 0 { return detail }
            let (line, column) = syntax.location(within)
            return detail + " that starts at line \(line), column \(column); end the block before it or move it before the block"
        }
    }

    // An answer of an alternative for a value; a type with dependent fields answers within one record, since its anchors decide.
    struct Attempt: Hashable {
        let type: ObjectIdentifier
        let value: GesDocumentNode
        // Equal values at other positions are checked again, so that each records the alternatives of its own unions.
        let start: Int
        // The record a contextual answer belongs to, held so that its identity stays unique; nil for any other answer.
        let context: Frame?

        static func == (left: Attempt, right: Attempt) -> Bool {
            left.type == right.type && left.start == right.start && left.context === right.context && left.value == right.value
        }

        func hash(into hasher: inout Hasher) {
            hasher.combine(type)
            hasher.combine(start)
            hasher.combine(context.map(ObjectIdentifier.init))
            hasher.combine(value)
        }
    }

    // A union of several alternatives at the exact path of its value, whose held alternative converting the checked document
    // takes rather than the first one its shape fits. The exact path names each list element by its index, as `items[2].value`,
    // since the values of an explicit form share the form's position.
    struct Choice: Hashable {
        let position: String
        let alternatives: [ObjectIdentifier]

        init(_ position: String, _ alternatives: [GesResolvedType]) {
            self.position = position
            self.alternatives = alternatives.map(ObjectIdentifier.init)
        }
    }

    // A block or lone word by its offset, spelled for a schema.
    struct SpelledKey: Hashable {
        let offset: Int
        let schema: ObjectIdentifier
    }

    // A union that chose an alternative for a value at its exact path.
    struct Made {
        let position: String
        let alternatives: [GesResolvedType]
        let alternative: GesResolvedType
        let attempt: Attempt
    }

    // What each alternative of a union answered, so nested unions stay linear, and how many records of each schema enclose
    // the value being checked, which a recursive List counts against its depth.
    final class Attempts {
        var holds: [Attempt: Bool] = [:]
        var chosen: [Choice: GesResolvedType] = [:]
        // Every choice in the order it was made, with the alternative it replaced, so that an alternative that fails takes
        // back the choices of the unions inside it.
        var choices: [(union: Choice, replaced: GesResolvedType?)] = []
        // The unions directly inside each alternative that held, which a cached answer repeats. Each records only its
        // direct unions, whose own cached answers hold the deeper ones, so nesting stores every choice once. A value's exact
        // path follows from the document alone, so a repeated choice keeps its recorded position. `direct` collects the
        // direct unions of the alternatives being checked until their alternative answers.
        var made: [Attempt: [Made]] = [:]
        var direct: [Made] = []
        var levels: [ObjectIdentifier: Int] = [:]
        // The too-deep failure of each alternative that failed only for data deeper than a recursive List's depth, which the
        // union reports where no alternative holds, at the List where the depth runs out instead of at the union.
        var deep: [Attempt: Failure] = [:]
        // Why an alternative does not hold a value, for the error a union reports.
        var failures: [Attempt: Failure] = [:]
        // The fixed List types of fields whose default fills them, which may be shorter.
        var filled: Set<ObjectIdentifier> = []
        // The value each bare name takes, by its offset, with the values it replaced in the order they were given, so that an
        // alternative that fails takes them back; and the names each alternative that held gave, which a cached answer gives
        // again.
        var names: [Int: GesDocumentNode] = [:]
        var named: [(name: Int, replaced: GesDocumentNode?)] = []
        var madeNames: [Attempt: [(name: Int, value: GesDocumentNode)]] = [:]
        // The record Map each block or lone word spells for a schema, by its offset and the schema.
        var spelled: [SpelledKey: GesDocumentNode] = [:]
        // The unchecked entries of a root list that spell no record for their schema, which a lookup leaves as they stand.
        var unspelled: Set<SpelledKey> = []
        // The record being checked, inside the records that enclose it, and the caches of dependent fields
        // (SchemaDocumentDependents.swift).
        var frame: Frame?
        var contextual: [ObjectIdentifier: Bool] = [:]
        var typeValues: [String: [GesResolvedType]] = [:]
        // The failures of `or first` and `when` in the order they were found inside the alternatives of a union being tried,
        // which choose no alternative: the outermost union reports the first once it has chosen. Those of each alternative that
        // held are repeated with its cached answer.
        var later: [Failure] = []
        var madeLater: [Attempt: [Failure]] = [:]
        var trying = 0
        // The clauses on names of other entries found so far, taken back with an alternative that fails and repeated with one
        // whose answer is cached (SchemaDocumentEntries.swift).
        var entryClauses: [EntryClause] = []
        var madeEntryClauses: [Attempt: [EntryClause]] = [:]
        // The argument each element of a covering List names, innermost List last.
        var arguments: [(anchor: String, found: [(label: String, start: Int)])] = []
        // The path of the value being checked, and its exact path with list indices.
        var path = ""
        var position = ""
    }

    let parameters: GesSchemaParameters?
    // The names the schema set declares, which type values, message sets and handlers look up.
    let names: GesSchemaSet.Names
    let orders: Orders
    let attempts = Attempts()

    static func check(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names) throws {
        if let failure = try run(syntax, schema, parameters, names, rootStart: 0).failure {
            let (line, column) = syntax.location(failure.offset)
            throw GesSchemaError(
                code: failure.code,
                sourceName: "",
                line: line,
                column: column,
                message: "The document breaks its schema (\(failure.code)) at line \(line), column \(column)\(failure.detail.isEmpty ? "" : ": " + failure.detail(syntax))."
            )
        }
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
    // documents passes the same orders.
    static func choosing(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, names: GesSchemaSet.Names, rootStart: Int = 0, orders: Orders = Orders()) throws -> (
        failure: GesDocumentError?, chosen: [Choice: GesResolvedType], names: [Int: GesDocumentNode], entries: GesSchemaDocumentCheck?
    ) {
        let (failure, check) = try run(syntax, schema, parameters, names, rootStart: rootStart, orders: orders)
        guard let failure else { return (nil, check.attempts.chosen, check.attempts.names, check.attempts.entryClauses.isEmpty ? nil : check) }
        return (error(syntax, failure), [:], [:], nil)
    }

    static func error(_ syntax: GesDocumentSyntax, _ failure: Failure) -> GesDocumentError {
        let (line, column) = syntax.location(failure.offset)
        if failure.detail.isEmpty { return GesDocumentError(code: failure.code, line: line, column: column, path: failure.path) }
        let field = failure.path.isEmpty ? "" : ", field '\(failure.path)'"
        let message = "Invalid GES document (\(failure.code)) at line \(line), column \(column)\(field): \(failure.detail(syntax))."
        return GesDocumentError(code: failure.code, line: line, column: column, path: failure.path, message: message)
    }

    // The first failure, or nil, with the check that ran.
    private static func run(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names, rootStart: Int, orders: Orders = Orders()) throws -> (
        failure: Failure?, check: GesSchemaDocumentCheck
    ) {
        if let parameters { try GesSchemaBinder.checkParameters(schema, parameters) }
        let check = Self(parameters: parameters, names: names, orders: orders)
        do {
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _)? = syntax.root else { return (nil, check) }
            try check.fields(keys, values, keyOffsets, valueOffsets, start: rootStart, schema)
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
        let outer = attempts.path
        let outerPosition = attempts.position
        attempts.path = segment == "[]" ? outer + segment : Self.join(outer, segment)
        if segment != "[]" {
            attempts.position = Self.join(outerPosition, segment)
        } else if let key {
            attempts.position = Self.entry(outerPosition, key)
        } else {
            attempts.position = Self.element(outerPosition, index)
        }
        defer {
            attempts.path = outer
            attempts.position = outerPosition
        }
        try check()
    }

    // The exact path of a list element, which converting the checked document follows to the alternatives the check chose.
    static func element(_ position: String, _ index: Int) -> String { position + "[" + String(index) + "]" }

    // The exact path of a handle Map entry, by the canonical text of its key, since a Map orders its keys canonically.
    static func entry(_ position: String, _ key: GesHandle) -> String { entry(position, key.description) }

    private static func entry(_ position: String, _ key: String) -> String { position + "[" + key + "]" }

    private func fields(
        _ keys: [String],
        _ values: [GesDocumentNode],
        _ keyOffsets: [Int],
        _ valueOffsets: [Int],
        start: Int,
        _ schema: GesResolvedDeclaration,
        block: GesDocumentNode.Block? = nil,
        enclosing: GesResolvedDeclaration? = nil
    ) throws {
        let level = attempts.levels[ObjectIdentifier(schema)] ?? 0
        attempts.levels[ObjectIdentifier(schema)] = level + 1
        defer { attempts.levels[ObjectIdentifier(schema)] = level == 0 ? nil : level }
        let outer = attempts.frame
        let frame = Frame((keys, values, valueOffsets), schema, outer, attempts.position)
        attempts.frame = frame
        defer { attempts.frame = outer }
        // In document order, except that a field the record's own dependent fields name is checked before them
        // (specs/Schemas.md#dependent-fields).
        for index in ordered(keys, schema) {
            let key = keys[index]
            guard let field = schema.fields.first(where: { GesText.scalarEqual($0.name, key) }) else { throw unknown(key, keyOffsets[index], block, enclosing) }
            let written = values[index]
            let start = valueOffsets[index]
            frame.current = field.name
            frame.currentValue = written
            frame.currentStart = start
            try under(field.name) {
                let value = Self.resolved(written, start)
                if try !takesFailure(field.alternatives, written, start) && !(field.marker == .optional && value == .nothing) {
                    // A fixed List with a literal default fills a shorter List of its field (specs/Schemas.md#fixed-lists).
                    if let fixedList = GesSchemaRules.filled(field) { attempts.filled.insert(ObjectIdentifier(fixedList)) }
                    try union(field.alternatives, value, start)
                }
                if schema.rootLists.contains(field.name), case .list = value { try declaresNames(field, written, start) }
            }
            frame.values[field.name] = (written, start)
        }
        for field in schema.fields {
            guard let (written, at) = frame.values[field.name] else {
                if GesSchemaRules.required(field) { throw fail(Self.missingField, start, path: Self.join(attempts.path, field.name)) }
                try first(field, start)
                continue
            }
            if field.alternatives.contains(where: { $0.readsAbsence }), Self.resolved(written, at) == .nothing { try first(field, at) }
        }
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
        if try takesFailure(alternatives, written, start) { return }
        let value = Self.resolved(written, start)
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
        for alternative in alternatives {
            if isBlock && alternative !== form && (form != nil || alternative.kind != .dependent) { continue }
            let attempt = attemptOf(alternative, value, start)
            if let holds = attempts.holds[attempt] {
                if !holds { continue }
                repeatChoices(attempts.made[attempt]!)
                for (name, given) in attempts.madeNames[attempt]! { give(name, given) }
                if let found = attempts.madeLater[attempt] { attempts.later += found }
                if let named = attempts.madeEntryClauses[attempt] { attempts.entryClauses += named }
            } else {
                let mark = attempts.choices.count
                let direct = attempts.direct.count
                let named = attempts.named.count
                let later = attempts.later.count
                let clauses = attempts.entryClauses.count
                attempts.trying += 1
                defer { attempts.trying -= 1 }
                do {
                    try type(alternative, value, start)
                    attempts.holds[attempt] = true
                    attempts.made[attempt] = Array(attempts.direct[direct...])
                    attempts.direct.removeSubrange(direct...)
                    attempts.madeNames[attempt] = attempts.named[named...].map { ($0.name, attempts.names[$0.name]!) }
                    if attempts.later.count > later { attempts.madeLater[attempt] = Array(attempts.later[later...]) }
                    if attempts.entryClauses.count > clauses { attempts.madeEntryClauses[attempt] = Array(attempts.entryClauses[clauses...]) }
                } catch let failure as Failure {
                    // The next alternative may hold; the unions inside this one chose nothing and gave no name a value.
                    revert(mark)
                    revertNames(named)
                    attempts.later.removeSubrange(later...)
                    attempts.entryClauses.removeSubrange(clauses...)
                    if failure.code == GesSchemaRules.tooDeep { attempts.deep[attempt] = failure }
                    attempts.failures[attempt] = failure
                    attempts.direct.removeSubrange(direct...)
                    attempts.holds[attempt] = false
                    continue
                }
            }
            choose(Choice(attempts.position, alternatives), alternative)
            attempts.direct.append(Made(position: attempts.position, alternatives: alternatives, alternative: alternative, attempt: attempt))
            // The failures that choose no alternative are reported now that every union around the value has chosen.
            if attempts.trying == 0, let failure = attempts.later.first { throw failure }
            return
        }
        // Data deeper than a recursive List's depth is reported where the depth runs out, not as a value no alternative holds.
        for alternative in alternatives {
            if let deep = attempts.deep[attemptOf(alternative, value, start)] { throw deep }
        }
        // The alternative that got furthest into the value reports its own error at its own position and path: one that
        // took the value's kind and failed inside it, the furthest first and, at the same place, the first written. An
        // alternative that takes no bare name got no further than one of another kind.
        var pendingCode: String?
        if case .name(_, _, _, let pending, _) = value { pendingCode = pending.code }
        if case .block(let block) = value { pendingCode = block.pending.code }
        var furthest: Failure?
        for alternative in alternatives {
            guard let failure = attempts.failures[attemptOf(alternative, value, start)] else { continue }
            let rejected = failure.code == Self.fieldType || failure.code == pendingCode
            if rejected && failure.offset == start && failure.path == attempts.path { continue }
            if furthest == nil || failure.offset > furthest!.offset { furthest = failure }
        }
        if let furthest { throw furthest }
        // A bare name no alternative reads keeps the error plain reading reports.
        throw mismatch(value, start)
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
    func mismatch(_ value: GesDocumentNode, _ start: Int) -> Failure {
        if case .name(_, _, _, let pending, _) = value { return fail(pending.code, pending.start) }
        if case .block(let block) = value { return fail(block.pending.code, block.pending.start) }
        return fail(Self.fieldType, start)
    }

    // Repeats the choices of a cached alternative and of the unions inside it.
    private func repeatChoices(_ made: [Made]) {
        for union in made {
            choose(Choice(union.position, union.alternatives), union.alternative)
            if let inner = attempts.made[union.attempt] { repeatChoices(inner) }
        }
    }

    private func choose(_ union: Choice, _ alternative: GesResolvedType) {
        attempts.choices.append((union, attempts.chosen[union]))
        attempts.chosen[union] = alternative
    }

    // Takes back the choices made since the mark, latest first.
    private func revert(_ mark: Int) {
        for (union, replaced) in attempts.choices[mark...].reversed() { attempts.chosen[union] = replaced }
        attempts.choices.removeSubrange(mark...)
    }

    // Whether a value is a failure that the alternatives take, whose tag and details it then checks; without a `:Failure`
    // alternative one is read as a nothing (specs/Schemas.md#failures).
    private func takesFailure(_ alternatives: [GesResolvedType], _ value: GesDocumentNode, _ start: Int) throws -> Bool {
        guard case .form("failure", let labels, let arguments, _, let offsets) = value, let type = GesSchemaRules.failureType(alternatives) else { return false }
        guard let positions = GesLiteralForms.positions("failure", labels), let first = positions.firstIndex(of: 0) else { throw fail(Self.fieldType, start) }
        // `:Failure(...)` in place of the tag stays that failure.
        if try takesFailure(alternatives, arguments[first], offsets[first]) { return true }
        guard case .tag(let tag) = Self.resolved(arguments[first], offsets[first]) else { throw fail(Self.fieldType, offsets[first]) }
        if let failure = GesSchemaRules.failure(type, tag, hasDetails: false) { throw fail(failure, offsets[first]) }
        guard let second = positions.firstIndex(of: 1) else { return true }
        let details = Self.resolved(arguments[second], offsets[second])
        if details == .nothing { return true }
        if let failure = GesSchemaRules.failure(type, tag, hasDetails: true) { throw fail(failure, offsets[second]) }
        try under("details") { try self.type(type.details![0], details, offsets[second]) }
        return true
    }

    private func type(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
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
            var fields = value
            if case .form("record", let labels, let arguments, _, _) = value {
                guard let positions = GesLiteralForms.positions("record", labels), let typeIndex = positions.firstIndex(of: 0), let fieldsIndex = positions.firstIndex(of: 1),
                    case .text(let name) = Self.resolved(arguments[typeIndex], start), name == "Box"
                else { return try require(false) }
                fields = arguments[fieldsIndex]
            }
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = Self.resolved(fields, start) else { return try require(false) }
            var seen = 0
            for (index, key) in keys.enumerated() {
                let corner = key == "lower" ? 1 : key == "upper" ? 2 : 0
                if corner == 0 { throw fail(Self.unknownField, keyOffsets[index], path: Self.join(attempts.path, key)) }
                seen |= corner
                try under(key) { try spatial(type, Self.resolved(values[index], valueOffsets[index]), valueOffsets[index], point: true) }
            }
            if seen != 3 { throw fail(Self.missingField, start) }
        case .disc:
            // A Disc is the Map of its centre, a Point, and its radius, a number of the unit, or a Record "Disc" of them.
            var fields = value
            if case .form("record", let labels, let arguments, _, _) = value {
                guard let positions = GesLiteralForms.positions("record", labels), let typeIndex = positions.firstIndex(of: 0), let fieldsIndex = positions.firstIndex(of: 1),
                    case .text(let name) = Self.resolved(arguments[typeIndex], start), name == "Disc"
                else { return try require(false) }
                fields = arguments[fieldsIndex]
            }
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = Self.resolved(fields, start) else { return try require(false) }
            var seen = 0
            for (index, key) in keys.enumerated() {
                let part = key == "center" ? 1 : key == "radius" ? 2 : 0
                if part == 0 { throw fail(Self.unknownField, keyOffsets[index], path: Self.join(attempts.path, key)) }
                seen |= part
                let child = Self.resolved(values[index], valueOffsets[index])
                if part == 1 {
                    try under(key) { try spatial(type, child, valueOffsets[index], point: true) }
                } else {
                    try under(key) { try radius(type, child, valueOffsets[index]) }
                }
            }
            if seen != 3 { throw fail(Self.missingField, start) }
        case .poly:
            // A document has no geometry literal: a Poly is the List of its points.
            guard case .list(let items, let offsets) = value else { return try require(false) }
            try rule(GesSchemaRules.count(type, items.count))
            for (index, item) in items.enumerated() { try under("[]", index: index) { try spatial(type, Self.resolved(item, offsets[index]), offsets[index], point: true) } }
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
                if !(type.tags ?? []).contains(where: { GesText.scalarEqual($0, key) }) { throw fail(Self.fieldType, keyOffsets[index]) }
                let child = Self.resolved(values[index], valueOffsets[index])
                guard case .boolean = child else { throw mismatch(child, valueOffsets[index]) }
            }
        case .bytes:
            guard case .bytes(let bytes) = value else { return try require(false) }
            try rule(GesSchemaRules.count(type, bytes.count))
        case .list:
            guard case .list(let items, let offsets) = value else { return try require(false) }
            let reached = type.recursion.map { attempts.levels[ObjectIdentifier($0)] ?? 0 } ?? 0
            if let failure = GesSchemaRules.list(type, items.count, reached: reached, filled: attempts.filled.contains(ObjectIdentifier(type))) {
                var deep = fail(failure, start)
                if failure == GesSchemaRules.tooDeep { deep.detail = "deeper than depth \(type.depth)" }
                throw deep
            }
            if type.anchor == .covering && type.entryList == nil {
                try covering(type, items, offsets, start, type.element!)
            } else if let element = type.element {
                for (index, item) in items.enumerated() { try under("[]", index: index) { try union(element, item, offsets[index]) } }
            }
            if type.entryList != nil { collect(type, start, list: (items, offsets)) }
        case .reference:
            var fields = value
            if case .form("record", let labels, let arguments, _, _) = value {
                // Labels may come in any order.
                guard let positions = GesLiteralForms.positions("record", labels), let typeIndex = positions.firstIndex(of: 0), let fieldsIndex = positions.firstIndex(of: 1),
                    case .text(let name) = Self.resolved(arguments[typeIndex], start), name == type.referenceName
                else { return try require(false) }
                fields = arguments[fieldsIndex]
            }
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = Self.resolved(fields, start) else { return try require(false) }
            try self.fields(keys, values, keyOffsets, valueOffsets, start: start, type.reference!)
        case .map:
            if let key = type.handle { return try handleMap(type, key, value, start) }
            guard case .map = value else { return try require(false) }
            // Free data takes no bare names.
            try noNames(value)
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

    // A block or a lone word where a schema with a block form is expected stands for the record it spells, which the check
    // gives it as its value, by its offset, and checks; anywhere else it keeps the error plain reading reports.
    private func spelled(_ type: GesResolvedType, _ head: String, _ block: GesDocumentNode.Block?, offset: Int, pending: GesDocumentDiagnostic) throws {
        guard type.kind == .reference, let schema = type.reference, schema.headWords != nil else { throw fail(pending.code, pending.start) }
        let key = SpelledKey(offset: offset, schema: ObjectIdentifier(schema))
        let record: GesDocumentNode
        if let known = attempts.spelled[key] {
            record = known
        } else {
            do {
                record = try GesSchemaBlocks.record(head, block, offset: offset, schema)
            } catch {
                throw fail(error.code, error.offset, detail: error.detail)
            }
            attempts.spelled[key] = record
        }
        give(offset, record)
        guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = record else { return }
        // A block the field of a record holds directly may have taken a label meant for that record.
        let enclosing = attempts.frame.flatMap { $0.currentStart == offset ? $0.schema : nil }
        try fields(keys, values, keyOffsets, valueOffsets, start: offset, schema, block: block, enclosing: block == nil ? nil : enclosing)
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
    private func noNames(_ value: GesDocumentNode) throws {
        switch value {
        case .name(_, _, _, let pending, _): throw fail(pending.code, pending.start)
        case .block(let block): throw fail(block.pending.code, block.pending.start)
        case .list(let items, _): for item in items { try noNames(item) }
        case .map(_, let values, _, _, _): for item in values { try noNames(item) }
        case .form(_, _, let arguments, _, _), .message(_, _, let arguments, _): for item in arguments { try noNames(item) }
        case .handlerSet(let items): for item in items { try noNames(item) }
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
        if let failure = GesSchemaRules.count(type, keys.count) { throw fail(failure, start) }
        for index in keys.indices {
            let offset = index < keyOffsets.count ? keyOffsets[index] : start
            if index >= handleKeys.count || !handleKeys[index] { throw fail(Self.fieldType, offset) }
            let canonical = (try? GesHandle(parsing: keys[index]))?.description ?? keys[index]
            try under("[]", index: index, key: canonical) {
                try under("key") { try handle(key, versioned: false, keys[index], offset) }
                try under("value") { try union(type.element!, values[index], valueOffsets[index]) }
            }
        }
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    private func radius(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
        guard case .number(let number) = value else { throw mismatch(value, start) }
        let failure = GesSchemaRules.radius(type, parameters, percent: number.kind == .percentage, unit: number.unit, isInteger: number.kind == .integer, number.integerValue, number.floatValue)
        if let failure { throw fail(failure, start) }
    }

    private func spatial(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int, point: Bool) throws {
        guard case .spatial(let isPoint, let x, let y, let z, let unit) = value, isPoint == point, unit == type.unit else { throw mismatch(value, start) }
        if let failure = GesSchemaRules.spatial(type, parameters, x, y, z) { throw fail(failure, start) }
    }

    // A form counts as the value it constructs; these five the check accepts by their type.
    static func resolved(_ value: GesDocumentNode, _ start: Int) -> GesDocumentNode {
        guard case .form(let type, _, _, _, _) = value, !["record", "range", "series", "message", "handler"].contains(type) else { return value }
        return GesDocumentReading.resolve(value, start: start)
    }
}
