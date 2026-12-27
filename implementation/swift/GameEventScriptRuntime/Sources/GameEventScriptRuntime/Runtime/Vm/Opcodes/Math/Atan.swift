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
    func executeAtan(_ target: Int, _ x: Int) {
        guard registers[x].isNumeric, !registers[x].hasUnit else { return registers.setInvalidMath(target, x) }
        return registers[target].setMathFloat(atan(registers[x].asNumber))
    }
}
