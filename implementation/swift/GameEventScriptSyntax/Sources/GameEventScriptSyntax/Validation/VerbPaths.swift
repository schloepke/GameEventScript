// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// What a verb of a transaction block changes (specs/Language.md#transactions).
@_spi(Syntax) public enum GesVerbTargetKind {
    // One entry, written whole or removed.
    case entry
    // A field of one entry's state or of a record inside it.
    case field
    // One element of such a bounded List field.
    case element
    // All parts of one root of a type with a part.
    case parts
    // All entries of a store.
    case store
}

// A resolved verb path: the store's type, the handle or store expression, the field and its index among the record's
// fields in canonical (sorted) order, the element index, and the projection a projected binding reads through. A place inside a
// field has the last field of its path, no position, and the path's text with `[]` for each of the indexes; in an internal store
// it also has the records the path goes through.
@_spi(Syntax) public struct GesVerbTarget {
    @_spi(Syntax) public let kind: GesVerbTargetKind
    @_spi(Syntax) public let type: GesHandleType
    @_spi(Syntax) public let record: GesRecord
    @_spi(Syntax) public let handle: GesExpression?
    @_spi(Syntax) public let field: GesField?
    @_spi(Syntax) public let fieldIndex: Int
    @_spi(Syntax) public let index: GesExpression?
    @_spi(Syntax) public var projection: String? = nil
    @_spi(Syntax) public var path: String? = nil
    @_spi(Syntax) public var indexes: [GesExpression] = []
    @_spi(Syntax) public var steps: [GesVerbStep]? = nil
}

// A field a path goes through in an internal store and the record it or, behind an index, each element of its List holds.
@_spi(Syntax) public struct GesVerbStep {
    @_spi(Syntax) public let field: String
    @_spi(Syntax) public let inList: Bool
    @_spi(Syntax) public let record: GesRecord
}

/// The places that verbs, change requests and refusals name.
@_spi(Syntax) public enum GesVerbPaths {
    /// The most names and indexes a path may have, counted alone (specs/HostRuntime.md#change-paths).
    @_spi(Syntax) public static let maxParts = 16

