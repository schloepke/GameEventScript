// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The leases on the entries of one handle type, kept for their owner in memory (specs/HostRuntime.md#leases): who holds one,
/// when it ends and the records readers see. It needs neither a script host nor a network and changes nothing by itself: it
/// enforces a lease only where its owner asks ``check(_:session:)`` or ``mayChange(_:session:)``.
///
/// An *entry* is named by a handle of the leased type, by one of a type attached to it, which the lease of its root covers, or
/// by one of the lease type itself; a handle of any other type names an entry without a lease. Every member ends the leases
/// whose deadline is reached before it does anything else. The object is not thread-safe: one caller at a time, as for a host.
/// The policy and the listeners may call it back, except for ``request(_:session:partyValues:)``.
public final class GesLeases {
    private static let refused = GesChangeDecision.answer(.refused, nil, named: false)
    private static let leased = GesChangeDecision.answer(.leased, nil, named: true)
    private static let missing = GesChangeDecision.answer(.indexOutOfBounds, nil, named: true)
    private static let ownerLimit = GesChangeDecision.answer(.ownerLimit, nil, named: false)

    /// The lease type; its root is the leased type.
    public let type: GesHandleType
    private let root: GesHandleType
    private let clock: any GesClock
    private let policy: any GesLeasePolicy
    private let maxPerSession: Int

    // The leased type and the types attached to it, whose entries a lease covers.
    private let covered: Set<String>
    private var sessions: [Int64: Session] = [:]
    private var byEntry: [EntryKey: Lease] = [:]

    // The leases in the order they began.
    private var leases: [Lease] = []

    // The changes not yet reported to every listener, in order; a listener that ends leases adds to them.
    private var changes: [(created: [GesHandle], removed: [GesHandle])] = []
    private var listeners: [any GesStoreListener] = []

    // The lease a request is about to begin, which a callback may call off before it does.
    private var beginning: Lease?
    private var lastSession: Int64 = 0
    private var deciding = false
    private var reporting = false

    /// Creates the leases of one lease type, without any session.
    ///
    /// - Parameters:
    ///   - type: The lease type, declared `leases @Root` (specs/Schemas.md#leases).
    ///   - clock: The monotonic clock of every deadline, the one of the network end or host that uses the leases.
    ///   - policy: The application's decision on every lease that would begin.
    ///   - maxPerSession: The most leases one session holds at a time; at least 1.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type is no lease type or `maxPerSession` is less than 1.
    public init(type: GesHandleType, clock: any GesClock, policy: any GesLeasePolicy, maxPerSession: Int = 16) throws(GesApiError) {
        guard type.isLease, let root = type.root else { throw .invalidArgument("'@\(type.name)' is no lease type.") }
        if maxPerSession < 1 { throw .invalidArgument("A session holds at least one lease.") }
        self.type = type
        self.root = root
        self.clock = clock
        self.policy = policy
        self.maxPerSession = maxPerSession
        covered = Set(root.attachedTypes).union([root.name])
    }

    /// The owned source of the lease type's entries, one per lease with the record of its holder, for whoever reads the type
    /// like any owned type: a network connection, a host or a change check. It enumerates and keeps the leases alive.
    public var resolver: any GesHandleResolver { Source(leases: self, advances: true) }

    // The same source for a host, which ends due leases itself before a handler runs, so that a read never ends one.
    var hostResolver: any GesHandleResolver { Source(leases: self, advances: false) }

    /// The earliest time of the clock at which a lease ends by itself, when ``advance()`` should be called; `Int64.max` without
    /// one.
    public private(set) var nextDeadline = Int64.max

    /// Opens a session, which may hold leases until it is closed.
    ///
    /// - Returns: The number of the session, from 1; a number is never issued twice.
    public func openSession() -> Int64 {
        lastSession += 1
        sessions[lastSession] = Session(number: lastSession)
        return lastSession
    }

    /// Suspends a session whose client is not reachable: its leases end after the type's `grace`, at once without one, while
    /// their `idle` time runs on, and it begins none. A suspended, closed or unknown session stays as it is.
    ///
    /// - Parameter session: The number of the session.
    public func suspend(_ session: Int64) {
        advance()
        guard let found = sessions[session], !found.suspended else { return }
        found.suspended = true
        found.suspendedAt = clock.elapsedMicroseconds
        refresh()
        advance()
    }

