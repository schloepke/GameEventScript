// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The host's reusable, private register virtual machine. It owns the resumable execution state,
/// executes Programs through `begin` and `runSlice`, and is the only writer of its registers.
final class GesVirtualMachine {
    struct Frame {
        var ip = 0, start = 0, length = 0, destination = 0
        var predicate = false
        var literal: GesLiteralEvaluation?
    }

    @exclusivity(unchecked) var linked: GesLinkedProgram?
    var program: GameEventScriptProgram { linked!.program }
    @exclusivity(unchecked) var processing = false
    @exclusivity(unchecked) var error: GesDiagnostic?
    @exclusivity(unchecked) var handlerName: String?
    @exclusivity(unchecked) var ip = 0
    @exclusivity(unchecked) var frameStart = 0
    @exclusivity(unchecked) var frameLength = 0
    @exclusivity(unchecked) var stageLength = 0
    // Owned register storage; opcode extensions read fields and mutate through typed setters.
    // Only ensureRegisterCapacity() moves it, so every register access re-derives its address from this base.
    @exclusivity(unchecked) private var registerBase: UnsafeMutablePointer<GesValue>
    @exclusivity(unchecked) private var registerCapacity: Int
    @exclusivity(unchecked) private var frames: [Frame]
    @exclusivity(unchecked) private var depth = 0
    private let maxRegisters: Int
    @exclusivity(unchecked) private var pendingCapacity = 0
    @exclusivity(unchecked) private(set) var registersInUse = 0
    // Advances when an extension call ends, so argument views retained beyond their call can tell.
    var extensionCallGeneration = 0
    // The running handler's budget and MaxValueDepth, fixed for each slice. Plain values without a run-time exclusivity check:
    // only useLimits writes them, between slices.
    @exclusivity(unchecked) private(set) var valueBudget: GesRuntimeBudget?
    @exclusivity(unchecked) private var maxValueDepth: Int64 = .max
    let extensionCall = GesExtensionCall()
    lazy var constructorCall = GesExternalTypeConstructorCall()
    // The states the running handler invocation has read; it survives pauses and ends with the invocation.
    @exclusivity(unchecked) var handleStates: [GesHandleStateComparer: GesHandleState] = [:]
    // The running message's snapshot: its `resolved` arguments and the handles that came with it, each with whether it was
    // answered missing (specs/HostRuntime.md#resolved-arguments). A commit drops the entries it wrote.
    @exclusivity(unchecked) var heldSnapshot: GesHeldSnapshot?
    // The normalization loop's position among the pending rows and the row transactionNext read last.
    @exclusivity(unchecked) var transactionCursor = 0
    @exclusivity(unchecked) var transactionRow = -1
    // The first transaction id a repeated keyed block reports instead of committing; 0 outside a repeat.
    @exclusivity(unchecked) var transactionReplay: Int64 = 0
    // The host's plans for projecting lazy states lazily (specs/HostRuntime.md#lazy-records), made at the first state read.
    lazy var projectionPlans = GesProjectedRecordPlans()
    lazy var handleResolveCall: GesHandleResolveCall = {
        let call = GesHandleResolveCall()
        call.projections = projectionPlans
        return call
    }()
    lazy var handleResolveBatch: GesHandleResolveBatch = {
        let batch = GesHandleResolveBatch()
        batch.projections = projectionPlans
        return batch
    }()
    var handleBatchSeen: Set<GesHandleStateComparer> = []
    // The Lists of the message that hold handles, collected at the first uncached read of the invocation.
    @exclusivity(unchecked) var handleLists: [[GesValue]] = []
    @exclusivity(unchecked) var handleListsCollected = false
    // The handles each store or root's parts the running invocation listed, in key order; nil for a type that does not
    // enumerate. It survives pauses and ends with the invocation like the state cache.
    var storeHandles: [StoreKey: [GesHandle]?] = [:]
    // The enumerations of sources that run in the invocation, one per type and root.
    @exclusivity(unchecked) var storeEnumerations: [StoreKey: StoreEnumeration] = [:]
    // The host's context, set by the first slice; the VM belongs to one host, so it is kept across invocations.
    @exclusivity(unchecked) var handleContext: GesContext?
    // Whether the running invocation filled one of the handle and store caches above, which reset then clears.
    @exclusivity(unchecked) var handleStateUsed = false
    // The party state reads are for: 0 for the host itself (specs/HostRuntime.md#handles).
    @exclusivity(unchecked) var handleParty = 0
    // Whether model answers are checked like Record answers (GesHostBuilder.withModelChecks).
    @exclusivity(unchecked) var modelChecks = false
    // The states the host holds across invocations (specs/HostRuntime.md#state-cache).
    @exclusivity(unchecked) var handleCache: GesHandleCache?
    // The handle object the invocation read last and its state, so the members a script reads one after another find it
    // without a lookup; dropped with every state the invocation forgets.
    @exclusivity(unchecked) var lastHandle: GesHandle?
    @exclusivity(unchecked) var lastHandleState = GesHandleState(state: .nothing, version: .nothing)
    // The binding found last and the Program it belongs to.
    @exclusivity(unchecked) var lastBinding: GesHandleBinding?
    @exclusivity(unchecked) var lastBindingProgram: GesLinkedProgram?
    // The message the running invocation processes.
    @exclusivity(unchecked) var processingMessage: GameEventScriptMessage?
    // Whether the root frame's return value is kept, for construct, and the value it kept.
    @exclusivity(unchecked) private var captureRoot = false
    @exclusivity(unchecked) private var rootResult = GesValue.nothing
    // Set for a machine that runs exported functions without a host: what only a host knows then ends the call instead of
    // reading as missing (specs/HostRuntime.md#calls-without-a-host).
    let withoutHost: Bool
    // Set for the machine of a host's function calls: a handler may be paused beside it, whose invocation of the cache goes on.
    let runsCalls: Bool
    // The types of which the running function call changed an entry, each with what answers its reads
    // (specs/HostRuntime.md#transaction-of-a-call); nil before the first and for a machine of handlers.
    @exclusivity(unchecked) var staged: [String: GesHandleBinding]?

