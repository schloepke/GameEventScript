// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The owner's checks of a change request as one pure function (specs/HostRuntime.md#change-checks): the route, the
/// overwrite rule, the replay of every operation with the comparison of its base, the merge-away of mismatched bases and
/// the field, type and record rules. An owner host runs the same checks on every request it decides; an embedding that
/// owns its state without a host calls this function and keeps what needs state itself.
public enum GesChangeCheck {
    /// Checks a change request against the committed entries the reader gives, as an owner host does before its native
    /// validators' result counts, its change request handlers run and it commits or proposes the request: it changes
    /// nothing and keeps nothing.
    ///
    /// The function reads each entry it changes once through its type's resolver, and the handles of a `removeAll`
    /// through `GesHandleResolver.handles(_:)`; a resolver that answers `notVisible`, does not enumerate, throws an
    /// ordinary error or gives an invalid answer rejects the request with `GesTransactionReason.sourceFailed`, as in an
    /// owner host. Conflicts never park, since parking writes the owner's `@Conflict` store; the caller keeps idempotency
    /// keys, rights, the decision, the commit and its log itself. The call allocates its result and a working set the size of the request.
    ///
    /// - Parameters:
    ///   - request: The request.
    ///   - reader: The caller's owned types and the resolvers of their committed entries.
    /// - Returns: The proposed state and changed fields of each entry the request changes, or the reason the checks
    ///   reject it with: `notOwned`, `overwriteForbidden`, `conflict`, `fieldRule`, `typeMismatch`, `indexOutOfBounds`,
    ///   `sourceFailed` or `severalSources`.
    /// - Throws: `GesApiError.invalidOperation` when the reader answers a type of another name; a `GesFatalRuntimeError`
    ///   that a resolver or an external getter raises.
    public static func check(_ request: GesChangeRequest, reader: any GesChangeReader) throws -> GesChangeCheckResult {
        if let refused = request.refused { return GesChangeCheckResult(reason: request.refusedReason, changes: [], issues: refused) }
        let storage = GesStorage(logCapacity: 1, clock: GesCallClock())
        var bindings: [String: GesHandleBinding] = [:]
        var unowned: Set<String> = []
        for operation in request.operations {
            let name = operation.typeName
            if bindings[name] != nil || unowned.contains(name) { continue }
            let type = reader.handleType(name)
            if let type, type.name != name { throw GesApiError.invalidOperation("The reader answered @\(type.name) for @\(name).") }
            // Only a type with state that the caller reads authoritatively is owned, as for a host.
            guard let type, type.hasState, !type.isInternal, storage.store(name) == nil else {
                unowned.insert(name)
                continue
            }
            let resolver = reader.resolver(for: type)
            if resolver.authority != .authoritative {
                unowned.insert(name)
                continue
            }
            _ = storage.declareExternal(type, resolver, false)
            bindings[name] = GesHandleBinding(type: type, resolver: resolver)
        }

        let checker = GesChangeChecker(storage, proposing: true)
        checker.bindings = bindings
        storage.begin()
        defer { storage.discard() }
        checker.route(request, [:])
        if !storage.rejected { try checker.check(request) }
        if storage.rejected || !checker.checkProposal(request) {
            return GesChangeCheckResult(reason: storage.rejection, changes: [], issues: storage.issues?.issues ?? [])
        }
        var staged: [(entry: GesHandle, current: GesValue, proposed: GesValue)] = []
        storage.collectChanges(&staged)
        let changes = staged.map {
            GesChangeEntry(entry: $0.entry, current: $0.current, proposed: $0.proposed, fields: GesChangeChecker.changedFields(request, $0.entry))
        }
        return GesChangeCheckResult(reason: .none, changes: changes, issues: [])
    }

