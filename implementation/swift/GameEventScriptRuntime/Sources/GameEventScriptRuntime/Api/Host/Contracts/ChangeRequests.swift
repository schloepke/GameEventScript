// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The verb of one operation of a change request, as the transaction block verbs of the same name write it.
public enum GesChangeVerb: Sendable {
    /// Sets a field, a list element or, without a field, the whole entry; Nothing resets a field to its default.
    case set
    /// Adds a number to a field or list element, or to every element of a list field.
    case add
    /// Subtracts a number from a field or list element, or from every element of a list field.
    case subtract
    /// Multiplies a field or list element, or every element of a list field, by a unitless factor or a percentage.
    case scale
    /// Raises a field or list element to at least the operand.
    case raise
    /// Lowers a field or list element to at most the operand.
    case lower
    /// Appends the operand to a list field.
    case append
    /// Removes the first element of a list field.
    case removeFirst
    /// Removes the entry.
    case remove
    /// Removes every entry of the type or, with a root handle as the entry, every part of that root.
    case removeAll
}

/// The form of a `GesChangeBase`.
public enum GesChangeBaseKind: Sendable {
    /// The writer read the entry and found it missing.
    case absent
    /// The value's canonical encoding of at most 8 bytes.
    case bytes
    /// The FNV-1a 64 hash of a longer canonical encoding.
    case hash
}

/// The value a writer read before it changed an entry or a place in it (specs/HostRuntime.md#change-bases): the
/// owner compares it with the current value to find concurrent changes.
public struct GesChangeBase: Hashable, Sendable {
    /// The most bytes a `GesChangeBaseKind.bytes` base holds.
    public static let maxBytes = 8

    /// The base of an entry that the writer read as missing.
    public static let absent = GesChangeBase(kind: .absent, bytes: [], hash: 0)

    /// The form of the base.
    public let kind: GesChangeBaseKind
    /// The encoding of a `GesChangeBaseKind.bytes` base; empty for the other forms.
    public let bytes: [UInt8]
    /// The hash of a `GesChangeBaseKind.hash` base; 0 for the other forms.
    public let hash: UInt64
    // What the initializer from a state made the base from; none for a base from bytes or a hash, as a network gives it. It only
    // lets a check accept without encoding the current value again, and it is no part of the base: equality, the hash value and
    // the network do not see it.
    private var origin = OriginReference()

    private struct OriginReference: Hashable, Sendable {
        var origin: Origin?

        static func == (_: Self, _: Self) -> Bool { true }

        func hash(into _: inout Hasher) {}
    }

    // The type, the payload object of the state Record and the path of a base. The reference keeps the object alive, so that no
    // other one can take its address while the base compares it by identity.
    // Safety: unchecked because the payload base is not Sendable. The object is compared, never read, and holds neither lazy
    // Records nor external values (`GesValue.stored()`): it is immutable down to its leaves, so any thread may release it.
    private final class Origin: @unchecked Sendable {
        let type: GesHandleType
        let state: GesValue.Payload
        let path: GesChangePath

        init(_ type: GesHandleType, _ state: GesValue.Payload, _ path: GesChangePath) { (self.type, self.state, self.path) = (type, state, path) }
    }

    private init(kind: GesChangeBaseKind, bytes: [UInt8], hash: UInt64) {
        self.kind = kind
        self.bytes = bytes
        self.hash = hash
    }

    // Whether the base was made of the committed state of the entry at the slot, for the same place. Records never change, so
    // the current value of the place then has this very base. False says nothing.
    func isOfCurrent(_ store: GesInternalStore, _ slot: Int, _ path: GesChangePath) -> Bool {
        guard let origin = origin.origin, store.ownStorage, origin.type === store.type else { return false }
        return store.holdsState(slot, origin.state) && origin.path == path
    }

    /// Creates a base from a canonical encoding of at most 8 bytes.
    ///
    /// - Parameter bytes: The encoding.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the encoding is longer than 8 bytes.
    public init(bytes: [UInt8]) throws(GesApiError) {
        if bytes.count > Self.maxBytes { throw .invalidArgument("A base holds at most \(Self.maxBytes) bytes; a longer encoding is hashed.") }
        self.init(kind: .bytes, bytes: bytes, hash: 0)
    }

    /// Creates a base from the FNV-1a 64 hash of a canonical encoding longer than 8 bytes.
    ///
    /// - Parameter hash: The hash.
    public init(hash: UInt64) {
        self.init(kind: .hash, bytes: [], hash: hash)
    }

