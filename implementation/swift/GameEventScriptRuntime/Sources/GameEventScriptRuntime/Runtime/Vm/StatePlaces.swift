// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Reads and writes the value at a change path of an entry's state (specs/HostRuntime.md#change-paths). A write copies the
// records and Lists on the path, once each, and never changes a value that something else holds.
enum GesStatePlaces {
    // Why a state of the schema can have no such place: #fieldRule for a name the record there lacks and for a path through
    // anything but a record or one element of a List of records, #typeMismatch for one that goes on below an index of a field
    // that is no List; none for a place the schema has. Whether the last step names an element is the value's to decide.
    static func missing(_ start: GesResolvedDeclaration, _ path: GesChangePath) -> GesTransactionReason {
        var place: GesResolvedField?
        return missing(start, path, &place)
    }

    // The same, with the field the last step of a place names.
    static func missing(_ start: GesResolvedDeclaration, _ path: GesChangePath, _ place: inout GesResolvedField?) -> GesTransactionReason {
        var schema = start
        for position in 0...path.lastStep {
            let step = path.step(position)
            guard let field = field(schema, step.name) else { return .fieldRule }
            if position == path.lastStep {
                place = field
                return .none
            }
            guard field.alternatives.count == 1 else { return .fieldRule }
            var type = field.alternatives[0]
            if step.index > 0 {
                if type.kind != .list { return .typeMismatch }
                guard let element = type.element, element.count == 1 else { return .fieldRule }
                type = element[0]
            }
            guard type.kind == .reference, let next = type.reference, next.kind == .schema else { return .fieldRule }
            schema = next
        }
        return .none
    }

    // The types of what a `set` or `append` at a place writes, the entry's state included: the element of its List below an index and
    // for an append. Nil for a place without any.
    static func types(_ schema: GesResolvedDeclaration, _ path: GesChangePath, append: Bool) -> [GesResolvedType]? {
        if path.isEntry { return [GesResolvedType(kind: .reference, unit: .none, tags: nil, max: nil, element: nil, constraints: GesResolvedConstraints(), axes: nil, reference: schema, referenceName: schema.name, offset: 0)] }
        var field: GesResolvedField?
        _ = missing(schema, path, &field)
        if !append && path.step(path.lastStep).index == 0 { return field?.alternatives }
        return field?.alternatives.first { $0.kind == .list }?.element
    }

    // The value at a place whose only index is its last step, as the base path of every path is; Nothing when the state holds
    // none there. Below the state's own fields a left-out field reads as its default.
    static func read(_ start: GesResolvedDeclaration, _ state: GesValue, _ path: GesChangePath) -> GesValue {
        guard !state.isNothing, let name = path.name else { return state }
        var schema = start
        var value = state.asMap?.get(name) ?? .nothing
        if path.isNested {
            for position in 1...path.lastStep {
                guard let fields = value.asMap else { return .nothing }
                schema = field(schema, path.step(position - 1).name)!.alternatives[0].reference!
                value = held(schema, field(schema, path.step(position).name)!, fields)
            }
        }

        let index = path.step(path.lastStep).index
        if index == 0 { return value }
        guard value.valueKind == .list else { return .nothing }
        let items = value.asList
        return index <= items.count ? items[index - 1] : .nothing
    }

    // Applies a verb at a nested path, which `missing` accepted, to the value of its top-level field; returns whether it wrote
    // one. A verb that cannot apply rejects the block.
    static func write(_ storage: GesStorage, _ schema: GesResolvedDeclaration, _ slot: inout GesValue, _ path: GesChangePath, _ verb: GesChangeVerb, _ operand: GesValue) -> Bool {
        write(storage, field(schema, path.name!)!, &slot, path, 0, verb, operand)
    }

    private static func write(
        _ storage: GesStorage,
        _ field: GesResolvedField,
        _ slot: inout GesValue,
        _ path: GesChangePath,
        _ position: Int,
        _ verb: GesChangeVerb,
        _ operand: GesValue
    ) -> Bool {
        let type = field.alternatives[0]
        let index = path.step(position).index
        // A field set to Nothing is left out, so that the schema gives it its default.
        if position == path.lastStep {
            let bound = field.alternatives.count == 1 && type.kind == .list ? type.max ?? .max : .max
            return apply(storage, &slot, index, verb, operand, bound, .nothing, field)
        }
        if index == 0 { return writeInto(storage, type.reference!, &slot, path, position + 1, verb, operand) }
        guard let element = GesVirtualMachine.elementIndex(storage, slot, .integer(Int64(index))) else { return false }
        var copy = slot.listValue!
        if !writeInto(storage, type.element![0].reference!, &copy[element], path, position + 1, verb, operand) { return false }
        slot = .list(copy)
        return true
    }

