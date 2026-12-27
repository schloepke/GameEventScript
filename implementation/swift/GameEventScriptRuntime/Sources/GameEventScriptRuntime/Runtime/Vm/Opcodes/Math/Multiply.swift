// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    // Integer operands are the hot case and run inline in dispatch; every other
    // combination, including overflow, takes the general body.
    // Inlining this fast path is measured: without it the performance.core/case-0005 run is about 2% slower.
    @inline(__always)
    func executeMultiply(_ target: Int, _ x: Int, _ y: Int) {
        guard registers[x].kind == .integer, registers[y].kind == .integer, !registers[x].hasUnit || !registers[y].hasUnit else { return executeMultiplyGeneral(target, x, y) }
        let unit = registers[x].hasUnit ? registers[x].unit : registers[y].unit
        let (result, overflow) = registers[x].integerValue!.multipliedReportingOverflow(by: registers[y].integerValue!)
        if overflow { return executeMultiplyGeneral(target, x, y) }
        registers[target].setInteger(result, unit: unit)
    }

    func executeMultiplyGeneral(_ target: Int, _ x: Int, _ y: Int) {
        if registers[x].kind == .integer && registers[y].kind == .integer {
            let av = registers[x].integerValue!
            let bv = registers[y].integerValue!
            guard let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else {
                registers.setInvalidMath(target, x, y)
                return
            }
            let (result, overflow) = av.multipliedReportingOverflow(by: bv)
            if overflow {
                registers[target].setMathFloat(Double(av) * Double(bv), unit: unit)
                return
            }
            registers[target].setInteger(result, unit: unit)
            return
        }
        if registers[x].isNothing || registers[y].isNothing { return registers.setNothing(target, x, y) }
        // `Duration × n` and `n × Duration` (specs/Semantics/Time.md#arithmetic).
        if registers[x].kind == .duration || (registers[x].kind == .integer || registers[x].kind == .float) && registers[y].kind == .duration {
            registers.setMathResult(target, GesTemporalOperations.multiply(registers[x], registers[y]), x, y)
            return
        }
        switch registers[x].kind {
        case .float where registers[y].kind == .float:
            guard let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else { return registers.setInvalidMath(target, x, y) }
            let left = registers[x].floatValue!
            let right = registers[y].floatValue!
            let result = left * right
            return registers[target].setMathFloat(result, unit: unit)
        case .integer where registers[y].kind == .float:
            guard let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else { return registers.setInvalidMath(target, x, y) }
            let left = Double(registers[x].integerValue!)
            let right = registers[y].floatValue!
            let result = left * right
            return registers[target].setMathFloat(result, unit: unit)
        case .float where registers[y].kind == .integer:
            guard let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else { return registers.setInvalidMath(target, x, y) }
            let left = registers[x].floatValue!
            let right = Double(registers[y].integerValue!)
            let result = left * right
            return registers[target].setMathFloat(result, unit: unit)
        default: break
        }
        guard !percentageMismatch(x, y), let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else { return registers.setInvalidMath(target, x, y) }
        if registers[x].spatialValue != nil || registers[y].spatialValue != nil {
            if registers[x].kind == .vector && registers[y].asNumber.isFinite {
                return registers[target].setMathVector(x: registers[x].x * registers[y].asNumber, y: registers[x].y * registers[y].asNumber, z: registers[x].z * registers[y].asNumber, unit: unit)
            }
            if registers[y].kind == .vector && registers[x].asNumber.isFinite {
                return registers[target].setMathVector(x: registers[y].x * registers[x].asNumber, y: registers[y].y * registers[x].asNumber, z: registers[y].z * registers[x].asNumber, unit: unit)
            }
            return registers.setInvalidMath(target, x, y)
        }
        let left = registers[x].asNumber
        let right = registers[y].asNumber
        return registers[x].kind == .percentage && registers[y].kind == .percentage ? registers[target].setMathPercentage(left * right) : registers[target].setMathFloat(left * right, unit: unit)
    }

    func executeMultiplyNumeric(_ target: Int, _ x: Int, _ y: Int) {
        guard registers[x].isNumeric, registers[y].isNumeric else { return registers.setNothing(target, x, y) }
        if let av = registers[x].numericIntegerValue, let bv = registers[y].numericIntegerValue {
            guard let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else {
                registers.setInvalidMath(target, x, y)
                return
            }
            let (result, overflow) = av.multipliedReportingOverflow(by: bv)
            if overflow {
                registers[target].setMathFloat(Double(av) * Double(bv), unit: unit)
                return
            }
            registers[target].setInteger(result, unit: unit)
            return
        }
        guard !percentageMismatch(x, y), let unit = GesQuantityUnit.product(registers[x].unit, registers[y].unit) else { return registers.setInvalidMath(target, x, y) }
        let left = registers[x].asNumber
        let right = registers[y].asNumber
        return registers[x].kind == .percentage && registers[y].kind == .percentage ? registers[target].setMathPercentage(left * right) : registers[target].setMathFloat(left * right, unit: unit)
    }
}
