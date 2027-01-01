// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    // Takes over the Program, message and signature it keeps for the handler, so that they are retained once.
    func begin(linked: consuming GesLinkedProgram, message: consuming GameEventScriptMessage, matchArguments: Bool, entry: Int, signature: consuming String, budget: GesRuntimeBudget) throws {
        if processing { throw GesRuntimeError(diagnostic: .init(phase: .runtime, code: "runtime.vmStateConflict")) }
        // The host resets the VM when a handler ends; only what a use outside a handler left behind remains to be cleared.
        if self.linked != nil || error != nil || registersInUse > 0 { reset() } else { clearHandleStates() }
        self.linked = consume linked
        handlerName = consume signature
        ip = Int(entry)
        let count = matchArguments ? message.arguments.count : 1
        guard ensureRegisterCapacity(count) else { return }
        frameLength = count
        // Arguments come from the queue unchecked: only values a handler builds count against MaxValueDepth.
        if matchArguments { for index in 0..<count { registers[index] = message.arguments[index] } } else { registers[0].setMessage(message) }
        // The lazy Records among the arguments, and those their fields hold, charge this host's handler when they build their
        // full map (specs/HostRuntime.md#lazy-records).
        for index in 0..<message.arguments.count { message.arguments[index].lazyRecord?.target(budget) }
        processingMessage = consume message
        processing = true
    }

    // Whether a value is of a custom type: a Record of that name, or an external value of that name unless the Program
    // knows the name as a Record type (specs/Schemas.md#schema-types-in-scripts).
    func isCustomType(_ value: GesValue, _ type: String) -> Bool {
        guard value.customTypeName == type else { return false }
        return value.kind == .record || !linked!.namesRecordType(type)
    }

    func runSlice(context: GesContext, budget: Int) -> Int {
        if handleContext !== context { handleContext = context }
        if let profiler = linked?.profiler {
            return executeSlice(context: context, budget: budget, instrumentation: ActiveInstrumentation(profiler: profiler))
        }
        return executeSlice(context: context, budget: budget, instrumentation: NoInstrumentation())
    }

    // Specialize the shared loop so the disabled path has no existential call or optional check per opcode.
    // Inlining attributes in the VM core (this file, VirtualMachine, RegisterFile), GesValue and the integer
    // fast paths of Add/Modulo/Multiply are measured: removing them slows core and low-allocation runs by 2–13%.
    // Other handlers are left to the compiler.
    @inline(__always)
    private func executeSlice<Instrumentation: VmInstrumentation>(context: GesContext, budget: Int, instrumentation: Instrumentation) -> Int {
        var executed = 0
        // The linked Program and the budget are fixed for the whole slice.
        let runtimeBudget: GesRuntimeBudget = context.budget
        useLimits(of: runtimeBudget)
        // The linked Program owns the instruction storage; this reference keeps it alive for the whole slice.
        let program = linked
        let code = program?.code
        let codeCount = code?.count ?? 0
        let reserved = runtimeBudget.reserve(budget)
        do {
            while true {
                instrumentation.phaseStarting(.stateCheck)
                if !processing { break }
                instrumentation.phaseStarting(.budgetCheck)
                // Exhausted, or the last instruction built the full map of a lazy Record, whose charge counts as executed steps.
                if runtimeBudget.interrupted && !runtimeBudget.applyCharge(executed: &executed, reserved: reserved) { break }
                instrumentation.phaseStarting(.sliceCheck)
                if executed >= reserved { break }
                instrumentation.phaseStarting(.fetch)
                if UInt(bitPattern: ip) >= UInt(bitPattern: codeCount) {
                    raiseError(GesDiagnosticCodes.runtimeInstructionPointerOutOfRange)
                    break
                }
                let instruction = code.unsafelyUnwrapped[checked: ip]
                ip += 1
                instrumentation.instructionStarting(ip - 1)
                // Keep dispatch in the loop, matching the C# hot path. Case exits still
                // pass through Advance and the completed-opcode counter below.
                let d = Int(instruction.word0)
                let x = Int(instruction.word1)
                let y = Int(instruction.word2)
                switch instruction.opcode {
                case .nop: break
                case .registerLocals: modifyLocals(Int(instruction.signedWord1))
                case .jump: ip = y
                case .jumpIfTrue: if truth(x) == true { ip = y }
                case .jumpIfFalse: if truth(x) == false { ip = y }
                case .jumpIfNotTrue: if truth(x) != true { ip = y }
                case .jumpIfNothing:
                    if isNothing(x) { if registers[frameStart + x].isFailure { jumpWithFailure(instruction) } else { ip = y } }
                case .call: call(y, destination: d, predicate: instruction.normalizeResultAsPredicate)
                case .returnVoid: try returnValue()
                case .returnValue: try returnRegister(x)
                case .castNumeric:
                    // A number is the value of its cast.
                    let kind = registers[frameStart + x].kind
                    if kind == .integer || kind == .float { registers[frameStart + d] = registers[frameStart + x] } else { executeCastNumeric(d, x) }
                case .checkType:
                    let type = GesBytecodeTypeKind(rawValue: instruction.word2)!
                    setBoolean(d, GesCasts.check(value(x), type))
                    if registers[frameStart + x].isFailure { checkTypeOfFailure(d, value(x), type) }
                case .move:
                    if instruction.modifiers & 0x40 != 0 { numericCopy(d, x) } else { move(d, x) }
                case .memberAccess:
                    // A lazy Record reads the field by the index its shape gives, which the linked Program resolves once
                    // per name and shape (specs/PublicApi.md#lazy-records).
                    if let lazy = registers[frameStart + y].lazyRecord {
                        let index = program.unsafelyUnwrapped.memberIndex(instruction.word1, lazy.shape)
                        if index < 0 { setNothing(d) } else { setValue(d, lazy.readField(index)) }
                        break
                    }
                    let key = text(instruction.word1)
                    // Map and Record fields are read in place; only the found entry is copied.
                    if let entry = registers[frameStart + y].borrowedMapEntry(constant: key, program.unsafelyUnwrapped.keyPlaces + (ip - 1), tag: { program.unsafelyUnwrapped.tagValues[Int(instruction.word1)].tagWord }) {
                        setValue(d, entry)
                    } else {
                        let value = self.value(y)
                        // The meta members `@...` belong to handles only; no other value has them.
                        if let handle = value.handleValue { try readHandleMember(d, key, handle, keyIndex: Int(instruction.word1)) } else if key.utf8.first == UInt8(ascii: "@") { handOn(d, y) } else { try value.member(key, sink: output(d)) }
                    }
                case .indexAccess: value(y).index(Int64(instruction.word1), sink: output(d))
                case .loadNothing: setNothing(d)
                case .loadTrue: setBoolean(d, true)
                case .loadFalse: setBoolean(d, false)
                case .loadInteger: setInteger(d, instruction.integer, unit: instruction.decodedUnit)
                case .loadFloat: setFloat(d, instruction.float, unit: instruction.decodedUnit)
                case .loadPercentage: setPercentage(d, instruction.float)
                case .loadText: setTextConstant(d, constant: instruction.word1)
                case .loadTag: setTagConstant(d, constant: instruction.word1)
                case .stageRegister: stageRegister(x)
                case .stageNothing: stageNothing()
                case .stageTrue: stageBoolean(true)
                case .stageFalse: stageBoolean(false)
                case .stageInteger: stageInteger(instruction.integer, unit: instruction.decodedUnit)
                case .stageFloat: stageFloat(instruction.float, unit: instruction.decodedUnit)
                case .stagePercentage: stagePercentage(instruction.float)
                case .stageText: stageTextConstant(instruction.word1)
                case .stageTag: stageTagConstant(instruction.word1)
                case .hasValue: setBoolean(d, value(x).hasValue)
                case .isEmpty: setBoolean(d, !value(x).hasValue)
                case .default:
                    let value = self.value(x)
                    setValue(d, value.hasValue ? value : self.value(y))
                case .iteratorNext where instruction.modifiers & 32 != 0:
                    if executeIteratorNextComponents(instruction) { _ = runtimeBudget.loop() }
                case .iteratorNext:
                    if let iterator = registers[frameStart + x].unretainedIntegerRangeIterator {
                        if let term = iterator._withUnsafeGuaranteedRef({ $0.nextIntegerTerm() }) {
                            setInteger(d, term)
                            _ = runtimeBudget.loop()
                        } else {
                            setNothing(d)
                            ip = y
                        }
                    } else if let iterator = self.iterator(x), iterator.next(into: output(d)) {
                        _ = runtimeBudget.loop()
                    } else {
                        setNothing(d)
                        ip = y
                    }
                case .iteratorClose:
                    if let iterator = self.iterator(x) { iterator.close() }
                    setNothing(x)
                case .or: executeOr(frameStart + d, frameStart + x, frameStart + y)
                case .and: executeAnd(frameStart + d, frameStart + x, frameStart + y)
                case .xor: executeXor(frameStart + d, frameStart + x, frameStart + y)
                case .implies: executeImplies(frameStart + d, frameStart + x, frameStart + y)
                case .not: executeNot(frameStart + d, frameStart + x)
                case .equal: executeEqual(frameStart + d, frameStart + x, frameStart + y)
                case .notEqual: executeNotEqual(frameStart + d, frameStart + x, frameStart + y)
                case .less: executeLess(frameStart + d, frameStart + x, frameStart + y)
                case .greater: executeGreater(frameStart + d, frameStart + x, frameStart + y)
                case .lessOrEqual: executeLessOrEqual(frameStart + d, frameStart + x, frameStart + y)
                case .greaterOrEqual: executeGreaterOrEqual(frameStart + d, frameStart + x, frameStart + y)
                case .add:
                    if instruction.modifiers & 0x40 != 0 { executeAddNumeric(frameStart + d, frameStart + x, frameStart + y) } else { executeAdd(frameStart + d, frameStart + x, frameStart + y) }
                case .subtract:
                    if instruction.modifiers & 0x40 != 0 {
                        executeSubtractNumeric(frameStart + d, frameStart + x, frameStart + y)
                    } else {
                        executeSubtract(frameStart + d, frameStart + x, frameStart + y)
                    }
                case .multiply:
                    if instruction.modifiers & 0x40 != 0 {
                        executeMultiplyNumeric(frameStart + d, frameStart + x, frameStart + y)
                    } else {
                        executeMultiply(frameStart + d, frameStart + x, frameStart + y)
                    }
                case .divide:
                    if instruction.modifiers & 0x40 != 0 {
                        executeDivideNumeric(frameStart + d, frameStart + x, frameStart + y)
                    } else {
                        executeDivide(frameStart + d, frameStart + x, frameStart + y)
                    }
                case .power:
                    if instruction.modifiers & 0x40 != 0 { executePowerNumeric(frameStart + d, frameStart + x, frameStart + y) } else { executePower(frameStart + d, frameStart + x, frameStart + y) }
                case .integerDivide:
                    if instruction.modifiers & 0x40 != 0 {
                        executeIntegerDivideNumeric(frameStart + d, frameStart + x, frameStart + y)
                    } else {
                        executeIntegerDivide(frameStart + d, frameStart + x, frameStart + y)
                    }
                case .modulo:
                    if instruction.modifiers & 0x40 != 0 {
                        executeModuloNumeric(frameStart + d, frameStart + x, frameStart + y)
                    } else {
                        executeModulo(frameStart + d, frameStart + x, frameStart + y)
                    }
                case .remainder:
                    if instruction.modifiers & 0x40 != 0 {
                        executeRemainderNumeric(frameStart + d, frameStart + x, frameStart + y)
                    } else {
                        executeRemainder(frameStart + d, frameStart + x, frameStart + y)
                    }
                case .min: if instruction.modifiers & 0x40 != 0 { executeMinNumeric(d, x, y) } else { executeMin(d, x, y) }
                case .max: if instruction.modifiers & 0x40 != 0 { executeMaxNumeric(d, x, y) } else { executeMax(d, x, y) }
                case .negate: if instruction.modifiers & 0x40 != 0 { executeNegateNumeric(frameStart + d, frameStart + x) } else { executeNegate(frameStart + d, frameStart + x) }
                case .abs: if instruction.modifiers & 0x40 != 0 { executeAbsNumeric(frameStart + d, frameStart + x) } else { executeAbs(frameStart + d, frameStart + x) }
                case .clamp:
                    if instruction.modifiers & 0x40 != 0 {
                        executeClampNumeric(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a))
                    } else {
                        executeClamp(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a))
                    }
                case .floor: executeFloor(frameStart + d, frameStart + x)
                case .ceil: executeCeil(frameStart + d, frameStart + x)
                case .truncate: executeTruncate(frameStart + d, frameStart + x)
                case .count: executeCount(d, x)
                default: try dispatchColdOpcode(instruction, context, runtimeBudget)
                }
                instrumentation.phaseStarting(.advance)
                executed += 1
            }
        } catch let fault as any GesFatalRuntimeError { raiseError(fault.diagnostic) } catch { raiseError("runtime.unhandledFailure", error: error) }
        withExtendedLifetime(program) {}
        instrumentation.finishSlice()
        runtimeBudget.complete(executed: executed, reserved: reserved, processing: processing)
        return executed
    }

    // Opcodes that are rare in the measured workloads or do large own work (allocating, resolving, building collections,
    // formatting or parsing text, sending, transactions) run out of line, which keeps the hot loop small. The hot set and
    // its size budget are measured in docs/development/HostDataReadPerformance.md and checked by scripts/verify-swift-dispatch.py.
    @inline(never)
    private func dispatchColdOpcode(_ instruction: GesBytecodeInstruction, _ context: GesContext, _ runtimeBudget: GesRuntimeBudget) throws {
        let d = Int(instruction.word0)
        let x = Int(instruction.word1)
        let y = Int(instruction.word2)
        switch instruction.opcode {
        case .createSeries: setSeries(d, .init(signatureID: instruction.word2 == 1 ? "fibonacci" : "factorial"))
        case .callExternal: try executeCallExternal(instruction, context)
        case .emitInstant, .emitAfter, .publishInstant, .publishAfter: try send(instruction, context)
        case .emitNamed, .publishNamed: try sendNamed(instruction, context)
        case .emitOn: try executeEmitOn(instruction, context)
        case .publishOn: try executePublishOn(instruction, context)
        case .cancelTimers: executeCancelTimers(instruction, context)
        case .subscribe: try executeSubscribe(instruction, context)
        case .unsubscribe: try executeUnsubscribe(instruction, context)
        case .emitMessage, .emitMessageWithTags, .publishMessage, .publishMessageWithTags, .emitMessageValue, .emitMessageValueWithTags, .publishMessageValue, .publishMessageValueWithTags: try emitOrPublishMessage(instruction, context)
        case .cast:
            let value = self.value(x)
            let type = GesBytecodeTypeKind(rawValue: instruction.word2)!
            // The cast to a declared type gives no value for a failure (specs/Language.md#passing-failures-on).
            if value.isNothing && instruction.modifiers & GesBytecodeInstruction.keepFailureFlag != 0 && value.isFailure {
                setValue(d, value)
                return
            }
            try GesCasts.cast(value, type, context, sink: output(d))
            if isNothing(d) && (type != .nothing || value.isFailure) { setInvalidCast(d, value, reads: Self.readsText(type)) }
        case .castCustom:
            let value = self.value(x)
            let type = text(instruction.word2)
            // A handle type checks without converting; a handle casts only to its type's state schema.
            if type.utf8.first == UInt8(ascii: "@") {
                let handleText = linked!.handleTypeText(instruction.word2)
                if try !isHandleType(value, handleText) {
                    setInvalidCast(d, value)
                } else if handleText.projected {
                    try castHandleView(d, value, value.handleValue!, handleText)
                } else {
                    setValue(d, value)
                }
            } else if let handle = value.handleValue {
                // An object this host cannot resolve is absent, as a missing entry is.
                if try !tryCastHandleState(d, handle, type) { if handleBinding(handle) == nil { setNothing(d) } else { setInvalidCast(d, value) } }
            } else if value.customTypeName == type && (value.kind == .record || !linked!.namesRecordType(type)) {
                // An external value never passes as a Record type the Program knows (specs/Schemas.md#schema-types-in-scripts).
                setValue(d, value)
            } else if let recordName = value.customTypeName, try tryProjectRecord(d, value, recordName, type) {
            } else if value.kind == .map, let binding = linked!.recordsByName[type] {
                clearStage()
                for name in binding.argumentNames { stageValue(value.asMap!.get(text(name)) ?? .nothing) }
                if processing { call(Int(binding.entryAddress), destination: d) }
            } else {
                setInvalidCast(d, value)
            }
        case .castUnit:
            let value = self.value(x)
            GesCasts.unit(value, instruction.decodedUnit, sink: output(d))
            if isNothing(d) { setInvalidCast(d, value) }
        case .constructData:
            if let positions = linked!.dataConstructionPositions(type: instruction.word1, labels: instruction.a) {
                let type = text(instruction.word1)
                // Read before the construction, whose result may take the register of an argument.
                let arguments = constructionArguments(instruction.word2)
                try GesDataConstruction.create(type, positions: positions, registers: instruction.word2, self, context, sink: output(d))
                if arguments != .absent, isNothing(d), !registers[frameStart + d].isFailure { setInvalidConstruction(d, type, instruction.a, arguments) }
            } else {
                setNothing(d)
            }
        case .splitText: GesTextSplit.split(value(x), value(y), whitespace: instruction.a == 1, sink: output(d))
        case .parseLiteral: try GesLiteralParser.evaluate(value(x), strict: instruction.modifiers & 64 != 0, context: context, state: self, destination: d)
        case .checkCustomType:
            let type = text(instruction.word2)
            setBoolean(d, type.utf8.count > 1 && type.utf8.first == UInt8(ascii: "@") ? try isHandleType(value(x), linked!.handleTypeText(instruction.word2)) : isCustomType(value(x), type))
            if registers[frameStart + d].asBoolean == false { checkCustomTypeWithoutMatch(instruction) }
        case .transactionBegin: executeTransactionBegin(instruction)
        case .transactionArithmetic: try executeTransactionArithmetic(instruction)
        case .transactionStore: try executeTransactionStore(instruction)
        case .transactionVerb: try executeTransactionVerb(instruction)
        case .transactionNext: executeTransactionNext(instruction)
        case .transactionReplace: executeTransactionReplace(instruction)
        case .transactionCommit: try executeTransactionCommit(instruction)
        case .makeHandle: executeMakeHandle(instruction)
        case .failure: executeFailure(instruction)
        case .storeBytes: executeStoreBytes(instruction)
        case .transactionPath: try executeTransactionPath(instruction)
        case .transactionDefaults: executeTransactionDefaults(instruction)
        case .countStore: try executeCountStore(d, linked!.handleTypeText(instruction.word2))
        case .keysOfStore: try executeKeysOfStore(d, linked!.handleTypeText(instruction.word2), instruction.modifiers)
        case .valuesOfStore: try executeValuesOfStore(d, linked!.handleTypeText(instruction.word2), instruction.modifiers)
        case .entriesOfStore: try executeEntriesOfStore(d, linked!.handleTypeText(instruction.word2), instruction.modifiers)
        case .countParts: try executeCountParts(d, linked!.handleTypeText(instruction.word2), value(x))
        case .keysOfParts: try executeKeysOfParts(d, linked!.handleTypeText(instruction.word2), value(x), instruction.modifiers)
        case .valuesOfParts: try executeValuesOfParts(d, linked!.handleTypeText(instruction.word2), value(x), instruction.modifiers)
        case .entriesOfParts: try executeEntriesOfParts(d, linked!.handleTypeText(instruction.word2), value(x), instruction.modifiers)
        case .checkUnit:
            let value = self.value(x)
            setBoolean(d, ((value.kind == .integer || value.kind == .float) || value.spatialValue != nil) && value.unit == instruction.decodedUnit)
        case .checkNumeric: setBoolean(d, value(x).isNumeric)
        case .checkInteger:
            let v = value(x)
            setBoolean(d, v.isNumeric && GesNumber.exactInteger(v.asNumber) != nil)
        case .checkFractional:
            let v = value(x)
            let n = v.asNumber
            setBoolean(d, v.isNumeric && n.isFinite && n != n.rounded(.towardZero))
        case .propertyAccess:
            let key = value(x)
            let value = self.value(y)
            if let integer = key.integerValue {
                value.index(integer, sink: output(d))
            } else if let entry = value.borrowedMapEntry(tag: key) {
                setValue(d, entry)
            } else if let text = key.textValue {
                if let handle = value.handleValue {
                    // `@Root` reads the root only as the member the compiler names; a key a script holds names no type.
                    let second = text.utf8.first == UInt8(ascii: "@") ? text.utf8.dropFirst().first ?? 0 : 0
                    if second >= UInt8(ascii: "A") && second <= UInt8(ascii: "Z") { setNothing(d) } else { try readHandleMember(d, text, handle) }
                } else if text.utf8.first == UInt8(ascii: "@") {
                    registers.setNothing(frameStart + d, frameStart + y)
                } else if let entry = value.borrowedMapEntry(text, linked!.keyPlaces + (ip - 1)) {
                    setValue(d, entry)
                } else {
                    try value.member(text, sink: output(d))
                }
            } else if let handle = key.handleValue, value.kind == .map, let field = value.asMap!.get(handle) {
                setValue(d, field)
            } else {
                registers.setNothing(frameStart + d, frameStart + y, frameStart + x)
            }
        case .bindHandler: if let message = value(x).signatureValue?.makeMessage(values(instruction.word2)) { setMessage(d, message) } else { registers.setNothing(frameStart + d, frameStart + x) }
        case .loadHandler, .loadMessage:
            let shape = list(instruction.opcode == .loadHandler ? instruction.word2 : instruction.word1)
            if shape.isEmpty || (instruction.opcode == .loadMessage && list(instruction.word2).count != shape.count - 1) {
                raiseError("runtime.invalidMessageShape")
                break
            }
            let signature = try GesMessageSignature(name: text(shape[0]), parameters: shape.dropFirst().map(text))
            if instruction.opcode == .loadHandler { setHandler(d, signature) } else if let message = signature.makeMessage(values(instruction.word2)) { setMessage(d, message) } else { setNothing(d) }
        case .loadType: executeLoadType(d, instruction.word1)
        case .typeOf: executeTypeOf(d, x)
        case .checkSignature: executeCheckSignature(d, x, instruction.word2)
        case .createDice:
            let count = Int(instruction.signedWord1)
            let sides = Int(instruction.signedWord2)
            if count <= 0 || sides <= 0 || !runtimeBudget.dice(count: count, sides: sides) {
                setDice(d, [])
                break
            }
            setDice(d, (0..<count).map { _ in Int32(context.random.nextInclusiveInteger(1, Int64(sides))) })
        case .createVector, .createPoint:
            createSpatial(destination: d, start: Int(instruction.signedWord1), point: instruction.opcode == .createPoint)
            clearStage()
        case .createList:
            setList(d, (0..<stageLength).map(staged))
            clearStage()
        case .createMap:
            let layout = linked!.mapLayout(instruction.word1)
            if layout.inputCount == stageLength {
                let stage = frameStart + frameLength
                let staged = UnsafeBufferPointer(start: registers.base + stage, count: stageLength)
                let values = layout.sources.withUnsafeBufferPointer { [GesValue](writing: GesStagedValues(staged: staged, sources: $0)) }
                setMap(d, GesValueMap(canonicalKeys: layout.keys, values: values, shared: layout.shared))
            } else {
                setNothing(d)
            }
            clearStage()
        case .createRange, .createRangeWithStep:
            Self.createRange(value(x), value(y), instruction.opcode == .createRangeWithStep ? value(Int(instruction.a)) : .integer(1), sink: output(d))
        case .createRangeIterator, .createRangeIteratorWithStep, .createRangeIteratorShort:
            let value: GesValue
            if instruction.opcode == .createRangeIteratorShort {
                value = .integerRange(from: Int64(instruction.signedWord1), to: Int64(instruction.signedWord2), step: Int64(Int16(bitPattern: instruction.a)))
            } else {
                value = Self.createRange(self.value(x), self.value(y), instruction.opcode == .createRangeIteratorWithStep ? self.value(Int(instruction.a)) : .integer(1), sink: GesValueFactory())
            }
            createIterator(d, value, context, checkRangeLimit: true)
        case .createRecord:
            guard let binding = linked!.records[instruction.word1] else {
                raiseError(GesDiagnosticCodes.runtimeInvalidRecordConstructor)
                break
            }
            call(Int(binding.entryAddress), destination: d)
        case .createRecordValue:
            let value = self.value(x)
            if let fields = value.asMap, value.kind == .map { setRecord(d, typeName: text(instruction.word2), fields: fields) } else { setInvalidCast(d, value) }
        case .createExternalType:
            try executeCreateExternalType(instruction, context)
            clearStage()
        case .randomPush:
            let seed = value(x)
            if !context.random.push(seed: seed.kind == .integer && !seed.hasUnit ? seed.asInteger : nil) { runtimeBudget.exhaust("MaxRandomScopeDepth", context.runtimeLimits.maxRandomScopeDepth) }
        case .randomPushConstant: if !context.random.push(seed: instruction.integer) { runtimeBudget.exhaust("MaxRandomScopeDepth", context.runtimeLimits.maxRandomScopeDepth) }
        case .randomPop: if !context.random.pop() && !runtimeBudget.isExhausted { raiseError("runtime.randomStackUnderflow") }
        case .iteratorCreate, .iteratorCreateOrJump:
            try executeIteratorCreate(instruction, context)
            if instruction.opcode == .iteratorCreateOrJump, isRegisterData(d) { jumpWithoutIterator(instruction) }
        case .cartesian:
            executeCartesian(d, value(x), value(y), runtimeBudget)
        case .listBuilderCreate, .mapBuilderCreate, .distinctBuilderCreate, .groupBuilderCreate, .orderBuilderCreate:
            let kind: GesCollectionBuilder.Kind
            switch instruction.opcode {
            case .listBuilderCreate: kind = .list
            case .mapBuilderCreate: kind = .map
            case .distinctBuilderCreate: kind = .distinct
            case .groupBuilderCreate: kind = .group
            default: kind = .order
            }
            createBuilder(d, kind)
        case .listBuilderAdd, .mapBuilderAdd, .distinctBuilderAdd, .groupBuilderAdd, .orderBuilderAdd:
            if let builder = self.builder(x) {
                if instruction.opcode == .listBuilderAdd { builder.add(value: value(y), budget: runtimeBudget) } else { builder.add(key: value(y), value: value(Int(instruction.a)), budget: runtimeBudget) }
            }
        case .listBuilderFinish, .mapBuilderFinish, .distinctBuilderFinish, .groupBuilderFinish, .orderBuilderFinishAscending, .orderBuilderFinishDescending:
            if let builder = self.builder(x) { builder.finish(descending: instruction.opcode == .orderBuilderFinishDescending, sink: output(d)) } else { setNothing(d) }
        case .logN: executeLogN(frameStart + d, frameStart + x)
        case .chance: executeChance(d, x, context)
        case .randomTake: executeRandomTake(d, x, y, context)
        case .randomTakeFloat: executeRandomTakeFloat(d, x, y, context)
        case .term: executeTerm(d, x, y)
        case .exp: executeExp(frameStart + d, frameStart + x)
        case .roundHalfEven: executeRoundHalfEven(frameStart + d, frameStart + x)
        case .roundHalfUp: executeRoundHalfUp(frameStart + d, frameStart + x)
        case .roundHalfDown: executeRoundHalfDown(frameStart + d, frameStart + x)
        case .degreeToRadians: executeDegreeToRadians(frameStart + d, frameStart + x)
        case .degreeFromRadians: executeDegreeFromRadians(frameStart + d, frameStart + x)
        case .wrapDegree: executeWrapDegree(frameStart + d, frameStart + x)
        case .sin: executeSin(frameStart + d, frameStart + x)
        case .cos: executeCos(frameStart + d, frameStart + x)
        case .tan: executeTan(frameStart + d, frameStart + x)
        case .asin: executeAsin(frameStart + d, frameStart + x)
        case .acos: executeAcos(frameStart + d, frameStart + x)
        case .atan: executeAtan(frameStart + d, frameStart + x)
        case .atan2: executeAtan2(frameStart + d, frameStart + x, frameStart + y)
        case .hypot2D: executeHypot2D(frameStart + d, frameStart + x, frameStart + y)
        case .hypot3D: executeHypot3D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a))
        case .distance: executeDistance(frameStart + d, frameStart + x, frameStart + y)
        case .distance2D: executeDistance2D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a), frameStart + Int(instruction.b))
        case .distance3D:
            executeDistance3D(
                frameStart + d,
                frameStart + x,
                frameStart + y,
                frameStart + Int(instruction.a),
                frameStart + Int(instruction.b),
                frameStart + Int(instruction.c),
                frameStart + Int(instruction.d)
            )
        case .distanceSquared: executeDistanceSquared(frameStart + d, frameStart + x, frameStart + y)
        case .distanceSquared2D: executeDistanceSquared2D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a), frameStart + Int(instruction.b))
        case .distanceSquared3D:
            executeDistanceSquared3D(
                frameStart + d,
                frameStart + x,
                frameStart + y,
                frameStart + Int(instruction.a),
                frameStart + Int(instruction.b),
                frameStart + Int(instruction.c),
                frameStart + Int(instruction.d)
            )
        case .lengthSquared: executeLengthSquared(frameStart + d, frameStart + x)
        case .lengthSquared2D: executeLengthSquared2D(frameStart + d, frameStart + x, frameStart + y)
        case .lengthSquared3D: executeLengthSquared3D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a))
        case .normalize: executeNormalize(frameStart + d, frameStart + x)
        case .normalize2D: executeNormalize2D(frameStart + d, frameStart + x, frameStart + y)
        case .normalize3D: executeNormalize3D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a))
        case .dot: executeDot(frameStart + d, frameStart + x, frameStart + y)
        case .dot2D: executeDot2D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a), frameStart + Int(instruction.b))
        case .dot3D:
            executeDot3D(
                frameStart + d,
                frameStart + x,
                frameStart + y,
                frameStart + Int(instruction.a),
                frameStart + Int(instruction.b),
                frameStart + Int(instruction.c),
                frameStart + Int(instruction.d)
            )
        case .cross: executeCross(frameStart + d, frameStart + x, frameStart + y)
        case .cross2D: executeCross2D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a), frameStart + Int(instruction.b))
        case .cross3D:
            executeCross3D(
                frameStart + d,
                frameStart + x,
                frameStart + y,
                frameStart + Int(instruction.a),
                frameStart + Int(instruction.b),
                frameStart + Int(instruction.c),
                frameStart + Int(instruction.d)
            )
        case .angleBetween: executeAngleBetween(frameStart + d, frameStart + x, frameStart + y)
        case .angleBetween2D: executeAngleBetween2D(frameStart + d, frameStart + x, frameStart + y, frameStart + Int(instruction.a), frameStart + Int(instruction.b))
        case .angleBetween3D:
            executeAngleBetween3D(
                frameStart + d,
                frameStart + x,
                frameStart + y,
                frameStart + Int(instruction.a),
                frameStart + Int(instruction.b),
                frameStart + Int(instruction.c),
                frameStart + Int(instruction.d)
            )
        case .takeFirst: executeTakeFirst(d, x, Int(instruction.signedWord2))
        case .dropFirst: executeDropFirst(d, x, Int(instruction.signedWord2))
        case .takeLast: executeTakeLast(d, x, Int(instruction.signedWord2))
        case .dropLast: executeDropLast(d, x, Int(instruction.signedWord2))
        case .takeHighest: executeTakeHighest(d, x, Int(instruction.signedWord2))
        case .takeLowest: executeTakeLowest(d, x, Int(instruction.signedWord2))
        case .dropHighest: executeDropHighest(d, x, Int(instruction.signedWord2))
        case .dropLowest: executeDropLowest(d, x, Int(instruction.signedWord2))
        case .oneRandom: executeOneRandom(d, x, context)
        case .takeRandom: executeTakeRandom(d, x, Int(instruction.signedWord2), context)
        case .oneWeighted: executeOneWeighted(d, x, y, context)
        case .takeWeighted: executeTakeWeighted(d, x, Int(instruction.signedWord2), Int(instruction.a), context)
        case .startsWith: executeStartsWith(frameStart + d, frameStart + x, frameStart + y)
        case .endsWith: executeEndsWith(frameStart + d, frameStart + x, frameStart + y)
        case .contains: executeContains(frameStart + d, frameStart + x, frameStart + y)
        case .containsAny: executeContainsAny(d, x, y)
        case .containsAll: executeContainsAll(d, x, y)
        case .hasAny: executeHasAny(d, x)
        case .hasAll: executeHasAll(d, x)
        case .containsValue: executeContainsValue(frameStart + d, frameStart + x, frameStart + y)
        case .union: executeUnion(frameStart + d, frameStart + x, frameStart + y)
        case .intersect: executeIntersect(frameStart + d, frameStart + x, frameStart + y)
        case .zip: executeZip(frameStart + d, frameStart + x, frameStart + y)
        case .keysOfMap: try executeKeysOfMap(d, x)
        case .valuesOfMap: try executeValuesOfMap(d, x)
        case .entriesOfMap: try executeEntriesOfMap(d, x)
        case .first: executeFirst(d, x)
        case .last: executeLast(d, x)
        case .single: executeSingle(d, x)
        case .distinct: executeDistinct(d, x)
        case .sortAscending: executeSortAscending(d, x)
        case .sortDescending: executeSortDescending(d, x)
        case .reverse: executeReverse(d, x)
        case .shuffle: executeShuffle(d, x, context)
        case .hasPattern: executeHasPattern(d, x, Int(instruction.signedWord2), instruction.a, Int(instruction.b))
        case .takePattern: executeTakePattern(d, x, Int(instruction.signedWord2), instruction.a, Int(instruction.b))
        default: break
        }
    }
}

