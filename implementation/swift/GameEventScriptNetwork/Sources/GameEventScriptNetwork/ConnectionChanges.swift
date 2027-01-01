// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// Change requests across a connection (specs/Network.md#change-requests): the receiver of a store sends the operations of
// a host's block to the owner, whose host decides them; the owner sends the answer back.
extension GesNetworkConnection {
    private typealias Link = GesNetworkStoreLink

    // The entry forms of an operation on the wire.
    private static let noEntry: UInt8 = 0
    private static let storeEntry: UInt8 = 1
    private static let rootEntry: UInt8 = 2
    // The flags of a request and the base forms of an operation on the wire.
    private static let overwriteFlag: UInt8 = 1
    private static let keyFlag: UInt8 = 2
    // The kinds of a request's key on the wire.
    private static let textKey: UInt8 = 0
    private static let numberKey: UInt8 = 1
    private static let noBase: UInt8 = 0
    private static let absentBase: UInt8 = 1
    private static let bytesBase: UInt8 = 2
    private static let hashBase: UInt8 = 3

    // The verbs in wire order.
    private static let verbs: [GesChangeVerb] = [.set, .add, .subtract, .scale, .raise, .lower, .append, .removeFirst, .remove, .removeAll]

    /// The route a writer host registers with `GesHostBuilder.withChangeRoute(_:route:)` for each type whose store this
    /// side receives: it sends the operations of a block to the owner as one change request. Its send throws, which rejects
    /// the block with `GesTransactionReason.unreachable`, when the connection is not connected, an operation names a type
    /// without a store this side receives, or the request does not fit the send queue or a store frame. The owner's answer
    /// arrives as a `GesNetworkEventKind.changeAnswered` event.
    public var changeRoute: any GesChangeRoute { changeEnd }

    /// The sink an owner host passes to `GameEventScriptHost.submitChangeRequest(_:sink:)` with the request of a
    /// `GesNetworkEventKind.changeRequested` event; it sends the answer as `answerChange(_:reason:detail:)` does.
    public var changeAnswers: any GesChangeAnswerSink { changeEnd }

    /// The sink an owner host passes to `GameEventScriptHost.compensateChangeRequest(_:sink:)` with the request of a
    /// `GesNetworkEventKind.compensationRequested` event; it sends the answer to the other side, which reports it as a
    /// `GesNetworkEventKind.compensationAnswered` event. An answer the send queue cannot take closes the connection with
    /// `network.queueFull`; on a connection that is no longer connected it is dropped.
    public var compensationAnswers: any GesCompensationSink { changeEnd }

    var changeEnd: ChangeEnd {
        if let end = changeEndStorage { return end }
        let end = ChangeEnd(self)
        changeEndStorage = end
        return end
    }

    /// Sends the answer to a change request this side received to the other side, which reports it as a
    /// `GesNetworkEventKind.changeAnswered` event. An answer waits in the send queue regardless of its byte limit. Never
    /// throws for the connection's state.
    /// - Parameters:
    ///   - request: The request of a `GesNetworkEventKind.changeRequested` event.
    ///   - reason: `GesTransactionReason.none` when applied, otherwise the reason of the rejection.
    ///   - detail: The detail tag name of a rejection, without `#`, or nil.
    ///   - conflicts: The number of conflicts the owner parked the request with; only with `GesTransactionReason.conflict`.
    ///   - issues: The issues of a rejection, each naming an operation of the request, in strictly ascending operation order
    ///     (specs/HostRuntime.md#answer-issues).
    /// - Returns: The send status.
    /// - Throws: `GesApiError.invalidArgument` when the request's first operation names a type without a store this side
    ///   owns, the detail is no tag name or comes with an application, the conflicts are negative or come without
    ///   `GesTransactionReason.conflict`, or the issues come with an application, are not in strictly ascending operation
    ///   order or name an operation the request does not have.
    public func answerChange(
        _ request: GesChangeRequest,
        reason: GesTransactionReason,
        detail: String? = nil,
        conflicts: Int = 0,
        issues: [GesChangeIssue] = []
    ) throws -> GesNetworkSendStatus {
        let index = try storeIndex(request.operations[0].typeName, true, request.operations[0].projection)
        if let detail, reason == .none || !Self.isDetail(detail) { throw GesApiError.invalidArgument("'\(detail)' is no detail of this answer.") }
        if conflicts < 0 || (conflicts > 0 && reason != .conflict) { throw GesApiError.invalidArgument("Only a #conflict answer parks conflicts.") }
        try Self.checkIssues(issues, reason, request.operations.count)
        if !live { return .notConnected }
        return sendChangeAnswer(index, request.transaction, reason, detail, conflicts, issues)
    }