    /// Computes the base of an entry or of a place in it from the state a writer read, exactly as a host computes
    /// the bases of the operations it routes (specs/HostRuntime.md#change-bases), so that a writer without a script host
    /// can send them with its own `GesChangeOperation`s.
    ///
    /// The state is the value read before the change, not the edited copy, and always the whole state: defaults, sibling
    /// defaults and the filling of fixed Lists come from it. The base of a path also comes from a copy that holds only some
    /// fields, such as a projection's Record, for a top-level field the copy takes by its bare name; a whole-entry base needs
    /// the full state as the owner holds it: a Map or Record that holds every stored field of the state schema, where only an
    /// optional field may be left out. Below a List element the base is that of the whole element, which this initializer
    /// finds itself: pass the path of the operation. Which operations carry a base remains the caller's choice: none does whose
    /// place an earlier operation of the request already replaced. The base keeps the state alive, which lets a host that stores
    /// the entry itself accept it without computing the current base; for a base to keep for long, make one of its ``bytes`` or
    /// ``hash``.
    ///
    /// - Parameters:
    ///   - type: The handle type of the entry.
    ///   - state: The state the writer read; Nothing for an entry it read as missing, which gives ``absent``.
    ///   - path: The ``GesChangeOperation/path`` of the operation, such as `card.bio`; nil for the whole entry.
    /// - Returns: The canonical encoding, or its hash, of the state, the value at the path or the first List element on it,
    ///   ``absent`` also below an optional record the state does not hold; nil when the state has no base there: a name that is
    ///   no stored field, such as a computed field, a path through something other than a record or one element of a List, an
    ///   element beyond the List, or a value that cannot be encoded.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the path is no change path, the type has no state, or a whole-entry base is asked of a Record of another type, such as a projection's, or of a Map or Record
    ///   that lacks a stored field that is not optional, such as a draft of the edited fields, either of which would give a
    ///   base that never matches; an external value's getter failure as it is thrown.
    public init?(of type: GesHandleType, state: GesValue, path: String? = nil) throws {
        let target = try GesChangeOperation.parsed(path)
        guard let schema = type.resolved.state else { throw GesApiError.invalidArgument("'@\(type.name)' has no state.") }
        if state.isNothing {
            self = .absent
            return
        }
        if path == nil, let name = state.customTypeName, name != schema.name {
            throw GesApiError.invalidArgument("A whole-entry base needs the state ':\(schema.name)', not a value of ':\(name)'.")
        }
        // A whole-entry base encodes the state as the owner holds it, with every stored field present; a field a partial Map
        // or Record leaves out would take its default here and give a base the owner never computes.
        if path == nil, let fields = state.asMap, let lacking = schema.fields.first(where: { $0.marker != .optional && !fields.containsKey($0.name) }) {
            throw GesApiError.invalidArgument("A whole-entry base needs every stored field of ':\(schema.name)'; the state lacks '\(lacking.name)'.")
        }
        guard let base = try GesSchemaValues.changeBase(type, state, target) else { return nil }
        self = base
        // Only a state that a host gave of its own storage can be the committed one it stores.
        if kind != .absent, let record = state.storedRecord { origin.origin = Origin(type, record, target) }
    }

    // A base of encoding bytes already known to fit.
    init(fitting bytes: [UInt8]) {
        self.init(kind: .bytes, bytes: bytes, hash: 0)
    }
}

/// One operation of a `GesChangeRequest`: a verb on one entry of a handle type or on a place in its state.
public struct GesChangeOperation {
    /// The verb.
    public let verb: GesChangeVerb
    /// The handle type the operation changes, without `@`.
    public let typeName: String
    /// The entry, without version, ref or projection; for `GesChangeVerb.removeAll` the root or nil.
    public let entry: GesHandle?
    // The parsed path.
    let target: GesChangePath
    /// The operand; Nothing for verbs without one.
    public let operand: GesValue
    /// The value the writer read before the operation, or nil when it carries none.
    public let base: GesChangeBase?
    /// The name of the view the operation changes the entry through, without `:`; empty when it names none: the full state, else
    /// the only view (specs/Network.md#choosing-a-view). A connection that received the operation names the projection of its
    /// store and leaves the full state empty. The checks of a host do not read it.
    public let projection: String

    /// The place in the entry's state the operation changes, such as `card.bio` or `tags[2]` (specs/HostRuntime.md#change-paths),
    /// or nil for the whole entry. The text of a path of several parts is built on each call.
    public var path: String? { target.text }