    /// Resumes a suspended session, which still holds the leases that did not end meanwhile; any other session stays as it is.
    ///
    /// - Parameter session: The number of the session.
    public func resume(_ session: Int64) {
        advance()
        guard let found = sessions[session], found.suspended else { return }
        found.suspended = false
        refresh()
    }

    /// Closes a session and ends its leases; a closed or unknown one is ignored.
    ///
    /// - Parameter session: The number of the session.
    public func close(_ session: Int64) {
        advance()
        guard let found = sessions.removeValue(forKey: session) else { return }
        found.closed = true
        end(leases.filter { $0.session === found })
    }

    /// Decides a change request for a lease (specs/HostRuntime.md#lease-requests): exactly one operation on the lease type, either
    /// `GesChangeVerb.set` of the entry without a base, which acquires the lease or, with ``GesChangeRequest/overwrite``, takes it
    /// over, or `GesChangeVerb.remove`, which releases it. The operand of a set is Nothing, a time for a shorter `idle`, or the
    /// Tag `#acted`, which starts the `idle` time of the sender's own lease again and never begins one. The caller checks the
    /// sender's rights before.
    ///
    /// - Parameters:
    ///   - request: The request.
    ///   - session: The number of the sender's open session.
    ///   - partyValues: The party values of the sender as a Map, which the policy receives unchecked; Nothing for none.
    /// - Returns: `GesChangeDecision.accept`, or a rejection with the reason `GesTransactionReason.leased` when another session
    ///   holds the lease and the policy leaves it there, `GesTransactionReason.indexOutOfBounds` for `#acted` without a lease and
    ///   for an entry the type cannot name, `GesTransactionReason.ownerLimit` when the session holds as many leases as it may, and
    ///   `GesTransactionReason.refused` for any other request, a refusal or failure of the policy, a suspended session and a lease
    ///   that a callback called off.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the request has no operation on the lease type or the session is not
    ///   open, and ``GesApiError/invalidOperation(_:)`` when the policy or a listener calls back with a request; nothing changes.
    public func request(_ request: GesChangeRequest, session: Int64, partyValues: GesValue = .nothing) throws(GesApiError) -> GesChangeDecision {
        if deciding || reporting { throw .invalidOperation("The policy and the listeners of leases make no request.") }
        if !request.operations.contains(where: { isLeaseType($0.typeName) }) { throw .invalidArgument("The request has no operation on '@\(type.name)'.") }
        if !isOpen(session) { throw .invalidArgument("The session \(session) is not open.") }
        return answer(request, session: session, partyValues: partyValues)
    }

    /// Whether a session is open, suspended or not.
    @_spi(Network) public func isOpen(_ session: Int64) -> Bool { sessions[session] != nil }

    /// Answers a request for a network connection (specs/Network.md#leases), which never throws: from within a callback and for a
    /// session that is not open it is `#refused`. `mayHold` tests the record of a lease that would begin against the sender's
    /// rights before it takes the place of another one; without the right the request is `#noRight`.
    @_spi(Network) public func answer(
        _ request: GesChangeRequest,
        session: Int64,
        partyValues: GesValue,
        mayHold: ((GesValue) -> Bool)? = nil
    ) -> GesChangeDecision {
        if deciding || reporting { return Self.refused }
        advance()
        // A listener that heard of an ended lease may have closed the session.
        guard let sender = sessions[session] else { return Self.refused }
        let operation = request.operations[0]
        guard request.operations.count == 1, operation.target.isEntry, operation.base == nil, let entry = operation.entry else { return Self.refused }
        let current = find(entry)
        if operation.verb == .remove {
            if let current, current.session === sender { end([current]) }
            return .accept
        }

        var idle = type.idleMicroseconds
        var acted = false
        guard operation.verb == .set, Self.readOperand(operation.operand, &acted, &idle) else { return Self.refused }
        if acted && current?.session !== sender { return current == nil ? Self.missing : Self.leased }
        if sender.suspended { return Self.refused }
        if let current, current.session === sender {
            current.actedAt = clock.elapsedMicroseconds
            refresh()
            return .accept
        }

        if !GesStore.fits(type, entry) { return Self.missing }
        if sender.leases >= maxPerSession { return Self.ownerLimit }
        let lease = Lease(entry: entry, session: sender)
        beginning = lease
        defer { beginning = nil }
        let asked = GesLeaseRequest(
            entry: rootHandle(entry),
            session: session,
            party: request.author,
            partyValues: partyValues,
            idleMicroseconds: idle,
            takeOver: request.overwrite,
            holder: current.map(holder)
        )
        guard let decision = decide(asked, lease, mayHold) else { return Self.refused }
        return decision.answered ?? begin(lease, idle: min(idle, decision.idle), grace: decision.grace)
    }