    // The issues of an answer: only with a rejection, strictly ascending, each naming an operation of the request.
    private static func checkIssues(_ issues: [GesChangeIssue], _ reason: GesTransactionReason, _ operations: Int) throws {
        if issues.isEmpty { return }
        if reason == .none { throw GesApiError.invalidArgument("An applied answer has no issues.") }
        for index in issues.indices {
            let operation = issues[index].operation
            if operation >= operations || (index > 0 && operation <= issues[index - 1].operation) {
                throw GesApiError.invalidArgument("Issues name operations of the request in strictly ascending order.")
            }
        }
    }

    // Queues an answer on a store's channel, regardless of the byte limit: after the parked conflicts the issue count and per
    // issue the operation index and the detail tag, empty for none.
    func sendChangeAnswer(
        _ index: Int,
        _ transaction: Int64,
        _ reason: GesTransactionReason,
        _ detail: String?,
        _ conflicts: Int,
        _ issues: [GesChangeIssue] = []
    ) -> GesNetworkSendStatus {
        storeFrame.clear()
        storeFrame.writeByte(Link.changeAnswer)
        storeFrame.writeVarint(UInt64(transaction))
        storeFrame.writeText(reason == .none ? "" : reason.tagName)
        storeFrame.writeText(detail ?? "")
        storeFrame.writeVarint(UInt64(conflicts))
        storeFrame.writeVarint(UInt64(issues.count))
        for issue in issues {
            storeFrame.writeVarint(UInt64(issue.operation))
            storeFrame.writeText(issue.detail ?? "")
        }
        if !hasStoreRoom(storeFrame.length, false) { return .queueFull }
        enqueueStoreFrame(index)
        return .queued
    }

    // Owner: queues a compensation answer on a store's channel, regardless of the byte limit; the reason's tag, empty when
    // the owner compensated the request.
    func sendCompensationAnswer(_ index: Int, _ transaction: Int64, _ reason: GesTransactionReason) -> GesNetworkSendStatus {
        storeFrame.clear()
        storeFrame.writeByte(Link.compensationAnswer)
        storeFrame.writeVarint(UInt64(transaction))
        storeFrame.writeText(reason == .none ? "" : reason.tagName)
        if !hasStoreRoom(storeFrame.length, false) { return .queueFull }
        enqueueStoreFrame(index)
        return .queued
    }

    // Writer: queues the compensation of a request on the channel of the store its first operation named; sent once.
    func sendCompensation(_ transactionId: Int64, _ typeName: String) throws {
        if transactionId < 1 { throw GesApiError.invalidArgument("A compensation names a transaction id.") }
        if !live { throw GesApiError.invalidOperation("The connection is not connected.") }
        // Among several views the first that accepts changes: the owner knows the request by its author and id.
        let index: Int
        if let store = network.views(typeName).first(where: \.acceptsChanges), !storeLinks[store.index].owner {
            index = store.index
        } else {
            index = try storeIndex(typeName, false)
        }
        storeFrame.clear()
        storeFrame.writeByte(Link.compensate)
        storeFrame.writeVarint(UInt64(transactionId))
        if !hasStoreRoom(storeFrame.length, true) { throw GesApiError.invalidOperation("The send queue is full.") }
        enqueueStoreFrame(index)
    }

