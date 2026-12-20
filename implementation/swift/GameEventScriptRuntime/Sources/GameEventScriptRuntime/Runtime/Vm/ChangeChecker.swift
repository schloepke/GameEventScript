// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The checks of a change request (specs/HostRuntime.md#change-checks): the route, the overwrite rule, the replay of every
// operation with the comparison of its base, the merge-away of mismatched bases and the record rules. They stage the
// request in a storage: the owner host then commits, parks or proposes what its own storage staged, and GesChangeCheck
// reads the result from a storage over the caller's reader. Both run this one implementation.
final class GesChangeChecker {
    let storage: GesStorage
    // Whether the checks only propose, as GesChangeCheck does: no route needs a participant and no conflict parks.
    let proposing: Bool
    // The resolvers of the native sources and whether model answers are checked, set for the duration of one check.
    var bindings: [String: GesHandleBinding] = [:]
    var modelChecks = false
    private lazy var resolveCall = GesHandleResolveCall()

    // The operations whose base mismatched the owner's committed value, with their position in the request and that value's
    // base; after the checks the conflicts the host parks, which only a host with `conflicts keep` types it stores itself
    // leaves here.
    var conflicts: [(index: Int, operation: GesChangeOperation, current: GesChangeBase?)] = []
    // The operations of the request the checks run on, which the issues name.
    private var operations: [GesChangeOperation] = []

    init(_ storage: GesStorage, proposing: Bool) {
        self.storage = storage
        self.proposing = proposing
    }

    // The route of each type the request changes, in first-named order: the host owns it, through its storage or a native
    // source, and a read-only one has a participant; a check that only proposes needs no participant.
    func route(_ request: GesChangeRequest, _ participants: [String: any GesChangeParticipant]) {
        conflicts.removeAll(keepingCapacity: true)
        for operation in request.operations {
            let name = operation.typeName
            guard !storage.isInternal(name), let store = storage.store(name) else {
                storage.reject(.notOwned)
                return
            }
            if !proposing && store.readOnly && participants[name] == nil {
                storage.reject(.readOnly)
                return
            }
        }
    }

    // The checks after the route and the native validators: the overwrite rule, the replay of every operation with its base
    // and the merge-away of mismatched bases. A rejection names the operations it concerns as issues
    // (specs/HostRuntime.md#answer-issues).
    func check(_ request: GesChangeRequest) throws {
        operations = request.operations
        checkOverwrite(request)
        if storage.rejected { return }
        for (index, operation) in request.operations.enumerated() {
            try replay(index, operation)
            if !storage.rejected { continue }
            // The operation that breaks a rule of its field, its type or its list.
            let reason = storage.rejection
            if reason == .fieldRule || reason == .typeMismatch || reason == .indexOutOfBounds {
                storage.addIssue(request.operations, GesChangeIssue(operation: index, reason: reason))
            }
            break
        }
        if !conflicts.isEmpty { try checkConflicts() }
    }

    // Replays operations on an entry that is missing, without their bases, until one fails.
    func create(_ operations: [GesChangeOperation]) throws {
        creating = true
        defer { creating = false }
        for (index, operation) in operations.enumerated() where !storage.rejected { try replay(index, operation) }
    }

    private var creating = false

    // The record rules of the staged entries and the one source, as a commit checks them; a state that breaks its type's
    // record rules or has no root names the first operation on its entry as the issue, and one the request does not write the
    // operation that removed its root. Returns false when the request is rejected.
    func checkProposal(_ request: GesChangeRequest) -> Bool {
        if storage.checkProposal() { return true }
        guard let entry = storage.failedEntry else { return false }
        var position = request.operations.firstIndex { $0.entry == entry }
        if position == nil && storage.rejection == .missingRoot {
            let root = storage.store(entry.typeName)!.type.root!.name
            position = request.operations.firstIndex { operation in
                guard operation.typeName == root, operation.verb == .remove || operation.verb == .removeAll else { return false }
                return operation.entry.map { $0.id == entry.id } ?? true
            }
        }
        if let index = position {
            storage.addIssue(request.operations, GesChangeIssue(operation: index, reason: storage.rejection))
        }
        return false
    }

