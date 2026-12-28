// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A host-local loaded Program handle. Detachment is idempotent and does not revoke ordinary captured deliveries.
public final class GesProgramInstance {
    private weak var host: GameEventScriptHost?
    /// Stable registration identifier, unique within the owning host.
    public let registrationID: Int64
    let linked: GesLinkedProgram
    // The number of this load among those of the host, from 1.
    let loadPosition: Int64
    /// The immutable Program shared by this instance.
    public var program: GameEventScriptProgram { linked.program }
    /// Whether the owning host still registers this instance.
    public var isAttached: Bool { host?.isAttached(registrationID) ?? false }
    /// Nil while initialization is pending; retains its success or failure result after completion.
    public internal(set) var startResult: GesStartResult? { didSet { initializationFailed = startResult != nil && startResult?.state != .ready } }
    private(set) var initializationFailed = false
    // The sorted initialization handlers, which a host reset queues again; nil without an initialization handler.
    var initialization: ContiguousArray<GesSubscriptionEntry>?

    init(host: GameEventScriptHost, id: Int64, linked: GesLinkedProgram, loadPosition: Int64) {
        self.host = host
        registrationID = id
        self.linked = linked
        self.loadPosition = loadPosition
    }

    /// Removes this instance from future subscription snapshots. Returns true only when this call removed a
    /// registration.
    @discardableResult public func detach() -> Bool { host?.detach(registrationID) ?? false }

    /// Prepares a function the program exports for calls through the host, which may read and change its stores and send
    /// (specs/HostRuntime.md#function-calls-of-a-host). It can be called while the host is ready and executes nothing.
    ///
    /// Each call is one transaction: its changes, sends and subscriptions take effect together when it completes, or not at all.
    /// Preparing is allowed at any time. After ``detach()`` every call is refused. The function does not keep the host alive.
    ///
    /// - Parameters:
    ///   - name: The function's name.
    ///   - labels: The argument labels in order, `_` for a positional one.
    ///   - stepLimit: The positive number of steps a call may execute, or nil for `maxExecutionSteps` of the host's limits.
    ///   - seed: The seed of the function's random state, or nil to derive it from the host's seed, the position of this load and
    ///     the signature.
    /// - Returns: The prepared function.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for a step limit that is not positive, ``GesApiError/invalidOperation(_:)``
    ///   when the host no longer exists, or `GesDynamicLinkError` when the program exports no such function
    ///   (`link.missingExportedFunction`) or it needs more registers or call depth than the limits allow.
    public func prepareFunction(_ name: String, labels: [String] = [], stepLimit: Int? = nil, seed: Int64? = nil) throws -> GesPreparedFunction {
        guard let host else { throw GesApiError.invalidOperation("The host of this program no longer exists.") }
        return try host.prepareFunction(self, name, labels, stepLimit: stepLimit, seed: seed)
    }
}
