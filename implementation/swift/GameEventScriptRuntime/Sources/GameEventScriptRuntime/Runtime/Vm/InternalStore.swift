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

    // What reads built of one entry since its last change; used like the fields of the store below.
    private final class EntryView {
        // The Record of the entry; Nothing until it is read.
        @exclusivity(unchecked) var record = GesValue.nothing
        // The state as a script reads it, computed fields included, and the key with its revision where the type is versioned:
        // built at the first native read or resolve after a change (specs/HostRuntime.md#reading-the-storage).
        @exclusivity(unchecked) var state = GesValue.nothing
        @exclusivity(unchecked) var handle: GesHandle?
        // A Record and state from before the last change, whose unchanged parts the next state takes over.
        @exclusivity(unchecked) var earlier: (stored: GesValue, read: GesValue)?
    }

    // The host uses a store serially, and every access to the fields below reads or replaces a value at once: nothing the store
    // calls while one of its arrays changes reaches the store again. So they check no exclusivity at run time, which each of
    // the many small accesses of a commit would pay.
    @exclusivity(unchecked) private var keys: [GesHandle?] = []
    @exclusivity(unchecked) private var revisions: [Int64] = []
    // The type's revision counter: every change takes its next value (specs/HostRuntime.md#internal-stores).
    @exclusivity(unchecked) private var revision: Int64 = 0
    @exclusivity(unchecked) private var entryByteCounts: [Int64] = []
    @exclusivity(unchecked) private var columns: [[GesValue]] = []
    // What reads built of each entry, made at its first read.
    @exclusivity(unchecked) private var views: [EntryView?] = []
    // The entries as the last commit print wrote them, by slot, all in one format and at one level, which is negative until a commit
    // prints the store (specs/HostRuntime.md#commit-writer). An entry without a text has none in its place.
    @exclusivity(unchecked) private var texts: [GesEntryText] = []
    @exclusivity(unchecked) private var textLevel = -1
    @exclusivity(unchecked) private var textFormat = GesDocumentFormat()
    @exclusivity(unchecked) private var fieldNames: [String] = []
    // The indexes of the declared fields of an external state in canonical order; nil without added fields, where every field is one.
    private var declared: [Int]?
    @exclusivity(unchecked) private(set) var defaults: [GesValue] = []
    // The element bound of each list field of an external store's schema; 0 for none.
    private var listBounds: [Int64] = []
    private var keptFields: [Bool] = []
    // What the store knows of the places its Programs' verbs write inside a field, by the path's text.
    private var places: [String: GesStoredPlace] = [:]
    // The computed fields of the schemas an external store's state reaches, by name, which a resolved state carries and the
    // stored fields leave out; nil when none has any.
    @exclusivity(unchecked) private var computed: [String: [GesSchemaComputedFieldInfo]]?

    // Whether a schema the state reaches computes fields, which a script's read of a state adds.
    var hasComputed: Bool { computed != nil }

    let type: GesHandleType
    // The canonical hash of the declaration the store was created for; a Program that declares the type again must match it.
    let hash: UInt64
    // The bytes of one entry with full lists that the declaration's StoreType binding carries; 0 for an external type.
    let maxEntryBytes: Int64
    @exclusivity(unchecked) private(set) var count = 0
    // Whether a report batch of the native source has been applied; a read-only source prints nothing before.
    var reported = false
    // The deferred sends that watch the store.
    @exclusivity(unchecked) var watchers = 0
    // The distinct targets of the store that subscriptions hold (specs/HostRuntime.md#subscriptions).
    var subscriptions = 0
    // The native listeners of the store's changes in registration order (specs/HostRuntime.md#store-listeners).
    @exclusivity(unchecked) var listeners: [any GesStoreListener] = []
    // Counts the changes of the entries, so that a native enumeration notices one (specs/HostRuntime.md#reading-the-storage).
    @exclusivity(unchecked) private(set) var stamp = 0
    // Counts what moves entries to other slots, so that a pending row knows whether the slot it found still holds.
    @exclusivity(unchecked) private(set) var layout = 0
    // The first entry that waits for `compact` to take it out; Int.max without one.
    @exclusivity(unchecked) private var released = Int.max
    // Whether the host enforces leases on the type's entries, which end with them.
    @exclusivity(unchecked) var leased = false
    // Whether a commit records the store's events: while a send watches it, a listener hears it or leases end with its entries.
    var recordsEvents: Bool { watchers > 0 || !listeners.isEmpty || leased }
    // The logical bytes of all entries.
    @exclusivity(unchecked) private(set) var bytes: Int64 = 0
    // Whether the store knows its fields and defaults, which the first block that writes it passes once.
    @exclusivity(unchecked) private(set) var hasDefaults = false

    // The native source of an external type, or nil when the host stores the entries itself.
    let source: (any GesHandleResolver)?
    // Whether the host's blocks may change the store: its own storage or a writable native source.
    let writable: Bool
    // Whether the type is versioned by a revision.
    private let hasRevision: Bool

    // The place of a verb inside a field, or nil before the Program recorded its default records.
    func place(_ path: String) -> GesStoredPlace? { places[path] }

    func setPlace(_ path: String, _ place: GesStoredPlace) { places[path] = place }

    init(type: GesHandleType, hash: UInt64, entryBytes: Int64) {
        self.type = type
        self.hash = hash
        maxEntryBytes = entryBytes
        source = nil
        writable = true
        external = !type.isInternal
        hasRevision = type.version == .revision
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
        external = !type.isInternal
        hasRevision = type.version == .revision
        let schema = type.resolved.state!
        let names = schema.fields.map(\.name).sorted(by: GesText.scalarLess)
        fieldNames = names
        defaults = names.map { name in GesSchemaValues.literalDefault(schema.fields.first { $0.name == name }!) }
        listBounds = names.map { name in
            let alternatives = schema.fields.first { $0.name == name }!.alternatives
            return alternatives.count == 1 && alternatives[0].kind == .list ? alternatives[0].max ?? 0 : 0
        }
        keptFields = names.map { name in GesSchemaRules.keepsNothing(schema.fields.first { $0.name == name }!) }
        computed = Self.reachedComputed(type, schema)
        columns = [[GesValue]](repeating: [], count: names.count)
        hasDefaults = true
        if !schema.added.isEmpty { declared = schema.declaredNames.map(fieldIndex) }
    }

    // Whether the store holds an external type, whose entries the commit checks against the state schema.
    let external: Bool

    // Whether the store is the read-only shadow of an authoritative source, which scripts read but cannot change.
    var readOnly: Bool { !writable }

    var fieldCount: Int { fieldNames.count }

    func fieldName(_ field: Int) -> String { fieldNames[field] }

    // The field a verb's field operand names, or -1: its position among the declared fields of the state in canonical order, so that
    // it says the same for a Program and a host of which only one knows fields an `extend schema` block adds
    // (specs/Bytecode.md#transactions). Those a verb names by a path.
    func operandField(_ operand: Int) -> Int {
        guard let declared else { return operand < fieldNames.count ? operand : -1 }
        return operand < declared.count ? declared[operand] : -1
    }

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

    // The revision counter as the running function call will leave it, 0 while it changed no entry.
    @exclusivity(unchecked) var stagedRevision: Int64 = 0

    // What the reads of a function call ask instead of the type's source once the call changed an entry; made once.
    @exclusivity(unchecked) var stagedBinding: GesHandleBinding?

    func entryBytes(_ slot: Int) -> Int64 { entryByteCounts[slot] }

    func field(_ slot: Int, _ field: Int) -> GesValue { columns[field][slot] }

    // Whether an entry holds a value in a field.
    func holds(_ slot: Int, _ field: Int, _ value: GesValue) -> Bool {
        value.isIdentical(to: columns[field][slot]) || value.equalsWithReasons(columns[field][slot])
    }

    // Checks the fields of an entry against the state schema and normalizes them in place; `slot` is that of the committed
    // entry or negative. False when they do not fit, which leaves them as they were.
    func normalize(_ fields: inout [GesValue], _ slot: Int) -> Bool {
        if let plan = type.statePlan {
            var changed: [(field: Int, value: GesValue)] = []
            // Only the host's own entries are known to be in normal form; a source's model answer is not checked.
            let outcome = fields.withUnsafeBufferPointer { plan.normalize($0, names: type.names, changed: &changed) { slot >= 0 && source == nil ? columns[$0][slot] : nil } }
            if outcome == .fails { return false }
            if outcome == .same || outcome == .changed {
                for (field, value) in changed { fields[field] = value }
                guard plan.hasFreeData, let computed else { return true }
                // Data of no declared schema may hold Records of the schemas with their computed fields, which stay out.
                for field in 0..<fieldNames.count { fields[field] = GesSchemaValues.withoutComputed(computed, fields[field]) }
                return true
            }
        }
        guard let state = try? GesHandleStates.checked(type, stateRecord(fields[0..<fieldNames.count])) else { return false }
        readState(state, into: &fields, 0)
        return true
    }

    // Learns the fields and their defaults from the Record the type's constructor builds without arguments.
    func setDefaults(_ record: GesValue) {
        guard !hasDefaults, record.kind == .record, let map = record.asMap else { return }
        var names: [String] = []
        var values: [GesValue] = []
        names.reserveCapacity(map.length)
        values.reserveCapacity(map.length)
        for index in 0..<map.length {
            names.append(map.key(at: index))
            values.append(map.value(at: index).withoutFailures)
        }
        fieldNames = names
        defaults = values
        columns = [[GesValue]](repeating: [GesValue](repeating: .nothing, count: keys.count), count: names.count)
        hasDefaults = true
    }

    // The store of the type's root when the host's own storage keeps both and an entry needs its root: an attached type or a
    // keyed one with `on remove cascade` or `on remove restrict`
    // (specs/HostRuntime.md#entries-and-their-root). Nil for every other store, whose entries the root does not concern.
    // The storage keeps both, so the link is unowned: a weak one would give the root's store a side table, whose reference
    // counts are slow.
    @exclusivity(unchecked) unowned var rootStore: GesInternalStore?

    // The stores whose `rootStore` this is, by type name.
    @exclusivity(unchecked) var dependents: [GesInternalStore] = []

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
        // The keys are all of the store's type, so their ids and parts decide.
        guard count > 0 else { return ~0 }
        if !GesText.scalarEqual(key.typeName, type.name) { return GesText.scalarLess(key.typeName, type.name) ? ~0 : ~count }
        return keys.withUnsafeBufferPointer { keys in
            var low = 0
            var high = count - 1
            while low <= high {
                let middle = Int(UInt(bitPattern: low + high) >> 1)
                let comparison = Unmanaged.passUnretained(keys[middle].unsafelyUnwrapped)._withUnsafeGuaranteedRef { GesHandle.compareKeys($0, key) }
                if comparison == 0 { return middle }
                if comparison < 0 { low = middle + 1 } else { high = middle - 1 }
            }
            return ~low
        }
    }

    // Inserts a key at the slot `find` gave for it, with the default fields.
    @discardableResult
    func insert(_ slot: Int, _ key: GesHandle) -> Int {
        if count == keys.count { grow(count + 1) }
        stamp &+= 1
        layout &+= 1
        Self.open(&keys, slot, count, key)
        Self.open(&revisions, slot, count, 0)
        Self.open(&entryByteCounts, slot, count, 0)
        Self.open(&views, slot, count, nil)
        if textLevel >= 0 { Self.open(&texts, slot, count, .none) }
        for field in 0..<columns.count { Self.open(&columns[field], slot, count, defaults[field]) }
        count += 1
        return slot
    }

    // Inserts many keys at once, in ascending order and none of them present, with the default fields; returns their slots.
    func insertAll(_ new: [GesHandle]) -> [Int] {
        if keys.count < count + new.count { grow(count + new.count) }
        var slots: [Int] = []
        slots.reserveCapacity(new.count)
        for (index, key) in new.enumerated() { slots.append(~find(key) + index) }
        stamp &+= 1
        layout &+= 1
        Self.open(&keys, slots, count, nil)
        Self.open(&revisions, slots, count, 0)
        Self.open(&entryByteCounts, slots, count, 0)
        Self.open(&views, slots, count, nil)
        if textLevel >= 0 { Self.open(&texts, slots, count, .none) }
        for field in 0..<columns.count { Self.open(&columns[field], slots, count, defaults[field]) }
        for (index, slot) in slots.enumerated() { keys[slot] = new[index] }
        count += new.count
        return slots
    }

    // Moves the elements from a slot up to `count` one on and puts one in the slot.
    private static func open<Element>(_ elements: inout [Element], _ slot: Int, _ count: Int, _ element: Element) {
        elements.withUnsafeMutableBufferPointer { buffer in
            let base = buffer.baseAddress!
            (base + count).deinitialize(count: 1)
            (base + slot + 1).moveInitialize(from: base + slot, count: count - slot)
            (base + slot).initialize(to: element)
        }
    }

    // Moves the first `count` elements apart, each once, so that one more stands at each of the ascending slots.
    private static func open<Element>(_ elements: inout [Element], _ slots: [Int], _ count: Int, _ element: Element) {
        elements.withUnsafeMutableBufferPointer { buffer in
            let base = buffer.baseAddress!
            (base + count).deinitialize(count: slots.count)
            var end = count
            for index in stride(from: slots.count - 1, through: 0, by: -1) {
                let at = slots[index] - index
                (base + at + index + 1).moveInitialize(from: base + at, count: end - at)
                (base + at + index).initialize(to: element)
                end = at
            }
        }
    }

    // Removes an entry as `remove` does, but leaves its gap to `compact`, which closes all of them at once; until then the entries
    // keep their slots.
    func release(_ slot: Int) {
        stamp &+= 1
        revision += 1
        bytes -= entryByteCounts[slot]
        entryByteCounts[slot] = -1
        released = min(released, slot)
    }

    func compact() {
        if released == Int.max { return }
        let slots = (released..<count).filter { entryByteCounts[$0] < 0 }
        released = Int.max
        layout &+= 1
        Self.close(&keys, slots, count, nil)
        Self.close(&revisions, slots, count, 0)
        Self.close(&entryByteCounts, slots, count, 0)
        Self.close(&views, slots, count, nil)
        if textLevel >= 0 { Self.close(&texts, slots, count, .none) }
        for field in 0..<columns.count { Self.close(&columns[field], slots, count, .nothing) }
        count -= slots.count
    }

    // Takes the element at a slot out of the first `count`; an empty one follows the others.
    private static func close<Element>(_ elements: inout [Element], _ slot: Int, _ count: Int, _ empty: Element) {
        elements.withUnsafeMutableBufferPointer { buffer in
            let base = buffer.baseAddress!
            (base + slot).deinitialize(count: 1)
            (base + slot).moveInitialize(from: base + slot + 1, count: count - slot - 1)
            (base + count - 1).initialize(to: empty)
        }
    }

    // Takes the elements at ascending slots out of the first `count`; as many empty ones follow the others.
    private static func close<Element>(_ elements: inout [Element], _ slots: [Int], _ count: Int, _ empty: Element) {
        elements.withUnsafeMutableBufferPointer { buffer in
            let base = buffer.baseAddress!
            for (index, slot) in slots.enumerated() {
                let next = index + 1 < slots.count ? slots[index + 1] : count
                (base + slot).deinitialize(count: 1)
                (base + slot - index).moveInitialize(from: base + slot + 1, count: next - slot - 1)
            }
            (base + count - slots.count).initialize(repeating: empty, count: slots.count)
        }
    }

    // Removes an entry; the removal takes the type's next revision.
    func remove(_ slot: Int) {
        stamp &+= 1
        layout &+= 1
        revision += 1
        bytes -= entryByteCounts[slot]
        Self.close(&keys, slot, count, nil)
        Self.close(&revisions, slot, count, 0)
        Self.close(&entryByteCounts, slot, count, 0)
        Self.close(&views, slot, count, nil)
        if textLevel >= 0 { Self.close(&texts, slot, count, .none) }
        for field in 0..<columns.count { Self.close(&columns[field], slot, count, .nothing) }
        count -= 1
    }

    // Writes the fields of a committed entry and moves its revision and bytes. `record` and `state` are what the block already
    // built of them, or Nothing; `text` is what its commit writer printed of them, if it did. No other member changes the fields
    // of an entry, so here its kept text goes.
    func write(_ slot: Int, _ fields: ArraySlice<GesValue>, _ entryBytes: Int64, _ changed: Bool, record: GesValue = .nothing, state: GesValue = .nothing, text: GesEntryText = .none) {
        if textLevel >= 0 { renewText(slot, fields, changed, text) }
        var source = fields.startIndex
        for field in 0..<columns.count {
            if !fields[source].isIdentical(to: columns[field][slot]) { columns[field][slot] = fields[source] }
            source += 1
        }
        bytes += entryBytes - entryByteCounts[slot]
        entryByteCounts[slot] = entryBytes
        if !changed { return }
        stamp &+= 1
        revision += 1
        revisions[slot] = revision
        if let view = views[slot] {
            if computed != nil && state.isNothing && view.state.kind == .record { view.earlier = (view.record, view.state) }
            if !state.isNothing { view.earlier = nil }
            view.handle = nil
            view.record = record
            view.state = state
        } else if !record.isNothing {
            let view = self.view(slot)
            view.record = record
            view.state = state
        }
    }

    // Called before the fields change. Nothing promises that equal values print alike, so a write that changes nothing leaves the
    // text only with the very values, which costs no comparison of their contents.
    private func renewText(_ slot: Int, _ fields: ArraySlice<GesValue>, _ changed: Bool, _ text: GesEntryText) {
        if text.text != nil {
            texts[slot] = text
        } else if texts[slot].text != nil && (changed || !holdsIdentical(slot, fields)) {
            texts[slot] = .none
        }
    }

    private func holdsIdentical(_ slot: Int, _ fields: ArraySlice<GesValue>) -> Bool {
        for field in 0..<columns.count where !fields[fields.startIndex + field].isIdentical(to: columns[field][slot]) { return false }
        return true
    }

    // Whether the store keeps texts in this format and at this level.
    func keepsTexts(_ format: GesDocumentFormat, _ level: Int) -> Bool { textLevel == level && textFormat == format }

    // Keeps texts in this format and at this level from now on, and none of another one.
    func keepTexts(_ format: GesDocumentFormat, _ level: Int) {
        texts = [GesEntryText](repeating: .none, count: keys.count)
        textLevel = level
        textFormat = format
    }

    // The kept text of an entry, in a store that keeps texts.
    func text(_ slot: Int) -> GesEntryText { texts[slot] }

    func setText(_ slot: Int, _ text: GesEntryText) { texts[slot] = text }

    private func view(_ slot: Int) -> EntryView {
        if let view = views[slot] { return view }
        let view = EntryView()
        views[slot] = view
        return view
    }

    func clear() {
        texts = []
        textLevel = -1
        stamp &+= 1
        layout &+= 1
        for slot in 0..<count {
            keys[slot] = nil
            views[slot] = nil
            for field in 0..<columns.count { columns[field][slot] = .nothing }
        }
        count = 0
        bytes = 0
    }

    // The Record of an entry; built once per change.
    func record(_ slot: Int) -> GesValue {
        let view = self.view(slot)
        if view.record.kind == .record { return view.record }
        var values: [GesValue] = []
        values.reserveCapacity(fieldNames.count)
        for field in 0..<fieldNames.count { values.append(columns[field][slot]) }
        let record = external ? stateRecord(values[...]) : GesValue.record(typeName: type.stateName, fields: GesValueMap(canonicalKeys: fieldNames, values: values))
        view.record = record
        return record
    }

    // Whether the state Record of an external entry holds a field without a value as nothing: a required one of a type with
    // `:Nothing`.
    private func keepsNothing(_ field: Int) -> Bool { field < keptFields.count && keptFields[field] }

    // The state Record of an external entry from fields in canonical order; a schema state leaves absent optional fields out.
    func stateRecord(_ fields: ArraySlice<GesValue>) -> GesValue {
        var keys: [String] = []
        var values: [GesValue] = []
        var count = 0
        for (field, value) in fields.enumerated() where !value.clears || keepsNothing(field) { count += 1 }
        if count == fieldNames.count { return GesValue.record(typeName: type.stateName, fields: GesValueMap(canonicalKeys: fieldNames, values: Array(fields))) }
        keys.reserveCapacity(count)
        values.reserveCapacity(count)
        var name = 0
        for value in fields {
            if !value.clears || keepsNothing(name) {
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
        for declaration in declarations where !declaration.computed.isEmpty { computed[declaration.name] = declaration.computed.map { GesSchemaComputedFieldInfo($0, type.names) } }
        return computed.isEmpty ? nil : computed
    }

    // A Record of the state type from fields in canonical order, for the normalization of a pending entry.
    func recordOf(_ fields: ArraySlice<GesValue>) -> GesValue {
        GesValue.record(typeName: type.stateName, fields: GesValueMap(canonicalKeys: fieldNames, values: Array(fields)))
    }

    // The fields of a Record of the state type in canonical order, written from `start`; false when it is no such Record.
    func readRecord(_ record: GesValue, into fields: inout [GesValue], _ start: Int) -> Bool {
        // The records of an internal store take no failure; a state schema decides itself when the block ends.
        if !external && record.holdsFailure { return readRecord(record.withoutFailures, into: &fields, start) }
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

    // Whether the states of the entries are marked as such for change bases: those of the host's own storage without free data.
    private lazy var marksStates = ownStorage && type.statePlan.map { !$0.hasFreeData } ?? false

    // Whether the store is the host's own storage of an external type, whose committed states a read takes unchecked.
    var ownStorage: Bool { source == nil && external }

    // The state of an entry as a script reads it (specs/HostRuntime.md#reading-the-storage): the stored Record, with the
    // computed fields of the schemas it reaches added; built once per change. A committed state was checked and normalized.
    func state(_ slot: Int) -> GesValue {
        let view = self.view(slot)
        if view.state.kind == .record { return view.state }
        let stored = record(slot)
        let state = computed == nil ? stored : read(stored, source == nil ? view.earlier : nil)
        view.state = state
        view.earlier = nil
        return state
    }

    // Whether an object is the payload of an entry's committed state as the host handed it out. Every copy of the value shares
    // it. The state only adds the computed fields to the stored Record, which no base encodes, so it has the bases of the entry.
    func holdsState(_ slot: Int, _ payload: GesValue.Payload) -> Bool { views[slot]?.state.holds(payload) ?? false }

    // The state a script reads of a Record a block leaves in the entry at the slot, or in a new one.
    func state(of record: GesValue, _ slot: Int) -> GesValue {
        if computed == nil { return record }
        // A source's model answer is not checked, so nothing of it is known to be in normal form.
        return read(record, slot >= 0 && source == nil ? views[slot].flatMap { $0.state.kind == .record ? ($0.record, $0.state) : $0.earlier } : nil)
    }

    // A committed state fits its schema; should deriving fail all the same, the stored fields are read.
    private func read(_ record: GesValue, _ earlier: (stored: GesValue, read: GesValue)?) -> GesValue {
        (try? GesHandleStates.derived(type, record, earlier: earlier)) ?? record
    }

    // Gives the state of an entry the marked object which tells a change base that it is the entry's (GesChangeBase). Everything that
    // hands states out of the host calls it first, so all of it hands out one object until the entry changes; a script needs no
    // second one for its reads. A committed state of the host's own storage is in normal form: only free data can hold a lazy
    // Record or an external value.
    private func markState(_ slot: Int) {
        guard marksStates else { return }
        let state = state(slot)
        if state.kind == .record && state.storedRecord == nil { view(slot).state = state.stored() }
    }

    // The key of an entry with its revision where the type is versioned, and its state; both built once per change.
    func storedEntry(_ slot: Int) -> GesStoredEntry {
        let handle: GesHandle
        let view = self.view(slot)
        if let known = view.handle {
            handle = known
        } else {
            handle = hasRevision ? keys[slot]!.withView(.integer(revisions[slot]), "") : keys[slot]!
            view.handle = handle
            // A change drops handle and state together, so a known handle has its state marked.
            markState(slot)
        }
        return GesStoredEntry(handle: handle, state: state(slot))
    }

    func resolve(_ call: GesHandleResolveCall) throws {
        let slot = find(call.handle)
        if slot < 0 {
            try call.setMissing()
        } else if ownStorage {
            // A call of the host's own reads for a script and carries the host's projection plans.
            if call.projections == nil { markState(slot) }
            try call.setCommitted(state(slot), version: hasRevision ? .integer(revisions[slot]) : .nothing)
        } else if !external || hasRevision {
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

    private func grow(_ needed: Int) {
        let capacity = max(needed, max(Self.initialCapacity, keys.count * 2))
        let extra = capacity - keys.count
        keys.append(contentsOf: repeatElement(nil, count: extra))
        revisions.append(contentsOf: repeatElement(0, count: extra))
        entryByteCounts.append(contentsOf: repeatElement(0, count: extra))
        views.append(contentsOf: repeatElement(nil, count: extra))
        if textLevel >= 0 { texts.append(contentsOf: repeatElement(.none, count: extra)) }
        for field in 0..<columns.count { columns[field].append(contentsOf: repeatElement(.nothing, count: extra)) }
    }

    // The logical bytes of a value (specs/HostRuntime.md#logical-bytes): what a document holds, not what a runtime uses.
    static func valueBytes(_ value: GesValue) -> Int64 {
        switch value.kind {
        case .nothing: return value.isFailure ? 4 + valueBytes(value.failureDetails) : 0
        case .boolean: return 1
        case .integer, .float, .percentage: return 8
        case .tag: return 4
        case .text: return 2 + Int64(value.textLength)
        case .vector, .point: return 24
        case .integerRange, .floatRange: return 16
        case .bytes: return 4 + Int64(value.bytesValue!.count)
        case .dice: return 4 + 4 * Int64(value.diceRolls!.count)
        case .handle: return keyBytes(value.handleValue!)
        case .list:
            var total: Int64 = 4
            value.withItems { for element in $0 { total += valueBytes(element) } }
            return total
        case .record:
            var total: Int64 = 0
            if !value.isLazyRecord {
                value.withFields { fields in fields.valueStorage.withUnsafeBufferPointer { for field in $0 { total += valueBytes(field) } } }
                return total
            }
            let map = value.asMap!
            for index in 0..<map.length { total += valueBytes(map.value(at: index)) }
            return total
        default: return 0
        }
    }

    // The bytes of a handle as a key or a field: an integer id 8, a Text id as Text, a part adds its own.
    static func keyBytes(_ handle: GesHandle) -> Int64 { keyPartBytes(handle.id) + (handle.hasPart ? keyPartBytes(handle.part) : 0) }

    private static func keyPartBytes(_ key: GesValue) -> Int64 { key.kind == .text ? 2 + Int64(key.textValue!.utf8.count) : 8 }

    // How many bytes more a value has than another one, whose parts it may share.
    static func moreBytes(_ value: GesValue, than other: GesValue) -> Int64 {
        if value.isIdentical(to: other) { return 0 }
        if value.kind == .list, other.kind == .list {
            return value.withItems { items in
                other.withItems { others in
                    let shared = min(items.count, others.count)
                    var more: Int64 = 0
                    for index in 0..<shared { more += moreBytes(items[index], than: others[index]) }
                    for index in shared..<items.count { more += valueBytes(items[index]) }
                    for index in shared..<others.count { more -= valueBytes(others[index]) }
                    return more
                }
            }
        }
        if value.kind == .record, other.kind == .record, !value.isLazyRecord, !other.isLazyRecord {
            return value.withFields { fields in
                other.withFields { others in
                    let shared = min(fields.length, others.length)
                    var more: Int64 = 0
                    for index in 0..<shared { more += moreBytes(fields.value(at: index), than: others.value(at: index)) }
                    for index in shared..<fields.length { more += valueBytes(fields.value(at: index)) }
                    for index in shared..<others.length { more -= valueBytes(others.value(at: index)) }
                    return more
                }
            }
        }
        return valueBytes(value) - valueBytes(other)
    }

    // The bytes of an entry: 8, its key and its fields.
    static func entryBytesOf(_ key: GesHandle, _ fields: ArraySlice<GesValue>) -> Int64 {
        var total = 8 + keyBytes(key)
        for value in fields { total += valueBytes(value) }
        return total
    }
}
