// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The transaction of a function call (specs/HostRuntime.md#transaction-of-a-call): the rows of its accepted blocks stay staged
// until the call returns and are the state its later reads and blocks see. A block keeps what it finds of a row an earlier
// block left, so a rejected one takes back only its own changes. The stores, the log and the keys change at the commit alone.
extension GesStorage {
    struct HeldTransaction {
        var reason = GesTransactionReason.none
        var detail: String?
        var issues: GesLoggedIssues?
        var orphanType: String?
        var isPending = false

        // What the log reads of a settled transaction, nil for a pending one.
        var outcome: (reason: GesTransactionReason, detail: String?, conflicts: Int, issues: GesLoggedIssues?)? { isPending ? nil : (reason, detail, 0, issues) }
    }

    // What a block found of a row that an earlier block of the call left.
    final class Savepoint {
        @exclusivity(unchecked) var fields: [GesValue] = []
        @exclusivity(unchecked) var exists = false
        @exclusivity(unchecked) var recreated = false
        @exclusivity(unchecked) var bytes: Int64 = 0
        @exclusivity(unchecked) var revision: Int64 = 0
        @exclusivity(unchecked) var record = GesValue.nothing
        @exclusivity(unchecked) var state = GesValue.nothing
    }

    var hasCallTransactions: Bool { !callTransactions.isEmpty }

    func beginCall() {
        assert(!inBlock && !inCall)
        if rowCount > 0 { clearRows() }
        if !shadowed.isEmpty { clearShadows() }
        inCall = true
        block = 1
        blockRows = 0
    }

    func beginCallBlock() {
        block += 1
        blockRows = rowCount
        kept.removeAll(keepingCapacity: true)
    }

    // Called before the running block changes a row.
    func keep(_ row: Row) {
        if row.block == block { return }
        let before = row.before ?? Savepoint()
        row.before = before
        before.fields = row.fields
        before.exists = row.exists
        before.recreated = row.recreated
        before.bytes = row.newBytes
        before.revision = row.revision
        before.record = row.record
        before.state = row.state
        row.recreated = false
        row.block = block
        kept.append(row)
    }

    private var blockCount: Int { kept.count + rowCount - blockRows }

    // The rows the block touched: those of earlier blocks, then its own.
    private func blockRow(_ index: Int) -> Row { index < kept.count ? kept[index] : rows[blockRows + index - kept.count] }

    // Whether the entry of a row the block touched existed before the block; a row is kept when its index says so.
    private func existedBefore(_ row: Row, _ isKept: Bool) -> Bool { isKept ? row.before!.exists : row.existed }

    // Checks a block of the call and takes its changes into the call or back; returns the id its transaction has if the call
    // completes. Nothing outside the call changes.
    func endCallBlock(_ vm: GesVirtualMachine) -> Int64 {
        if !operations.isEmpty { return endRoutedCallBlock() }
        if reason == .none { checkOneSource() }
        if reason == .none { normalizeCallBlock() }
        if rooted && reason == .none && checkCallRoots() { cascadeCall() }
        var delta: Int64 = 0
        if reason == .none {
            delta = measureCallBlock()
            if limit > 0 && delta > 0 && bytes + callBytes + delta > limit { reason = .storageLimit }
        }
        if reason != .none { return rejectCallBlock() }
        callBytes += delta
        acceptCallBlock(vm)
        if callId == 0 { callId = holdTransaction(HeldTransaction()) }
        holdKey(callId, .none, pending: false)
        clearIssues()
        return callId
    }

    // A block for a type another host owns: its request waits with the sends of the call.
    private func endRoutedCallBlock() -> Int64 {
        if reason == .none {
            for index in 0..<blockCount where writesBlock(blockRow(index), index < kept.count) {
                reason = .severalSources
                break
            }
        }
        if reason == .none && pendingLimit > 0 && log.pendingCount + callPending >= pendingLimit { reason = .pendingLimit }
        if reason != .none {
            clearOperations()
            return rejectCallBlock()
        }
        rollBackBlock()
        callPending += 1
        let id = holdTransaction(HeldTransaction(isPending: true))
        let sent = key?.value
        holdKey(id, .none, pending: true)
        pendingSend = (id, route!, sent)
        return id
    }

