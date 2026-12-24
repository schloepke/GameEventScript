// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Compensation of committed change requests (specs/HostRuntime.md#compensation).
extension GameEventScriptHost {
    // The before-images of a request the owner is about to commit: per written entry its state before and after, and the
    // request's operations on it; the revisions follow the commit.
    static func captureImages(_ request: GesChangeRequest, _ changes: [(entry: GesHandle, current: GesValue, proposed: GesValue)]) -> [GesCompensationImages.Image] {
        var images: [GesCompensationImages.Image] = []
        images.reserveCapacity(changes.count)
        for (entry, current, proposed) in changes {
            var operations: [GesChangeOperation] = []
            for operation in request.operations {
                if operation.typeName != entry.typeName { continue }
                if let key = operation.entry, operation.verb != .removeAll, key != entry { continue }
                operations.append(operation)
            }
            images.append(GesCompensationImages.Image(entry: entry, before: current, after: proposed, revision: -1, operations: operations))
        }
        return images
    }

    // Replaces each image of an entry the host stores itself by one with the revision the commit left it at; a native source
    // compares states instead.
    func stampRevisions(_ images: inout [GesCompensationImages.Image]) {
        for index in images.indices {
            let image = images[index]
            guard let store = storage.store(image.entry.typeName), store.source == nil else { continue }
            let slot = store.find(image.entry)
            images[index] = GesCompensationImages.Image(entry: image.entry, before: image.before, after: image.after, revision: slot >= 0 ? store.revision(slot) : -1, operations: image.operations)
        }
    }

    // Compensates one committed request as a new transaction (specs/HostRuntime.md#compensation), exempt from the storage
    // limit: per entry the inverse of its Int64 add and subtract operations, else its before-image when the entry is still
    // as the request left it. An entry that moved is a conflict; the others are still compensated.
    func compensate(_ request: GesCompensationRequest) throws -> GesTransactionReason {
        guard let record = compensationImages.find(request.author, request.transaction, elapsedMicroseconds) else {
            guard compensationImages.enabled, let proposed = proposed(request.author, request.transaction) else { return .expired }
            // The record the decision creates keeps this first answer for a repeated compensation.
            proposed.compensationAnswered = true
            return .notCompensable
        }
        if let first = record.result { return first }
        if record.kind != .none { return record.kind }
        storage.begin()
        storage.limitExempt = true
        storage.setOrigin(.compensation, request.author)
        var conflict = false
        for image in record.images {
            // An entry that a client leases is not undone under its holder.
            if isLeased(image.entry) {
                conflict = true
                continue
            }
            guard let store = storage.store(image.entry.typeName), try shadowForChange(store, image.entry) else {
                conflict = true
                if storage.rejected { break }
                continue
            }
            let inverted = invert(store, image)
            if inverted == false || (inverted == nil && !restore(store, image)) { conflict = true }
        }

        // A root with entries of its own stays, and no entry returns without its root.
        if storage.keepRoots() { conflict = true }
        let result: GesTransactionReason
        if storage.rejected {
            storage.discard()
            result = .conflict
        } else {
            let id = try storage.commit(observer, vm)
            if !storage.events.isEmpty { fireStoreWatchers() }
            result = (storage.log.outcome(id) ?? .none) != .none || conflict ? .conflict : .none
        }

        record.result = result
        return result
    }

    // Applies the inverse of an entry's operations when every one is an Int64 add or subtract of a whole field that applied
    // exactly, without a clamp or a dropped write. Nil when they are not; false for a conflict, when the entry no longer
    // holds such values.
    // The change a participant still decides for the party's request, or for the first request of a keyed repeat; it applies
    // the request itself, so the owner cannot undo it. Nil when there is none.
    private func proposed(_ author: Int, _ transaction: Int64) -> PendingChange? {
        for change in pendingChanges where change.sink != nil {
            if let request = change.request, request.author == author && request.transaction == transaction { return change }
            if change.repeats.contains(where: { $0.request.author == author && $0.request.transaction == transaction }) { return change }
        }
        return nil
    }

    private func invert(_ store: GesInternalStore, _ image: GesCompensationImages.Image) -> Bool? {
        if image.before.isNothing || image.after.isNothing || image.operations.isEmpty { return nil }
        compensationDeltas.removeAll(keepingCapacity: true)
        for operation in image.operations {
            guard operation.verb == .add || operation.verb == .subtract, let name = operation.target.name, operation.target.index == 0, !operation.target.isNested, operation.entry != nil,
                let (value, unit) = operation.operand.integerOperand
            else { return nil }
            var amount = value
            if operation.verb == .subtract {
                if amount == Int64.min { return nil }
                amount = -amount
            }
            guard let at = compensationDeltas.firstIndex(where: { $0.field == name }) else {
                compensationDeltas.append((name, amount, unit))
                continue
            }
            let (sum, overflow) = compensationDeltas[at].delta.addingReportingOverflow(amount)
            if compensationDeltas[at].unit != unit || overflow { return nil }
            compensationDeltas[at].delta = sum
        }

        let before = image.before.asMap
        let after = image.after.asMap
        for (name, delta, unit) in compensationDeltas {
            guard let old = (before?.get(name) ?? .nothing).integerOperand, let applied = (after?.get(name) ?? .nothing).integerOperand, old.unit == unit, applied.unit == unit
            else { return nil }
            let (difference, overflow) = applied.value.subtractingReportingOverflow(old.value)
            if overflow || difference != delta { return nil }
        }

        // The inverse: the entry must still exist and hold Int64 values of the same unit, which it can take the delta from.
        if storage.stagedState(store, image.entry).isNothing { return false }

        let row = storage.upsert(store, image.entry)
        compensationValues.removeAll(keepingCapacity: true)
        for (name, delta, unit) in compensationDeltas {
            let field = store.fieldIndex(name)
            guard field >= 0, let current = storage.field(row, field).integerOperand, current.unit == unit else { return false }
            let (restored, overflow) = current.value.subtractingReportingOverflow(delta)
            if overflow { return false }
            compensationValues.append((field, restored))
        }

        // An inverse that breaks a field rule of the schema is a conflict of this entry alone, not of the whole commit.
        if store.external {
            var scratch = Array(storage.fields(row))
            for (field, restored) in compensationValues { scratch[field] = .integer(restored, unit: scratch[field].unit) }
            if GesHandleStates.normalized(store.type, store.stateRecord(scratch[...])) == nil { return false }
        }

        for (field, restored) in compensationValues { storage.setField(row, field, .integer(restored, unit: storage.field(row, field).unit)) }
        return true
    }

    // Restores an entry's before-image when the entry is still as the request left it: the same revision in the host's own
    // storage, the same state in a native source. False for an entry that moved.
    private func restore(_ store: GesInternalStore, _ image: GesCompensationImages.Image) -> Bool {
        let unchanged: Bool
        if store.source == nil {
            let slot = store.find(image.entry)
            unchanged = (slot >= 0 ? store.revision(slot) : -1) == image.revision
        } else {
            let state = storage.stagedState(store, image.entry)
            unchanged = state.isNothing ? image.after.isNothing : !image.after.isNothing && state == image.after
        }

        if !unchanged { return false }
        if image.before.isNothing {
            storage.remove(store, image.entry)
            return true
        }

        let row = storage.upsert(store, image.entry)
        storage.readState(row, image.before)
        return true
    }
}
