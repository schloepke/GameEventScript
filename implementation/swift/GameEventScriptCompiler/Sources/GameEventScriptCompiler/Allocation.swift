// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Compiler) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

extension GesBinaryBuilder {
    func allocate(_ routine: GesRoutinePlan) {
        // Intervals use instruction ordinals; labels occupy no position.
        let instructions = routine.items.compactMap(\.instruction)
        var intervals: [Int: (Int, Int)] = [:]
        for (index, instruction) in instructions.enumerated() {
            let slots = OperandSlots.of(instruction, &operandLayouts)
            for slot in slots.registers {
                let register = Int(instruction.field(slot))
                intervals[register] = (intervals[register]?.0 ?? index, index)
            }
            for slot in slots.lists {
                for register in lists[Int(instruction.field(slot))] { intervals[Int(register)] = (intervals[Int(register)]?.0 ?? index, index) }
            }
        }
        // Keep values entering a loop alive through its back edge: a later iteration
        // reads them again even if their last textual use precedes other temporaries.
        let addresses = routine.labelAddresses()
        for (index, instruction) in instructions.enumerated() {
            switch instruction.opcode {
            case .jump, .jumpIfTrue, .jumpIfFalse, .jumpIfNotTrue, .jumpIfNothing:
                let start = addresses[Int(instruction.word2)]
                if start <= index { for register in 0..<routine.registers { if let interval = intervals[register], interval.0 < start, interval.1 >= start, interval.1 < index { intervals[register] = (interval.0, index) } } }
            default: break
            }
        }
        var mapping: [Int: Int] = [:]
        var next = 0
        for register in routine.pinned.sorted() {
            mapping[register] = next
            next += 1
        }
        let temporaries = intervals.filter { !routine.pinned.contains($0.key) }.sorted { a, b in a.value.0 == b.value.0 ? a.key < b.key : a.value.0 < b.value.0 }
        var active: [(end: Int, register: Int)] = []
        var free: [Int] = []
        for (id, interval) in temporaries {
            for index in active.indices.reversed() where active[index].end < interval.0 {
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
            active.append((interval.1, register))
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