    /// Creates an operation.
    ///
    /// - Parameters:
    ///   - verb: The verb.
    ///   - typeName: The handle type the operation changes, without `@`.
    ///   - entry: The entry; its version, ref and projection are ignored. `GesChangeVerb.removeAll` takes nil for the
    ///     whole type or a handle of the type's root for that root's parts.
    ///   - path: The place in the entry's state the verb changes (specs/HostRuntime.md#change-paths), such as `health`,
    ///     `card.bio`, `tags[2]` or `steps[3].name`; nil for a whole-entry `set`, `remove` and `removeAll`.
    ///   - operand: The value the verb writes or combines; Nothing for verbs without one.
    ///   - base: The value the writer read before the operation; nil for none. Only `set`, `removeFirst` and `remove`
    ///     carry one, and below a List element every verb, whose base is that of the whole element.
    ///   - projection: The name of the view whose rights the operation uses, without `:`: a projection, or the state schema
    ///     for the full state; empty to name none (specs/Network.md#rights-to-change). `path` names a place of the state, also
    ///     through a projection that renames the field.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the path is no change path, the entry or path does not fit the verb,
    ///   the entry names another type, or the verb carries no base there.
    public init(
        verb: GesChangeVerb,
        typeName: String,
        entry: GesHandle?,
        path: String?,
        operand: GesValue = .nothing,
        base: GesChangeBase? = nil,
        projection: String = ""
    ) throws(GesApiError) {
        let target = try Self.parsed(path)
        let whole = verb == .remove || verb == .removeAll
        if verb != .removeAll {
            guard let entry else { throw .invalidArgument("The verb \(verb) needs an entry.") }
            if entry.typeName != typeName { throw .invalidArgument("The entry is a handle of @\(entry.typeName), not of @\(typeName).") }
        }
        if path == nil ? !whole && verb != .set : whole {
            throw .invalidArgument(whole ? "The verb \(verb) takes no path." : "The verb \(verb) needs a path.")
        }
        if (verb == .append || verb == .removeFirst) && target.endsInElement {
            throw .invalidArgument("The verb \(verb) takes the path of a List, not of an element.")
        }
        if base != nil && !Self.carriesBase(verb, target) { throw .invalidArgument("The verb \(verb) carries no base here.") }
        self.verb = verb
        self.typeName = typeName
        if let entry, entry.hasVersion || !entry.ref.isNothing || !entry.projection.isEmpty {
            self.entry = entry.withView(.nothing, "")
        } else {
            self.entry = entry
        }
        self.target = target
        self.operand = operand
        self.base = base
        self.projection = projection
    }

    // The same operation with another operand.
    init(_ operation: GesChangeOperation, operand: GesValue) {
        verb = operation.verb
        typeName = operation.typeName
        entry = operation.entry
        target = operation.target
        self.operand = operand
        base = operation.base
        projection = operation.projection
    }

    // The verbs that replace or remove one value, whose writer's read the owner can check (specs/HostRuntime.md#change-bases).
    // Below a List element every verb does: its index may name another element by then.
    static func carriesBase(_ verb: GesChangeVerb, _ target: GesChangePath) -> Bool {
        verb == .set || verb == .removeFirst || verb == .remove || target.isBelowElement
    }

    // Whether the operation replaces all that the base of a place of an entry covers, so that a later operation of the same
    // request there needs none (specs/HostRuntime.md#change-bases).
    func replaces(_ typeName: String, _ entry: GesHandle, _ path: GesChangePath) -> Bool {
        guard self.typeName == typeName else { return false }
        switch verb {
        case .set, .removeFirst: return target.covers(path) && self.entry == entry
        case .remove: return self.entry == entry
        case .removeAll: return self.entry.map { $0.id == entry.id } ?? true
        default: return false
        }
    }

    // The parsed path of an argument; the whole entry for nil.
    static func parsed(_ path: String?) throws(GesApiError) -> GesChangePath {
        guard let path else { return .entry }
        guard let target = GesChangePath.parse(path) else { throw .invalidArgument("The text is no change path, such as 'card.bio' or 'tags[2]'.") }
        return target
    }

    // An operation a routed block records, whose entry and path already fit the verb.
    init(recorded verb: GesChangeVerb, _ typeName: String, _ entry: GesHandle?, _ target: GesChangePath, _ operand: GesValue, _ base: GesChangeBase? = nil, view: String = "") {
        self.verb = verb
        self.typeName = typeName
        self.entry = entry
        self.target = target
        self.operand = operand
        self.base = base
        projection = view
    }
}

/// A change request to the owner of external handle types (specs/HostRuntime.md#change-requests): the operations of one
/// writer's transaction block, which the owner applies whole or rejects whole.
public struct GesChangeRequest {
    /// The host-local party number of the writer.
    public let author: Int
    /// The writer's own transaction id of the block.
    public let transaction: Int64
    /// The operations in block order.
    public let operations: [GesChangeOperation]
    /// Whether the block was a `transaction overwrite` block, whose operations carry no base.
    public let overwrite: Bool
    /// The idempotency key of a `keyed by` block, a Text or an Int64 Number; nil without a key. The owner answers a repeat
    /// of the same author and key with the first result (specs/HostRuntime.md#idempotency-keys).
    public let key: GesValue?
    // The key with its author, which the owner's key table holds; nil without a key.
    let idempotencyKey: GesIdempotencyKey?
    /// The issues of a request that the network would have refused and passes on only because the owner's host knows its key
    /// (specs/Network.md#rights-to-change): the host answers the repeat, but rejects the request with ``refusedReason`` when the
    /// key is free again by then. Nil for every other request.
    @_spi(Network) public var refused: [GesChangeIssue]?

    /// The reason that goes with ``refused``: `#noRight`, or `#leased` for a request another session's lease stands against.
    @_spi(Network) public var refusedReason = GesTransactionReason.noRight

