// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;

namespace GameEventScript.Api;

/// <summary>
/// What an exported function needs from the one that calls it (specs/ProgramModel.md#exported-functions). It covers the
/// function's script code and that of every function it calls, not what extension functions do.
/// </summary>
public enum GesFunctionNeeds : byte
{
    /// <summary>The function only computes: a <see cref="GesFunctionCaller"/> runs it with nothing else.</summary>
    Nothing = 0,
    /// <summary>The function sends with <c>emit</c> or <c>publish</c> at once: a call without a host needs a receiver.</summary>
    Context = 1,
    /// <summary>The function uses what only a host has, such as stores, transactions, handles' states, timers or its library.</summary>
    Host = 2
}

/// <summary>The kinds of causes why an exported function needs a context or a host.</summary>
public enum GesFunctionNeedsCause : byte
{
    /// <summary>An <c>emit</c> or <c>publish</c> without a delay, a name or a condition; the only cause that needs just a context.</summary>
    Send = 0,
    /// <summary>A send with a delay.</summary>
    DelayedSend = 1,
    /// <summary>A send with a name.</summary>
    NamedSend = 2,
    /// <summary>A send that waits for a condition.</summary>
    DeferredSend = 3,
    /// <summary>A <c>cancel</c>.</summary>
    Cancel = 4,
    /// <summary>A <c>subscribe</c> or <c>unsubscribe</c>.</summary>
    Subscription = 5,
    /// <summary>A <c>transaction</c> block.</summary>
    Transaction = 6,
    /// <summary>A read of a store, such as its count, keys, values or entries.</summary>
    StoreRead = 7,
    /// <summary>A read of the state or of the resolver of the object a handle names.</summary>
    HandleRead = 8,
    /// <summary>A call of the library of GES, <c>:host.…</c>, which also gives the wall clock.</summary>
    HostExtension = 9
}

/// <summary>The first cause why an exported function needs a context or a host, in the order of the code it runs.</summary>
public sealed class GesFunctionNeedsReason
{
    private readonly GameEventScriptProgram _program;

    internal GesFunctionNeedsReason(GameEventScriptProgram program, GesFunctionNeedsCause cause, ushort codeAddress, string? symbol)
    {
        _program = program;
        Cause = cause;
        CodeAddress = codeAddress;
        Symbol = symbol;
    }

    /// <summary>Gets the kind of the cause.</summary>
    public GesFunctionNeedsCause Cause { get; }

    /// <summary>Gets the address of the causing instruction, which may belong to a function the exported one calls.</summary>
    public ushort CodeAddress { get; }

    /// <summary>
    /// Gets what the cause names: the message of a send, the type of a store with <c>@</c>, the member read through a handle or the
    /// signature of a library call; <see langword="null"/> when it names nothing.
    /// </summary>
    public string? Symbol { get; }

    /// <summary>Gets the place in the source, or <see langword="null"/> when the program has no SourceMap that covers it.</summary>
    public GesSourceLocation? SourceLocation => Runtime.Vm.GesSourceCallSites.LocateAddress(_program, CodeAddress);

    /// <summary>Describes the cause for messages; the text is not a portable comparison value.</summary>
    /// <returns>The cause with its symbol and place.</returns>
    public override string ToString()
    {
        var what = Cause switch
        {
            GesFunctionNeedsCause.Send => "a send",
            GesFunctionNeedsCause.DelayedSend => "a delayed send",
            GesFunctionNeedsCause.NamedSend => "a named send",
            GesFunctionNeedsCause.DeferredSend => "a deferred send",
            GesFunctionNeedsCause.Cancel => "a cancel",
            GesFunctionNeedsCause.Subscription => "a subscription",
            GesFunctionNeedsCause.Transaction => "a transaction",
            GesFunctionNeedsCause.StoreRead => "a store read",
            GesFunctionNeedsCause.HandleRead => "a read through a handle",
            _ => "a call of the host library"
        };
        if (Symbol is not null) what += " of " + Symbol;
        return SourceLocation is { Line: { } line } location
            ? what + " at " + location.SourceName + ":" + line.ToString(System.Globalization.CultureInfo.InvariantCulture) +
              (location.Column is { } column ? ":" + column.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")
            : what;
    }
}

/// <summary>
/// A function a program exports to the application with <c>export function</c>, as <see cref="GameEventScriptProgram.ExportedFunctions"/>
/// lists it. What it needs is derived from its code and never stored in a <c>.gesb</c> file.
/// </summary>
public sealed class GesExportedFunction
{
    private readonly GesFunctionNeedsAnalysis _analysis;
    private readonly int _routine;
    private IReadOnlyList<GesExtensionReference>? _extensionCalls;

    internal GesExportedFunction(GesFunctionNeedsAnalysis analysis, int routine, string name, string[] labels, GesBindingSegment.Entry binding, GesFunctionNeeds needs, GesFunctionNeedsReason? reason)
    {
        _analysis = analysis;
        _routine = routine;
        Name = name;
        Labels = GesReadOnlyArray<string>.FromOwnedArray(labels);
        SignatureId = name + "(" + string.Join(",", labels) + ")";
        Binding = binding;
        Needs = needs;
        NeedsReason = reason;
    }

    /// <summary>Gets the function's name.</summary>
    public string Name { get; }

    /// <summary>Gets the argument labels in order, <c>_</c> for a positional one.</summary>
    public IReadOnlyList<string> Labels { get; }

    /// <summary>Gets the canonical identity <c>name(label,...)</c>.</summary>
    public string SignatureId { get; }

    /// <summary>Gets what a call needs besides the program.</summary>
    public GesFunctionNeeds Needs { get; }

    /// <summary>Gets the first cause of <see cref="Needs"/>, or <see langword="null"/> when the function needs nothing.</summary>
    public GesFunctionNeedsReason? NeedsReason { get; }

    /// <summary>
    /// Gets the extension functions the function reaches, itself or through functions it calls, in the program's binding order.
    /// <see cref="Needs"/> says nothing about what their native code does.
    /// </summary>
    public IReadOnlyList<GesExtensionReference> ExtensionCalls => _extensionCalls ??= _analysis.ExtensionCalls(_routine);

    // The entry point with its resource requirements.
    internal GesBindingSegment.Entry Binding { get; }

    // The IDs of the extension and external type bindings the function reaches, in ascending order.
    internal List<ushort> ReachedBinds(GesBinaryBindKind kind) => _analysis.ReachedBinds(_routine, kind);

    /// <summary>Returns the signature.</summary>
    /// <returns><see cref="SignatureId"/>.</returns>
    public override string ToString() => SignatureId;
}