    // Applies a verb at a nested path to the value of a field in an internal store, whose records are those of the Program: they
    // hold each of their fields, and one the verb sets to Nothing takes the value of the default record.
    static func write(
        _ storage: GesStorage,
        _ place: GesStoredPlace,
        _ slot: inout GesValue,
        _ path: GesChangePath,
        _ position: Int,
        _ verb: GesChangeVerb,
        _ operand: GesValue,
        _ fallback: GesValue
    ) -> Bool {
        let index = path.step(position).index
        if position == path.lastStep { return apply(storage, &slot, index, verb, operand, place.bound, fallback) }
        if index == 0 { return writeInto(storage, place, &slot, path, position + 1, verb, operand) }
        guard let element = GesVirtualMachine.elementIndex(storage, slot, .integer(Int64(index))) else { return false }
        var copy = slot.listValue!
        if !writeInto(storage, place, &copy[element], path, position + 1, verb, operand) { return false }
        slot = .list(copy)
        return true
    }

    private static func writeInto(
        _ storage: GesStorage,
        _ place: GesStoredPlace,
        _ record: inout GesValue,
        _ path: GesChangePath,
        _ position: Int,
        _ verb: GesChangeVerb,
        _ operand: GesValue
    ) -> Bool {
        let created = place.records[position - 1]
        if record.isNothing {
            if !creates(storage, path, position, verb, operand) { return false }
            record = created
        }

        let name = path.step(position).name
        guard let typeName = record.customTypeName, typeName == created.customTypeName, let fields = record.asMap, let fallback = created.asMap?.get(name) else {
            return rejected(storage, .typeMismatch)
        }
        var value = fields.get(name) ?? .nothing
        if !write(storage, place, &value, path, position, verb, operand, fallback) { return false }
        record = .record(typeName: typeName, fields: fields.withField(name, value))
        return true
    }

    // Whether a verb creates the absent record its path goes on into at the step. One that only takes something away does not,
    // and removeFirst rejects the block; an element the path names below is missing anyway.
    private static func creates(_ storage: GesStorage, _ path: GesChangePath, _ position: Int, _ verb: GesChangeVerb, _ operand: GesValue) -> Bool {
        if entersElement(path, position) { return true }
        if verb == .removeFirst { return rejected(storage, .indexOutOfBounds) }
        return verb != .set || !operand.clears
    }

    // Writes below a record, which is created with its defaults when it is absent, unless the verb only takes something away.
    private static func writeInto(
        _ storage: GesStorage,
        _ schema: GesResolvedDeclaration,
        _ record: inout GesValue,
        _ path: GesChangePath,
        _ position: Int,
        _ verb: GesChangeVerb,
        _ operand: GesValue
    ) -> Bool {
        var target = record
        if target.isNothing {
            if !creates(storage, path, position, verb, operand) { return false }
            target = created(schema)
        }

        guard let fields = target.asMap, !fields.hasHandleKeys else { return rejected(storage, .fieldRule) }
        let field = field(schema, path.step(position).name)!
        var value = held(schema, field, fields)
        if !write(storage, field, &value, path, position, verb, operand) { return false }
        let written = fields.with(field.name, value)
        record = target.customTypeName.map { .record(typeName: $0, fields: written) } ?? .map(written)
        return true
    }