    /// Names the operations of a change request that would change an entry whose lease another session holds
    /// (specs/HostRuntime.md#lease-checks). The owner rejects a request with such an operation as a whole with
    /// `GesTransactionReason.leased` and these issues.
    ///
    /// - Parameters:
    ///   - request: The request, on whichever types.
    ///   - session: The number of the sender's session; 0 for a sender without one, who holds no lease.
    /// - Returns: One issue per such operation in ascending order, each with the detail `leased`; empty when no lease stands
    ///   against the request.
    public func check(_ request: GesChangeRequest, session: Int64) -> [GesChangeIssue] {
        advance()
        return issues(request, session: session)
    }

    // The same without ending due leases, for a host in the midst of a request.
    func issues(_ request: GesChangeRequest, session: Int64) -> [GesChangeIssue] {
        var issues: [GesChangeIssue] = []
        if leases.isEmpty { return issues }
        for (index, operation) in request.operations.enumerated() where covered.contains(operation.typeName) && isHeldByAnother(operation.entry, session) {
            issues.append(GesChangeIssue(operation: index, reason: .leased))
        }
        return issues
    }

    /// Tells whether a command of the application on behalf of a session may change an entry: unless another session holds its
    /// lease.
    ///
    /// - Parameters:
    ///   - entry: The entry.
    ///   - session: The number of the session; 0 for a change without one, which no lease admits.
    /// - Returns: Whether no other session holds the lease.
    public func mayChange(_ entry: GesHandle, session: Int64) -> Bool {
        advance()
        guard let lease = find(entry) else { return true }
        return lease.session.number == session
    }

    // Whether a session holds the lease of an entry, without ending due leases.
    func isLeased(_ entry: GesHandle) -> Bool { find(entry) != nil }

    /// Gives the holder of an entry's lease.
    ///
    /// - Parameter entry: The entry.
    /// - Returns: The holder as it is now, or nil without a lease.
    public func holder(of entry: GesHandle) -> GesLeaseHolder? {
        advance()
        return find(entry).map(holder)
    }

    /// Ends the lease on an entry, whoever holds it.
    ///
    /// - Parameter entry: The entry.
    /// - Returns: Whether there was one.
    @discardableResult public func release(_ entry: GesHandle) -> Bool {
        advance()
        if let lease = find(entry) {
            end([lease])
            return true
        }
        guard let beginning, beginning.decided, !beginning.ended, names(entry), Self.sameEntry(beginning.entry, entry) else { return false }
        beginning.ended = true
        return true
    }

    /// Ends the leases of the holders a condition names, such as those of a blocked account.
    ///
    /// - Parameter condition: The condition, asked once per lease in the order the leases began and before any of them ends; what
    ///   it throws leaves every lease as it is.
    /// - Returns: The number of leases ended.
    /// - Throws: The error of the condition.
    @discardableResult public func release(where condition: (GesLeaseHolder) throws -> Bool) rethrows -> Int {
        advance()
        let named = try leases.filter { try condition(holder($0)) }
        if let beginning, beginning.decided, try condition(holder(beginning)) { beginning.ended = true }
        return end(named)
    }

    /// Ends every lease of a session, which stays open. The owner calls it when the party values of the session change, so that a
    /// lease never passes from one user to the next.
    ///
    /// - Parameter session: The number of the session; a closed or unknown one holds none.
    /// - Returns: The number of leases ended.
    @discardableResult public func releaseSession(_ session: Int64) -> Int {
        advance()
        if let beginning, beginning.session.number == session { beginning.ended = true }
        return end(leases.filter { $0.session.number == session })
    }

    /// Ends the leases on entries that the owner removed from the leased type; a new entry of the same id starts without one. The
    /// removed list of a ``GesStoreListener`` of the leased type fits.
    ///
    /// - Parameter entries: The removed entries; handles of other types, attached ones included, are ignored.
    public func removed(_ entries: [GesHandle]) {
        advance()
        var found: [Lease] = []
        for entry in entries where GesText.scalarEqual(entry.typeName, root.name) {
            if let beginning, Self.sameEntry(beginning.entry, entry) { beginning.ended = true }
            if let lease = find(entry) { found.append(lease) }
        }
        if !found.isEmpty { end(found) }
    }

