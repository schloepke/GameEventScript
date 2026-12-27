// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeIntersect(_ target: Int, _ x: Int, _ y: Int) {
        if registers[x].kind == .map {
            let selected: GesValueMap?
            if registers[y].kind == .map {
                selected = registers[x].withMaps(registers[y]) { $0.selecting($1, keep: true) }
            } else if let list = registers[y].listValue, let listed = registers[x].asMap!.selecting(keys: list, keep: true) {
                selected = listed
            } else {
                return registers.setNothing(target, x, y)
            }
            return setSelectedMap(target, x, selected)
        }
        guard let left = registers[x].listValue ?? registers[x].diceRolls?.map({ .integer(Int64($0)) }),
            let right = registers[y].listValue ?? registers[y].diceRolls?.map({ .integer(Int64($0)) })
        else { return registers.setNothing(target, x, y) }
        var used = [Bool](repeating: false, count: right.count)
        let result = left.filter { value in
            if let index = right.indices.first(where: { !used[$0] && right[$0] == value }) {
                used[index] = true
                return true
            }
            return false
        }
        return registers[x].kind == .dice && registers[y].kind == .dice ? registers[target].setDice(result.map { Int32($0.asInteger) }) : registers[target].setList(result)
    }
}
