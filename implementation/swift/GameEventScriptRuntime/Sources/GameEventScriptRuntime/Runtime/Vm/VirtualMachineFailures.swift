// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// How failures pass through operations (specs/Language.md#passing-failures-on): an operation without a result gives the first
// failure among its operands, and plain Nothing without one. Only the ways that end without a result look for a failure.
extension GesRegisterFile {
    func setNothing(_ destination: Int, _ a: Int) {
        if self[a].isFailure { self[destination] = self[a].registerValue } else { self[destination].setNothing() }
    }

    func setNothing(_ destination: Int, _ a: Int, _ b: Int) {
        setNothing(destination, self[a].isFailure ? a : b)
    }

    func setNothing(_ destination: Int, _ a: Int, _ b: Int, _ c: Int) {
        if self[a].isFailure { setNothing(destination, a) } else { setNothing(destination, b, c) }
    }

    func setNothing(_ destination: Int, _ a: Int, _ b: Int, _ c: Int, _ d: Int) {
        if self[a].isFailure { setNothing(destination, a) } else { setNothing(destination, b, c, d) }
    }

    func setNothing(_ destination: Int, _ a: Int, _ b: Int, _ c: Int, _ d: Int, _ e: Int, _ f: Int) {
        if self[a].isFailure { setNothing(destination, a) } else if self[b].isFailure { setNothing(destination, b) } else { setNothing(destination, c, d, e, f) }
    }

    // The result of an operation that may be Nothing.
    func setResult(_ destination: Int, _ result: GesValue, _ a: Int) {
        if result.isNothing { setNothing(destination, a) } else { self[destination] = result }
    }

    func setResult(_ destination: Int, _ result: GesValue, _ a: Int, _ b: Int) {
        if result.isNothing { setNothing(destination, a, b) } else { self[destination] = result }
    }

    func setResult(_ destination: Int, _ result: GesValue, _ a: Int, _ b: Int, _ c: Int) {
        if result.isNothing { setNothing(destination, a, b, c) } else { self[destination] = result }
    }
}

extension GesValue {
    // The first failure of values, or plain Nothing.
    static func firstFailure(_ values: [GesValue]) -> GesValue { values.first(where: \.isFailure) ?? .nothing }
}

extension GesVirtualMachine {
    private static let wholeRecord = UInt16.max
    private static let elementFlag: UInt8 = 0x20
    private static let checkedCastFlag: UInt8 = 0x40

    // A failure of a hot opcode's operand, or plain Nothing. Never inlined, so that the dispatch loop holds no register copy for it.
    @inline(never)
    func handOn(_ destination: Int, _ a: Int) { registers.setNothing(frameStart + destination, frameStart + a) }

    // The first failure among the staged registers, or plain Nothing.
    func setNothingOfStage(_ destination: Int) {
        setValue(destination, GesValue.firstFailure((0..<stageLength).map(staged)))
    }

    // Failure: makes a failure of a tag and details, or reads one (specs/Bytecode.md#failures).
    func executeFailure(_ instruction: GesBytecodeInstruction) {
        let destination = Int(instruction.word0)
        let x = value(Int(instruction.word1))
        switch GesFailureMode(rawValue: instruction.a) {
        case .create: setValue(destination, GesValue.makeFailure(tag: x, details: .nothing))
        case .createWithDetails: setValue(destination, GesValue.makeFailure(tag: x, details: value(Int(instruction.word2))))
        case .test: setBoolean(destination, x.isFailure)
        case .tag: setValue(destination, x.failureTagName.map(GesValue.tag) ?? .nothing)
        case .details: setValue(destination, x.failureDetails)
        case nil: break
        }
    }

    // Both compilers end an operation over a source that is not valid at a LoadNothing of the result's register, which the valid
    // way jumps over. The rules below find this LoadNothing, write the failure instead of it and go on behind it
    // (specs/Bytecode.md#failures-of-invalid-sources). They run only when there is a failure.

    // Whether the instruction is such a LoadNothing: the one before it jumps behind it, directly or to where a jump there leads.
    private func isInvalidResult(_ address: Int) -> Bool {
        let code = program.code.instructions
        guard address > 0, address < code.count, code[address].opcode == .loadNothing, code[address - 1].opcode == .jump else { return false }
        let target = Int(code[address - 1].word2)
        return target == address + 1 || address + 1 < code.count && code[address + 1].opcode == .jump && Int(code[address + 1].word2) == target
    }

    private func endWithFailure(_ failure: GesValue, _ invalidResult: Int) {
        setValue(Int(program.code.instructions[invalidResult].word0), failure)
        ip = invalidResult + 1
    }

