// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The host's own storage (specs/HostRuntime.md#storage): the internal stores of every loaded Program, shared by all
// instances and kept across detach, the storage limit and usage, the transaction ids and log, and the running block.
// A block stages its verbs as pending rows, one per entry it touches; reads see the stores before the block, and the
// commit checks the limit against the summed byte delta and writes the rows in place.
final class GesStorage {
    // The host uses the storage serially, and every access to the fields marked below reads or replaces a value at once: what
    // changes in place are the storage's own lists, and a row's fields while their store checks them, which never reaches the
    // storage again. So they check no exclusivity at run time, which each of the many small accesses of a commit would pay.
    final class Row {
        @exclusivity(unchecked) var store: GesInternalStore?
        @exclusivity(unchecked) var key: GesHandle?
        @exclusivity(unchecked) var fields: [GesValue] = []
        @exclusivity(unchecked) var existed = false
        @exclusivity(unchecked) var exists = false
        // Whether the block removed the entry and wrote it again, which counts as a write even with the same fields.
        @exclusivity(unchecked) var recreated = false
        @exclusivity(unchecked) var newBytes: Int64 = 0
        // Whether the row changes its entry; nil until asked and after a change of the row.
        @exclusivity(unchecked) var writes: Bool?
        // The state Record of the fields and the state a script reads of it; Nothing until asked and after a change of the row.
        @exclusivity(unchecked) var record = GesValue.nothing
        @exclusivity(unchecked) var state = GesValue.nothing
        // The text a commit print wrote of the fields, in the format and at the level its store keeps; none after a change of the row.
        @exclusivity(unchecked) var text = GesEntryText.none

        // The slot of the entry, or the complement of the one it would take, while the store keeps the layout it was found in.
        @exclusivity(unchecked) var slot = 0
        @exclusivity(unchecked) var layout = -1
        // Whether a large block made room for the entry, whose fields it still writes.
        @exclusivity(unchecked) var inserted = false
        // The block of a function call that touched the row last, 0 outside a call, and what that block found when an earlier one
        // of the call had accepted the row (StorageCalls.swift).
        @exclusivity(unchecked) var block = 0
        @exclusivity(unchecked) var before: Savepoint?
        // The revision the entry has for the reads of the call after the block that wrote it.
        @exclusivity(unchecked) var revision: Int64 = 0

        // Called before anything the row leaves of its entry changes.
        func touch() {
            writes = nil
            if text.text != nil { text = .none }
            if !record.isNothing {
                record = .nothing
                state = .nothing
            }
        }
    }

    @exclusivity(unchecked) private var stores: [String: GesInternalStore] = [:]
    // The stores of writable native sources in declaration order, so commits call the sources in a stable order.
    @exclusivity(unchecked) var writable: [GesInternalStore] = []
    // The shadows of native sources that hold entries, emptied when the block ends.
    @exclusivity(unchecked) var shadowed: [GesInternalStore] = []
    // The reused change list of one source's commit.
    private var changes: [GesHandleChange] = []
    @exclusivity(unchecked) var rows: [Row] = []
    @exclusivity(unchecked) var rowCount = 0
    // A block of more rows finds them by key in an open-addressed table of row numbers plus one, which the first search after a
    // new row brings up to date, and commits them with one pass per store; a smaller one is searched and applied row by row.
    @exclusivity(unchecked) var searchedRows = 64
    // The rows and the table that a block leaves to the next ones; what a larger one used is given back.
    private static let keptRows = 4096
    @exclusivity(unchecked) private var index: [Int32] = []
    @exclusivity(unchecked) var indexed = 0
    // Whether a store's entries need a root in this storage; without one a commit checks no root.
    @exclusivity(unchecked) var rooted = false
    // Whether one of them is declared `on remove restrict`, so a commit also checks the roots it removes.
    @exclusivity(unchecked) var restricted = false
    // The stores the running load replaces, nil for every other block, and the entries it would leave without their root, in
    // handle order.
    @exclusivity(unchecked) private var replaced: Set<ObjectIdentifier>?
    @exclusivity(unchecked) private(set) var orphans: [GesHandle] = []
    @exclusivity(unchecked) var reason = GesTransactionReason.none
    @exclusivity(unchecked) var detail: String?
    // The issues of the running change request's rejection (specs/HostRuntime.md#answer-issues), in ascending operation
    // order, and the request's operations they name.
    @exclusivity(unchecked) private var runningIssues: [GesChangeIssue] = []
    @exclusivity(unchecked) private var issueOperations: [GesChangeOperation] = []
    // The types another host owns, which a block changes by a change request through their route
    // (specs/HostRuntime.md#change-requests), the operations the running block records for them and the route they go to.
    @exclusivity(unchecked) private var routes: [String: GesRoutedType] = [:]
    @exclusivity(unchecked) private(set) var operations: [GesChangeOperation] = []
    @exclusivity(unchecked) var route: GesRoutedType?
    // The host of this storage, nil for a change check without one, and its commit writer with the reused commit it gets
    // (specs/HostRuntime.md#commit-writer); nil without a writer.
    unowned var host: GameEventScriptHost?
    @exclusivity(unchecked) var writer: (any GesCommitWriter)?
    private var writtenCommit: GesStorageCommit?
    // Whether the prints of the commit writer keep the texts of the entries in their stores.
    private var keepsTexts = false
    // What the running block is and the party it belongs to, 0 for the host's own.
    @exclusivity(unchecked) private var kind = GesStorageCommitKind.block
    @exclusivity(unchecked) private var author = 0
    // The limit of pending transactions; 0 or less is no limit.
    var pendingLimit = 0
    // The routed block the last commit left pending, with its key or nil, which the host sends with `operations`.
    @exclusivity(unchecked) var pendingSend: (id: Int64, route: GesRoutedType, key: GesValue?)?

    let log: GesTransactionLog
    // The idempotency keys of keyed blocks and requests (specs/HostRuntime.md#idempotency-keys).
    let keys: GesIdempotencyKeys
    // The key of the running keyed block, recorded with its result at the commit.
    @exclusivity(unchecked) var key: GesIdempotencyKey?
    // The limit in logical bytes; 0 or less is no limit.
    @exclusivity(unchecked) var limit: Int64 = 0

    /// How large a store document the host loads and prints.
    var documentLimits = GesDocumentLimits.stores
    @exclusivity(unchecked) var bytes: Int64 = 0
    @exclusivity(unchecked) var inBlock = false

    // Whether a function call runs, and the number and the first row of its running or last block; rows before it come from
    // earlier blocks. The number is 0 outside a call (StorageCalls.swift).
    @exclusivity(unchecked) var inCall = false
    @exclusivity(unchecked) var block = 0
    @exclusivity(unchecked) var blockRows = 0
    // The rows of earlier blocks that this one touched, with what it found of them in `Row.before`.
    @exclusivity(unchecked) var kept: [Row] = []
    // The logical bytes the accepted blocks add.
    @exclusivity(unchecked) var callBytes: Int64 = 0
    // The transaction id the accepted blocks share, 0 before the first.
    @exclusivity(unchecked) var callId: Int64 = 0
    @exclusivity(unchecked) var callDelta: Int64 = 0
    // The transactions of the call in the order of their ids, which follow `log.lastId`, and the keys whose result the host keeps.
    @exclusivity(unchecked) var callTransactions: [HeldTransaction] = []
    @exclusivity(unchecked) var callKeys: [(key: GesIdempotencyKey, id: Int64)] = []
    @exclusivity(unchecked) var callStores: [GesInternalStore] = []
    @exclusivity(unchecked) var callPending = 0

    init(logCapacity: Int, clock: GesCallClock) {
        keys = GesIdempotencyKeys(clock: clock)
        log = GesTransactionLog(capacity: logCapacity, keys: keys)
        conflicts = GesInternalStore.conflicts()
        stores[GesHandleType.conflictTypeName] = conflicts
        log.storage = self
    }

    // The built-in `@Conflict` store of parked conflicts (specs/HostRuntime.md#parked-conflicts).
    let conflicts: GesInternalStore

    // The most UTF-8 bytes of one printed value of a parked conflict.
    var conflictTextLimit = defaultConflictTextLimit

    static let defaultConflictTextLimit = 4096

    // The conflicts the running change request parks; its commit then writes only their `@Conflict` entries.
    @exclusivity(unchecked) private(set) var parked = 0

    var allStores: Dictionary<String, GesInternalStore>.Values { stores.values }

