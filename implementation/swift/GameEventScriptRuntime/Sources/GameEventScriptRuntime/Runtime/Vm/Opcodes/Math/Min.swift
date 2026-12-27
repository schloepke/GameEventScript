// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeMin(_ destinationRegister: Int, _ sourceRegister: Int, _ otherRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        let y = frameStart + otherRegister
        registers.setMathResult(frameStart + destination, GesComparison.extreme(registers[x].registerValue, registers[y].registerValue, maximum: false), x, y)
    }

    func executeMinNumeric(_ destinationRegister: Int, _ sourceRegister: Int, _ otherRegister: Int) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        let y = frameStart + otherRegister
        guard registers[x].isNumeric, registers[y].isNumeric else { return registers.setNothing(frameStart + destination, x, y) }
        guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(frameStart + destination, x, y) }
        let chooseLeft: Bool
        if let left = registers[x].numericIntegerValue, let right = registers[y].numericIntegerValue {
            chooseLeft = left <= right
        } else {
            chooseLeft = registers[x].asNumber <= registers[y].asNumber
        }
        numericCopy(destinationRegister, chooseLeft ? sourceRegister : otherRegister)
    }
}
