// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>How a call of an exported function ended (specs/HostRuntime.md#function-calls).</summary>
public enum GesFunctionStatus : byte
{
    /// <summary>The function returned a value, which may be <c>nothing</c>; what it sent and changed counts.</summary>
    Completed = 0,
    /// <summary>The function returned a failure; nothing it sent or changed counts.</summary>
    Failed = 1,
    /// <summary>The commit at the end of a call through a host was refused; nothing counts. A call without a host never ends this way.</summary>
    Rejected = 2,
    /// <summary>The step limit or another runtime limit ended the function; nothing counts.</summary>
    LimitReached = 3,
    /// <summary>A runtime error ended the function; nothing counts.</summary>
    Faulted = 4,
    /// <summary>The call is not allowed now and nothing ran.</summary>
    Refused = 5
}

/// <summary>
/// What a call of an exported function gave. The result stays valid after further calls. Its default is a completed call that
/// returned <c>nothing</c>.
/// </summary>
public readonly struct GesFunctionResult
{
    private readonly GesValue _value;

    internal GesFunctionResult(GesFunctionStatus status, in GesValue value, GesDiagnostic? diagnostic, int steps, GesTransactionReason reason = GesTransactionReason.None)
    {
        Reason = reason;
        _value = value;
        Diagnostic = diagnostic;
        Steps = steps;
        Status = status;
    }

    /// <summary>Gets how the call ended.</summary>
    public GesFunctionStatus Status { get; }

    /// <summary>Gets whether the function returned a value and what it sent and changed counts.</summary>
    public bool IsCompleted => Status == GesFunctionStatus.Completed;

    /// <summary>Gets the returned value of a completed call; otherwise <c>nothing</c>.</summary>
    public GesValue Value => Status == GesFunctionStatus.Completed ? _value : default;

    /// <summary>Gets the returned failure, with tag and details, of a failed call; otherwise <c>nothing</c>.</summary>
    public GesValue Failure => Status == GesFunctionStatus.Failed ? _value : default;

    /// <summary>
    /// Gets the diagnostic of a call that reached a limit, faulted or was refused; otherwise <see langword="null"/>. Its symbol
    /// names a reached limit, such as <c>MaxExecutionSteps</c>.
    /// </summary>
    public GesDiagnostic? Diagnostic { get; }

    /// <summary>
    /// Gets why the commit of a rejected call was refused: <see cref="GesTransactionReason.SourceFailed"/> or
    /// <see cref="GesTransactionReason.DocumentLimit"/>; otherwise <see cref="GesTransactionReason.None"/>.
    /// </summary>
    public GesTransactionReason Reason { get; }

    /// <summary>Gets the script steps the call executed, at most <see cref="int.MaxValue"/>.</summary>
    public int Steps { get; }
}
