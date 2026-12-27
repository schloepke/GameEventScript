// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeAbs(_ target: Int, _ x: Int) {
        let unit = registers[x].unit
        switch registers[x].kind {
        case .integer:
            let integer = registers[x].integerValue!
            return integer == .min ? registers[target].setFloat(-Double(integer), unit: unit) : registers[target].setInteger(Swift.abs(integer), unit: unit)
        case .float:
            let value = registers[x].floatValue!
            return registers[target].setFloat(Swift.abs(value), unit: unit)
        case .percentage:
            let value = registers[x].floatValue!
            return registers[target].setPercentage(Swift.abs(value))
        case .vector:
            return registers[target].setFloat((registers[x].x * registers[x].x + registers[x].y * registers[x].y + registers[x].z * registers[x].z).squareRoot(), unit: unit)
        case .point, .nothing:
            return registers.setNothing(target, x)
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            registers[target] = GesTemporalOperations.abs(registers[x])
        default:
            let value = registers[x].asNumber
            return registers[target].setFloat(Swift.abs(value), unit: unit)
        }
    }

    func executeAbsNumeric(_ target: Int, _ x: Int) {
        guard registers[x].isNumeric else { return registers.setNothing(target, x) }
        if let integer = registers[x].numericIntegerValue { return integer == .min ? registers[target].setFloat(-Double(integer), unit: registers[x].unit) : registers[target].setInteger(Swift.abs(integer), unit: registers[x].unit) }
        let number = Swift.abs(registers[x].asNumber)
        return registers[x].kind == .percentage ? registers[target].setPercentage(number) : registers[target].setFloat(number, unit: registers[x].unit)
    }
}
