// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeCount(_ destinationRegister: Int, _ sourceRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        if let iterator = registers[x].iteratorValue {
            defer { iterator.close() }
            var count: Int64 = 0
            while iterator.next() != nil { count += 1 }
            return setInteger(destination, count)
        }
        // Lists and Maps know their length, as in C#; asking whether they count would allocate an iterator.
        let kind = registers[x].kind
        if kind == .list || kind == .map { return setInteger(destination, Int64(registers[x].length)) }
        if registers[x].isNothing { return setInteger(destination, 0) }
        if let set = registers[x].registerValue.handlerSetPayload { return setInteger(destination, Int64(set.count)) }
        if registers[x].kind == .series || registers[x].kind == .external || GesIterator.make(registers[x].registerValue) == nil { return registers.setNothing(frameStart + destination, x) }
        return setInteger(destination, GesCollectionOperators.length(registers[x].registerValue))
    }
}