    /// Ends every lease whose deadline is reached, the earliest deadline first and equal ones in the order the leases began. A
    /// call after ``nextDeadline`` is enough for the listeners to hear it in time; a late one changes no decision. Without a due
    /// lease it allocates nothing.
    public func advance() {
        if leases.isEmpty { return }
        let now = clock.elapsedMicroseconds
        if now < nextDeadline { return }
        var due: [Lease] = []
        for lease in leases where now >= lease.deadline {
            var position = due.count
            while position > 0 && due[position - 1].deadline > lease.deadline { position -= 1 }
            due.insert(lease, at: position)
        }
        end(due)
    }

    /// Attaches a listener, which from then on hears every lease that begins as a created entry of the lease type and every one
    /// that ends as a removed one, never as a changed one: a lease that passes to another session is removed first and created in
    /// a second call. During a call ``resolver`` holds the entries as that change left them, apart from later ends, which the
    /// listener hears next. An attached listener stays attached and is retained until it is detached.
    ///
    /// - Parameter listener: The listener; what it throws goes to ``GesLeasePolicy/failed(_:)``, and the others still hear the
    ///   change.
    public func attach(_ listener: any GesStoreListener) { if !isAttached(listener) { listeners.append(listener) } }

    /// Detaches a listener, which hears nothing more; an unknown one is ignored.
    ///
    /// - Parameter listener: The listener.
    public func detach(_ listener: any GesStoreListener) { listeners.removeAll { $0 === listener } }

    private func isAttached(_ listener: any GesStoreListener) -> Bool { listeners.contains { $0 === listener } }

    private func isLeaseType(_ typeName: String) -> Bool { GesText.scalarEqual(typeName, type.name) }

    private func names(_ entry: GesHandle) -> Bool { isLeaseType(entry.typeName) || covered.contains(entry.typeName) }

    private static func sameEntry(_ left: GesHandle, _ right: GesHandle) -> Bool { GesHandle.keyEquals(left.id, right.id) }

    private func find(_ entry: GesHandle) -> Lease? { names(entry) ? byEntry[EntryKey(id: entry.id)] : nil }

    // Whether another session than the given one holds the lease of an entry, or of any entry without one, as `remove all` names them.
    private func isHeldByAnother(_ entry: GesHandle?, _ session: Int64) -> Bool {
        guard let entry else { return leases.contains { $0.session.number != session } }
        guard let lease = byEntry[EntryKey(id: entry.id)] else { return false }
        return lease.session.number != session
    }

    // Reads what a set asks for: nothing, the Tag #acted, or a time greater than zero, which only shortens `idle`.
    private static func readOperand(_ operand: GesValue, _ acted: inout Bool, _ idle: inout Int64) -> Bool {
        if operand.isNothing { return true }
        if operand.kind == .tag {
            acted = operand.asText == "acted"
            return acted
        }
        if operand.unit != .second { return false }
        if operand.kind == .integer {
            let seconds = operand.asInteger
            if seconds <= 0 { return false }
            if seconds < idle / 1_000_000 + 1 { idle = min(idle, seconds * 1_000_000) }
            return true
        }
        guard operand.kind == .float, operand.asNumber > 0 else { return false }
        let rounded = (operand.asNumber * 1_000_000).rounded(.up)
        if rounded < Double(idle) { idle = max(1, Int64(rounded)) }
        return true
    }

    // Asks the policy about the lease that would begin and checks the record it grants and the sender's right to it; nil when it
    // failed.
    private func decide(_ request: GesLeaseRequest, _ lease: Lease, _ mayHold: ((GesValue) -> Bool)?) -> GesLeaseDecision? {
        deciding = true
        defer { deciding = false }
        do {
            let decision = try policy.decide(request)
            if decision.answered != nil { return decision }
            lease.state = try GesHandleStates.checked(type, decision.state)
            return mayHold?(lease.state) ?? true ? decision : .noRight
        } catch {
            policy.failed(error)
            return nil
        }
    }

    // Ends the lease that stands in the way and begins the granted one, as two changes, unless a callback called it off or the
    // time that passed ended the session's right to it.
    private func begin(_ lease: Lease, idle: Int64, grace: Int64) -> GesChangeDecision {
        lease.decided = true
        advance()
        if lease.isCalledOff { return Self.refused }
        if let current = find(lease.entry) { end([current]) }
        if lease.isCalledOff { return Self.refused }
        lease.idle = idle
        lease.grace = min(type.graceMicroseconds, grace)
        lease.actedAt = clock.elapsedMicroseconds
        lease.session.leases += 1
        byEntry[EntryKey(id: lease.entry.id)] = lease
        leases.append(lease)
        beginning = nil
        refresh()
        report(created: [lease.entry], removed: [])
        return lease.ended ? Self.refused : .accept
    }

