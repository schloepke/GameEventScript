// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    // Indices are absolute register offsets decoded by the dispatcher. Integer operands with
    // matching units are the hot case and run inline; everything else, including overflow,
    // takes the general body.
    // Inlining this fast path is measured: without it the performance.core/case-0005 run is about 2% slower.
    @inline(__always)
    func executeAdd(_ destination: Int, _ x: Int, _ y: Int) {
        guard registers[x].kind == .integer, registers[y].kind == .integer, registers[x].unit == registers[y].unit else { return executeAddGeneral(destination, x, y) }
        let unit = registers[x].unit
        let (result, overflow) = registers[x].integerValue!.addingReportingOverflow(registers[y].integerValue!)
        if overflow { return executeAddGeneral(destination, x, y) }
        registers[destination].setInteger(result, unit: unit)
    }

    func executeAddGeneral(_ destination: Int, _ x: Int, _ y: Int) {
        let leftKind = registers[x].kind
        let rightKind = registers[y].kind
        switch leftKind {
        case .integer where rightKind == .integer:
            let left = registers[x].integerValue!
            let right = registers[y].integerValue!
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(destination, x, y) }
            let (result, overflow) = left.addingReportingOverflow(right)
            if overflow { return registers[destination].setMathFloat(Double(left) + Double(right), unit: unit) }
            registers[destination].setInteger(result, unit: unit)
        case .float where rightKind == .float:
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(destination, x, y) }
            let result = registers[x].floatValue! + registers[y].floatValue!
            registers[destination].setMathFloat(result, unit: unit)
        case .integer where rightKind == .float:
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(destination, x, y) }
            let result = Double(registers[x].integerValue!) + registers[y].floatValue!
            registers[destination].setMathFloat(result, unit: unit)
        case .float where rightKind == .integer:
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(destination, x, y) }
            let result = registers[x].floatValue! + Double(registers[y].integerValue!)
            registers[destination].setMathFloat(result, unit: unit)
        case .percentage where rightKind == .percentage:
            let result = registers[x].asNumber + registers[y].asNumber
            registers[destination].setMathPercentage(result)
        case .vector where rightKind == .vector, .point where rightKind == .vector:
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(destination, x, y) }
            let vx = registers[x].x + registers[y].x
            let vy = registers[x].y + registers[y].y
            let vz = registers[x].z + registers[y].z
            if leftKind == .point { return registers[destination].setMathPoint(x: vx, y: vy, z: vz, unit: unit) }
            registers[destination].setMathVector(x: vx, y: vy, z: vz, unit: unit)
        case .nothing,
            _ where rightKind == .nothing:
            registers.setInvalidMath(destination, x, y)
        case .text,
            _ where rightKind == .text:
            let result = registers[x].toText + registers[y].toText
            registers[destination].setText(result)
        case .list:
            let result = registers[x].listValue! + [registers[y].registerValue]
            registers[destination].setList(result)
            checkValueDepth(absolute: destination)
        case _ where rightKind == .list:
            let result = [registers[x].registerValue] + registers[y].listValue!
            registers[destination].setList(result)
            checkValueDepth(absolute: destination)
        // Date and time values (specs/Semantics/Time.md#arithmetic); a seconds Quantity counts as an exact Duration.
        case _ where registers[x].isTemporalValue || (leftKind == .integer || leftKind == .float) && registers[y].isTemporalValue:
            let left = registers[x]
            let right = registers[y]
            registers.setMathResult(destination, GesTemporalOperations.join(left, right) ?? GesTemporalOperations.add(left, right), x, y)
        // Bytes join only Bytes, Text and Lists; any other partner yields nothing.
        case .bytes,
            _ where rightKind == .bytes:
            guard let left = registers[x].bytesValue, let right = registers[y].bytesValue else { return registers.setInvalidMath(destination, x, y) }
            registers[destination].setBytes(left + right)
        case .dice,
            _ where rightKind == .dice:
            if let dice = registers[x].diceRolls, GesMath.validFace(registers[y].registerValue) {
                let result = dice + [Int32(registers[y].asInteger)]
                return registers[destination].setDice(result)
            }
            if let dice = registers[y].diceRolls, GesMath.validFace(registers[x].registerValue) {
                let result = [Int32(registers[x].asInteger)] + dice
                return registers[destination].setDice(result)
            }
            registers.setInvalidMath(destination, x, y)
        case .vector, .point,
            _ where rightKind == .vector || rightKind == .point:
            registers.setInvalidMath(destination, x, y)
        case .percentage:
            registers.setInvalidMath(destination, x, y)
        case _ where rightKind == .percentage:
            guard registers[x].unit.acceptsPercentage else { return registers.setInvalidMath(destination, x, y) }
            let left = registers[x].asNumber
            let result = left + left * registers[y].asNumber
            let unit = registers[x].unit
            registers[destination].setMathFloat(result, unit: unit)
        default:
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(destination, x, y) }
            let result = registers[x].asNumber + registers[y].asNumber
            registers[destination].setMathFloat(result, unit: unit)
        }
    }

    func executeAddNumeric(_ target: Int, _ x: Int, _ y: Int) {
        guard registers[x].isNumeric, registers[y].isNumeric else { return registers.setNothing(target, x, y) }
        if let av = registers[x].numericIntegerValue, let bv = registers[y].numericIntegerValue {
            guard registers[x].unit == registers[y].unit else {
                registers.setInvalidMath(target, x, y)
                return
            }
            let unit = registers[x].unit
            let (result, overflow) = av.addingReportingOverflow(bv)
            if overflow {
                registers[target].setMathFloat(Double(av) + Double(bv), unit: unit)
                return
            }
            registers[target].setInteger(result, unit: unit)
            return
        }
        let left = registers[x].asNumber
        let right = registers[y].asNumber
        if registers[x].kind == .percentage {
            guard registers[y].kind == .percentage else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathPercentage(left + right)
        }
        if registers[y].kind == .percentage {
            guard registers[x].unit.acceptsPercentage else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathFloat(left + left * right, unit: registers[x].unit)
        }
        guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
        return registers[target].setMathFloat(left + right, unit: registers[x].unit)
    }
}