    /// Creates a change request.
    ///
    /// - Parameters:
    ///   - author: The host-local party number of the writer; at least 1, since 0 is the owner itself.
    ///   - transaction: The writer's own transaction id of the block; at least 1.
    ///   - operations: The operations in block order.
    ///   - overwrite: Whether the block was a `transaction overwrite` block, whose operations carry no base.
    ///   - key: The idempotency key of a `keyed by` block (specs/HostRuntime.md#idempotency-keys): a Text of 1 to 128 UTF-8
    ///     bytes or an integral unitless Number in Int64; nil, the default, for none. An integral binary64 key becomes an
    ///     Int64.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the author or transaction is less than 1, there is no operation
    ///   or the key is no idempotency key.
    public init(author: Int, transaction: Int64, operations: [GesChangeOperation], overwrite: Bool = false, key: GesValue? = nil) throws(GesApiError) {
        if author < 1 { throw .invalidArgument("The author of a change request is a party number of at least 1.") }
        if transaction < 1 { throw .invalidArgument("A transaction id is at least 1.") }
        if operations.isEmpty { throw .invalidArgument("A change request has at least one operation.") }
        self.author = author
        self.transaction = transaction
        self.operations = operations
        self.overwrite = overwrite
        guard let key, key.kind != .nothing else {
            self.key = nil
            self.idempotencyKey = nil
            return
        }
        guard let idempotencyKey = GesIdempotencyKeys.keyOf(Int64(author), key) else {
            throw .invalidArgument("An idempotency key is a Text of 1 to 128 UTF-8 bytes or an integral unitless Number in Int64.")
        }
        self.key = idempotencyKey.value
        self.idempotencyKey = idempotencyKey
    }

    // The sender's sessions by lease type name; empty without any.
    private var leaseSessions: [String: Int64] = [:]

    /// Gives a copy of the request that names the session of its sender in the leases of a type, which a host with these leases
    /// checks (specs/HostRuntime.md#leases-in-a-host). A network connection names the sessions of the requests it receives itself.
    ///
    /// - Parameters:
    ///   - session: The number of the session; 0 for none, which holds no lease.
    ///   - leaseType: The lease type, ``GesLeases/type``.
    /// - Returns: The copy; the request stays as it is.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the session is negative or the type is no lease type.
    public func withLeaseSession(_ session: Int64, for leaseType: GesHandleType) throws(GesApiError) -> GesChangeRequest {
        if session < 0 { throw .invalidArgument("A session number is not negative.") }
        if !leaseType.isLease { throw .invalidArgument("'@\(leaseType.name)' is no lease type.") }
        return namingSession(session, leaseType)
    }

    // The same for a session of the leases of that type.
    @_spi(Network) public func namingSession(_ session: Int64, _ leaseType: GesHandleType) -> GesChangeRequest {
        var copy = self
        copy.leaseSessions[leaseType.name] = session
        return copy
    }

    /// Gives the sender's session in the leases of a type.
    ///
    /// - Parameter leaseType: The lease type.
    /// - Returns: The number of the session, or 0 for a request without one.
    public func leaseSession(for leaseType: GesHandleType) -> Int64 { leaseSessions[leaseType.name] ?? 0 }

    /// Maps issues at places of entries to the issues of the operations they concern (specs/HostRuntime.md#issues-at-places), by
    /// the rule the host applies to a change request handler's `refuse`: an issue concerns each operation on its entry whose path
    /// equals its place, lies inside it or contains it, a path-less operation containing every place, and otherwise the operation
    /// on the entry whose path shares the most leading parts with the place, the first of equal ones. An operation keeps the
    /// first issue that concerns it. Pass the result to ``GesChangeDecision/reject(_:detail:issues:)``.
    ///
    /// - Parameter places: The issues in the order they are named.
    /// - Returns: At most one issue per operation, in ascending operation order.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when an issue names an entry no operation of the request is on.
    public func issues(at places: [GesChangePlaceIssue]) throws(GesApiError) -> [GesChangeIssue] {
        var details = [String?](repeating: nil, count: operations.count)
        var named = [Bool](repeating: false, count: operations.count)
        for place in places where !GesChangePlaces.map(operations, place.entry, place.target, place.detail, &details, &named) {
            throw .invalidArgument("An issue at a place names an entry an operation of the request is on.")
        }
        return GesChangePlaces.issues(details, named)
    }
}

/// What a change request does to one entry: the state before it and the state it proposes.
public struct GesChangeEntry {
    /// The entry, without version, ref or projection.
    public let entry: GesHandle
    /// The entry's state Record before the request; Nothing when the entry is missing.
    public let current: GesValue
    /// The state Record the request leaves, normalized by the type's field rules; Nothing when it removes the entry.
    public let proposed: GesValue
    /// The field paths the request writes, in source spelling such as `tags[2]`, each once and in the order of its first
    /// operation; empty when it creates or removes the whole entry.
    public let fields: [String]
}

/// The checked form of a change request that the owner hands its native participant to decide.
public struct GesChangeProposal {
    /// The owner's own transaction id of the request, which `GameEventScriptHost.answerChangeRequest(_:decision:)` names.
    public let transactionId: Int64
    /// The request as submitted.
    public let request: GesChangeRequest
    /// One change per entry the request changes, in the order of the first operation on it.
    public let changes: [GesChangeEntry]

    /// The host-local party number of the writer.
    public var author: Int { request.author }

    /// The writer's own transaction id.
    public var transaction: Int64 { request.transaction }
}

/// How the owner decided a change request.
public enum GesChangeStatus: Sendable {
    /// The owner applied the whole request.
    case applied
    /// The owner rejected the whole request.
    case rejected
}

