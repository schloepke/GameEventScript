// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeFirst(_ destinationRegister: Int, _ sourceRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        if let iterator = registers[x].iteratorValue {
            defer { iterator.close() }
            guard let first = iterator.next() else { return registers.setNothing(frameStart + destination, x) }
            return setValue(destination, first)
        }
        guard let iterator = GesIterator.make(registers[x].registerValue) else { return registers.setNothing(frameStart + destination, x) }
        return iterator.next(sink: output(destination)) ?? registers.setNothing(frameStart + destination, x)
    }
}
