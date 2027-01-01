// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

struct GesComponentRow {
    let components: [Int]
    let entry: Bool
}

extension GesCompiler {
    func knownNonList(_ e: GesExpression, _ r: GesRoutinePlan, _ scope: GesScope) -> Bool {
        switch e.kind {
        case .literal(let value): return value.kind != .list
        case .constant(let name): return constants[name].map { knownNonList($0, r, scope) } ?? false
        case .name(let name): return scope.get(name).map { r.nonListBindings.contains($0) } ?? false
        case .binary(let op, _, _): return [.divide, .integerDivide, .modulo, .remainder, .power].contains(op)
        default: return false
        }
    }

    func isCombinedSource(_ e: GesExpression) -> Bool {
        if case .combined = e.kind { return true }
        if case .selector(_, let s) = e.kind { return s.operation == "entries" }
        return false
    }

    func materializeRow(_ current: Int, _ r: GesRoutinePlan) {
        guard let row = r.componentRows[current] else { return }
        stage(row.components, r)
        if row.entry { r.emit(.createMap, current, builder.list([builder.text("key"), builder.text("value")])) } else { r.emit(.createList, current) }
    }

    func bindComponents(_ names: [String], fallback: String, current: Int, _ r: GesRoutinePlan, _ scope: GesScope) {
        if names.count < 2 {
            materializeRow(current, r)
            scope.values[fallback] = current
            return
        }
        if let row = r.componentRows[current] {
            for (index, name) in names.enumerated() {
                if index < row.components.count {
                    scope.values[name] = row.components[index]
                } else {
                    let missing = r.temporary()
                    r.emit(.loadNothing, missing)
                    scope.values[name] = missing
                }
            }
            return
        }
        let values = r.temporary()
        let check = r.temporary()
        let targets = names.map { name in
            let target = r.temporary()
            scope.values[name] = target
            return target
        }
        r.emit(.checkType, check, current, Int(GesBytecodeTypeKind.map.rawValue))
        let map = r.emit(.jumpIfTrue, 0, check)
        r.emit(.move, values, current)
        r.emit(.checkType, check, current, Int(GesBytecodeTypeKind.list.rawValue))
        let list = r.emit(.jumpIfTrue, 0, check)
        r.emit(.move, targets[0], current)
        for target in targets.dropFirst() { r.emit(.loadNothing, target) }
        let done = r.emit(.jump)
        r.mark([map])
        r.emit(.valuesOfMap, values, current)
        r.mark([list])
        for (index, target) in targets.enumerated() { r.emit(.indexAccess, target, index + 1, values) }
        r.mark([done])
    }

    func componentIterator(_ iterator: Int, _ e: GesExpression, _ invalid: inout [Int], _ r: GesRoutinePlan, _ scope: GesScope, guardedTerminal: GesSelector? = nil) throws -> GesComponentRow? {
        if case .selector(let target, let selection) = e.kind, selection.operation == "entries" {
            invalid.append(r.emit(.iteratorCreateOrJump, iterator, try expression(target, r, scope), flags: 6 << 5))
            return .init(components: [r.temporary(), r.temporary()], entry: true)
        }
        guard case .combined(let operation, let expressions) = e.kind else { return nil }
        // The sources nest, so what follows them stands in a frame of its own.
        return combinedIterator(iterator, operation, try expressions.map { try expression($0, r, scope) }, &invalid, r, guardedTerminal)
    }

    private func combinedIterator(_ iterator: Int, _ operation: String, _ sources: [Int], _ invalid: inout [Int], _ r: GesRoutinePlan, _ guardedTerminal: GesSelector?) -> GesComponentRow? {
        let mode: UInt8 = ["union": 1, "intersect": 2, "difference": 3, "lockstep": 4, "cartesian": 5][operation]!
        if mode < 4, let terminal = guardedTerminal,
            ["order", "group"].contains(terminal.operation) || terminal.operation == "distinct" && !terminal.expressions.isEmpty
        {
            combinedResultGuard(sources, allowMap: terminal.operation == "group", &invalid, r)
        }
        invalid.append(r.emit(.iteratorCreateOrJump, iterator, builder.list(sources), flags: mode << 5))
        return mode >= 4 ? .init(components: sources.map { _ in r.temporary() }, entry: false) : nil
    }

    func combinedResultGuard(_ sources: [Int], allowMap: Bool, _ invalid: inout [Int], _ r: GesRoutinePlan) {
        // Map-left operations retain Map; otherwise a List source changes a
        // valid Dice/List combination to List. All-Dice results stay Dice.
        let check = r.temporary()
        var valid: [Int] = []
        r.emit(.checkType, check, sources[0], Int(GesBytecodeTypeKind.map.rawValue))
        let map = r.emit(.jumpIfTrue, 0, check)
        if allowMap { valid.append(map) } else { invalid.append(map) }
        for source in sources {
            r.emit(.checkType, check, source, Int(GesBytecodeTypeKind.list.rawValue))
            valid.append(r.emit(.jumpIfTrue, 0, check))
        }
        invalid.append(r.emit(.jump))
        r.mark(valid)
    }

    func sourceGuard(_ value: Int, _ invalid: inout [Int], _ r: GesRoutinePlan) {
        let check = r.temporary()
        var valid: [Int] = []
        for type in [GesBytecodeTypeKind.list, .map, .dice] {
            r.emit(.checkType, check, value, Int(type.rawValue))
            valid.append(r.emit(.jumpIfTrue, 0, check))
        }
        invalid.append(r.emit(.jump))
        r.mark(valid)
    }

    func combinedCollection(_ operation: String, _ sources: [GesExpression], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        if operation == "cartesian" || operation == "lockstep" { return try tupleCollection(operation, sources, d, r, scope) }
        try setCollection(operation, sources, d, r, scope)
    }

    // The two kinds of combined collections have a frame of their own, because sources nest through them.
    private func tupleCollection(_ operation: String, _ sources: [GesExpression], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        let e = GesExpression(.combined(operation, sources), r.location)
        try pipeline(0, [], .init(operation: "select", name: "item", expressions: [.init(.name("item"), r.location)]), d, r, scope, sourceExpression: e)
    }

    private func setCollection(_ operation: String, _ sources: [GesExpression], _ d: Int, _ r: GesRoutinePlan, _ scope: GesScope) throws {
        var invalid: [Int] = []
        let inputs = try sources.map { try expression($0, r, scope) }
        var current = inputs[0]
        let check = r.temporary()
        for right in inputs.dropFirst() {
            sourceGuard(current, &invalid, r)
            let result = r.temporary()
            r.emit(operation == "union" ? .union : operation == "intersect" ? .intersect : .subtract, result, current, right)
            r.emit(.checkType, check, result, Int(GesBytecodeTypeKind.nothing.rawValue))
            invalid.append(r.emit(.jumpIfTrue, 0, check))
            current = result
        }
        r.emit(.move, d, current)
        let done = r.emit(.jump)
        r.mark(invalid)
        r.emit(.loadNothing, d)
        r.mark([done])
    }
}
