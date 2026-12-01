// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// Change requests (specs/HostRuntime.md#change-requests). The owner side: the requests waiting for the next message
// boundary, the native checks by type and the requests a participant has yet to answer. The writer side shares the pending
// list: a block sent through a route waits there, without request or sink, for the owner's answer.
extension GameEventScriptHost {
    // A request a participant left pending, which an answer or the deadline settles.
    final class PendingChange {
        let id: Int64
        let request: GesChangeRequest?
        let sink: (any GesChangeAnswerSink)?
        let deadline: Int64
        // The repeated keyed requests that wait for this one's answer.
        var repeats: [(request: GesChangeRequest, sink: any GesChangeAnswerSink)] = []

        init(_ id: Int64, _ request: GesChangeRequest?, _ sink: (any GesChangeAnswerSink)?, _ deadline: Int64) {
            self.id = id
            self.request = request
            self.sink = sink
            self.deadline = deadline
        }
    }

    // Whether a pending request expires at a deadline, which keeps the host from being idle.
    var hasChangeDeadline: Bool { changeTimeout > 0 && !pendingChanges.isEmpty }

    var nextChangeDeadline: Int64? {
        guard hasChangeDeadline else { return nil }
        var first = Int64.max
        for change in pendingChanges { first = min(first, change.deadline) }
        return first
    }

