// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

final class GesEntriesIterator: GesIterator, GesComponentIterator {
    private let map: GesValueMap
    private let budget: GesRuntimeBudget
    private var position = -1

    init(_ map: GesValueMap, budget: GesRuntimeBudget) {
        self.map = map
        self.budget = budget
        super.init(patternSequence: false)
    }

    func moveNext() -> Bool {
        if position >= map.length { return false }
        position += 1
        return position < map.length
    }

    func component(_ index: Int) -> GesValue {
        if index == 0 { return map.keyValue(at: position) }
        return index == 1 ? map.valueStorage[position] : .nothing
    }

    override func next<Output: GesValueOutput>(sink: Output) -> Output.Result? {
        guard moveNext(), budget.generated(2) else { return nil }
        return sink.map([.init(key: "key", value: component(0)), .init(key: "value", value: component(1))])
    }

    override func close() { position = map.length }
}
