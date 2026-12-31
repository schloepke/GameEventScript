// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) public enum GesRoutineKind: Sendable {
    case function
    case predicate
    case record
    case changeRequestHandler
}

/// A declaration that calls or is called, with what the binder notes in it. Calls name their target: a function or predicate by its
/// signature, a test by its predicate and whether it has a subject, a construction or cast by its type.
@_spi(Syntax) public struct GesRoutine: Sendable {
    @_spi(Syntax) public let kind: GesRoutineKind
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let target: String
    @_spi(Syntax) public let place: GesSourceLocation
    @_spi(Syntax) public let calls: [String]
    /// The first place that draws a random value.
    @_spi(Syntax) public let draw: GesSourceLocation?

    @_spi(Syntax) public init(_ kind: GesRoutineKind, _ name: String, target: String, _ place: GesSourceLocation, calls: [String], draw: GesSourceLocation?) {
        self.kind = kind
        self.name = name
        self.target = target
        self.place = place
        self.calls = calls
        self.draw = draw
    }

    /// How a test names its target. No text of one form equals one of another.
    @_spi(Syntax) public static func testTarget(_ predicate: String, hasSubject: Bool) -> String { (hasSubject ? "is/1 " : "is/0 ") + predicate }

    @_spi(Syntax) public static func typeTarget(_ type: String) -> String { ":" + type }
}

/// The calls between the functions, predicates and record constructors of a program. They must be acyclic (specs/Language.md#functions-and-predicates),
/// and no change request handler may reach a random value through them.
@_spi(Syntax) public struct GesCallGraph {
    private let routines: [GesRoutine]
    private var calls: [[Int]] = []

    /// The routines come in source order. Where two declare the same, calls mean the first.
    @_spi(Syntax) public init(_ routines: [GesRoutine]) {
        self.routines = routines
        var targets: [String: Int] = [:]
        for (index, routine) in routines.enumerated() where routine.kind != .changeRequestHandler {
            if targets[routine.target] == nil { targets[routine.target] = index }
            guard routine.kind == .predicate else { continue }
            let count = Self.parameterCount(routine.target)
            if count > 1 { continue }
            // A test means the one predicate of its name with that number of parameters.
            let test = GesRoutine.testTarget(routine.name, hasSubject: count == 1)
            if let other = targets[test] {
                if other >= 0 && routines[other].target != routine.target { targets[test] = -1 }
            } else {
                targets[test] = index
            }
        }
        var lastCaller = [Int](repeating: -1, count: routines.count)
        calls.reserveCapacity(routines.count)
        for (index, routine) in routines.enumerated() {
            var called: [Int] = []
            for call in routine.calls {
                guard let callee = targets[call], callee >= 0, lastCaller[callee] != index else { continue }
                lastCaller[callee] = index
                called.append(callee)
            }
            calls.append(called)
        }
    }

    /// One path for each group of routines that reach each other: from the first of them in the sources the shortest way back to it.
    @_spi(Syntax) public func cycles() -> [[GesRoutine]] {
        var result: [[GesRoutine]] = []
        let groups = self.groups()
        var sizes = [Int](repeating: 0, count: routines.count)
        for group in groups { sizes[group] += 1 }
        var from = [Int](repeating: -1, count: routines.count)
        for index in routines.indices {
            let size = sizes[groups[index]]
            if size == 0 || size == 1 && !calls[index].contains(index) { continue }
            sizes[groups[index]] = 0
            result.append(pathBack(index, groups, &from))
        }
        return result
    }

    /// For each change request handler the first routine it reaches that draws a random value, each such routine once.
    @_spi(Syntax) public func draws() -> [(handler: GesRoutine, reached: GesRoutine)] {
        var result: [(handler: GesRoutine, reached: GesRoutine)] = []
        var visited = [Bool](repeating: false, count: routines.count)
        for index in routines.indices where routines[index].kind == .changeRequestHandler {
            var pending = [index]
            var next = 0
            while next < pending.count {
                for callee in calls[pending[next]] where !visited[callee] {
                    visited[callee] = true
                    if routines[callee].draw != nil { result.append((routines[index], routines[callee])) }
                    pending.append(callee)
                }
                next += 1
            }
        }
        return result
    }

    private static func parameterCount(_ signature: String) -> Int {
        if signature.hasSuffix("()") { return 0 }
        return signature.utf8.reduce(1) { $1 == UInt8(ascii: ",") ? $0 + 1 : $0 }
    }

    // Each group is searched once, so all searches share the notes of where they came from.
    private func pathBack(_ start: Int, _ groups: [Int], _ from: inout [Int]) -> [GesRoutine] {
        var pending = [start]
        var next = 0
        while next < pending.count {
            let current = pending[next]
            next += 1
            for callee in calls[current] {
                if callee == start {
                    var path = [routines[start]]
                    var routine = current
                    while routine != start {
                        path.append(routines[routine])
                        routine = from[routine]
                    }
                    path.append(routines[start])
                    return path.reversed()
                }
                if groups[callee] != groups[start] || from[callee] >= 0 { continue }
                from[callee] = current
                pending.append(callee)
            }
        }
        preconditionFailure("A group of routines that reach each other has no cycle.")
    }

    // The number of the group each routine belongs to, a group being the routines that reach each other (Tarjan, without recursion).
    private func groups() -> [Int] {
        let count = routines.count
        var group = [Int](repeating: 0, count: count)
        var order = group
        var lowest = group
        var isOpen = [Bool](repeating: false, count: count)
        var open: [Int] = []
        var path: [(routine: Int, next: Int)] = []
        var visited = 0
        var groups = 0

        func enter(_ routine: Int) {
            visited += 1
            order[routine] = visited
            lowest[routine] = visited
            isOpen[routine] = true
            open.append(routine)
            path.append((routine, 0))
        }

        for root in 0..<count where order[root] == 0 {
            enter(root)
            while let (routine, next) = path.last {
                if next < calls[routine].count {
                    path[path.count - 1].next = next + 1
                    let callee = calls[routine][next]
                    if order[callee] == 0 { enter(callee) } else if isOpen[callee] { lowest[routine] = min(lowest[routine], order[callee]) }
                    continue
                }
                path.removeLast()
                if let caller = path.last?.routine { lowest[caller] = min(lowest[caller], lowest[routine]) }
                if lowest[routine] != order[routine] { continue }
                var member: Int
                repeat {
                    member = open.removeLast()
                    isOpen[member] = false
                    group[member] = groups
                } while member != routine
                groups += 1
            }
        }
        return group
    }
}