    // Applies a verb to a field's value or to one element of its List; returns whether it wrote the value, which is always a
    // new one. `bound` is the most elements an append may leave, `fallback` the value a field set to Nothing takes; `field` is the
    // schema's field of an external store, whose date and time places cast what `set` and `append` write.
    static func apply(
        _ storage: GesStorage,
        _ slot: inout GesValue,
        _ index: Int,
        _ verb: GesChangeVerb,
        _ written: GesValue,
        _ bound: Int64,
        _ fallback: @autoclosure () -> GesValue,
        _ field: GesResolvedField? = nil
    ) -> Bool {
        var operand = written
        if !castTemporal(storage, field, index, verb, &operand) { return false }
        if index > 0 {
            guard let position = GesVirtualMachine.elementIndex(storage, slot, .integer(Int64(index))) else { return false }
            var copy = slot.listValue!
            if verb == .set {
                if operand.clears { return rejected(storage, .typeMismatch) }
                copy[position] = operand
            } else if !combine(storage, verb, &copy[position], operand, -1) {
                return false
            }
            slot = .list(copy)
            return true
        }

        switch verb {
        case .set:
            slot = operand.clears ? fallback() : operand
            return true
        case .append, .removeFirst:
            if slot.kind != .list && !slot.isNothing { return rejected(storage, .typeMismatch) }
            var items = slot.listValue ?? []
            if verb == .append {
                if operand.clears { return rejected(storage, .typeMismatch) }
                if Int64(items.count) >= bound { return rejected(storage, .indexOutOfBounds) }
                items.append(operand)
            } else {
                if items.isEmpty { return rejected(storage, .indexOutOfBounds) }
                items.removeFirst()
            }
            slot = .list(items)
            return true
        default:
            break
        }

        guard var copy = slot.listValue else { return combine(storage, verb, &slot, operand, -1) }
        for at in copy.indices where !combine(storage, verb, &copy[at], operand, at) { return false }
        slot = .list(copy)
        return true
    }

    // The operand a `set` or `append` writes at a date or time place of a schema, cast to the place's type
    // (specs/Language.md#transactions): Text in another form or a value of another kind rejects the block as a type mismatch, and
    // Nothing stays Nothing. Returns false when it rejects.
    static func castTemporal(_ storage: GesStorage, _ field: GesResolvedField?, _ index: Int, _ verb: GesChangeVerb, _ operand: inout GesValue) -> Bool {
        guard let field, !operand.isNothing, verb == .set || verb == .append, field.alternatives.count == 1 else { return true }
        var type = field.alternatives[0]
        if index > 0 || verb == .append {
            guard type.kind == .list, let element = type.element, element.count == 1 else { return true }
            type = element[0]
        }
        if !type.kind.isTemporal { return true }
        let cast = GesTemporalOperations.cast(operand, GesSchemaValues.valueKind(type.kind))
        if cast.isNothing { return rejected(storage, .typeMismatch) }
        operand = cast
        return true
    }

    // Combines one number, the element from 0 of a List or the whole place, with the operand. A result that is no number rejects the
    // block with #invalidMath, whose place the caller of write or apply names (GesStorage.placeFailure).
    private static func combine(_ storage: GesStorage, _ verb: GesChangeVerb, _ number: inout GesValue, _ operand: GesValue, _ element: Int) -> Bool {
        switch GesVirtualMachine.combine(changeOperator(verb), &number, operand) {
        case .mismatch: return rejected(storage, .typeMismatch)
        case .notANumber:
            storage.rejectInvalidMath(element)
            return false
        case .changed: return true
        }
    }

    private static func changeOperator(_ verb: GesChangeVerb) -> GesTransactionOperator {
        switch verb {
        case .add: .add
        case .subtract: .subtract
        case .scale: .scale
        case .raise: .raise
        default: .lower
        }
    }

    private static func rejected(_ storage: GesStorage, _ reason: GesTransactionReason) -> Bool {
        storage.reject(reason)
        return false
    }

    private static func field(_ schema: GesResolvedDeclaration, _ name: String) -> GesResolvedField? {
        schema.fields.first { GesText.scalarEqual($0.name, name) }
    }

    // The value of a record's field as the schema completes it: its default when the record leaves it out.
    private static func held(_ schema: GesResolvedDeclaration, _ field: GesResolvedField, _ fields: GesValueMap) -> GesValue {
        GesSchemaValues.heldState(schema, field, fields).map { GesSchemaValues.fillState(field, $0) } ?? .nothing
    }

    // A new record with the literal defaults of its schema; the check of the record rules completes the others.
    private static func created(_ schema: GesResolvedDeclaration) -> GesValue {
        let entries = schema.fields.map { GesMapEntry(key: $0.name, value: GesSchemaValues.literalDefault($0)) }
        return .record(typeName: schema.name, fields: GesValueMap(entries.filter { !$0.value.isNothing }))
    }

    // Whether the path names an element at the step or below it.
    private static func entersElement(_ path: GesChangePath, _ position: Int) -> Bool {
        (position...path.lastStep).contains { path.step($0).index > 0 }
    }
}
