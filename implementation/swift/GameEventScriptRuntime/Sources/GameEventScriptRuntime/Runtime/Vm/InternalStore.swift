// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The entry's field a verb's path starts at, the default records on the path, from the outside in, which the constructors of the
// Program build without arguments, and the most elements the List at its end may hold.
struct GesStoredPlace {
    let field: Int
    let records: [GesValue]
    let bound: Int64
}

// The host's storage of one internal handle type (specs/Language.md#stores, specs/HostRuntime.md#internal-stores): the
// keys in key order with one column per field in canonical field order, the revision and the logical bytes of each
// entry. It answers state reads as the type's resolver, so reads take the same path as every other handle type.
final class GesInternalStore: GesHandleResolver {
    private static let initialCapacity = 8

    private var keys: [GesHandle?] = []
    private var revisions: [Int64] = []
    // The type's revision counter: every change takes its next value (specs/HostRuntime.md#internal-stores).
    private var revision: Int64 = 0
    private var entryByteCounts: [Int64] = []
    private var columns: [[GesValue]] = []
    // The Record of each entry, built at its first read after a change; Nothing until then.
    private var records: [GesValue] = []
    // The state of each entry as a script reads it, computed fields included, and its key with its revision where the type is
    // versioned: built at the first native read or resolve after a change (specs/HostRuntime.md#reading-the-storage).
    private var states: [GesValue] = []
    private var stored: [GesHandle?] = []
    private var fieldNames: [String] = []
    private(set) var defaults: [GesValue] = []
    // The element bound of each list field of an external store's schema; 0 for none.
    private var listBounds: [Int64] = []
    // What the store knows of the places its Programs' verbs write inside a field, by the path's text.
    private var places: [String: GesStoredPlace] = [:]
    // The computed fields of the schemas an external store's state reaches, by name, which a resolved state carries and the
    // stored fields leave out; nil when none has any.
    private var computed: [String: [GesSchemaComputedFieldInfo]]?

    // Whether a schema the state reaches computes fields, which a script's read of a state adds.
    var hasComputed: Bool { computed != nil }

    let type: GesHandleType
    // The canonical hash of the declaration the store was created for; a Program that declares the type again must match it.
    let hash: UInt64
    // The bytes of one entry with full lists that the declaration's StoreType binding carries; 0 for an external type.
    let maxEntryBytes: Int64
    private(set) var count = 0
    // Whether a report batch of the native source has been applied; a read-only source prints nothing before.
    var reported = false
    // The deferred sends that watch the store.
    var watchers = 0
    // The distinct targets of the store that subscriptions hold (specs/HostRuntime.md#subscriptions).
    var subscriptions = 0
    // The native listeners of the store's changes in registration order (specs/HostRuntime.md#store-listeners).
    var listeners: [any GesStoreListener] = []
    // Counts the changes of the entries, so that a native enumeration notices one (specs/HostRuntime.md#reading-the-storage).
    private(set) var stamp = 0
    // Whether the host enforces leases on the type's entries, which end with them.
    var leased = false
    // Whether a commit records the store's events: while a send watches it, a listener hears it or leases end with its entries.
    var recordsEvents: Bool { watchers > 0 || !listeners.isEmpty || leased }
    // The logical bytes of all entries.
    private(set) var bytes: Int64 = 0
    // Whether the store knows its fields and defaults, which the first block that writes it passes once.
    private(set) var hasDefaults = false

    // The native source of an external type, or nil when the host stores the entries itself.
    let source: (any GesHandleResolver)?
    // Whether the host's blocks may change the store: its own storage or a writable native source.
    let writable: Bool

    // The place of a verb inside a field, or nil before the Program recorded its default records.
    func place(_ path: String) -> GesStoredPlace? { places[path] }

    func setPlace(_ path: String, _ place: GesStoredPlace) { places[path] = place }

    init(type: GesHandleType, hash: UInt64, entryBytes: Int64) {
        self.type = type
        self.hash = hash
        maxEntryBytes = entryBytes
        source = nil
        writable = true
    }

    // The fields of `@Conflict` in canonical order (specs/Language.md#parked-conflicts).
    static let conflictFields = ["author", "base", "current", "entry", "path", "proposed", "transaction"]