    // The entries the latest commit inserted, changed or removed in stores with watchers; the host takes them after the commit.
    @exclusivity(unchecked) var events: [GesStoreEvent] = []

    // The native store listeners by type name in registration order (specs/HostRuntime.md#store-listeners); a store takes its
    // listeners when it is created.
    private var listeners: [String: [any GesStoreListener]] = [:]

    func setListeners(_ listeners: [String: [any GesStoreListener]]) {
        self.listeners = listeners
        for store in stores.values { store.listeners = listeners[store.type.name] ?? [] }
    }

    // The stores of the host's own storage that have listeners and entries, in the scalar order of their type names: those a
    // reset without the storage empties and reports (specs/HostRuntime.md#store-listeners).
    func listenedOwnStores() -> [GesInternalStore] {
        stores.values.filter { $0.source == nil && !$0.listeners.isEmpty && $0.count > 0 }.sorted { GesText.scalarLess($0.type.name, $1.type.name) }
    }

    func setCommitWriter(_ writer: any GesCommitWriter, keepsTexts: Bool) {
        self.keepsTexts = keepsTexts
        self.writer = writer
        writtenCommit = GesStorageCommit(host!)
    }

    func store(_ typeName: String) -> GesInternalStore? { stores[typeName] }

    // Adds the route of a type another host owns; the builder checks that the host owns no source for it.
    func addRoute(_ type: GesHandleType, _ route: any GesChangeRoute) {
        routes[type.name] = GesRoutedType(type: type, route: route, fieldNames: type.resolved.state!.declaredNames)
    }

    // The routed type of a name, or nil when the host has no route for it.
    func routed(_ typeName: String) -> GesRoutedType? { routes.isEmpty ? nil : routes[typeName] }

    // Records one operation of the running block on a routed type; a second route rejects the block.
    func record(_ routed: GesRoutedType, _ operation: GesChangeOperation) {
        if let route {
            if route.route !== routed.route { reject(.severalSources) }
        } else {
            route = routed
        }
        operations.append(operation)
    }

    // Whether an earlier operation of the running block replaced the place; a later one there carries no base
    // (specs/HostRuntime.md#change-bases).
    func replaced(_ typeName: String, _ entry: GesHandle, _ path: GesChangePath) -> Bool {
        operations.contains { $0.replaces(typeName, entry, path) }
    }

    func clearRoutedSend() {
        pendingSend = nil
        clearOperations()
    }

    func clearOperations() {
        if !operations.isEmpty { operations.removeAll(keepingCapacity: true) }
        route = nil
    }

    // Whether a handle type name is one of the host's internal types, the built-in `@Transaction` included.
    func isInternal(_ typeName: String) -> Bool { stores[typeName]?.type.isInternal == true || typeName == GesHandleType.transactionTypeName }

    // The store of a declaration and whether it was created; the same name with another declaration hash or entry size is a
    // conflict and gives nil.
    func declare(_ type: GesHandleType, _ hash: UInt64, _ entryBytes: Int64) -> (store: GesInternalStore, created: Bool)? {
        if let store = stores[type.name] { return store.hash == hash && store.maxEntryBytes == entryBytes ? (store, false) : nil }
        let store = GesInternalStore(type: type, hash: hash, entryBytes: entryBytes)
        store.listeners = listeners[type.name] ?? []
        stores[type.name] = store
        return (store, true)
    }

    // The store of an external type the host owns (specs/HostRuntime.md#sources): its own storage without a source, or
    // the shadow of a native source, writable or read-only.
    func declareExternal(_ type: GesHandleType, _ source: (any GesHandleResolver)?, _ writable: Bool) -> GesInternalStore {
        let store = GesInternalStore(type: type, source: source, writable: writable)
        store.listeners = listeners[type.name] ?? []
        stores[type.name] = store
        if source is any GesHandleSource && writable { self.writable.append(store) }
        if source != nil { return store }
        for other in stores.values {
            linkRoot(store, other)
            if other !== store { linkRoot(other, store) }
        }
        return store
    }

    // Links a store with its root's when the host's own storage keeps both and an entry needs its root.
    private func linkRoot(_ store: GesInternalStore, _ root: GesInternalStore) {
        guard store.type.livesWithRoot, store.source == nil, root.source == nil, store.type.root!.name == root.type.name else { return }
        rooted = true
        if store.type.onRemove == .restrict { restricted = true }
        store.rootStore = root
        let at = root.dependents.firstIndex { GesText.scalarLess(store.type.name, $0.type.name) } ?? root.dependents.count
        root.dependents.insert(store, at: at)
    }

    // The keyed types with `on remove cascade` or `on remove restrict`, with their roots, whose rule has no effect here: the
    // host owns the type or its root, but does not keep both in its own storage. In type order.
    func inactiveRootRules() -> [(type: String, root: String)] {
        var inactive: [String: String] = [:]
        for store in stores.values where store.external {
            if store.type.isKeyed && store.type.livesWithRoot && store.rootStore == nil { inactive[store.type.name] = store.type.root!.name }
            for name in store.type.ruledTypes where stores[name]?.rootStore == nil { inactive[name] = store.type.name }
        }
        return inactive.keys.sorted(by: GesText.scalarLess).map { ($0, inactive[$0]!) }
    }

    // Loads the committed state of a native source's entry into its shadow before a block changes it; nothing for an
    // entry the shadow holds or a missing one.
    func shadow(_ store: GesInternalStore, _ key: GesHandle, _ state: GesValue) {
        var slot = store.find(key)
        if slot >= 0 || state.isNothing { return }
        if store.count == 0 { shadowed.append(store) }
        slot = store.insert(~slot, key)
        var fields = [GesValue](repeating: .nothing, count: store.fieldCount)
        store.readState(state, into: &fields, 0)
        store.write(slot, fields[...], 0, false)
    }

    // Takes back a store that a failed Load created and no Program uses.
    func forget(_ typeName: String) {
        if let store = stores[typeName], store.count == 0 { stores[typeName] = nil }
    }

    func clear() {
        // Native sources keep their objects; only the host's own storage is cleared.
        for store in stores.values where store.source == nil { store.clear() }
        clearRows()
        clearShadows()
        clearOperations()
        inBlock = false
        bytes = 0
    }

    // Whether the running or last block is a `transaction overwrite` block, whose routed operations carry no base.
    @exclusivity(unchecked) private(set) var overwrite = false

    func begin(overwrite: Bool = false) {
        // Nothing of the block before may be left, except in a function call, whose accepted blocks stay staged.
        if inCall {
            beginCallBlock()
        } else {
            if rowCount > 0 { clearRows() }
            if !shadowed.isEmpty { clearShadows() }
        }
        clearOperations()
        inBlock = true
        self.overwrite = overwrite
        proposalChecked = false
        parked = 0
        limitExempt = false
        kind = .block
        author = 0
        replaced = nil
        if !orphans.isEmpty { orphans = [] }
        key = nil
        reason = .none
        detail = nil
        clearIssues()
        failedEntry = nil
    }

    // Begins a keyed block: returns the transaction id of the key's first result, which the block then reports without
    // running, or 0 for a new key, which the commit records. A new key over the bounds rejects the block with ownerLimit.
    func begin(overwrite: Bool, key: GesIdempotencyKey) -> Int64 {
        begin(overwrite: overwrite)
        if !keys.enabled { return 0 }
        let first = inCall ? findCallKey(key) : keys.find(key)
        if first != 0 {
            inBlock = false
            return first
        }
        self.key = key
        if !keys.hasRoom(key.author, held: inCall ? callKeys.count : 0) { reject(.ownerLimit) }
        return 0
    }

    // Settles a pending transaction in the log and its key.
    func settle(_ id: Int64, _ reason: GesTransactionReason, _ detail: String?, conflicts: Int = 0, issues: GesLoggedIssues? = nil) {
        log.settle(id, reason, detail, conflicts: conflicts, issues: issues)
        keys.settle(id, reason, detail, conflicts, issues)
    }

    var rejected: Bool { reason != .none }

    // The reason of the running block's rejection; none while it is not rejected.
    var rejection: GesTransactionReason { reason }

    // Whether the running block is a compensation, which the storage limit never refuses (specs/HostRuntime.md#compensation).
    @exclusivity(unchecked) var limitExempt = false

    // Makes the running block a load, which never cascades (specs/HostRuntime.md#entries-and-their-root).
    func beginLoad() {
        replaced = []
        kind = .load
    }