    /// The state that operations on one missing entry create, normalized by the type's field rules; Nothing when they leave none
    /// or form no valid state, which the checks of the owner reject. Bases and the overwrite rule do not count here.
    /// - Parameters:
    ///   - type: The entry's type.
    ///   - operations: The operations of a request that name the entry, in request order.
    /// - Returns: The state, or Nothing.
    /// - Throws: A `GesFatalRuntimeError` that an external getter raises.
    @_spi(Network) public static func created(_ type: GesHandleType, _ operations: [GesChangeOperation]) throws -> GesValue {
        let storage = GesStorage(logCapacity: 1, clock: GesCallClock())
        let resolver = MissingResolver()
        _ = storage.declareExternal(type, resolver, false)
        let checker = GesChangeChecker(storage, proposing: true)
        checker.bindings = [type.name: GesHandleBinding(type: type, resolver: resolver)]
        storage.begin()
        defer { storage.discard() }
        try checker.create(operations)
        var staged: [(entry: GesHandle, current: GesValue, proposed: GesValue)] = []
        if !storage.rejected && storage.checkProposal() { storage.collectChanges(&staged) }
        return staged.first?.proposed ?? .nothing
    }

    /// The operation as a connection whose network trims its client's Texts takes it over (specs/Network.md#trimmed-text): with
    /// the Texts of its operand trimmed as the state's schema declares them at its place. The same operation when nothing
    /// changes, also for a verb without a Text operand and a place the state does not have, which the checks judge.
    /// - Parameters:
    ///   - type: The entry's type.
    ///   - operation: The received operation.
    /// - Returns: The operation to check.
    @_spi(Network) public static func trimmed(_ type: GesHandleType, _ operation: GesChangeOperation) -> GesChangeOperation {
        guard operation.verb == .set || operation.verb == .append, let state = type.resolved.state else { return operation }
        let path = operation.target
        let trimmed: GesValue?
        if path.isEntry {
            trimmed = GesChangeTrim.record(state, operation.operand)
        } else {
            var place: GesResolvedField?
            guard GesStatePlaces.missing(state, path, &place) == .none, let place else { return operation }
            let one = operation.verb == .append || path.endsInElement
            trimmed = one ? GesChangeTrim.element(place.alternatives, operation.operand) : GesChangeTrim.value(place.alternatives, operation.operand)
        }
        return trimmed.map { GesChangeOperation(operation, operand: $0) } ?? operation
    }

    // A store without entries.
    private final class MissingResolver: GesHandleResolver {
        func resolve(_ call: GesHandleResolveCall) throws { try call.setMissing() }

        func handles(_ root: GesHandle?) -> [GesHandle]? { [] }
    }
}

/// The caller's view of the state it owns, which `GesChangeCheck.check(_:reader:)` reads
/// (specs/HostRuntime.md#change-checks): the handle type of each name a request changes and the resolver of its committed
/// entries.
public protocol GesChangeReader {
    /// Gives the handle type the caller owns under a name; the check calls it once per name of a request.
    ///
    /// - Parameter typeName: The handle type name an operation changes, without `@`.
    /// - Returns: The type of that name, or nil when the caller does not own it, which rejects the request with
    ///   `GesTransactionReason.notOwned`; so does a type without state.
    func handleType(_ typeName: String) -> GesHandleType?

    /// Gives the resolver of an owned type's committed entries, as an owner registers it with
    /// `GesHostBuilder.withHandleResolver(_:for:)`; a resolver whose authority is a cache owns nothing and rejects the
    /// request with `GesTransactionReason.notOwned`.
    ///
    /// - Parameter type: A type `handleType(_:)` gave.
    /// - Returns: The resolver.
    func resolver(for type: GesHandleType) -> any GesHandleResolver
}

/// The result of `GesChangeCheck.check(_:reader:)`: what a request proposes, or why the checks reject it.
public struct GesChangeCheckResult {
    /// The reason the checks reject the request with; `GesTransactionReason.none` when it passes.
    public let reason: GesTransactionReason
    /// One change per entry the request changes, in the order of the first operation on it, with the state before the
    /// request, the proposed state normalized by the type's field rules and the changed field paths; empty when the checks
    /// reject the request or it changes nothing.
    public let changes: [GesChangeEntry]
    /// The issues of a rejection in ascending operation order (specs/HostRuntime.md#answer-issues), as an owner host's
    /// answer carries them: every conflicting operation for `GesTransactionReason.conflict`, every operation without a base
    /// for `GesTransactionReason.overwriteForbidden`, and the operation that breaks a field, type, list or record rule;
    /// empty when the request passes or the reason names no operation.
    public let issues: [GesChangeIssue]

    /// Whether the request passes the checks.
    public var accepted: Bool { reason == .none }
}