    // Resolves a path to its target, or an error message when the path does not name a part of a store this host may
    // write. A path starts at a handle, written `@X(key)` or a binding of that handle type, and goes through one top-level
    // field and at most one list index, also further into records. An external type is writable unless `accessOf` marks it read only
    // (specs/Language.md#ownership); the host decides the rest when the block runs.
    @_spi(Syntax) public static func resolve(
        _ path: GesExpression,
        _ typeOf: (String) -> String?,
        _ handleTypes: [String: GesHandleType],
        _ types: [String: GesRecord],
        _ accessOf: ((String) -> GesHandleAccess)? = nil,
        isUnknownType: ((String) -> Bool)? = nil
    ) -> Result<GesVerbTarget, GesVerbPathError> {
        // The fields of the path, each with its index, from the entry on.
        var steps: [(name: String, index: GesExpression?)] = []
        var current = path
        while true {
            var index: GesExpression?
            if case .selector(let target, let selector) = current.kind, selector.operation == "index" {
                index = selector.expressions[0]
                current = target
                guard case .member = current.kind else { return .failure(.init("A list index of a verb path follows a field, such as '@Stats(t).bins[3]'.")) }
            }
            guard case .member(let target, let name) = current.kind else { break }
            if name.utf8.first == UInt8(ascii: "@") { return .failure(.init("'.\(name)' belongs to the host; a verb changes record fields only.")) }
            steps.append((name, index))
            current = target
        }
        steps.reverse()
        let index = steps.last?.index
        let member = steps.last?.name

        let typeName: String
        var projection = ""
        var kind: GesVerbTargetKind = member == nil ? .entry : index == nil ? .field : .element
        let failure = GesVerbPathError("A verb path starts at a handle, such as '@Wave(id)' or a binding of a handle type.")
        var handle: GesExpression? = current
        switch current.kind {
        case .store(let storeName, let root, let part):
            typeName = GesAstValidator.trimmedHandleName(storeName)
            if root == nil { handle = nil }
            guard let storeType = handleTypes[typeName] else { break }
            let complete = root != nil && (storeType.part == nil) == (part == nil)
            if (part != nil && storeType.part == nil) || (member != nil && !complete) {
                return .failure(.init("A verb path starts at one entry, such as '\(storeName)(\(keyText(storeType)))'."))
            }
            if member == nil && !complete { kind = root == nil ? .store : .parts }
        case .name(let name):
            guard let declared = typeOf(name), declared.utf8.first == UInt8(ascii: "@"), !declared.utf8.contains(UInt8(ascii: "|")) else { return .failure(failure) }
            // A binding read through a projection changes the entry of its type, whether or not it passes a rule.
            typeName = GesHandleTypeNames.split(declared).name
            projection = GesHandleTypeNames.projection(declared)
        default:
            return .failure(failure)
        }

        guard let type = handleTypes[typeName] else { return .failure(.init("Handle type '@\(typeName)' is not declared.")) }
        let record: GesRecord
        if !type.isInternal {
            if let access = accessOf?(typeName), access == .readOnly || access == .cached {
                return .failure(
                    .init(
                        access == .cached
                            ? "'@\(typeName)' is a cache of a store that accepts no changes, so a transaction cannot change it."
                            : "'@\(typeName)' is read only for this host's scripts, so a transaction cannot change it."
                    )
                )
            }
            guard let external = externalRecord(type, path.location) else { return .failure(.init("'@\(typeName)' has no state, so a transaction cannot change it.")) }
            record = external
        } else if type === GesHandleType.conflict {
            record = conflictRecord(path.location)
        } else if let declared = types[type.stateName] {
            record = declared
        } else {
            return .failure(.init("'@\(typeName)' stores no record of the program."))
        }
        let viewed = projection.isEmpty ? nil : projection
        guard var member else { return .success(GesVerbTarget(kind: kind, type: type, record: record, handle: handle, field: nil, fieldIndex: -1, index: nil, projection: viewed)) }

        if !projection.isEmpty {
            guard let names = statePath(type, projection, steps[0].name) else {
                return .failure(.init("':\(projection)' has no field '\(steps[0].name)', so a verb through it cannot change it."))
            }
            // The names of the view end at the first field of the path, which keeps its index.
            steps.replaceSubrange(0..<1, with: names.enumerated().map { ($0.element, $0.offset == names.count - 1 ? steps[0].index : nil) })
            member = steps.last!.name
        }
        if steps.count > 1 {
            if !type.isInternal { return nested(type, record, current, steps, viewed) }
            if type !== GesHandleType.conflict { return nestedInternal(type, record, current, steps, types, isUnknownType) }
            return .failure(.init("'@Conflict' holds the host's parked conflicts; a transaction can only 'remove' its entries."))
        }

        guard let field = record.fields.last(where: { $0.name == member }) else { return .failure(.init("':\(record.name)' has no field '\(member)'.")) }
        // A field an `extend schema` block adds has no position both sides know, so a verb names it.
        let declared = type.isInternal ? nil : type.declaredStateFields
        guard let fieldIndex = declared.map({ $0.firstIndex(of: member) }) ?? canonicalFieldIndex(record, member) else { return nested(type, record, current, steps, viewed) }
        if index != nil && !field.isTypedList { return .failure(.init("'\(member)' is no bounded List, so it has no elements.")) }
        return .success(GesVerbTarget(kind: kind, type: type, record: record, handle: current, field: field, fieldIndex: fieldIndex, index: index, projection: viewed))
    }