    private func rejectCallBlock() -> Int64 {
        rollBackBlock()
        let id = holdTransaction(HeldTransaction(reason: reason, detail: detail, issues: issues, orphanType: reason == .missingRoot ? failedEntry!.typeName : nil))
        holdKey(id, reason, pending: false)
        clearIssues()
        return id
    }

    private func holdTransaction(_ transaction: HeldTransaction) -> Int64 {
        callTransactions.append(transaction)
        return log.lastId + Int64(callTransactions.count)
    }

    private func holdKey(_ id: Int64, _ reason: GesTransactionReason, pending: Bool) {
        guard let key else { return }
        self.key = nil
        if pending || !GesIdempotencyKeys.transient(reason) { callKeys.append((key, id)) }
    }

    func findCallKey(_ key: GesIdempotencyKey) -> Int64 {
        let known = keys.find(key)
        return known != 0 ? known : callKeys.first { $0.key == key }?.id ?? 0
    }

    private func normalizeCallBlock() {
        for index in 0..<blockCount {
            let row = blockRow(index)
            let store = row.store!
            if !row.exists || !store.external { continue }
            row.touch()
            if store.normalize(&row.fields, slotOf(row)) { continue }
            reason = .fieldRule
            failedEntry = row.key
            failedPlace = GesSchemaValueCheck.failingPlace(recordOf(row).asMap!, store.type.resolved.state!, store.type.names)
            return
        }
    }

    // Whether the block changes the entry of a row it touched.
    private func writesBlock(_ row: Row, _ isKept: Bool) -> Bool {
        if !isKept { return writes(row) }
        let before = row.before!
        if row.exists != before.exists { return true }
        if !row.exists { return false }
        for field in 0..<row.store!.fieldCount where !row.fields[field].isIdentical(to: before.fields[field]) && !row.fields[field].equalsWithReasons(before.fields[field]) { return true }
        return false
    }

    // `checkRoots` and `checkRestricted` for a block that begins with what the blocks before it left.
    private func checkCallRoots() -> Bool {
        for index in 0..<blockCount {
            let row = blockRow(index)
            let isKept = index < kept.count
            let id = row.key!.id
            if let root = row.store!.rootStore, row.exists, row.recreated || writesBlock(row, isKept), !rootExists(root, id),
                !existedBefore(row, isKept) || rootExistedBefore(root, id)
            {
                orphan(row.key!)
            }
            if !restricted || row.exists || !existedBefore(row, isKept) { continue }
            for store in row.store!.dependents where store.type.onRemove == .restrict {
                var slot = store.findId(id)
                while store.hasId(slot, id) {
                    if findRow(store, store.key(slot)) < 0 { orphan(store.key(slot)) }
                    slot += 1
                }
                for known in 0..<rowCount {
                    let entry = rows[known]
                    if entry.exists && entry.store === store && GesHandle.keyEquals(entry.key!.id, id) { orphan(entry.key!) }
                }
            }
        }
        return reason == .none
    }

    private func rootExistedBefore(_ root: GesInternalStore, _ id: GesValue) -> Bool {
        for index in 0..<rowCount {
            let row = rows[index]
            if row.store !== root || !GesHandle.keyEquals(row.key!.id, id) { continue }
            return row.block == block ? existedBefore(row, index < blockRows) : row.exists
        }
        return root.hasId(root.findId(id), id)
    }

    // `cascade` for such a block, which also removes entries that earlier blocks created.
    private func cascadeCall() {
        let keptCount = kept.count
        let made = rowCount
        for index in 0..<keptCount { cascadeCall(kept[index], true) }
        for index in blockRows..<made { cascadeCall(rows[index], false) }
    }

