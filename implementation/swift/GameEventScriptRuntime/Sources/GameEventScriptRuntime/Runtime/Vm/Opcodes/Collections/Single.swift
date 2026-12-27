// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeSingle(_ destinationRegister: Int, _ sourceRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        if let iterator = registers[x].iteratorValue {
            defer { iterator.close() }
            guard let first = iterator.next() else { return registers.setNothing(frameStart + destination, x) }

            return iterator.next() == nil ? setValue(destination, first) : registers.setNothing(frameStart + destination, x)
        }
        guard let iterator = GesIterator.make(registers[x].registerValue) else { return registers.setNothing(frameStart + destination, x) }

        return GesCollectionOperators.length(registers[x].registerValue) == 1 ? iterator.next(sink: output(destination)) ?? registers.setNothing(frameStart + destination, x) : registers.setNothing(frameStart + destination, x)
    }
}
