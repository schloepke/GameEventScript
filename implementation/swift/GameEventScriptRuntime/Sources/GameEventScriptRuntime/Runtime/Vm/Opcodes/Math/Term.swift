// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeTerm(_ destinationRegister: Int, _ sourceRegister: Int, _ otherRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        let y = frameStart + otherRegister
        return registers[y].isNumeric && !registers[x].isNothing ? GesSeriesValue.term(registers[x].registerValue, index: registers[y].asInteger, sink: output(destination)) : registers.setNothing(frameStart + destination, x, y)
    }
}