/// One issue of a rejected change request (specs/HostRuntime.md#answer-issues): the operation it concerns, by its 0-based
/// position in `GesChangeRequest.operations`, and an optional detail tag that names the problem, such as
/// `displayNameEmpty`, which the writer maps to its own text.
public struct GesChangeIssue: Hashable, Sendable {
    /// The 0-based position of the operation in the request.
    public let operation: Int
    /// The detail tag name, without `#`, or nil.
    public let detail: String?

    /// Creates an issue.
    ///
    /// - Parameters:
    ///   - operation: The 0-based position of the operation in the request.
    ///   - detail: An optional tag name, without `#`.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the operation is negative or the detail is no tag name.
    public init(operation: Int, detail: String? = nil) throws(GesApiError) {
        if operation < 0 { throw .invalidArgument("An issue names an operation by its position from 0.") }
        if let detail, !GesText.isLowerName(detail) { throw .invalidArgument("'\(detail)' is no tag name.") }
        self.operation = operation
        self.detail = detail
    }

    // An issue the host made itself: its detail is the reason's tag (specs/HostRuntime.md#answer-issues).
    init(operation: Int, reason: GesTransactionReason) {
        self.operation = operation
        self.detail = GesTransactionLog.reasonTag(reason)
    }

    // An issue whose detail is already a tag name or nil.
    init(operation: Int, checkedDetail detail: String?) {
        self.operation = operation
        self.detail = detail
    }

    // Checks issues for an answer or a decision: in strictly ascending operation order, so at most one per operation.
    static func checked(_ issues: [GesChangeIssue]) throws(GesApiError) -> [GesChangeIssue] {
        for index in issues.indices where index > 0 && issues[index].operation <= issues[index - 1].operation {
            throw .invalidArgument("Issues name their operations in strictly ascending order.")
        }
        return issues
    }

    // Whether every issue names an operation of a request with the given number of operations.
    static func fit(_ issues: [GesChangeIssue], _ operations: Int) -> Bool { issues.last.map { $0.operation < operations } ?? true }
}

/// An issue at a place of an entry's state (specs/HostRuntime.md#issues-at-places), which
/// ``GesChangeRequest/issues(at:)`` maps to the operations it concerns.
public struct GesChangePlaceIssue: Hashable, Sendable {
    /// The entry.
    public let entry: GesHandle
    /// The place in the entry's state, or nil for the whole entry.
    public let path: String?
    /// The detail tag name, without `#`, or nil.
    public let detail: String?
    // The parsed place.
    let target: GesChangePath

    /// Creates an issue at a place.
    ///
    /// - Parameters:
    ///   - entry: The entry.
    ///   - path: The place in the entry's state in the spelling of a change path (specs/HostRuntime.md#change-paths), such as
    ///     `card.displayName` or `steps[3].name`; nil, the default, for the whole entry.
    ///   - detail: An optional tag name, without `#`.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the path is no change path or the detail is no tag name.
    public init(entry: GesHandle, path: String? = nil, detail: String? = nil) throws(GesApiError) {
        if let path, GesChangePath.parse(path) == nil { throw .invalidArgument("'\(path)' is no change path.") }
        if let detail, !GesText.isLowerName(detail) { throw .invalidArgument("'\(detail)' is no tag name.") }
        self.entry = entry
        target = path.flatMap(GesChangePath.parse) ?? .entry
        self.path = path
        self.detail = detail
    }

    // An issue a change request handler named, whose place the host already checked.
    init(entry: GesHandle, target: GesChangePath, detail: String?) {
        self.entry = entry
        self.target = target
        path = target.text
        self.detail = detail
    }

    /// Compares two issues by entry, place and detail.
    ///
    /// - Parameters:
    ///   - left: The first issue.
    ///   - right: The second issue.
    /// - Returns: Whether they are equal.
    public static func == (left: GesChangePlaceIssue, right: GesChangePlaceIssue) -> Bool {
        left.entry == right.entry && left.path == right.path && left.detail == right.detail
    }

    /// Hashes the entry, the place and the detail.
    ///
    /// - Parameter hasher: The hasher.
    public func hash(into hasher: inout Hasher) {
        hasher.combine(entry)
        hasher.combine(path)
        hasher.combine(detail)
    }
}

// The mapping of issues at places to the operations they concern (specs/HostRuntime.md#issues-at-places).
enum GesChangePlaces {
    // Records the issue at a place on the operations it concerns that have none yet; false when no operation is on the entry.
    static func map(_ operations: [GesChangeOperation], _ entry: GesHandle, _ place: GesChangePath, _ detail: String?, _ details: inout [String?], _ named: inout [Bool]) -> Bool {
        let steps = place.isEntry ? [] : (0...place.lastStep).map(place.step)
        var nearest = -1
        var shared = -1
        var related = false
        for index in operations.indices where isOn(operations[index], entry) {
            let target = operations[index].target
            if self.related(target, place) {
                related = true
                name(index, detail, &details, &named)
                continue
            }
            let parts = target.sharedParts(steps)
            if parts > shared { (nearest, shared) = (index, parts) }
        }
        if !related && nearest >= 0 { name(nearest, detail, &details, &named) }
        return related || nearest >= 0
    }

