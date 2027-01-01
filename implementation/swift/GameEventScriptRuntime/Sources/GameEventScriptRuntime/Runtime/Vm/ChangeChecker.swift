// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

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
    // The operations of the request while the checks run on them, which the issues name.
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
        checkOverwrite(request)
        if storage.rejected { return }
        operations = request.operations
        // The host keeps the checker, which must not keep the states of the request's bases.
        defer { operations = [] }
        for (index, operation) in request.operations.enumerated() {
            try replay(index, operation)
            if !storage.rejected { continue }
            // The operation that breaks a rule of its field, its type or its list.
            let reason = storage.rejection
            if reason == .fieldRule || reason == .typeMismatch || reason == .indexOutOfBounds {
                storage.addIssue(request.operations, GesChangeIssue(operation: index, reason: reason))
            } else if reason == .failedValue {
                storage.addIssue(request.operations, GesChangeIssue(operation: index, checkedDetail: storage.failureTag))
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
    // record rules names the operation on its entry whose path is nearest to the place that breaks them, one that has no root
    // the first operation on it, and one the request does not write the operation that removed its root. Returns false when the request is rejected.
    func checkProposal(_ request: GesChangeRequest) -> Bool {
        if storage.checkProposal() { return true }
        guard let entry = storage.failedEntry else { return false }
        var position: Int?
        var shared = -1
        for (index, operation) in request.operations.enumerated() where operation.entry == entry {
            let parts = operation.target.sharedParts(storage.failedPlace)
            if parts > shared { (position, shared) = (index, parts) }
        }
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
    // (specs/HostRuntime.md#change-requests): an overwrite request, a removeAll, or an operation that needs a base and has
    // none, unless an earlier one of the request replaced its place. Every such operation is an issue.
    private func checkOverwrite(_ request: GesChangeRequest) {
        for (index, operation) in request.operations.enumerated() where storage.store(operation.typeName)!.type.forbidsOverwrite {
            if request.overwrite || operation.verb == .removeAll
                || (operation.base == nil && GesChangeOperation.carriesBase(operation.verb, operation.target) && !Self.replaced(request.operations, index))
            {
                storage.reject(.overwriteForbidden)
                storage.addIssue(request.operations, GesChangeIssue(operation: index, reason: .overwriteForbidden))
            }
        }
    }

    // Whether an earlier operation of the request replaced the place of an operation, whose base then does not count.
    private static func replaced(_ operations: [GesChangeOperation], _ index: Int) -> Bool {
        let operation = operations[index]
        return operations[..<index].contains { $0.replaces(operation.typeName, operation.entry!, operation.target) }
    }

    // Compares an operation's base with the owner's committed value of its path; a mismatch waits for the replay's result.
    private func checkBase(_ index: Int, _ store: GesInternalStore, _ operation: GesChangeOperation) throws {
        guard !creating, let written = operation.base else { return }
        let slot = store.find(operation.entry!)
        if slot >= 0 && written.isOfCurrent(store, slot, operation.target) {
            assert((try? Self.pathBase(store, store.record(slot), operation)) == written, "A base of the committed state is not the base of its Record.")
            return
        }
        let current = try Self.pathBase(store, slot >= 0 ? store.record(slot) : .nothing, operation)
        if written == current || Self.replaced(operations, index) { return }
        conflicts.append((index, operation, current))
    }

    // Names every remaining conflicting operation as an issue of the rejection with #conflict, or of the parked request.
    func addConflictIssues(_ operations: [GesChangeOperation]) {
        for conflict in conflicts { storage.addIssue(operations, GesChangeIssue(operation: conflict.index, reason: .conflict)) }
    }

    // Decides the mismatched bases after the replay (specs/HostRuntime.md#change-bases): a path whose replayed value equals
    // the owner's committed one is merged away, but none below a List element, whose index may name another element by now. A
    // replay that failed rejects the request with #conflict unless its source failed, and so do the other
    // conflicts unless every one is on a type declared `conflicts keep` that the host stores itself: those stay in
    // conflicts, which the host parks (specs/HostRuntime.md#parked-conflicts).
    private func checkConflicts() throws {
        if storage.rejected {
            // A source that failed says nothing about the entries, and a repeat of the request may succeed.
            if storage.rejection != .sourceFailed {
                storage.override(.conflict)
                addConflictIssues(operations)
            }
            conflicts.removeAll(keepingCapacity: true)
            return
        }
        var keep = !proposing
        var count = 0
        for index in conflicts.indices {
            let (position, operation, current) = conflicts[index]
            let store = storage.store(operation.typeName)!
            let replayed = try Self.pathBase(store, storage.stagedState(store, operation.entry!), operation)
            if !operation.target.isBelowElement, let current, let replayed, current == replayed { continue }
            conflicts[count] = (position, operation, current)
            count += 1
            if store.type.conflicts != .keep || store.readOnly { keep = false }
        }
        conflicts.removeSubrange(count...)
        if count == 0 || keep { return }
        storage.override(.conflict)
        addConflictIssues(operations)
        conflicts.removeAll(keepingCapacity: true)
    }

    // The base of an operation's path in an entry state; absent for a missing entry, nil when the value cannot be encoded.
    private static func pathBase(_ store: GesInternalStore, _ state: GesValue, _ operation: GesChangeOperation) throws -> GesChangeBase? {
        state.isNothing ? .absent : try GesSchemaValues.changeBase(store.type, state, operation.target)
    }

    // Stages one operation as the transaction block verb of the same name does.
    private func replay(_ operationIndex: Int, _ operation: GesChangeOperation) throws {
        let store = storage.store(operation.typeName)!
        // The writer's host refuses a failure that its place does not take in its block, which a client the owner does not trust may
        // have skipped.
        let state = operation.verb == .set || operation.verb == .append ? store.type.resolved.state : nil
        if storage.rejectFailure(operation.operand, operation.entry, operation.target.text ?? "", state, operation.target, append: operation.verb == .append) { return }
        if let entry = operation.entry, !store.type.takesId(entry) {
            storage.reject(.typeMismatch)
            return
        }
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

        let key = operation.entry!
        if try !shadow(store, key) { return }
        let path = operation.target
        let operand = operation.operand
        guard let name = path.name else {
            try checkBase(operationIndex, store, operation)
            if !storage.readRecord(storage.upsert(store, key), operand) { storage.reject(.typeMismatch) }
            return
        }

        // A place the schema does not have breaks a rule of the operation itself, whatever its base.
        let field = store.fieldIndex(name)
        let missing = field < 0 ? .fieldRule : path.isNested ? GesStatePlaces.missing(store.type.resolved.state!, path) : .none
        if missing != .none {
            storage.reject(missing)
            return
        }

        try checkBase(operationIndex, store, operation)
        let row = storage.upsert(store, key)
        var slot = storage.field(row, field)
        let written =
            path.isNested
            ? GesStatePlaces.write(storage, store.type.resolved.state!, &slot, path, operation.verb, operand)
            : GesStatePlaces.apply(storage, &slot, path.index, operation.verb, operand, store.listBound(field), store.defaults[field], store.stateField(field))
        if written { storage.setField(row, field, slot) } else { storage.placeFailure(key, path) }
    }

    // Loads a native source's committed entry into its shadow the first time the request touches it, as a block does; an
    // entry the source hides from the host, a source that fails and an invalid answer reject the request, and only a fatal error of
    // the source goes through.
    func shadow(_ store: GesInternalStore, _ key: GesHandle) throws -> Bool {
        if store.source == nil || storage.hasRow(store, key) { return true }
        guard let binding = bindings[store.type.name] else {
            storage.reject(.sourceFailed)
            return false
        }

        let state: GesHandleState
        do { state = try GesHandleStates.resolve(binding, resolveCall, key, nil, 0, modelChecks: modelChecks) } catch  where GesHandleStates.isSourceFailure(error) {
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
            do { handles = try GesHandleStates.handles(binding, root) } catch  where GesHandleStates.isSourceFailure(error) { handles = nil }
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
