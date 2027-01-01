// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// A base made from the state object a host stores is accepted without encoding the current value again. It only ever accepts:
/// every request answers and changes exactly what it does with the same base made of its bytes or hash
/// (specs/HostRuntime.md#change-bases). The same requests without bases stand for a check that accepts every base, and show that the
/// comparison finds one. Mirrors the C# tests (GesChangeBaseOriginTests).
final class ChangeBaseOriginTests: XCTestCase {
    private static let schemas = """
        schema :Step as { name: :Text max 16, rank: :Number integer between 0 and 99 default 0 }
        schema :Flow as {
          name: :Text max 40 default 'new'
          points: :Number integer between 0 and 999 default 0
          steps: :List(:Step) max 6 default []
          size: :Number computed by points + 1
        }
        schema :Loose as { points: :Number default 0, free: :List default [] }
        projection :FlowCard of :Flow as { name }
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Kept of :Flow with id :Number integer between 0 and 999 conflicts keep max 1000
        handle @Loose of :Loose with id :Number integer between 0 and 999
        """

    private static let paths: [String?] = [nil, "points", "steps", "steps[1]", "steps[2].name"]

    func testEveryCaseAnswersAsWithABaseOfBytes() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let others = try GesSchemaSet(parsing: Self.schemas).handleTypes
        for name in ["Flow", "Kept"] {
            let type = try XCTUnwrap(set.handleTypes.first { $0.name == name })
            let other = try XCTUnwrap(others.first { $0.name == name })
            let entry = try Self.id(name, 1)
            for path in Self.paths {
                func of(_ side: Side) throws -> GesChangeBase { try XCTUnwrap(GesChangeBase(of: type, state: side.state(entry), path: path)) }

                func check(_ label: String, _ hit: Bool?, _ expected: GesTransactionReason, _ make: (Side) throws -> GesChangeBase) throws {
                    let label = "\(name) \(path ?? "") \(label)"
                    try compare(set, label, expected) { side in
                        let made = try make(side)
                        if let hit, side.bases == .made { XCTAssertEqual(try side.hits(made, entry, path), hit, label) }
                        return [try Self.set(entry, path, Self.value(path, 9), side.carry(made))]
                    }
                }

                try check("current", true, .none, of)
                try check("the Record without computed fields", false, .none) { side in
                    try XCTUnwrap(GesChangeBase(of: type, state: XCTUnwrap(side.host.storage.store(name)).record(0), path: path))
                }
                try check("after a change of another entry", true, .none) { side in
                    let made = try of(side)
                    try side.set(Self.id(name, 2), nil, Self.flow("other", 5))
                    return made
                }
                try check("stale", false, .conflict) { side in
                    let made = try of(side)
                    try side.set(entry, path, Self.value(path, 7))
                    return made
                }
                try check("changed elsewhere", false, path == nil ? .conflict : .none) { side in
                    let made = try of(side)
                    try side.set(entry, "name", .text("elsewhere"))
                    return made
                }
                try check("changed and changed back", false, .none) { side in
                    let made = try of(side)
                    let before = path == "steps[2].name" ? .text("a step1") : GesStatePlaces.read(try XCTUnwrap(type.resolved.state), try side.state(entry), try Self.place(path))
                    try side.set(entry, path, Self.value(path, 7))
                    try side.set(entry, path, Self.copy(before))
                    return made
                }
                try check("a copy of the state", false, .none) { try XCTUnwrap(GesChangeBase(of: type, state: Self.copy($0.state(entry)), path: path)) }
                try check("a Map of the state", false, .none) { try XCTUnwrap(GesChangeBase(of: type, state: .map(XCTUnwrap(Self.copy($0.state(entry)).asMap)), path: path)) }
                try check("another host", false, .none) { _ in try of(Side(set, .made)) }
                try check("another type object", false, .none) { try XCTUnwrap(GesChangeBase(of: other, state: $0.state(entry), path: path)) }
                try check("removed", false, .conflict) { side in
                    let made = try of(side)
                    try side.submit([Self.remove(entry)])
                    return made
                }
                try check("removed and created again", false, .none) { side in
                    let made = try of(side)
                    let state = Self.copy(try side.state(entry))
                    try side.submit([Self.remove(entry)])
                    try side.set(entry, nil, state)
                    return made
                }
                try check("reset", false, .conflict) { side in
                    let made = try of(side)
                    try side.restart(keepStorage: false)
                    return made
                }
                try check("reset and created again", false, .none) { side in
                    let made = try of(side)
                    try side.restart(keepStorage: false)
                    try side.fill()
                    return made
                }
                try check("reset that keeps the storage", nil, .none) { side in
                    let made = try of(side)
                    try side.restart(keepStorage: true)
                    return made
                }
                try check("the same stores loaded", nil, .none) { side in
                    let made = try of(side)
                    XCTAssertTrue(try side.host.loadStores(side.host.printStores(["Flow", "Kept"])).isCommitted)
                    return made
                }
                try check("other stores loaded", false, .conflict) { side in
                    let made = try of(side)
                    XCTAssertTrue(try side.host.loadStores(":Store(@Flow, @Kept)\n").isCommitted)
                    return made
                }
                guard let path else { continue }
                try check("the base of another path", false, .conflict) { try XCTUnwrap(GesChangeBase(of: type, state: $0.state(entry), path: "name")) }
                try check("a state of some fields", false, .none) { side in
                    let field = String(path.prefix { $0 != "[" })
                    let fields = try XCTUnwrap(side.state(entry).asMap)
                    return try XCTUnwrap(GesChangeBase(of: type, state: .record(typeName: "Flow", [(field, XCTUnwrap(fields.get(field)))]), path: path))
                }
            }

            // A projection is another object, whose fields have bases and which has none as a whole.
            for stale in [false, true] {
                try compare(set, "\(name) projection \(stale)", stale ? .conflict : .none) { side in
                    let card = try GesSchemaValues.project(set.schema("FlowCard"), state: side.state(entry))
                    XCTAssertThrowsError(try GesChangeBase(of: type, state: card))
                    let made = try XCTUnwrap(GesChangeBase(of: type, state: card, path: "name"))
                    XCTAssertFalse(try side.hits(made, entry, "name"))
                    if stale { try side.set(entry, "name", .text("stale")) }
                    return [try Self.set(entry, "name", .text("next"), side.carry(made))]
                }
            }
        }
    }

    // A base always stands for the committed entry, whatever the request changed before.
    func testAnEarlierOperationOfTheRequestChangesNoBase() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        for name in ["Flow", "Kept"] {
            let type = try XCTUnwrap(set.handleTypes.first { $0.name == name })
            let entry = try Self.id(name, 1)

            func of(_ side: Side, _ path: String?) throws -> GesChangeBase? { try side.carry(XCTUnwrap(GesChangeBase(of: type, state: side.state(entry), path: path))) }

            try compare(set, "two places", .none) { side in
                [try Self.set(entry, "points", .integer(3), of(side, "points")), try Self.set(entry, "steps", Self.steps(4), of(side, "steps"))]
            }
            try compare(set, "the same place twice", .none) { side in
                [
                    try GesChangeOperation(verb: .add, typeName: name, entry: entry, path: "points", operand: .integer(3)),
                    try Self.set(entry, "points", .integer(4), of(side, "points")),
                    try Self.set(entry, nil, Self.flow("all", 5), of(side, nil)),
                ]
            }
            try compare(set, "removed before", .none) { side in
                [try Self.remove(entry, of(side, nil)), try Self.set(entry, nil, Self.flow("again", 5), of(side, nil))]
            }
            try compare(set, "one stale", .conflict) { side in
                let points = try of(side, "points")
                try side.set(entry, "points", .integer(77))
                return [try Self.set(entry, "name", .text("fresh"), of(side, "name")), try Self.set(entry, "points", .integer(4), points)]
            }
            try compare(set, "a broken rule after", .fieldRule) { side in
                [try Self.set(entry, "name", .text("fresh"), of(side, "name")), try Self.set(entry, "points", .integer(5000), of(side, "points"))]
            }
        }
    }

    // A source other than the host's own storage may give any object: a base of its state is encoded and compared.
    func testAStateOfANativeSourceIsNeverTaken() throws {
        let type = try XCTUnwrap(GesSchemaSet(parsing: Self.schemas).handleTypes.first { $0.name == "Kept" })
        let entry = try Self.id("Kept", 1)
        let source = Source(type)
        let builder = GameEventScriptHost.makeBuilder()
        try builder.withHandleSource(source, for: type)
        let host = try builder.build()
        XCTAssertEqual(try host.start().state, .ready)
        let answers = Answers()
        var transaction: Int64 = 0
        for path in Self.paths[..<3] {
            source.states[entry] = Self.flow("source", 1)
            let made = try XCTUnwrap(GesChangeBase(of: type, state: XCTUnwrap(source.states[entry]), path: path))

            func set() throws -> GesTransactionReason? {
                transaction += 1
                host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: [Self.set(entry, path, Self.value(path, 9), made)]), sink: answers)
                _ = try host.runToCompletion()
                return answers.last
            }

            XCTAssertEqual(try set(), GesTransactionReason.none)
            source.states[entry] = Self.flow("changed", 50)
            XCTAssertEqual(try set(), .conflict)
        }

        // The check without a host reads into a store of its own as well.
        let state = Self.flow("checked", 1)
        source.states[entry] = state
        let request = try GesChangeRequest(author: 1, transaction: 1, operations: [Self.set(entry, nil, Self.flow("next", 2), GesChangeBase(of: type, state: state))])
        XCTAssertEqual(try GesChangeCheck.check(request, reader: source).reason, GesTransactionReason.none)
        source.states[entry] = Self.flow("checked", 3)
        XCTAssertEqual(try GesChangeCheck.check(request, reader: source).reason, .conflict)
    }

    // A state of a source, which nothing checks, may hold an external value in free data, whose fields change under the same Record, so
    // the object proves nothing for such a type.
    func testAStateWithFreeDataIsNeverTaken() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Loose" })
        let entry = try Self.id("Loose", 1)
        for path in [nil, "points", "free"] {
            var transcripts: [[String]] = []
            for bases in [Bases.made, .bytes] {
                let side = try Side(set, bases)
                try side.set(entry, nil, .record(typeName: "Loose", [("points", .integer(1)), ("free", .list([.integer(7)]))]))
                guard let made = try GesChangeBase(of: type, state: side.state(entry), path: path) else { continue }
                XCTAssertFalse(try side.hits(made, entry, path))
                let value: GesValue = path == nil ? .record(typeName: "Loose", [("points", .integer(9))]) : path == "free" ? .list([]) : .integer(9)
                try side.submit([Self.set(entry, path, value, side.carry(made))])
                transcripts.append(side.heard)
            }
            if !transcripts.isEmpty { XCTAssertEqual(transcripts[0], transcripts[1]) }
        }
    }

    // What a base was made from is no part of it.
    func testTheOriginIsNoPartOfTheBase() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Flow" })
        let entry = try Self.id("Flow", 1)
        let side = try Side(set, .made)
        for path in Self.paths {
            let made = try XCTUnwrap(GesChangeBase(of: type, state: side.state(entry), path: path))
            let sent = try Self.sent(made)
            XCTAssertEqual(sent, made)
            XCTAssertEqual(sent.hashValue, made.hashValue)
            XCTAssertEqual(sent.hash, made.hash)
            XCTAssertEqual(sent.bytes, made.bytes)
            XCTAssertTrue(try side.hits(made, entry, path))
            XCTAssertFalse(try side.hits(sent, entry, path))
        }
    }

    // Any thread may release a base, so the state it keeps holds neither lazy Records nor external values, however it came in. Only
    // a host's own storage marks a state as such.
    func testAStoredStateIsPlainData() throws {
        #if DEBUG
            let set = try GesSchemaSet(parsing: Self.schemas)
            let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Flow" })
            let entry = try Self.id("Flow", 1)
            let side = try Side(set, .made)
            let lazy = try GesValue.record(Fields("Step", ["name", "rank"], [.text("lazy"), .integer(4)]))
            XCTAssertTrue(lazy.isLazyRecord)
            XCTAssertFalse(lazy.isPlain)
            XCTAssertFalse(GesValue.external(try Probe()).isPlain)
            XCTAssertFalse(GesValue.record(typeName: "A", [("a", .list([.integer(1), lazy]))]).isPlain)
            let whole = try GesValue.record(Fields("Flow", ["name", "points", "steps"], [.text("lazy"), .integer(4), .list([lazy, Self.step("a", 1)])]))
            let eager = GesValue.record(typeName: "Flow", [("name", .text("lazy")), ("points", .integer(4)), ("steps", .list([lazy, Self.step("a", 1)]))])
            for (path, value) in [(nil, whole), (nil, eager), ("steps", .list([lazy])), ("steps[1]", lazy)] as [(String?, GesValue)] {
                try side.set(entry, path, value)
                let state = try side.state(entry)
                XCTAssertTrue(state.isPlain)
                XCTAssertNotNil(state.storedRecord)
                XCTAssertNil(Self.copy(state).storedRecord)
            }
            for value in [whole, eager] {
                let state = try GesHandleStates.fullyChecked(type, nil, value, GesHandleStates.Symbol(text: "@Flow"), XCTUnwrap(type.resolved.state), derive: true)
                XCTAssertTrue(state.isPlain)
                XCTAssertNil(state.storedRecord)
            }
            XCTAssertNil(whole.storedRecord)
            XCTAssertNil(GesValue.integer(1).storedRecord)
        #else
            throw XCTSkip("Only Debug builds look into the states.")
        #endif
    }

    // Neither the host nor its transaction log keeps the states of the bases of a settled request.
    func testASettledRequestLeavesNoState() throws {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let type = try XCTUnwrap(set.handleTypes.first { $0.name == "Flow" })
        let entry = try Self.id("Flow", 1)
        for conflict in [false, true] {
            let side = try Side(set, .made)
            weak var state: GesValue.Payload?
            try autoreleasepool {
                let held = try side.state(entry)
                state = held.storedRecord
                XCTAssertNotNil(state)
                let made = try GesChangeBase(of: type, state: held)
                if conflict { try side.set(entry, "points", .integer(70)) }
                try side.submit([Self.set(entry, nil, Self.flow("next", 5), made)])
                XCTAssertTrue(side.heard[side.heard.count - 2].hasPrefix(conflict ? "conflict" : "none"))
            }
            for later in 6..<9 { try side.submit([Self.set(entry, nil, Self.flow("later", Int64(later)))]) }
            // An entry keeps its state before a change until the next read, which takes over what is the same.
            XCTAssertNotNil(try side.state(entry).asMap)
            XCTAssertNil(state)
        }
    }

    // Random requests with bases of now and of before, on every path, between loads, resets and removals.
    func testRandomRequestsAnswerAsWithBasesOfBytes() throws {
        typealias Held = (type: String, id: Int, path: String?, base: GesChangeBase)
        let set = try GesSchemaSet(parsing: Self.schemas)
        for seed: UInt32 in [0x5EED, 0xC0DE, 0x7A11] {
            var random = Generator(state: seed)
            let sides = [try Side(set, .made), try Side(set, .bytes), try Side(set, .none)]
            var (hits, conflicts, accepted, found) = (0, 0, 0, 0)
            var held: [[Held]] = [[], [], []]
            for round in 0..<1500 {
                let kind = random.next(40)
                var picks: [(type: String, id: Int, path: String?, value: Int64, verb: Int, old: Int)] = []
                for _ in 0..<(1 + random.next(4)) {
                    let type = random.next(2) == 0 ? "Flow" : "Kept"
                    let id = random.next(3)
                    let path = Self.paths[random.next(Self.paths.count)]
                    let value = Int64(random.next(4))
                    let verb = random.next(12)
                    picks.append((type, id, path, value, verb, random.next(3) == 0 ? random.next(30) : -1))
                }
                for (index, side) in sides.enumerated() {
                    side.heard.removeAll()
                    // The side without bases goes on from the state of the others.
                    if side.bases == .none { XCTAssertTrue(try side.host.loadStores(sides[1].before).isCommitted) }
                    side.before = try side.host.printStores(["Flow", "Kept"])
                    if kind == 0 {
                        if side.bases != .none { XCTAssertTrue(try side.host.loadStores(side.before).isCommitted) }
                        continue
                    }
                    if kind == 1 {
                        if side.bases != .none { try side.restart(keepStorage: picks[0].value > 0) }
                        continue
                    }

                    var operations: [GesChangeOperation] = []
                    for pick in picks {
                        var (typeName, id, path) = (pick.type, pick.id, pick.path)
                        var made: GesChangeBase?
                        if pick.old >= 0 && pick.old < held[index].count {
                            let old = held[index][held[index].count - 1 - pick.old]
                            (typeName, id, path, made) = (old.type, old.id, old.path, old.base)
                        } else {
                            let state = try side.host.storedState(Self.id(typeName, id))?.state ?? .nothing
                            made = try GesChangeBase(of: XCTUnwrap(set.handleTypes.first { $0.name == typeName }), state: state, path: path)
                            if let made { held[index].append((typeName, id, path, made)) }
                        }

                        let entry = try Self.id(typeName, id)
                        if index == 0, let made, try side.hits(made, entry, path) { hits += 1 }
                        let base = try side.carry(made)
                        operations.append(path == nil && pick.verb == 0 ? try Self.remove(entry, base) : try Self.set(entry, path, Self.value(path, pick.value), base))
                    }

                    try side.submit(operations)
                }

                XCTAssertEqual(sides[0].heard, sides[1].heard, "round \(round)")
                if sides[0].heard != sides[1].heard { return }
                if kind < 2 { continue }
                if sides[1].heard[0].hasPrefix("conflict") { conflicts += 1 }
                if sides[1].heard[0].hasPrefix("none") { accepted += 1 }
                if sides[2].heard[0] != sides[1].heard[0] { found += 1 }
            }

            XCTAssertGreaterThan(hits, 300)
            XCTAssertGreaterThan(conflicts, 200)
            XCTAssertGreaterThan(accepted, 200)
            XCTAssertGreaterThan(found, 200)
        }
    }

    // One request on three hosts: with the bases as made, with the same bases made of their bytes or hash, and without. The first two
    // agree in everything; one that ends in a conflict does not without bases, so a check that accepts every base fails here.
    private func compare(_ set: GesSchemaSet, _ label: String, _ expected: GesTransactionReason, _ make: (Side) throws -> [GesChangeOperation]) throws {
        var heard: [[String]] = []
        for bases in [Bases.made, .bytes, .none] {
            let side = try Side(set, bases)
            let operations = try make(side)
            side.heard.removeAll()
            try side.submit(operations)
            heard.append(side.heard)
        }

        XCTAssertEqual(heard[0], heard[1], label)
        XCTAssertTrue(heard[1][0].hasPrefix("\(expected) "), "\(label): \(heard[1][0])")
        if expected == .conflict { XCTAssertNotEqual(heard[1], heard[2], label) }
    }

    private static func id(_ type: String, _ id: Int) throws -> GesHandle { try GesHandle(typeName: type, id: .integer(Int64(id))) }

    private static func set(_ entry: GesHandle, _ path: String?, _ value: GesValue, _ base: GesChangeBase? = nil) throws -> GesChangeOperation {
        try GesChangeOperation(verb: .set, typeName: entry.typeName, entry: entry, path: path, operand: value, base: base)
    }

    private static func remove(_ entry: GesHandle, _ base: GesChangeBase? = nil) throws -> GesChangeOperation {
        try GesChangeOperation(verb: .remove, typeName: entry.typeName, entry: entry, path: nil, operand: .nothing, base: base)
    }

    private static func step(_ name: String, _ rank: Int64) -> GesValue { .record(typeName: "Step", [("name", .text(name)), ("rank", .integer(rank))]) }

    private static func steps(_ rank: Int64) -> GesValue { .list([step("a", rank), step("a step\(rank)", 2), step("c", 3)]) }

    private static func flow(_ name: String, _ points: Int64) -> GesValue {
        .record(typeName: "Flow", [("name", .text(name)), ("points", .integer(points)), ("steps", steps(points % 100))])
    }

    private static func place(_ path: String?) throws -> GesChangePath { if let path { try XCTUnwrap(GesChangePath.parse(path)) } else { .entry } }

    // A value of the place that no other number gives.
    private static func value(_ path: String?, _ number: Int64) -> GesValue {
        switch path {
        case nil: flow("flow\(number)", number)
        case "points": .integer(number)
        case "steps": steps(number)
        case "steps[1]": step("first", number)
        default: .text("step\(number)")
        }
    }

    // An equal value of other objects.
    private static func copy(_ value: GesValue) -> GesValue {
        if value.kind == .list { return .list(value.asList.map(copy)) }
        guard let name = value.customTypeName, let map = value.asMap else { return value }
        return .record(typeName: name, map.filter { $0.key != "size" }.map { ($0.key, copy($0.value)) })
    }

    private static func sent(_ made: GesChangeBase) throws -> GesChangeBase {
        switch made.kind {
        case .absent: .absent
        case .bytes: try GesChangeBase(bytes: made.bytes)
        case .hash: GesChangeBase(hash: made.hash)
        }
    }

    private enum Bases {
        case made
        case bytes
        case none
    }

    private final class Side: GesChangeAnswerSink {
        let bases: Bases
        let host: GameEventScriptHost
        var heard: [String] = []
        var before = ""
        private var transaction: Int64 = 0

        init(_ set: GesSchemaSet, _ bases: Bases) throws {
            self.bases = bases
            let builder = GameEventScriptHost.makeBuilder()
            for type in set.handleTypes { try builder.withHandleStorage(type) }
            host = try builder.build()
            XCTAssertEqual(try host.start().state, .ready)
            try fill()
        }

        func state(_ entry: GesHandle) throws -> GesValue { try XCTUnwrap(host.storedState(entry)).state }

        func carry(_ made: GesChangeBase?) throws -> GesChangeBase? {
            switch bases {
            case .made: made
            case .bytes: try made.map(ChangeBaseOriginTests.sent)
            case .none: nil
            }
        }

        // Whether the check takes the base for the entry's current value without encoding that.
        func hits(_ made: GesChangeBase, _ entry: GesHandle, _ path: String?) throws -> Bool {
            let store = try XCTUnwrap(host.storage.store(entry.typeName))
            let slot = store.find(entry)
            return try slot >= 0 && made.isOfCurrent(store, slot, ChangeBaseOriginTests.place(path))
        }

        func fill() throws {
            for type in ["Flow", "Kept"] { try set(ChangeBaseOriginTests.id(type, 1), nil, ChangeBaseOriginTests.flow("first", 1)) }
        }

        func set(_ entry: GesHandle, _ path: String?, _ value: GesValue) throws {
            try submit([ChangeBaseOriginTests.set(entry, path, value)])
            XCTAssertTrue(heard[heard.count - 2].hasPrefix("none"), heard[heard.count - 2])
        }

        func submit(_ operations: [GesChangeOperation]) throws {
            transaction += 1
            host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: operations), sink: self)
            _ = try host.runToCompletion()
            heard.append(try host.printStores())
        }

        func restart(keepStorage: Bool) throws {
            try host.reset(keepStorage: keepStorage)
            XCTAssertEqual(try host.start().state, .ready)
        }

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) {
            heard.append("\(answer.reason) \(answer.detail ?? "") \(answer.conflicts) \(answer.issues.map { "\($0.operation) \($0.detail ?? "")" }.joined(separator: ","))")
        }
    }

    private final class Answers: GesChangeAnswerSink {
        var last: GesTransactionReason?

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { last = answer.reason }
    }

    // Gives its own objects and forgets what a request commits, so that its state is still the object a base was made from.
    private final class Source: GesHandleSource, GesChangeReader {
        let type: GesHandleType
        var states: [GesHandle: GesValue] = [:]

        init(_ type: GesHandleType) { self.type = type }

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }

        func commit(_ changes: [GesHandleChange]) throws {}

        func handleType(_ typeName: String) -> GesHandleType? { typeName == type.name ? type : nil }

        func resolver(for type: GesHandleType) -> any GesHandleResolver { self }
    }

    private final class Probe: GesExternalValue {
        let value = 1.0
        let definition: GesExternalTypeDefinition

        init() throws { definition = try GesExternalTypeDefinition(name: "Probe", fields: [.init(name: "value", kind: .float)], constructors: []) }

        func field(_ name: String) throws -> GesValue? { .float(value) }
    }

    private final class Fields: GesRecordSource {
        let shape: GesRecordShape
        let values: [GesValue]
        var presentFieldCount: Int { values.count }

        init(_ typeName: String, _ names: [String], _ values: [GesValue]) throws {
            shape = try GesRecordShape(typeName: typeName, fieldNames: names, fieldKinds: names.map { $0 == "steps" ? .nested : .plain })
            self.values = values
        }

        func field(_ index: Int) -> GesValue { values[index] }
    }

    // The same sequence in both ports.
    private struct Generator {
        var state: UInt32

        mutating func next(_ bound: Int) -> Int {
            state ^= state << 13
            state ^= state >> 17
            state ^= state << 5
            return Int(state % UInt32(bound))
        }
    }
}
