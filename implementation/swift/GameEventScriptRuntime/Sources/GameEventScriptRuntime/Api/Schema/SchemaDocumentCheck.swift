// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Checks a read document against a schema on the document's nodes, so errors keep their positions. It needs no VM; explicit
// forms construct through document reading.
struct GesSchemaDocumentCheck {
    private static let missingField = GesSchemaRules.missingField
    static let unknownField = GesSchemaRules.unknownField
    static let fieldType = GesSchemaRules.fieldType

    private struct Failure: Error {
        let code: String
        let offset: Int
        // The value path of the field that fails, as the value path and generated code name it, such as `units[].name`.
        let path: String
        // What the value breaks beyond its code, such as `deeper than depth 3`; empty for most codes.
        var detail = ""
    }

    private struct Attempt: Hashable {
        let type: ObjectIdentifier
        let value: GesDocumentNode
        // Equal values at other positions are checked again, so that each records the alternatives of its own unions.
        let start: Int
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

    // A union that chose an alternative for a value at its exact path.
    private struct Made {
        let position: String
        let alternatives: [GesResolvedType]
        let alternative: GesResolvedType
        let attempt: Attempt
    }

    // What each alternative of a union answered, so nested unions stay linear, and how many records of each schema enclose
    // the value being checked, which a recursive List counts against its depth.
    private final class Attempts {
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
        // The fixed List types of fields whose default fills them, which may be shorter.
        var filled: Set<ObjectIdentifier> = []
        // The path of the value being checked, and its exact path with list indices.
        var path = ""
        var position = ""
    }

    let parameters: GesSchemaParameters?
    private let attempts = Attempts()

    static func check(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?) throws {
        if let failure = try run(syntax, schema, parameters, rootStart: 0).failure {
            let (line, column) = syntax.location(failure.offset)
            throw GesSchemaError(
                code: failure.code,
                sourceName: "",
                line: line,
                column: column,
                message: "The document breaks its schema (\(failure.code)) at line \(line), column \(column)\(failure.detail.isEmpty ? "" : ": " + failure.detail)."
            )
        }
    }

    // The first error of a document against its schema, with its position and field path, or nil. `rootStart` is where an
    // error of the root Map itself points, such as a missing field: a store entry's value rather than the text's start.
    static func failing(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, rootStart: Int = 0) throws -> GesDocumentError? {
        try choosing(syntax, schema, parameters, rootStart: rootStart).failure
    }

    // The first error, or nil with the alternative that held for each union of several.
    static func choosing(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, rootStart: Int = 0) throws -> (failure: GesDocumentError?, chosen: [Choice: GesResolvedType]) {
        let (failure, chosen) = try run(syntax, schema, parameters, rootStart: rootStart)
        guard let failure else { return (nil, chosen) }
        let (line, column) = syntax.location(failure.offset)
        if failure.detail.isEmpty { return (GesDocumentError(code: failure.code, line: line, column: column, path: failure.path), [:]) }
        let field = failure.path.isEmpty ? "" : ", field '\(failure.path)'"
        let message = "Invalid GES document (\(failure.code)) at line \(line), column \(column)\(field): \(failure.detail)."
        return (GesDocumentError(code: failure.code, line: line, column: column, path: failure.path, message: message), [:])
    }

    // The first failure, or nil with the alternative that held for each union of several.
    private static func run(_ syntax: GesDocumentSyntax, _ schema: GesResolvedDeclaration, _ parameters: GesSchemaParameters?, rootStart: Int) throws -> (failure: Failure?, chosen: [Choice: GesResolvedType]) {
        if let parameters { try GesSchemaBinder.checkParameters(schema, parameters) }
        let check = Self(parameters: parameters)
        do {
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _)? = syntax.root else { return (nil, [:]) }
            try check.fields(keys, values, keyOffsets, valueOffsets, start: rootStart, schema)
            return (nil, check.attempts.chosen)
        } catch let failure as Failure {
            return (failure, [:])
        }
    }

    private func fail(_ code: String, _ offset: Int, path: String? = nil) -> Failure { Failure(code: code, offset: offset, path: path ?? attempts.path) }

    static func join(_ path: String, _ name: String) -> String { path.isEmpty ? name : path + "." + name }

