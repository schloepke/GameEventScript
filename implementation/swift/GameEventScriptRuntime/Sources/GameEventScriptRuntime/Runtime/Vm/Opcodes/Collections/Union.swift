// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    func executeUnion(_ target: Int, _ x: Int, _ y: Int) {
        if registers[x].kind == .map {
            if registers[y].kind == .map { return setChangedMap(target, x, y, registers[x].withMaps(registers[y]) { $0.merged(with: $1, linked!.keyPlaces + (ip - 1)) }) }
            guard let list = registers[y].listValue else { return registers.setNothing(target, x, y) }
            let map = registers[x].asMap!
            if map.hasHandleKeys || !list.allSatisfy({ $0.textValue != nil }) {
                // The entries of the map win over the added flags.
                guard let added = GesValueMap.ofKeys(list) else { return registers.setNothing(target, x, y) }
                let change = added.mergedByKeys(with: map)
                if case .unchanged = change { registers[target].setMap(added) } else { setChangedMap(target, x, x, change) }
                return
            }
            // The keys the map lacks, each with the value true.
            let missing = list.compactMap { map.get($0.asText) == nil ? GesMapEntry(key: $0.asText, value: .boolean(true)) : nil }
            if missing.isEmpty { return setChangedMap(target, x, x, .unchanged) }
            let flags = GesValue.map(missing)
            let change = map.merged(with: flags.asMap!, linked!.keyPlaces + (ip - 1))
            if case .right = change { registers[target] = flags } else { setChangedMap(target, x, x, change) }
            return
        }
        guard let left = registers[x].listValue ?? registers[x].diceRolls?.map({ .integer(Int64($0)) }),
            let right = registers[y].listValue ?? registers[y].diceRolls?.map({ .integer(Int64($0)) })
        else { return registers.setNothing(target, x, y) }
        let result = left + right
        return registers[x].kind == .dice && registers[y].kind == .dice ? registers[target].setDice(result.map { Int32($0.asInteger) }) : registers[target].setList(result)
    }

    // Stores what a change of the Map `x` with values of the Map `y` gave.
    func setChangedMap(_ target: Int, _ x: Int, _ y: Int, _ change: GesMapChange) {
        switch change {
        case .unchanged: registers[target] = registers[x]
        case .right: registers[target] = registers[y]
        case .new(let map, kept: false): registers[target].setMap(map)
        case .new(let map, kept: true):
            // The words of the two maps give the depth and the marks without walking the values.
            let left = registers[x].containerWord
            let right = registers[y].containerWord
            let marks = GesValue.containerMarks
            registers[target].setMap(map, word: Swift.max(left & ~marks, right & ~marks) | (left | right) & marks)
        }
    }

    // Stores the entries of the Map `x` that a selection left, nil for all of them.
    func setSelectedMap(_ target: Int, _ x: Int, _ selected: GesValueMap?) {
        setChangedMap(target, x, x, selected.map { .new($0, kept: registers[x].containerWord == GesValue.flatContainer) } ?? .unchanged)
    }
}
