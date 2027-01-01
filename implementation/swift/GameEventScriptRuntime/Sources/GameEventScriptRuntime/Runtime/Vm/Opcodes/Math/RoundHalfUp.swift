// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    func executeRoundHalfUp(_ target: Int, _ x: Int) {
        guard registers[x].isNumeric else { return registers.setInvalidMath(target, x) }
        let n = registers[x].asNumber
        // Rounding keeps the quantity unit; percentages and Booleans have none.
        let unit = registers[x].unit
        let result = n.rounded(.toNearestOrAwayFromZero)
        return registers[target].setInteger(GesNumber.saturatedInteger(result), unit: unit)
    }
}
