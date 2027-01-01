// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

/// What a client knows of the lease on an entry (specs/Network.md#lease-views).
public enum GesLeaseViewState: Sendable, Equatable {
    /// The connection is not connected, or no accepted subscription covers the lease.
    case unknown

    /// This client holds the lease, taken through a view.
    case mine

    /// Somebody else holds the lease.
    case other

    /// The owner shows this client no lease.
    case free
}

/// Why a client no longer holds a lease (specs/Network.md#lease-views).
public enum GesLeaseLostReason: Sendable, Equatable {
    /// The lease ended and another one followed.
    case takenOver

    /// The lease ended and none followed: its idle time passed, or the owner released it or no longer shows it.
    case ended

    /// The session that held the lease is gone: the connection closed or began a new session.
    case session

    /// The owner answered a request of the holder that the client holds no lease.
    case refused
}

/// The lease on one entry as a client sees it, with the requests that take, keep and return it
/// (specs/Network.md#lease-views).
///
/// It needs a subscription to the lease or its whole store, which the application makes, and never takes a lease by itself. The
/// views of one entry on one connection share their state, since the session holds the lease, not the view. The view keeps its
/// connection alive, the connection does not keep the view: whoever wants its reports holds it. Like the connection it is serial
/// and not synchronized.
public final class GesLeaseView {
    private let connection: GesNetworkConnection
    private let record: GesNetworkLeaseRecord
    // The change the view reported last.
    var seen: Int

    /// The handle of the lease, which a subscription to this one entry names.
    public let lease: GesHandle

    /// Called after the state, the holder, the lost reason or the refusal changed: once the events of the connection are taken,
    /// when ``GesNetworkConnection/nextEvent()`` finds no further one, so a poll of an end reports at most one change.
    public var onChange: (() -> Void)?

    /// Creates a view, which sends nothing by itself.
    /// - Parameters:
    ///   - connection: The client's connection.
    ///   - leaseType: The lease type, whose store this side receives.
    ///   - entry: A handle of the entry that is leased, or of its lease, whatever its version and view.
    /// - Throws: `GesApiError.invalidArgument` when the type is no lease type, the network has no store of it that this side
    ///   receives, or the entry is of another type.
    public init(connection: GesNetworkConnection, leaseType: GesHandleType, entry: GesHandle) throws {
        guard leaseType.isLease, let root = leaseType.root?.name else { throw GesApiError.invalidArgument("@\(leaseType.name) is no lease type.") }
        let ofRoot = entry.typeName.utf8.elementsEqual(root.utf8)
        if entry.hasPart || !ofRoot && !entry.typeName.utf8.elementsEqual(leaseType.name.utf8) {
            throw GesApiError.invalidArgument("The entry is a handle of @\(entry.typeName), not of @\(root) or @\(leaseType.name).")
        }
        let identity = entry.withView(.nothing, "")
        lease = ofRoot ? try GesHandle(typeName: leaseType.name, keyedBy: identity) : identity
        self.connection = connection
        record = try connection.leaseViews.record(leaseType, lease)
        seen = record.changes
        record.views.append(GesNetworkLeaseRecord.Attached(view: self))
    }

    /// The state as of the last taken event. While a request to take or return the lease is unanswered, a connected view keeps
    /// the state it had.
    public var state: GesLeaseViewState { record.state }

    /// The record of the lease, also of one's own, as the store's view shows it; Nothing while the state is
    /// ``GesLeaseViewState/free`` or ``GesLeaseViewState/unknown``.
    public var holder: GesValue { record.entry?.value ?? .nothing }

    /// Why this client lost the lease it held, until it holds one again; nil when it never held one or returned it itself.
    public var lostReason: GesLeaseLostReason? { record.lost }

    /// Why the owner refused the last request to take the lease; `GesTransactionReason.none` when it did not.
    public var refusal: GesTransactionReason { record.refusal }

    /// The detail tag of ``refusal``, such as the one a policy gave, without `#`; nil without one.
    public var refusalDetail: String? { record.refusalDetail }

    /// Asks for the lease. The answer sets the state to ``GesLeaseViewState/mine`` or gives a ``refusal``. For the holder the
    /// request is an action that keeps the lease.
    /// - Parameter idleMicroseconds: A shorter idle time than the type's; nil for the type's.
    /// - Returns: Whether the request was sent: not without a subscription, a session or room in the send queue.
    /// - Throws: `GesApiError.invalidArgument` when the idle time is not positive.
    @discardableResult
    public func acquire(idleMicroseconds: Int64? = nil) throws -> Bool { try take(idleMicroseconds, false) }

