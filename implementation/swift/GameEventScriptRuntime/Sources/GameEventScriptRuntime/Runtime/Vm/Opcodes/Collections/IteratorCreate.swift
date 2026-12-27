// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeIteratorCreate(_ instruction: GesBytecodeInstruction, _ context: GesContext) throws {
        let mode = instruction.modifiers >> 5
        let destination = Int(instruction.word0)
        if mode == 0 {
            createIterator(destination, value(Int(instruction.word1)), context)
            return
        }
        let result: GesIterator?
        let failure: GesValue
        if mode == 6 {
            let source = value(Int(instruction.word1))
            failure = GesValue.firstFailure([source])
            if let map = try source.materializedMap() { result = GesEntriesIterator(map, budget: context.budget) } else { result = nil }
        } else {
            let sources = linked!.program.uint16IndexLists[Int(instruction.word1)].map { value(Int($0)) }
            failure = GesValue.firstFailure(sources)
            result = GesCompoundSources.create(sources, mode: mode, budget: context.budget)
        }
        if let result { setIterator(destination, result) } else { setValue(destination, failure) }
    }
}
