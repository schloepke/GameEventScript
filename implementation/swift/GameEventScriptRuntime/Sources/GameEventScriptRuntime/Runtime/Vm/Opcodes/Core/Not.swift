// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeNot(_ target: Int, _ x: Int) {
        guard let truth = registers[x].truth else { return registers.setNothing(target, x) }
        return registers[target].setBoolean(!truth)
    }
}