    // The target of a verb at a place inside a field of an external type's state; an error when the state has no such place or it
    // lies in anything but records and the elements of Lists of records.
    private static func nested(
        _ type: GesHandleType,
        _ state: GesRecord,
        _ handle: GesExpression,
        _ steps: [(name: String, index: GesExpression?)],
        _ projection: String?
    ) -> Result<GesVerbTarget, GesVerbPathError> {
        var indexes: [GesExpression] = []
        var text = ""
        for (position, (name, index)) in steps.enumerated() {
            guard let record = type.stateRecord(at: steps[..<position].map(\.name)) else {
                return .failure(noRecord(steps[position - 1].name, name))
            }
            guard let found = record.fields.first(where: { $0.name == name }) else {
                return .failure(.init(record.computed.contains(name) ? "'\(name)' is computed by its record, so no verb sets it." : "':\(record.name)' has no field '\(name)'."))
            }
            let field = field(found, handle.location)
            if index != nil && !field.isTypedList { return .failure(.init("'\(name)' is no bounded List, so it has no elements.")) }
            text += (position == 0 ? "" : ".") + name
            if let index {
                text += "[]"
                indexes.append(index)
            }

            if position == steps.count - 1 {
                if let error = tooLong(steps.count + indexes.count) { return .failure(error) }
                return .success(
                    GesVerbTarget(
                        kind: index == nil ? .field : .element,
                        type: type,
                        record: state,
                        handle: handle,
                        field: field,
                        fieldIndex: -1,
                        index: index,
                        projection: projection,
                        path: text,
                        indexes: indexes
                    )
                )
            }
            if field.isTypedList && index == nil { return .failure(noElement(name, steps[position + 1].name)) }
        }
        preconditionFailure("A nested path has steps.")
    }

    // The target of a verb at a place inside a field of an internal store's entry. The path goes through records the program
    // defines, whose constructors make an absent one and keep its rules; a schema type of an external type has none.
    private static func nestedInternal(
        _ type: GesHandleType,
        _ state: GesRecord,
        _ handle: GesExpression,
        _ steps: [(name: String, index: GesExpression?)],
        _ types: [String: GesRecord],
        _ isUnknownType: ((String) -> Bool)?
    ) -> Result<GesVerbTarget, GesVerbPathError> {
        var record = state
        var records: [GesVerbStep] = []
        var indexes: [GesExpression] = []
        var text = ""
        for (position, (name, index)) in steps.enumerated() {
            guard let field = record.fields.last(where: { $0.name == name }) else { return .failure(.init("':\(record.name)' has no field '\(name)'.")) }
            if field.computed != nil { return .failure(.init("'\(name)' is computed by its record, so no verb sets it.")) }
            if index != nil && !field.isTypedList { return .failure(.init("'\(name)' is no bounded List, so it has no elements.")) }
            text += (position == 0 ? "" : ".") + name
            if let index {
                text += "[]"
                indexes.append(index)
            }

            if position == steps.count - 1 {
                if let error = tooLong(steps.count + indexes.count) { return .failure(error) }
                return .success(
                    GesVerbTarget(
                        kind: index == nil ? .field : .element,
                        type: type,
                        record: state,
                        handle: handle,
                        field: field,
                        fieldIndex: -1,
                        index: index,
                        path: text,
                        indexes: indexes,
                        steps: records
                    )
                )
            }
            let next = steps[position + 1].name
            let inner = types[field.elementType ?? field.type]
            if inner == nil, let isUnknownType, isUnknownType(field.elementType ?? field.type) { return .failure(.reported) }
            if field.isTypedList && index == nil { return .failure(noElement(name, next)) }
            guard let inner else { return .failure(noRecord(name, next)) }
            records.append(GesVerbStep(field: name, inList: index != nil, record: inner))
            record = inner
        }
        preconditionFailure("A nested path has steps.")
    }

