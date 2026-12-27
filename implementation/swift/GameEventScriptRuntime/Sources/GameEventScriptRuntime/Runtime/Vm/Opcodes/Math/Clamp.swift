// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeClamp(_ target: Int, _ x: Int, _ y: Int, _ operandA: Int) {
        let upper = operandA
        // Date and time values take part only within one ordered type (specs/Semantics/Time.md#comparison).
        if registers[x].isTemporalValue {
            registers.setMathResult(target, Self.clampTemporal(registers[x], registers[y], registers[upper]), x, y, upper)
            return
        }
        guard registers[x].unit == registers[y].unit, registers[y].unit == registers[upper].unit, registers[x].isNumeric, registers[y].isNumeric, registers[upper].isNumeric else { return registers.setInvalidMath(target, x, y, operandA) }
        if let av = registers[x].integerValue, let bv = registers[y].integerValue, let cv = registers[upper].integerValue {
            return registers[target].setInteger(Swift.min(Swift.max(av, Swift.min(bv, cv)), Swift.max(bv, cv)), unit: registers[x].unit)
        }
        return registers[target].setMathFloat(Swift.min(Swift.max(registers[x].asNumber, Swift.min(registers[y].asNumber, registers[upper].asNumber)), Swift.max(registers[y].asNumber, registers[upper].asNumber)), unit: registers[x].unit)
    }

    private static func clampTemporal(_ value: GesValue, _ minimum: GesValue, _ maximum: GesValue) -> GesValue {
        guard let bounds = GesTemporalOperations.compare(minimum, maximum) else { return .nothing }
        let lower = bounds <= 0 ? minimum : maximum
        let upper = bounds <= 0 ? maximum : minimum
        guard let below = GesTemporalOperations.compare(value, lower), let above = GesTemporalOperations.compare(value, upper) else { return .nothing }
        return below < 0 ? lower : above > 0 ? upper : value
    }

    func executeClampNumeric(_ target: Int, _ x: Int, _ y: Int, _ operandA: Int) {
        let upper = operandA
        guard registers[x].isNumeric, registers[y].isNumeric, registers[upper].isNumeric else { return registers.setNothing(target, x, y, operandA) }
        guard registers[x].unit == registers[y].unit, registers[y].unit == registers[upper].unit else { return registers.setInvalidMath(target, x, y, operandA) }
        if let av = registers[x].numericIntegerValue, let bv = registers[y].numericIntegerValue, let cv = registers[upper].numericIntegerValue {
            return registers[target].setInteger(Swift.min(Swift.max(av, Swift.min(bv, cv)), Swift.max(bv, cv)), unit: registers[x].unit)
        }
        return registers[target].setMathFloat(Swift.min(Swift.max(registers[x].asNumber, Swift.min(registers[y].asNumber, registers[upper].asNumber)), Swift.max(registers[y].asNumber, registers[upper].asNumber)), unit: registers[x].unit)
    }
}