    // Rejects a request that may undo another writer's change of a type declared `without overwrite` without carrying a base
    // (specs/HostRuntime.md#change-requests): an overwrite request, a removeAll, or a set, remove or removeFirst without
    // base. Every such operation is an issue.
    private func checkOverwrite(_ request: GesChangeRequest) {
        for (index, operation) in request.operations.enumerated() where storage.store(operation.typeName)!.type.forbidsOverwrite {
            let unbased = operation.base == nil && (operation.verb == .set || operation.verb == .remove || operation.verb == .removeFirst)
            if request.overwrite || operation.verb == .removeAll || unbased {
                storage.reject(.overwriteForbidden)
                storage.addIssue(request.operations, GesChangeIssue(operation: index, reason: .overwriteForbidden))
            }
        }
    }

    // Compares an operation's base with the owner's committed value of its path; a mismatch waits for the replay's result.
    private func checkBase(_ index: Int, _ store: GesInternalStore, _ operation: GesChangeOperation) throws {
        guard !creating, let written = operation.base else { return }
        let slot = store.find(operation.entry!)
        let current = try Self.pathBase(store, slot >= 0 ? store.record(slot) : .nothing, operation)
        if written == current { return }
        conflicts.append((index, operation, current))
    }

    // Names every remaining conflicting operation as an issue of the rejection with #conflict, or of the parked request.
    func addConflictIssues() {
        for conflict in conflicts { storage.addIssue(operations, GesChangeIssue(operation: conflict.index, reason: .conflict)) }
    }

    // Decides the mismatched bases after the replay (specs/HostRuntime.md#change-bases): a path whose replayed value equals
    // the owner's committed one is merged away. A replay that failed rejects the request with #conflict, and so do the other
    // conflicts unless every one is on a type declared `conflicts keep` that the host stores itself: those stay in
    // conflicts, which the host parks (specs/HostRuntime.md#parked-conflicts).
    private func checkConflicts() throws {
        if storage.rejected {
            storage.override(.conflict)
            addConflictIssues()
            conflicts.removeAll(keepingCapacity: true)
            return
        }
        var keep = !proposing
        var count = 0
        for index in conflicts.indices {
            let (position, operation, current) = conflicts[index]
            let store = storage.store(operation.typeName)!
            let replayed = try Self.pathBase(store, storage.stagedState(store, operation.entry!), operation)
            if let current, let replayed, current == replayed { continue }
            conflicts[count] = (position, operation, current)
            count += 1
            if store.type.conflicts != .keep || store.readOnly { keep = false }
        }
        conflicts.removeSubrange(count...)
        if count == 0 || keep { return }
        storage.override(.conflict)
        addConflictIssues()
        conflicts.removeAll(keepingCapacity: true)
    }

    // The base of an operation's path in an entry state; absent for a missing entry, nil when the value cannot be encoded.
    private static func pathBase(_ store: GesInternalStore, _ state: GesValue, _ operation: GesChangeOperation) throws -> GesChangeBase? {
        state.isNothing ? .absent : try GesSchemaValues.changeBase(store.type, state, operation.target)
    }