    // IteratorCreateOrJump without an iterator, whose destination holds the failure or plain Nothing.
    func jumpWithoutIterator(_ instruction: GesBytecodeInstruction) {
        let destination = Int(instruction.word0)
        let target = Int(instruction.word2)
        let failure = value(destination)
        if failure.isFailure {
            setNothing(destination)
            if isInvalidResult(target) { return endWithFailure(failure, target) }
            if let result = foldResult(target) { return endWithFailure(failure, result) }
        }
        ip = target
    }

    // `:fold` over combined sources evaluates its seed behind the iterator and then tests a register that says whether there is
    // one. A seed without effects needs no evaluation when the source is a failure.
    private func foldResult(_ target: Int) -> Int? {
        let code = program.code.instructions
        guard target == ip + 1, code[ip].opcode == .loadTrue else { return nil }
        for address in target..<max(target, code.count) {
            let instruction = code[address]
            switch instruction.opcode {
            case .jumpIfNotTrue: return instruction.word1 == code[ip].word0 && isInvalidResult(Int(instruction.word2)) ? Int(instruction.word2) : nil
            case .loadNothing, .loadTrue, .loadFalse, .loadInteger, .loadFloat, .loadPercentage, .loadText, .loadTag, .move,
                .stageRegister, .stageNothing, .stageTrue, .stageFalse, .stageInteger, .stageFloat, .stageText, .stageTag, .stagePercentage, .createList, .createMap:
                continue
            default: return nil
            }
        }
        return nil
    }

    // JumpIfNothing of a failure: a store read that only feeds a selector, or an element a typed list field cannot take.
    @inline(never)
    func jumpWithFailure(_ instruction: GesBytecodeInstruction) {
        let target = Int(instruction.word2)
        // A field's default stands directly behind its test and replaces the failure.
        if target != ip + 1 {
            let failure = value(Int(instruction.word1))
            if isInvalidResult(target) { return endWithFailure(failure, target) }
            let code = program.code.instructions
            if target + 1 < code.count, code[target].opcode == .iteratorClose {
                let result = code[target + 1].opcode == .jump ? Int(code[target + 1].word2) : target + 1
                if isInvalidResult(result) {
                    let closed = Int(code[target].word1)
                    if let iterator = self.iterator(closed) { iterator.close() }
                    setNothing(closed)
                    return endWithFailure(failure, result)
                }
            }
        }
        ip = target
    }

    // CheckType of a failure in front of a selector that takes only some kinds: the checks all lead to the LoadNothing that the
    // iterator or the operation behind them leads to as well.
    @inline(never)
    func checkTypeOfFailure(_ check: Int, _ failure: GesValue, _ type: GesBytecodeTypeKind) {
        let code = program.code.instructions

        func combines(_ opcode: GesBytecodeOpCode) -> Bool { opcode == .union || opcode == .intersect || opcode == .subtract }

        if type == .nothing {
            // The check behind the operation of a combined source, which has handed the failure on.
            guard ip >= 2, combines(code[ip - 2].opcode), code[ip - 2].word0 == code[ip - 1].word1, ip < code.count else { return }
            let end = code[ip]
            if end.opcode == .jumpIfTrue, Int(end.word1) == check, isInvalidResult(Int(end.word2)) { endWithFailure(failure, Int(end.word2)) }
            return
        }

        var address = ip
        while address + 1 < code.count {
            let jump = code[address]
            let next = code[address + 1]
            guard Int(jump.word1) == check else { return }
            if jump.opcode == .jumpIfTrue, next.opcode == .checkType, Int(next.word0) == check {
                address += 2
                continue
            }
            guard jump.opcode == .jumpIfNotTrue, isInvalidResult(Int(jump.word2)) else { return }
            var checks = next.opcode == .iteratorCreateOrJump && next.word2 == jump.word2
            if !checks, combines(next.opcode), address + 3 < code.count {
                let result = code[address + 2]
                let end = code[address + 3]
                checks =
                    result.opcode == .checkType && result.word2 == GesBytecodeTypeKind.nothing.rawValue && result.word1 == next.word0
                    && end.opcode == .jumpIfTrue && end.word1 == result.word0 && end.word2 == jump.word2
            }
            if checks { endWithFailure(failure, Int(jump.word2)) }
            return
        }
    }

    // CheckCustomType of a failure where a parameter or field takes one of several handle types: checks of one register that all
    // jump behind a LoadNothing of it, which the failure passes.
    func checkCustomTypeOfFailure(_ instruction: GesBytecodeInstruction) {
        let code = program.code.instructions
        var address = ip
        while address + 1 < code.count {
            let jump = code[address]
            guard jump.opcode == .jumpIfTrue, jump.word1 == instruction.word0 else { return }
            let next = code[address + 1]
            if next.opcode == .checkCustomType, next.word1 == instruction.word1, next.word0 == instruction.word0 {
                address += 2
                continue
            }
            if next.opcode == .loadNothing, next.word0 == instruction.word1, instruction.word1 != instruction.word0, Int(jump.word2) == address + 2 { ip = Int(jump.word2) }
            return
        }
    }

