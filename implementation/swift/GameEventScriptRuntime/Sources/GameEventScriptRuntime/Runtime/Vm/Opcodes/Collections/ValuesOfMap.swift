// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeValuesOfMap(_ destinationRegister: Int, _ sourceRegister: Int) throws {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        guard let map = try registers[x].asMap ?? registers[x].externalMap() else { return registers.setNothing(frameStart + destination, x) }

        return setList(destination, map.values)
    }
}
