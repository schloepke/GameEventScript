// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Checks a message as it was sent against its declaration (specs/Schemas.md#message-check). It walks the resolved types, not a bound
// layout, so messages without a wire form are checked too, and follows GesSchemaValues.encode in the order, codes and paths of its
// errors: the first issue of a value is the error with which encoding refuses it.
//
// The first pass only answers whether the message fits, allocates nothing for ordinary fields and stops at the first misfit. Only
// then a second pass walks again and collects the issues. Every walk method answers whether to go on: in the first pass
// whether the value fits, in the second whether there is room for more issues.
struct GesSchemaMessageCheck {
    static let maxIssues = 100

    // From this many containers on, those that fit are remembered, so that a value whose parts share their storage many times over
    // takes no more time than its storage allows. An ordinary message stays below and allocates nothing for it.
    private static let rememberedFrom = 4096

    private static let unlimited = GesResolvedConstraints()

    // One step from the message to the value being checked: a field, an element by its index, or the alternative of a union.
    private enum Step {
        case name(String)
        case index(Int)
        case alternative(String)
    }

    // A container by its storage, which an immutable value shares between its copies, checked against a type at the depth of the
    // recursive schema around it.
    private struct Visit: Hashable {
        let type: ObjectIdentifier
        let value: ObjectIdentifier
        let current: ObjectIdentifier?
        let level: Int
        let strict: Bool
        let filled: Bool
    }

    // The names of the schema set, which a type value must name.
    private let names: GesSchemaSet.Names
    private let parameters: GesSchemaParameters?

    // The second pass: the issues, how many of them end the walk, and the steps to the value being checked. Nil in the first pass.
    private var issues: [GesSchemaIssue]?
    private var steps: [Step] = []
    private var limit = maxIssues

    // The innermost record and how many records of its schema enclose the value directly, which a recursive List counts against its
    // depth: only the List of a recursive schema leads to another record of it, so they follow each other without one between them.
    private var current: ObjectIdentifier?
    private var level = 0

    private var containers = 0
    // Whether a container holds, with the container itself, so that no other object takes its identity.
    private var visited: [Visit: (holds: Bool, value: GesValue)] = [:]

    private init(_ names: GesSchemaSet.Names, _ parameters: GesSchemaParameters?, collects: Bool) {
        self.names = names
        self.parameters = parameters
        issues = collects ? [] : nil
    }

    static func check(_ schema: GesResolvedDeclaration, _ message: GameEventScriptMessage, _ parameters: GesSchemaParameters?, _ names: GesSchemaSet.Names) throws -> [GesSchemaIssue] {
        var fits = GesSchemaMessageCheck(names, parameters, collects: false)
        if try fits.message(schema, message) { return [] }
        var all = GesSchemaMessageCheck(names, parameters, collects: true)
        _ = try all.message(schema, message)
        return all.issues!
    }

    private mutating func message(_ schema: GesResolvedDeclaration, _ message: GameEventScriptMessage) throws -> Bool {
        if schema.kind != .messages || schema.fields.isEmpty { return try member(schema, message) }

        // The envelope of a set with parameters: the parameters, then the carried message, which alone carries tags.
        if message.name != schema.name { return undeclared(schema) }
        if !message.tags.isEmpty && !report(GesWireError.unknownTag, "no tags") { return false }
        return try arguments(schema, message.arguments, isEnvelope: true)
    }

    // A message, or the member of a set that it names.
    private mutating func member(_ schema: GesResolvedDeclaration, _ message: GameEventScriptMessage) throws -> Bool {
        var declared = schema
        if schema.kind == .messages {
            guard let member = schema.members.first(where: { $0.name == message.name }) else { return undeclared(schema) }
            declared = member
        } else if message.name != schema.name {
            return undeclared(schema)
        }

        for tag in message.tags where !declared.tags.contains(tag) {
            if !report(GesWireError.unknownTag, declared.tags.isEmpty ? "no tags" : Self.oneOf(declared.tags, "#")) { return false }
            break
        }
        return try arguments(declared, message.arguments, isEnvelope: false)
    }

    private mutating func undeclared(_ schema: GesResolvedDeclaration) -> Bool {
        let isSet = schema.kind == .messages && schema.fields.isEmpty || !steps.isEmpty
        return report(GesWireError.typeMismatch, isSet ? Self.oneOf(schema.members.map(\.name), "") : schema.name)
    }

    // The label of a declared argument; the carried message of an envelope follows the parameters of the set.
    private static func label(_ schema: GesResolvedDeclaration, _ argument: Int) -> String {
        argument == schema.fields.count ? GesSchemaValues.messageLabel : GesSchemaValues.label(schema.fields[argument])
    }

