// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

final class GesRuntimeBudget {
    unowned let context: GesContext
    // Plain counters and flags, each read or written at once: no access can last into the observer, which only `exhaust` and the
    // range and dice checks call. They check no exclusivity at run time, which every handler and slice would pay.
    @exclusivity(unchecked) var executionSteps = 0
    @exclusivity(unchecked) var loopIterations = 0
    @exclusivity(unchecked) private(set) var isExhausted = false
    // Exhausted, charged steps wait or the block of an overrun ended: the one field the VM loop tests before each instruction.
    @exclusivity(unchecked) private(set) var interrupted = false
    // Set while a script handler executes a slice: only then does building a lazy Record's map charge steps.
    @exclusivity(unchecked) private var running = false
    // Steps charged for lazy Record maps since the last instruction (specs/HostRuntime.md#lazy-records).
    @exclusivity(unchecked) private var pendingSteps = 0
    // The slice finishes the transaction block a frame's budget ended in, and ends with it.
    @exclusivity(unchecked) private var endsWithBlock = false
    // That block ended: the slice ends before the next instruction.
    @exclusivity(unchecked) private var blockEnded = false
    // Immutable host limits copied once; checks must not retain the unowned context per loop step.
    let limits: GesRuntimeLimits
    // The steps one handler or call may execute: the host's limit, or the one of a function call (`reset(stepLimit:)`).
    @exclusivity(unchecked) private var stepLimit: Int
    // The limit that exhausted the budget, which the result of a function call names.
    @exclusivity(unchecked) private(set) var exhaustedLimit: String?

    // The budget of the host's handlers for that of a function call of the host, and the running call's for the other.
    unowned(unsafe) var hostBudget: GesRuntimeBudget?
    @exclusivity(unchecked) var runningCall: GesRuntimeBudget?

    init(context: GesContext) {
        self.context = context
        limits = context.runtimeLimits
        stepLimit = limits.maxExecutionSteps
    }

    // The budget lazy Records charge: this one, or for a function call of a host that of its handlers, which passes the charge on
    // to the running call. So a state that a paused handler and a call share charges whichever of them runs.
    var lazyTarget: GesRuntimeBudget { hostBudget ?? self }

    func reset() {
        executionSteps = 0
        loopIterations = 0
        isExhausted = false
        interrupted = false
        pendingSteps = 0
    }

    // For a function call, whose step limit replaces MaxExecutionSteps; 0 is no limit.
    func reset(stepLimit: Int) {
        reset()
        self.stepLimit = stepLimit
        if exhaustedLimit != nil { exhaustedLimit = nil }
    }

    // Building the full map of a lazy Record during a slice charges one step per declared field; the VM applies the charge
    // after the current instruction. False when no script handler of this host runs, so the map costs this host nothing.
    @discardableResult
    func chargeRecordFields(_ fields: Int) -> Bool {
        if !running { return runningCall?.chargeRecordFields(fields) ?? false }
        if fields <= 0 { return true }
        pendingSteps += fields
        interrupted = true
        return true
    }

    // Maps the host builds for itself (checks, hashes, projections, a filter rule) never charge: the host suspends charging
    // around them and resumes it with the returned state (specs/HostRuntime.md#lazy-records).
    func suspendCharges() -> Bool {
        let wasRunning = running
        running = false
        return wasRunning
    }

    func resumeCharges(_ wasRunning: Bool) { running = wasRunning }

    // Applies the pending charge as executed steps of the slice; false when the slice must stop, because the budget is
    // exhausted, the charge exceeds MaxExecutionSteps or the block the slice finishes has ended.
    func applyCharge(executed: inout Int, reserved: Int) -> Bool {
        if isExhausted { return false }
        let charge = pendingSteps
        pendingSteps = 0
        interrupted = false
        executed += charge
        let limit = stepLimit
        if limit > 0 && executionSteps - reserved + executed > limit {
            exhaust("MaxExecutionSteps", limit)
            return false
        }
        return !blockEnded
    }

    // The next slice runs over the frame's budget to the end of the open transaction block, inside which a handler never pauses
    // (specs/HostRuntime.md#frames-and-transaction-blocks). It ends through `interrupted`, so the VM loop has no test for it.
    func endNextSliceWithBlock() { endsWithBlock = true }

    // A transaction block ended, and with it a slice that only finishes the block.
    func endBlock() {
        if !endsWithBlock { return }
        blockEnded = true
        interrupted = true
    }

    func reserve(_ requested: Int) -> Int {
        running = true
        if isExhausted || requested <= 0 { return 0 }
        let limit = stepLimit
        if limit <= 0 { return requested }
        let remaining = limit - executionSteps
        if remaining <= 0 {
            exhaust("MaxExecutionSteps", limit)
            return 0
        }
        let reserved = min(requested, remaining)
        executionSteps += reserved
        return reserved
    }

    func complete(executed: Int, reserved: Int, processing: Bool) {
        running = false
        pendingSteps = 0
        endsWithBlock = false
        blockEnded = false
        if !isExhausted { interrupted = false }
        if stepLimit <= 0 || isExhausted { return }
        // A charge may take the slice beyond its reservation.
        executionSteps += executed - reserved
        if processing && executionSteps >= stepLimit { exhaust("MaxExecutionSteps", stepLimit) }
    }

    func loop() -> Bool {
        if isExhausted { return false }
        if limits.maxLoopIterations > 0 && loopIterations >= limits.maxLoopIterations {
            exhaust("MaxLoopIterations", limits.maxLoopIterations)
            return false
        }
        loopIterations += 1
        return true
    }

    func generated(_ count: Int) -> Bool {
        if isExhausted { return false }
        if limits.maxGeneratedCollectionItems > 0 && count > limits.maxGeneratedCollectionItems {
            exhaust("MaxGeneratedCollectionItems", limits.maxGeneratedCollectionItems)
            return false
        }
        return true
    }

    func range(_ count: Int64) -> Bool {
        if limits.maxRangeItems > 0 && count > limits.maxRangeItems {
            context.reportLimit("MaxRangeItems", limits.maxRangeItems)
            return false
        }
        return true
    }

    func dice(count: Int, sides: Int) -> Bool {
        if limits.maxDiceCount > 0 && count > limits.maxDiceCount {
            context.reportLimit("MaxDiceCount", limits.maxDiceCount)
            return false
        }
        if limits.maxDiceSides > 0 && sides > limits.maxDiceSides {
            context.reportLimit("MaxDiceSides", limits.maxDiceSides)
            return false
        }
        return true
    }

    func exhaust(_ name: String, _ limit: Int) {
        if isExhausted { return }
        isExhausted = true
        interrupted = true
        exhaustedLimit = name
        context.reportLimit(name, limit)
    }
}
