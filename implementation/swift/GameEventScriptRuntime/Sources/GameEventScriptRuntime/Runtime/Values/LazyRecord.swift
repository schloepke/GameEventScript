// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The state of a lazy Record (specs/PublicApi.md#lazy-records): its immutable source, the values of the fields it keeps
// and, once a whole-record use needs it, the full map. A field read reads one field by index; cached and nested fields
// are kept after their first read. Like every value, a lazy Record belongs to one serial host at a time, so the kept
// values need no lock. Building the full map charges the handler whose host last received the Record
// (specs/HostRuntime.md#lazy-records).
final class GesLazyRecord: GesValue.Payload {
    // The depth of nested values a field read walks to find lazy Records whose charges go to this one's root.
    private static let adoptDepth = 64

    let source: any GesRecordSource
    let shape: GesRecordShape
    // The number of present fields, as the source reports it.
    let count: Int
    private var builtMap: GesValueMap?
    // Kept fields; nil until read, Nothing for an absent field.
    private var cells: [GesValue?]?
    // The lazy Record whose field holds this one, or that this one projects; the root's target is charged for all of them.
    // Weak, because the parent keeps this Record in its cells; a projected Record keeps its parent through its source.
    private weak var parent: GesLazyRecord?
    // The budget of the host that last delivered the root to a handler; the budget holds no value, so this forms no cycle.
    private var target: GesRuntimeBudget?

    init(source: any GesRecordSource, shape: GesRecordShape, count: Int) {
        self.source = source
        self.shape = shape
        self.count = count
    }

    var map: GesValueMap { builtMap ?? materialize() }

    // The nesting word of the Record: one level above its deepest nested field, with the handle bit when a handle or
    // nested field holds a handle. Reads exactly the fields the shape reads at creation.
    func word() -> UInt64 {
        guard shape.readsAtCreation else { return 1 }
        var fields: [GesValue] = []
        for (index, kind) in shape.fieldKinds.enumerated() where kind == .handle || kind == .nested { fields.append(readField(index)) }
        return UInt64(bitPattern: GesValue.containerDepth(fields))
    }

    // One field by declared index, Nothing when absent: plain and handle fields from the source, the others kept.
    @inline(__always)
    func readField(_ index: Int) -> GesValue {
        let kind = shape.fieldKinds[index]
        if kind == .plain || kind == .handle { return source.field(index) }
        return kept(index, kind)
    }

    private func kept(_ index: Int, _ kind: GesRecordFieldKind) -> GesValue {
        if cells == nil { cells = Array(repeating: nil, count: shape.fieldCount) }
        if let cell = cells![index] { return cell }
        let value = source.field(index)
        if kind == .nested { adopt(value, 0) }
        cells![index] = value
        return value
    }

    // One field by name, Nothing when absent or undeclared.
    func field(named name: String) -> GesValue {
        guard let index = shape.index(of: name) else { return .nothing }
        return readField(index)
    }

    // Lets the root of this Record charge the lazy Records that a nested field holds.
    private func adopt(_ value: GesValue, _ depth: Int) {
        if depth > Self.adoptDepth { return }
        switch value.kind {
        case .record:
            if let child = value.lazyRecord {
                if child.parent == nil && child !== self && !isDescendant(of: child) { child.parent = self }
            } else {
                for field in value.asMap!.values { adopt(field, depth + 1) }
            }
        case .list:
            for item in value.asList { adopt(item, depth + 1) }
        case .map:
            for entry in value.asMap!.values { adopt(entry, depth + 1) }
        default:
            break
        }
    }

    // Makes a new Record charge the root of `parent`, as a projection of `parent` does; set once, before the Record is shared.
    func chargeTo(_ parent: GesLazyRecord) {
        if self.parent == nil && parent !== self && !parent.isDescendant(of: self) { self.parent = parent }
    }

    private func isDescendant(of record: GesLazyRecord) -> Bool {
        var current = parent
        while let next = current {
            if next === record { return true }
            current = next.parent
        }
        return false
    }

    private var root: GesLazyRecord {
        var root = self
        while let parent = root.parent { root = parent }
        return root
    }

    // Charges the handlers of `budget` for building this Record's map, and the maps of the lazy Records its fields hold.
    func target(_ budget: GesRuntimeBudget) {
        let root = root
        if root.target !== budget { root.target = budget }
    }

    private func materialize() -> GesValueMap {
        let order = shape.canonicalOrder
        var keys: [String] = []
        var values: [GesValue] = []
        keys.reserveCapacity(count)
        values.reserveCapacity(count)
        for position in order.indices {
            let index = order[position]
            let value = readField(index)
            if value.isNothing { continue }
            let kind = shape.fieldKinds[index]
            if kind == .plain || kind == .cached, value.kind == .list || value.kind == .map || value.kind == .record || value.kind == .message || value.kind == .handle {
                preconditionFailure("The record source of :\(shape.typeName) gives a container or handle for the \(kind) field '\(shape.fieldNames[index])'.")
            }
            keys.append(shape.canonicalNames[position])
            values.append(value)
        }
        precondition(values.count == count, "The record source of :\(shape.typeName) reports \(count) present fields but gives \(values.count).")
        let map = keys.count == order.count ? GesValueMap(canonicalKeys: shape.canonicalNames, values: values) : GesValueMap(canonicalKeys: keys, values: values)
        root.target?.chargeRecordFields(order.count)
        builtMap = map
        return map
    }
}