    // Whether the lenient read finds a value for a left-out argument.
    private static func mayBeLeftOut(_ schema: GesResolvedDeclaration, _ argument: Int) -> Bool {
        argument < schema.fields.count && (schema.fields[argument].defaultValue != nil || schema.fields[argument].marker == .optional)
    }

    // The first declared argument from `next` on with the label.
    private static func find(_ schema: GesResolvedDeclaration, _ next: Int, _ count: Int, _ label: String) -> Int? {
        var argument = next
        while argument < count {
            if GesText.scalarEqual(Self.label(schema, argument), label) { return argument }
            argument += 1
        }
        return nil
    }

    // The given arguments are a subsequence of the declared ones: each takes the next declared argument of its label.
    private mutating func arguments(_ schema: GesResolvedDeclaration, _ given: GesMessageArguments, isEnvelope: Bool) throws -> Bool {
        let count = schema.fields.count + (isEnvelope ? 1 : 0)
        if issues != nil { return try collectArguments(schema, given, count) }
        var next = 0
        for position in 0..<given.count {
            guard let argument = Self.find(schema, next, count, given.nameAt(position)) else { return false }
            while next < argument {
                if !Self.mayBeLeftOut(schema, next) { return false }
                next += 1
            }
            if !(try self.argument(schema, argument, given[position])) { return false }
            next = argument + 1
        }
        while next < count {
            if !Self.mayBeLeftOut(schema, next) { return false }
            next += 1
        }
        return true
    }

    // The declared arguments in declared order, then the labels that fit nowhere in message order.
    private mutating func collectArguments(_ schema: GesResolvedDeclaration, _ given: GesMessageArguments, _ count: Int) throws -> Bool {
        var positions = [Int?](repeating: nil, count: count)
        var isTaken = [Bool](repeating: false, count: given.count)
        var next = 0
        for position in 0..<given.count {
            guard let argument = Self.find(schema, next, count, given.nameAt(position)) else { continue }
            positions[argument] = position
            isTaken[position] = true
            next = argument + 1
        }

        for argument in 0..<count {
            if let position = positions[argument] {
                if !(try self.argument(schema, argument, given[position])) { return false }
            } else if !Self.mayBeLeftOut(schema, argument) {
                let isMessage = argument == schema.fields.count
                if !missing(isMessage ? GesSchemaValues.messageLabel : schema.fields[argument].name, isMessage ? ":Message" : Self.types(schema.fields[argument].alternatives)) { return false }
            }
        }

        for position in 0..<given.count where !isTaken[position] {
            // An unknown label, or one that is repeated or out of order, whose value is checked all the same.
            let label = given.nameAt(position)
            steps.append(.name(label))
            let goesOn = report(GesWireError.typeMismatch, Self.order(schema, count))
            steps.removeLast()
            if !goesOn { return false }
            if let argument = Self.find(schema, 0, count, label), argument == schema.fields.count || !schema.fields[argument].unlabeled {
                if !(try self.argument(schema, argument, given[position])) { return false }
            }
        }
        return true
    }

    private mutating func argument(_ schema: GesResolvedDeclaration, _ argument: Int, _ value: GesValue) throws -> Bool {
        if argument < schema.fields.count { return try field(schema.fields[argument], value, strict: false) }
        enter(GesSchemaValues.messageLabel)
        let goesOn: Bool
        if let message = value.messageValue { goesOn = try member(schema, message) } else { goesOn = report(GesWireError.typeMismatch, "expected :Message") }
        leave()
        return goesOn
    }

    private mutating func field(_ field: GesResolvedField, _ value: GesValue, strict: Bool) throws -> Bool {
        enter(field.name)
        let goesOn = try union(field.alternatives, isOptional: field.marker == .optional, isFilled: GesSchemaRules.filled(field) != nil, value, strict: strict)
        leave()
        return goesOn
    }

    // A field of a record that may leave it out, for its default or the value of the sibling that it names.
    private mutating func held(_ schema: GesResolvedDeclaration, _ fields: GesValueMap, _ index: Int, strict: Bool) throws -> Bool {
        let field = schema.fields[index]
        var holder = index
        while true {
            if let place = fields.indexOfKey(schema.fields[holder].name) { return try self.field(field, fields.valueStorage[place], strict: strict) }
            guard let sibling = schema.fields[holder].defaultValue, sibling.kind == .field, let next = schema.fields.firstIndex(where: { $0.name == sibling.name }) else { break }
            holder = next
        }

        let last = schema.fields[holder]
        if let fallback = last.defaultValue, fallback.kind != .field { return try holder == index || self.field(field, GesSchemaValues.literal(last, fallback), strict: strict) }
        if GesSchemaRules.required(last) { return issues != nil && missing(last.name, Self.types(last.alternatives)) }
        return try holder == index || self.field(field, .nothing, strict: strict)
    }

