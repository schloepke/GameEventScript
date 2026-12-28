// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// An exported function ready to be called many times. After its first calls, calls whose values need no storage allocate
/// nothing. It stays usable after every status and keeps its own random state and arguments.
///
/// A call that does not complete changes and sends nothing. Nothing of a call stays referenced after it, except the values in
/// ``arguments``. A call from inside a call of the same caller, by an extension or a receiver, is refused, and so is a call of a
/// function a host prepared while that host runs, starts or calls the application
/// (specs/HostRuntime.md#function-calls-of-a-host).
public final class GesPreparedFunction {
    /// The function with its name, labels and needs.
    public let function: GesExportedFunction
    /// The arguments that ``callWithArguments(stepLimit:context:)`` passes. They keep their values between calls, so a caller sets
    /// only those that change.
    public let arguments: GesFunctionArguments
    private let linked: GesLinkedProgram
    private let machine: GesFunctionMachine
    // Holds the messages of a call without a host; a host holds those of its calls itself.
    private let sends: GesFunctionSends?
    let context: GesContext
    private let stepLimit: Int
    private let argumentCount: Int
    private let entry: Int
    private let signature: String
    private let needsContext: Bool
    // Set for a function a host prepared: the loaded program it belongs to, and its random state as it starts and after which
    // reset of the host it began.
    private weak var host: GameEventScriptHost?
    private(set) var instance: GesProgramInstance!
    private var initialRandom: GesRandomGenerator.State?
    private var randomEpoch = 0

    convenience init(_ function: GesExportedFunction, _ host: GameEventScriptHost, _ instance: GesProgramInstance, _ machine: GesFunctionMachine, _ context: GesContext, stepLimit: Int, randomEpoch: Int) {
        self.init(function, instance.linked, machine, nil, context, stepLimit: stepLimit)
        self.host = host
        self.instance = instance
        initialRandom = context.random.captureState()
        self.randomEpoch = randomEpoch
    }

    init(_ function: GesExportedFunction, _ linked: GesLinkedProgram, _ machine: GesFunctionMachine, _ sends: GesFunctionSends?, _ context: GesContext, stepLimit: Int) {
        self.function = function
        arguments = GesFunctionArguments(count: function.labels.count)
        self.linked = linked
        self.machine = machine
        self.sends = sends
        self.context = context
        self.stepLimit = stepLimit
        argumentCount = function.labels.count
        entry = Int(function.binding.entryAddress)
        signature = function.signatureID
        needsContext = function.needs == .context
    }

    /// Calls the function with no arguments.
    ///
    /// - Parameters:
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, or
    ///   what the receiver throws.
    public func call(stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(0, stepLimit, context) { return refused }
        return try run(stepLimit)
    }

    /// Calls the function with one argument.
    ///
    /// - Parameters:
    ///   - first: The first argument.
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an argument that contains a handle with a ref, or
    ///   what the receiver throws.
    public func call(_ first: GesValue, stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(1, stepLimit, context) { return refused }
        try set(0, first)
        return try run(stepLimit)
    }

    /// Calls the function with two arguments.
    ///
    /// - Parameters:
    ///   - first: The first argument.
    ///   - second: The second argument.
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an argument that contains a handle with a ref, or
    ///   what the receiver throws.
    public func call(_ first: GesValue, _ second: GesValue, stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(2, stepLimit, context) { return refused }
        try set(0, first)
        try set(1, second)
        return try run(stepLimit)
    }

    /// Calls the function with three arguments.
    ///
    /// - Parameters:
    ///   - first: The first argument.
    ///   - second: The second argument.
    ///   - third: The third argument.
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an argument that contains a handle with a ref, or
    ///   what the receiver throws.
    public func call(_ first: GesValue, _ second: GesValue, _ third: GesValue, stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(3, stepLimit, context) { return refused }
        try set(0, first)
        try set(1, second)
        try set(2, third)
        return try run(stepLimit)
    }

