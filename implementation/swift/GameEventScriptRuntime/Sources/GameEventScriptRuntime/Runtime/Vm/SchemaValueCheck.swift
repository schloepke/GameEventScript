// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Checks a value against a schema directly, without printing it as a document and reading it back: a resolver's state answer
// and a committed state (specs/HostRuntime.md#handles). It accepts exactly the values whose printed document
// GesSchemaDocumentCheck accepts: both share the rules of GesSchemaRules, this check sees a value as the document reading of its
// printed text would see it (a geometry value as the Map or List of its parts), and a value the document printer cannot print
// fails. It records the alternative each union of several chose under the same exact paths, so that
// GesSchemaValues.documentShapes shapes the checked value as it shapes a checked document.
final class GesSchemaValueCheck {
    private struct Failure: Error {
        let code: String
    }

    // One step from the checked root to the value being checked: a field name, a list index or a handle Map entry and its key
    // or value, or the details of a failure. Paths and exact positions are built from these only when a union chooses or a check
    // fails.
    private enum Step {
        case name(String)
        case index(Int)
        case key(GesHandle)
        case details
    }

    // A container by its storage, which an immutable value shares between its copies, checked at the depth of its recursive Lists.
    private struct Attempt: Hashable {
        let type: ObjectIdentifier
        let value: ObjectIdentifier
        let depths: [Int]
    }

    // A union that chose an alternative for a value at its exact path, or in `held` at that behind the container's.
    private struct Made {
        var position: String
        let alternatives: [GesResolvedType]
        let alternative: GesResolvedType
        let attempt: Attempt?
    }