    // The host's built-in `@Conflict` store, whose fields are fixed and default to nothing.
    static func conflicts() -> GesInternalStore {
        let store = GesInternalStore(type: .conflict, hash: 0, entryBytes: 0)
        store.fieldNames = conflictFields
        store.defaults = [GesValue](repeating: .nothing, count: conflictFields.count)
        store.listBounds = [Int64](repeating: 0, count: conflictFields.count)
        store.columns = [[GesValue]](repeating: [], count: conflictFields.count)
        store.hasDefaults = true
        return store
    }

    // The store of an external type (specs/HostRuntime.md#sources): the host's own storage when the source is nil, else
    // the shadow of a native source, which holds only the entries a running block touches. Its fields are the state
    // schema's fields in canonical order, with their literal defaults.
    init(type: GesHandleType, source: (any GesHandleResolver)?, writable: Bool) {
        self.type = type
        hash = 0
        maxEntryBytes = 0
        self.source = source
        self.writable = source == nil || writable
        let schema = type.resolved.state!
        let names = schema.fields.map(\.name).sorted(by: GesText.scalarLess)
        fieldNames = names
        defaults = names.map { name in GesSchemaValues.literalDefault(schema.fields.first { $0.name == name }!) }
        listBounds = names.map { name in
            let alternatives = schema.fields.first { $0.name == name }!.alternatives
            return alternatives.count == 1 && alternatives[0].kind == .list ? alternatives[0].max ?? 0 : 0
        }
        computed = Self.reachedComputed(type, schema)
        columns = [[GesValue]](repeating: [], count: names.count)
        hasDefaults = true
    }

    // Whether the store holds an external type, whose entries the commit checks against the state schema.
    var external: Bool { !type.isInternal }

    // Whether the store is the read-only shadow of an authoritative source, which scripts read but cannot change.
    var readOnly: Bool { !writable }

    var fieldCount: Int { fieldNames.count }

    func fieldName(_ field: Int) -> String { fieldNames[field] }

    // The field's index in canonical order, or -1.
    func fieldIndex(_ name: String) -> Int { fieldNames.firstIndex { GesText.scalarEqual($0, name) } ?? -1 }

    // The state schema's field at a canonical index of an external store; nil for an internal one, whose Program casts.
    func stateField(_ field: Int) -> GesResolvedField? {
        guard external else { return nil }
        return type.resolved.state!.fields.first { GesText.scalarEqual($0.name, fieldNames[field]) }
    }

    // The most elements an append may leave in a list field; Int64.max without a bound.
    func listBound(_ field: Int) -> Int64 { field < listBounds.count && listBounds[field] > 0 ? listBounds[field] : Int64.max }

    func key(_ slot: Int) -> GesHandle { keys[slot]! }

    func revision(_ slot: Int) -> Int64 { revisions[slot] }

    // The latest value of the type's revision counter.
    var lastRevision: Int64 { revision }

    func entryBytes(_ slot: Int) -> Int64 { entryByteCounts[slot] }

    func field(_ slot: Int, _ field: Int) -> GesValue { columns[field][slot] }

    // Learns the fields and their defaults from the Record the type's constructor builds without arguments.
    func setDefaults(_ record: GesValue) {
        guard !hasDefaults, record.kind == .record, let map = record.asMap else { return }
        var names: [String] = []
        var values: [GesValue] = []
        names.reserveCapacity(map.length)
        values.reserveCapacity(map.length)
        for index in 0..<map.length {
            names.append(map.key(at: index))
            values.append(map.value(at: index))
        }
        fieldNames = names
        defaults = values
        columns = [[GesValue]](repeating: [GesValue](repeating: .nothing, count: keys.count), count: names.count)
        hasDefaults = true
    }

    // The store of the type's root when the host's own storage keeps both and an entry needs its root: an attached type or a
    // keyed one with `on remove cascade` or `on remove restrict`
    // (specs/HostRuntime.md#entries-and-their-root). Nil for every other store, whose entries the root does not concern.
    weak var rootStore: GesInternalStore?

    // The stores whose `rootStore` this is, by type name.
    var dependents: [GesInternalStore] = []