    // The named operations' issues in ascending operation order.
    static func issues(_ details: [String?], _ named: [Bool]) -> [GesChangeIssue] {
        named.indices.filter { named[$0] }.map { GesChangeIssue(operation: $0, checkedDetail: details[$0]) }
    }

    // An operation that names the entry, or a RemoveAll of its type or of its root, which removes it.
    private static func isOn(_ operation: GesChangeOperation, _ entry: GesHandle) -> Bool {
        if operation.verb == .removeAll { return operation.typeName == entry.typeName && (operation.entry.map { GesHandle.keyEquals($0.id, entry.id) } ?? true) }
        return operation.entry == entry
    }

    // Whether one path equals, lies inside or contains the other: they agree on every step of the shorter one, a step without an
    // index holding every element of its List. The whole entry contains every place.
    private static func related(_ operation: GesChangePath, _ place: GesChangePath) -> Bool {
        if operation.isEntry || place.isEntry { return true }
        for position in 0...min(operation.lastStep, place.lastStep) {
            let step = operation.step(position)
            let other = place.step(position)
            if !GesText.scalarEqual(step.name, other.name) || (step.index != other.index && step.index > 0 && other.index > 0) { return false }
        }
        return true
    }

    private static func name(_ operation: Int, _ detail: String?, _ details: inout [String?], _ named: inout [Bool]) {
        if named[operation] { return }
        named[operation] = true
        details[operation] = detail
    }
}

/// The decision of a native validator or participant on a change request, and that of `GesLeases.request(_:session:partyValues:)`.
public struct GesChangeDecision: Sendable {
    /// The reason of a rejection; `GesTransactionReason.none` for an acceptance.
    public let reason: GesTransactionReason
    /// The detail tag name of a rejection, or nil.
    public let detail: String?
    /// The issues of a rejection in ascending operation order; empty for an acceptance or a rejection without issues.
    public let issues: [GesChangeIssue]

    private init(_ reason: GesTransactionReason, _ detail: String?, _ issues: [GesChangeIssue]) {
        self.reason = reason
        self.detail = detail
        self.issues = issues
    }

    /// The decision that accepts the request.
    public static let accept = GesChangeDecision(.none, nil, [])

    // The decision of a participant that failed.
    static let undecided = GesChangeDecision(.undecided, nil, [])

    // The decision on a request for a lease (specs/HostRuntime.md#lease-requests), whose one operation it may name.
    static func answer(_ reason: GesTransactionReason, _ detail: String?, named: Bool) -> GesChangeDecision {
        GesChangeDecision(reason, detail, named ? [GesChangeIssue(operation: 0, reason: reason)] : [])
    }

    /// Creates a decision that rejects the request.
    ///
    /// - Parameters:
    ///   - reason: `GesTransactionReason.noRight` or `GesTransactionReason.refused`.
    ///   - detail: An optional tag name, without `#`, that the log entry's `detail` field reports.
    ///   - issues: The operations the rejection concerns, each with an optional detail tag, in strictly ascending operation
    ///     order (specs/HostRuntime.md#answer-issues). An issue whose operation the request does not have makes the host
    ///     reject the request with `GesTransactionReason.undecided`.
    /// - Returns: The decision.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the reason is another one, the detail is no tag name, or the
    ///   issues are not in strictly ascending operation order.
    public static func reject(_ reason: GesTransactionReason, detail: String? = nil, issues: [GesChangeIssue] = []) throws(GesApiError) -> GesChangeDecision {
        if reason != .noRight && reason != .refused { throw .invalidArgument("A native decision rejects with noRight or refused.") }
        if let detail, !GesText.isLowerName(detail) { throw .invalidArgument("'\(detail)' is no tag name.") }
        return GesChangeDecision(reason, detail, try GesChangeIssue.checked(issues))
    }

    /// Whether the decision accepts the request.
    public var accepted: Bool { reason == .none }
}

/// The owner's final answer to a change request.
public struct GesChangeAnswer: Sendable {
    /// The owner's own transaction id of the request; 0 when the owner could not take it.
    public let transactionId: Int64
    /// The reason of a rejection; `GesTransactionReason.none` when applied.
    public let reason: GesTransactionReason
    /// The detail tag name of a rejection, or nil.
    public let detail: String?
    /// The conflicts the owner parked in its `@Conflict` store for a rejection with `GesTransactionReason.conflict`
    /// (specs/HostRuntime.md#parked-conflicts); 0 when it parked none.
    public let conflicts: Int
    /// The issues of a rejection in ascending operation order (specs/HostRuntime.md#answer-issues): the operations the host
    /// found conflicting, without a base or breaking a rule, or those a native decider named; empty when applied.
    public let issues: [GesChangeIssue]

    init(transactionId: Int64, reason: GesTransactionReason, detail: String?, conflicts: Int = 0, issues: [GesChangeIssue] = []) {
        self.transactionId = transactionId
        self.reason = reason
        self.detail = detail
        self.conflicts = conflicts
        self.issues = issues
    }