    // Ends the leases in the given order as one change, apart from those that ended already, and returns their number.
    @discardableResult private func end(_ ending: [Lease]) -> Int {
        var entries: [GesHandle] = []
        for lease in ending where !lease.ended {
            lease.ended = true
            lease.session.leases -= 1
            byEntry.removeValue(forKey: EntryKey(id: lease.entry.id))
            leases.removeAll { $0 === lease }
            entries.append(lease.entry)
        }
        if entries.isEmpty { return 0 }
        refresh()
        report(created: [], removed: entries)
        return entries.count
    }

    // Computes every deadline and the next one.
    private func refresh() {
        var next = Int64.max
        for lease in leases {
            lease.deadline = Self.after(lease.actedAt, lease.idle)
            if lease.session.suspended { lease.deadline = min(lease.deadline, Self.after(lease.session.suspendedAt, lease.grace)) }
            next = min(next, lease.deadline)
        }
        nextDeadline = next
    }

    private static func after(_ start: Int64, _ time: Int64) -> Int64 { time > Int64.max - start ? Int64.max : start + time }

    // Reports a change to every listener; one that a listener causes meanwhile follows once everybody heard this one.
    private func report(created: [GesHandle], removed: [GesHandle]) {
        changes.append((created, removed))
        if reporting { return }
        reporting = true
        defer { reporting = false }
        while !changes.isEmpty {
            let change = changes.removeFirst()
            for listener in listeners where isAttached(listener) {
                do {
                    try listener.storeChanged(type.name, created: change.created, changed: [], removed: change.removed)
                } catch {
                    policy.failed(error)
                }
            }
        }
    }

    private func rootHandle(_ entry: GesHandle) -> GesHandle {
        GesHandle.fromWire(typeName: root.name, id: entry.id, version: .nothing, part: .nothing, isKeyed: false)
    }

    private func holder(_ lease: Lease) -> GesLeaseHolder {
        GesLeaseHolder(entry: rootHandle(lease.entry), session: lease.session.number, state: lease.state, suspended: lease.session.suspended)
    }

    private final class Session {
        let number: Int64
        var suspended = false
        var suspendedAt: Int64 = 0
        var closed = false
        var leases = 0

        init(number: Int64) { self.number = number }
    }

    private final class Lease {
        let entry: GesHandle
        let session: Session
        var state = GesValue.nothing
        var idle: Int64 = 0
        var grace: Int64 = 0
        var actedAt: Int64 = 0
        var deadline: Int64 = 0

        // Whether the policy granted it.
        var decided = false
        var ended = false
        var isCalledOff: Bool { ended || session.closed || session.suspended }

        init(entry: GesHandle, session: Session) {
            self.entry = entry
            self.session = session
        }
    }

    // An entry by its root's id alone, so that handles of every covered type find the lease.
    private struct EntryKey: Hashable {
        let id: GesValue

        static func == (left: EntryKey, right: EntryKey) -> Bool { GesHandle.keyEquals(left.id, right.id) }

        func hash(into hasher: inout Hasher) { GesHandle.hashKey(id, into: &hasher) }
    }

    // The entries of the lease type as their owner reads them.
    private final class Source: GesHandleResolver {
        private let leases: GesLeases
        private let advances: Bool

        init(leases: GesLeases, advances: Bool) {
            self.leases = leases
            self.advances = advances
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            if advances { leases.advance() }
            if leases.isLeaseType(call.handle.typeName), let lease = leases.find(call.handle) {
                try call.setState(lease.state)
            } else {
                try call.setMissing()
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? {
            if advances { leases.advance() }
            guard let root else { return leases.leases.map(\.entry) }
            return leases.find(root).map { [$0.entry] } ?? []
        }
    }
}

/// The application's side of ``GesLeases`` (specs/HostRuntime.md#lease-policy): it grants, takes over and refuses leases and hears
/// what went wrong in its callbacks.
public protocol GesLeasePolicy: AnyObject {
    /// Decides whether a lease begins. It is asked only when one would: not for a holder that acquires or acts again, a release or
    /// a session at its limit. It may call the leases back, except for ``GesLeases/request(_:session:partyValues:)``.
    ///
    /// - Parameter request: Who wants the lease of which entry, and who holds it.
    /// - Returns: The decision.
    /// - Throws: Any error, which refuses the lease and goes to ``failed(_:)``.
    func decide(_ request: GesLeaseRequest) throws -> GesLeaseDecision