    /// Asks for the lease of whoever holds it, which the owner's policy decides; otherwise like ``acquire(idleMicroseconds:)``.
    /// - Parameter idleMicroseconds: A shorter idle time than the type's; nil for the type's.
    /// - Returns: Whether the request was sent: not without a subscription, a session or room in the send queue.
    /// - Throws: `GesApiError.invalidArgument` when the idle time is not positive.
    @discardableResult
    public func takeOver(idleMicroseconds: Int64? = nil) throws -> Bool { try take(idleMicroseconds, true) }

    /// Tells the owner that the holder is active, which starts the idle time again. Call it at every action of the user: it
    /// sends only while the state is ``GesLeaseViewState/mine``, at most every 30 seconds and at most three times in an idle time
    /// that the client asked for.
    /// - Returns: Whether a request was sent.
    @discardableResult
    public func acted() -> Bool { connection.leaseViews.act(record) }

    /// Returns the lease and calls off a request to take it. Without a lease of this client it sends nothing. The state changes
    /// once the owner answered.
    /// - Returns: Whether a request was sent: not without a lease, a session or room in the send queue.
    @discardableResult
    public func release() -> Bool { connection.leaseViews.giveBack(record) }

    /// Ends the view: it reports no further change. It releases nothing, as letting go of the view does not either, so a lease of
    /// this client stays until its idle time passes or another view of the entry releases it. A second call does nothing.
    public func detach() { record.views.removeAll { $0.view == nil || $0.view === self } }

    private func take(_ idle: Int64?, _ overwrite: Bool) throws -> Bool {
        if let idle, idle <= 0 { throw GesApiError.invalidArgument("The idle time is positive.") }
        return connection.leaseViews.take(record, idle, overwrite)
    }
}

// What the lease views of one entry on a connection share. `mine` is the fact the taken events prove; `state`, `entry`, `lost` and
// `refusal` are what the views show, which follows once no event waits and no request to take or return the lease is open.
final class GesNetworkLeaseRecord {
    struct Attached { weak var view: GesLeaseView? }

    let lease: GesHandle
    // The key of the lease in its store.
    let key: String
    let store: Int
    var views: [Attached] = []
    var mine = false
    var lostFact: GesLeaseLostReason?
    var refusalFact = GesTransactionReason.none
    var detailFact: String?
    // The unanswered requests to take and to return the lease.
    var taking = 0
    var returning = 0
    // When the last action was sent, and the shortest time to the next.
    var actedAt: Int64 = 0
    var interval: Int64 = 0
    var state = GesLeaseViewState.unknown
    var entry: GesStoreEntry?
    var lost: GesLeaseLostReason?
    var refusal = GesTransactionReason.none
    var refusalDetail: String?
    // Counts the changes of what the views show.
    var changes = 0

    init(_ lease: GesHandle, _ store: Int) {
        self.lease = lease
        key = GesStore.entryId(lease)
        self.store = store
    }
}

// The lease views of a connection (specs/Network.md#lease-views): the connection passes each store event it yields, and settles
// them once none waits, so that the views never show a state between the events of one poll.
final class GesNetworkLeaseViews {
    // The transaction ids of the views' requests start here, beyond those of a host or an application.
    static let firstTransaction: Int64 = 1 << 62

    // The most often a view tells the owner that its holder is active.
    private static let actedInterval: Int64 = 30_000_000

    private enum Request { case take, act, giveBack }

    private unowned let connection: GesNetworkConnection
    private var records: [GesNetworkLeaseRecord] = []
    private var open: [Int64: (record: GesNetworkLeaseRecord, kind: Request)] = [:]
    private var transaction = firstTransaction
    private var settling = false

    init(_ connection: GesNetworkConnection) { self.connection = connection }

    func record(_ type: GesHandleType, _ lease: GesHandle) throws -> GesNetworkLeaseRecord {
        let store = try connection.storeIndex(type.name, false)
        if let record = records.first(where: { $0.lease == lease }) { return record }
        let record = GesNetworkLeaseRecord(lease, store)
        records.append(record)
        show(record)
        return record
    }

    func take(_ record: GesNetworkLeaseRecord, _ idle: Int64?, _ overwrite: Bool) -> Bool {
        let operand = idle.map { $0 % 1_000_000 == 0 ? GesValue.integer($0 / 1_000_000, unit: .second) : GesValue.float(Double($0) / 1_000_000, unit: .second) } ?? .nothing
        if !subscribed(record, false) || !send(record, .take, operand, overwrite) { return false }
        let interval = idle.map { min(Self.actedInterval, max(1, $0 / 3)) } ?? Self.actedInterval
        // A request of the holder only keeps its lease, with the idle time that has.
        record.interval = record.mine || record.taking > 0 ? min(record.interval, interval) : interval
        record.actedAt = connection.now
        record.taking += 1
        return true
    }

    func act(_ record: GesNetworkLeaseRecord) -> Bool {
        if record.state != .mine || !record.mine || record.returning > 0 || connection.state != .connected || connection.now - record.actedAt < record.interval
            || !send(record, .act, try! GesValue.tag("acted"), false)
        {
            return false
        }
        record.actedAt = connection.now
        return true
    }