    // Writer: queues the operations of a block as one change request on the channel of its first operation's store.
    func sendChangeRequest(_ transactionId: Int64, _ key: GesValue?, _ operations: [GesChangeOperation], _ overwrite: Bool) throws {
        if operations.isEmpty || transactionId < 1 { throw GesApiError.invalidArgument("A change request has a transaction id and at least one operation.") }
        if !live { throw GesApiError.invalidOperation("The connection is not connected.") }
        storeFrame.clear()
        storeFrame.writeByte(Link.changeRequest)
        storeFrame.writeVarint(UInt64(transactionId))
        let keyed = key.map { !$0.isNothing } ?? false
        storeFrame.writeByte((overwrite ? Self.overwriteFlag : 0) | (keyed ? Self.keyFlag : 0))
        if keyed { try writeKey(key!) }
        storeFrame.writeVarint(UInt64(operations.count))
        var first = -1
        for operation in operations {
            let index = try storeIndex(operation.typeName, false, operation.projection)
            if first < 0 { first = index }
            storeFrame.writeVarint(UInt64(index))
            storeFrame.writeByte(UInt8(Self.verbs.firstIndex(of: operation.verb)!))
            if let entry = operation.entry {
                storeFrame.writeByte(entry.typeName.utf8.elementsEqual(operation.typeName.utf8) ? Self.storeEntry : Self.rootEntry)
                GesEntryDelta.writeIdentity(storeFrame, entry)
            } else {
                storeFrame.writeByte(Self.noEntry)
            }
            storeFrame.writeText(operation.path ?? "")
            storeFrame.writeText(try operation.operand.json())
            writeBase(operation.base)
        }
        if storeFrame.length > storeLinks[first].frameLimit { throw GesApiError.invalidOperation("The change request does not fit a store frame.") }
        if !hasStoreRoom(storeFrame.length, true) { throw GesApiError.invalidOperation("The send queue is full.") }
        enqueueStoreFrame(first)
        openChanges.append((store: first, transaction: transactionId))
    }

    // Receiver: forgets an answered change request.
    private func forgetOpenChange(_ transaction: Int64) {
        if let position = openChanges.firstIndex(where: { $0.transaction == transaction }) { openChanges.remove(at: position) }
    }

    // The base of an operation: a form byte, then up to 8 bytes with their count or the 8-byte hash in Little Endian.
    private func writeBase(_ base: GesChangeBase?) {
        guard let base else {
            storeFrame.writeByte(Self.noBase)
            return
        }
        switch base.kind {
        case .absent:
            storeFrame.writeByte(Self.absentBase)
        case .bytes:
            storeFrame.writeByte(Self.bytesBase)
            storeFrame.writeVarint(UInt64(base.bytes.count))
            storeFrame.writeBytes(base.bytes)
        case .hash:
            storeFrame.writeByte(Self.hashBase)
            storeFrame.writeBytes((0..<8).map { UInt8(truncatingIfNeeded: base.hash >> (8 * UInt64($0))) })
        }
    }

    private static func readBase(_ cursor: inout GesWireCursor) throws -> GesChangeBase? {
        switch try cursor.readByte() {
        case noBase:
            return nil
        case absentBase:
            return .absent
        case bytesBase:
            return try GesChangeBase(bytes: try cursor.readBytes(try cursor.readCount(Int64(GesChangeBase.maxBytes))))
        case hashBase:
            return GesChangeBase(hash: try cursor.readBytes(8).enumerated().reduce(0) { $0 | UInt64($1.element) << (8 * UInt64($1.offset)) })
        default:
            throw GesWireError(code: GesWireError.typeMismatch, path: "base")
        }
    }

    // Handles a change request or a compensation at the owner, or an answer to one at the receiver. False when it closed the
    // connection.
    func receiveChangeFrame(_ index: Int, _ link: GesNetworkStoreLink, _ message: [UInt8]) -> Bool {
        let kind = message[0]
        let request = kind == Link.changeRequest || kind == Link.compensate
        if request != link.owner { return fail(GesNetworkCodes.malformed) }
        do {
            switch kind {
            case Link.changeRequest: return try receiveChangeRequest(index, message)
            case Link.changeAnswer: return try receiveChangeAnswer(index, message)
            case Link.compensate: return try receiveCompensation(index, message)
            default: return try receiveCompensationAnswer(index, message)
            }
        } catch let error as GesWireError {
            return fail(GesNetworkCodes.malformed, error.detail.isEmpty ? "\(error.code) at '\(error.path)'" : "\(error.code) at '\(error.path)': \(error.detail)")
        } catch {
            // Operations that are well formed on the wire but do not form a request close the connection as well.
            return fail(GesNetworkCodes.malformed)
        }
    }

    // The key of a request: a kind byte, then the length and the UTF-8 bytes of a Text or the 8 Little Endian bytes of an Int64.
    private func writeKey(_ key: GesValue) throws {
        if let text = key.textValue, key.valueKind == .text, (1...128).contains(text.utf8.count) {
            storeFrame.writeByte(Self.textKey)
            storeFrame.writeText(text)
            return
        }
        guard let number = key.integerValue, key.unit == .none else { throw GesApiError.invalidArgument("The key is no idempotency key.") }
        storeFrame.writeByte(Self.numberKey)
        storeFrame.writeVarint(8)
        storeFrame.writeBytes((0..<8).map { UInt8(truncatingIfNeeded: UInt64(bitPattern: number) >> (8 * UInt64($0))) })
    }