    /// Calls the function with four arguments.
    ///
    /// - Parameters:
    ///   - first: The first argument.
    ///   - second: The second argument.
    ///   - third: The third argument.
    ///   - fourth: The fourth argument.
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an argument that contains a handle with a ref, or
    ///   what the receiver throws.
    public func call(_ first: GesValue, _ second: GesValue, _ third: GesValue, _ fourth: GesValue, stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(4, stepLimit, context) { return refused }
        try set(0, first)
        try set(1, second)
        try set(2, third)
        try set(3, fourth)
        return try run(stepLimit)
    }

    /// Calls the function with five arguments.
    ///
    /// - Parameters:
    ///   - first: The first argument.
    ///   - second: The second argument.
    ///   - third: The third argument.
    ///   - fourth: The fourth argument.
    ///   - fifth: The fifth argument.
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an argument that contains a handle with a ref, or
    ///   what the receiver throws.
    public func call(_ first: GesValue, _ second: GesValue, _ third: GesValue, _ fourth: GesValue, _ fifth: GesValue, stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(5, stepLimit, context) { return refused }
        try set(0, first)
        try set(1, second)
        try set(2, third)
        try set(3, fourth)
        try set(4, fifth)
        return try run(stepLimit)
    }

    /// Calls the function with six arguments.
    ///
    /// - Parameters:
    ///   - first: The first argument.
    ///   - second: The second argument.
    ///   - third: The third argument.
    ///   - fourth: The fourth argument.
    ///   - fifth: The fifth argument.
    ///   - sixth: The sixth argument.
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for another number of arguments, a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an argument that contains a handle with a ref, or
    ///   what the receiver throws.
    public func call(_ first: GesValue, _ second: GesValue, _ third: GesValue, _ fourth: GesValue, _ fifth: GesValue, _ sixth: GesValue, stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(6, stepLimit, context) { return refused }
        try set(0, first)
        try set(1, second)
        try set(2, third)
        try set(3, fourth)
        try set(4, fifth)
        try set(5, sixth)
        return try run(stepLimit)
    }

    /// Calls the function with the values in ``arguments``, for any number of arguments.
    ///
    /// - Parameters:
    ///   - stepLimit: The positive number of steps this call may execute, or nil for the limit it was prepared with.
    ///   - context: Takes the messages of this call, or nil for a function that sends none or that a host prepared.
    /// - Returns: The status and what the function returned.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` for a step limit that is not positive or a context for a function a host prepared, `GesWireError` with `wire.unresolvedRef` for an
    ///   argument that contains a handle with a ref, or what the receiver throws.
    public func callWithArguments(stepLimit: Int? = nil, context: (any GesMessageReceiver)? = nil) throws -> GesFunctionResult {
        if let refused = try begin(argumentCount, stepLimit, context) { return refused }
        for index in 0..<argumentCount { try set(index, arguments[index]) }
        return try run(stepLimit)
    }

    var programName: String? { linked.program.moduleName }

    // Checks the call and makes the machine ready for its arguments; a result refuses the call.
    private func begin(_ count: Int, _ stepLimit: Int?, _ receiver: (any GesMessageReceiver)?) throws -> GesFunctionResult? {
        if count != argumentCount { throw GesApiError.invalidArgument("\(signature) takes \(argumentCount) arguments, not \(count).") }
        if let stepLimit, stepLimit <= 0 { throw GesApiError.invalidArgument("A step limit is positive.") }
        if instance != nil { return try beginOnHost(count, receiver) }
        if machine.isBusy { return .init(.refused, diagnostic: diagnostic(GesDiagnosticCodes.runtimeFunctionBusy, "The caller is running another call."), steps: 0) }
        if needsContext && receiver == nil {
            let reason = function.needsReason!
            let diagnostic = diagnostic(GesDiagnosticCodes.runtimeFunctionWithoutContext, "The function needs a context for \(reason).", location: reason.sourceLocation)
            return .init(.refused, diagnostic: diagnostic, steps: 0)
        }
        machine.vm.beginFunction(linked, entry: entry, signature: signature, argumentCount: count, context: context)
        sends!.begin(receiver)
        return nil
    }