    // Checks a nested value under its path segment: a field name, or `[]` for the element at an index or, in a handle Map,
    // for the entry of a key.
    private func under(_ segment: String, index: Int = 0, key: String? = nil, _ check: () throws -> Void) throws {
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

    private func fields(_ keys: [String], _ values: [GesDocumentNode], _ keyOffsets: [Int], _ valueOffsets: [Int], start: Int, _ schema: GesResolvedDeclaration) throws {
        let level = attempts.levels[ObjectIdentifier(schema)] ?? 0
        attempts.levels[ObjectIdentifier(schema)] = level + 1
        defer { attempts.levels[ObjectIdentifier(schema)] = level == 0 ? nil : level }
        var seen: Set<String> = []
        for (index, key) in keys.enumerated() {
            guard let field = schema.fields.first(where: { GesText.scalarEqual($0.name, key) }) else { throw fail(Self.unknownField, keyOffsets[index], path: Self.join(attempts.path, key)) }
            seen.insert(field.name)
            let value = Self.resolved(values[index], valueOffsets[index])
            if field.marker == .optional, case .nothing = value { continue }
            // A fixed List with a literal default fills a shorter List of its field (specs/Schemas.md#fixed-lists).
            if let fixedList = GesSchemaRules.filled(field) { attempts.filled.insert(ObjectIdentifier(fixedList)) }
            try under(field.name) { try union(field.alternatives, value, valueOffsets[index]) }
        }
        for field in schema.fields where !seen.contains(field.name) && GesSchemaRules.required(field) {
            throw fail(Self.missingField, start, path: Self.join(attempts.path, field.name))
        }
    }

    // The first alternative that holds decides; a single type reports its own error.
    private func union(_ alternatives: [GesResolvedType], _ written: GesDocumentNode, _ start: Int) throws {
        let value = Self.resolved(written, start)
        if alternatives.count == 1 { return try type(alternatives[0], value, start) }
        for alternative in alternatives {
            let attempt = Attempt(type: ObjectIdentifier(alternative), value: value, start: start)
            if let holds = attempts.holds[attempt] {
                if !holds { continue }
                repeatChoices(attempts.made[attempt]!)
            } else {
                let mark = attempts.choices.count
                let direct = attempts.direct.count
                do {
                    try type(alternative, value, start)
                    attempts.holds[attempt] = true
                    attempts.made[attempt] = Array(attempts.direct[direct...])
                    attempts.direct.removeSubrange(direct...)
                } catch let failure as Failure {
                    // The next alternative may hold; the unions inside this one chose nothing.
                    revert(mark)
                    if failure.code == GesSchemaRules.tooDeep { attempts.deep[attempt] = failure }
                    attempts.direct.removeSubrange(direct...)
                    attempts.holds[attempt] = false
                    continue
                }
            }
            choose(Choice(attempts.position, alternatives), alternative)
            attempts.direct.append(Made(position: attempts.position, alternatives: alternatives, alternative: alternative, attempt: attempt))
            return
        }
        // Data deeper than a recursive List's depth is reported where the depth runs out, not as a value no alternative holds.
        for alternative in alternatives {
            if let deep = attempts.deep[Attempt(type: ObjectIdentifier(alternative), value: value, start: start)] { throw deep }
        }
        throw fail(Self.fieldType, start)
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

    private func type(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int) throws {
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
            if case .form("record", let labels, let arguments, _) = value {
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
            if case .form("record", let labels, let arguments, _) = value {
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
        case .text:
            guard case .text(let text) = value else { return try require(false) }
            try rule(GesSchemaRules.utf8(type, text))
        case .flags:
            // Each key names a member and each value is a Boolean.
            guard case .map(let keys, let values, let keyOffsets, let valueOffsets, _) = value else { return try require(false) }
            for (index, key) in keys.enumerated() {
                if !(type.tags ?? []).contains(where: { GesText.scalarEqual($0, key) }) { throw fail(Self.fieldType, keyOffsets[index]) }
                guard case .boolean = Self.resolved(values[index], valueOffsets[index]) else { throw fail(Self.fieldType, valueOffsets[index]) }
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
            if let element = type.element {
                for (index, item) in items.enumerated() { try under("[]", index: index) { try union(element, item, offsets[index]) } }
            }
        case .reference:
            var fields = value
            if case .form("record", let labels, let arguments, _) = value {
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
            if case .map = value { return }
            try require(false)
        case .range:
            if case .form("range", _, _, _) = value { return }
            try require(false)
        case .series:
            if case .form("series", _, _, _) = value { return }
            try require(false)
        case .dice:
            guard case .dice(let rolls) = value else { return try require(false) }
            try rule(GesSchemaRules.count(type, rolls.count))
            for roll in rolls { try rule(GesSchemaRules.numeric(type.constraints, parameters, true, Int64(roll), Double(roll))) }
        case .message:
            if case .message = value { return }
            if case .form("message", _, _, _) = value { return }
            try require(false)
        case .handler:
            if case .handler = value { return }
            if case .form("handler", _, _, _) = value { return }
            try require(false)
        case .type:
            if case .typeValue = value { return }
            if case .form("type", _, _, _) = value { return }
            try require(false)
        case .handlerSet:
            if case .handlerSet = value { return }
            if case .form("handlerSet", _, _, _) = value { return }
            try require(false)
        case .dependent:
            // The anchor decides the type, which document checking reads from the document (specs/Schemas.md#dependent-fields).
            return
        case .handle:
            guard case .handle(let text, _, _) = value else { return try require(false) }
            try handle(type.handle!, versioned: type.versioned, text, start)
        case .nothing:
            if case .nothing = value { return }
            try require(false)
        }
    }

    // A handle of the field's type, read from its text.
    private func handle(_ type: GesResolvedHandle, versioned: Bool, _ text: String, _ start: Int) throws {
        guard let handle = try? GesHandle(parsing: text) else { throw fail(Self.fieldType, start) }
        if let failure = GesSchemaRules.handle(type, parameters, versioned: versioned, handle) { throw fail(failure, start) }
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
        guard case .number(let number) = value else { throw fail(Self.fieldType, start) }
        let failure = GesSchemaRules.radius(type, parameters, percent: number.kind == .percentage, unit: number.unit, isInteger: number.kind == .integer, number.integerValue, number.floatValue)
        if let failure { throw fail(failure, start) }
    }

    private func spatial(_ type: GesResolvedType, _ value: GesDocumentNode, _ start: Int, point: Bool) throws {
        guard case .spatial(let isPoint, let x, let y, let z, let unit) = value, isPoint == point, unit == type.unit else { throw fail(Self.fieldType, start) }
        if let failure = GesSchemaRules.spatial(type, parameters, x, y, z) { throw fail(failure, start) }
    }

    // A form counts as the value it constructs; these five the check accepts by their type.
    private static func resolved(_ value: GesDocumentNode, _ start: Int) -> GesDocumentNode {
        guard case .form(let type, _, _, _) = value, !["record", "range", "series", "message", "handler"].contains(type) else { return value }
        return GesDocumentReading.resolve(value, start: start)
    }
}