    init(maxRegisters: Int, maxCallDepth: Int, withoutHost: Bool = false, runsCalls: Bool = false) {
        self.withoutHost = withoutHost
        self.runsCalls = runsCalls
        self.maxRegisters = maxRegisters
        registerCapacity = min(32, maxRegisters)
        registerBase = .allocate(capacity: max(1, registerCapacity))
        registerBase.initialize(repeating: .nothing, count: registerCapacity)
        frames = [Frame](repeating: .init(), count: maxCallDepth)
    }

    deinit {
        registerBase.deinitialize(count: registerCapacity)
        registerBase.deallocate()
    }

    @inline(__always)
    var registers: GesRegisterFile { GesRegisterFile(base: registerBase, count: registerCapacity) }

    // A budget's limits never change, so the budget of the previous slice, which a host always passes again, needs nothing.
    func useLimits(of budget: GesRuntimeBudget) {
        if valueBudget === budget { return }
        valueBudget = budget
        maxValueDepth = budget.limits.maxValueDepth > 0 ? Int64(budget.limits.maxValueDepth) : .max
    }

    func prepareCapacity(_ capacity: Int) {
        if processing {
            pendingCapacity = max(pendingCapacity, capacity)
            return
        }
        // Prewarming grows the capacity only; the new registers hold Nothing and are not in use.
        let inUse = registersInUse
        ensureRegisterCapacity(capacity)
        registersInUse = inUse
    }

    @discardableResult func ensureRegisterCapacity(_ count: Int) -> Bool {
        // Every frame, local block and staged argument reserves its registers here, so this is the high-water mark of
        // the registers the handler can have written.
        if count > registersInUse { registersInUse = count }
        if count <= registerCapacity { return true }
        if count > maxRegisters {
            raiseError("runtime.registerOverflow")
            return false
        }
        grow(to: min(maxRegisters, max(count, max(1, registerCapacity) * 2)))
        return true
    }