    // Makes the running block a change request of a party or the compensation of one.
    func setOrigin(_ kind: GesStorageCommitKind, _ author: Int) {
        self.kind = kind
        self.author = author
    }

    // Replaces every entry of a store by those the load writes next.
    func replace(_ store: GesInternalStore) {
        replaced!.insert(ObjectIdentifier(store))
        removeAll(store, nil)
    }

    // Rejects the running block; the first reason stays.
    func reject(_ reason: GesTransactionReason, _ detail: String? = nil) {
        if self.reason != .none { return }
        self.reason = reason
        self.detail = detail
    }

    // Replaces the running block's reason, as a conflict outranks the replay's own failure; the earlier rejection's issues
    // go with it.
    func override(_ reason: GesTransactionReason) {
        self.reason = reason
        detail = nil
        runningIssues.removeAll(keepingCapacity: true)
        if failure != nil { failure = nil }
    }

    // The failure that rejected the running block with #failedValue and the place a verb would have written it to; nil without.
    @exclusivity(unchecked) private var failure: GesRejectedFailure?

    // Rejects the running block because a verb would write a failure (specs/Language.md#failures-in-a-transaction): the first in
    // canonical order the value holds, below the path of the verb, whose entry is nil where it is not known. False when the
    // value holds none, or only those that their `:Failure` alternatives in the state schema take at the place of a `set` or an
    // `append` (specs/Schemas.md#failures).
    func rejectFailure(_ value: GesValue, _ entry: GesHandle?, _ path: String, _ state: GesResolvedDeclaration? = nil, _ place: GesChangePath = .entry, append: Bool = false) -> Bool {
        if !value.holdsFailure { return false }
        if rejected { return true }
        let types = state.flatMap { $0.reachesFailure ? GesStatePlaces.types($0, place, append: append) : nil }
        guard let failure = GesRejectedFailure.of(value, entry, path, types) else { return false }
        reason = .failedValue
        self.failure = failure
        return true
    }

    // Rejects the running block because an arithmetic verb has no result for its present operands, at the whole place of the
    // verb or, from 0, at an element of its List. The caller then names the place.
    func rejectInvalidMath(_ element: Int) {
        if rejected { return }
        reason = .failedValue
        failure = GesRejectedFailure(.invalidMath, nil, element < 0 ? "" : "[\(element + 1)]")
        isUnplaced = true
    }

    // Names the entry and the place of the verb that rejectInvalidMath rejected; nothing after any other end of the verb.
    func placeFailure(_ entry: GesHandle?, _ path: GesChangePath) {
        if isUnplaced { placeFailure(entry, path.text ?? "") }
    }

    func placeFailure(_ entry: GesHandle?, _ path: String) {
        if !isUnplaced { return }
        isUnplaced = false
        failure = GesRejectedFailure(.invalidMath, entry, path + failure!.path)
    }

    @exclusivity(unchecked) private var isUnplaced = false

    // The tag of the failure that rejected the running block.
    var failureTag: String? { failure?.value.failureTag }

    // Adds an issue of the running change request's rejection; the caller adds them in ascending operation order.
    func addIssue(_ operations: [GesChangeOperation], _ issue: GesChangeIssue) {
        issueOperations = operations
        runningIssues.append(issue)
    }

    // Lets go of the request's operations too, whose bases hold states.
    func clearIssues() {
        if failure != nil { failure = nil }
        if issueOperations.isEmpty { return }
        runningIssues.removeAll(keepingCapacity: true)
        issueOperations = []
    }

    // The issues of the running block's rejection with the operations they name; nil without issues.
    var issues: GesLoggedIssues? { runningIssues.isEmpty ? failure.map(GesLoggedIssues.init) : GesLoggedIssues(runningIssues, issueOperations, failure) }

    // The entry that rejected the block in the last check: its state broke its type's record rules (#fieldRule), or it has no
    // root (#missingRoot), then the first in handle order.
    @exclusivity(unchecked) var failedEntry: GesHandle?
    // The place in the failed entry's state that broke a rule, as far as a change path reaches; empty when it is not known.
    var failedPlace: [GesChangePathStep] = []

    // Parks the running change request's conflicts (specs/HostRuntime.md#parked-conflicts): its own changes are dropped, and
    // the caller stages one `@Conflict` entry per conflict, which the commit writes while it logs the request as rejected.
    func park(_ conflicts: Int) {
        clearRows()
        clearShadows()
        clearOperations()
        parked = conflicts
    }

    // The committed slot of a row's entry, or the complement of the one it would take.
    func slotOf(_ row: Row) -> Int {
        let store = row.store!
        if row.layout != store.layout {
            row.slot = store.find(row.key!)
            row.layout = store.layout
        }
        return row.slot
    }

    // The state of an entry as the running block leaves it; Nothing for a missing or removed entry.
    func stagedState(_ store: GesInternalStore, _ key: GesHandle) -> GesValue {
        let found = findRow(store, key)
        if found >= 0 {
            let row = rows[found]
            return row.exists ? recordOf(row) : .nothing
        }
        let slot = store.find(key)
        return slot >= 0 ? store.record(slot) : .nothing
    }

    // The pending row of an entry, made from its committed fields or from the defaults when it is missing or removed.
    func upsert(_ store: GesInternalStore, _ key: GesHandle) -> Int {
        let found = findRow(store, key)
        if found >= 0 {
            let existing = rows[found]
            if inCall { keep(existing) }
            if !existing.exists {
                existing.touch()
                for field in 0..<store.fieldCount { existing.fields[field] = store.defaults[field] }
                existing.exists = true
                existing.recreated = true
            }
            return found
        }
        let made = newRow(store, key)
        let slot = slotOf(made)
        made.existed = slot >= 0
        made.exists = true
        if slot >= 0 {
            for field in 0..<store.fieldCount { made.fields[field] = store.field(slot, field) }
        } else {
            for field in 0..<store.fieldCount { made.fields[field] = store.defaults[field] }
        }
        return rowCount - 1
    }

    // Marks an entry removed; a missing one stays missing.
    func remove(_ store: GesInternalStore, _ key: GesHandle) {
        let found = findRow(store, key)
        if found >= 0 {
            if inCall { keep(rows[found]) }
            rows[found].touch()
            rows[found].exists = false
            return
        }
        if store.find(key) < 0 { return }
        let made = newRow(store, key)
        made.existed = true
        made.exists = false
    }

    // Removes every entry of a store, or every part of one root.
    func removeAll(_ store: GesInternalStore, _ root: GesHandle?) {
        for index in 0..<rowCount {
            let row = rows[index]
            if row.store === store && (root == nil || GesHandle.keyEquals(row.key!.id, root!.id)) {
                if inCall { keep(row) }
                row.touch()
                row.exists = false
            }
        }
        for slot in 0..<store.count {
            let key = store.key(slot)
            if let root, !GesHandle.keyEquals(key.id, root.id) { continue }
            if findRow(store, key) >= 0 { continue }
            let made = newRow(store, key)
            made.existed = true
            made.exists = false
        }
    }

    func field(_ row: Int, _ field: Int) -> GesValue { rows[row].fields[field] }

    func setField(_ row: Int, _ field: Int, _ value: GesValue) {
        let target = rows[row]
        target.touch()
        target.fields[field] = value
    }

    func keyOf(_ row: Int) -> GesHandle { rows[row].key! }

    func fields(_ row: Int) -> ArraySlice<GesValue> { rows[row].fields[0..<rows[row].store!.fieldCount] }

    // Overwrites the fields of a row from a Record of its store's state type; false when it is no such Record.
    func readRecord(_ row: Int, _ record: GesValue) -> Bool {
        let target = rows[row]
        target.touch()
        return target.store!.readRecord(record, into: &target.fields, 0)
    }

    // Overwrites the fields of a row from a state Record by name; an absent field is Nothing.
    func readState(_ row: Int, _ state: GesValue) {
        let target = rows[row]
        target.touch()
        target.store!.readState(state, into: &target.fields, 0)
    }

    // The next row of the store from the cursor on that exists, for the normalization loop; -1 when none is left.
    func next(_ store: GesInternalStore, _ cursor: inout Int) -> Int {
        while cursor < rowCount {
            let row = rows[cursor]
            cursor += 1
            // An entry that only earlier blocks of a function call touched is normalized already.
            if row.store === store && row.exists && row.block == block { return cursor - 1 }
        }
        return -1
    }

