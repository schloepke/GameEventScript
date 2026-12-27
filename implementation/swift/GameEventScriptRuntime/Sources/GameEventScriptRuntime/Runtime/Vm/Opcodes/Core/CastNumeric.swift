// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeCastNumeric(_ destination: Int, _ source: Int) {
        let value = self.value(source)
        GesCasts.number(value, sink: output(destination))
        if isNothing(destination) { setInvalidCast(destination, value, reads: true) }
    }
}