    // Growth runs between register operations only: handler entry prewarms the Program's
    // static requirement, so in practice only dynamic literal parsing reaches this path.
    private func grow(to capacity: Int) {
        let storage = UnsafeMutablePointer<GesValue>.allocate(capacity: capacity)
        storage.moveInitialize(from: registerBase, count: registerCapacity)
        (storage + registerCapacity).initialize(repeating: .nothing, count: capacity - registerCapacity)
        registerBase.deallocate()
        registerBase = storage
        registerCapacity = capacity
    }

    // A payload-free register is rebuilt from its fields, so the copy needs no retain.
    @inline(__always)
    func value(_ index: Int) -> GesValue { registers[frameStart + index].isPayloadFree ? registers[frameStart + index].payloadFreeCopy : registers[frameStart + index].registerValue }

    func slot(_ index: Int) -> GesValue { registers[frameStart + index] }

    // Borrow register-owned VM objects in place instead of copying the whole slot.
    @inline(__always)
    func iterator(_ index: Int) -> GesIterator? { registers[frameStart + index].iteratorValue }

    @inline(__always)
    func builder(_ index: Int) -> GesCollectionBuilder? { registers[frameStart + index].builderValue }

    @inline(__always)
    func isRegisterData(_ index: Int) -> Bool { registers[frameStart + index].isRegisterData }

    // Copy existing values (arguments, callbacks, collection members); computed results use typed setters.
    func setValue(_ index: Int, _ value: GesValue) {
        if !registers[frameStart + index].assignPayloadFree(value) { registers[frameStart + index] = value }
        if value.nestingDepth > maxValueDepth { exceedValueDepth() }
    }

    // Every script-built container reaches a register through setValue or one of the container setters below, so these
    // checks bound the depth of every value a handler holds (specs/HostRuntime.md#value-nesting).
    private func checkValueDepth(_ index: Int) {
        if registers[frameStart + index].nestingDepth > maxValueDepth { exceedValueDepth() }
    }

    // The same check for an absolute register offset, which the operations that build Lists in place use.
    func checkValueDepth(absolute index: Int) {
        if registers[index].nestingDepth > maxValueDepth { exceedValueDepth() }
    }

    private func exceedValueDepth() { valueBudget?.exhaust("MaxValueDepth", Int(clamping: maxValueDepth)) }

    // Operations that visit Range items without a loop charge each visited item like a loop iteration.
    func chargeRangeItem() -> Bool { valueBudget?.loop() ?? true }

    func output(_ index: Int) -> GesRegisterOutput { .init(state: self, index: index) }

    func setTextConstant(_ index: Int, constant: UInt16) { registers[frameStart + index] = linked!.textValues[Int(constant)] }

    func setTagConstant(_ index: Int, constant: UInt16) {
        let value = linked!.tagValues[Int(constant)]
        if !registers[frameStart + index].assignPayloadFree(value) { registers[frameStart + index] = value }
    }

    func stageTextConstant(_ constant: UInt16) { if let index = reserveStage() { setTextConstant(index, constant: constant) } }

    func stageTagConstant(_ constant: UInt16) { if let index = reserveStage() { setTagConstant(index, constant: constant) } }

    func setText(_ index: Int, _ value: String) { registers[frameStart + index].setText(value) }

    func setTag(_ index: Int, _ value: String) throws { try registers[frameStart + index].setTag(value) }

    func setVector(_ index: Int, x: Double, y: Double, z: Double, unit: GesQuantityUnit) { registers[frameStart + index].setVector(x: x, y: y, z: z, unit: unit) }

    func setPoint(_ index: Int, x: Double, y: Double, z: Double, unit: GesQuantityUnit) { registers[frameStart + index].setPoint(x: x, y: y, z: z, unit: unit) }

    func setDice(_ index: Int, _ value: [Int32]) { registers[frameStart + index].setDice(value) }