    func giveBack(_ record: GesNetworkLeaseRecord) -> Bool {
        if record.taking == 0 && (!record.mine || record.returning > 0) || !send(record, .giveBack, .nothing, false) { return false }
        record.returning += 1
        return true
    }

    private func subscribed(_ record: GesNetworkLeaseRecord, _ accepted: Bool) -> Bool {
        GesNetworkConnection.subscribed(connection.storeLinks[record.store], record.lease, accepted)
    }

    private func send(_ record: GesNetworkLeaseRecord, _ kind: Request, _ operand: GesValue, _ overwrite: Bool) -> Bool {
        do {
            let operation = try GesChangeOperation(verb: kind == .giveBack ? .remove : .set, typeName: record.lease.typeName, entry: record.lease, path: nil, operand: operand)
            try connection.sendChangeRequest(transaction, nil, [operation], overwrite)
        } catch {
            // The connection has no session or its send queue no room.
            return false
        }
        open[transaction] = (record, kind)
        transaction += 1
        return true
    }

    func storeUpdated(_ store: Int, _ update: GesNetworkStoreUpdate) {
        for record in records where record.store == store {
            for removal in update.removed where record.mine && removal.handle == record.lease {
                record.mine = false
                // A lease that ends while its return is under way is not lost.
                if record.returning == 0 { record.lostFact = removal.reason == .reset ? .session : .ended }
            }
            if record.lostFact == .ended && update.added.contains(record.lease) { record.lostFact = .takenOver }
            // Without a subscription the cache may drop the entry, after which nothing tells whether a lease is the same one.
            if record.mine && update.evicted.contains(where: { $0.handle == record.lease }) { record.mine = false }
            // A lease never changes, so another one took its place while nobody told this client.
            if record.mine && update.changed.contains(record.lease) {
                record.mine = false
                record.lostFact = .takenOver
            }
        }
    }

    func changeAnswered(_ transaction: Int64, _ reason: GesTransactionReason, _ detail: String) {
        guard let (record, kind) = open.removeValue(forKey: transaction) else { return }
        if kind == .giveBack {
            record.returning -= 1
            record.mine = false
            return
        }
        if record.mine && (reason == .leased || reason == .indexOutOfBounds) {
            record.mine = false
            record.lostFact = .refused
        }
        if kind == .act { return }
        record.taking -= 1
        record.refusalFact = reason
        record.detailFact = detail.isEmpty ? nil : detail
        if reason != .none { return }
        record.mine = true
        record.lostFact = nil
    }

    // No event waits: the cache is at the state of the last taken event, so the views show it.
    func settle() {
        if settling { return }
        settling = true
        defer { settling = false }
        if connection.state == .closed { close() }
        records.removeAll { record in !record.mine && record.taking + record.returning == 0 && !record.views.contains { $0.view != nil } }
        var position = 0
        while position < records.count {
            let record = records[position]
            position += 1
            show(record)
            let changed = { (attached: GesNetworkLeaseRecord.Attached) in attached.view.map { $0.seen != record.changes } ?? false }
            if !record.views.contains(where: changed) { continue }
            for view in record.views.compactMap(\.view) where view.seen != record.changes && record.views.contains(where: { $0.view === view }) {
                view.seen = record.changes
                view.onChange?()
            }
        }
    }

    // A closed connection answers nothing and holds no lease.
    private func close() {
        open.removeAll()
        for record in records {
            if record.taking > 0 { (record.refusalFact, record.detailFact) = (.unreachable, nil) }
            if record.mine && record.returning == 0 { record.lostFact = .session }
            record.mine = false
            record.taking = 0
            record.returning = 0
        }
    }

    private func show(_ record: GesNetworkLeaseRecord) {
        let known = connection.state == .connected && subscribed(record, true)
        if known && record.taking + record.returning > 0 { return }
        let entry = known ? connection.storeLinks[record.store].cache[record.key] : nil
        let state: GesLeaseViewState = !known ? .unknown : record.mine ? .mine : entry == nil ? .free : .other
        if state == record.state && entry?.entryHash == record.entry?.entryHash && record.lost == record.lostFact && record.refusal == record.refusalFact
            && record.refusalDetail == record.detailFact
        {
            return
        }
        record.state = state
        record.entry = entry
        record.lost = record.lostFact
        record.refusal = record.refusalFact
        record.refusalDetail = record.detailFact
        record.changes += 1
    }
}

extension GesNetworkConnection {
    var leaseViews: GesNetworkLeaseViews {
        if let views = leaseViewsStorage { return views }
        let views = GesNetworkLeaseViews(self)
        leaseViewsStorage = views
        return views
    }
}