    // Commits or rejects the running block and returns its transaction id.
    func commit(_ observer: (any GesRuntimeObserver)?, _ vm: GesVirtualMachine?) throws -> Int64 {
        inBlock = false
        if inCall { return endCallBlock(vm!) }
        if !operations.isEmpty { return commitRouted(observer) }
        var delta: Int64 = 0
        // A change request's proposal was checked and normalized already, and nothing changed its rows since.
        if reason == .none && !proposalChecked { checkOneSource() }
        if reason == .none && !proposalChecked { normalizeExternal() }
        if rooted && reason == .none {
            if replaced != nil {
                checkLoadedRoots()
            } else if checkRoots() {
                cascade()
            }
        }
        if reason == .none {
            for index in 0..<rowCount {
                let row = rows[index]
                let store = row.store!
                // A native source's entries are its own; only the host's storage counts against the limit.
                if store.source != nil {
                    row.newBytes = 0
                    continue
                }
                let slot = row.existed ? slotOf(row) : -1
                let oldBytes = slot >= 0 ? store.entryBytes(slot) : 0
                if !row.exists {
                    row.newBytes = 0
                } else if slot < 0 {
                    row.newBytes = GesInternalStore.entryBytesOf(row.key!, row.fields[0..<store.fieldCount])
                } else {
                    row.newBytes = oldBytes
                    for field in 0..<store.fieldCount { row.newBytes += GesInternalStore.moreBytes(row.fields[field], than: store.field(slot, field)) }
                }
                delta += row.newBytes - oldBytes
            }
            if limit > 0 && !limitExempt && delta > 0 && bytes + delta > limit { reason = .storageLimit }
        }

        if reason == .none && !writable.isEmpty { try commitSources() }
        if writer != nil && reason == .none { try writeCommit() }
        let parkedNow = reason == .none ? parked : 0
        // A parked request's issues name its conflicts; a parked request the commit rejects after all has none.
        let logged = parkedNow > 0 || (reason != .none && parked == 0) ? issues : nil
        let id = parkedNow > 0 ? log.add(.conflict, nil, conflicts: parkedNow, issues: logged) : log.add(reason, detail, issues: logged, orphanType: reason == .missingRoot ? failedEntry!.typeName : nil)
        recordKey(id, parkedNow > 0 ? .conflict : reason, parkedNow > 0 ? nil : detail, parkedNow, pending: false, logged)
        clearIssues()
        if reason != .none {
            clearRows()
            clearShadows()
            observer?.transactionRejected(id: id, reason: reason)
            return id
        }

        if rowCount > searchedRows {
            applyMany(vm)
        } else {
            for index in 0..<rowCount { apply(rows[index], vm) }
        }
        bytes += delta
        clearRows()
        clearShadows()
        if parkedNow > 0 { observer?.transactionRejected(id: id, reason: .conflict) } else { observer?.transactionCommitted(id: id, delta: delta) }
        return id
    }

    // Commits a block that changes a type another host owns (specs/HostRuntime.md#change-requests): it may write no other
    // source, and its transaction stays pending until the owner's answer; the host sends the operations through the route.
    private func commitRouted(_ observer: (any GesRuntimeObserver)?) -> Int64 {
        if reason == .none {
            for index in 0..<rowCount where writes(rows[index]) {
                reason = .severalSources
                break
            }
        }
        if reason == .none && pendingLimit > 0 && log.pendingCount >= pendingLimit { reason = .pendingLimit }
        clearRows()
        clearShadows()
        if reason != .none {
            clearOperations()
            let logged = issues
            let rejected = log.add(reason, detail, issues: logged)
            recordKey(rejected, reason, detail, 0, pending: false, logged)
            clearIssues()
            observer?.transactionRejected(id: rejected, reason: reason)
            return rejected
        }
        let id = log.addPending()
        let sent = key?.value
        recordKey(id, .none, nil, 0, pending: true)
        pendingSend = (id, route!, sent)
        return id
    }

    // Records the key of a change request the owner proposes to a participant as pending.
    func recordPendingKey(_ id: Int64) { recordKey(id, .none, nil, 0, pending: true) }

    private func recordKey(_ id: Int64, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int, pending: Bool, _ issues: GesLoggedIssues? = nil) {
        guard let key else { return }
        self.key = nil
        keys.record(key, id, reason, detail, conflicts, pending: pending, issues: issues)
    }

    // Checks a change request's staged rows for a participant, which applies them itself (specs/HostRuntime.md#change-requests):
    // one source and the state schema, as a commit does. Returns false when the block is rejected; the caller then commits it
    // to log the rejection, or else collects the changes and discards the block.
    func checkProposal() -> Bool {
        failedEntry = nil
        failedPlace = []
        if reason == .none { checkOneSource() }
        if reason == .none { normalizeExternal() }
        if rooted && reason == .none { checkRoots() }
        proposalChecked = reason == .none
        return proposalChecked
    }

    // Whether `checkProposal` accepted the running block's rows, so that its commit neither checks nor normalizes them again.
    @exclusivity(unchecked) private var proposalChecked = false

    // Rejects a block that leaves an entry it writes without its root (specs/HostRuntime.md#entries-and-their-root): one it
    // creates, or one whose root it removes. An entry that had no root before the block may change. The state after all
    // operations counts, so their order does not matter. A removed root with an entry declared `on remove restrict` rejects
    // the block as well.
    @discardableResult
    private func checkRoots() -> Bool {
        for index in 0..<rowCount {
            let row = rows[index]
            guard let root = row.store!.rootStore, row.exists, row.recreated || writes(row) else { continue }
            let id = row.key!.id
            if rootExists(root, id) { continue }
            if !row.existed || root.hasId(root.findId(id), id) { orphan(row.key!) }
        }
        if restricted { checkRestricted() }
        return reason == .none
    }

    // Rejects a block that removes a root while an entry of it declared `on remove restrict` stays.
    private func checkRestricted() {
        for index in 0..<rowCount {
            let row = rows[index]
            if row.exists || !row.existed { continue }
            let id = row.key!.id
            for store in row.store!.dependents where store.type.onRemove == .restrict {
                let touched = hasRows(store, rowCount)
                var slot = store.findId(id)
                while store.hasId(slot, id) {
                    let key = store.key(slot)
                    slot += 1
                    let known = touched ? findRow(store, key) : -1
                    if known >= 0 && !rows[known].exists { continue }
                    // The entries of one root are in handle order, so its first one decides.
                    orphan(key)
                    break
                }
            }
        }
    }

    // Rejects the block for an entry without its root; the first one in handle order stays the failed entry.
    func orphan(_ key: GesHandle) {
        if reason == .none || GesHandle.compare(key, failedEntry!) < 0 { failedEntry = key }
        reason = .missingRoot
    }

    // Removes the entries of every root the block removes that the block does not write itself; they become rows of the
    // block, so the commit treats them like its own removals.
    func cascade() {
        if !rooted { return }
        let written = rowCount
        for index in 0..<written {
            let row = rows[index]
            if row.exists || !row.existed { continue }
            let id = row.key!.id
            for store in row.store!.dependents {
                let touched = hasRows(store, written)
                var slot = store.findId(id)
                while store.hasId(slot, id) {
                    let key = store.key(slot)
                    slot += 1
                    // checkRoots passed, so a row of the block that still exists leaves its entry unchanged.
                    let known = touched ? findRow(store, key) : -1
                    if known >= 0 {
                        rows[known].touch()
                        rows[known].exists = false
                        continue
                    }
                    let made = newRow(store, key)
                    made.existed = true
                    made.exists = false
                }
            }
        }
    }

    // Rejects a load that leaves an entry without its root in a type it replaces or whose root's type it replaces, and
    // collects all of them; a load never cascades, since it would delete entries its document does not mention.
    private func checkLoadedRoots() {
        let replaced = replaced!
        var found: [GesHandle] = []
        for store in stores.values {
            guard let root = store.rootStore, replaced.contains(ObjectIdentifier(store)) || replaced.contains(ObjectIdentifier(root)) else { continue }
            var roots = Set<GesHandle>()
            remaining(root) { roots.insert($0) }
            let typeName = root.type.name
            remaining(store) { key in
                let rootKey = GesHandle.fromWire(typeName: typeName, id: key.id, version: .nothing, part: .nothing, isKeyed: false)
                if roots.contains(rootKey) { return }
                orphan(key)
                found.append(key)
            }
        }
        orphans = found.sorted { GesHandle.compare($0, $1) < 0 }
    }

