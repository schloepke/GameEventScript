// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Calls of exported functions through the host (specs/HostRuntime.md#function-calls-of-a-host). A call runs on a machine of its
// own beside that of the handlers, one of which may be paused, and is one transaction: what it changes, sends and sets counts
// from its end on or not at all.
extension GameEventScriptHost {
    func prepareFunction(_ instance: GesProgramInstance, _ name: String, _ labels: [String], stepLimit: Int?, seed: Int64?) throws -> GesPreparedFunction {
        if let stepLimit, stepLimit <= 0 { throw GesApiError.invalidArgument("A step limit is positive.") }
        let function = try GesFunctionCaller.find(instance.program, name, labels)
        try GesFunctionCaller.checkLimits(instance.program, function, limits)
        let machine = functions ?? GesFunctionMachine(limits: limits, handleCache: handleCache, modelChecks: modelChecks)
        functions = machine
        // While a call runs the machine grows on demand instead.
        if call == nil { machine.vm.prepareCapacity(Int(function.binding.requiredRegisterCount)) }
        let start: Int64
        if let seed {
            start = GesFunctionCaller.functionSeed(seed, function.signatureID)
        } else {
            let base = functionSeed ?? GesRandomGenerator.entropySeed()
            functionSeed = base
            start = GesFunctionCaller.functionSeed(base, function.signatureID, position: instance.loadPosition)
        }
        let random = GesRandomGenerator(seed: start, sequence: [], maxScopeDepth: limits.maxRandomScopeDepth)
        return GesPreparedFunction(
            function,
            self,
            instance,
            machine,
            GesContext(host: self, handlers: context, random: random),
            stepLimit: stepLimit ?? max(0, limits.maxExecutionSteps),
            randomEpoch: resetCount
        )
    }

    // Whether the host runs, starts or calls the application. A block is open here only after an error left a frame inside it; the
    // next frame or a reset ends it.
    var isBusy: Bool { pumping || starting || executingScript || callbackDepth > 0 || operationDepth > 0 || storage.inBlock }

    // Whether a function of the instance may run now.
    func takesCall(_ instance: GesProgramInstance) -> Bool {
        !isBusy && isReady && instance.startResult?.state == .ready && isAttached(instance.registrationID)
    }

    func runCall(_ call: GesPreparedFunction, _ vm: GesVirtualMachine, stepLimit: Int) -> GesFunctionResult {
        let context = call.context
        let budget: GesRuntimeBudget = context.budget
        let usesHost = call.function.needs == .host
        let (handler, handlerFailed, initialization, reading) = (activeHandler, activeHandlerFailed, initializationInstance, wallReading)
        activeHandler = nil
        initializationInstance = nil
        // Everything that must not happen while the host runs is refused as in a frame.
        pumping = true
        executingScript = true
        self.call = call
        self.context.budget.runningCall = budget
        if usesHost {
            clock.callTime = clock.now
            wallReading = wallClock.unixMilliseconds
            storage.beginCall()
        } else {
            wallReading = nil
        }
        holds = true
        observer?.functionCallStarted(call.function)
        let boundary = context.beginCall(stepLimit: stepLimit)
        var steps = 0
        while vm.processing && vm.error == nil && !budget.isExhausted { steps += vm.runSlice(context: context, budget: .max) }
        let randomFault = context.endBoundary(boundary)
        executingScript = false
        holds = false
        let fault = pendingFault
        if fault != nil { pendingFault = nil }
        let result: GesFunctionResult
        if vm.processing || vm.error != nil || budget.isExhausted || randomFault != .none || fault != nil {
            result = call.undone(vm, budget, randomFault, fault, steps)
            if result.status == .faulted { record(result.diagnostic!) }
        } else {
            result = completeCall(vm, usesHost, steps)
        }
        if usesHost, !result.isCompleted, let observer {
            storage.reportCall(observer, isCompleted: false)
            if result.status == .rejected { observer.transactionRejected(id: 0, reason: result.reason) }
        }
        observer?.functionCallCompleted(call.function, status: result.status, steps: steps)
        if usesHost { storage.endCall() }
        let changed = !held.effects.isEmpty
        if changed {
            held.clear()
            heldPlaces = 0
        }
        vm.endFunction()
        self.context.budget.runningCall = nil
        self.call = nil
        if usesHost { clock.callTime = nil }
        wallReading = reading
        activeHandler = handler
        activeHandlerFailed = handlerFailed
        initializationInstance = initialization
        pumping = false
        if changed { updateIdleDuration() }
        return result
    }

    // Commits what the call staged and releases what it held, unless it returned a failure or its commit is refused.
    private func completeCall(_ vm: GesVirtualMachine, _ usesHost: Bool, _ steps: Int) -> GesFunctionResult {
        let value = vm.functionResult
        if value.isFailure { return .init(.failed, value, steps: steps) }
        if usesHost && storage.hasCallTransactions {
            let reason: GesTransactionReason
            // Every held send keeps its place, whatever the commit itself triggers.
            heldPlaces = held.measurePlaces()
            do {
                reason = try storage.commitCall(self.vm)
            } catch {
                // Only a fatal error of a source or the commit writer comes back; every other one is the reason.
                let diagnostic = (error as? any GesFatalRuntimeError)?.diagnostic ?? GesDiagnostic(phase: .runtime, code: "runtime.vmStateConflict", technicalDetails: String(describing: error))
                record(diagnostic)
                return .init(.faulted, diagnostic: diagnostic, steps: steps)
            }
            if reason != .none { return .init(.rejected, steps: steps, reason: reason) }
            // From here on the call counts; a failure of what the commit triggers reaches the observer only.
            vm.endStaging()
            if let observer { storage.reportCall(observer, isCompleted: true) }
            if !storage.events.isEmpty { fireStoreWatchers() }
        }
        if !held.effects.isEmpty { releaseHeldEffects() }
        return .init(.completed, value, steps: steps)
    }

    // The instance that sends, sets and subscribes: that of the running call or handler.
    var sender: GesProgramInstance? { call != nil ? call!.instance : activeHandler?.instance }

    // The context whose budget a refused send exhausts.
    var sendContext: GesContext { call != nil ? call!.context : context }

    // Whether the machine of the handlers or of the running call executes script code, which a fault then stops.
    var runsScript: Bool { call == nil ? activeHandler != nil : holds }

    // The machine that reads for the running script.
    var readingMachine: GesVirtualMachine? { call == nil ? vm : functions!.vm }
}
