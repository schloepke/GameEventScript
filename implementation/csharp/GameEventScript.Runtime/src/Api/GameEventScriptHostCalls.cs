// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Api;

// Calls of exported functions through the host (specs/HostRuntime.md#function-calls-of-a-host). A call runs on a machine of its
// own beside that of the handlers, one of which may be paused, and is one transaction: what it changes, sends and sets counts
// from its end on or not at all.
public sealed partial class GameEventScriptHost
{
    private GesFunctionMachine? _functions;

    // The running call, from its start until everything it held is released, and the handler's state it stands in front of.
    private GesPreparedFunction? _call;

    // The monotonic clock as the call read it when it began.
    private long _callClock;
    private bool _hasCallClock;

    // The random states of functions that are given no seed derive from this one: the host's seed, or a random one.
    private long? _functionSeed;

    // The number of programs loaded so far, which gives each its load position.
    private long _loads;

    // Counts operations outside a pump that call the application while the host cannot run a function: reading resolved arguments,
    // printing, loading, answers to changes.
    private int _operationDepth;

    // How often the host was reset; a prepared function begins its random state anew after each.
    internal int ResetCount { get; private set; }

    internal long? FunctionSeed { init => _functionSeed = value; }

    internal GesPreparedFunction PrepareFunction(GesProgramInstance instance, string name, IReadOnlyList<string?>? labels, int? stepLimit, long? seed)
    {
        _ = name ?? throw new ArgumentNullException(nameof(name));
        if (stepLimit <= 0) throw new ArgumentOutOfRangeException(nameof(stepLimit), "A step limit is positive.");
        var function = GesFunctionCaller.Find(instance.Program, name, labels);
        GesFunctionCaller.CheckLimits(instance.Program, function, _limits);
        var machine = _functions ??= new GesFunctionMachine(_limits, HandleCache, ModelChecks);
        // While a call runs the machine grows on demand instead.
        if (_call is null) machine.Vm.PrepareCapacity(function.Binding.RequiredRegisterCount);
        var derived = seed is { } given
            ? GesFunctionCaller.FunctionSeed(given, function.SignatureId)
            : GesFunctionCaller.FunctionSeed(_functionSeed ??= GesRandomGenerator.RandomSeed(), function.SignatureId, instance.LoadPosition);
        var random = GesRandomGenerator.FromSeedForHost(derived, _limits.MaxRandomScopeDepth);
        return new GesPreparedFunction(function, this, instance, machine, new GesContext(this, _context, random), stepLimit ?? Math.Max(0, _limits.MaxExecutionSteps), ResetCount);
    }

    // Whether a call may run now. A block is open here only after an exception of an observer left a frame inside it; the next
    // frame or a reset ends it.
    internal bool TakesCall(GesProgramInstance instance, out bool isBusy)
    {
        isBusy = _pumping || _starting || _executingScript || _callbackDepth > 0 || _operationDepth > 0 || Storage.InBlock;
        return !isBusy && IsReady && instance.StartResult is { State: GesStartState.Ready } && IsInstanceAttached(instance.RegistrationId);
    }