    // Visits the keys a store holds after the block.
    private func remaining(_ store: GesInternalStore, _ visit: (GesHandle) -> Void) {
        var known = Set<GesHandle>()
        for index in 0..<rowCount where rows[index].store === store {
            let row = rows[index]
            known.insert(row.key!)
            if row.exists { visit(row.key!) }
        }
        for slot in 0..<store.count where !known.contains(store.key(slot)) { visit(store.key(slot)) }
    }

    // Takes back what a compensation must not do to a root and its entries (specs/HostRuntime.md#compensation): the removal of
    // a root that still has entries, then the restoration of an entry without its root. Returns whether it took back any.
    func keepRoots() -> Bool {
        if !rooted { return false }
        var kept = false
        for index in 0..<rowCount {
            let row = rows[index]
            if row.store!.dependents.isEmpty || row.exists || !row.existed || !hasEntries(row) { continue }
            takeBack(row)
            kept = true
        }
        for index in 0..<rowCount {
            let row = rows[index]
            guard let root = row.store!.rootStore, row.exists, !row.existed, !rootExists(root, row.key!.id) else { continue }
            takeBack(row)
            kept = true
        }
        return kept
    }

    // Whether a root of the block has committed entries that the block does not remove.
    private func hasEntries(_ root: Row) -> Bool {
        let id = root.key!.id
        for store in root.store!.dependents {
            var slot = store.findId(id)
            while store.hasId(slot, id) {
                let known = findRow(store, store.key(slot))
                if known < 0 || rows[known].exists { return true }
                slot += 1
            }
        }
        return false
    }

    // Makes a row leave its entry as it is.
    private func takeBack(_ row: Row) {
        row.touch()
        row.exists = row.existed
        let store = row.store!
        let slot = slotOf(row)
        if slot < 0 { return }
        for field in 0..<store.fieldCount { row.fields[field] = store.field(slot, field) }
    }

    // Whether a store holds the root with the id after the block.
    func rootExists(_ root: GesInternalStore, _ id: GesValue) -> Bool {
        if rowCount > searchedRows {
            let known = findIndexed(root, GesHandle.fromWire(typeName: root.type.name, id: id, version: .nothing, part: .nothing, isKeyed: false))
            return known >= 0 ? rows[known].exists : root.hasId(root.findId(id), id)
        }
        for index in 0..<rowCount {
            let row = rows[index]
            if row.store === root && GesHandle.keyEquals(row.key!.id, id) { return row.exists }
        }
        return root.hasId(root.findId(id), id)
    }

    // Whether one of the first rows belongs to the store; a large block, which finds a row by its key at once, does not look.
    private func hasRows(_ store: GesInternalStore, _ count: Int) -> Bool {
        if count > searchedRows { return true }
        for index in 0..<count where rows[index].store === store { return true }
        return false
    }

    // The entries the staged rows change, in row order, with their state before and after the block; Nothing for a missing
    // entry or a removed one.
    func collectChanges(_ changes: inout [(entry: GesHandle, current: GesValue, proposed: GesValue)]) {
        for index in 0..<rowCount {
            let row = rows[index]
            if !writes(row) { continue }
            let store = row.store!
            let slot = slotOf(row)
            changes.append((row.key!, slot >= 0 ? store.record(slot) : .nothing, row.exists ? recordOf(row) : .nothing))
        }
    }

    // The states a script reads of an entry before and after the running block (specs/Language.md#change-requests): `current` and
    // `proposed`, which `collectChanges` gave, with their computed fields; the commit keeps the second one.
    func readStates(_ store: GesInternalStore, _ key: GesHandle, _ current: GesValue, _ proposed: GesValue) -> (current: GesValue, proposed: GesValue) {
        let slot = store.find(key)
        let before = current.isNothing ? current : store.state(slot)
        if proposed.isNothing { return (before, proposed) }
        let found = findRow(store, key)
        let row = rows[found]
        if row.state.isNothing { row.state = store.state(of: recordOf(row), slot) }
        return (before, row.state)
    }

    // The state Record of the entry a row leaves.
    func recordOf(_ row: Row) -> GesValue {
        let store = row.store!
        if !store.external { return store.stateRecord(row.fields[0..<store.fieldCount]) }
        if row.record.isNothing { row.record = store.stateRecord(row.fields[0..<store.fieldCount]) }
        return row.record
    }

    // Ends a block without writing it.
    func discard() {
        inBlock = false
        clearRows()
        clearShadows()
        clearOperations()
    }

    // Rejects a block that writes the types of more than one source (specs/HostRuntime.md#sources): the host's own
    // storage, internal stores included, is one source and the type of each native source another, so the block makes at
    // most one commit call and stays all or nothing. A row that leaves its entry as it found it writes no source.
    func checkOneSource() {
        // Without a store of a native source, all rows write the host's own storage.
        if !(0..<rowCount).contains(where: { rows[$0].store!.source != nil }) { return }
        var first: AnyObject?
        for index in 0..<rowCount {
            let row = rows[index]
            if !writes(row) { continue }
            let store = row.store!
            let source: AnyObject = store.source == nil ? self : store
            if first == nil {
                first = source
            } else if first !== source {
                reason = .severalSources
                return
            }
        }
    }

    // Whether a row changes its entry: it creates, removes or changes a field of it.
    func writes(_ row: Row) -> Bool {
        if let known = row.writes { return known }
        let writes = compare(row)
        row.writes = writes
        return writes
    }

    private func compare(_ row: Row) -> Bool {
        let store = row.store!
        let slot = slotOf(row)
        if !row.exists { return slot >= 0 }
        if slot < 0 { return true }
        for field in 0..<store.fieldCount where !store.holds(slot, field, row.fields[field]) { return true }
        return false
    }

    // Writes one committed row into its store, forgets the states read of its entry and records the store event.
    func apply(_ row: Row, _ vm: GesVirtualMachine?, many: Bool = false) {
        let store = row.store!
        let key = row.key!
        var slot = slotOf(row)
        if !row.exists {
            if slot < 0 { return }
            if store.recordsEvents { events.append(.init(store: store, key: key, kind: .remove)) }
            vm?.forgetHandleState(key, store.source == nil ? store.revision(slot) : -1, true)
            if many { store.release(slot) } else { store.remove(slot) }
            return
        }
        let fields = row.fields[0..<store.fieldCount]
        if slot < 0 || row.inserted {
            if slot < 0 {
                if store.source != nil && store.count == 0 { shadowed.append(store) }
                slot = store.insert(~slot, key)
            }
            row.inserted = false
            vm?.forgetHandleState(key, -1, true)
            store.write(slot, fields, row.newBytes, true, record: row.record, state: row.state, text: row.text)
            if store.recordsEvents { events.append(.init(store: store, key: key, kind: .insert)) }
            return
        }
        let changed = writes(row)
        if changed { vm?.forgetHandleState(key, store.source == nil ? store.revision(slot) : -1, false) }
        store.write(slot, fields, row.newBytes, changed, record: row.record, state: row.state, text: row.text)
        if changed && store.recordsEvents { events.append(.init(store: store, key: key, kind: .change)) }
    }

    // Writes the rows of a large block as `apply` does one by one, but moves the entries of a store only twice: once to make room
    // for all new keys, once to close the gaps of the removed ones.
    func applyMany(_ vm: GesVirtualMachine?) {
        var created: [Row] = []
        for index in 0..<rowCount where rows[index].exists && slotOf(rows[index]) < 0 { created.append(rows[index]) }
        created.sort { GesHandle.compare($0.key!, $1.key!) < 0 }
        var from = 0
        while from < created.count {
            let store = created[from].store!
            var to = from + 1
            while to < created.count && created[to].store === store { to += 1 }
            if store.source != nil && store.count == 0 { shadowed.append(store) }
            let slots = store.insertAll(created[from..<to].map { $0.key! })
            for (index, slot) in slots.enumerated() {
                let row = created[from + index]
                row.inserted = true
                row.slot = slot
                row.layout = store.layout
            }
            from = to
        }
        for index in 0..<rowCount { apply(rows[index], vm, many: true) }
        for store in stores.values { store.compact() }
    }

