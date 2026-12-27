// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeDegreeToRadians(_ target: Int, _ x: Int) {
        return registers[x].isNumeric && registers[x].asNumber.isFinite && (registers[x].unit == .none || registers[x].unit == .degree) ? registers[target].setMathFloat(registers[x].asNumber / 180 * Double.pi) : registers.setInvalidMath(target, x)
    }
}
