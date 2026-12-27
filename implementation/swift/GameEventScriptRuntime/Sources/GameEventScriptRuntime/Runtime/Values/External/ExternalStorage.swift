// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

final class GesExternalStorage: GesValue.Payload, Hashable {
    let value: any GesExternalValue
    let definition: GesExternalTypeDefinition

    init(value: any GesExternalValue) {
        self.value = value
        definition = value.definition
    }

    // GES's own geometry values never change, so they compare and hash by content; every other external value is itself only.
    static func == (lhs: GesExternalStorage, rhs: GesExternalStorage) -> Bool {
        if lhs === rhs { return true }
        switch (lhs.value, rhs.value) {
        case (let left as GesGeometryLibrary.BoxValue, let right as GesGeometryLibrary.BoxValue): return left.unit == right.unit && left.box == right.box
        case (let left as GesGeometryLibrary.PolyValue, let right as GesGeometryLibrary.PolyValue): return left.unit == right.unit && left.poly == right.poly
        case (let left as GesGeometryLibrary.DiscValue, let right as GesGeometryLibrary.DiscValue): return left.unit == right.unit && left.disc == right.disc
        default: return false
        }
    }

    func hash(into hasher: inout Hasher) {
        switch value {
        case let box as GesGeometryLibrary.BoxValue: hasher.combine(box.box)
        case let poly as GesGeometryLibrary.PolyValue: hasher.combine(poly.poly)
        case let disc as GesGeometryLibrary.DiscValue: hasher.combine(disc.disc)
        default: hasher.combine(ObjectIdentifier(self))
        }
    }

    // Whether the value is one of GES's own geometry values, which are data: immutable and complete in themselves.
    static func isGeometry(_ value: any GesExternalValue) -> Bool {
        value is GesGeometryLibrary.BoxValue || value is GesGeometryLibrary.PolyValue || value is GesGeometryLibrary.DiscValue
    }

    func field(_ name: String) throws -> GesValue? {
        guard let field = definition.fields.first(where: { GesText.scalarEqual($0.name, name) }) else { return nil }
        return try read(field)
    }

    // Runs every getter in declaration order, so the first failure is deterministic, and keeps nothing.
    func map() throws -> GesValueMap {
        let fields = definition.fields
        var values = [GesValue](repeating: .nothing, count: fields.count)
        var absent: [Bool]?
        for index in fields.indices {
            let position = definition.canonicalPositions[index]
            if let value = try read(fields[index]) {
                values[position] = value
            } else {
                if absent == nil { absent = [Bool](repeating: false, count: fields.count) }
                absent![position] = true
            }
        }
        guard let absent else { return GesValueMap(canonicalKeys: definition.canonicalKeys, values: values) }
        var presentKeys: [String] = []
        var presentValues: [GesValue] = []
        for index in fields.indices where !absent[index] {
            presentKeys.append(definition.canonicalKeys[index])
            presentValues.append(values[index])
        }
        return GesValueMap(canonicalKeys: presentKeys, values: presentValues)
    }

    private func read(_ field: GesExternalTypeFieldDefinition) throws -> GesValue? {
        let source: GesValue?
        do { source = try value.field(field.name) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
            throw GesRuntimeError(diagnostic: .init(phase: .runtime, code: "runtime.externalFieldAccessFailed", symbol: definition.name + "." + field.name, technicalDetails: String(describing: error)))
        }
        guard let source else { return nil }
        if GesHandleStates.holdsRef(source) { throw GesHandleStates.unresolvedRefFault(definition.name + "." + field.name) }
        return GesExternalTypeNames.coerce(source, kind: field.kind, unit: field.unit)
    }
}