    // The first slot whose key has an id that is not before the given one: the start of the entries of a root with that id.
    func findId(_ id: GesValue) -> Int {
        var low = 0
        var high = count
        while low < high {
            let middle = Int(UInt(bitPattern: low + high) >> 1)
            if GesHandle.compareKey(keys[middle]!.id, id) < 0 { low = middle + 1 } else { high = middle }
        }
        return low
    }

    // Whether the slot holds an entry with the id.
    func hasId(_ slot: Int, _ id: GesValue) -> Bool { slot < count && GesHandle.keyEquals(keys[slot]!.id, id) }

    // The slot of the key, or the bitwise complement of the slot it would take.
    func find(_ key: GesHandle) -> Int {
        var low = 0
        var high = count - 1
        while low <= high {
            let middle = Int(UInt(bitPattern: low + high) >> 1)
            let comparison = GesHandle.compare(keys[middle]!, key)
            if comparison == 0 { return middle }
            if comparison < 0 { low = middle + 1 } else { high = middle - 1 }
        }
        return ~low
    }

    // Inserts a key at the slot `find` gave for it, with the default fields.
    @discardableResult
    func insert(_ slot: Int, _ key: GesHandle) -> Int {
        if count == keys.count { grow() }
        var index = count
        while index > slot {
            keys[index] = keys[index - 1]
            revisions[index] = revisions[index - 1]
            entryByteCounts[index] = entryByteCounts[index - 1]
            records[index] = records[index - 1]
            states[index] = states[index - 1]
            stored[index] = stored[index - 1]
            for field in 0..<columns.count { columns[field][index] = columns[field][index - 1] }
            index -= 1
        }
        stamp &+= 1
        keys[slot] = key
        revisions[slot] = 0
        entryByteCounts[slot] = 0
        records[slot] = .nothing
        states[slot] = .nothing
        stored[slot] = nil
        for field in 0..<columns.count { columns[field][slot] = defaults[field] }
        count += 1
        return slot
    }

    // Removes an entry; the removal takes the type's next revision.
    func remove(_ slot: Int) {
        stamp &+= 1
        revision += 1
        bytes -= entryByteCounts[slot]
        var index = slot
        while index < count - 1 {
            keys[index] = keys[index + 1]
            revisions[index] = revisions[index + 1]
            entryByteCounts[index] = entryByteCounts[index + 1]
            records[index] = records[index + 1]
            states[index] = states[index + 1]
            stored[index] = stored[index + 1]
            for field in 0..<columns.count { columns[field][index] = columns[field][index + 1] }
            index += 1
        }
        count -= 1
        keys[count] = nil
        records[count] = .nothing
        states[count] = .nothing
        stored[count] = nil
        for field in 0..<columns.count { columns[field][count] = .nothing }
    }

    // Writes the fields of a committed entry and moves its revision and bytes.
    func write(_ slot: Int, _ fields: ArraySlice<GesValue>, _ entryBytes: Int64, _ changed: Bool) {
        var source = fields.startIndex
        for field in 0..<columns.count {
            columns[field][slot] = fields[source]
            source += 1
        }
        bytes += entryBytes - entryByteCounts[slot]
        entryByteCounts[slot] = entryBytes
        if !changed { return }
        stamp &+= 1
        revision += 1
        revisions[slot] = revision
        records[slot] = .nothing
        states[slot] = .nothing
        stored[slot] = nil
    }

    func clear() {
        stamp &+= 1
        for slot in 0..<count {
            keys[slot] = nil
            records[slot] = .nothing
            states[slot] = .nothing
            stored[slot] = nil
            for field in 0..<columns.count { columns[field][slot] = .nothing }
        }
        count = 0
        bytes = 0
    }

    // The Record of an entry; built once per change.
    func record(_ slot: Int) -> GesValue {
        if records[slot].kind == .record { return records[slot] }
        var values: [GesValue] = []
        values.reserveCapacity(fieldNames.count)
        for field in 0..<fieldNames.count { values.append(columns[field][slot]) }
        let record = external ? stateRecord(values[...]) : GesValue.record(typeName: type.stateName, fields: GesValueMap(canonicalKeys: fieldNames, values: values))
        records[slot] = record
        return record
    }

