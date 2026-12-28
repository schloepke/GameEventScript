// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// How a call of an exported function ended (specs/HostRuntime.md#function-calls).
public enum GesFunctionStatus: UInt8, Sendable {
    /// The function returned a value, which may be `nothing`; what it sent and changed counts.
    case completed = 0
    /// The function returned a failure; nothing it sent or changed counts.
    case failed = 1
    /// The commit at the end of a call through a host was refused; nothing counts. A call without a host never ends this way.
    case rejected = 2
    /// The step limit or another runtime limit ended the function; nothing counts.
    case limitReached = 3
    /// A runtime error ended the function; nothing counts.
    case faulted = 4
    /// The call is not allowed now and nothing ran.
    case refused = 5
}

/// What a call of an exported function gave. The result stays valid after further calls.
public struct GesFunctionResult {
    private let returned: GesValue
    /// How the call ended.
    public let status: GesFunctionStatus
    /// The diagnostic of a call that reached a limit, faulted or was refused; otherwise nil. Its symbol names a reached limit,
    /// such as `MaxExecutionSteps`.
    public let diagnostic: GesDiagnostic?
    /// The script steps the call executed.
    public let steps: Int
    /// Why the commit of a rejected call was refused: `GesTransactionReason.sourceFailed` or `GesTransactionReason.documentLimit`;
    /// otherwise `GesTransactionReason.none`.
    public let reason: GesTransactionReason

    init(_ status: GesFunctionStatus, _ returned: GesValue = .nothing, diagnostic: GesDiagnostic? = nil, steps: Int, reason: GesTransactionReason = .none) {
        self.returned = returned
        self.status = status
        self.diagnostic = diagnostic
        self.steps = steps
        self.reason = reason
    }

    /// Whether the function returned a value and what it sent and changed counts.
    public var isCompleted: Bool { status == .completed }

    /// The returned value of a completed call; otherwise `nothing`.
    public var value: GesValue { status == .completed ? returned : .nothing }

    /// The returned failure, with tag and details, of a failed call; otherwise `nothing`.
    public var failure: GesValue { status == .failed ? returned : .nothing }
}
