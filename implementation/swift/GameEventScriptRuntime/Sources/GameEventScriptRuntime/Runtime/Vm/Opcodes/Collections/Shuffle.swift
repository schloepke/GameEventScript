// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeShuffle(_ destinationRegister: Int, _ sourceRegister: Int, _ context: GesContext) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        // Shuffling materializes a Range, so it obeys MaxRangeItems like the List cast.
        if GesCollectionOperators.isRange(registers[x]), !context.budget.range(GesCollectionOperators.length(registers[x])) { return setList(destination, []) }
        guard var values = GesCollectionOperators.materialize(registers[x]) else { return registers.setNothing(frameStart + destination, x) }
        if values.count > 1 { for index in stride(from: values.count - 1, through: 1, by: -1) { values.swapAt(index, Int(context.random.nextInclusiveInteger(0, Int64(index)))) } }
        return setList(destination, values)
    }
}
