// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeReverse(_ destinationRegister: Int, _ sourceRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        if registers[x].integerRangeValue != nil || registers[x].floatRangeValue != nil {

            if let range = registers[x].floatRangeValue, range.count > 0 { return setFloatRangeSlice(destination, range, start: 0, count: range.count, reversed: true) }
            return GesCollectionOperators.reverseRange(registers[x].registerValue, sink: output(destination))
        }
        guard let values = GesCollectionOperators.materialize(registers[x], ranges: false) else { return registers.setNothing(frameStart + destination, x) }
        return setList(destination, values.reversed())
    }
}