    private func cascadeCall(_ root: Row, _ isKept: Bool) {
        if root.exists || !existedBefore(root, isKept) { return }
        let id = root.key!.id
        for store in root.store!.dependents {
            for known in 0..<rowCount {
                let row = rows[known]
                if row.store !== store || !row.exists || !GesHandle.keyEquals(row.key!.id, id) { continue }
                keep(row)
                row.touch()
                row.exists = false
            }
            var slot = store.findId(id)
            while store.hasId(slot, id) {
                let key = store.key(slot)
                slot += 1
                if findRow(store, key) >= 0 { continue }
                let row = newRow(store, key)
                row.existed = true
                row.exists = false
            }
        }
    }

    // The logical bytes of the rows the block touched, and how many more it leaves than it found.
    private func measureCallBlock() -> Int64 {
        var delta: Int64 = 0
        for index in 0..<blockCount {
            let row = blockRow(index)
            let store = row.store!
            // A native source's entries are its own; only the host's storage counts against the limit.
            if store.source != nil {
                row.newBytes = 0
                continue
            }
            let before = index < kept.count ? row.before : nil
            let slot = before == nil && row.existed ? slotOf(row) : -1
            let existed = before?.exists ?? (slot >= 0)
            let bytes = before?.bytes ?? (slot >= 0 ? store.entryBytes(slot) : 0)
            if !row.exists {
                row.newBytes = 0
            } else if !existed {
                row.newBytes = GesInternalStore.entryBytesOf(row.key!, row.fields[0..<store.fieldCount])
            } else {
                row.newBytes = bytes
                for field in 0..<store.fieldCount { row.newBytes += GesInternalStore.moreBytes(row.fields[field], than: before == nil ? store.field(slot, field) : before!.fields[field]) }
            }
            delta += row.newBytes - bytes
        }
        return delta
    }

    // Leaves the rows of the block to the call, without those that leave their entry as it was, gives each changed entry the
    // revision the commit will give it, and has the machine read it from here.
    private func acceptCallBlock(_ vm: GesVirtualMachine) {
        for row in kept {
            let before = row.before!
            if before.recreated { row.recreated = true }
            stage(row, before.revision, row.exists != before.exists, vm)
            clearSavepoint(row)
        }
        kept.removeAll(keepingCapacity: true)
        var place = blockRows
        for index in blockRows..<rowCount {
            let row = rows[index]
            if !writes(row) { continue }
            let slot = slotOf(row)
            row.revision = 0
            stage(row, slot >= 0 && row.store!.source == nil ? row.store!.revision(slot) : -1, row.exists != (slot >= 0), vm)
            if index != place { rows.swapAt(index, place) }
            place += 1
        }
        if place < rowCount { dropRows(place) }
    }

    private func stage(_ row: Row, _ revision: Int64, _ isStructural: Bool, _ vm: GesVirtualMachine) {
        let store = row.store!
        if row.revision == 0 && store.source == nil {
            if store.stagedRevision == 0 {
                store.stagedRevision = store.lastRevision
                callStores.append(store)
            }
            store.stagedRevision += 1
            row.revision = store.stagedRevision
        }
        vm.stage(store, row.key!, revision, isStructural)
    }

    private func rollBackBlock() {
        for row in kept {
            let before = row.before!
            row.touch()
            row.fields = before.fields
            row.exists = before.exists
            row.recreated = before.recreated
            row.newBytes = before.bytes
            row.record = before.record
            row.state = before.state
            row.block = 0
            clearSavepoint(row)
        }
        kept.removeAll(keepingCapacity: true)
        if rowCount > blockRows { dropRows(blockRows) }
    }

    private func clearSavepoint(_ row: Row) {
        let before = row.before!
        before.fields = []
        before.record = .nothing
        before.state = .nothing
    }

    // Takes back the rows from a place on.
    private func dropRows(_ from: Int) {
        for index in from..<rowCount { clearRow(rows[index]) }
        rowCount = from
        clearIndex()
    }