    private mutating func union(_ alternatives: [GesResolvedType], isOptional: Bool, isFilled: Bool, _ value: GesValue, strict: Bool) throws -> Bool {
        if value.isNothing {
            if value.isFailure, let reasons = GesSchemaRules.failureType(alternatives) {
                enterAlternative(alternatives, reasons)
                let goesOn = try failure(reasons, value, strict: strict)
                leave()
                return goesOn
            }
            if isOptional || alternatives.contains(where: { $0.kind == .nothing }) { return true }
            return report(GesWireError.nothingValue, "expected " + Self.types(alternatives))
        }

        if alternatives.count == 1 { return try type(alternatives[0], isFilled: isFilled, value, strict: strict) }

        // Only a Map has no name of its own: it is tried against each schema, and the first that holds it decides.
        let isMap = value.valueKind == .map && value.customTypeName == nil
        var takers = 0
        if isMap {
            for alternative in alternatives where alternative.kind == .reference || alternative.kind == .map || alternative.kind == .flags || alternative.kind == .dependent { takers += 1 }
        }

        var last: GesResolvedType?
        for alternative in alternatives {
            if alternative.kind == .reference && isMap {
                last = alternative
                if takers > 1, try holds(alternative, value) { return true }
                continue
            }

            if !Self.selects(alternative, isMap, value) { continue }
            enterAlternative(alternatives, alternative)
            let goesOn = try type(alternative, isFilled: false, value, strict: strict)
            leave()
            return goesOn
        }

        // The value of a dependent alternative has any kind; its check only needs free data.
        if alternatives.contains(where: { $0.kind == .dependent }), Self.isFreeData(value) { return true }

        guard let last else { return report(GesWireError.typeMismatch, "expected " + Self.types(alternatives)) }
        if takers == 1 {
            // The only schema for a Map lists all its issues.
            enterAlternative(alternatives, last)
            let goesOn = try type(last, isFilled: false, value, strict: true)
            leave()
            return goesOn
        }

        // Of several schemas the last one reports why it does not hold, as encoding does.
        guard let found = issues?.count else { return false }
        let saved = (limit, steps.count, current, level)
        limit = found + 1
        enterAlternative(alternatives, last)
        _ = try type(last, isFilled: false, value, strict: true)
        steps.removeSubrange(saved.1...)
        (limit, current, level) = (saved.0, saved.2, saved.3)
        return issues!.count < limit
    }

    // Whether a value that no schema is tried for selects the alternative, as in encoding; the types without a wire form go by kind.
    private static func selects(_ type: GesResolvedType, _ isMap: Bool, _ value: GesValue) -> Bool {
        switch type.kind {
        case .map where type.handle == nil: isMap && isFreeData(value)
        case .range: value.valueKind == .range
        case .series: value.valueKind == .series
        case .message: value.valueKind == .message
        case .handler: value.valueKind == .handler
        case .type: value.valueKind == .type
        case .handlerSet: value.valueKind == .handlerSet
        case .dependent: false
        default: GesSchemaValues.selects(type.kind, type.unit, type.referenceName, type.tags ?? [], value)
        }
    }

    // Whether a schema holds a Map, remembered per Map so that unions inside unions stay linear.
    private mutating func holds(_ type: GesResolvedType, _ value: GesValue) throws -> Bool {
        let visit = visit(type, value.payloadIdentity!, strict: true, filled: false)
        if let known = visited[visit] { return known.holds }
        let saved = (issues, current, level)
        issues = nil
        let holds = try self.type(type, isFilled: false, value, strict: true)
        (issues, current, level) = saved
        visited[visit] = (holds, value)
        return holds
    }

    private func visit(_ type: GesResolvedType, _ value: ObjectIdentifier, strict: Bool, filled: Bool) -> Visit {
        Visit(type: ObjectIdentifier(type), value: value, current: current, level: level, strict: strict, filled: filled)
    }

