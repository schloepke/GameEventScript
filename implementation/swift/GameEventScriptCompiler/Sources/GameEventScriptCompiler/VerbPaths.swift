// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// What a verb of a transaction block changes (specs/Language.md#transactions).
enum GesVerbTargetKind {
    // One entry, written whole or removed.
    case entry
    // A top-level field of one entry.
    case field
    // One element of a bounded List field of one entry.
    case element
    // All parts of one root of a type with a part.
    case parts
    // All entries of a store.
    case store
}

// A resolved verb path: the store's type, the handle or store expression, the field and its index among the record's
// fields in canonical (sorted) order, and the element index.
struct GesVerbTarget {
    let kind: GesVerbTargetKind
    let type: GesHandleType
    let record: GesRecord
    let handle: GesExpression?
    let field: GesField?
    let fieldIndex: Int
    let index: GesExpression?
}

enum GesVerbPaths {
    // Resolves a path to its target, or an error message when the path does not name a part of a store this host may
    // write. A path starts at a handle, written `@X(key)` or a binding of that handle type, and goes through one top-level
    // field and at most one list index. An external type is writable unless `accessOf` marks it read only
    // (specs/Language.md#ownership); the host decides the rest when the block runs.
    static func resolve(
        _ path: GesExpression,
        _ typeOf: (String) -> String?,
        _ handleTypes: [String: GesHandleType],
        _ types: [String: GesRecord],
        _ accessOf: ((String) -> GesHandleAccess)? = nil
    ) -> Result<GesVerbTarget, GesVerbPathError> {
        var index: GesExpression?
        var member: String?
        var current = path
        if case .selector(let target, let selector) = current.kind, selector.operation == "index" {
            index = selector.expressions[0]
            current = target
            guard case .member = current.kind else { return .failure(.init("A list index of a verb path follows a field, such as '@Stats(t).bins[3]'.")) }
        }
        if case .member(let target, let name) = current.kind {
            member = name
            current = target
            if name.utf8.first == UInt8(ascii: "@") { return .failure(.init("'.\(name)' belongs to the host; a verb changes record fields only.")) }
        }

        let typeName: String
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
            var trimmed = Substring(GesAstValidator.trimmedHandleName(declared))
            while trimmed.last == "~" { trimmed = trimmed.dropLast() }
            typeName = String(trimmed)
        default:
            return .failure(failure)
        }

        guard let type = handleTypes[typeName] else { return .failure(.init("Handle type '@\(typeName)' is not declared.")) }
        let record: GesRecord
        if !type.isInternal {
            if let access = accessOf?(typeName), access == .readOnly {
                return .failure(.init("'@\(typeName)' is read only for this host's scripts, so a transaction cannot change it."))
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
        guard let member else { return .success(GesVerbTarget(kind: kind, type: type, record: record, handle: handle, field: nil, fieldIndex: -1, index: nil)) }

        guard let field = record.fields.last(where: { $0.name == member }) else { return .failure(.init("':\(record.name)' has no field '\(member)'.")) }
        let fieldIndex = canonicalFieldIndex(record, member)
        if index != nil && !field.isTypedList { return .failure(.init("'\(member)' is no bounded List, so it has no elements.")) }
        return .success(GesVerbTarget(kind: kind, type: type, record: record, handle: current, field: field, fieldIndex: fieldIndex, index: index))
    }

    // The position of a field among all fields of the record in canonical key order, which is the order of a Record value.
    static func canonicalFieldIndex(_ record: GesRecord, _ field: String) -> Int { record.fields.count { GesText.scalarLess($0.name, field) } }

    // The record an external type's state reads as: its fields with their schema types, without rules, defaults or
    // constructor, which the host applies when the block commits. Nil for a type without a state.
    private static func externalRecord(_ type: GesHandleType, _ location: GesSourceLocation) -> GesRecord? {
        guard let fields = type.stateFieldTypes else { return nil }
        return GesRecord(
            name: type.stateName,
            fields: fields.map {
                GesField(
                    name: $0.name,
                    type: $0.type,
                    label: nil,
                    minimum: nil,
                    maximum: nil,
                    computed: nil,
                    fallback: nil,
                    elementType: $0.element,
                    listBound: $0.bound,
                    listExact: $0.exact,
                    location: location
                )
            },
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
struct GesVerbPathError: Error {
    let message: String

    init(_ message: String) { self.message = message }
}