    private func beginOnHost(_ count: Int, _ receiver: (any GesMessageReceiver)?) throws -> GesFunctionResult? {
        if receiver != nil { throw GesApiError.invalidArgument("A function of a host sends into its host.") }
        guard let host, host.takesCall(instance) else {
            if host?.isBusy == true { return .init(.refused, diagnostic: diagnostic(GesDiagnosticCodes.runtimeFunctionBusy, "The host is running."), steps: 0) }
            return .init(.refused, diagnostic: diagnostic(GesDiagnosticCodes.runtimeFunctionNotReady, "The host has not started or the program is not initialized or detached."), steps: 0)
        }
        if randomEpoch != host.resetCount {
            randomEpoch = host.resetCount
            context.random.restoreState(initialRandom!)
        }
        machine.vm.beginFunction(linked, entry: entry, signature: signature, argumentCount: count, context: context)
        return nil
    }

    private func set(_ index: Int, _ value: GesValue) throws {
        if value.mayHoldHandle && GesHandleStates.holdsRef(value) {
            machine.vm.endFunction()
            sends?.end()
            throw GesHandleStates.unresolvedRef(function.name + "." + String(index))
        }
        machine.vm.setArgument(index, value, context.budget)
    }

    private func run(_ callLimit: Int?) throws -> GesFunctionResult {
        guard let sends else { return host!.runCall(self, machine.vm, stepLimit: callLimit ?? stepLimit) }
        let vm = machine.vm
        let context = self.context
        let budget: GesRuntimeBudget = context.budget
        machine.isBusy = true
        defer {
            sends.end()
            machine.isBusy = false
        }
        let boundary = context.beginCall(stepLimit: callLimit ?? stepLimit)
        var steps = 0
        while vm.processing && vm.error == nil && !budget.isExhausted { steps += vm.runSlice(context: context, budget: .max) }
        let randomFault = context.endBoundary(boundary)
        if vm.processing || vm.error != nil || budget.isExhausted || randomFault != .none || sends.pendingFault != nil { return undone(vm, budget, randomFault, sends.pendingFault, steps) }
        let value = vm.endFunction()
        if value.isFailure { return .init(.failed, value, steps: steps) }
        // The machine is ready again, but a call from a receiver would mix its messages with those still to come.
        if sends.count > 0 { try sends.release() }
        return .init(.completed, value, steps: steps)
    }

    // An error counts before a limit, and either before an unbalanced random scope, which they cause themselves.
    func undone(_ vm: GesVirtualMachine, _ budget: GesRuntimeBudget, _ randomFault: GesRandomGenerator.BoundaryFault, _ fault: GesRuntimeError?, _ steps: Int) -> GesFunctionResult {
        let error = vm.error ?? fault?.diagnostic
        vm.endFunction()
        if let error { return .init(.faulted, diagnostic: error, steps: steps) }
        if budget.isExhausted {
            let limit = budget.exhaustedLimit ?? ""
            return .init(.limitReached, diagnostic: diagnostic(GesDiagnosticCodes.runtimeFunctionLimitReached, GesContext.limitDetail(limit), symbol: limit), steps: steps)
        }
        let scope =
            randomFault == .boundaryUnderflow
            ? diagnostic("runtime.randomStackUnderflow", "Random scope pop crossed the boundary of the call.")
            : diagnostic("runtime.randomScopeImbalance", "Random scopes were not balanced when the function returned.")
        return .init(.faulted, diagnostic: scope, steps: steps)
    }

    private func diagnostic(_ code: String, _ message: String, symbol: String? = nil, location: GesSourceLocation? = nil) -> GesDiagnostic {
        .init(phase: .runtime, code: code, message: message, symbol: symbol ?? signature, sourceLocation: location, programName: linked.program.moduleName, handlerName: signature)
    }
}

/// The arguments of a prepared function in the order of its labels. All are `nothing` at first.
public final class GesFunctionArguments {
    @exclusivity(unchecked) private var values: [GesValue]

    init(count: Int) { values = .init(repeating: .nothing, count: count) }

    /// The number of arguments the function takes.
    public var count: Int { values.count }

    /// An argument, which keeps its value until it is replaced or cleared. The position counts from 0 and has to exist.
    public subscript(index: Int) -> GesValue {
        get { values[index] }
        set { values[index] = newValue }
    }

    /// Sets every argument to `nothing` and so releases what the values held.
    public func clear() { for index in values.indices { values[index] = .nothing } }
}
