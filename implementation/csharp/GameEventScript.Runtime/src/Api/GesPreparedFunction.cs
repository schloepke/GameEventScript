// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

/// <summary>
/// An exported function ready to be called many times. After its first calls, calls whose values need no storage allocate
/// nothing. It stays usable after every status and keeps its own random state and arguments.
/// </summary>
/// <remarks>
/// A call that does not complete changes and sends nothing. Nothing of a call stays referenced after it, except the values in
/// <see cref="Arguments"/>. A call from inside a call of the same caller, by an extension or a receiver, is refused, and so is a
/// call of a function a host prepared while that host runs, starts or calls the application
/// (specs/HostRuntime.md#function-calls-of-a-host).
/// </remarks>
public sealed class GesPreparedFunction
{
    private readonly GesLinkedProgram _linked;
    private readonly GesFunctionMachine _machine;
    // Holds the messages of a call without a host; a host holds those of its calls itself.
    private readonly GesFunctionSends? _sends;
    // Set for a function a host prepared: the loaded program it belongs to, and its random state as it starts and after which
    // reset of the host it began.
    private readonly GameEventScriptHost? _host;
    private readonly GesProgramInstance? _instance;
    private readonly GesRandomGenerator.State _initialRandom;
    private int _randomEpoch;
    private readonly GesContext _context;
    private readonly int _stepLimit;
    private readonly int _argumentCount;
    private readonly ushort _entryAddress;
    private GesDiagnostic? _busy;
    private GesDiagnostic? _withoutContext;
    private GesDiagnostic? _notReady;

    internal GesPreparedFunction(GesExportedFunction function, GameEventScriptHost host, GesProgramInstance instance, GesFunctionMachine machine, GesContext context, int stepLimit, int randomEpoch)
        : this(function, instance.LinkedProgram, machine, null, context, stepLimit)
    {
        _host = host;
        _instance = instance;
        _initialRandom = context.Random.CaptureState();
        _randomEpoch = randomEpoch;
    }

    internal GesPreparedFunction(GesExportedFunction function, GesLinkedProgram linked, GesFunctionMachine machine, GesFunctionSends? sends, GesContext context, int stepLimit)
    {
        Function = function;
        Arguments = new GesFunctionArguments(function.Labels.Count);
        _linked = linked;
        _machine = machine;
        _sends = sends;
        _context = context;
        _stepLimit = stepLimit;
        _argumentCount = function.Labels.Count;
        _entryAddress = function.Binding.EntryAddress;
    }

    /// <summary>Gets the function with its name, labels and needs.</summary>
    public GesExportedFunction Function { get; }

    /// <summary>
    /// Gets the arguments that <see cref="CallWithArguments"/> passes. They keep their values between calls, so a caller sets
    /// only those that change.
    /// </summary>
    public GesFunctionArguments Arguments { get; }