    private static func readKey(_ cursor: inout GesWireCursor) throws(GesWireError) -> GesValue {
        switch try cursor.readByte() {
        case textKey:
            let text = try cursor.readText(128)
            if text.isEmpty { throw GesWireError(code: GesWireError.typeMismatch, path: "key") }
            return .text(text)
        case numberKey:
            if try cursor.readVarint() != 8 { throw GesWireError(code: GesWireError.typeMismatch, path: "key") }
            let bytes = try cursor.readBytes(8)
            var bits: UInt64 = 0
            for (shift, byte) in bytes.enumerated() { bits |= UInt64(byte) << (8 * UInt64(shift)) }
            return .integer(Int64(bitPattern: bits))
        default:
            throw GesWireError(code: GesWireError.typeMismatch, path: "key")
        }
    }

    // Owner: reads a request. One with an operation the other side has no right to is answered #noRight, one on an unowned
    // store #notOwned and one against another session's lease #leased at once, and one for a lease is decided; otherwise the
    // host decides it.
    private func receiveChangeRequest(_ index: Int, _ message: [UInt8]) throws -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        guard let transaction = Int64(exactly: try cursor.readVarint()) else { return fail(GesNetworkCodes.malformed) }
        let flags = try cursor.readByte()
        if flags & ~(Self.overwriteFlag | Self.keyFlag) != 0 { return fail(GesNetworkCodes.malformed) }
        let key = flags & Self.keyFlag != 0 ? try Self.readKey(&cursor) : nil
        let count = try cursor.readCount(Int64(message.count))
        if count == 0 { return fail(GesNetworkCodes.malformed) }
        var operations: [GesChangeOperation] = []
        operations.reserveCapacity(count)
        // The store each operation names.
        var stores: [Int] = []
        stores.reserveCapacity(count)
        for position in 0..<count {
            guard let store = Int(exactly: try cursor.readVarint()), store < storeLinks.count, storeLinks[store].owner, position > 0 || store == index else {
                return fail(GesNetworkCodes.malformed)
            }
            let link = storeLinks[store]
            let verb = try cursor.readByte()
            if Int(verb) >= Self.verbs.count { return fail(GesNetworkCodes.malformed) }
            let entry: GesHandle?
            switch try cursor.readByte() {
            case Self.noEntry:
                entry = nil
            case Self.storeEntry:
                entry = try GesEntryDelta.readIdentity(&cursor, link.type)
            case Self.rootEntry where Self.verbs[Int(verb)] == .removeAll && link.type.root != nil:
                entry = try GesEntryDelta.readIdentity(&cursor, link.type.root!)
            default:
                return fail(GesNetworkCodes.malformed)
            }
            let path = try cursor.readText(Int64(link.frameLimit))
            let operand = try GesValue(json: try cursor.readText(Int64(link.frameLimit)))
            let base = try Self.readBase(&cursor)
            let operation = try GesChangeOperation(
                verb: Self.verbs[Int(verb)],
                typeName: link.type.name,
                entry: entry,
                path: path.isEmpty ? nil : path,
                operand: operand,
                base: base,
                projection: link.projection?.name ?? ""
            )
            // Everything behind this point sees the trimmed operand; the base stays, as the owner's value does.
            operations.append(trimsChanges ? GesChangeCheck.trimmed(link.type, operation) : operation)
            stores.append(store)
        }
        if !cursor.atEnd || transaction < 1 { return fail(GesNetworkCodes.malformed) }
        let first = storeLinks[index]
        let owned = stores.allSatisfy(hasSource)
        guard var refused = try checkRights(operations, stores, owned) else { return false }
        if refused.isEmpty && !owned { return answered(sendChangeAnswer(index, transaction, .notOwned, nil, 0)) }
        let overwrite = flags & Self.overwriteFlag != 0
        var received: GesChangeRequest?
        if !leases.isEmpty && refused.isEmpty {
            // The order of specs/Network.md#lease-checks: rights, source, lease, application. A request for a lease is decided here.
            if let store = stores.first(where: { storeLinks[$0].leases != nil }) {
                return try decideLease(index, store, transaction, operations, overwrite, key)
            }
            received = try GesChangeRequest(author: first.party, transaction: transaction, operations: operations, overwrite: overwrite, key: key)
            refused = checkLeases(received!)
            received!.refusedReason = .leased
            // The check may have ended leases whose end closed this connection.
            if !live { return false }
        }
        // A repeat of a key the owner's host knows only fetches the first answer; the host checks the key once more.
        if !refused.isEmpty && !(owned && first.host?.knowsKey(first.party, key) == true) {
            return answered(sendChangeAnswer(index, transaction, received?.refusedReason ?? .noRight, nil, 0, refused))
        }
        var request = try received ?? GesChangeRequest(author: first.party, transaction: transaction, operations: operations, overwrite: overwrite, key: key)
        if !refused.isEmpty { request.refused = refused }
        if !leases.isEmpty { request = withSessions(request) }
        return reserveEvent(.changeRequested, index, 0, .none, "", "", false, -1, 0, 0, request) != nil || fail(GesNetworkCodes.queueFull)
    }

    // Owner: the rights of the other side to the operations of a received request (specs/Network.md#rights-to-change), each
    // against the one view its store is. An issue names each operation without a right, none of them why. `owned` tells whether
    // every store has a resolver; otherwise only stores that accept no changes refuse. Nil when it closed the connection.
    private func checkRights(_ operations: [GesChangeOperation], _ stores: [Int], _ owned: Bool) throws -> [GesChangeIssue]? {
        var rights = stores.map { storeLinks[$0].store.acceptsChanges }
        if owned {
            for first in stores.indices where rights[first] && stores.firstIndex(of: stores[first]) == first {
                let link = storeLinks[stores[first]]
                let served = serving(link) {
                    if let lease = link.leases { return try checkLeaseRights(link, lease, operations, stores, stores[first], &rights) }
                    try checkRights(link, link.binding!, operations, stores, stores[first], &rights)
                    return true
                }
                if !served { return nil }
            }
        }
        return try rights.indices.filter { !rights[$0] }.map { try GesChangeIssue(operation: $0, detail: GesTransactionReason.noRight.tagName) }
    }

    // Owner: grants the operations on one store that accepts changes. Through a projection an operation changes a place the view shows, in
    // an entry that exists. The entry must be visible through the view and pass the rule for changes; a missing entry is the
    // host's to judge, but one the request creates must pass the rules as the request leaves it.
    private func checkRights(
        _ link: GesNetworkStoreLink,
        _ binding: GesHandleBinding,
        _ operations: [GesChangeOperation],
        _ stores: [Int],
        _ index: Int,
        _ rights: inout [Bool]
    ) throws {
        var identities: [GesHandle] = []
        var named: Set<GesHandle> = []
        // The right to each entry; none yet for a missing one.
        var entries: [GesHandle: Bool] = [:]

        func add(_ identity: GesHandle) {
            if named.insert(identity).inserted { identities.append(identity) }
        }

        var listed: [GesHandle]?
        var asked = false
        for position in stores.indices where stores[position] == index {
            let operation = operations[position]
            if link.projection != nil && !link.store.shows(operation) {
                rights[position] = false
                continue
            }
            if operation.verb != .removeAll {
                add(operation.entry!)
                continue
            }
            // Removing all entries needs the right to each, so a resolver that lists none gives no right to them.
            if !asked {
                listed = try listHandles(binding)
                asked = true
            }
            guard let listed else {
                rights[position] = false
                continue
            }
            for handle in listed {
                if handle.typeName != link.type.name { throw GesHandleStates.invalidHandles(link.type, "a handle of another type") }
                if operation.entry.map({ GesHandle.keyEquals($0.id, handle.id) }) ?? true { add(handle.withView(.nothing, "")) }
            }
        }

        try resolveStates(link, binding, identities, withoutHeld: true)
        for (position, identity) in identities.enumerated() {
            let answered = storeStates[position]
            if !answered.state.isNothing {
                entries[identity] = try !link.store.hasChangeRule || shown(link, identity, answered, changing: true)
            } else if answered.notVisible {
                entries[identity] = false
            }
        }

        for position in stores.indices where stores[position] == index && rights[position] {
            let operation = operations[position]
            if operation.verb == .removeAll {
                for (entry, right) in entries where !right && (operation.entry.map { GesHandle.keyEquals($0.id, entry.id) } ?? true) {
                    rights[position] = false
                }
                continue
            }
            let entry = operation.entry!
            let right = try entries[entry] ?? (link.projection == nil && mayCreate(link, operations, entry))
            entries[entry] = right
            rights[position] = right
        }
    }

    // Owner: whether the state the request gives an entry that is missing passes the rules of the full view.
    private func mayCreate(_ link: GesNetworkStoreLink, _ operations: [GesChangeOperation], _ entry: GesHandle) throws -> Bool {
        if !link.store.hasVisibilityRule && !link.store.hasChangeRule { return true }
        let created = try GesChangeCheck.created(link.type, operations.filter { $0.entry == entry })
        if created.isNothing { return true }
        return GesSchemaValues.shows(link.store, state: created, handle: entry, party: partyMap, scope: ruleScope)
            && GesSchemaValues.changes(link.store, state: created, handle: entry, party: partyMap, scope: ruleScope)
    }

    func answered(_ status: GesNetworkSendStatus) -> Bool { status == .queued || fail(GesNetworkCodes.queueFull) }

    // Receiver: reads an answer and reports it. It keeps no request, so it checks the issues' order, not their operations.
    private func receiveChangeAnswer(_ index: Int, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let transaction = Int64(exactly: try cursor.readVarint()) ?? 0
        let tag = try cursor.readText(Int64(Link.maxModuleBytes))
        let detail = try cursor.readText(Int64(Link.maxModuleBytes))
        let conflicts = try cursor.readVarint()
        let count = try cursor.readCount(Int64(message.count))
        var reason = GesTransactionReason.none
        if !tag.isEmpty {
            guard let found = Self.reason(tag), found.answersChange else { return fail(GesNetworkCodes.malformed) }
            reason = found
        }
        if count > 0 && reason == .none { return fail(GesNetworkCodes.malformed) }
        var issues: [GesChangeIssue] = []
        issues.reserveCapacity(count)
        for _ in 0..<count {
            let operation = try cursor.readVarint()
            let text = try cursor.readText(Int64(Link.maxModuleBytes))
            if operation > UInt64(Int32.max) || (issues.last.map { Int(operation) <= $0.operation } ?? false) || (!text.isEmpty && !Self.isDetail(text)) {
                return fail(GesNetworkCodes.malformed)
            }
            guard let issue = try? GesChangeIssue(operation: Int(operation), detail: text.isEmpty ? nil : text) else { return fail(GesNetworkCodes.malformed) }
            issues.append(issue)
        }
        if !cursor.atEnd || transaction < 1 || conflicts > UInt64(Int32.max) { return fail(GesNetworkCodes.malformed) }
        if !detail.isEmpty && (reason == .none || !Self.isDetail(detail)) { return fail(GesNetworkCodes.malformed) }
        if conflicts > 0 && reason != .conflict { return fail(GesNetworkCodes.malformed) }
        forgetOpenChange(transaction)
        // An answer event carries its conflicts in the transfer id slot, which it does not use otherwise.
        return reserveEvent(.changeAnswered, index, 0, .none, "", detail, false, Int(conflicts), transaction, Int64(reason.rawValue), issues: issues) != nil
            || fail(GesNetworkCodes.queueFull)
    }

    // Owner: reads a compensation. A store that does not accept changes, one this side does not bind, or one of leases keeps no
    // request, so it answers #notFound at once; otherwise the host compensates it.
    private func receiveCompensation(_ index: Int, _ message: [UInt8]) throws -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        guard let transaction = Int64(exactly: try cursor.readVarint()) else { return fail(GesNetworkCodes.malformed) }
        if !cursor.atEnd || transaction < 1 { return fail(GesNetworkCodes.malformed) }
        let link = storeLinks[index]
        if !link.store.acceptsChanges || link.binding == nil || link.leases != nil { return answered(sendCompensationAnswer(index, transaction, .notFound)) }
        let received = try GesCompensationRequest(author: link.party, transaction: transaction, typeName: link.type.name, projection: link.projection?.name ?? "")
        return reserveEvent(.compensationRequested, index, 0, .none, "", "", false, -1, 0, 0, nil, received) != nil || fail(GesNetworkCodes.queueFull)
    }

    // Receiver: reads a compensation answer and reports it.
    private func receiveCompensationAnswer(_ index: Int, _ message: [UInt8]) throws(GesWireError) -> Bool {
        var cursor = GesWireCursor(Array(message[1...]))
        let transaction = Int64(exactly: try cursor.readVarint()) ?? 0
        let tag = try cursor.readText(Int64(Link.maxModuleBytes))
        if !cursor.atEnd || transaction < 1 { return fail(GesNetworkCodes.malformed) }
        var reason = GesTransactionReason.none
        if !tag.isEmpty {
            guard let found = Self.reason(tag), Self.isCompensationReason(found) else { return fail(GesNetworkCodes.malformed) }
            reason = found
        }
        return reserveEvent(.compensationAnswered, index, 0, .none, "", "", false, 0, transaction, Int64(reason.rawValue)) != nil || fail(GesNetworkCodes.queueFull)
    }

    // The reasons an owner answers a compensation with.
    static func isCompensationReason(_ reason: GesTransactionReason) -> Bool {
        switch reason {
        case .none, .conflict, .expired, .notFound, .notCompensable, .ownerLimit, .unreachable: true
        default: false
        }
    }

    // The reason of a rejection or compensation tag, such as noRight or expired.
    private static func reason(_ tag: String) -> GesTransactionReason? { GesTransactionReason.allCases.first(where: { $0 != .none && $0.tagName == tag }) }

    // Whether a text is a tag name a rejection may carry as its detail.
    private static func isDetail(_ detail: String) -> Bool { (try? GesChangeDecision.reject(.refused, detail: detail)) != nil }
}

