// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;

namespace GameEventScript.Runtime;

internal sealed class GesRuntimeBudget(GesContext context, GesRuntimeLimits limits)
{
    private long _executionSteps;
    private long _loopIterations;
    private bool _exhausted;
    // Set while a script handler executes a slice: only then does building a lazy Record's map charge steps.
    private bool _running;
    // Steps charged for lazy Record maps since the last instruction (specs/HostRuntime.md#lazy-records).
    private long _pendingSteps;
    // The slice finishes the transaction block a frame's budget ended in, and ends with it.
    private bool _endsWithBlock;
    // That block ended: the slice ends before the next instruction.
    private bool _blockEnded;

    public GesRuntimeLimits Limits { get; } = limits;

    // The budget lazy Records charge: this one, or for a function call of a host that of its handlers, which passes the charge on
    // to the running call. So a state that a paused handler and a call share charges whichever of them runs.
    public GesRuntimeBudget LazyTarget => HostBudget ?? this;

    public GesRuntimeBudget? HostBudget { get; set; }

    public GesRuntimeBudget? RunningCall { get; set; }

    // The steps one handler or call may execute: the host's limit, or the one of a function call (Reset(int)).
    private int _stepLimit = limits.MaxExecutionSteps;

    // The limit that exhausted the budget, which the result of a function call names.
    public string? ExhaustedLimit { get; private set; }

    public string ExhaustedDetail { get; private set; } = "";

    public bool IsExhausted => _exhausted;

    // Exhausted, charged steps wait or the block of an overrun ended: the one field the VM loop tests before each instruction.
    public bool Interrupted;

    public void Reset()
    {
        _executionSteps = 0;
        _loopIterations = 0;
        _exhausted = false;
        _pendingSteps = 0;
        Interrupted = false;
    }

    // For a function call, whose step limit replaces MaxExecutionSteps; 0 is no limit.
    public void Reset(int stepLimit)
    {
        Reset();
        _stepLimit = stepLimit;
        ExhaustedLimit = null;
    }

    // Building the full map of a lazy Record during a slice charges one step per declared field; the VM applies the charge
    // after the current instruction. False when no script handler of this host runs, so the map costs this host nothing.
    public bool ChargeRecordFields(int fields)
    {
        if (!_running) return RunningCall is { } call && call.ChargeRecordFields(fields);
        if (fields <= 0) return true;
        _pendingSteps += fields;
        Interrupted = true;
        return true;
    }

    // Maps the host builds for itself (checks, hashes, projections, a filter rule) never charge: the host suspends charging
    // around them and resumes it with the returned state (specs/HostRuntime.md#lazy-records).
    public bool SuspendCharges()
    {
        var running = _running;
        _running = false;
        return running;
    }

    public void ResumeCharges(bool running) => _running = running;

    // Applies the pending charge as executed steps of the slice; false when the slice must stop, because the budget is
    // exhausted, the charge exceeds MaxExecutionSteps or the block the slice finishes has ended.
    public bool ApplyCharge(ref int executedSteps, int reservedSteps, string detail)
    {
        if (_exhausted) return false;
        var charge = _pendingSteps;
        _pendingSteps = 0;
        Interrupted = false;
        executedSteps = (int)Math.Min((long)executedSteps + charge, int.MaxValue);
        var limit = _stepLimit;
        if (limit > 0 && _executionSteps - reservedSteps + executedSteps > limit)
        {
            MarkExhausted("MaxExecutionSteps", detail, limit);
            return false;
        }

        return !_blockEnded;
    }

    // The next slice runs over the frame's budget to the end of the open transaction block, inside which a handler never pauses
    // (specs/HostRuntime.md#frames-and-transaction-blocks). It ends through Interrupted, so the VM loop has no test for it.
    public void EndNextSliceWithBlock() => _endsWithBlock = true;

    // A transaction block ended, and with it a slice that only finishes the block.
    public void EndBlock()
    {
        if (!_endsWithBlock) return;
        _blockEnded = true;
        Interrupted = true;
    }

    public int ReserveExecutionSlice(int requestedSteps, string detail)
    {
        _running = true;
        if (_exhausted || requestedSteps <= 0) return 0;
        var limit = _stepLimit;
        if (limit <= 0) return requestedSteps;
        var remaining = limit - _executionSteps;
        if (remaining <= 0)
        {
            MarkExhausted("MaxExecutionSteps", detail, limit);
            return 0;
        }

        var reserved = (int)Math.Min(requestedSteps, remaining);
        _executionSteps += reserved;
        return reserved;
    }

    public void CompleteExecutionSlice(int executedSteps, int reservedSteps, bool stillProcessing, string detail)
    {
        _running = false;
        _pendingSteps = 0;
        _endsWithBlock = false;
        _blockEnded = false;
        if (!_exhausted) Interrupted = false;
        if (_stepLimit <= 0 || _exhausted) return;
        // A charge may take the slice beyond its reservation.
        _executionSteps += executedSteps - reservedSteps;
        if (stillProcessing && _executionSteps >= _stepLimit)
            MarkExhausted("MaxExecutionSteps", detail, _stepLimit);
    }

    public bool ConsumeLoopIterationIfAvailable(string detail)
    {
        if (_exhausted)
        {
            return false;
        }

        var limit = Limits.MaxLoopIterations;
        if (limit > 0 && _loopIterations >= limit)
        {
            MarkExhausted("MaxLoopIterations", detail, limit);
            return false;
        }

        _loopIterations++;
        return true;
    }

    public bool CheckRangeLengthWithinLimit(long length, string detail)
    {
        var limit = Limits.MaxRangeItems;
        if (limit <= 0 || length <= limit)
        {
            return true;
        }

        ReportLimit("MaxRangeItems", detail, limit);
        return false;
    }

    public bool CheckGeneratedCollectionItemCountWithinLimit(long count)
    {
        if (_exhausted) return false;
        var limit = Limits.MaxGeneratedCollectionItems;
        if (limit <= 0 || count <= limit)
        {
            return true;
        }

        MarkExhausted("MaxGeneratedCollectionItems", "Generated collection exceeds the configured item limit.", limit);
        return false;
    }

    public bool CheckDiceWithinLimit(int diceCount, int sideCount)
    {
        if (Limits.MaxDiceCount > 0 && diceCount > Limits.MaxDiceCount)
        {
            ReportLimit("MaxDiceCount", $"Dice count {diceCount} exceeds the configured limit.", Limits.MaxDiceCount);
            return false;
        }

        if (Limits.MaxDiceSides > 0 && sideCount > Limits.MaxDiceSides)
        {
            ReportLimit("MaxDiceSides", $"Dice side count {sideCount} exceeds the configured limit.", Limits.MaxDiceSides);
            return false;
        }

        return true;
    }

    public void ReportLimit(string limitName, string detail, int limit)
        => context.RecordRuntimeLimitReached(limitName, detail, limit);

    public void Exhaust(string limitName, string detail, int limit)
    {
        if (_exhausted) return;
        MarkExhausted(limitName, detail, limit);
    }

    private void MarkExhausted(string limitName, string detail, int limit)
    {
        _exhausted = true;
        Interrupted = true;
        ExhaustedLimit = limitName;
        ExhaustedDetail = detail;
        ReportLimit(limitName, detail, limit);
    }
}

internal static class GesRuntimeLimitUtilities
{
    public static long GetRangeLength(long from, long to, long step)
    {
        if (step == 0)
        {
            return 0;
        }

        return GesRangeMath.GetLength(from, to, step);
    }

    public static long GetRangeLength(double from, double to, double step)
        => GesRangeMath.GetLength(from, to, step);

}