    // The state Record of an external entry from fields in canonical order; a schema state leaves absent optional fields out.
    func stateRecord(_ fields: ArraySlice<GesValue>) -> GesValue {
        var keys: [String] = []
        var values: [GesValue] = []
        var name = 0
        for value in fields {
            if !value.isNothing {
                keys.append(fieldNames[name])
                values.append(value)
            }
            name += 1
        }
        return GesValue.record(typeName: type.stateName, fields: GesValueMap(canonicalKeys: keys, values: values))
    }

    // Reads the fields of a state Record by name into canonical order from `start`; an absent field is Nothing. The computed
    // fields of a resolved state stay out, at every depth, so that the stored fields print and check like an answer again.
    func readState(_ state: GesValue, into fields: inout [GesValue], _ start: Int) {
        let map = state.asMap
        for field in 0..<fieldNames.count {
            let value = map?.get(fieldNames[field]) ?? .nothing
            fields[start + field] = computed.map { GesSchemaValues.withoutComputed($0, value) } ?? value
        }
    }

    // The computed fields of the declarations a state schema reaches, by name; nil when none has any. Reaching fails only on
    // conflicting parameters, which binding the type already rejected; should it fail, every declaration of the type counts,
    // so that no computed field stays in a stored state.
    private static func reachedComputed(_ type: GesHandleType, _ schema: GesResolvedDeclaration) -> [String: [GesSchemaComputedFieldInfo]]? {
        var declarations: [GesResolvedDeclaration] = []
        var reached: [String: GesSchemaTypeSyntax] = [:]
        do { try GesSchemaCanonical.reach(schema, &declarations, &reached) } catch { declarations = Array(type.declarations.values) }
        var computed: [String: [GesSchemaComputedFieldInfo]] = [:]
        for declaration in declarations where !declaration.computed.isEmpty { computed[declaration.name] = declaration.computed.map(GesSchemaComputedFieldInfo.init) }
        return computed.isEmpty ? nil : computed
    }

    // A Record of the state type from fields in canonical order, for the normalization of a pending entry.
    func recordOf(_ fields: ArraySlice<GesValue>) -> GesValue {
        GesValue.record(typeName: type.stateName, fields: GesValueMap(canonicalKeys: fieldNames, values: Array(fields)))
    }

    // The fields of a Record of the state type in canonical order, written from `start`; false when it is no such Record.
    func readRecord(_ record: GesValue, into fields: inout [GesValue], _ start: Int) -> Bool {
        guard record.kind == .record, let name = record.customTypeName, GesText.scalarEqual(name, type.stateName), let map = record.asMap else { return false }
        if external {
            // A schema state may leave optional fields out; it names no field the schema does not declare.
            for index in 0..<map.length where !fieldNames.contains(where: { GesText.scalarEqual($0, map.key(at: index)) }) { return false }
            readState(record, into: &fields, start)
            return true
        }
        if map.length != fieldNames.count { return false }
        for field in 0..<fieldNames.count {
            if !GesText.scalarEqual(map.key(at: field), fieldNames[field]) { return false }
            fields[start + field] = map.value(at: field)
        }
        return true
    }

    // Whether the store is the host's own storage of an external type, whose committed states a read takes unchecked.
    var ownStorage: Bool { source == nil && external }

    // The state of an entry as a script reads it (specs/HostRuntime.md#reading-the-storage): the stored Record, with the
    // computed fields of the schemas it reaches added; built once per change. A committed state was checked and normalized.
    func state(_ slot: Int) -> GesValue {
        if states[slot].kind == .record { return states[slot] }
        // A committed state fits its schema; should deriving fail all the same, the stored fields are read.
        let state = computed == nil ? record(slot) : (try? GesHandleStates.derived(type, record(slot))) ?? record(slot)
        states[slot] = state
        return state
    }

    // The key of an entry with its revision where the type is versioned, and its state; both built once per change.
    func storedEntry(_ slot: Int) -> GesStoredEntry {
        let handle: GesHandle
        if let known = stored[slot] {
            handle = known
        } else {
            handle = type.version == .revision ? keys[slot]!.withView(.integer(revisions[slot]), "") : keys[slot]!
            stored[slot] = handle
        }
        return GesStoredEntry(handle: handle, state: state(slot))
    }