    // The state of an entry as the accepted blocks of the call left it, for a read of the call; nil when they did not change it,
    // so its source answers. A running block does not see its own changes.
    func readStaged(_ store: GesInternalStore, _ key: GesHandle) -> (exists: Bool, state: GesValue, revision: Int64)? {
        guard let row = findStaged(store, key) else { return nil }
        guard inBlock, row.block == block, let before = row.before else {
            if !row.exists { return (false, .nothing, 0) }
            if row.record.isNothing { row.record = store.stateRecord(row.fields[0..<store.fieldCount]) }
            if row.state.isNothing { row.state = store.ownStorage ? store.state(of: row.record, slotOf(row)) : row.record }
            return (true, row.state, row.revision)
        }
        if !before.exists { return (false, .nothing, 0) }
        if before.record.isNothing { before.record = store.stateRecord(before.fields[0..<store.fieldCount]) }
        if before.state.isNothing { before.state = store.ownStorage ? store.state(of: before.record, slotOf(row)) : before.record }
        return (true, before.state, row.revision)
    }

    // Whether a store of the host's own holds an entry, for a function call as its blocks left it.
    func holdsEntry(_ store: GesInternalStore, _ key: GesHandle) -> Bool { (inCall ? stagedExists(store, key) : nil) ?? (store.find(key) >= 0) }

    func stagedExists(_ store: GesInternalStore, _ key: GesHandle) -> Bool? {
        findStaged(store, key).map { inBlock && $0.block == block ? $0.before!.exists : $0.exists }
    }

    private func findStaged(_ store: GesInternalStore, _ key: GesHandle) -> Row? {
        let index = findRow(store, key)
        return index < 0 || inBlock && index >= blockRows ? nil : rows[index]
    }

    // The keys a store or the parts of a root hold for a read of the call, from those its source lists.
    func stagedHandles(_ store: GesInternalStore, _ root: GesHandle?, _ listed: [GesHandle]) -> [GesHandle] {
        var changed = Set<GesHandle>()
        var added: [GesHandle] = []
        for index in 0..<(inBlock ? blockRows : rowCount) {
            let row = rows[index]
            let key = row.key!
            if row.store !== store || root != nil && !GesHandle.keyEquals(key.id, root!.id) { continue }
            changed.insert(key)
            if inBlock && row.block == block ? row.before!.exists : row.exists { added.append(key) }
        }
        if changed.isEmpty { return listed }
        for handle in listed where !changed.contains(handle) { added.append(handle) }
        added.sort { GesHandle.compare($0, $1) < 0 }
        return added
    }

    // The logical bytes of a store as a script reads them.
    func bytesOf(_ typeName: String) -> Int64 {
        guard let store = store(typeName) else { return 0 }
        var bytes = store.bytes
        if !inCall || store.source != nil { return bytes }
        for index in 0..<(inBlock ? blockRows : rowCount) {
            let row = rows[index]
            if row.store !== store { continue }
            let slot = slotOf(row)
            bytes += (inBlock && row.block == block ? row.before!.bytes : row.newBytes) - (slot >= 0 ? store.entryBytes(slot) : 0)
        }
        return bytes
    }

    // The transaction of the call with the id, whose result it reads; nil without one.
    func findCallTransaction(_ id: Int64) -> HeldTransaction? {
        if !inCall { return nil }
        let index = id - log.lastId - 1
        return index < 0 || index >= Int64(callTransactions.count) ? nil : callTransactions[Int(index)]
    }

    // Commits what the call left staged, once (specs/HostRuntime.md#transaction-of-a-call). When its source or the commit writer
    // refuses, nothing has changed and the reason comes back; the caller then ends the call. The machine of the handlers forgets
    // the states it read of the changed entries.
    func commitCall(_ vm: GesVirtualMachine?) throws -> GesTransactionReason {
        reason = .none
        if rowCount > 0 {
            if !writable.isEmpty { try commitSources() }
            if writer != nil && reason == .none { try writeCommit() }
            if reason != .none { return reason }
        }
        let first = log.lastId + 1
        for held in callTransactions {
            if held.isPending {
                _ = log.addPending()
            } else {
                _ = log.add(held.reason, held.detail, issues: held.issues, orphanType: held.orphanType)
            }
        }
        for (key, id) in callKeys {
            let held = callTransactions[Int(id - first)]
            keys.record(key, id, held.reason, held.detail, 0, pending: held.isPending, issues: held.issues)
        }
        if rowCount > searchedRows {
            applyMany(vm)
        } else {
            for index in 0..<rowCount { apply(rows[index], vm) }
        }
        bytes += callBytes
        callDelta = callBytes
        inCall = false
        clearRows()
        clearShadows()
        return .none
    }