// The route and the answer sink of a connection; it holds the connection unowned, since the connection keeps it.
extension GesNetworkConnection {
    final class ChangeEnd: GesChangeRoute, GesChangeAnswerSink, GesCompensationSink, GesStoreListener {
        private unowned let connection: GesNetworkConnection

        init(_ connection: GesNetworkConnection) { self.connection = connection }

        func send(_ transactionId: Int64, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool) throws {
            try connection.sendChangeRequest(transactionId, key, operations, overwrite)
        }

        func compensate(_ transactionId: Int64, typeName: String) throws { try connection.sendCompensation(transactionId, typeName) }

        func subscribe(_ target: GesSubscriptionTarget) throws -> Bool { connection.sendSubscribe(target) }

        func canSubscribe(_ target: GesSubscriptionTarget) throws -> Bool { connection.canSubscribe(target) }

        func unsubscribe(_ target: GesSubscriptionTarget) throws { connection.sendUnsubscribe(target) }

        func subscribesStore(_ typeName: String, projection: String) throws -> Bool { connection.subscribesStore(typeName, projection) }

        func hasViews(_ typeName: String) throws -> Bool { connection.network.views(typeName).count > 1 }

        func readView(_ typeName: String, projection: String) throws -> String? {
            connection.network.readStore(typeName, projection).map { $0.projection?.name ?? "" }
        }