    /// Submits a change request to this host as the owner of the types it changes (specs/HostRuntime.md#change-requests).
    /// The next `executeFrame` checks it between messages, before the next queued message: route, native validators,
    /// replay, field rules. It commits the request as one transaction or proposes it to the type's participant, and
    /// answers the sink once.
    ///
    /// The request counts as a queued message for `GesRuntimeLimits.maxQueuedMessages`; when the queue is full, the sink
    /// receives a rejection with `GesTransactionReason.ownerLimit` and transaction id 0 before this method returns.
    ///
    /// - Parameters:
    ///   - request: The request.
    ///   - sink: The receiver of the answer.
    public func submitChangeRequest(_ request: GesChangeRequest, sink: any GesChangeAnswerSink) {
        if queueFull {
            sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: 0, reason: .ownerLimit, detail: nil))
            return
        }
        changeWork.append((request, sink))
    }

    /// Answers a change request that the participant of its type left pending (specs/HostRuntime.md#change-requests). An
    /// accepted request counts as applied: the participant writes it itself and reports it through `reportChanges(_:)`.
    ///
    /// - Parameters:
    ///   - transactionId: The owner's transaction id of the request, from `GesChangeProposal.transactionId`.
    ///   - decision: The decision.
    /// - Returns: Whether the request was pending; an expired, answered or unknown one is not.
    @discardableResult
    public func answerChangeRequest(_ transactionId: Int64, decision: GesChangeDecision) -> Bool {
        guard let index = pendingChanges.firstIndex(where: { $0.id == transactionId && $0.sink != nil }) else { return false }
        let change = pendingChanges.remove(at: index)
        settleChange(change, decision.reason, decision.detail)
        return true
    }

    /// Settles a transaction that a block left pending by sending a change request through a `GesChangeRoute`
    /// (specs/HostRuntime.md#change-requests), with the owner's answer to it. The deferred sends that wait for the
    /// transaction fire now; the route may also answer during its send.
    ///
    /// - Parameters:
    ///   - transactionId: This host's transaction id of the block, as `GesChangeRoute.send(_:key:operations:overwrite:)` named it.
    ///   - reason: `GesTransactionReason.none` when the owner applied the request, otherwise the reason it rejected it with.
    ///   - detail: The detail tag name of a rejection, without `#`, or `nil`.
    ///   - conflicts: The conflicts the owner parked for a rejection with `GesTransactionReason.conflict`, from
    ///     `GesChangeAnswer.conflicts` (specs/HostRuntime.md#parked-conflicts); 0 otherwise.
    /// - Returns: Whether the transaction was pending; an expired, settled or unknown one is not.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `detail` is no tag name or comes with an application, or
    ///   `conflicts` is negative or comes with another reason than `GesTransactionReason.conflict`.
    @discardableResult
    public func receiveChangeAnswer(_ transactionId: Int64, reason: GesTransactionReason, detail: String? = nil, conflicts: Int = 0) throws(GesApiError) -> Bool {
        if let detail, reason == .none || !GesText.isLowerName(detail) { throw .invalidArgument("'\(detail)' is no detail of this answer.") }
        if conflicts < 0 || (conflicts > 0 && reason != .conflict) { throw .invalidArgument("\(conflicts) conflicts do not fit this answer.") }
        guard let index = pendingChanges.firstIndex(where: { $0.id == transactionId && $0.sink == nil }) else { return false }
        let change = pendingChanges.remove(at: index)
        settleChange(change, reason, detail, conflicts)
        return true
    }

    // Sends the block the last commit left pending through its route, and tracks it until the owner answers; a route that
    // fails settles it as unreachable.
    func sendChangeFromContext() throws {
        let (id, routed, key) = storage.pendingSend!
        defer { storage.clearRoutedSend() }
        let change = PendingChange(id, nil, nil, changeTimeout > 0 ? Self.saturatingAdd(elapsedMicroseconds, changeTimeout) : Int64.max)
        pendingChanges.append(change)
        do { try routed.route.send(id, key: key, operations: storage.operations, overwrite: storage.overwrite) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
            if let index = pendingChanges.firstIndex(where: { $0 === change }) {
                pendingChanges.remove(at: index)
                settleChange(change, .unreachable, nil)
            }
        }
    }

    // Checks and decides the oldest submitted request.
    func processNextChange() throws {
        let (request, sink) = changeWork.removeFirst()
        if let key = request.idempotencyKey {
            // A repeat of the author's key runs no check: it receives the first answer, now or when the first one settles.
            let first = storage.begin(overwrite: false, key: key)
            if first != 0 {
                answerRepeat(request, sink, first)
                return
            }
        } else {
            storage.begin()
        }
        changeMismatches.removeAll(keepingCapacity: true)
        route(request)
        if !storage.rejected { try validate(request) }
        if !storage.rejected { checkOverwrite(request) }
        if !storage.rejected {
            for operation in request.operations {
                try replay(operation)
                if storage.rejected { break }
            }
            if !changeMismatches.isEmpty { try checkConflicts(request) }
        }

        // A parked request runs no handler: its commit writes only its `@Conflict` entries.
        if !storage.rejected && storage.parked == 0 && storage.checkProposal() {
            var changes: [(entry: GesHandle, current: GesValue, proposed: GesValue)] = []
            storage.collectChanges(&changes)
            if !changes.isEmpty { runChangeRequestHandlers(request, changes) }
            if !storage.rejected, let first = changes.first, let store = storage.store(first.entry.typeName), store.readOnly, let participant = changeParticipants[store.type.name] {
                if limits.maxPendingTransactions > 0 && storage.log.pendingCount >= limits.maxPendingTransactions {
                    storage.reject(.pendingLimit)
                } else {
                    try propose(request, sink, participant, changes)
                    return
                }
            }
        }

        let id = try storage.commit(observer, vm)
        if !storage.events.isEmpty { fireStoreWatchers() }
        let reason = storage.log.outcome(id) ?? .none
        sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: id, reason: reason, detail: storage.log.detail(id), conflicts: storage.log.conflicts(id)))
    }

    // The route of each type the request changes, in first-named order: the host owns it, through its storage or a native
    // source, and a read-only one has a participant.
    private func route(_ request: GesChangeRequest) {
        for operation in request.operations {
            let name = operation.typeName
            guard !storage.isInternal(name), let store = storage.store(name) else {
                storage.reject(.notOwned)
                return
            }
            if store.readOnly && changeParticipants[name] == nil {
                storage.reject(.readOnly)
                return
            }
        }
    }

    // Rejects a request that may undo another writer's change of a type declared `without overwrite` without carrying a base
    // (specs/HostRuntime.md#change-requests): an overwrite request, a removeAll, or a set, remove or removeFirst without base.
    private func checkOverwrite(_ request: GesChangeRequest) {
        for operation in request.operations where storage.store(operation.typeName)!.type.forbidsOverwrite {
            let unbased = operation.base == nil && (operation.verb == .set || operation.verb == .remove || operation.verb == .removeFirst)
            if request.overwrite || operation.verb == .removeAll || unbased {
                storage.reject(.overwriteForbidden)
                return
            }
        }
    }

    // Compares an operation's base with the owner's committed value of its path; a mismatch waits for the replay's result.
    private func checkBase(_ store: GesInternalStore, _ operation: GesChangeOperation) throws {
        guard let written = operation.base else { return }
        let slot = store.find(operation.entry!)
        let current = try Self.pathBase(store, slot >= 0 ? store.record(slot) : .nothing, operation)
        if written == current { return }
        changeMismatches.append((operation, current))
    }

    // Decides the mismatched bases after the replay (specs/HostRuntime.md#change-bases): a path whose replayed value equals
    // the owner's committed one is merged away. A replay that failed rejects the request with #conflict, and so do the other
    // conflicts unless every one is on a type declared `conflicts keep` that the host stores itself: those park the request
    // (specs/HostRuntime.md#parked-conflicts).
    private func checkConflicts(_ request: GesChangeRequest) throws {
        defer { changeMismatches.removeAll(keepingCapacity: true) }
        if storage.rejected {
            storage.override(.conflict)
            return
        }
        var keep = true
        var count = 0
        for index in changeMismatches.indices {
            let (operation, current) = changeMismatches[index]
            let store = storage.store(operation.typeName)!
            let replayed = try Self.pathBase(store, storage.stagedState(store, operation.entry!), operation)
            if let current, let replayed, current == replayed { continue }
            changeMismatches[count] = (operation, current)
            count += 1
            if store.type.conflicts != .keep || store.readOnly { keep = false }
        }
        changeMismatches.removeSubrange(count...)
        if count == 0 { return }
        if keep { try park(request, changeMismatches) } else { storage.override(.conflict) }
    }

    // Parks a request's conflicts: one `@Conflict` entry per conflicting path, keyed by the owner's transaction id of the
    // request, which its commit writes instead of the request's changes. A type over its conflict limit or a value that
    // prints longer than the host's limit rejects the request with #ownerLimit.
    private func park(_ request: GesChangeRequest, _ conflicts: [(GesChangeOperation, GesChangeBase?)]) throws {
        let parked = storage.conflicts
        let root = GesValue.integer(storage.log.lastId + 1)
        var entries: [(key: GesHandle, fields: [GesValue])] = []
        entries.reserveCapacity(conflicts.count)
        for (operation, _) in conflicts {
            let store = storage.store(operation.typeName)!
            let entry = operation.entry!
            let entryText = GesHandle.fromWire(typeName: entry.typeName, id: entry.id, version: .nothing, part: entry.part, isKeyed: entry.isKeyed).description
            let path = operation.field.map { operation.index > 0 ? "\($0)[\(operation.index)]" : $0 } ?? ""
            let part = String(entryText.dropFirst()) + "/" + path
            if part.utf8.count > GesHandleType.conflictPartLength {
                storage.reject(.ownerLimit)
                return
            }
            let key = GesHandle.fromWire(typeName: GesHandleType.conflictTypeName, id: root, version: .nothing, part: try! .text(part), isKeyed: true)
            if entries.contains(where: { $0.key == key }) { continue }
            let slot = store.find(entry)
            let base = try GesSchemaValues.baseValue(store.type, operation.base, operation.field, operation.index)
            guard let baseText = try conflictText(base),
                let currentText = try conflictText(Self.pathValue(slot >= 0 ? store.record(slot) : .nothing, operation)),
                let proposedText = try conflictText(Self.pathValue(storage.stagedState(store, entry), operation))
            else {
                storage.reject(.ownerLimit)
                return
            }
            let fields: [GesValue] = [
                .integer(Int64(request.author)), baseText, currentText, try! .text(entryText), try! .text(path), proposedText, .integer(request.transaction),
            ]
            entries.append((key, fields))
        }

        // A type keeps at most its limit of parked conflicts, those of earlier requests included.
        for (operation, _) in conflicts {
            let type = storage.store(operation.typeName)!.type
            let prefix = type.name + ":"
            var held = 0
            for slot in 0..<parked.count where parked.key(slot).part.asText.hasPrefix(prefix) { held += 1 }
            for (key, _) in entries where key.part.asText.hasPrefix(prefix) { held += 1 }
            if held <= type.maxConflicts { continue }
            storage.reject(.ownerLimit)
            return
        }

        storage.park(entries.count)
        for (key, fields) in entries {
            let row = storage.upsert(parked, key)
            for (field, value) in fields.enumerated() { storage.setField(row, field, value) }
        }
    }

    // The value of an operation's path in an entry state: the state, a field or one list element; Nothing when it is absent.
    private static func pathValue(_ state: GesValue, _ operation: GesChangeOperation) -> GesValue {
        guard !state.isNothing, let field = operation.field else { return state }
        let value = state.asMap?.get(field) ?? .nothing
        if operation.index == 0 { return value }
        guard value.valueKind == .list else { return .nothing }
        let list = value.asList
        return operation.index <= list.count ? list[operation.index - 1] : .nothing
    }

    // The printed text of a parked value, Nothing for an absent one; nil when it prints longer than the host's limit.
    private func conflictText(_ value: GesValue) throws -> GesValue? {
        if value.isNothing || !GesDocumentFormatter.isPrintable(value, handles: true) { return .nothing }
        let printed = try GesDocumentFormatter.format(value, Self.conflictFormat, handles: true)
        if printed.utf8.count > storage.conflictTextLimit { return nil }
        return GesValue.text(printed)
    }

    // One line, so a parked value's text does not depend on a layout.
    private static let conflictFormat = GesDocumentFormat(lineWidth: .max)

    // The base of an operation's path in an entry state; absent for a missing entry, nil when the value cannot be encoded.
    private static func pathBase(_ store: GesInternalStore, _ state: GesValue, _ operation: GesChangeOperation) throws -> GesChangeBase? {
        state.isNothing ? .absent : try GesSchemaValues.changeBase(store.type, state, operation.field, operation.index)
    }

    // The native validators of the types the request changes, once per type in first-named order; the first rejection
    // decides.
    private func validate(_ request: GesChangeRequest) throws {
        if changeValidators.isEmpty { return }
        let operations = request.operations
        for index in operations.indices {
            let name = operations[index].typeName
            if operations[..<index].contains(where: { $0.typeName == name }) { continue }
            guard let validator = changeValidators[name] else { continue }
            let decision: GesChangeDecision?
            do { decision = try validator.validate(name, request: request) } catch let fault as any GesFatalRuntimeError { throw fault } catch { decision = nil }
            if let decision {
                if !decision.accepted { storage.reject(decision.reason, decision.detail) }
            } else {
                storage.reject(.undecided)
            }
            if storage.rejected { return }
        }
    }

    // The change request handlers of the types the request changes (specs/Language.md#change-requests): per type in
    // first-named order, the Programs in load order; the first rejection decides.
    private func runChangeRequestHandlers(_ request: GesChangeRequest, _ changes: [(entry: GesHandle, current: GesValue, proposed: GesValue)]) {
        let ordered = instances.values.filter { !$0.linked.changeRequestHandlers.isEmpty }.sorted { $0.registrationID < $1.registrationID }
        if ordered.isEmpty { return }
        let operations = request.operations
        for index in operations.indices {
            let name = operations[index].typeName
            if operations[..<index].contains(where: { $0.typeName == name }) { continue }
            var requestValue: GesValue?
            for instance in ordered {
                for handler in instance.linked.changeRequestHandlers where handler.typeName == name {
                    if requestValue == nil { requestValue = Self.changeRequestValue(request, name, changes) }
                    let (reason, detail) = decideChangeRequest(instance.linked, handler.entryAddress, requestValue!)
                    if reason == .none { continue }
                    storage.reject(reason, detail)
                    return
                }
            }
        }
    }

    // Runs one handler; `accept` returns true, `reject` false and `reject #detail` the tag.
    private func decideChangeRequest(_ program: GesLinkedProgram, _ entryAddress: UInt16, _ requestValue: GesValue) -> (GesTransactionReason, String?) {
        let boundary = context.beginHandler()
        let outcome = vm!.construct(program, entry: Int(entryAddress), arguments: [requestValue], context: context)
        _ = context.endBoundary(boundary)
        guard case .success(let result) = outcome else { return (.undecided, nil) }
        switch result.kind {
        case .boolean: return result.asBoolean ? (.none, nil) : (.refused, nil)
        case .tag: return (.refused, result.asText)
        default: return (.undecided, nil)
        }
    }

    // The handler's `request`: the changes of one type, in the key order of their handles.
    private static func changeRequestValue(_ request: GesChangeRequest, _ typeName: String, _ changes: [(entry: GesHandle, current: GesValue, proposed: GesValue)]) -> GesValue {
        let own = changes.filter { $0.entry.typeName == typeName }.sorted { $0.entry < $1.entry }
        let items = own.map { change in
            GesValue.record(
                typeName: "Change",
                keys: ["entry", "current", "proposed", "fields"],
                values: [.handle(change.entry), change.current, change.proposed, .list(changedFields(request, change.entry).map { .text($0) })]
            )
        }
        return .record(
            typeName: "ChangeRequest",
            keys: ["author", "transaction", "key", "changes"],
            values: [.integer(Int64(request.author)), .integer(request.transaction), request.key ?? .nothing, .list(items)]
        )
    }

    // Stages one operation as the transaction block verb of the same name does.
    private func replay(_ operation: GesChangeOperation) throws {
        let store = storage.store(operation.typeName)!
        switch operation.verb {
        case .removeAll:
            if let root = operation.entry, root.hasPart || store.type.root == nil || root.typeName != store.type.root!.name {
                storage.reject(.typeMismatch)
                return
            }
            if try !shadowAllForChange(store, operation.entry) { return }
            storage.removeAll(store, operation.entry)
            return
        case .remove:
            if try !shadowForChange(store, operation.entry!) { return }
            try checkBase(store, operation)
            storage.remove(store, operation.entry!)
            return
        default:
            break
        }

        let key = operation.entry!
        if try !shadowForChange(store, key) { return }
        try checkBase(store, operation)
        let row = storage.upsert(store, key)
        let operand = operation.operand
        guard let name = operation.field else {
            if !storage.readRecord(row, operand) { storage.reject(.typeMismatch) }
            return
        }

        let field = store.fieldIndex(name)
        if field < 0 {
            storage.reject(.fieldRule)
            return
        }

        let slot = storage.field(row, field)
        if operation.index > 0 {
            guard let position = GesVirtualMachine.elementIndex(storage, slot, .integer(Int64(operation.index))) else { return }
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
    private func shadowForChange(_ store: GesInternalStore, _ key: GesHandle) throws -> Bool {
        if store.source == nil || storage.hasRow(store, key) { return true }
        guard let binding = handleResolvers[store.type.name] else {
            storage.reject(.sourceFailed)
            return false
        }

        let state: GesHandleState
        do { state = try GesHandleStates.resolve(binding, changeResolveCall, key, nil, 0) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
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

    private func shadowAllForChange(_ store: GesInternalStore, _ root: GesHandle?) throws -> Bool {
        if store.source == nil { return true }
        var handles: [GesHandle]?
        if let binding = handleResolvers[store.type.name] {
            do { handles = try GesHandleStates.handles(binding, root) } catch let fault as any GesFatalRuntimeError { throw fault } catch { handles = nil }
        }

        guard let handles else {
            storage.reject(.sourceFailed)
            return false
        }

        for handle in handles where try !shadowForChange(store, handle) { return false }
        return true
    }

    // Logs the checked request as pending and asks the participant, which may decide now or later.
    private func propose(
        _ request: GesChangeRequest,
        _ sink: any GesChangeAnswerSink,
        _ participant: any GesChangeParticipant,
        _ staged: [(entry: GesHandle, current: GesValue, proposed: GesValue)]
    ) throws {
        let entries = staged.map { GesChangeEntry(entry: $0.entry, current: $0.current, proposed: $0.proposed, fields: Self.changedFields(request, $0.entry)) }
        storage.discard()
        let id = storage.log.addPending()
        storage.recordPendingKey(id)
        let deadline = changeTimeout > 0 ? Self.saturatingAdd(elapsedMicroseconds, changeTimeout) : Int64.max
        let change = PendingChange(id, request, sink, deadline)
        pendingChanges.append(change)
        let decision: GesChangeDecision?
        do { decision = try participant.decide(GesChangeProposal(transactionId: id, request: request, changes: entries)) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
            decision = .undecided
        }

        // The participant may have answered through answerChangeRequest already.
        guard let decision, let index = pendingChanges.firstIndex(where: { $0 === change }) else { return }
        pendingChanges.remove(at: index)
        settleChange(change, decision.reason, decision.detail)
    }

    private static func saturatingAdd(_ left: Int64, _ right: Int64) -> Int64 { right > Int64.max - left ? Int64.max : left + right }

    // The fields the request's field operations name for one entry, as `field` or `field[index]`, distinct, in request
    // order.
    private static func changedFields(_ request: GesChangeRequest, _ entry: GesHandle) -> [String] {
        var fields: [String] = []
        for operation in request.operations {
            guard let field = operation.field, let key = operation.entry, key == entry else { continue }
            let path = operation.index > 0 ? "\(field)[\(operation.index)]" : field
            if !fields.contains(path) { fields.append(path) }
        }
        return fields
    }

    private func settleChange(_ change: PendingChange, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int = 0) {
        storage.settle(change.id, reason, detail, conflicts: conflicts)
        if reason == .none { observer?.transactionCommitted(id: change.id, delta: 0) } else { observer?.transactionRejected(id: change.id, reason: reason) }
        change.sink?.changeAnswered(change.request!, answer: GesChangeAnswer(transactionId: change.id, reason: reason, detail: detail, conflicts: conflicts))
        for (request, sink) in change.repeats { sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: change.id, reason: reason, detail: detail, conflicts: conflicts)) }
        fireTransactionWatchers(change.id, reason, conflicts)
    }

    // Answers a repeated keyed request with its first result, or holds it until the pending first request settles.
    private func answerRepeat(_ request: GesChangeRequest, _ sink: any GesChangeAnswerSink, _ first: Int64) {
        if let kept = storage.keys.kept(first) {
            sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: first, reason: kept.reason, detail: kept.detail, conflicts: kept.conflicts))
            return
        }
        if let change = pendingChanges.first(where: { $0.id == first }) {
            change.repeats.append((request, sink))
            return
        }
        // Unreachable: a pending owner key belongs to a proposed request.
        sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: 0, reason: .unreachable, detail: nil))
    }

    // Answers the pending requests whose deadline passed with Unreachable.
    func expireChanges() {
        if !hasChangeDeadline { return }
        let now = elapsedMicroseconds
        var index = 0
        while index < pendingChanges.count {
            let change = pendingChanges[index]
            if change.deadline > now {
                index += 1
                continue
            }
            pendingChanges.remove(at: index)
            settleChange(change, .unreachable, nil)
        }
    }

    // A reset answers every queued and pending request with Unreachable.
    func abandonChanges() {
        if !changeWork.isEmpty {
            let requests = changeWork
            changeWork.removeAll()
            for (request, sink) in requests { sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: 0, reason: .unreachable, detail: nil)) }
        }

        if !pendingChanges.isEmpty {
            let changes = pendingChanges
            pendingChanges.removeAll()
            for change in changes { settleChange(change, .unreachable, nil) }
        }
    }
}
