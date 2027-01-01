// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Api;

/// <summary>
/// Resolves the host's extension functions for the extension imports of a Program while <c>Host.Load</c> links
/// it; it is not consulted per invocation.
/// </summary>
public interface IGesExtensionRegistry
{
    /// <summary>
    /// Returns the function bound to an exact extension reference. Equal references must resolve consistently
    /// during one load, independent of culture.
    /// </summary>
    /// <param name="reference">The normalized extension name, function name and argument labels of the import.</param>
    /// <returns>The function, or <see langword="null"/> when none is registered; absence fails the link.</returns>
    IGesExtensionFunction? Resolve(GesExtensionReference reference);

    /// <summary>
    /// Gets the references of all functions the registry resolves, in no particular order, or <see langword="null"/>, the default,
    /// when it cannot list them. Only <see cref="GesRegistryChecks.CheckExtensions"/> reads it, never a load or a call.
    /// </summary>
    /// <remarks>
    /// A registry in front of another one lists the members of both, or gives <see langword="null"/> when the other cannot list its
    /// own. An implementation needs exactly this type: a property of another one leaves the default in place.
    /// </remarks>
    IReadOnlyList<GesExtensionReference>? References => null;
}

/// <summary>
/// Synchronous host callback that implements one extension function.
/// </summary>
public interface IGesExtensionFunction
{
    /// <summary>
    /// Reads the borrowed arguments and sets the result on the call. Setting no result yields Nothing. The call,
    /// its arguments and context must not be retained after returning. The runtime restores the random boundary
    /// afterwards and classifies thrown exceptions, such as <see cref="GesExtensionFaultException"/>.
    /// </summary>
    /// <param name="call">The reusable call holding the arguments and receiving the result.</param>
    void Invoke(GesExtensionCall call);
}

internal sealed class GesEmptyExtensionRegistry : IGesExtensionRegistry
{
    public static readonly GesEmptyExtensionRegistry Instance = new();

    private GesEmptyExtensionRegistry()
    {
    }

    public IGesExtensionFunction? Resolve(GesExtensionReference reference) => null;

    public IReadOnlyList<GesExtensionReference>? References => [];
}

/// <summary>
/// Reusable call-scoped adapter passed to <see cref="IGesExtensionFunction.Invoke"/>: it lends the arguments, the
/// host context and its random generator, and receives one result. The last setter call before the callback
/// returns decides the result; without one the result is Nothing. The call must not be retained.
/// </summary>
public sealed class GesExtensionCall
{
    private GesContext? _context;
    private GesValueArguments _arguments = GesValueArguments.Empty;
    private Runtime.Vm.GesVirtualMachine? _vm;
    private ushort _destinationRegister;
    private GesValue _result;
    private bool _hasResult;

    /// <summary>
    /// Creates an inactive call without context; the runtime supplies context and arguments before each invocation.
    /// </summary>
    public GesExtensionCall()
    {
    }

    /// <summary>
    /// Creates a call bound to a context and without arguments, for invoking a function outside a host.
    /// </summary>
    /// <param name="context">The context the function reads.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public GesExtensionCall(GesContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>
    /// Gets the context of the host running the call.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call has no context.</exception>
    public GesContext Context => _context ?? throw new InvalidOperationException("Extension context is not initialized.");

    /// <summary>
    /// Gets the private random generator of the host running the call.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call has no context.</exception>
    public GesRandomGenerator Random => Context.Random;

    /// <summary>
    /// Gets the runtime limits of the host running the call.
    /// </summary>
    /// <exception cref="InvalidOperationException">The call has no context.</exception>
    public GesRuntimeLimits RuntimeLimits => Context.RuntimeLimits;

    /// <summary>
    /// Gets the borrowed arguments in call order, valid only during the invocation.
    /// </summary>
    public GesValueArguments Arguments => _arguments;

    /// <summary>
    /// Gets the result set so far, or Nothing when no result was set.
    /// </summary>
    public GesValue Result => _hasResult ? _result : GesValue.GesNothing();

    internal bool HasResult => _hasResult;

    internal void BeginCall(Runtime.Vm.GesVirtualMachine vm, ushort destinationRegister, GesContext context, GesValueArguments arguments)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _destinationRegister = destinationRegister;
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _arguments = arguments;
        _result = default;
        _hasResult = false;
    }

    internal void EndCall()
    {
        _vm?.EndExtensionCall();
        _vm = null;
        _destinationRegister = 0;
        _arguments = GesValueArguments.Empty;
        _result = default;
        _hasResult = false;
    }

    /// <summary>
    /// Sets the result to Nothing.
    /// </summary>
    public void SetNothing() => SetValue(GesValue.GesNothing());

    /// <summary>
    /// Sets the result to a failure: a Nothing that carries a reason (specs/Language.md#failures).
    /// </summary>
    /// <param name="tag">The reason's tag name without the leading <c>#</c>.</param>
    /// <param name="details">A Map or a Record with details, or Nothing for none.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tag"/> is no tag name, or <paramref name="details"/> is
    /// neither a Map, a Record nor Nothing.</exception>
    public void SetFailure(string tag, GesValue details = default) => SetValue(GesValue.Failure(tag, details));

    /// <summary>
    /// Sets the result to the supplied value.
    /// </summary>
    /// <param name="value">The result value.</param>
    public void SetValue(GesValue value)
    {
        _hasResult = true;
        _result = value;
    }

    /// <summary>
    /// Sets a Boolean result.
    /// </summary>
    /// <param name="value">The result value.</param>
    public void SetBoolean(bool value)
    {
        _hasResult = true;
        _result = GesValue.GesBoolean(value);
    }

    /// <summary>
    /// Sets an exact Int64 Number result, a Quantity when a unit is given.
    /// </summary>
    /// <param name="value">The integer value.</param>
    /// <param name="unit">The unit; <see cref="GesQuantityUnit.UnitNone"/> for a plain Number.</param>
    public void SetInteger(long value, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        _hasResult = true;
        _result = GesValue.GesInteger(value, unit);
    }

    /// <summary>
    /// Sets a Number result through the canonical numeric factory: NaN becomes Nothing, and an integral value
    /// that fits Int64 is stored as an integer.
    /// </summary>
    /// <param name="value">The binary64 value.</param>
    /// <param name="unit">The unit; <see cref="GesQuantityUnit.UnitNone"/> for a plain Number.</param>
    public void SetFloat(double value, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        _hasResult = true;
        _result = GesValue.GesFloat(value, unit);
    }

    /// <summary>
    /// Sets a Percentage result from a ratio.
    /// </summary>
    /// <param name="ratio">The ratio, where 1 represents 100%.</param>
    public void SetPercentage(double ratio)
    {
        _hasResult = true;
        _result = GesValue.GesPercentage(ratio);
    }

    /// <summary>
    /// Sets a verbatim Text result.
    /// </summary>
    /// <param name="text">The text; <see langword="null"/> becomes the empty Text.</param>
    /// <exception cref="ArgumentException"><paramref name="text"/> is not valid Unicode.</exception>
    public void SetText(string text)
    {
        _hasResult = true;
        _result = GesValue.GesText(text);
    }

    /// <summary>
    /// Sets a Tag result from a bare name without <c>#</c>.
    /// </summary>
    /// <param name="tag">The tag name in the portable ASCII name grammar.</param>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not a valid tag name.</exception>
    public void SetTag(string tag)
    {
        _hasResult = true;
        _result = GesValue.GesTag(tag);
    }
}