    /// Whether the owner applied or rejected the request.
    public var status: GesChangeStatus { reason == .none ? .applied : .rejected }
}

/// The owner's native check of change requests for one handle type (specs/HostRuntime.md#change-requests), run after
/// the route and before the type's field rules.
public protocol GesChangeValidator: AnyObject {
    /// Decides whether the author of a request may change a type.
    ///
    /// - Parameters:
    ///   - typeName: The type the validator was registered for, which the request changes.
    ///   - request: The whole request.
    /// - Returns: `GesChangeDecision.accept` or a rejection; nil rejects with `GesTransactionReason.undecided`.
    /// - Throws: Any error, which rejects with `GesTransactionReason.undecided`; a `GesFatalRuntimeError` ends the frame.
    func validate(_ typeName: String, request: GesChangeRequest) throws -> GesChangeDecision?
}

/// Host code that owns a handle type behind a read-only authoritative resolver and decides the change requests for it
/// (specs/HostRuntime.md#change-requests): it applies an accepted request itself and reports the changes through
/// `GameEventScriptHost.reportChanges(_:)`.
public protocol GesChangeParticipant: AnyObject {
    /// Decides a checked request now or later.
    ///
    /// - Parameter proposal: The request with the current and proposed state of each entry it changes.
    /// - Returns: The decision, or nil to answer later with `GameEventScriptHost.answerChangeRequest(_:decision:)`; until
    ///   then the transaction is pending.
    /// - Throws: Any error, which rejects with `GesTransactionReason.undecided`; a `GesFatalRuntimeError` ends the frame.
    func decide(_ proposal: GesChangeProposal) throws -> GesChangeDecision?
}

/// Receives the owner's final answer to a submitted change request.
public protocol GesChangeAnswerSink: AnyObject {
    /// Called once with the final answer, during `GameEventScriptHost.executeFrame`,
    /// `GameEventScriptHost.answerChangeRequest(_:decision:)` or, when the owner cannot take the request,
    /// `GameEventScriptHost.submitChangeRequest(_:sink:)`.
    ///
    /// - Parameters:
    ///   - request: The request.
    ///   - answer: The answer.
    func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer)
}

/// The writer's way to the owner of an external handle type that another host owns (specs/HostRuntime.md#change-requests):
/// a transaction block that changes the type sends its operations here as one change request, and the block's transaction
/// stays pending until `GameEventScriptHost.receiveChangeAnswer(_:reason:detail:conflicts:issues:)` settles it.
public protocol GesChangeRoute: AnyObject {
    /// Sends the operations of one committed block to the owner; called during the block's commit. The route may answer
    /// at once, during this call.
    ///
    /// - Parameters:
    ///   - transactionId: The writer's own transaction id of the block, which the answer names.
    ///   - key: The idempotency key of a `keyed by` block, a Text or an Int64 Number, which the request carries to the owner;
    ///     nil without a key.
    ///   - operations: The operations in block order.
    ///   - overwrite: Whether the block was a `transaction overwrite` block, whose operations carry no base.
    /// - Throws: Any error, which settles the transaction at once as rejected with `GesTransactionReason.unreachable`; a
    ///   `GesFatalRuntimeError` ends the frame.
    func send(_ transactionId: Int64, key: GesValue?, operations: [GesChangeOperation], overwrite: Bool) throws

    /// Asks the owner to compensate a request it applied after the writer had already settled the block as unreachable
    /// (specs/HostRuntime.md#compensation); called during `GameEventScriptHost.receiveChangeAnswer(_:reason:detail:conflicts:issues:)`.
    /// The owner's answer goes to `GameEventScriptHost.receiveCompensationAnswer(_:reason:)`; the compensation is sent once
    /// and not repeated.
    ///
    /// - Parameters:
    ///   - transactionId: The writer's own transaction id of the block, as `send(_:key:operations:overwrite:)` named it.
    ///   - typeName: The type of the request's first operation, whose way to the owner carries the compensation.
    /// - Throws: Any error, which reports the compensation as failed with `GesTransactionReason.unreachable`; a
    ///   `GesFatalRuntimeError` ends the frame.
    func compensate(_ transactionId: Int64, typeName: String) throws

    /// Asks the owner to keep the receiver's cache of a target current (specs/HostRuntime.md#subscriptions); called when the
    /// first instance of the host subscribes to the target.
    ///
    /// - Parameter target: The subscribed store, root or entry.
    /// - Returns: Whether the owner can be reached; false leaves the target unsubscribed.
    /// - Throws: Any error, which counts as false: the script's `subscribe` yields false and the host counts nothing; a
    ///   `GesFatalRuntimeError` ends the frame.
    func subscribe(_ target: GesSubscriptionTarget) throws -> Bool

    /// Whether `subscribe(_:)` would accept a target now, without asking the owner. A function call reads this answer and
    /// subscribes when it completes (specs/HostRuntime.md#what-a-call-holds). By default every target is accepted.
    ///
    /// - Parameter target: The store, root or entry.
    /// - Returns: Whether `subscribe(_:)` would return true.
    /// - Throws: Any error, which counts as false; a `GesFatalRuntimeError` ends the call.
    func canSubscribe(_ target: GesSubscriptionTarget) throws -> Bool

