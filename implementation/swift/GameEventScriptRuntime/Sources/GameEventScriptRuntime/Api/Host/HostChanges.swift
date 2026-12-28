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
        // The route and type of a request this host sent, which a late acceptance compensates through.
        var route: (any GesChangeRoute)?
        var typeName: String?
        // The idempotency key of a request this host sent, nil without one.
        var key: GesValue?
        // The operations of a request this host sent, which map the issues of the owner's answer to entries and paths.
        var operations: [GesChangeOperation] = []
        // The repeated keyed requests that wait for this one's answer.
        var repeats: [(request: GesChangeRequest, sink: any GesChangeAnswerSink)] = []
        // Whether a compensation of this proposed request was already answered as not compensable, which its record keeps.
        var compensationAnswered = false

        init(_ id: Int64, _ request: GesChangeRequest?, _ sink: (any GesChangeAnswerSink)?, _ deadline: Int64) {
            self.id = id
            self.request = request
            self.sink = sink
            self.deadline = deadline
        }
    }

    // One queued owner work item: a change request or a compensation.
    struct ChangeWork {
        let request: GesChangeRequest?
        let sink: (any GesChangeAnswerSink)?
        let compensation: GesCompensationRequest?
        let compensationSink: (any GesCompensationSink)?
    }

    // A routed request settled as unreachable, remembered for the compensation window; compensating once its late
    // acceptance was compensated and the owner's answer is awaited until deadline.
    final class LateChange {
        let id: Int64
        let route: any GesChangeRoute
        let typeName: String
        let key: GesValue?
        var deadline: Int64
        var compensating = false
        // Whether the owner applied it late while a retry with its key was pending, whose answer decides its compensation.
        var applied = false
        // Whether the awaited compensation has a timeout and counts in compensationDeadlines.
        var timed = false

        init(_ id: Int64, _ route: any GesChangeRoute, _ typeName: String, _ key: GesValue?, _ deadline: Int64) {
            self.id = id
            self.route = route
            self.typeName = typeName
            self.key = key
            self.deadline = deadline
        }
    }

    private var hasPendingDeadline: Bool { changeTimeout > 0 && !pendingChanges.isEmpty }

    // Whether a pending request or an awaited compensation expires at a deadline, which keeps the host from being idle.
    var hasChangeDeadline: Bool { hasPendingDeadline || compensationDeadlines > 0 }

    var nextChangeDeadline: Int64? {
        guard hasChangeDeadline else { return nil }
        var first = Int64.max
        if hasPendingDeadline { for change in pendingChanges { first = min(first, change.deadline) } }
        if compensationDeadlines > 0 { for late in lateChanges where late.compensating { first = min(first, late.deadline) } }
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
        changeWork.append(ChangeWork(request: request, sink: sink, compensation: nil, compensationSink: nil))
    }

    /// Asks this host, as the owner, to compensate a change request it committed (specs/HostRuntime.md#compensation): the
    /// next `executeFrame` undoes the request's changes as one new transaction, between messages, and answers the sink once.
    ///
    /// The answer is `GesTransactionReason.none` when every changed entry was restored, `GesTransactionReason.conflict` when
    /// an entry changed since, `GesTransactionReason.expired` when the host keeps no before-images of the request
    /// (compensation window 0, or passed, or dropped at `GesRuntimeLimits.maxCompensationImages`),
    /// `GesTransactionReason.notFound` for a request it rejected, and `GesTransactionReason.notCompensable` for one a
    /// participant applied or still decides. A repeat answers the first result. The request counts as a queued message for
    /// `GesRuntimeLimits.maxQueuedMessages`; when the queue is full, the sink receives `GesTransactionReason.ownerLimit`
    /// before this method returns.
    ///
    /// - Parameters:
    ///   - request: The author and the author's transaction id of the change request.
    ///   - sink: The receiver of the answer.
    public func compensateChangeRequest(_ request: GesCompensationRequest, sink: any GesCompensationSink) {
        if queueFull {
            sink.compensationAnswered(request, reason: .ownerLimit)
            return
        }
        changeWork.append(ChangeWork(request: nil, sink: nil, compensation: request, compensationSink: sink))
    }

    /// Reports the owner's answer to a compensation this host sent through `GesChangeRoute.compensate(_:typeName:)`
    /// (specs/HostRuntime.md#compensation). `GesTransactionReason.none` marks the transaction compensated; another reason
    /// reaches `GesRuntimeObserver.compensationFailed(id:part:reason:)`.
    ///
    /// - Parameters:
    ///   - transactionId: This host's transaction id, as `GesChangeRoute.compensate(_:typeName:)` named it.
    ///   - reason: The owner's answer.
    /// - Returns: Whether the host awaited the compensation; a late, repeated or unknown answer is not.
    @discardableResult
    public func receiveCompensationAnswer(_ transactionId: Int64, reason: GesTransactionReason) -> Bool {
        for index in lateChanges.indices {
            let change = lateChanges[index]
            if change.id != transactionId || !change.compensating { continue }
            removeLate(index)
            // An answer after the deadline is late, even when no pump expired the compensation yet.
            if change.deadline <= elapsedMicroseconds {
                observer?.compensationFailed(id: transactionId, part: 0, reason: .unreachable)
                return false
            }
            if reason == .none { storage.log.setCompensated(transactionId) } else { observer?.compensationFailed(id: transactionId, part: 0, reason: reason) }
            return true
        }
        return false
    }

    // An answer to a routed request the timeout settled as unreachable: an applied one is compensated, now that the owner
    // applied it after all (specs/HostRuntime.md#compensation); a rejected one needs nothing. The transaction stays
    // unreachable. A fatal error of the route propagates to the caller.
    private func receiveLateAnswer(_ transactionId: Int64, _ reason: GesTransactionReason) throws {
        let now = elapsedMicroseconds
        for index in lateChanges.indices {
            let change = lateChanges[index]
            if change.id != transactionId || change.compensating || change.applied { continue }
            if reason != .none || change.deadline <= now {
                removeLate(index)
                return
            }

            // A pending retry with the same key repeats this application at the owner: its answer decides (settleSent).
            if hasPendingRetry(change) {
                change.applied = true
                return
            }

            try compensate(change, now)
            return
        }
    }

    // Asks the owner to compensate a late request it applied, and awaits the answer until the timeout.
    private func compensate(_ change: LateChange, _ now: Int64) throws {
        change.compensating = true
        change.deadline = changeTimeout > 0 ? Self.saturatingAdd(now, changeTimeout) : Int64.max
        change.timed = changeTimeout > 0
        if change.timed { compensationDeadlines += 1 }
        do { try change.route.compensate(change.id, typeName: change.typeName) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
            guard let at = lateChanges.firstIndex(where: { $0 === change }) else { return }
            removeLate(at)
            observer?.compensationFailed(id: change.id, part: 0, reason: .unreachable)
        }
    }

    // Whether a later request of this host with the same key, route and type still waits for the owner's answer.
    private func hasPendingRetry(_ change: LateChange) -> Bool {
        if change.key == nil { return false }
        return pendingChanges.contains { Self.isRetry($0, of: change) }
    }

    private static func isRetry(_ retry: PendingChange, of change: LateChange) -> Bool {
        guard retry.id != change.id, let route = retry.route, route === change.route, retry.typeName == change.typeName, let key = retry.key else { return false }
        return key == change.key
    }

    // Settles the late requests a keyed retry repeated: an applied retry is the same application, which stays; a failed one
    // leaves an applied late request to its compensation.
    private func settleRetried(_ retry: PendingChange, _ reason: GesTransactionReason) throws {
        let now = elapsedMicroseconds
        var index = 0
        while index < lateChanges.count {
            let change = lateChanges[index]
            if change.compensating || !Self.isRetry(retry, of: change) {
                index += 1
                continue
            }
            // After an applied retry the owner holds the key's one application; past its window a late request is forgotten.
            if reason == .none || change.deadline <= now {
                removeLate(index)
                continue
            }
            if change.applied {
                change.applied = false
                try compensate(change, now)
                if index < lateChanges.count && lateChanges[index] === change { index += 1 }
                continue
            }
            index += 1
        }
    }

    // Settles a request this host sent, and the late requests a retry of it with the same key repeated.
    private func settleSent(_ change: PendingChange, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int = 0, _ issues: GesLoggedIssues? = nil) throws {
        settleChange(change, reason, detail, conflicts, issues)
        if change.key != nil && !lateChanges.isEmpty { try settleRetried(change, reason) }
    }

    private func removeLate(_ index: Int) {
        let change = lateChanges.remove(at: index)
        if change.timed { compensationDeadlines -= 1 }
    }

    /// Answers a change request that the participant of its type left pending (specs/HostRuntime.md#change-requests). An
    /// accepted request counts as applied: the participant writes it itself and reports it through `reportChanges(_:)`.
    ///
    /// - Parameters:
    ///   - transactionId: The owner's transaction id of the request, from `GesChangeProposal.transactionId`.
    ///   - decision: The decision.
    /// - Returns: Whether the request was pending; an expired, answered or unknown one is not.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when an issue of the decision names an operation the pending request
    ///   does not have.
    @discardableResult
    public func answerChangeRequest(_ transactionId: Int64, decision: GesChangeDecision) throws(GesApiError) -> Bool {
        guard let index = pendingChanges.firstIndex(where: { $0.id == transactionId && $0.sink != nil }) else { return false }
        let change = pendingChanges[index]
        let operations = change.request!.operations
        if !GesChangeIssue.fit(decision.issues, operations.count) { throw .invalidArgument("An issue names an operation the request does not have.") }
        pendingChanges.remove(at: index)
        operationDepth += 1
        settleChange(change, decision.reason, decision.detail, 0, GesLoggedIssues.of(decision.issues, operations))
        operationDepth -= 1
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
    ///   - issues: The issues of a rejection in strictly ascending operation order, from `GesChangeAnswer.issues`
    ///     (specs/HostRuntime.md#answer-issues); the log keeps them with the entry and path of each operation the block sent.
    ///     An issue that names an operation the block did not send is left out.
    /// - Returns: Whether the transaction was pending; an expired, settled or unknown one is not.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `detail` is no tag name or comes with an application, `conflicts`
    ///   is negative or comes with another reason than `GesTransactionReason.conflict`, or `issues` come with an application
    ///   or are not in strictly ascending operation order; a `GesFatalRuntimeError` the route threw while compensating a late
    ///   application, unchanged.
    @discardableResult
    public func receiveChangeAnswer(_ transactionId: Int64, reason: GesTransactionReason, detail: String? = nil, conflicts: Int = 0, issues: [GesChangeIssue] = []) throws -> Bool {
        if let detail, reason == .none || !GesText.isLowerName(detail) { throw GesApiError.invalidArgument("'\(detail)' is no detail of this answer.") }
        if conflicts < 0 || (conflicts > 0 && reason != .conflict) { throw GesApiError.invalidArgument("\(conflicts) conflicts do not fit this answer.") }
        let named = try GesChangeIssue.checked(issues)
        if !named.isEmpty && reason == .none { throw GesApiError.invalidArgument("An applied answer has no issues.") }
        guard let index = pendingChanges.firstIndex(where: { $0.id == transactionId && $0.sink == nil }) else {
            if !lateChanges.isEmpty { try receiveLateAnswer(transactionId, reason) }
            return false
        }
        let change = pendingChanges.remove(at: index)
        operationDepth += 1
        defer { operationDepth -= 1 }
        try settleSent(change, reason, detail, conflicts, named.isEmpty ? nil : GesLoggedIssues.of(named, change.operations))
        return true
    }

    // Sends the block the last commit left pending through its route, and tracks it until the owner answers; a route that
    // fails settles it as unreachable.
    func sendChangeFromContext() throws {
        let (id, routed, key) = storage.pendingSend!
        defer { storage.clearRoutedSend() }
        if holds { return holdChange(id, routed, key) }
        try sendChange(id, routed, key, storage.operations, overwrite: storage.overwrite)
    }

    func sendChange(_ id: Int64, _ routed: GesRoutedType, _ key: GesValue?, _ operations: [GesChangeOperation], overwrite: Bool) throws {
        let change = PendingChange(id, nil, nil, changeTimeout > 0 ? Self.saturatingAdd(elapsedMicroseconds, changeTimeout) : Int64.max)
        change.route = routed.route
        change.typeName = routed.type.name
        change.key = key
        change.operations = operations
        pendingChanges.append(change)
        do { try routed.route.send(id, key: key, operations: operations, overwrite: overwrite) } catch let fault as any GesFatalRuntimeError { throw fault } catch {
            if let index = pendingChanges.firstIndex(where: { $0 === change }) {
                pendingChanges.remove(at: index)
                try settleSent(change, .unreachable, nil)
            }
        }
    }

    // Decides the oldest submitted request or compensation. A fatal error on the way reaches the caller of the pump and leaves
    // neither an open block nor staged entries behind.
    func processNextChange() throws {
        let work = changeWork.removeFirst()
        do {
            if let compensation = work.compensation {
                let answer = try compensate(compensation)
                work.compensationSink!.compensationAnswered(compensation, reason: answer)
                return
            }
            try processChangeRequest(work.request!, work.sink!)
        } catch {
            storage.discard()
            throw error
        }
    }

    /// Whether the key of a party's request already has a first result here, settled or pending, which a repeat receives.
    /// - Parameters:
    ///   - author: The party.
    ///   - key: The request's key, or nil.
    /// - Returns: Whether the host knows the key.
    @_spi(Network) public func knowsKey(_ author: Int, _ key: GesValue?) -> Bool {
        guard author > 0, let key, let known = GesIdempotencyKeys.keyOf(Int64(author), key) else { return false }
        return storage.keys.find(known) != 0
    }

    // Whether the owner keeps the before-images of a request: a party's request, with a compensation window.
    private func keepsImages(_ request: GesChangeRequest) -> Bool { request.author != 0 && compensationImages.enabled }

    // Checks and decides one submitted request.
    private func processChangeRequest(_ request: GesChangeRequest, _ sink: any GesChangeAnswerSink) throws {
        if let key = request.idempotencyKey {
            // A repeat of the author's key runs no check: it receives the first answer, now or when the first one settles.
            let first = storage.begin(overwrite: false, key: key)
            if first != 0 {
                if keepsImages(request) { compensationImages.alias(request.author, request.transaction, first, elapsedMicroseconds) }
                answerRepeat(request, sink, first)
                return
            }
        } else {
            storage.begin()
        }
        storage.setOrigin(.changeRequest, request.author)
        // A request without the right to its changes or against another session's lease reached the host only as a repeat of a key that is free by now.
        if let refused = request.refused, !storage.rejected {
            storage.reject(request.refusedReason)
            for issue in refused { storage.addIssue(request.operations, issue) }
        }
        let checker = changeChecker
        checker.bindings = handleResolvers
        checker.modelChecks = modelChecks
        defer { checker.bindings = [:] }
        checker.route(request, changeParticipants)
        if !leases.isEmpty && !storage.rejected { checkLeases(request) }
        if !storage.rejected { try validate(request) }
        if !storage.rejected { try checker.check(request) }
        if !checker.conflicts.isEmpty {
            try park(request, checker)
            checker.conflicts.removeAll(keepingCapacity: true)
        }

        // A parked request runs no handler: its commit writes only its `@Conflict` entries.
        var images: [GesCompensationImages.Image] = []
        if !storage.rejected && storage.parked == 0 && checker.checkProposal(request) {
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
            if !storage.rejected && keepsImages(request) {
                // Undoing the request restores the entries its removals of roots take along, which no check above heard of.
                storage.cascade()
                changes.removeAll(keepingCapacity: true)
                storage.collectChanges(&changes)
                images = Self.captureImages(request, changes)
            }
        }

        let id = try storage.commit(observer, vm)
        if !storage.events.isEmpty { fireStoreWatchers() }
        let reason = storage.log.outcome(id) ?? .none
        if keepsImages(request) {
            if reason == .none { stampRevisions(&images) } else { images = [] }
            compensationImages.add(request.author, request.transaction, id, reason == .none ? .none : .notFound, images, elapsedMicroseconds)
        }
        sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: id, reason: reason, detail: storage.log.detail(id), conflicts: storage.log.conflicts(id), issues: storage.log.issues(id)))
    }

    // Parks a request's conflicts: one `@Conflict` entry per conflicting base path, keyed by the owner's transaction id of the
    // request, which its commit writes instead of the request's changes. A type over its conflict limit or a value that
    // prints longer than the host's limit rejects the request with #ownerLimit. The parked conflicts are the request's issues.
    private func park(_ request: GesChangeRequest, _ checker: GesChangeChecker) throws {
        let conflicts = checker.conflicts
        let parked = storage.conflicts
        let root = GesValue.integer(storage.log.lastId + 1)
        var entries: [(key: GesHandle, fields: [GesValue])] = []
        entries.reserveCapacity(conflicts.count)
        for (_, operation, _) in conflicts {
            let store = storage.store(operation.typeName)!
            let entry = operation.entry!
            let entryText = GesHandle.fromWire(typeName: entry.typeName, id: entry.id, version: .nothing, part: entry.part, isKeyed: entry.isKeyed).description
            let target = operation.target.basePath
            let path = target.text ?? ""
            let part = String(entryText.dropFirst()) + "/" + path
            if part.utf8.count > GesHandleType.conflictPartLength {
                storage.reject(.ownerLimit)
                return
            }
            let key = GesHandle.fromWire(typeName: GesHandleType.conflictTypeName, id: root, version: .nothing, part: .text(part), isKeyed: true)
            if entries.contains(where: { $0.key == key }) { continue }
            let slot = store.find(entry)
            let base = try GesSchemaValues.baseValue(store.type, operation.base, target)
            guard let baseText = try conflictText(base),
                let currentText = try conflictText(GesStatePlaces.read(store.type.resolved.state!, slot >= 0 ? store.record(slot) : .nothing, target)),
                let proposedText = try conflictText(GesStatePlaces.read(store.type.resolved.state!, storage.stagedState(store, entry), target))
            else {
                storage.reject(.ownerLimit)
                return
            }
            let fields: [GesValue] = [
                .integer(Int64(request.author)), baseText, currentText, .text(entryText), .text(path), proposedText, .integer(request.transaction),
            ]
            entries.append((key, fields))
        }

        // A type keeps at most its limit of parked conflicts, those of earlier requests included.
        for (_, operation, _) in conflicts {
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
        checker.addConflictIssues(request.operations)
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
            if let decision, GesChangeIssue.fit(decision.issues, operations.count) {
                if !decision.accepted {
                    storage.reject(decision.reason, decision.detail)
                    for issue in decision.issues { storage.addIssue(operations, issue) }
                }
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
                    if requestValue == nil { requestValue = changeRequestValue(request, name, changes) }
                    let (reason, detail, issues) = decideChangeRequest(instance.linked, handler.entryAddress, requestValue!, operations, name)
                    if reason == .none { continue }
                    storage.reject(reason, detail)
                    for issue in issues { storage.addIssue(operations, issue) }
                    return
                }
            }
        }
    }

    // Runs one handler; `accept` returns true, `reject` false and `reject #detail` the tag, and with issues that `refuse` collected
    // both return the issues followed by the detail (specs/Bytecode.md#entry-tables).
    private func decideChangeRequest(
        _ program: GesLinkedProgram,
        _ entryAddress: UInt16,
        _ requestValue: GesValue,
        _ operations: [GesChangeOperation],
        _ typeName: String
    ) -> (GesTransactionReason, String?, [GesChangeIssue]) {
        let boundary = context.beginHandler()
        let outcome = vm!.construct(program, entry: Int(entryAddress), arguments: [requestValue], context: context)
        _ = context.endBoundary(boundary)
        guard case .success(let result) = outcome else { return (.undecided, nil, []) }
        switch result.kind {
        case .boolean: return result.asBoolean ? (.none, nil, []) : (.refused, nil, [])
        case .tag: return (.refused, result.asText, [])
        case .list: return Self.refusedAtPlaces(result.asList, operations, typeName)
        default: return (.undecided, nil, [])
        }
    }

    // The issues a handler collected, each `[entry, template, detail, index…]`, then the detail: mapped to the operations they
    // concern (specs/HostRuntime.md#issues-at-places). An entry that is no handle of the handler's type an operation is on, an
    // index that is no integer from 1 to 2³¹−1 or any other shape decides nothing.
    private static func refusedAtPlaces(_ items: [GesValue], _ operations: [GesChangeOperation], _ typeName: String) -> (GesTransactionReason, String?, [GesChangeIssue]) {
        let undecided: (GesTransactionReason, String?, [GesChangeIssue]) = (.undecided, nil, [])
        guard items.count >= 2, let detail = tagOrNothing(items[items.count - 1]) else { return undecided }
        var details = [String?](repeating: nil, count: operations.count)
        var named = [Bool](repeating: false, count: operations.count)
        for position in 0..<(items.count - 1) {
            guard let issue = items[position].listValue, issue.count >= 3 else { return undecided }
            let entryValue = issue[0]
            let entry = entryValue.kind == .handle ? entryValue.handleValue : entryValue.customTypeName == "Change" ? entryValue["entry"].handleValue : nil
            guard let entry, entry.typeName == typeName, let issueDetail = tagOrNothing(issue[2]) else { return undecided }
            var place = GesChangePath.entry
            var count = 0
            if issue[1].kind == .text {
                guard let parsed = GesChangePath.parseTemplate(issue[1].asText) else { return undecided }
                (place, count) = parsed
            } else if !issue[1].isNothing {
                return undecided
            }
            guard issue.count == 3 + count else { return undecided }
            var next = 3
            let filled = place.fill {
                let value = issue[next]
                next += 1
                guard let index = value.integerValue, value.unit == .none, index >= 1, index <= Int64(Int32.max) else { return nil }
                return Int(index)
            }
            guard filled, GesChangePlaces.map(operations, entry, place, issueDetail, &details, &named) else { return undecided }
        }
        return (.refused, detail ?? nil, GesChangePlaces.issues(details, named))
    }

    // A Tag's name or nil for Nothing, wrapped; nil for any other value.
    private static func tagOrNothing(_ value: GesValue) -> String?? {
        if value.isNothing { return .some(nil) }
        return value.kind == .tag ? .some(value.asText) : nil
    }

    // The handler's `request`: the changes of one type, in the key order of their handles. Their states read as a script reads a
    // committed state, with the computed fields of every schema they reach (specs/Language.md#change-requests).
    private func changeRequestValue(_ request: GesChangeRequest, _ typeName: String, _ changes: [(entry: GesHandle, current: GesValue, proposed: GesValue)]) -> GesValue {
        let computing = storage.store(typeName).flatMap { $0.hasComputed ? $0 : nil }
        let own = changes.filter { $0.entry.typeName == typeName }.sorted { $0.entry < $1.entry }
        let items = own.map { change in
            var current = change.current
            var proposed = change.proposed
            if let computing { (current, proposed) = storage.readStates(computing, change.entry, current, proposed) }
            let fields = GesValue.list(GesChangeChecker.changedFields(request, change.entry).map { .text($0) })
            return GesValue.record(typeName: "Change", fields: GesValueMap(canonicalKeys: Self.changeKeys, values: [current, .handle(change.entry), fields, proposed]))
        }
        return .record(
            typeName: "ChangeRequest",
            fields: GesValueMap(canonicalKeys: Self.requestKeys, values: [.integer(Int64(request.author)), .list(items), request.key ?? .nothing, .integer(request.transaction)])
        )
    }

    // The fields of `:Change` and `:ChangeRequest` in canonical order.
    private static let changeKeys = ["current", "entry", "fields", "proposed"]
    private static let requestKeys = ["author", "changes", "key", "transaction"]

    // Loads a native source's committed entry into its shadow the first time a compensation touches it, with the checks'
    // own rule (GesChangeChecker.shadow).
    func shadowForChange(_ store: GesInternalStore, _ key: GesHandle) throws -> Bool {
        let checker = changeChecker
        checker.bindings = handleResolvers
        checker.modelChecks = modelChecks
        defer { checker.bindings = [:] }
        return try checker.shadow(store, key)
    }

    // Logs the checked request as pending and asks the participant, which may decide now or later.
    private func propose(
        _ request: GesChangeRequest,
        _ sink: any GesChangeAnswerSink,
        _ participant: any GesChangeParticipant,
        _ staged: [(entry: GesHandle, current: GesValue, proposed: GesValue)]
    ) throws {
        let entries = staged.map { GesChangeEntry(entry: $0.entry, current: $0.current, proposed: $0.proposed, fields: GesChangeChecker.changedFields(request, $0.entry)) }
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
        guard var decision, let index = pendingChanges.firstIndex(where: { $0 === change }) else { return }
        pendingChanges.remove(at: index)
        // A decision whose issue names an operation the request does not have decides nothing.
        if !GesChangeIssue.fit(decision.issues, request.operations.count) { decision = .undecided }
        settleChange(change, decision.reason, decision.detail, 0, GesLoggedIssues.of(decision.issues, request.operations))
    }

    private static func saturatingAdd(_ left: Int64, _ right: Int64) -> Int64 { right > Int64.max - left ? Int64.max : left + right }

    private func settleChange(_ change: PendingChange, _ reason: GesTransactionReason, _ detail: String?, _ conflicts: Int = 0, _ issues: GesLoggedIssues? = nil) {
        storage.settle(change.id, reason, detail, conflicts: conflicts, issues: issues)
        let named = issues?.issues ?? []
        // The participant applies the request itself, so the owner keeps no before-images of it; the window starts now.
        if change.sink != nil, let proposed = change.request, keepsImages(proposed) {
            let now = elapsedMicroseconds
            let record = compensationImages.add(proposed.author, proposed.transaction, change.id, reason == .none ? .notCompensable : .notFound, [], now)
            if change.compensationAnswered { record.result = .notCompensable }
            for (repeated, _) in change.repeats { compensationImages.alias(repeated.author, repeated.transaction, change.id, now) }
        }
        if reason == .none { observer?.transactionCommitted(id: change.id, delta: 0) } else { observer?.transactionRejected(id: change.id, reason: reason) }
        change.sink?.changeAnswered(change.request!, answer: GesChangeAnswer(transactionId: change.id, reason: reason, detail: detail, conflicts: conflicts, issues: named))
        let repeats = change.repeats
        waitingRepeats -= repeats.count
        change.repeats.removeAll()
        for (request, sink) in repeats { sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: change.id, reason: reason, detail: detail, conflicts: conflicts, issues: named)) }
        fireTransactionWatchers(change.id, reason, conflicts)
    }

    // Answers a repeated keyed request with its first result, or holds it until the pending first request settles; a held
    // repeat keeps the place in the queue its submission took, so later submissions find the queue full.
    private func answerRepeat(_ request: GesChangeRequest, _ sink: any GesChangeAnswerSink, _ first: Int64) {
        if let kept = storage.keys.kept(first) {
            sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: first, reason: kept.reason, detail: kept.detail, conflicts: kept.conflicts, issues: kept.issues?.issues ?? []))
            return
        }
        if let change = pendingChanges.first(where: { $0.id == first }) {
            change.repeats.append((request, sink))
            waitingRepeats += 1
            return
        }
        // Unreachable: a pending owner key belongs to a proposed request.
        sink.changeAnswered(request, answer: GesChangeAnswer(transactionId: 0, reason: .unreachable, detail: nil))
    }

    // Answers the pending requests whose deadline passed with Unreachable.
    func expireChanges() throws {
        if !lateChanges.isEmpty { expireLateChanges() }
        if !hasPendingDeadline { return }
        let now = elapsedMicroseconds
        var index = 0
        while index < pendingChanges.count {
            let change = pendingChanges[index]
            if change.deadline > now {
                index += 1
                continue
            }
            pendingChanges.remove(at: index)
            // A routed request the owner may still apply is remembered for the compensation window.
            if let route = change.route, compensationImages.window > 0 { rememberLate(change, route, now) }
            try settleSent(change, .unreachable, nil)
        }
    }

    // Remembers a routed request the timeout settled, bounded like the owner's images: beyond the bound the oldest is
    // forgotten, and an awaited compensation of it fails as unreachable.
    private func rememberLate(_ change: PendingChange, _ route: any GesChangeRoute, _ now: Int64) {
        let bound = compensationImages.maxImages
        while bound > 0 && lateChanges.count >= bound {
            let oldest = lateChanges[0]
            removeLate(0)
            if oldest.compensating { observer?.compensationFailed(id: oldest.id, part: 0, reason: .unreachable) }
        }
        lateChanges.append(LateChange(change.id, route, change.typeName!, change.key, Self.saturatingAdd(now, compensationImages.window)))
    }

    // Forgets the late requests whose window passed, and reports the compensations the owner did not answer in time.
    private func expireLateChanges() {
        let now = elapsedMicroseconds
        var index = 0
        while index < lateChanges.count {
            let change = lateChanges[index]
            if change.deadline > now {
                index += 1
                continue
            }
            removeLate(index)
            if change.compensating { observer?.compensationFailed(id: change.id, part: 0, reason: .unreachable) }
        }
    }

    // A reset answers every queued and pending request with Unreachable.
    func abandonChanges() {
        if !changeWork.isEmpty {
            let items = changeWork
            changeWork.removeAll()
            for item in items {
                if let compensation = item.compensation {
                    item.compensationSink!.compensationAnswered(compensation, reason: .unreachable)
                } else {
                    item.sink!.changeAnswered(item.request!, answer: GesChangeAnswer(transactionId: 0, reason: .unreachable, detail: nil))
                }
            }
        }

        compensationImages.clear()
        if !lateChanges.isEmpty {
            let changes = lateChanges
            lateChanges.removeAll()
            compensationDeadlines = 0
            for change in changes where change.compensating { observer?.compensationFailed(id: change.id, part: 0, reason: .unreachable) }
        }

        if !pendingChanges.isEmpty {
            let changes = pendingChanges
            pendingChanges.removeAll()
            for change in changes { settleChange(change, .unreachable, nil) }
        }
    }
}