    // Checks every entry a block leaves in an external store against the state schema and takes its normalized fields;
    // an entry that does not fit rejects the block.
    private func normalizeExternal() {
        for index in 0..<rowCount {
            let row = rows[index]
            let store = row.store!
            if !row.exists || !store.external { continue }
            row.touch()
            if !store.normalize(&row.fields, slotOf(row)) {
                reason = .fieldRule
                failedEntry = row.key
                failedPlace = GesSchemaValueCheck.failingPlace(recordOf(row).asMap!, store.type.resolved.state!, store.type.names)
                return
            }
        }
    }

    // Hands the one writable native source the block writes its changes, in key order; a source that throws rejects it.
    func commitSources() throws {
        for store in writable {
            let source = store.source as! any GesHandleSource
            changes.removeAll(keepingCapacity: true)
            for index in 0..<rowCount {
                let row = rows[index]
                if row.store !== store { continue }
                let key = row.key!
                let slot = slotOf(row)
                if !row.exists {
                    if slot < 0 { continue }
                    changes.append(GesHandleChange(kind: .removed, handle: key))
                } else if slot < 0 {
                    changes.append(GesHandleChange(kind: .created, handle: key, state: recordOf(row)))
                } else {
                    if !writes(row) { continue }
                    changes.append(GesHandleChange(kind: .changed, handle: key, state: recordOf(row)))
                }
            }
            if changes.isEmpty { continue }
            changes.sort { GesHandle.compare($0.handle, $1.handle) < 0 }
            host?.beginStorageCallback()
            defer {
                host?.endStorageCallback()
                // The changes are valid only during the call; the reused list keeps none after it.
                changes.removeAll(keepingCapacity: true)
            }
            do {
                try source.commit(changes)
            } catch let fault as any GesFatalRuntimeError {
                throw fault
            } catch {
                reason = .sourceFailed
            }
            return
        }
    }

    // Hands the commit writer a block that changes entries of types the host stores itself; a writer that throws rejects it.
    func writeCommit() throws {
        var changes = false
        var index = 0
        while index < rowCount && !changes {
            changes = rows[index].store!.ownStorage && writes(rows[index])
            index += 1
        }
        if !changes { return }
        let commit = writtenCommit!
        host!.beginStorageCallback()
        commit.begin(kind, callId != 0 ? callId : log.lastId + 1, author)
        defer {
            commit.end()
            host!.endStorageCallback()
        }
        do {
            try writer!.write(commit)
        } catch let fault as any GesFatalRuntimeError {
            throw fault
        } catch let refusal as GesDocumentError where refusal.code == GesDocumentDiagnostic.limitExceeded && refusal.limitName != nil {
            // A print the host could not load tells itself apart, because a smaller change or a higher limit helps
            // (specs/HostRuntime.md#store-document-limits).
            reason = .documentLimit
        } catch {
            reason = .sourceFailed
        }
    }

    // The names of the types the commit writer hears of, in the order the block first changes them.
    func commitTypes() -> [String] {
        var types: [String] = []
        for index in 0..<rowCount {
            let row = rows[index]
            let store = row.store!
            if store.ownStorage && writes(row) && !types.contains(store.type.name) { types.append(store.type.name) }
        }
        return types
    }

    // The changes the commit writer hears of, in the order `apply` makes them, with the revisions it will give them.
    func commitChanges() -> [GesCommitChange] {
        var changes: [GesCommitChange] = []
        var revisions: [(store: GesInternalStore, revision: Int64)] = []
        for index in 0..<rowCount {
            let row = rows[index]
            let store = row.store!
            if !store.ownStorage || !writes(row) { continue }
            var revision: Int64 = 0
            if store.type.version == .revision {
                let at = revisions.firstIndex { $0.store === store } ?? revisions.count
                if at == revisions.count { revisions.append((store, store.lastRevision)) }
                revisions[at].revision += 1
                revision = revisions[at].revision
            }
            let key = row.key!
            let kind: GesHandleChangeKind = !row.exists ? .removed : slotOf(row) < 0 ? .created : .changed
            let state = row.exists ? recordOf(row) : .nothing
            changes.append(GesCommitChange(kind: kind, handle: key.withoutVersion(), state: state, revision: revision))
        }
        return changes
    }

    // The entries the running block leaves in a store it touches or removes from it, in key order; the fields of a removed
    // one are nil. `row` is what rowText takes.
    func stagedEntries(_ store: GesInternalStore) -> [(key: GesHandle, fields: [GesValue]?, row: Int)] {
        var entries: [(key: GesHandle, fields: [GesValue]?, row: Int)] = []
        for index in 0..<rowCount where rows[index].store === store {
            let row = rows[index]
            entries.append((row.key!, row.exists ? Array(row.fields[0..<store.fieldCount]) : nil, index))
        }
        entries.sort { GesHandle.compare($0.key, $1.key) < 0 }
        return entries
    }

    // Whether a print in this format and at this level takes the texts a store keeps. Only one of a commit, which `staged` says,
    // makes the store keep them, and only of the host's own storage: a native source answers anew, and what an internal type
    // writes is its Program's matter.
    func takesTexts(_ store: GesInternalStore, _ format: GesDocumentFormat, _ level: Int, staged: Bool) -> Bool {
        if store.keepsTexts(format, level) { return true }
        if !staged || !keepsTexts || !store.ownStorage { return false }
        store.keepTexts(format, level)
        // What an earlier print of the same commit left on the rows is of another format or level.
        for index in 0..<rowCount where rows[index].store === store { rows[index].text = .none }
        return true
    }

    // The text a commit print wrote of a staged row, which its store gets when the commit counts.
    func rowText(_ row: Int) -> GesEntryText { rows[row].text }

    func setRowText(_ row: Int, _ text: GesEntryText) { rows[row].text = text }

    #if DEBUG
        // Hears of a kept text that is not what its entry prints now, for the test that proves such a text is found; without one the
        // print fails an assertion.
        var staleText: ((GesHandle) -> Void)?
    #endif

    // How many entries a store holds after the running block.
    func stagedCount(_ store: GesInternalStore) -> Int {
        var count = store.count
        for index in 0..<rowCount where rows[index].store === store {
            let row = rows[index]
            count += (row.exists ? 1 : 0) - (slotOf(row) >= 0 ? 1 : 0)
        }
        return count
    }

    // Empties the shadows of native sources, which hold entries only while a block runs.
    func clearShadows() {
        for store in shadowed { store.clear() }
        shadowed.removeAll(keepingCapacity: true)
    }

    func hasRow(_ store: GesInternalStore, _ key: GesHandle) -> Bool { findRow(store, key) >= 0 }

    func findRow(_ store: GesInternalStore, _ key: GesHandle) -> Int {
        if rowCount > searchedRows { return findIndexed(store, key) }
        for index in 0..<rowCount {
            let row = rows[index]
            if row.store === store && GesHandle.compare(row.key!, key) == 0 { return index }
        }
        return -1
    }

    private func findIndexed(_ store: GesInternalStore, _ key: GesHandle) -> Int {
        if indexed < rowCount { indexRows() }
        let mask = index.count - 1
        var place = key.hashValue & mask
        while index[place] != 0 {
            let known = Int(index[place]) - 1
            if rows[known].store === store && GesHandle.compare(rows[known].key!, key) == 0 { return known }
            place = (place + 1) & mask
        }
        return -1
    }

    // Adds the rows since the last search to the table, which stays at most half full.
    private func indexRows() {
        if index.count < rowCount * 2 {
            var length = max(index.count, 256)
            while length < rowCount * 2 { length *= 2 }
            index = [Int32](repeating: 0, count: length)
            indexed = 0
        }
        let mask = index.count - 1
        while indexed < rowCount {
            var place = rows[indexed].key!.hashValue & mask
            while index[place] != 0 { place = (place + 1) & mask }
            indexed += 1
            index[place] = Int32(indexed)
        }
    }

    func newRow(_ store: GesInternalStore, _ key: GesHandle) -> Row {
        let row: Row
        if rowCount < rows.count {
            row = rows[rowCount]
        } else {
            row = Row()
            rows.append(row)
        }
        rowCount += 1
        row.store = store
        row.key = key
        row.recreated = false
        row.block = block
        row.layout = -1
        row.touch()
        if row.fields.count < store.fieldCount { row.fields = [GesValue](repeating: .nothing, count: store.fieldCount) }
        return row
    }

    func clearRows() {
        for index in 0..<rowCount { clearRow(rows[index]) }
        rowCount = 0
        proposalChecked = false
        clearIndex()
        if rows.count > Self.keptRows { rows = Array(rows[0..<Self.keptRows]) }
    }

