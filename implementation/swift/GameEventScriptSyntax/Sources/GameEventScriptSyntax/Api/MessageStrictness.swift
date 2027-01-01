// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// How `GesScriptValidator.withMessageStrictness(_:)` judges handlers that no message reaches and sends that nothing takes
/// (specs/Language.md#message-checks).
public enum GesMessageStrictness: Sendable {
    /// They are not looked for.
    case off
    /// Each is a warning, the default. No handler is judged in a program where a message may arise that stands nowhere in its sources.
    case warn
    /// Each is an error, handlers are judged in every program, and a send whose message the compiler cannot tell is the warning
    /// `validate.unfollowedSend`.
    case error
}
