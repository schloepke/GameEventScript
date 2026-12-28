// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Outcome, work counters and optional diagnostic for a host pump call.
public struct GesExecutionResult: Sendable {
    /// Completion or failure classification for this operation.
    public let state: GesExecutionState
    /// Number of script bytecode instructions executed by this operation, including those beyond the frame's budget that
    /// ended a `transaction` block. Nothing of it is carried over to the next frame.
    public let executedOpcodes: Int
    /// Number of logical messages processed by this operation.
    public let processedMessages: Int
    /// Number of local emit operations observed during this operation.
    public let emittedMessages: Int
    /// Number of publish operations observed during this operation.
    public let publishedMessages: Int
    /// Failure context when supplied, otherwise nil.
    public let diagnostic: GesDiagnostic?
}
