// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

#if canImport(Darwin)
    import Darwin
#elseif canImport(Glibc)
    import Glibc
#elseif canImport(Musl)
    import Musl
#elseif canImport(Android)
    import Android
#elseif canImport(WASILibc)
    import WASILibc
#endif

extension GesVirtualMachine {
    func executeAtan2(_ target: Int, _ x: Int, _ y: Int) {
        if !registers[x].isNumeric || !registers[y].isNumeric || registers[x].unit != registers[y].unit { return registers.setInvalidMath(target, x, y) }
        return registers[target].setMathFloat(registers[x].asNumber == 0 && registers[y].asNumber == 0 ? 0 : atan2(registers[x].asNumber, registers[y].asNumber))
    }
}
