// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeRandomTake(_ destinationRegister: Int, _ sourceRegister: Int, _ otherRegister: Int, _ context: GesContext) {
        let destination = destinationRegister
        let x = frameStart + sourceRegister
        let y = frameStart + otherRegister
        if registers[x].unit != registers[y].unit { return registers.setInvalidMath(frameStart + destination, x, y) }
        if let av = registers[x].integerValue, let bv = registers[y].integerValue { return setInteger(destination, context.random.nextInclusiveInteger(av, bv), unit: registers[x].unit) }
        return registers[x].asNumber.isFinite && registers[y].asNumber.isFinite
            ? registers[frameStart + destination].setMathFloat(context.random.nextFloat(registers[x].asNumber, registers[y].asNumber), unit: registers[x].unit) : registers.setInvalidMath(frameStart + destination, x, y)
    }
}
