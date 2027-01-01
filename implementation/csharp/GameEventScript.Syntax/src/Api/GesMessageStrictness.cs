// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>
/// How <see cref="GesScriptValidator.WithMessageStrictness"/> judges handlers that no message reaches and sends that nothing takes
/// (specs/Language.md#message-checks).
/// </summary>
public enum GesMessageStrictness
{
    /// <summary>They are not looked for.</summary>
    Off,

    /// <summary>
    /// Each is a warning, the default. No handler is judged in a program where a message may arise that stands nowhere in its sources.
    /// </summary>
    Warn,

    /// <summary>
    /// Each is an error, handlers are judged in every program, and a send whose message the compiler cannot tell is the warning
    /// <see cref="GesDiagnosticCodes.ValidateUnfollowedSend"/>.
    /// </summary>
    Error
}