    func setBytes(_ index: Int, _ value: [UInt8]) { registers[frameStart + index].setBytes(value) }

    func setList(_ index: Int, _ value: [GesValue]) {
        registers[frameStart + index].setList(value)
        checkValueDepth(index)
    }

    func setMap(_ index: Int, _ value: [GesMapEntry]) {
        registers[frameStart + index].setMap(value)
        checkValueDepth(index)
    }

    func setMap(_ index: Int, _ value: GesValueMap) {
        registers[frameStart + index].setMap(value)
        checkValueDepth(index)
    }

    func setRecord(_ index: Int, typeName: String, entries: [GesMapEntry]) {
        registers[frameStart + index].setRecord(typeName: typeName, entries: entries)
        checkValueDepth(index)
    }

    func setRecord(_ index: Int, typeName: String, fields: GesValueMap) {
        registers[frameStart + index].setRecord(typeName: typeName, fields: fields)
        checkValueDepth(index)
    }

    func setIntegerRange(_ index: Int, from: Int64, to: Int64, step: Int64) { registers[frameStart + index].setIntegerRange(from: from, to: to, step: step) }

    func setFloatRange(_ index: Int, from: Double, to: Double, step: Double) { registers[frameStart + index].setFloatRange(from: from, to: to, step: step) }

    func setMessage(_ index: Int, _ value: GameEventScriptMessage) {
        registers[frameStart + index].setMessage(value)
        checkValueDepth(index)
    }

    func setHandler(_ index: Int, _ value: GesMessageSignature) { registers[frameStart + index].setHandler(value) }

    func setSeries(_ index: Int, _ value: GesSeriesValue) { registers[frameStart + index].setSeries(value) }

    func setIterator(_ index: Int, _ iterator: GesIterator) { registers[frameStart + index].setIterator(iterator) }

    func createBuilder(_ index: Int, _ kind: GesCollectionBuilder.Kind) { registers[frameStart + index].setBuilder(GesCollectionBuilder(kind)) }

    // Typed owner-local access keeps full GesValue operands/results out of the dispatch boundary.
    @inline(__always)
    func setInteger(_ index: Int, _ value: Int64, unit: GesQuantityUnit = .none) {
        registers[frameStart + index].setInteger(value, unit: unit)
    }

    @inline(__always)
    func setFloat(_ index: Int, _ value: Double, unit: GesQuantityUnit = .none) {
        registers[frameStart + index].setFloat(value, unit: unit)
    }

    @inline(__always)
    func setPercentage(_ index: Int, _ value: Double) {
        registers[frameStart + index].setPercentage(value)
    }

    @inline(__always)
    func setBoolean(_ index: Int, _ value: Bool) {
        registers[frameStart + index].setBoolean(value)
    }

    @inline(__always)
    func setNothing(_ index: Int) {
        registers[frameStart + index].setNothing()
    }

    @inline(__always)
    func integer(_ index: Int) -> Int64? { registers[frameStart + index].integerValue }

    @inline(__always)
    func unit(_ index: Int) -> GesQuantityUnit { registers[frameStart + index].unit }

    @inline(__always)
    func truth(_ index: Int) -> Bool? { registers[frameStart + index].truth }

    @inline(__always)
    // An iterator register, such as a lazy store read's, has kind Nothing but holds a value (C# gives it its own kind).
    func isNothing(_ index: Int) -> Bool {
        let register = registers[frameStart + index]
        return register.isNothing && register.isRegisterData
    }

    @inline(__always)
    func move(_ destination: Int, _ source: Int) {
        if registers[frameStart + destination].assignPayloadFree(registers[frameStart + source]) { return }
        registers[frameStart + destination] = registers[frameStart + source].registerValue
    }

