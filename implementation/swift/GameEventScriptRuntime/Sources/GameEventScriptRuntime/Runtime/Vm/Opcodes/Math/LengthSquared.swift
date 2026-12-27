// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeLengthSquared(_ target: Int, _ x: Int) {
        if registers[x].isNumeric { return registers[target].setMathFloat(registers[x].asNumber * registers[x].asNumber) }
        return registers[x].spatialValue == nil ? registers.setInvalidMath(target, x) : registers[target].setMathFloat(registers[x].x * registers[x].x + registers[x].y * registers[x].y + registers[x].z * registers[x].z)
    }
}
