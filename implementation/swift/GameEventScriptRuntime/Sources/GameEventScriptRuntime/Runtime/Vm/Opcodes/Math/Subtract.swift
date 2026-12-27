// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesVirtualMachine {
    func executeSubtract(_ target: Int, _ x: Int, _ y: Int) {
        // Date and time values (specs/Semantics/Time.md#arithmetic); a seconds Quantity counts as an exact Duration.
        if registers[x].isTemporalValue || (registers[x].kind == .integer || registers[x].kind == .float) && registers[y].isTemporalValue {
            registers.setMathResult(target, GesTemporalOperations.subtract(registers[x], registers[y]), x, y)
            return
        }
        switch registers[x].kind {
        case .integer where registers[y].kind == .integer:
            let av = registers[x].integerValue!
            let bv = registers[y].integerValue!
            guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            let unit = registers[x].unit
            let (result, overflow) = av.subtractingReportingOverflow(bv)
            if overflow { return registers[target].setMathFloat(Double(av) - Double(bv), unit: unit) }
            return registers[target].setInteger(result, unit: unit)
        case .float where registers[y].kind == .float:
            guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            let unit: GesQuantityUnit = registers[x].unit
            let left = registers[x].floatValue!
            let right = registers[y].floatValue!
            let result = left - right
            return registers[target].setMathFloat(result, unit: unit)
        case .integer where registers[y].kind == .float:
            guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            let unit: GesQuantityUnit = registers[x].unit
            let left = Double(registers[x].integerValue!)
            let right = registers[y].floatValue!
            let result = left - right
            return registers[target].setMathFloat(result, unit: unit)
        case .float where registers[y].kind == .integer:
            guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            let unit: GesQuantityUnit = registers[x].unit
            let left = registers[x].floatValue!
            let right = Double(registers[y].integerValue!)
            let result = left - right
            return registers[target].setMathFloat(result, unit: unit)
        case .percentage where registers[y].kind == .percentage:
            let result = registers[x].floatValue! - registers[y].floatValue!
            return registers[target].setMathPercentage(result)
        case .vector where registers[y].kind == .vector,
            .point where registers[y].kind == .vector || registers[y].kind == .point:
            let unit = registers[x].unit
            guard unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            let vx = registers[x].x - registers[y].x
            let vy = registers[x].y - registers[y].y
            let vz = registers[x].z - registers[y].z
            if registers[x].kind == .point && registers[y].kind == .vector { return registers[target].setMathPoint(x: vx, y: vy, z: vz, unit: unit) }
            return registers[target].setMathVector(x: vx, y: vy, z: vz, unit: unit)
        case .nothing:
            return registers.setNothing(target, x, y)
        case .list where registers[y].kind == .map:
            return registers.setInvalidMath(target, x, y)
        case .list:
            let list = registers[x].listValue!
            let removed = registers[y].listValue ?? registers[y].diceRolls?.map { .integer(Int64($0)) } ?? [registers[y].registerValue]
            return registers[target].setList(GesMath.removing(list, removed))
        case .dice where registers[y].kind == .list:
            let list = registers[x].diceRolls!.map { GesValue.integer(Int64($0)) }
            return registers[target].setList(GesMath.removing(list, registers[y].listValue!))
        case _ where registers[y].kind == .list && registers[x].kind != .map:
            return registers.setInvalidMath(target, x, y)
        case .dice:
            let list = registers[x].diceRolls!.map { GesValue.integer(Int64($0)) }
            if let other = registers[y].diceRolls {
                let result = GesMath.removing(list, other.map { .integer(Int64($0)) })
                return registers[target].setDice(result.map { Int32($0.integerValue!) })
            }
            if GesMath.validFace(registers[y].registerValue) {
                let result = GesMath.removing(list, [registers[y].registerValue])
                return registers[target].setDice(result.map { Int32($0.integerValue!) })
            }
            return registers.setInvalidMath(target, x, y)
        case .map:
            let left: GesValueMap?
            switch registers[y].kind {
            case .map: left = registers[x].withMaps(registers[y]) { $0.selecting($1, keep: false) }
            case .text, .tag: left = registers[x].asMap!.without(registers[y].textValue!)
            case .list, .handle:
                guard let unlisted = registers[x].asMap!.selecting(keys: registers[y].listValue ?? [registers[y].registerValue], keep: false) else { return registers.setInvalidMath(target, x, y) }
                left = unlisted
            default: return registers.setInvalidMath(target, x, y)
            }
            return setSelectedMap(target, x, left)
        case .vector, .point, .percentage:
            return registers.setInvalidMath(target, x, y)
        default:
            guard registers[y].kind != .nothing && registers[y].kind != .vector && registers[y].kind != .point else { return registers.setInvalidMath(target, x, y) }
            let left = registers[x].asNumber
            let right = registers[y].asNumber
            let unit = registers[x].unit
            if registers[y].kind == .percentage {
                guard unit.acceptsPercentage else { return registers.setInvalidMath(target, x, y) }
                return registers[target].setMathFloat(left - left * right, unit: unit)
            }
            guard unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathFloat(left - right, unit: unit)
        }
    }

    func executeSubtractNumeric(_ target: Int, _ x: Int, _ y: Int) {
        guard registers[x].isNumeric, registers[y].isNumeric else { return registers.setNothing(target, x, y) }
        if let av = registers[x].numericIntegerValue, let bv = registers[y].numericIntegerValue {
            guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
            let unit = registers[x].unit
            let (result, overflow) = av.subtractingReportingOverflow(bv)
            if overflow { return registers[target].setMathFloat(Double(av) - Double(bv), unit: unit) }
            return registers[target].setInteger(result, unit: unit)
        }
        let left = registers[x].asNumber
        let right = registers[y].asNumber
        if registers[x].kind == .percentage {
            guard registers[y].kind == .percentage else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathPercentage(left - right)
        }
        if registers[y].kind == .percentage {
            guard registers[x].unit.acceptsPercentage else { return registers.setInvalidMath(target, x, y) }
            return registers[target].setMathFloat(left - left * right, unit: registers[x].unit)
        }
        guard registers[x].unit == registers[y].unit else { return registers.setInvalidMath(target, x, y) }
        return registers[target].setMathFloat(left - right, unit: registers[x].unit)
    }
}
