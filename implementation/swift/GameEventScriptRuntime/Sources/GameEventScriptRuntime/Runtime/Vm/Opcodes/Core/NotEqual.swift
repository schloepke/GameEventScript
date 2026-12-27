// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeNotEqual(_ target: Int, _ x: Int, _ y: Int) {
        let kind = registers[x].kind
        // The frequent kinds compare in place, without copying the registers.
        if kind == registers[y].kind {
            if kind == .integer { return registers[target].setBoolean(!(registers[x].integerValue == registers[y].integerValue && registers[x].unit == registers[y].unit)) }
            if kind == .tag { return registers[target].setBoolean(!registers[x].equalsTag(registers[y])) }
            if kind == .text { return registers[target].setBoolean(!registers[x].equalsText(registers[y])) }
        }
        if kind == .nothing || registers[y].isNothing { return registers.setNothing(target, x, y) }
        return registers[target].setBoolean(GesComparison.equal(registers[x].registerValue, registers[y].registerValue) == false)
    }
}
