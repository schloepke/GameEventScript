// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    // Quotient unit by the derivation table; a percentage divided by a quantity stays unsupported.
    private func divisionUnit(_ x: Int, _ y: Int) -> GesQuantityUnit? {
        if registers[x].kind == .percentage && registers[y].hasUnit || percentageMismatch(x, y) { return nil }
        return GesQuantityUnit.quotient(registers[x].unit, registers[y].unit)
    }

    func executeDivide(_ target: Int, _ x: Int, _ y: Int) {
        if registers[x].isNothing || registers[y].isNothing { return registers.setNothing(target, x, y) }
        switch registers[x].kind {
        case .integer where registers[y].kind == .integer:
            let av = registers[x].integerValue!
            let bv = registers[y].integerValue!
            guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathFloat(Double(av) / Double(bv), unit: unit)
        case .float where registers[y].kind == .float:
            guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
            let left = registers[x].floatValue!
            let right = registers[y].floatValue!
            let result = left / right
            return registers[target].setMathFloat(result, unit: unit)
        case .integer where registers[y].kind == .float:
            guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
            let left = Double(registers[x].integerValue!)
            let right = registers[y].floatValue!
            let result = left / right
            return registers[target].setMathFloat(result, unit: unit)
        case .float where registers[y].kind == .integer:
            guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
            let left = registers[x].floatValue!
            let right = Double(registers[y].integerValue!)
            let result = left / right
            return registers[target].setMathFloat(result, unit: unit)
        default: break
        }
        guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
        if registers[x].spatialValue != nil || registers[y].spatialValue != nil {
            guard registers[x].kind == .vector, registers[y].asNumber.isFinite, registers[y].asNumber != 0 else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathVector(x: registers[x].x / registers[y].asNumber, y: registers[x].y / registers[y].asNumber, z: registers[x].z / registers[y].asNumber, unit: unit)
        }
        let left = registers[x].asNumber
        let right = registers[y].asNumber
        return registers[x].kind == .percentage && registers[y].kind != .percentage ? registers[target].setMathPercentage(left / right) : registers[target].setMathFloat(left / right, unit: unit)
    }

    func executeDivideNumeric(_ target: Int, _ x: Int, _ y: Int) {
        guard registers[x].isNumeric, registers[y].isNumeric else { return registers.setNothing(target, x, y) }
        if let av = registers[x].numericIntegerValue, let bv = registers[y].numericIntegerValue {
            guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathFloat(Double(av) / Double(bv), unit: unit)
        }
        guard let unit = divisionUnit(x, y) else { return registers.setInvalidMath(target, x, y) }
        let left = registers[x].asNumber
        let right = registers[y].asNumber
        return registers[x].kind == .percentage && registers[y].kind != .percentage ? registers[target].setMathPercentage(left / right) : registers[target].setMathFloat(left / right, unit: unit)
    }
}