    private mutating func type(_ type: GesResolvedType, isFilled: Bool, _ value: GesValue, strict: Bool) throws -> Bool {
        guard type.kind == .list || type.kind == .reference || type.kind == .map, let storage = value.payloadIdentity else { return try plain(type, isFilled: isFilled, value, strict: strict) }
        containers += 1
        if containers < Self.rememberedFrom { return try plain(type, isFilled: isFilled, value, strict: strict) }
        let visit = visit(type, storage, strict: strict, filled: isFilled)
        if let known = visited[visit], known.holds { return true }
        let before = issues?.count
        if !(try plain(type, isFilled: isFilled, value, strict: strict)) { return false }
        if issues?.count == before { visited[visit] = (true, value) }
        return true
    }

    private mutating func plain(_ type: GesResolvedType, isFilled: Bool, _ value: GesValue, strict: Bool) throws -> Bool {
        let kind = value.valueKind
        switch type.kind {
        case .boolean: return kind == .boolean || mismatch(type)
        case .number, .percentage, .quantity:
            // Boolean and Dice are numeric in the language, but a field takes them only after an explicit conversion.
            if !(kind == .integer || kind == .float || kind == .percentage) || (kind == .percentage) != (type.kind == .percentage) || value.unit != type.unit { return mismatch(type) }
            return number(type, type.constraints, kind == .integer, value.integerValue ?? 0, value.asNumber)
        case .tag: return kind == .tag ? tag(type, value.textValue!) : mismatch(type)
        case .text: return kind == .text ? text(type, value.textValue!) : mismatch(type)
        case .bytes: return kind == .bytes ? count(type.max, value.asBytes.count, "byte") : mismatch(type)
        case .flags:
            guard let rejected = GesSchemaValues.flagMask(type.tags!, value).rejected else { return true }
            return report(rejected, "a Map of " + Self.members(type.tags!, "") + " to Booleans")
        case .point, .vector:
            if kind != (type.kind == .point ? .point : .vector) || value.unit != type.unit { return mismatch(type) }
            return axes(type, 3, value.x, value.y, value.z)
        case .box:
            guard let box = GesBox(value, unit: type.unit) else { return mismatch(type) }
            return corner(type, "lower", 3, box.min) && corner(type, "upper", 3, box.max)
        case .disc:
            guard let disc = GesDisc(value, unit: type.unit) else { return mismatch(type) }
            return corner(type, "center", 2, disc.center) && radius(type, disc.radius)
        case .poly: return poly(type, value)
        case .dice: return kind == .dice ? dice(type, value.asDice) : mismatch(type)
        case .duration: return kind == .duration ? duration(type, value.durationMonths, value.durationDays, value.temporalCount) : mismatch(type)
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth:
            if value.kind != GesSchemaValues.valueKind(type.kind) { return mismatch(type) }
            let count = value.temporalCount
            if GesSchemaRules.temporal(type, count) == nil && count >= GesSchemaTemporal.lower(type.kind) && count <= GesSchemaTemporal.upper(type.kind) { return true }
            return outOfRange(type, type.constraints)
        case .list: return kind == .list ? try list(type, isFilled: isFilled, value.asList, strict: strict) : mismatch(type)
        case .reference: return try record(type, value, strict: strict)
        case .handle:
            guard let handle = value.handleValue else { return mismatch(type) }
            return try self.handle(type.handle!, isVersioned: type.versioned, handle, type)
        case .map where type.handle != nil: return try handleMap(type, value, strict: strict)
        case .map: return kind == .map && Self.isFreeData(value) || mismatch(type)
        case .message: return kind == .message && Self.isFreeData(value) || mismatch(type)
        case .handler: return kind == .handler && Self.isFreeData(value) || mismatch(type)
        case .range: return kind == .range || mismatch(type)
        case .series: return kind == .series || mismatch(type)
        case .handlerSet: return kind == .handlerSet || mismatch(type)
        case .type: return kind == .type && GesSchemaDocumentCheck.typeValueFailure(type, names, value.typeReference!.text) == nil || mismatch(type)
        // The names a dependent field reads belong to a record and its document; here it only needs a value.
        case .dependent: return Self.isFreeData(value) || mismatch(type)
        case .nothing, .failure: return mismatch(type)
        }
    }

    private mutating func number(_ type: GesResolvedType, _ constraints: GesResolvedConstraints, _ isInteger: Bool, _ integer: Int64, _ number: Double) -> Bool {
        guard let code = GesSchemaRules.wireNumber(constraints, parameters, isInteger, integer, number) else { return true }
        if code == GesWireError.outOfRange { return outOfRange(type, constraints) }
        return report(code, constraints.integer ? "a whole number" : "a number that binary64 holds exactly")
    }