    // Stages one operation as the transaction block verb of the same name does.
    private func replay(_ operationIndex: Int, _ operation: GesChangeOperation) throws {
        let store = storage.store(operation.typeName)!
        switch operation.verb {
        case .removeAll:
            if let root = operation.entry, root.hasPart || store.type.root == nil || root.typeName != store.type.root!.name {
                storage.reject(.typeMismatch)
                return
            }
            if try !shadowAll(store, operation.entry) { return }
            storage.removeAll(store, operation.entry)
            return
        case .remove:
            if try !shadow(store, operation.entry!) { return }
            try checkBase(operationIndex, store, operation)
            storage.remove(store, operation.entry!)
            return
        default:
            break
        }

        // The owner writes fields and their elements; a path that goes on below one breaks a rule of the operation itself.
        let path = operation.target
        if path.isNested {
            storage.reject(.fieldRule)
            return
        }

        let key = operation.entry!
        if try !shadow(store, key) { return }
        try checkBase(operationIndex, store, operation)
        let row = storage.upsert(store, key)
        let operand = operation.operand
        guard let name = path.name else {
            if !storage.readRecord(row, operand) { storage.reject(.typeMismatch) }
            return
        }

        let field = store.fieldIndex(name)
        if field < 0 {
            storage.reject(.fieldRule)
            return
        }

        let slot = storage.field(row, field)
        if path.index > 0 {
            guard let position = GesVirtualMachine.elementIndex(storage, slot, .integer(Int64(path.index))) else { return }
            var copy = slot.listValue!
            if operation.verb == .set {
                if operand.isNothing {
                    storage.reject(.typeMismatch)
                    return
                }
                copy[position] = operand
                storage.setField(row, field, .list(copy))
                return
            }
            switch GesVirtualMachine.combine(Self.changeOperator(operation.verb), &copy[position], operand) {
            case .mismatch: storage.reject(.typeMismatch)
            case .notANumber: storage.countDroppedWrite()
            case .changed: storage.setField(row, field, .list(copy))
            }
            return
        }

        switch operation.verb {
        case .set:
            storage.setField(row, field, operand.isNothing ? store.defaults[field] : operand)
            return
        case .append, .removeFirst:
            if slot.kind != .list && !slot.isNothing {
                storage.reject(.typeMismatch)
                return
            }
            var items = slot.listValue ?? []
            if operation.verb == .append {
                if operand.isNothing {
                    storage.reject(.typeMismatch)
                    return
                }
                if Int64(items.count) >= store.listBound(field) {
                    storage.reject(.indexOutOfBounds)
                    return
                }
                items.append(operand)
                storage.setField(row, field, .list(items))
                return
            }
            if items.isEmpty {
                storage.reject(.indexOutOfBounds)
                return
            }
            items.removeFirst()
            storage.setField(row, field, .list(items))
            return
        default:
            break
        }

        let op = Self.changeOperator(operation.verb)
        if var copy = slot.listValue {
            for index in copy.indices {
                switch GesVirtualMachine.combine(op, &copy[index], operand) {
                case .mismatch:
                    storage.reject(.typeMismatch)
                    return
                case .notANumber: storage.countDroppedWrite()
                case .changed: break
                }
            }
            storage.setField(row, field, .list(copy))
            return
        }

        var result = slot
        switch GesVirtualMachine.combine(op, &result, operand) {
        case .mismatch: storage.reject(.typeMismatch)
        case .notANumber: storage.countDroppedWrite()
        case .changed: storage.setField(row, field, result)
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

    // Loads a native source's committed entry into its shadow the first time the request touches it, as a block does; an
    // entry the source hides from the host, or a failing source, rejects the request.
    func shadow(_ store: GesInternalStore, _ key: GesHandle) throws -> Bool {
        if store.source == nil || storage.hasRow(store, key) { return true }
        guard let binding = bindings[store.type.name] else {
            storage.reject(.sourceFailed)
            return false
        }

        let state: GesHandleState
        do { state = try GesHandleStates.resolve(binding, resolveCall, key, nil, 0, modelChecks: modelChecks) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
            storage.reject(.sourceFailed)
            return false
        }

        if state.notVisible {
            storage.reject(.sourceFailed)
            return false
        }

        storage.shadow(store, key, state.state)
        return true
    }

    private func shadowAll(_ store: GesInternalStore, _ root: GesHandle?) throws -> Bool {
        if store.source == nil { return true }
        var handles: [GesHandle]?
        if let binding = bindings[store.type.name] {
            do { handles = try GesHandleStates.handles(binding, root) } catch let fault as any GesFatalRuntimeError { throw fault } catch { handles = nil }
        }

        guard let handles else {
            storage.reject(.sourceFailed)
            return false
        }

        for handle in handles where try !shadow(store, handle) { return false }
        return true
    }

    // The fields the request's field operations name for one entry, as their paths, distinct, in request order.
    static func changedFields(_ request: GesChangeRequest, _ entry: GesHandle) -> [String] {
        var fields: [String] = []
        for operation in request.operations {
            guard let path = operation.path, let key = operation.entry, key == entry else { continue }
            if !fields.contains(path) { fields.append(path) }
        }
        return fields
    }
}