    internal GesFunctionResult RunCall(GesPreparedFunction call, GesVirtualMachine vm, int stepLimit)
    {
        var context = call.Context;
        var budget = context.RuntimeBudget;
        var usesHost = call.Function.Needs == GesFunctionNeeds.Host;
        var (handler, handlerFailed, initialization, wallReading, wallRead) = (_activeHandler, _activeHandlerFailed, _initializationInstance, _wallReading, _wallRead);
        _activeHandler = null;
        _initializationInstance = null;
        // Everything that must not happen while the host runs is refused as in a frame.
        _pumping = true;
        _executingScript = true;
        _call = call;
        _context.RuntimeBudget.RunningCall = budget;
        try
        {
            if (usesHost)
            {
                _callClock = _clock.ElapsedMicroseconds;
                _hasCallClock = true;
                _wallReading = WallClock.UnixMilliseconds;
                _wallRead = true;
                Storage.BeginCall();
            }
            else _wallRead = false;

            _holds = true;
            _observer?.FunctionCallStarted(call.Function);
            var boundary = context.BeginCall(stepLimit);
            long steps = 0;
            while (vm.State == GesVirtualMachine.StateValue.Processing && !budget.IsExhausted) steps += vm.RunSlice(context, int.MaxValue);
            var executed = (int)Math.Min(steps, int.MaxValue);
            var randomFault = context.EndRandomBoundary(boundary);
            _executingScript = false;
            _holds = false;
            GesFunctionResult result;
            if (vm.State != GesVirtualMachine.StateValue.Finished || budget.IsExhausted || randomFault != GesRandomGenerator.ScopeBoundaryFault.None)
            {
                result = call.Undone(vm, budget, randomFault, executed);
                if (result.Status == GesFunctionStatus.Faulted) RecordRuntimeError(result.Diagnostic!);
            }
            else result = CompleteCall(vm, usesHost, executed);
            if (usesHost && !result.IsCompleted && _observer is { } observer)
            {
                Storage.ReportCall(observer, false);
                if (result.Status == GesFunctionStatus.Rejected) observer.TransactionRejected(0, result.Reason);
            }

            _observer?.FunctionCallCompleted(call.Function, result.Status, executed);
            return result;
        }
        finally
        {
            _holds = false;
            if (usesHost) Storage.EndCall();
            var changed = _heldEffects.Count > 0;
            if (changed) ClearHeldEffects();
            vm.EndFunction();
            _context.RuntimeBudget.RunningCall = null;
            _call = null;
            _hasCallClock = false;
            _wallReading = wallReading;
            _wallRead = wallRead;
            _activeHandler = handler;
            _activeHandlerFailed = handlerFailed;
            _initializationInstance = initialization;
            _executingScript = false;
            _pumping = false;
            if (changed) UpdateIdleDuration();
        }
    }

    // Commits what the call staged and releases what it held, unless it returned a failure or its commit is refused.
    private GesFunctionResult CompleteCall(GesVirtualMachine vm, bool usesHost, int steps)
    {
        var value = vm.FunctionResult;
        if (value.IsFailure) return new(GesFunctionStatus.Failed, in value, null, steps);
        if (usesHost && Storage.HasCallTransactions)
        {
            GesTransactionReason reason;
            // Every held send keeps its place, whatever the commit itself triggers.
            _heldPlaces = MeasureHeldPlaces();
            try { reason = Storage.CommitCall(_vm); }
            catch (GesFatalRuntimeException exception)
            {
                RecordRuntimeError(exception.Diagnostic);
                return new(GesFunctionStatus.Faulted, default, exception.Diagnostic, steps);
            }

            if (reason != GesTransactionReason.None) return new(GesFunctionStatus.Rejected, default, null, steps, reason);
            // From here on the call counts; a failure of what the commit triggers reaches the observer only.
            vm.EndStaging();
            if (_observer is { } observer) Storage.ReportCall(observer, true);
            if (Storage.Events.Count > 0) Protect(static host => host.FireStoreWatchers());
        }

        if (_heldEffects.Count > 0) ReleaseHeldEffects();
        return new(GesFunctionStatus.Completed, in value, null, steps);
    }

    // Runs a step after the commit of a call. A fatal error of the application stops only the step.
    private void Protect(Action<GameEventScriptHost> step)
    {
        try { step(this); }
        catch (GesFatalRuntimeException exception) { RecordRuntimeError(exception.Diagnostic); }
    }

    // The instance that sends, sets and subscribes: that of the running call or handler.
    private GesProgramInstance? Sender => _call is { } call ? call.Instance : _activeHandler?.Instance;

    // The context whose budget a refused send exhausts.
    private GesContext SendContext => _call?.Context ?? _context;

    // Whether the machine of the handlers or of the running call executes script code, which a fault then stops.
    private bool RunsScript => _call is null ? _activeHandler is not null : _holds;

    // The machine that reads for the running script.
    private GesVirtualMachine? ReadingMachine => _call is null ? _vm : _functions!.Vm;

    // The time on the monotonic clock, which stands still during a call.
    internal long Now => _hasCallClock ? _callClock : _clock.ElapsedMicroseconds;

    // The host's clock for the idempotency keys.
    private sealed class CallClock(GameEventScriptHost host) : IGesClock
    {
        public long ElapsedMicroseconds => host.Now;
    }
}