    /// <summary>Calls the function with no arguments.</summary>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(0, stepLimit, context, out var refused)) return refused;
        return Run(stepLimit);
    }

    /// <summary>Calls the function with one argument.</summary>
    /// <param name="first">The first argument.</param>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(in GesValue first, int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(1, stepLimit, context, out var refused)) return refused;
        Set(0, in first);
        return Run(stepLimit);
    }

    /// <summary>Calls the function with two arguments.</summary>
    /// <param name="first">The first argument.</param>
    /// <param name="second">The second argument.</param>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(in GesValue first, in GesValue second, int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(2, stepLimit, context, out var refused)) return refused;
        Set(0, in first);
        Set(1, in second);
        return Run(stepLimit);
    }

    /// <summary>Calls the function with three arguments.</summary>
    /// <param name="first">The first argument.</param>
    /// <param name="second">The second argument.</param>
    /// <param name="third">The third argument.</param>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(in GesValue first, in GesValue second, in GesValue third, int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(3, stepLimit, context, out var refused)) return refused;
        Set(0, in first);
        Set(1, in second);
        Set(2, in third);
        return Run(stepLimit);
    }

    /// <summary>Calls the function with four arguments.</summary>
    /// <param name="first">The first argument.</param>
    /// <param name="second">The second argument.</param>
    /// <param name="third">The third argument.</param>
    /// <param name="fourth">The fourth argument.</param>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(in GesValue first, in GesValue second, in GesValue third, in GesValue fourth, int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(4, stepLimit, context, out var refused)) return refused;
        Set(0, in first);
        Set(1, in second);
        Set(2, in third);
        Set(3, in fourth);
        return Run(stepLimit);
    }

    /// <summary>Calls the function with five arguments.</summary>
    /// <param name="first">The first argument.</param>
    /// <param name="second">The second argument.</param>
    /// <param name="third">The third argument.</param>
    /// <param name="fourth">The fourth argument.</param>
    /// <param name="fifth">The fifth argument.</param>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(in GesValue first, in GesValue second, in GesValue third, in GesValue fourth, in GesValue fifth, int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(5, stepLimit, context, out var refused)) return refused;
        Set(0, in first);
        Set(1, in second);
        Set(2, in third);
        Set(3, in fourth);
        Set(4, in fifth);
        return Run(stepLimit);
    }

    /// <summary>Calls the function with six arguments.</summary>
    /// <param name="first">The first argument.</param>
    /// <param name="second">The second argument.</param>
    /// <param name="third">The third argument.</param>
    /// <param name="fourth">The fourth argument.</param>
    /// <param name="fifth">The fifth argument.</param>
    /// <param name="sixth">The sixth argument.</param>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">The function has another number of arguments, or a host prepared it and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult Call(in GesValue first, in GesValue second, in GesValue third, in GesValue fourth, in GesValue fifth, in GesValue sixth, int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(6, stepLimit, context, out var refused)) return refused;
        Set(0, in first);
        Set(1, in second);
        Set(2, in third);
        Set(3, in fourth);
        Set(4, in fifth);
        Set(5, in sixth);
        return Run(stepLimit);
    }

    /// <summary>Calls the function with the values in <see cref="Arguments"/>, for any number of arguments.</summary>
    /// <param name="stepLimit">The positive number of steps this call may execute, or <see langword="null"/> for the limit it was prepared with.</param>
    /// <param name="context">Takes the messages of this call, or <see langword="null"/> for a function that sends none or that a host prepared.</param>
    /// <returns>The status and what the function returned.</returns>
    /// <exception cref="ArgumentException">A host prepared the function and <paramref name="context"/> is given.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepLimit"/> is not positive.</exception>
    /// <exception cref="GesWireException">An argument contains a handle that carries a ref (<c>wire.unresolvedRef</c>).</exception>
    public GesFunctionResult CallWithArguments(int? stepLimit = null, IGesMessageReceiver? context = null)
    {
        if (!Begin(_argumentCount, stepLimit, context, out var refused)) return refused;
        var values = Arguments.Values;
        for (var index = 0; index < values.Length; index++) Set(index, in values[index]);
        return Run(stepLimit);
    }

    internal GesProgramInstance Instance => _instance!;

    internal string? ProgramName => _linked.Program.ModuleName;

    internal GesContext Context => _context;

    private bool Begin(int count, int? stepLimit, IGesMessageReceiver? context, out GesFunctionResult refused)
    {
        if (count != _argumentCount) throw new ArgumentException($"{Function.SignatureId} takes {_argumentCount} arguments, not {count}.");
        if (stepLimit <= 0) throw new ArgumentOutOfRangeException(nameof(stepLimit), "A step limit is positive.");
        if (_host is { } host) return BeginOnHost(host, count, context, out refused);
        if (_machine.IsBusy)
        {
            refused = new(GesFunctionStatus.Refused, default, _busy ??= Diagnostic(GesDiagnosticCodes.RuntimeFunctionBusy, "The caller is running another call."), 0);
            return false;
        }

        if (context is null && Function.Needs == GesFunctionNeeds.Context)
        {
            refused = new(GesFunctionStatus.Refused, default,
                _withoutContext ??= Diagnostic(GesDiagnosticCodes.RuntimeFunctionWithoutContext, $"The function needs a context for {Function.NeedsReason}.") with { SourceLocation = Function.NeedsReason!.SourceLocation }, 0);
            return false;
        }

        refused = default;
        _machine.Vm.BeginFunction(_linked, _entryAddress, Function.SignatureId, count, _context);
        _sends!.Begin(context);
        return true;
    }

    private bool BeginOnHost(GameEventScriptHost host, int count, IGesMessageReceiver? context, out GesFunctionResult refused)
    {
        if (context is not null) throw new ArgumentException("A function of a host sends into its host.", nameof(context));
        if (!host.TakesCall(_instance!, out var isBusy))
        {
            refused = new(GesFunctionStatus.Refused, default, isBusy
                ? _busy ??= Diagnostic(GesDiagnosticCodes.RuntimeFunctionBusy, "The host is running.")
                : _notReady ??= Diagnostic(GesDiagnosticCodes.RuntimeFunctionNotReady, "The host has not started or the program is not initialized or detached."), 0);
            return false;
        }

        if (_randomEpoch != host.ResetCount)
        {
            _randomEpoch = host.ResetCount;
            _context.Random.RestoreState(in _initialRandom);
        }

        refused = default;
        _machine.Vm.BeginFunction(_linked, _entryAddress, Function.SignatureId, count, _context);
        return true;
    }

    private void Set(int index, in GesValue value)
    {
        if (value.MayHoldHandle && GesHandleStates.HoldsRef(value))
        {
            _machine.Vm.EndFunction();
            _sends?.End();
            throw GesHandleStates.UnresolvedRef(Function.Name + "." + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        _machine.Vm.SetArgument(index, in value, _context.RuntimeBudget);
    }

    private GesFunctionResult Run(int? stepLimit)
    {
        if (_host is { } host) return host.RunCall(this, _machine.Vm, stepLimit ?? _stepLimit);
        var vm = _machine.Vm;
        var context = _context;
        var budget = context.RuntimeBudget;
        _machine.IsBusy = true;
        try
        {
            var boundary = context.BeginCall(stepLimit ?? _stepLimit);
            long steps = 0;
            while (vm.State == GesVirtualMachine.StateValue.Processing && !budget.IsExhausted) steps += vm.RunSlice(context, int.MaxValue);
            var executed = (int)Math.Min(steps, int.MaxValue);
            var randomFault = context.EndRandomBoundary(boundary);
            if (vm.State != GesVirtualMachine.StateValue.Finished || budget.IsExhausted || randomFault != GesRandomGenerator.ScopeBoundaryFault.None) return Undone(vm, budget, randomFault, executed);
            var value = vm.EndFunction();
            if (value.IsFailure) return new(GesFunctionStatus.Failed, in value, null, executed);
            // The machine is ready again, but a call from a receiver would mix its messages with those still to come.
            if (_sends!.Count > 0) _sends.Release();
            return new(GesFunctionStatus.Completed, in value, null, executed);
        }
        finally
        {
            if (vm.State != GesVirtualMachine.StateValue.Ready) vm.EndFunction();
            _sends!.End();
            _machine.IsBusy = false;
        }
    }

    // An error counts before a limit, and either before an unbalanced random scope, which they cause themselves.
    internal GesFunctionResult Undone(GesVirtualMachine vm, GesRuntimeBudget budget, GesRandomGenerator.ScopeBoundaryFault randomFault, int steps)
    {
        if (vm.State == GesVirtualMachine.StateValue.Error)
            return new(GesFunctionStatus.Faulted, default, vm.ErrorDiagnostic, steps);
        if (budget.IsExhausted)
            return new(GesFunctionStatus.LimitReached, default, Diagnostic(GesDiagnosticCodes.RuntimeFunctionLimitReached, budget.ExhaustedDetail, budget.ExhaustedLimit), steps);
        return new(GesFunctionStatus.Faulted, default, randomFault == GesRandomGenerator.ScopeBoundaryFault.BoundaryUnderflow
            ? Diagnostic(GesDiagnosticCodes.RuntimeRandomStackUnderflow, "Random scope pop crossed the boundary of the call.")
            : Diagnostic(GesDiagnosticCodes.RuntimeRandomScopeImbalance, "Random scopes were not balanced when the function returned."), steps);
    }

    private GesDiagnostic Diagnostic(string code, string message, string? symbol = null)
        => new(GesDiagnosticPhase.Runtime, code, message, symbol ?? Function.SignatureId, ProgramName: _linked.Program.ModuleName, HandlerName: Function.SignatureId);
}

/// <summary>The arguments of a prepared function in the order of its labels. All are <c>nothing</c> at first.</summary>
public sealed class GesFunctionArguments
{
    internal GesFunctionArguments(int count) => Values = count == 0 ? [] : new GesValue[count];

    internal GesValue[] Values { get; }

    /// <summary>Gets the number of arguments the function takes.</summary>
    public int Count => Values.Length;

    /// <summary>Gets or sets an argument, which keeps its value until it is replaced or cleared.</summary>
    /// <param name="index">The position, from 0.</param>
    /// <exception cref="IndexOutOfRangeException">The function has no argument at the position.</exception>
    public GesValue this[int index]
    {
        get => Values[index];
        set => Values[index] = value;
    }

    /// <summary>Sets every argument to <c>nothing</c> and so releases what the values held.</summary>
    public void Clear() => Array.Clear(Values, 0, Values.Length);
}