    func clearRow(_ row: Row) {
        for field in 0..<row.fields.count { row.fields[field] = .nothing }
        row.touch()
        row.store = nil
        row.key = nil
    }

    func clearIndex() {
        if indexed == 0 { return }
        index = index.count > Self.keptRows * 4 ? [] : [Int32](repeating: 0, count: index.count)
        indexed = 0
    }
}

// The store of the built-in `@Transaction`, the transaction log: a ring of the latest transactions, read only to scripts.
// A change request that waits for a participant's answer stays readable as pending beyond the ring until it is settled.
final class GesTransactionLog: GesHandleResolver {
    static let defaultCapacity = 64
    private static let fieldNames = ["compensated", "conflicts", "detail", "failure", "issues", "orphanType", "reason", "status"]

    // The rings of the latest results, by id. They are created with the first transaction, because many hosts run none; until then
    // no id is in them. Plain values the host reads and writes at once, so they check no exclusivity at run time, as those of the
    // storage.
    @exclusivity(unchecked) private var reasons: [GesTransactionReason] = []
    @exclusivity(unchecked) private var details: [String?] = []
    // The issues of a rejected change request (specs/HostRuntime.md#answer-issues), nil without.
    @exclusivity(unchecked) private var loggedIssues: [GesLoggedIssues?] = []
    // The conflicts the owner parked for a request it rejected with `#conflict`.
    @exclusivity(unchecked) private var parkedConflicts: [Int] = []
    // The type of the entry that would have no root, of a `#missingRoot` rejection this host decided; nil without. Such a
    // result frees its key, so only the ring holds it, and a change request's answer does not carry it.
    @exclusivity(unchecked) private var orphanTypes: [String?] = []
    // Whether the owner confirmed the compensation of a transaction (specs/HostRuntime.md#compensation).
    @exclusivity(unchecked) private var compensated: [Bool] = []
    // The pending transaction ids in ascending order.
    @exclusivity(unchecked) private var pending: [Int64] = []
    // Keyed transactions keep their result readable while their key lives, beyond the ring.
    private let keys: GesIdempotencyKeys
    // Holds the transactions of a running function call, which its reads see; it owns the log.
    unowned var storage: GesStorage!

    init(capacity: Int, keys: GesIdempotencyKeys) {
        self.keys = keys
        self.capacity = capacity > 0 ? capacity : Self.defaultCapacity
    }

    private func createRings() {
        reasons = [GesTransactionReason](repeating: .none, count: capacity)
        details = [String?](repeating: nil, count: capacity)
        loggedIssues = [GesLoggedIssues?](repeating: nil, count: capacity)
        parkedConflicts = [Int](repeating: 0, count: capacity)
        orphanTypes = [String?](repeating: nil, count: capacity)
        compensated = [Bool](repeating: false, count: capacity)
    }

    // The id of the latest transaction; ids start at 1.
    @exclusivity(unchecked) private(set) var lastId: Int64 = 0

    let capacity: Int

    var pendingCount: Int { pending.count }

    func add(_ reason: GesTransactionReason, _ detail: String? = nil, conflicts: Int = 0, issues: GesLoggedIssues? = nil, orphanType: String? = nil) -> Int64 {
        if reasons.isEmpty { createRings() }
        lastId += 1
        let slot = Int(lastId % Int64(reasons.count))
        reasons[slot] = reason
        details[slot] = detail
        loggedIssues[slot] = issues
        parkedConflicts[slot] = conflicts
        orphanTypes[slot] = orphanType
        compensated[slot] = false
        return lastId
    }

    // Logs a transaction that waits for its owner's later answer.
    func addPending() -> Int64 {
        let id = add(.none)
        pending.append(id)
        return id
    }

    // Settles a pending transaction; one the ring no longer holds is forgotten.
    func settle(_ id: Int64, _ reason: GesTransactionReason, _ detail: String?, conflicts: Int = 0, issues: GesLoggedIssues? = nil) {
        guard let index = pending.firstIndex(of: id) else { return }
        pending.remove(at: index)
        if !inRing(id) { return }
        let slot = Int(id % Int64(reasons.count))
        reasons[slot] = reason
        details[slot] = detail
        loggedIssues[slot] = issues
        parkedConflicts[slot] = conflicts
    }

    // Marks a settled transaction the ring still holds as compensated.
    func setCompensated(_ id: Int64) {
        if inRing(id) && !isPending(id) { compensated[Int(id % Int64(reasons.count))] = true }
    }

    func isCompensated(_ id: Int64) -> Bool { inRing(id) && compensated[Int(id % Int64(reasons.count))] }

    func clear() {
        lastId = 0
        pending.removeAll()
        keys.clear()
        for index in details.indices {
            details[index] = nil
            loggedIssues[index] = nil
            orphanTypes[index] = nil
        }
    }

    // The outcome of a settled transaction the log or a live key still holds, or nil, also while it is pending.
    func outcome(_ id: Int64) -> GesTransactionReason? { settled(id)?.reason }

    // The detail tag of a settled rejection the log or a live key still holds.
    func detail(_ id: Int64) -> String? {
        guard let settled = settled(id), settled.reason != .none else { return nil }
        return settled.detail
    }

    // The conflicts the owner parked for a settled rejection the log or a live key still holds; 0 otherwise.
    func conflicts(_ id: Int64) -> Int {
        guard let settled = settled(id), settled.reason == .conflict else { return 0 }
        return settled.conflicts
    }

    // The issues of a settled rejection the log or a live key still holds; empty otherwise.
    func issues(_ id: Int64) -> [GesChangeIssue] {
        guard let settled = settled(id), settled.reason != .none, let issues = settled.issues else { return [] }
        return issues.issues
    }

    private func settled(_ id: Int64) -> (reason: GesTransactionReason, detail: String?, conflicts: Int, issues: GesLoggedIssues?)? {
        if isPending(id) { return nil }
        if inRing(id) {
            let slot = Int(id % Int64(reasons.count))
            return (reasons[slot], details[slot], parkedConflicts[slot], loggedIssues[slot])
        }
        return keys.kept(id)
    }

    private func inRing(_ id: Int64) -> Bool { id >= 1 && id <= lastId && lastId - id < Int64(capacity) }

    func isPending(_ id: Int64) -> Bool { pending.contains(id) }

    private func holds(_ id: Int64) -> Bool { inRing(id) || isPending(id) || keys.kept(id) != nil }

    func resolve(_ call: GesHandleResolveCall) throws {
        let id = call.handle.id
        let held = id.kind == .integer ? storage.findCallTransaction(id.asInteger) : nil
        guard id.kind == .integer, held != nil || holds(id.asInteger) else {
            try call.setMissing()
            return
        }
        let settled = held != nil ? held!.outcome : settled(id.asInteger)
        let waiting = settled == nil
        let reason = settled?.reason ?? .none
        let detail = reason == .none ? nil : settled!.detail
        let orphanType = held != nil ? held!.orphanType : inRing(id.asInteger) ? orphanTypes[Int(id.asInteger % Int64(reasons.count))] : nil
        let values: [GesValue] = [
            .boolean(!waiting && held == nil && isCompensated(id.asInteger)),
            .integer(reason == .conflict ? Int64(settled!.conflicts) : 0),
            detail.map(Self.tag) ?? .nothing,
            reason == .failedValue ? settled!.issues?.failure ?? .nothing : .nothing,
            reason != .none ? settled!.issues?.value() ?? .list([]) : .list([]),
            orphanType.map { GesValue.text($0) } ?? .nothing,
            reason == .none ? .nothing : Self.tag(Self.reasonTag(reason)),
            Self.tag(waiting ? "pending" : reason == .none ? "applied" : "rejected"),
        ]
        try call.setState(.record(typeName: GesHandleType.transactionTypeName, fields: GesValueMap(canonicalKeys: Self.fieldNames, values: values)), version: .integer(0))
    }

    func handles(root: GesHandle?) throws -> [GesHandle]? {
        let first = max(1, lastId - Int64(capacity) + 1)
        // Pending transactions and kept keyed results older than the ring come first, in id order.
        var ids = (pending.filter { $0 < first } + keys.keptIds.filter { $0 < first }).sorted()
        if lastId >= first { ids.append(contentsOf: first...lastId) }
        // A running function call reads its own transactions behind them.
        if storage.inCall { ids.append(contentsOf: storage.callTransactions.indices.map { lastId + 1 + Int64($0) }) }
        return ids.map { GesHandle.fromWire(typeName: GesHandleType.transactionTypeName, id: .integer($0), version: .nothing, part: .nothing, isKeyed: false) }
    }