        func storeChanged(_ typeName: String, created: [GesHandle], changed: [GesHandle], removed: [GesHandle]) throws {
            connection.pushChanges(typeName, created, changed, removed)
        }

        func compensationAnswered(_ request: GesCompensationRequest, reason: GesTransactionReason) {
            // A reason that answers no compensation is a programming error of the embedding, which the C# port rejects with an
            // ArgumentException. The non-throwing sink stops a Debug build on it and drops it in Release, where the writer
            // reports the compensation unreachable after its timeout.
            guard GesNetworkConnection.isCompensationReason(reason) else {
                assertionFailure("The reason \(reason) answers no compensation.")
                return
            }
            // As a change answer: one the queue cannot take would leave the writer waiting, so it closes the connection.
            guard connection.live, let store = connection.findView(request.typeName, request.projection), connection.storeLinks[store.index].owner else { return }
            if connection.sendCompensationAnswer(store.index, request.transaction, reason) != .queued { _ = connection.fail(GesNetworkCodes.queueFull) }
        }

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) {
            guard connection.live, let store = connection.findView(request.operations[0].typeName, request.operations[0].projection), connection.storeLinks[store.index].owner else { return }
            // An answer the queue cannot take would leave the writer waiting, so it closes the connection as an automatic one does.
            if connection.sendChangeAnswer(store.index, request.transaction, answer.reason, answer.detail, answer.conflicts, answer.issues) != .queued { _ = connection.fail(GesNetworkCodes.queueFull) }
        }
    }
}