    private var steps: [Step] = []
    // What each alternative of a union answered for a container value, and the unions it chose directly, so nested unions stay
    // linear. A value may occur at several places, so the positions of the unions follow the container's own.
    private var held: [Attempt: [Made]?] = [:]
    private var direct: [Made] = []
    private var chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType] = [:]
    private var choices: [(union: GesSchemaDocumentCheck.Choice, replaced: GesResolvedType?)] = []
    private var filled: Set<ObjectIdentifier> = []
    private var levels: [ObjectIdentifier: Int] = [:]
    // The schemas whose recursive Lists the check has met, and how many Records of each enclose the value being checked.
    private var recursions: [ObjectIdentifier] = []
    private var depths: [Int] { recursions.map { levels[$0] ?? 0 } }
    // The names of the schema set, which a type value must name.
    private let names: GesSchemaSet.Names

    private init(_ names: GesSchemaSet.Names) { self.names = names }

    // The first error of the fields of a Record or Map against the schema, as a wire error with the code of the document check
    // and the value path of the field that fails, or nil with the alternative each union of several chose. `names` are the
    // names of the schema's set.
    static func failing(
        _ fields: GesValueMap,
        _ schema: GesResolvedDeclaration,
        _ names: GesSchemaSet.Names
    ) -> (failure: GesWireError?, chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType]) {
        let check = GesSchemaValueCheck(names)
        do {
            try check.fields(fields, schema)
            return (nil, check.chosen)
        } catch let failure as Failure {
            return (GesWireError(code: failure.code, path: check.path()), [:])
        } catch {
            return (GesWireError(code: GesSchemaRules.fieldType, path: check.path()), [:])
        }
    }

    // Whether a value fits one type whose check depends on nothing around it.
    static func holds(_ type: GesResolvedType, _ value: GesValue, _ names: GesSchemaSet.Names) -> Bool { (try? GesSchemaValueCheck(names).type(type, value)) != nil }

    // The place of the first error `failing` reports, as far as a change path reaches (specs/HostRuntime.md#change-paths): it
    // ends at a List inside a List and at a Map.
    static func failingPlace(_ fields: GesValueMap, _ schema: GesResolvedDeclaration, _ names: GesSchemaSet.Names) -> [GesChangePathStep] {
        let check = GesSchemaValueCheck(names)
        do {
            try check.fields(fields, schema)
            return []
        } catch {
            var place: [GesChangePathStep] = []
            for step in check.steps {
                switch step {
                case .name(let name): place.append(GesChangePathStep(name: name, index: 0))
                case .index(let index):
                    guard let last = place.last, last.index == 0 else { return place }
                    place[place.count - 1] = GesChangePathStep(name: last.name, index: index + 1)
                // A change path ends at a Map and at a failure.
                case .key, .details: return place
                }
            }
            return place
        }
    }

    private func fields(_ map: GesValueMap, _ schema: GesResolvedDeclaration) throws {
        let level = levels[ObjectIdentifier(schema)] ?? 0
        levels[ObjectIdentifier(schema)] = level + 1
        defer { levels[ObjectIdentifier(schema)] = level == 0 ? nil : level }
        var seen = 0
        for index in 0..<map.length {
            let key = map.keyValue(at: index)
            guard let name = key.kind == .text ? key.textValue : nil, let field = schema.fields.first(where: { GesText.scalarEqual($0.name, name) }) else {
                steps.append(.name(key.textValue ?? key.description))
                throw Failure(code: GesSchemaRules.unknownField)
            }
            seen += 1
            steps.append(.name(field.name))
            try union(field, map.value(at: index))
            steps.removeLast()
        }
        if seen == schema.fields.count { return }
        for field in schema.fields where map.get(field.name) == nil && GesSchemaRules.required(field) {
            steps.append(.name(field.name))
            throw Failure(code: GesSchemaRules.missingField)
        }
    }

    private func union(_ field: GesResolvedField, _ value: GesValue) throws {
        if field.marker == .optional && value.isNothing && !GesSchemaValues.keepsFailure(field.alternatives, value) { return }
        if let fixedList = GesSchemaRules.filled(field) { filled.insert(ObjectIdentifier(fixedList)) }
        try union(field.alternatives, value)
    }

    // The first alternative that holds decides; a single type reports its own error.
    private func union(_ alternatives: [GesResolvedType], _ value: GesValue) throws {
        if alternatives.count == 1 { return try type(alternatives[0], value) }
        // A failure takes its own alternative, which reports why it does not fit; without one it is a nothing.
        if value.isFailure, let reasons = GesSchemaRules.failureType(alternatives) { return try type(reasons, value) }
        let storage = value.kind == .list || value.kind == .map || value.kind == .record || value.kind == .external ? value.payloadIdentity : nil
        for alternative in alternatives {
            var attempt = storage.map { Attempt(type: ObjectIdentifier(alternative), value: $0, depths: depths) }
            var holds: Bool
            if let attempt, let cached = held[attempt] {
                holds = cached != nil
                if let cached, !cached.isEmpty { repeatChoices(cached, position()) }
            } else {
                let mark = choices.count
                let first = direct.count
                let depth = steps.count
                var made: [Made]?
                do {
                    try type(alternative, value)
                    made = within(first)
                } catch is Failure {
                    // The next alternative may hold; the unions inside this one chose nothing.
                    revert(mark)
                    steps.removeSubrange(depth...)
                }
                direct.removeSubrange(first...)
                holds = made != nil
                if let storage {
                    // The check may have met the recursive List that decided only now.
                    let checked = Attempt(type: ObjectIdentifier(alternative), value: storage, depths: depths)
                    held[checked] = .some(made)
                    attempt = checked
                }
            }
            if holds {
                let position = self.position()
                choose(GesSchemaDocumentCheck.Choice(position, alternatives), alternative)
                direct.append(Made(position: position, alternatives: alternatives, alternative: alternative, attempt: attempt))
                return
            }
        }
        throw Failure(code: GesSchemaRules.fieldType)
    }

    // The unions chosen directly inside the value being checked, by their positions behind its own.
    private func within(_ first: Int) -> [Made] {
        if direct.count == first { return [] }
        let length = position().utf8.count
        return direct[first...].map { union in
            var union = union
            union.position = String(decoding: union.position.utf8.dropFirst(length), as: UTF8.self)
            return union
        }
    }

    // Chooses for the unions inside a value at `position` what they chose where the value was checked.
    private func repeatChoices(_ made: [Made], _ position: String) {
        for union in made {
            let place = position + union.position
            choose(GesSchemaDocumentCheck.Choice(place, union.alternatives), union.alternative)
            if let attempt = union.attempt, let inner = held[attempt], let inner { repeatChoices(inner, place) }
        }
    }

    private func choose(_ union: GesSchemaDocumentCheck.Choice, _ alternative: GesResolvedType) {
        choices.append((union, chosen[union]))
        chosen[union] = alternative
    }

    private func revert(_ mark: Int) {
        for (union, replaced) in choices[mark...].reversed() { chosen[union] = replaced }
        choices.removeSubrange(mark...)
    }

    private func require(_ holds: Bool) throws {
        if !holds { throw Failure(code: GesSchemaRules.fieldType) }
    }

    private func rule(_ failure: String?) throws {
        if let failure { throw Failure(code: failure) }
    }

    private func under(_ name: String, _ check: () throws -> Void) throws {
        steps.append(.name(name))
        try check()
        steps.removeLast()
    }

    private func type(_ type: GesResolvedType, _ value: GesValue) throws {
        let kind = value.kind
        switch type.kind {
        case .boolean:
            try require(kind == .boolean)
        case .number, .percentage, .quantity:
            try require(kind == .integer || kind == .float || kind == .percentage)
            try rule(GesSchemaRules.number(type, nil, percent: kind == .percentage, unit: value.unit, isInteger: kind == .integer, value.integerValue ?? 0, value.asNumber))
        case .point:
            try spatial(type, value, .point)
        case .vector:
            try spatial(type, value, .vector)
        case .box:
            try box(type, value)
        case .disc:
            try disc(type, value)
        case .poly:
            try poly(type, value)
        case .tag:
            try require(kind == .tag)
            try rule(GesSchemaRules.tag(type, value.textValue!))
        case .text:
            try require(kind == .text)
            try rule(GesSchemaRules.utf8(type, value.textValue!))
        case .bytes:
            try require(kind == .bytes)
            try rule(GesSchemaRules.count(type, value.asBytes.count))
        case .duration:
            try require(value.kind == .duration)
            try rule(GesSchemaRules.duration(type, value.durationMonths, value.durationDays, value.temporalCount))
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth:
            try require(value.kind == GesSchemaValues.valueKind(type.kind))
            try rule(GesSchemaRules.temporal(type, value.temporalCount))
        case .list:
            try require(kind == .list)
            let items = value.asList
            var reached = 0
            if let recursion = type.recursion.map(ObjectIdentifier.init) {
                reached = levels[recursion] ?? 0
                if !recursions.contains(recursion) { recursions.append(recursion) }
            }
            try rule(GesSchemaRules.list(type, items.count, reached: reached, filled: filled.contains(ObjectIdentifier(type))))
            if let element = type.element {
                for (index, item) in items.enumerated() {
                    steps.append(.index(index))
                    try union(element, item)
                    steps.removeLast()
                }
            } else {
                try require(GesSchemaMessageCheck.isFreeData(value))
            }
        case .reference:
            // A Record of the referenced schema or a Map of its fields; a Record of another schema does not fit.
            guard kind == .map || kind == .record, let map = value.asMap, value.customTypeName.map({ $0 == type.referenceName }) ?? true else { return try require(false) }
            try fields(map, type.reference!)
        case .failure:
            guard value.isFailure else { return try require(false) }
            let details = value.failureDetails
            try rule(GesSchemaRules.failure(type, value.failureTag!, hasDetails: !details.isNothing))
            if details.isNothing { return }
            steps.append(.details)
            try self.type(type.details![0], details)
            steps.removeLast()
        case .handle:
            try require(kind == .handle)
            try rule(GesSchemaRules.handle(type.handle!, nil, versioned: type.versioned, value.handleValue!))
        case .map:
            if let key = type.handle { return try handleMap(type, key, value) }
            try require(kind == .map && GesSchemaMessageCheck.isFreeData(value))
        case .flags:
            // Each key names a member and each value is a Boolean.
            guard kind == .map, let map = value.asMap else { return try require(false) }
            for index in 0..<map.length {
                let member = map.keyValue(at: index)
                guard member.kind == .text, let name = member.textValue, (type.tags ?? []).contains(where: { GesText.scalarEqual($0, name) }) else { return try require(false) }
                try require(map.value(at: index).kind == .boolean)
            }
        case .range:
            try require(kind == .integerRange || kind == .floatRange)
        case .series:
            try require(kind == .series)
        case .dice:
            try require(kind == .dice && GesDocumentFormatter.isPrintable(value))
            let rolls = value.asDice
            try rule(GesSchemaRules.count(type, rolls.count))
            for roll in rolls { try rule(GesSchemaRules.numeric(type.constraints, nil, true, Int64(roll), Double(roll))) }
        case .message:
            try require(kind == .message && GesSchemaMessageCheck.isFreeData(value))
        case .handler:
            try require(kind == .handler && GesDocumentFormatter.isPrintable(value))
        case .type:
            try require(kind == .type)
            try rule(GesSchemaDocumentCheck.typeValueFailure(type, names, value.typeReference!.text)?.code)
        case .handlerSet:
            try require(kind == .handlerSet)
        // A script-written value has no document whose anchors it could follow (specs/Schemas.md#dependent-fields): a
        // dependent value only needs printable data, an anchored Text, Handler or List only their own rules.
        case .dependent:
            try require(kind != .nothing && GesSchemaMessageCheck.isFreeData(value))
        case .nothing:
            try require(kind == .nothing)
        // An external type never reaches a value check: no schema can name one.
        case .external:
            try require(false)
        }
    }

    // A handle Map: handle keys of the key type, within the maximum count, and values of the element union.
    private func handleMap(_ type: GesResolvedType, _ key: GesResolvedHandle, _ value: GesValue) throws {
        guard value.kind == .map, let map = value.asMap else { return try require(false) }
        try rule(GesSchemaRules.count(type, map.length))
        for index in 0..<map.length {
            guard let handle = map.handleKey(at: index) else { return try require(false) }
            steps.append(.key(handle))
            steps.append(.name("key"))
            try rule(GesSchemaRules.handle(key, nil, versioned: false, handle))
            steps[steps.count - 1] = .name("value")
            try union(type.element!, map.value(at: index))
            steps.removeLast(2)
        }
    }

    private func spatial(_ type: GesResolvedType, _ value: GesValue, _ kind: GesValueKind) throws {
        try require(value.kind == kind && value.unit == type.unit)
        try rule(GesSchemaRules.spatial(type, nil, value.x, value.y, value.z))
    }

    private func point(_ type: GesResolvedType, _ point: GesPoint, _ unit: GesQuantityUnit) throws {
        try require(unit == type.unit)
        try rule(GesSchemaRules.spatial(type, nil, point.x, point.y, point.z))
    }

    // A Box is the geometry library's value, the Map of its corners as Points, or a Record "Box" of them.
    private func box(_ type: GesResolvedType, _ value: GesValue) throws {
        if let box = value.externalValue as? GesGeometryLibrary.BoxValue {
            try under("lower") { try point(type, box.box.min, box.unit) }
            try under("upper") { try point(type, box.box.max, box.unit) }
            return
        }
        let fields = try parts(value, "Box")
        var seen = 0
        for index in 0..<fields.length {
            let name = fields.keyValue(at: index)
            let corner = name.kind != .text ? 0 : name.textValue == "lower" ? 1 : name.textValue == "upper" ? 2 : 0
            if corner == 0 {
                steps.append(.name(name.textValue ?? name.description))
                throw Failure(code: GesSchemaRules.unknownField)
            }
            seen |= corner
            let child = fields.value(at: index)
            try under(name.textValue!) { try spatial(type, child, .point) }
        }
        if seen != 3 { throw Failure(code: GesSchemaRules.missingField) }
    }

    // A Disc is the geometry library's value, the Map of its centre, a Point, and its radius, or a Record "Disc" of them.
    private func disc(_ type: GesResolvedType, _ value: GesValue) throws {
        if let disc = value.externalValue as? GesGeometryLibrary.DiscValue {
            try under("center") { try point(type, disc.disc.center, disc.unit) }
            try under("radius") { try rule(GesSchemaRules.radius(type, nil, percent: false, unit: disc.unit, isInteger: false, 0, disc.disc.radius)) }
            return
        }
        let fields = try parts(value, "Disc")
        var seen = 0
        for index in 0..<fields.length {
            let name = fields.keyValue(at: index)
            let part = name.kind != .text ? 0 : name.textValue == "center" ? 1 : name.textValue == "radius" ? 2 : 0
            if part == 0 {
                steps.append(.name(name.textValue ?? name.description))
                throw Failure(code: GesSchemaRules.unknownField)
            }
            seen |= part
            let child = fields.value(at: index)
            if part == 1 {
                try under("center") { try spatial(type, child, .point) }
            } else {
                try under("radius") {
                    let kind = child.kind
                    try require(kind == .integer || kind == .float || kind == .percentage)
                    try rule(GesSchemaRules.radius(type, nil, percent: kind == .percentage, unit: child.unit, isInteger: kind == .integer, child.integerValue ?? 0, child.asNumber))
                }
            }
        }
        if seen != 3 { throw Failure(code: GesSchemaRules.missingField) }
    }

    // A Poly is the geometry library's value or the List of its points.
    private func poly(_ type: GesResolvedType, _ value: GesValue) throws {
        if let poly = value.externalValue as? GesGeometryLibrary.PolyValue {
            try rule(GesSchemaRules.count(type, poly.poly.points.count))
            for (index, point) in poly.poly.points.enumerated() {
                steps.append(.index(index))
                try self.point(type, point, poly.unit)
                steps.removeLast()
            }
            return
        }
        try require(value.kind == .list)
        let items = value.asList
        try rule(GesSchemaRules.count(type, items.count))
        for (index, item) in items.enumerated() {
            steps.append(.index(index))
            try spatial(type, item, .point)
            steps.removeLast()
        }
    }

    // The parts of a Box or Disc written as a Map, or as a Record of the shape's name.
    private func parts(_ value: GesValue, _ name: String) throws -> GesValueMap {
        guard value.kind == .map || value.kind == .record, let map = value.asMap, value.customTypeName.map({ $0 == name }) ?? true else {
            throw Failure(code: GesSchemaRules.fieldType)
        }
        return map
    }

    // The exact path of the value being checked, as GesSchemaDocumentCheck builds it: fields joined by dots, list elements by
    // their index and handle Map entries by the canonical text of their key.
    private func position() -> String {
        var text = ""
        for step in steps {
            switch step {
            case .name(let name): text = GesSchemaDocumentCheck.join(text, name)
            case .index(let index): text = GesSchemaDocumentCheck.element(text, index)
            case .key(let key): text = GesSchemaDocumentCheck.entry(text, key)
            case .details: text = GesSchemaDocumentCheck.join(text, "details")
            }
        }
        return text
    }

    // The value path of the value that fails, as the value path and generated code name it, such as `units[].name`.
    private func path() -> String {
        var text = ""
        for step in steps {
            switch step {
            case .name(let name): text = GesSchemaDocumentCheck.join(text, name)
            case .index, .key: text += "[]"
            case .details: text = GesSchemaDocumentCheck.join(text, "details")
            }
        }
        return text
    }
}