    func contains(_ handle: GesHandle) throws -> Bool? { handle.id.kind == .integer && (storage.findCallTransaction(handle.id.asInteger) != nil || holds(handle.id.asInteger)) }

    // The names are valid tags.
    private static func tag(_ name: String) -> GesValue { try! GesValue.tag(name) }

    static func reasonTag(_ reason: GesTransactionReason) -> String {
        switch reason {
        case .storageLimit: "storageLimit"
        case .indexOutOfBounds: "indexOutOfBounds"
        case .typeMismatch: "typeMismatch"
        case .fieldRule: "fieldRule"
        case .readOnly: "readOnly"
        case .sourceFailed: "sourceFailed"
        case .severalSources: "severalSources"
        case .noRight: "noRight"
        case .refused: "refused"
        case .undecided: "undecided"
        case .ownerLimit: "ownerLimit"
        case .unreachable: "unreachable"
        case .pendingLimit: "pendingLimit"
        case .conflict: "conflict"
        case .overwriteForbidden: "overwriteForbidden"
        case .missingRoot: "missingRoot"
        case .expired: "expired"
        case .notFound: "notFound"
        case .notCompensable: "notCompensable"
        case .leased: "leased"
        case .documentLimit: "documentLimit"
        case .failedValue: "failedValue"
        default: "notOwned"
        }
    }
}

// A handle type another host owns, with its route and the names of its state's declared fields in canonical order, which field operands count.
final class GesRoutedType {
    let type: GesHandleType
    let route: any GesChangeRoute
    let fieldNames: [String]

    init(type: GesHandleType, route: any GesChangeRoute, fieldNames: [String]) {
        self.type = type
        self.route = route
        self.fieldNames = fieldNames
    }
}

extension GesTransactionReason {
    /// The tag name, without `#`, that a log entry's `reason` field and a network change answer report; `notOwned` for
    /// `GesTransactionReason.none`.
    @_spi(Network) public var tagName: String { GesTransactionLog.reasonTag(self) }
}

// The issues of a rejected change request (specs/HostRuntime.md#answer-issues) with the entry and the path of the operation each
// names, which `@Transaction.issues` reads. The log keeps them long, so not the operations, whose operands and bases hold states.
final class GesLoggedIssues {
    private static let fieldNames = ["detail", "entry", "path"]

    let issues: [GesChangeIssue]
    private let places: [(entry: GesHandle?, path: GesChangePath)]
    private let rejected: GesRejectedFailure?

    init(_ issues: [GesChangeIssue], _ operations: [GesChangeOperation], _ rejected: GesRejectedFailure? = nil) {
        self.issues = issues
        places = issues.map { (operations[$0.operation].entry, operations[$0.operation].target) }
        self.rejected = rejected
    }

    // The one issue of a block that a failure rejected, whose place may lie deeper than a change path reaches.
    init(_ rejected: GesRejectedFailure) {
        issues = [GesChangeIssue(operation: 0, checkedDetail: rejected.value.failureTag)]
        places = [(rejected.entry, .entry)]
        self.rejected = rejected
    }

    // The failure of a rejection with #failedValue: the one that rejected the block, or what the owner's answer to a change
    // request tells of it, whose issue names its tag.
    var failure: GesValue {
        if let rejected { return rejected.value }
        return issues.first?.detail.flatMap { try? GesValue.failure($0) } ?? .nothing
    }

    // The issues of a request that name one of its operations; nil without any.
    static func of(_ issues: [GesChangeIssue], _ operations: [GesChangeOperation]) -> GesLoggedIssues? {
        var count = 0
        while count < issues.count && issues[count].operation < operations.count { count += 1 }
        return count == 0 ? nil : GesLoggedIssues(Array(issues[..<count]), operations)
    }

    // The `@Transaction` field: a List of `ChangeIssue` Records with the operation's entry, Nothing for a `removeAll` of the
    // whole store, its path or the empty Text for the whole entry, and the detail tag or Nothing.
    func value() -> GesValue {
        .list(
            zip(issues, places).enumerated().map { index, item in
                let (issue, place) = item
                let path = index == issues.count - 1 ? rejected?.path : nil
                let values: [GesValue] = [
                    issue.detail.map { try! GesValue.tag($0) } ?? .nothing,
                    place.entry.map { .handle($0) } ?? .nothing,
                    .text(path ?? place.path.text ?? ""),
                ]
                return .record(typeName: "ChangeIssue", fields: GesValueMap(canonicalKeys: Self.fieldNames, values: values))
            }
        )
    }
}

// A failure a verb would have written (specs/Language.md#failures-in-a-transaction), with the entry, nil where it is not known, and
// the path of its place in the entry's state as far as it is known.
final class GesRejectedFailure {
    let value: GesValue
    let entry: GesHandle?
    let path: String

    init(_ value: GesValue, _ entry: GesHandle?, _ path: String) {
        self.value = value
        self.entry = entry
        self.path = path
    }

    // The first failure in canonical order of a value that its place does not take: List elements in their order, Map entries and
    // Record fields in the order of their keys, the arguments of a Message in theirs. `types` are the alternatives of the place, nil
    // for one that takes none. Nil when each has its place.
    static func of(_ value: GesValue, _ entry: GesHandle?, _ path: String, _ types: [GesResolvedType]?) -> GesRejectedFailure? {
        first(value, types, path).map { GesRejectedFailure($0.value, entry, $0.place) }
    }

    private static func first(_ value: GesValue, _ types: [GesResolvedType]?, _ place: String) -> (value: GesValue, place: String)? {
        if !value.holdsFailure { return nil }
        switch value.kind {
        case .nothing:
            let details = value.failureDetails
            guard let types, let reasons = GesSchemaRules.failureType(types), GesSchemaRules.failure(reasons, value.failureTag!, hasDetails: !details.isNothing) == nil else { return (value, place) }
            return first(details, reasons.details, withKey(place, "details"))
        case .list:
            let element = types?.first { $0.kind == .list }?.element
            for (index, item) in value.listValue!.enumerated() {
                if let found = first(item, element, place + "[\(index + 1)]") { return found }
            }
            return nil
        case .message:
            let arguments = value.messageValue!.arguments
            let index = arguments.values.firstIndex(where: \.holdsFailure)!
            let name = arguments.nameAt(index)
            return first(arguments.values[index], nil, name == "_" ? place + "[\(index + 1)]" : withKey(place, name))
        default:
            // A Map takes the first alternative that takes all its failures; else the last one's failure counts.
            let map = value.asMap!
            var last: (value: GesValue, place: String)?
            for type in types ?? [] {
                let isRecord = type.kind == .reference && (value.customTypeName == nil || value.customTypeName == type.referenceName)
                if !isRecord && !(type.kind == .map && type.element != nil && value.kind == .map) { continue }
                guard let found = firstEntry(map, isRecord ? type.reference : nil, type.element, place) else { return nil }
                last = found
            }
            return last ?? firstEntry(map, nil, nil, place)
        }
    }

    // The first entry of a Map, of the fields of a schema or of elements of one type, that holds such a failure.
    private static func firstEntry(_ map: GesValueMap, _ schema: GesResolvedDeclaration?, _ element: [GesResolvedType]?, _ place: String) -> (value: GesValue, place: String)? {
        for index in 0..<map.length where map.value(at: index).holdsFailure {
            let key = map.key(at: index)
            let types = schema.map { $0.fields.first { GesText.scalarEqual($0.name, key) }?.alternatives } ?? element
            if let found = first(map.value(at: index), types, withKey(place, key)) { return found }
        }
        return nil
    }

    private static func withKey(_ place: String, _ key: String) -> String {
        var place = place
        appendKey(&place, key)
        return place
    }

    // A key that is no field name stands quoted in brackets, as a script reads it.
    private static func appendKey(_ place: inout String, _ key: String) {
        if GesNames.plain(key) {
            if !place.isEmpty { place += "." }
            place += key
            return
        }
        place += "[\""
        for scalar in key.unicodeScalars { if scalar == "\"" { place += "\"\"" } else { place.unicodeScalars.append(scalar) } }
        place += "\"]"
    }
}