    private mutating func tag(_ type: GesResolvedType, _ name: String) -> Bool {
        if let tags = type.tags { return tags.contains(name) || report(GesWireError.unknownTag, Self.oneOf(tags, "#")) }
        guard let max = type.max else { return true }
        if GesSchemaRules.utf8(type, name) != nil { return report(GesWireError.tooLong, Self.atMost(max, "byte")) }
        return true
    }

    private mutating func text(_ type: GesResolvedType, _ text: String) -> Bool {
        if GesSchemaRules.utf8(type, text) != nil { return report(GesWireError.tooLong, Self.atMost(type.max!, "byte")) }
        guard let form = type.idForm else { return true }
        return form.accepts(text) || report(GesWireError.invalidText, "the canonical text of the id")
    }

    private mutating func count(_ max: Int64?, _ count: Int, _ unit: String) -> Bool {
        guard let max, count > max else { return true }
        return report(GesWireError.tooLong, Self.atMost(max, unit))
    }

    // The parts of a Point, Vector, Box corner, Poly point or centre in axis order; one that the block leaves out is zero. The points of a
    // Poly and the centre of a Disc lie in the plane z = 0.
    private mutating func axes(_ type: GesResolvedType, _ letters: Int, _ x: Double, _ y: Double, _ z: Double) -> Bool {
        var seen = 0
        if let axes = type.axes {
            for axis in axes {
                let letter = GesResolvedAxis.order(axis.axis)
                if letter >= letters { continue }
                seen |= 1 << letter
                if !self.axis(type, axis.axis, axis.constraints, letter == 0 ? x : letter == 1 ? y : z) { return false }
            }
        } else {
            seen = 1 << letters - 1
            if !axis(type, "x", Self.unlimited, x) || !axis(type, "y", Self.unlimited, y) || letters > 2 && !axis(type, "z", Self.unlimited, z) { return false }
        }
        if (seen & 1 != 0 || x == 0) && (seen & 2 != 0 || y == 0) && (seen & 4 != 0 || z == 0) { return true }
        return report(GesWireError.typeMismatch, "zero on " + (seen & 1 == 0 && x != 0 ? "x" : seen & 2 == 0 && y != 0 ? "y" : "z"))
    }

    private mutating func axis(_ type: GesResolvedType, _ name: String, _ constraints: GesResolvedConstraints, _ value: Double) -> Bool {
        if GesSchemaRules.wireNumber(constraints, parameters, false, 0, value) == nil { return true }
        enter(name)
        let goesOn = number(type, constraints, false, 0, value)
        leave()
        return goesOn
    }

    private mutating func corner(_ type: GesResolvedType, _ name: String, _ letters: Int, _ point: GesPoint) -> Bool {
        enter(name)
        let goesOn = axes(type, letters, point.x, point.y, point.z)
        leave()
        return goesOn
    }

    private mutating func radius(_ type: GesResolvedType, _ radius: Double) -> Bool {
        guard let axes = type.axes else { return axis(type, "radius", Self.unlimited, radius) }
        for axis in axes where axis.axis == "radius" { return self.axis(type, axis.axis, axis.constraints, radius) }
        return radius == 0 || report(GesWireError.typeMismatch, "zero for the radius")
    }

    private mutating func poly(_ type: GesResolvedType, _ value: GesValue) -> Bool {
        guard let poly = GesPoly(value, unit: type.unit) else { return mismatch(type) }
        let points = poly.points
        if !count(type.max, points.count, "point") { return false }
        for index in points.indices {
            enter(index)
            let goesOn = axes(type, 2, points[index].x, points[index].y, points[index].z)
            leave()
            if !goesOn { return false }
        }
        return true
    }

    private mutating func dice(_ type: GesResolvedType, _ rolls: [Int32]) -> Bool {
        if !count(type.max, rolls.count, "roll") { return false }
        for index in rolls.indices {
            let roll = rolls[index]
            if roll > 0 && GesSchemaRules.numeric(type.constraints, parameters, true, Int64(roll), Double(roll)) == nil { continue }
            if issues == nil { return false }
            enter(index)
            let goesOn = type.constraints.lower == nil ? report(GesWireError.outOfRange, "at least 1") : outOfRange(type, type.constraints)
            leave()
            if !goesOn { return false }
        }
        return true
    }