private protocol VmInstrumentation {
    func phaseStarting(_ phase: GesProfilePhase)

    func instructionStarting(_ address: Int)

    func finishSlice()
}

private struct NoInstrumentation: VmInstrumentation {
    @inline(__always) func phaseStarting(_ phase: GesProfilePhase) {}

    @inline(__always) func instructionStarting(_ address: Int) {}

    @inline(__always) func finishSlice() {}
}

private struct ActiveInstrumentation: VmInstrumentation {
    let profiler: any GesProgramProfiler

    @inline(__always) func phaseStarting(_ phase: GesProfilePhase) { profiler.phaseStarting(phase) }

    @inline(__always) func instructionStarting(_ address: Int) { profiler.instructionStarting(address) }

    @inline(__always) func finishSlice() { profiler.finishSlice() }
}

// The staged values of a map literal in the order of its keys.
private struct GesStagedValues: GesArrayWriter {
    let staged: UnsafeBufferPointer<GesValue>
    let sources: UnsafeBufferPointer<Int>

    var count: Int { sources.count }

    @inline(__always)
    func write(to storage: UnsafeMutablePointer<GesValue>) {
        for index in 0..<sources.count {
            let source = staged.baseAddress.unsafelyUnwrapped + sources[index]
            (storage + index).initialize(to: source.pointee.isPayloadFree ? source.pointee.payloadFreeCopy : source.pointee.registerValue)
        }
    }
}
