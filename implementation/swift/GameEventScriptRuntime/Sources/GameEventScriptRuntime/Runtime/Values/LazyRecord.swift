// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The state of a lazy Record (specs/PublicApi.md#lazy-records): its immutable source, the values of the fields it keeps
// and, once a whole-record use needs it, the full map. A field read reads one field by index; cached and nested fields
// are kept after their first read. Like every value, a lazy Record belongs to one serial host at a time, so the kept
// values need no lock. Building the full map charges the handler whose host last received the Record or a lazy Record
// holding it (specs/HostRuntime.md#lazy-records).
final class GesLazyRecord: GesValue.Payload {
    // The depth of nested values a field read walks to find lazy Records whose charges go to this one's holders.
    private static let adoptDepth = 64
    // The most Records a walk over the holders visits; beyond it a charge is dropped and a holder is not added.
    private static let holderVisits = 1024

    let source: any GesRecordSource
    let shape: GesRecordShape
    private var builtMap: GesValueMap?
    // Kept fields; nil until read, Nothing for an absent field.
    private var cells: [GesValue?]?
    // The lazy Records whose fields hold this one, or that this one projects. A build charges the first running target among
    // this Record and all its holders, transitively. Weak, because a holder keeps this Record in its cells; a projected Record
    // keeps its parent through its source. Declared beside the 32-bit count, so both take the 16 bytes of two words.
    private var holders = Holders.none
    private let presentCount: Int32
    // The budget of the host that last delivered this Record to a handler; the budget holds no value, so this forms no cycle.
    private var target: GesRuntimeBudget?

    private struct Holder {
        weak var record: GesLazyRecord?
    }

    private enum Holders {
        case none
        case one(Holder)
        case several([Holder])
    }

    init(source: any GesRecordSource, shape: GesRecordShape, count: Int) {
        self.source = source
        self.shape = shape
        presentCount = Int32(count)
    }

    // The number of present fields, as the source reports it.
    var count: Int { Int(presentCount) }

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

    // Lets the targets of this Record and its holders charge the lazy Records that a nested field holds.
    private func adopt(_ value: GesValue, _ depth: Int) {
        if depth > Self.adoptDepth { return }
        switch value.kind {
        case .record:
            if let child = value.lazyRecord {
                child.addHolder(self)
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

    // Makes a new Record charge the targets of `parent`, as a projection of `parent` does.
    func chargeTo(_ parent: GesLazyRecord) { addHolder(parent) }

    // Adds a Record that holds this one, unless it already does or the link would close a cycle.
    private func addHolder(_ holder: GesLazyRecord) {
        if holder === self { return }
        switch holders {
        case .none:
            break
        case .one(let existing):
            if existing.record === holder { return }
        case .several(let existing):
            for entry in existing where entry.record === holder { return }
        }
        var visits = Self.holderVisits
        if holder.reaches(self, &visits) || visits < 0 { return }
        switch holders {
        case .none:
            holders = .one(Holder(record: holder))
        case .one(let existing):
            holders = existing.record == nil ? .one(Holder(record: holder)) : .several([existing, Holder(record: holder)])
        case .several(let existing):
            holders = .several(existing + [Holder(record: holder)])
        }
    }

    // Whether `record` is one of the holders of this Record, transitively.
    private func reaches(_ record: GesLazyRecord, _ visits: inout Int) -> Bool {
        var current = self
        while true {
            visits -= 1
            if visits < 0 { return false }
            switch current.holders {
            case .none:
                return false
            case .one(let holder):
                guard let next = holder.record else { return false }
                if next === record { return true }
                current = next
            case .several(let list):
                for holder in list {
                    guard let held = holder.record else { continue }
                    if held === record || held.reaches(record, &visits) { return true }
                }
                return false
            }
        }
    }

    // A host that delivers the Record to a handler becomes the one its full map, and those of the lazy Records it holds,
    // are charged to.
    func target(_ budget: GesRuntimeBudget) {
        if target !== budget { target = budget }
    }

    // Charges the first target among `record` and its holders whose host is running a script handler.
    private static func charge(_ record: GesLazyRecord, _ fields: Int, _ visits: inout Int) -> Bool {
        var current = record
        while true {
            visits -= 1
            if visits < 0 { return false }
            if current.target?.chargeRecordFields(fields) == true { return true }
            switch current.holders {
            case .none:
                return false
            case .one(let holder):
                guard let next = holder.record else { return false }
                current = next
            case .several(let list):
                for holder in list {
                    if let held = holder.record, charge(held, fields, &visits) { return true }
                }
                return false
            }
        }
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
        var visits = Self.holderVisits
        _ = Self.charge(self, order.count, &visits)
        builtMap = map
        return map
    }
}
