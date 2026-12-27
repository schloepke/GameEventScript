// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeLast(_ destinationRegister: Int, _ sourceRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        if let iterator = registers[x].iteratorValue {
            defer { iterator.close() }
            guard let first = iterator.next() else { return registers.setNothing(frameStart + destination, x) }

            var last = first
            while let value = iterator.next() { last = value }
            return setValue(destination, last)
        }
        guard GesIterator.make(registers[x].registerValue) != nil else { return registers.setNothing(frameStart + destination, x) }

        if let map = registers[x].asMap { return setValue(destination, map.valueStorage.last ?? .nothing) }
        if registers[x].spatialValue != nil { return setFloat(destination, registers[x].z) }
        return registers[x].index(GesCollectionOperators.length(registers[x].registerValue), sink: output(destination))
    }
}