    // The template of a refusal's place in the state of an external type (specs/Language.md#refusing-at-places), its names with
    // `[]` for each index, as a verb's place inside a field spells it; an error when the state has no such place, the place names
    // a computed field or goes through anything but records and single List elements, or it has too many parts.
    static func refusalTemplate(_ type: GesHandleType, _ place: [GesRefusalStep], _ location: GesSourceLocation) -> Result<String, GesVerbPathError> {
        guard type.stateRecord(at: []) != nil else { return .failure(.init("'@\(type.name)' has no state, so a refusal names no place in it.")) }
        var text = ""
        var parts = 0
        for (position, step) in place.enumerated() {
            guard let record = type.stateRecord(at: place[..<position].map(\.name)) else {
                return .failure(.init("'\(place[position - 1].name)' holds no record, so a refusal's place cannot go on to '\(step.name)'."))
            }
            guard let found = record.fields.first(where: { $0.name == step.name }) else {
                return .failure(
                    .init(
                        record.computed.contains(step.name)
                            ? "'\(step.name)' is computed by its record, so no change request writes it and no refusal names it."
                            : "':\(record.name)' has no field '\(step.name)'."
                    )
                )
            }
            let field = field(found, location)
            if step.index != nil && !field.isTypedList { return .failure(.init("'\(step.name)' is no bounded List, so it has no elements.")) }
            text += (position == 0 ? "" : ".") + step.name
            parts += step.index == nil ? 1 : 2
            if step.index != nil { text += "[]" }
            if position == place.count - 1 {
                let most = GesVerbPaths.maxParts
                return parts > most ? .failure(.init("A refusal's place has at most \(most) names and indexes of the state, and this one has \(parts).")) : .success(text)
            }
            if field.isTypedList && step.index == nil {
                return .failure(.init("'\(step.name)' is a List, so a refusal's place names one of its elements, such as '\(step.name)[1].\(place[position + 1].name)'."))
            }
        }
        preconditionFailure("A refusal's place has steps.")
    }

    private static func tooLong(_ parts: Int) -> GesVerbPathError? {
        let most = GesVerbPaths.maxParts
        return parts > most ? .init("A verb path has at most \(most) names and indexes of the state, and this one has \(parts).") : nil
    }

    private static func noRecord(_ field: String, _ next: String) -> GesVerbPathError { .init("'\(field)' holds no record, so a verb path cannot go on to '\(next)'.") }

    private static func noElement(_ field: String, _ next: String) -> GesVerbPathError {
        .init("'\(field)' is a List, so a verb path names one of its elements, such as '\(field)[1].\(next)'.")
    }

    // The names that lead from the state to what a field of a projection takes, through every projection between them; nil when
    // the projection has no such field.
    private static func statePath(_ type: GesHandleType, _ projection: String, _ member: String) -> [String]? {
        guard let view = type.findProjection(projection), let index = view.fields.firstIndex(where: { $0.name == member }) else { return nil }
        return view.projectionSources.last?.paths[index]
    }

    // The position of a field among all fields of the record in canonical key order, which is the order of a Record value.
    static func canonicalFieldIndex(_ record: GesRecord, _ field: String) -> Int { record.fields.count { GesText.scalarLess($0.name, field) } }

    // The record an external type's state reads as: its fields with their schema types, without rules, defaults or
    // constructor, which the host applies when the block commits. Nil for a type without a state.
    private static func externalRecord(_ type: GesHandleType, _ location: GesSourceLocation) -> GesRecord? {
        type.stateFieldTypes.map { fields in GesRecord(name: type.stateName, fields: fields.map { field($0, location) }, location: location) }
    }

    private static func field(_ field: (name: String, type: String, element: String?, bound: Int64, exact: Bool), _ location: GesSourceLocation) -> GesField {
        GesField(
            name: field.name,
            type: field.type,
            label: nil,
            minimum: nil,
            maximum: nil,
            computed: nil,
            fallback: nil,
            elementType: field.element,
            listBound: field.bound,
            listExact: field.exact,
            location: location
        )
    }

    // The fields of a parked conflict, which the host writes; scripts only read and remove its entries.
    private static func conflictRecord(_ location: GesSourceLocation) -> GesRecord {
        let fields: [(String, String)] = [
            ("author", "number"), ("base", "text"), ("current", "text"), ("entry", "text"), ("path", "text"), ("proposed", "text"), ("transaction", "number"),
        ]
        return GesRecord(
            name: GesHandleType.conflictTypeName,
            fields: fields.map { GesField(name: $0.0, type: $0.1, label: nil, minimum: nil, maximum: nil, computed: nil, fallback: nil, location: location) },
            location: location
        )
    }

    private static func keyText(_ type: GesHandleType) -> String { type.root == nil ? "id" : type.part == nil ? "root" : "root, part" }
}

// The message of a verb path that names no part of an internal store.
@_spi(Syntax) public struct GesVerbPathError: Error {
    // The path goes through a type that nothing declares, which is reported at the field.
    static let reported = GesVerbPathError("")

    @_spi(Syntax) public let message: String

    @_spi(Syntax) public init(_ message: String) { self.message = message }
}