    // Whether a verb at a field, at one of its elements or at a whole entry would write a failure or names its place with one, which
    // rejects the block (specs/Language.md#failures-in-a-transaction). A failure its value held before the cast to the field's type
    // counts too, since the cast may give a value without it.
    func rejectsFailure(_ storage: GesStorage, _ instruction: GesBytecodeInstruction, isCast: Bool) -> Bool {
        let target = frameStart + Int(instruction.word2)
        let written = frameStart + Int(instruction.a)
        let isElement = instruction.modifiers & Self.elementFlag != 0
        if !registers[target].isFailure && !registers[written].holdsFailure && !(isElement && value(Int(instruction.b)).isFailure) && !(isCast && value(Int(instruction.d)).holdsFailure) { return false }
        if storage.rejectFailure(registers[target], nil, "") { return true }
        let entry = registers[target].handleValue
        var path = instruction.c == Self.wholeRecord ? "" : verbField(storage, instruction)
        if isElement {
            let index = value(Int(instruction.b))
            if storage.rejectFailure(index, entry, path) { return true }
            if let integer = index.integerValue { path += "[\(integer)]" }
        }
        return isCast && storage.rejectFailure(value(Int(instruction.d)), entry, path) || storage.rejectFailure(registers[written], entry, path)
    }

    func rejectsFailureInVerb(_ storage: GesStorage, _ kind: GesTransactionVerbKind, _ instruction: GesBytecodeInstruction) -> Bool {
        let target = frameStart + Int(instruction.word2)
        if registers[target].isFailure { return storage.rejectFailure(registers[target], nil, "") }
        guard kind == .append else { return false }
        let written = appendedRegister(instruction)
        return registers[written].holdsFailure && storage.rejectFailure(registers[written], registers[target].handleValue, verbField(storage, instruction))
    }

    func rejectsFailureAtPath(_ storage: GesStorage, _ instruction: GesBytecodeInstruction, _ operand: GesValue) -> Bool {
        let target = frameStart + Int(instruction.word2)
        if registers[target].isFailure { return storage.rejectFailure(registers[target], nil, "") }
        let template = linked!.changePath(instruction.c)
        let isCast = instruction.modifiers & Self.checkedCastFlag != 0
        let indexes = (0...template.lastStep).count { template.step($0).index != 0 }
        if indexes == 0 && !isCast { return operand.holdsFailure && storage.rejectFailure(operand, registers[target].handleValue, template.text ?? "") }
        let list = program.uint16IndexLists[Int(instruction.b)]
        var isFailing = operand.holdsFailure
        for position in 0..<indexes where value(Int(list[position])).isFailure { isFailing = true }
        if isCast && value(Int(list.last!)).holdsFailure { isFailing = true }
        if !isFailing { return false }
        let entry = registers[target].handleValue
        var path = ""
        var at = 0
        for step in 0...template.lastStep {
            if step > 0 { path += "." }
            path += template.step(step).name
            if template.step(step).index == 0 { continue }
            let index = value(Int(list[at]))
            at += 1
            if storage.rejectFailure(index, entry, path) { return true }
            if let integer = index.integerValue { path += "[\(integer)]" }
        }
        return isCast && storage.rejectFailure(value(Int(list.last!)), entry, path) || storage.rejectFailure(operand, entry, path)
    }

    // The name of the field a verb's operand names, empty where its store is not known.
    private func verbField(_ storage: GesStorage, _ instruction: GesBytecodeInstruction) -> String {
        let name = text(instruction.word1)
        if let routed = storage.routed(name) { return Int(instruction.c) < routed.fieldNames.count ? routed.fieldNames[Int(instruction.c)] : "" }
        guard let store = storage.store(name) else { return "" }
        let field = store.operandField(Int(instruction.c))
        return field >= 0 ? store.fieldName(field) : ""
    }

    // The register of the value an append writes: what the value was before a cast to the element type, where that held a failure,
    // since the cast of a failure to Boolean, Text, List, Map or Dice gives a value without it.
    private func appendedRegister(_ instruction: GesBytecodeInstruction) -> Int {
        let written = frameStart + Int(instruction.a)
        if registers[written].holdsFailure || ip < 2 { return written }
        let cast = program.code.instructions[ip - 2]
        guard cast.opcode == .cast, cast.word0 == instruction.a, cast.word1 != instruction.a else { return written }
        let source = frameStart + Int(cast.word1)
        return registers[source].holdsFailure ? source : written
    }
}