    // Tells the observer the transactions of the call in the order of their ids: of a completed call with those ids and the
    // commit, of an undone one the rejected ones with the id 0.
    func reportCall(_ observer: any GesRuntimeObserver, isCompleted: Bool) {
        var id = log.lastId - Int64(callTransactions.count)
        for held in callTransactions {
            id += 1
            if held.reason != .none {
                observer.transactionRejected(id: isCompleted ? id : 0, reason: held.reason)
            } else if isCompleted && !held.isPending {
                observer.transactionCommitted(id: id, delta: callDelta)
            }
        }
    }

    // Ends the call; what it did not commit is gone.
    func endCall() {
        inBlock = false
        inCall = false
        block = 0
        if !kept.isEmpty { rollBackBlock() }
        blockRows = 0
        if rowCount > 0 { clearRows() }
        if !shadowed.isEmpty { clearShadows() }
        if !operations.isEmpty || pendingSend != nil { clearRoutedSend() }
        if !callStores.isEmpty {
            for store in callStores { store.stagedRevision = 0 }
            callStores.removeAll(keepingCapacity: true)
        }
        if !callTransactions.isEmpty { callTransactions.removeAll(keepingCapacity: true) }
        if !callKeys.isEmpty { callKeys.removeAll(keepingCapacity: true) }
        callPending = 0
        callBytes = 0
        callDelta = 0
        callId = 0
        key = nil
        clearIssues()
    }
}

// What a type's source answers to the reads of a function call after a block of it changed an entry of the type: the staged
// entries as the call left them, everything else as the source has it.
final class GesStagedSource: GesHandleResolver {
    // The storage owns the store, which keeps this source.
    private unowned let storage: GesStorage
    private unowned let store: GesInternalStore
    // The type's source, nil when the store itself is it.
    private let other: (any GesHandleResolver)?

    private var source: any GesHandleResolver { other ?? store }

    init(_ storage: GesStorage, _ store: GesInternalStore, _ source: any GesHandleResolver) {
        self.storage = storage
        self.store = store
        other = source is GesInternalStore ? nil : source
    }

    var authority: GesHandleAuthority { source.authority }

    var hasViews: Bool { source.hasViews }

    func resolveRef(_ handle: GesHandle) throws -> GesValue { try source.resolveRef(handle) }

    func resolve(_ call: GesHandleResolveCall) throws {
        // Only the source knows a version it gave before the call.
        guard store.source == nil || !call.handle.hasVersion, let staged = storage.readStaged(store, call.handle) else {
            try source.resolve(call)
            return
        }
        let isRevised = store.type.isInternal || store.type.version == .revision
        if !staged.exists {
            try call.setMissing()
        } else if store.ownStorage {
            try call.setCommitted(staged.state, version: isRevised ? .integer(staged.revision) : .nothing)
        } else if store.source == nil {
            try call.setState(staged.state, version: .integer(staged.revision))
        } else {
            // A native source gives the version at the commit.
            try call.setUnversioned(staged.state)
        }
    }

    func handles(root: GesHandle?) throws -> [GesHandle]? { try staged(root, source.handles(root: root)) }

    func handles(root: GesHandle?, projection: String) throws -> [GesHandle]? { try staged(root, source.handles(root: root, projection: projection)) }

    private func staged(_ root: GesHandle?, _ handles: [GesHandle]?) throws -> [GesHandle]? {
        var listed = handles
        if listed == nil, !source.hasViews, let entries = try source.enumerate(root: root) {
            var found: [GesHandle] = []
            while let entry = try entries.next() { found.append(entry.handle) }
            listed = found
        }
        return listed.map { storage.stagedHandles(store, root, $0) }
    }

    func contains(_ handle: GesHandle) throws -> Bool? { try storage.stagedExists(store, handle) ?? source.contains(handle) }
}