    /// Ends the subscription of a target (specs/HostRuntime.md#subscriptions); called when the last instance of the host that
    /// held it unsubscribes, is detached or fails its initialization, or the host is reset.
    ///
    /// - Parameter target: The target the route accepted in `subscribe(_:)`.
    /// - Throws: Any error, which is ignored: the target counts as ended. A `GesFatalRuntimeError` ends the frame, except
    ///   during a detach, which cannot fail.
    func unsubscribe(_ target: GesSubscriptionTarget) throws

    /// Tells whether the route keeps the whole store of a type current without a subscription of the host, as the static
    /// `subscribes` route of a network does (specs/Network.md#static-subscriptions); called when a script watches the cached
    /// type.
    ///
    /// - Parameters:
    ///   - typeName: The cached type the watch names.
    ///   - projection: The view the watch reads, as `readView(_:projection:)` gives it, without `:`; empty for the full state
    ///     and for a type without several views.
    /// - Returns: Whether the owner pushes every change of the view's store; such a store covers every watch of the view.
    /// - Throws: Any error, which counts as false; a `GesFatalRuntimeError` ends the handler.
    func subscribesStore(_ typeName: String, projection: String) throws -> Bool

    /// Tells whether the owner shares a type in several views (specs/Network.md#owns-blocks), so that the subscriptions,
    /// watches and changes of scripts name theirs. The default implementation returns false.
    ///
    /// - Parameter typeName: A type of this route, without `@`.
    /// - Returns: Whether the type has several views.
    /// - Throws: Any error, which counts as false; a `GesFatalRuntimeError` ends the handler.
    func hasViews(_ typeName: String) throws -> Bool

    /// Returns the view a handle of a type with several views reads (specs/Network.md#reading-handles); called when a script
    /// watches the cached type. The default implementation returns the projection itself.
    ///
    /// - Parameters:
    ///   - typeName: A type of this route, without `@`.
    ///   - projection: The handle's projection without `:`; empty for a handle without one.
    /// - Returns: The view's projection, empty for the full state, or nil when no view covers the handle.
    /// - Throws: Any error, which counts as no view; a `GesFatalRuntimeError` ends the handler.
    func readView(_ typeName: String, projection: String) throws -> String?
}

extension GesChangeRoute {
    /// The default: the route would accept every target.
    ///
    /// - Parameter target: Ignored.
    /// - Returns: Always true.
    public func canSubscribe(_ target: GesSubscriptionTarget) throws -> Bool { true }

    /// The default: the owner shares no type in several views.
    ///
    /// - Parameter typeName: Ignored.
    /// - Returns: Always false.
    public func hasViews(_ typeName: String) throws -> Bool { false }

    /// The default: every projection is a view of its own.
    ///
    /// - Parameters:
    ///   - typeName: Ignored.
    ///   - projection: The handle's projection without `:`.
    /// - Returns: The projection.
    public func readView(_ typeName: String, projection: String) throws -> String? { projection }
}

/// A writer's request that the owner undo a change request it applied (specs/HostRuntime.md#compensation), named by the
/// writer's party and its own transaction id.
public struct GesCompensationRequest: Sendable {
    /// The host-local party number of the writer.
    public let author: Int
    /// The writer's own transaction id of the request to compensate.
    public let transaction: Int64
    /// The type of the request's first operation, which routes the answer back to the writer.
    public let typeName: String
    /// The name of the projection of that operation's view, without `:`; empty for the full state.
    public let projection: String

    /// Creates a compensation request.
    ///
    /// - Parameters:
    ///   - author: The host-local party number of the writer; at least 1.
    ///   - transaction: The writer's own transaction id of the request to compensate; at least 1.
    ///   - typeName: The type of the request's first operation, which routes the answer back to the writer.
    ///   - projection: The name of the projection of that operation's view, without `:`; empty for the full state.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the author or transaction is less than 1.
    public init(author: Int, transaction: Int64, typeName: String, projection: String = "") throws(GesApiError) {
        if author < 1 { throw .invalidArgument("The author of a compensation is a party number of at least 1.") }
        if transaction < 1 { throw .invalidArgument("A transaction id is at least 1.") }
        self.author = author
        self.transaction = transaction
        self.typeName = typeName
        self.projection = projection
    }
}

/// Receives the owner's answer to a compensation request.
public protocol GesCompensationSink: AnyObject {
    /// Called once with the answer, during `GameEventScriptHost.executeFrame` or, when the owner cannot take the request,
    /// `GameEventScriptHost.compensateChangeRequest(_:sink:)`.
    ///
    /// - Parameters:
    ///   - request: The compensation request.
    ///   - reason: `GesTransactionReason.none` when the owner compensated every entry; otherwise
    ///     `GesTransactionReason.conflict`, `.expired`, `.notFound`, `.notCompensable`, `.ownerLimit` or `.unreachable`.
    func compensationAnswered(_ request: GesCompensationRequest, reason: GesTransactionReason)
}