    private mutating func duration(_ type: GesResolvedType, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> Bool {
        let form = type.durationForm
        if !GesSchemaTemporal.holds(form, 0) && months != 0 || !GesSchemaTemporal.holds(form, 1) && days != 0 || !GesSchemaTemporal.holds(form, 2) && milliseconds != 0 {
            if !report(GesWireError.outOfRange, form == .exact ? "no months and days" : "only months and days") { return false }
        }

        for part in 0..<3 where GesSchemaTemporal.holds(form, part) {
            let count = part == 0 ? months : part == 1 ? days : milliseconds
            let bound = Int64(GesSchemaTemporal.partBounds[part])
            let isRange = part == 2 && type.constraints.lower != nil
            if isRange ? GesSchemaRules.temporal(type, count) == nil : count >= -bound && count <= bound { continue }
            if issues == nil { return false }
            enter(GesSchemaTemporal.partNames[part])
            let goesOn = isRange ? outOfRange(type, type.constraints) : report(GesWireError.outOfRange, "between \(-bound) and \(bound)")
            leave()
            if !goesOn { return false }
        }
        return true
    }

    private mutating func list(_ type: GesResolvedType, isFilled: Bool, _ items: [GesValue], strict: Bool) throws -> Bool {
        if type.depth > 0, !items.isEmpty, let recursion = type.recursion, (current == ObjectIdentifier(recursion) ? level : 0) >= type.depth {
            return report(GesWireError.tooDeep, "deeper than depth \(type.depth)")
        }
        if let max = type.max {
            if items.count > max {
                if !report(GesWireError.tooLong, type.exact ? Self.exactly(max) : Self.atMost(max, "element")) { return false }
            } else if type.exact && items.count < max && !isFilled && !report(GesWireError.tooShort, Self.exactly(max)) {
                return false
            }
        }

        for index in items.indices {
            enter(index)
            let goesOn: Bool
            if let element = type.element {
                goesOn = try union(element, isOptional: false, isFilled: false, items[index], strict: strict)
            } else {
                goesOn = Self.isFreeData(items[index]) || report(GesWireError.typeMismatch, "expected data")
            }
            leave()
            if !goesOn { return false }
        }
        return true
    }

    private mutating func record(_ type: GesResolvedType, _ value: GesValue, strict: Bool) throws -> Bool {
        let schema = type.reference!
        let name = value.customTypeName
        if let name, name != type.referenceName { return mismatch(type) }
        guard let fields = try value.materializedMap() else { return mismatch(type) }
        if strict && name == nil {
            for key in 0..<fields.length where !Self.isField(schema, fields.key(at: key)) { return report(GesWireError.typeMismatch, "only fields of :" + type.referenceName) }
        }

        // A value of an open schema with a field that no block of the set adds has no encoding.
        if let names = schema.openNames {
            for key in 0..<fields.length {
                let field = fields.key(at: key)
                if names.contains(field) || fields.value(at: key).isPlainNothing || Self.isField(schema, field) { continue }
                enter(field)
                let isWithin = report(GesWireError.typeMismatch, "an added field has no encoding")
                leave()
                if !isWithin { return false }
            }
        }

        let saved = (current, level)
        level = current == ObjectIdentifier(schema) ? level + 1 : 1
        current = ObjectIdentifier(schema)
        var goesOn = true
        var index = 0
        while goesOn && index < schema.fields.count {
            goesOn = try held(schema, fields, index, strict: strict)
            index += 1
        }
        (current, level) = saved
        return goesOn
    }

    private static func isField(_ schema: GesResolvedDeclaration, _ name: String) -> Bool { schema.fields.contains { GesText.scalarEqual($0.name, name) } }

    // The tag of the closed set, then the details, which only a type that names them takes; `:Failure` alone takes any.
    private mutating func failure(_ type: GesResolvedType, _ value: GesValue, strict: Bool) throws -> Bool {
        if let tags = type.tags, !tags.contains(value.failureTag!) {
            if type.details != nil { enter("tag") }
            let isWithin = report(GesWireError.unknownTag, Self.oneOf(tags, "#"))
            if type.details != nil { leave() }
            if !isWithin { return false }
        }

        let given = value.failureDetails
        if given.isNothing { return true }
        guard let details = type.details else {
            if type.tags == nil { return Self.isFreeData(given) || mismatch(type) }
            return report(GesWireError.typeMismatch, "no details")
        }
        enter("details")
        let goesOn = try self.type(details[0], isFilled: false, given, strict: strict)
        leave()
        return goesOn
    }

    // The identity of a handle; a version in an `@Name` field and a part of a type without one are dropped, as in encoding.
    private mutating func handle(_ type: GesResolvedHandle, isVersioned: Bool, _ handle: GesHandle, _ field: GesResolvedType?) throws -> Bool {
        if handle.typeName != type.name { return report(GesWireError.typeMismatch, "expected @" + type.name + (field?.versioned == true ? "~" : "")) }
        if !handle.ref.isNothing { return report(GesWireError.unresolvedRef, "a handle without a ref") }
        if !(try part("id", (type.root ?? type).id, handle.id)) { return false }
        if isVersioned {
            let owner = type.versionOwner
            if handle.hasVersion, let revision = owner.revision {
                if !(try part("version", revision, handle.version)) { return false }
            } else if let code = handle.hasVersion ? Self.hash(owner, handle.version) : GesWireError.missingVersion {
                enter("version")
                let goesOn = report(code, owner.revision != nil ? "a revision" : "a hash of \(Self.hashLength(owner)) bytes")
                leave()
                if !goesOn { return false }
            }
        }
        return try !type.hasPart || part("part", type.id, handle.part)
    }

    private static func hashLength(_ owner: GesResolvedHandle) -> Int { owner.versionKind == .sha1 ? 20 : 32 }

    // A hash of another algorithm is another type; a longer one is refused as too long before that.
    private static func hash(_ owner: GesResolvedHandle, _ version: GesValue) -> String? {
        guard let length = version.bytesValue?.count else { return GesWireError.typeMismatch }
        return length > hashLength(owner) ? GesWireError.tooLong : length < hashLength(owner) ? GesWireError.typeMismatch : nil
    }

    private mutating func part(_ name: String, _ type: GesResolvedType, _ value: GesValue) throws -> Bool {
        enter(name)
        let goesOn = try value.isNothing ? report(GesWireError.nothingValue, "expected " + Self.name(type)) : self.type(type, isFilled: false, value, strict: false)
        leave()
        return goesOn
    }

    private mutating func handleMap(_ type: GesResolvedType, _ value: GesValue, strict: Bool) throws -> Bool {
        guard value.customTypeName == nil, let map = value.asMap, map.textCount == 0 else { return mismatch(type) }
        if !count(type.max, map.length, "entr") { return false }
        for index in 0..<map.length {
            enter(index)
            enter("key")
            var goesOn = try handle(type.handle!, isVersioned: false, map.handleStorage[index], nil)
            leave()
            if goesOn {
                enter("value")
                goesOn = try union(type.element!, isOptional: false, isFilled: false, map.value(at: index), strict: strict)
                leave()
            }
            leave()
            if !goesOn { return false }
        }
        return true
    }

    // Whether a value is data that a document can hold, where a failure stands for a nothing (GesDocumentFormatter.isPrintable). The walk
    // keeps its own stack and meets a shared part once, so neither the depth nor the sharing of a value exhausts it; it fills both
    // only for the first nested container.
    private static func isFreeData(_ value: GesValue) -> Bool {
        if !isContainer(value) { return isPlainData(value) }
        var pending: [GesValue] = []
        var seen: Set<ObjectIdentifier> = []
        var next = value
        while true {
            if next.kind == .list {
                for item in next.asList where !meet(item, &pending, &seen) { return false }
            } else if let message = next.messageValue {
                for item in message.arguments.values where !meet(item, &pending, &seen) { return false }
            } else {
                if let name = next.customTypeName, !GesNames.type(name) { return false }
                for item in next.asMap!.valueStorage where !meet(item, &pending, &seen) { return false }
            }
            guard let last = pending.popLast() else { return true }
            next = last
        }
    }

    private static func meet(_ child: GesValue, _ pending: inout [GesValue], _ seen: inout Set<ObjectIdentifier>) -> Bool {
        if !isContainer(child) { return isPlainData(child) }
        if seen.insert(child.payloadIdentity!).inserted { pending.append(child) }
        return true
    }

    // An empty List or Map may have no storage; there is nothing to meet in it.
    private static func isContainer(_ value: GesValue) -> Bool {
        (value.kind == .list || value.kind == .map || value.kind == .record || value.kind == .message) && value.payloadIdentity != nil
    }

    private static func isPlainData(_ value: GesValue) -> Bool { value.isFailure || GesDocumentFormatter.isPrintable(value, handles: true) }

    private mutating func enter(_ name: String) {
        if issues != nil { steps.append(.name(name)) }
    }

    private mutating func enter(_ index: Int) {
        if issues != nil { steps.append(.index(index)) }
    }

    private mutating func enterAlternative(_ alternatives: [GesResolvedType], _ type: GesResolvedType) {
        if issues == nil { return }
        steps.append(.alternative(GesSchemaType.alternativeTypeName(type.kind, type.referenceName, type.unit, byUnit: alternatives.count { $0.kind == .quantity } > 1)))
    }

    private mutating func leave() {
        if issues != nil { steps.removeLast() }
    }

    private mutating func mismatch(_ type: GesResolvedType) -> Bool { report(GesWireError.typeMismatch, "expected " + Self.name(type)) }

    // A field without a value. One that is the default of an earlier sibling was reported there already.
    private mutating func missing(_ name: String, _ expected: String) -> Bool {
        enter(name)
        let place = place(true)
        let goesOn = issues!.contains { $0.place == place && $0.code == GesWireError.missingField } || report(GesWireError.missingField, "expected " + expected)
        leave()
        return goesOn
    }

    private mutating func outOfRange(_ type: GesResolvedType, _ constraints: GesResolvedConstraints) -> Bool {
        if issues == nil { return false }
        let range = between(type, constraints)
        return report(GesWireError.outOfRange, range)
    }

    // The detail is only computed for an issue that is listed.
    private mutating func report(_ code: String, _ detail: @autoclosure () -> String) -> Bool {
        if issues == nil { return false }
        issues!.append(GesSchemaIssue(code: code, place: place(true), path: place(false), detail: detail()))
        return issues!.count < limit
    }

    // The place with the index of each element, or the wire path without them.
    private func place(_ isPlace: Bool) -> String {
        var text = ""
        for step in steps {
            switch step {
            case .index(let index): text += isPlace ? "[\(index + 1)]" : "[]"
            case .alternative(let name): text += ":" + name
            case .name(let name): text += text.isEmpty ? name : "." + name
            }
        }
        return text
    }

    private static func atMost(_ max: Int64, _ unit: String) -> String { "at most \(max) " + (unit == "entr" ? max == 1 ? "entry" : "entries" : max == 1 ? unit : unit + "s") }

    private static func exactly(_ max: Int64) -> String { "exactly \(max) " + (max == 1 ? "element" : "elements") }

    private static func oneOf(_ names: [String], _ prefix: String) -> String { names.count == 1 ? "only " + prefix + names[0] : "one of " + members(names, prefix) }

    private static func members(_ names: [String], _ prefix: String) -> String {
        let listed = 12
        let text = names.prefix(listed).map { prefix + $0 }.joined(separator: ", ")
        return names.count > listed ? text + " and \(names.count - listed) more" : text
    }

    private static func order(_ schema: GesResolvedDeclaration, _ count: Int) -> String {
        if count == 0 { return "no arguments" }
        return "the arguments " + members((0..<count).map { label(schema, $0) }, "") + " once and in this order"
    }

    private static func types(_ alternatives: [GesResolvedType]) -> String { alternatives.map(name).joined(separator: " | ") }

    private static func name(_ type: GesResolvedType) -> String {
        switch type.kind {
        case .reference: ":" + type.referenceName
        case .handle: "@" + type.referenceName + (type.versioned ? "~" : "")
        case .map where type.handle != nil: ":Map(@" + type.handle!.name + ")"
        case .dependent: "data"
        default: ":" + type.kind.rawValue + (type.unit == .none ? "" : "(" + type.unit.suffix + ")")
        }
    }

    // The range of a number or a date and time value with the bounds that have a value.
    private func between(_ type: GesResolvedType, _ constraints: GesResolvedConstraints) -> String {
        let lower = GesSchemaRules.bound(constraints.lower, parameters)
        let upper = GesSchemaRules.bound(constraints.upper, parameters)
        if constraints.wrapping || lower == nil && upper == nil { return constraints.step == nil ? "a finite number" : "at most 2^50 steps from zero" }
        guard let lower else { return "at most " + Self.bound(type, upper!) }
        guard let upper else { return "at least " + Self.bound(type, lower) }
        return "between " + Self.bound(type, lower) + " and " + Self.bound(type, upper)
    }

    // A bound as the language writes it.
    private static func bound(_ type: GesResolvedType, _ bound: GesSchemaDecimal) -> String {
        if type.kind == .duration || type.kind.isTemporal { return "'" + GesSchemaTemporal.write(type.kind, GesSchemaTemporal.count(bound)) + "'" }
        if type.kind == .percentage { return GesValue.percentage(GesSchemaRules.binary(bound)).description }
        var whole = bound.significand
        var power = bound.exponent
        while power > 0 && whole.magnitude < Int64.max.magnitude / 10 {
            whole *= 10
            power -= 1
        }
        return (power == 0 ? GesValue.integer(whole, unit: type.unit) : GesValue.float(GesSchemaRules.binary(bound), unit: type.unit)).description
    }
}