    @inline(__always)
    func numericCopy(_ destination: Int, _ source: Int) {
        let src = frameStart + source
        let dst = frameStart + destination
        if !registers[src].isNumeric {
            handOn(destination, source)
        } else if registers[src].kind == .boolean {
            registers[dst].setInteger(registers[src].truth == true ? 1 : 0)
        } else if registers[src].kind == .dice {
            let sum = registers[src].numericIntegerValue!
            registers[dst].setInteger(sum)
        } else if dst != src {
            registers[dst] = registers[src]
        }
    }

    func staged(_ index: Int) -> GesValue { registers[frameStart + frameLength + index].registerValue }

    func stageValue(_ value: GesValue) {
        let index = frameStart + frameLength + stageLength
        if ensureRegisterCapacity(index + 1) {
            registers[index] = value
            stageLength += 1
        }
    }

    func stageRegister(_ source: Int) {
        guard let index = reserveStage() else { return }
        if registers[frameStart + index].assignPayloadFree(registers[frameStart + source]) { return }
        registers[frameStart + index] = registers[frameStart + source].registerValue
    }

    private func reserveStage() -> Int? {
        let index = frameLength + stageLength
        guard ensureRegisterCapacity(frameStart + index + 1) else { return nil }
        stageLength += 1
        return index
    }

    func stageNothing() { if let index = reserveStage() { setNothing(index) } }

    func stageBoolean(_ value: Bool) { if let index = reserveStage() { setBoolean(index, value) } }

    func stageInteger(_ value: Int64, unit: GesQuantityUnit = .none) { if let index = reserveStage() { setInteger(index, value, unit: unit) } }

    func stageFloat(_ value: Double, unit: GesQuantityUnit = .none) { if let index = reserveStage() { setFloat(index, value, unit: unit) } }

    func stagePercentage(_ value: Double) { if let index = reserveStage() { setPercentage(index, value) } }

    func stageText(_ value: String) { if let index = reserveStage() { setText(index, value) } }

    func stageTag(_ value: String) throws {
        guard GesText.isLowerName(value) else { throw GesValueError.invalidTag(value) }
        if let index = reserveStage() { try setTag(index, value) }
    }

    func clearStage() {
        clear(frameStart + frameLength, stageLength)
        stageLength = 0
    }

    func modifyLocals(_ delta: Int) {
        if delta >= 0 {
            if ensureRegisterCapacity(frameStart + frameLength + delta) { frameLength += delta }
        } else if frameLength + delta < 0 {
            raiseError("runtime.preparationFailed")
        } else {
            clear(frameStart + frameLength + delta, -delta)
            frameLength += delta
        }
    }

    func call(_ address: Int, destination: Int, predicate: Bool = false, literal: GesLiteralEvaluation? = nil) {
        if depth >= frames.count {
            raiseError("runtime.callStackOverflow")
            return
        }
        if !ensureRegisterCapacity(frameStart + frameLength + stageLength) { return }
        frames[depth] = .init(ip: ip, start: frameStart, length: frameLength, destination: destination, predicate: predicate, literal: literal)
        depth += 1
        ip = address
        frameStart += frameLength
        frameLength = stageLength
        stageLength = 0
    }

    func returnRegister(_ index: Int) throws {
        if registers[frameStart + index].isPayloadFree { try returnValue(registers[frameStart + index].payloadFreeCopy) } else { try returnValue(value(index)) }
    }

    func returnValue(_ value: GesValue = .nothing) throws {
        clear(frameStart, frameLength + stageLength)
        stageLength = 0
        if depth == 0 {
            if captureRoot { rootResult = value }
            frameLength = 0
            processing = false
            return
        }
        depth -= 1
        let frame = frames[depth]
        frames[depth] = .init()
        ip = frame.ip
        frameStart = frame.start
        frameLength = frame.length
        setValue(frame.destination, frame.predicate && value.kind != .boolean && !value.isNothing ? .nothing : value)
        try frame.literal?.resume(value)
    }

