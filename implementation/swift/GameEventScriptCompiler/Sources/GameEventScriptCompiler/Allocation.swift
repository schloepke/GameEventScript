// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesBinaryBuilder {
    func allocate(_ routine: GesRoutinePlan) {
        // Intervals use instruction ordinals; labels occupy no position.
        let instructions = routine.items.compactMap(\.instruction)
        var intervals: [(start: Int, end: Int)?] = .init(repeating: nil, count: routine.registers)
        for (index, instruction) in instructions.enumerated() {
            let slots = OperandSlots.of(instruction, &operandLayouts)
            for slot in slots.registers {
                let register = Int(instruction.field(slot))
                intervals[register] = (intervals[register]?.start ?? index, index)
            }
            for slot in slots.lists {
                for register in lists[Int(instruction.field(slot))] { intervals[Int(register)] = (intervals[Int(register)]?.start ?? index, index) }
            }
        }
        // Keep values entering a loop alive through its back edge: a later iteration
        // reads them again even if their last textual use precedes other temporaries.
        let addresses = routine.labelAddresses()
        for (index, instruction) in instructions.enumerated() {
            switch instruction.opcode {
            case .jump, .jumpIfTrue, .jumpIfFalse, .jumpIfNotTrue, .jumpIfNothing:
                let start = addresses[Int(instruction.word2)]
                if start > index { continue }
                for register in intervals.indices {
                    if let interval = intervals[register], interval.start < start, interval.end >= start, interval.end < index { intervals[register] = (interval.start, index) }
                }
            default: break
            }
        }
        var mapping: [Int: Int] = [:]
        var next = 0
        for register in routine.pinned.sorted() {
            mapping[register] = next
            next += 1
        }
        var temporaries: [(register: Int, start: Int, end: Int)] = []
        for (register, interval) in intervals.enumerated() {
            if let interval, !routine.pinned.contains(register) { temporaries.append((register, interval.start, interval.end)) }
        }
        temporaries.sort { a, b in a.start == b.start ? a.register < b.register : a.start < b.start }
        var active: [(end: Int, register: Int)] = []
        var free: [Int] = []
        for (id, start, end) in temporaries {
            for index in active.indices.reversed() where active[index].end < start {
                free.append(active[index].register)
                active.remove(at: index)
            }
            let register: Int
            if let reused = free.popLast() {
                register = reused
            } else {
                register = next
                next += 1
            }
            mapping[id] = register
            active.append((end, register))
        }
        for index in routine.items.indices {
            guard case .instruction(let instruction, let location) = routine.items[index] else { continue }
            var fields = instruction.fields
            let slots = OperandSlots.of(instruction, &operandLayouts)
            for slot in slots.registers { fields[slot] = UInt32(mapping[Int(fields[slot])]!) }
            for slot in slots.lists { fields[slot] = UInt32(list(lists[Int(fields[slot])].map { mapping[Int($0)]! })) }
            routine.items[index] = .instruction(instruction.replacing(fields), location: location)
        }
        routine.symbols = routine.symbols.map { ($0.0, mapping[$0.1]!, $0.2) }
        routine.registers = next
    }
}