    func resolve(_ call: GesHandleResolveCall) throws {
        let slot = find(call.handle)
        if slot < 0 {
            try call.setMissing()
        } else if ownStorage {
            try call.setCommitted(state(slot), version: type.version == .revision ? .integer(revisions[slot]) : .nothing)
        } else if type.isInternal || type.version == .revision {
            try call.setState(record(slot), version: .integer(revisions[slot]))
        } else {
            try call.setState(record(slot))
        }
    }

    // The keys in key order, of the store or of the parts of one root, which follow each other.
    func handles(root: GesHandle?) throws -> [GesHandle]? {
        guard let root else { return (0..<count).map { keys[$0]! } }
        var result: [GesHandle] = []
        var slot = findId(root.id)
        while hasId(slot, root.id) {
            result.append(keys[slot]!)
            slot += 1
        }
        return result
    }

    // The host's own storage enumerates natively: its keys are already in key order, and each entry's Record is built as
    // the read reaches it (specs/HostRuntime.md#stores).
    func enumerate(root: GesHandle?) throws -> GesHandleEnumeration? {
        let versioned = type.isInternal || type.version == .revision
        var slot = root.map { findId($0.id) } ?? 0
        return GesHandleEnumeration { [self] () -> (handle: GesHandle, state: GesValue)? in
            while slot < count {
                let current = slot
                slot += 1
                let key = keys[current]!
                if let root, !GesHandle.keyEquals(key.id, root.id) { return nil }
                return (handle: versioned ? key.withView(.integer(revisions[current]), "") : key, state: record(current))
            }
            return nil
        }
    }

    func contains(_ handle: GesHandle) throws -> Bool? { find(handle) >= 0 }

    private func grow() {
        let capacity = max(Self.initialCapacity, keys.count * 2)
        let extra = capacity - keys.count
        keys.append(contentsOf: repeatElement(nil, count: extra))
        revisions.append(contentsOf: repeatElement(0, count: extra))
        entryByteCounts.append(contentsOf: repeatElement(0, count: extra))
        records.append(contentsOf: repeatElement(.nothing, count: extra))
        states.append(contentsOf: repeatElement(.nothing, count: extra))
        stored.append(contentsOf: repeatElement(nil, count: extra))
        for field in 0..<columns.count { columns[field].append(contentsOf: repeatElement(.nothing, count: extra)) }
    }

    // The logical bytes of a value (specs/HostRuntime.md#logical-bytes): what a document holds, not what a runtime uses.
    static func valueBytes(_ value: GesValue) -> Int64 {
        switch value.kind {
        case .nothing: return 0
        case .boolean: return 1
        case .integer, .float, .percentage: return 8
        case .tag: return 4
        case .text: return 2 + Int64(value.textValue!.utf8.count)
        case .vector, .point: return 24
        case .integerRange, .floatRange: return 16
        case .bytes: return 4 + Int64(value.bytesValue!.count)
        case .dice: return 4 + 4 * Int64(value.diceRolls!.count)
        case .handle: return keyBytes(value.handleValue!)
        case .list:
            var total: Int64 = 4
            for element in value.listValue! { total += valueBytes(element) }
            return total
        case .record:
            var total: Int64 = 0
            let map = value.asMap!
            for index in 0..<map.length { total += valueBytes(map.value(at: index)) }
            return total
        default: return 0
        }
    }

    // The bytes of a handle as a key or a field: an integer id 8, a Text id as Text, a part adds its own.
    static func keyBytes(_ handle: GesHandle) -> Int64 { keyPartBytes(handle.id) + (handle.hasPart ? keyPartBytes(handle.part) : 0) }

    private static func keyPartBytes(_ key: GesValue) -> Int64 { key.kind == .text ? 2 + Int64(key.textValue!.utf8.count) : 8 }

    // The bytes of an entry: 8, its key and its fields.
    static func entryBytesOf(_ key: GesHandle, _ fields: ArraySlice<GesValue>) -> Int64 {
        var total = 8 + keyBytes(key)
        for value in fields { total += valueBytes(value) }
        return total
    }
}