    // Prepares a call of an exported function (GesPreparedFunction); its arguments follow with setArgument.
    func beginFunction(_ linked: GesLinkedProgram, entry: Int, signature: String, argumentCount: Int, context: GesContext) {
        self.linked = linked
        handlerName = signature
        ip = entry
        if handleContext !== context { handleContext = context }
        guard ensureRegisterCapacity(argumentCount) else { return }
        frameLength = argumentCount
        captureRoot = true
        processing = true
    }

    // As with a message, only values the function builds count against MaxValueDepth.
    func setArgument(_ index: Int, _ value: GesValue, _ budget: GesRuntimeBudget) {
        registers[index] = value
        value.lazyRecord?.target(budget.lazyTarget)
    }

    // What a finished function returned, until `endFunction`.
    var functionResult: GesValue { rootResult }

    // Gives the value a finished function returned and makes the machine ready again.
    @discardableResult
    func endFunction() -> GesValue {
        let result = rootResult
        captureRoot = false
        rootResult = .nothing
        reset()
        return result
    }

    // Runs a record constructor of the Program outside a handler, as the host does when it reads an internal store's entries
    // (specs/HostRuntime.md#loading-stores). The arguments in parameter order form the root frame, as a constructor call
    // stages them, and the returned Record is the result; an error or an exhausted budget gives the diagnostic instead. The VM
    // is ready again afterwards.
    func construct(_ linked: GesLinkedProgram, entry: Int, arguments: [GesValue], context: GesContext) -> Result<GesValue, GesRuntimeError> {
        reset()
        self.linked = linked
        ip = entry
        if ensureRegisterCapacity(arguments.count) {
            frameLength = arguments.count
            for index in arguments.indices { registers[index] = arguments[index] }
            processing = true
            captureRoot = true
            while processing && error == nil && !context.budget.isExhausted { _ = runSlice(context: context, budget: .max) }
            captureRoot = false
        }
        let finished = !processing && error == nil
        let result: Result<GesValue, GesRuntimeError> =
            finished
            ? .success(rootResult)
            : .failure(GesRuntimeError(diagnostic: error ?? GesDiagnostic(phase: .runtime, code: GesDiagnosticCodes.runtimeInvalidRecordConstructor, message: "The record constructor did not finish within the runtime limits.")))
        rootResult = .nothing
        reset()
        return result
    }

    func reset() {
        for index in 0..<depth { frames[index] = .init() }
        // Only the registers this handler reserved can hold values; the rest of the capacity is still Nothing.
        for index in 0..<min(registersInUse, registerCapacity) { registerBase[index].setNothing() }
        registersInUse = 0
        linked = nil
        handlerName = nil
        if error != nil { error = nil }
        processing = false
        ip = 0
        frameStart = 0
        frameLength = 0
        stageLength = 0
        depth = 0
        // The extension and constructor calls end with their instruction, also when the callback throws, so they hold nothing here.
        clearHandleStates()
        processingMessage = nil
        if pendingCapacity > 0 {
            ensureRegisterCapacity(pendingCapacity)
            registersInUse = 0
            pendingCapacity = 0
        }
    }

    private func clear(_ start: Int, _ count: Int) { for index in start..<(start + count) { registers[index].setNothing() } }

    func raiseError(_ code: String, symbol: String? = nil, error: (any Error)? = nil) { raiseError(.init(phase: .runtime, code: code, symbol: symbol, technicalDetails: error.map { String(describing: $0) })) }

    func raiseError(_ diagnostic: GesDiagnostic) {
        // A fault an iterator raised inside an instruction stays the handler's error when the instruction then fails too.
        if !processing && error != nil { return }
        var diagnostic = diagnostic
        if diagnostic.programName == nil { diagnostic.programName = linked?.program.moduleName }
        if diagnostic.handlerName == nil { diagnostic.handlerName = handlerName }
        error = diagnostic
        processing = false
    }

    func list(_ index: UInt16) -> [UInt16] { program.uint16IndexLists.lists[Int(index)] }

    func text(_ index: UInt16) -> String { program.stringConstants.values[Int(index)] }

    func values(_ index: UInt16) -> [GesValue] { list(index).map { value(Int($0)) } }
}