    /// Hears a failure that no caller sees: an error of ``decide(_:)``, a granted record that does not fit the lease type's state
    /// (a ``GesFatalRuntimeError`` with `runtime.invalidHandleState`), which refuses the lease, or an error of a listener, which
    /// changes nothing. The default ignores it.
    ///
    /// - Parameter error: The failure.
    func failed(_ error: any Error)
}

extension GesLeasePolicy {
    /// The default: the failure is ignored.
    ///
    /// - Parameter error: The failure.
    public func failed(_ error: any Error) {}
}

/// A lease that would begin, which a ``GesLeasePolicy`` decides.
public struct GesLeaseRequest {
    /// The entry to lease, a handle of the leased type; whether it exists is the application's matter.
    public let entry: GesHandle
    /// The number of the session that asks.
    public let session: Int64
    /// The host-local party number of the request's author.
    public let party: Int
    /// The party values of the sender, a Map from each name to its value; empty without any.
    public let partyValues: GesValue
    /// The `idle` time the lease would have in whole microseconds: the sender's wish, at most the type's.
    public let idleMicroseconds: Int64
    /// Whether the sender asks to take the lease from its holder.
    public let takeOver: Bool
    /// The other session that holds the lease, which a grant ends; nil for a free entry.
    public let holder: GesLeaseHolder?

    init(entry: GesHandle, session: Int64, party: Int, partyValues: GesValue, idleMicroseconds: Int64, takeOver: Bool, holder: GesLeaseHolder?) {
        self.entry = entry
        self.session = session
        self.party = party
        self.partyValues = partyValues.isNothing ? .map(keys: [], values: []) : partyValues
        self.idleMicroseconds = idleMicroseconds
        self.takeOver = takeOver
        self.holder = holder
    }
}

/// The decision of a ``GesLeasePolicy``.
public struct GesLeaseDecision {
    // The answer of a decision that begins no lease; nil for a grant.
    let answered: GesChangeDecision?
    let state: GesValue
    let idle: Int64
    let grace: Int64

    private init(_ answered: GesChangeDecision?, _ state: GesValue, _ idle: Int64, _ grace: Int64) {
        self.answered = answered
        self.state = state
        self.idle = idle
        self.grace = grace
    }

    /// The decision that somebody else keeps the entry: the request is rejected with `GesTransactionReason.leased`.
    public static var leased: GesLeaseDecision { GesLeaseDecision(.answer(.leased, nil, named: true), .nothing, 0, 0) }

    // The decision on a grant whose record the sender has no right to hold (specs/Network.md#lease-requests-on-a-connection).
    static var noRight: GesLeaseDecision { GesLeaseDecision(.answer(.noRight, nil, named: true), .nothing, 0, 0) }

    /// Creates the decision that the lease begins, after that of another holder ended.
    ///
    /// - Parameters:
    ///   - state: The record of the holder, a Record of the lease type's state schema, which everybody who reads the lease sees.
    ///   - idleMicroseconds: A shorter `idle` time in microseconds; a longer one than the request's counts as that, one below 1
    ///     as 1.
    ///   - graceMicroseconds: A shorter `grace` time in microseconds; a longer one than the type's counts as that, a negative one
    ///     as 0.
    /// - Returns: The decision.
    public static func grant(_ state: GesValue, idleMicroseconds: Int64 = .max, graceMicroseconds: Int64 = .max) -> GesLeaseDecision {
        GesLeaseDecision(nil, state, max(1, idleMicroseconds), max(0, graceMicroseconds))
    }

    /// Creates the decision that the sender gets no lease: the request is rejected with `GesTransactionReason.refused`.
    ///
    /// - Parameter detail: An optional tag name, without `#`, that tells the sender why.
    /// - Returns: The decision.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the detail is no tag name.
    public static func refuse(detail: String? = nil) throws(GesApiError) -> GesLeaseDecision {
        GesLeaseDecision(try .reject(.refused, detail: detail), .nothing, 0, 0)
    }
}

/// The holder of a lease at one moment.
public struct GesLeaseHolder {
    /// The leased entry, a handle of the leased type.
    public let entry: GesHandle
    /// The number of the session that holds the lease.
    public let session: Int64
    /// The record the application granted, with the defaults of its schema.
    public let state: GesValue
    /// Whether the session was suspended.
    public let suspended: Bool
}
