// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Change requests at nested places (specs/HostRuntime.md#change-paths). Markdown Conformance (runtime.change-paths) owns the
/// outcomes; these tests keep the rules that hold for every request, on random ones, and that no state is changed in place.
final class NestedChangeTests: XCTestCase {
    private typealias Operation = (verb: GesChangeVerb, path: String, operand: GesValue)

    private static let schemas =
        "schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 99 default 5, tags: :List(:Text max 4) max 3 default [] }\n"
        + "schema :Step as { name: :Text max 8, locked: :Boolean default false, card: :Card optional }\n"
        + "schema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 99 default 0 }\n"
        + "handle @Flow of :Flow with id :Number integer between 0 and 9 without overwrite\n"

    private var flow: GesHandleType!
    private var entry: GesHandle!

    override func setUpWithError() throws {
        flow = try GesSchemaSet(sources: [GesSchemaSource(name: "flow.gess", text: Self.schemas)]).handleTypes[0]
        entry = try GesHandle(typeName: "Flow", id: .integer(1))
    }

    func testNestedWritesLeaveTheReadStateAlone() throws {
        let text = #":Record("Flow", [card: :Record("Card", [bio: "a", points: 7, tags: ["x"]]), steps: [:Record("Step", [name: "A"]), :Record("Step", [name: "B"])], wins: 1])"#
        let plain = try GesValue(literal: text)
        let proposed = try GesValue(
            literal: #":Record("Flow", [card: :Record("Card", [bio: "a", points: 8, tags: ["y", "z"]]), steps: [:Record("Step", [locked: false, name: "A"]), "#
                + #":Record("Step", [card: :Record("Card", [bio: "b", points: 5, tags: []]), locked: false, name: "B"])], wins: 1])"#
        )
        for state in [plain, try Self.lazy(plain)] {
            let operations: [Operation] = [
                (.set, "card.tags[1]", .text("y")), (.append, "card.tags", .text("z")), (.add, "card.points", .integer(1)), (.set, "steps[2].card.bio", .text("b")),
            ]
            let result = try GesChangeCheck.check(request(state, operations), reader: Reader(type: flow, state: state))
            XCTAssertEqual(result.reason, .none)
            XCTAssertEqual(state, plain)
            XCTAssertEqual(result.changes[0].proposed, proposed)
        }
    }

    /// Two requests of verbs that carry a base, from one read state, that both pass in either order leave the same state, and
    /// a request below an element never changes an element that differs from the one its author read.
    func testRandomRequestsFromOneStateCommute() throws {
        var random = Generator(state: 4711)
        var both = 0
        var moved = 0
        for round in 0..<4000 {
            let read = Self.state(&random)
            let first = Self.operations(&random)
            let second = Self.operations(&random)
            if let one = try apply(apply(read, read, first), read, second), let other = try apply(apply(read, read, second), read, first) {
                both += 1
                XCTAssertEqual(one, other, "round \(round)")
            }

            let owner = Self.state(&random)
            let index = Int.random(in: 1...3, using: &random)
            if try apply(owner, read, [(.set, "steps[\(index)].locked", .boolean(true))]) == nil { continue }
            moved += 1
            XCTAssertEqual(Self.step(owner, index), Self.step(read, index), "round \(round)")
        }
        XCTAssertGreaterThan(both, 500)
        XCTAssertGreaterThan(moved, 100)
    }

    private static func step(_ state: GesValue, _ index: Int) -> GesValue { state.asMap!.get("steps")!.asList[index - 1] }

    private func apply(_ owner: GesValue?, _ read: GesValue, _ operations: [Operation]) throws -> GesValue? {
        guard let owner else { return nil }
        let result = try GesChangeCheck.check(request(read, operations), reader: Reader(type: flow, state: owner))
        return result.accepted ? result.changes.first?.proposed ?? owner : nil
    }

    private static func operations(_ random: inout Generator) -> [Operation] {
        (0..<Int.random(in: 1...2, using: &random)).map { _ in
            let step = Int.random(in: 1...3, using: &random)
            switch Int.random(in: 0..<8, using: &random) {
            case 0: return (.set, "card.bio", word(&random))
            case 1: return (.set, "card.points", .integer(.random(in: 0..<4, using: &random)))
            case 2: return (.set, "card", card(&random))
            case 3: return (.set, "steps[\(step)].name", word(&random))
            case 4: return (.set, "steps[\(step)].card.points", .integer(.random(in: 0..<9, using: &random)))
            case 5: return (.set, "steps[\(step)]", newStep(&random))
            case 6: return (.removeFirst, "steps", .nothing)
            default: return (.set, "card.tags[1]", word(&random))
            }
        }
    }

    private static func word(_ random: inout Generator) -> GesValue { .text(["a", "b", "c"].randomElement(using: &random)!) }

    private static func card(_ random: inout Generator) -> GesValue {
        .record(typeName: "Card", [(key: "bio", value: word(&random)), (key: "points", value: .integer(.random(in: 0..<3, using: &random))), (key: "tags", value: .list([word(&random)]))])
    }

    private static func newStep(_ random: inout Generator) -> GesValue {
        var fields = [(key: "locked", value: GesValue.boolean(false)), (key: "name", value: word(&random))]
        if Bool.random(using: &random) { fields.append((key: "card", value: card(&random))) }
        return .record(typeName: "Step", fields)
    }

    private static func state(_ random: inout Generator) -> GesValue {
        var fields = [(key: "steps", value: GesValue.list([newStep(&random), newStep(&random), newStep(&random)])), (key: "wins", value: .integer(0))]
        if Int.random(in: 0..<4, using: &random) > 0 { fields.append((key: "card", value: card(&random))) }
        return .record(typeName: "Flow", fields)
    }

    /// Operations with the bases a writer who read the state sends.
    private func request(_ read: GesValue, _ operations: [Operation]) throws -> GesChangeRequest {
        try GesChangeRequest(
            author: 2,
            transaction: 1,
            operations: operations.map { verb, path, operand in
                let carries = verb == .set || verb == .removeFirst || path.contains("].")
                return try GesChangeOperation(
                    verb: verb,
                    typeName: "Flow",
                    entry: entry,
                    path: path,
                    operand: operand,
                    base: carries ? GesChangeBase(of: flow, state: read, path: path) : nil
                )
            }
        )
    }

    private static func lazy(_ value: GesValue) throws -> GesValue {
        if value.valueKind == .list { return .list(try value.asList.map(lazy)) }
        guard let name = value.customTypeName else { return value }
        return try .record(Source(name, value.asMap!.map { ($0.key, try lazy($0.value)) }))
    }

    private final class Source: GesRecordSource {
        let shape: GesRecordShape
        private let values: [GesValue]

        init(_ name: String, _ fields: [(name: String, value: GesValue)]) throws {
            shape = try GesRecordShape(typeName: name, fieldNames: fields.map(\.name), fieldKinds: fields.map { $0.value.valueKind == .list || $0.value.valueKind == .custom ? .nested : .cached })
            values = fields.map(\.value)
        }

        var presentFieldCount: Int { values.count }

        func field(_ index: Int) -> GesValue { values[index] }
    }

    private struct Generator: RandomNumberGenerator {
        var state: UInt64

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var mixed = state
            mixed = (mixed ^ (mixed >> 30)) &* 0xBF58_476D_1CE4_E5B9
            mixed = (mixed ^ (mixed >> 27)) &* 0x94D0_49BB_1331_11EB
            return mixed ^ (mixed >> 31)
        }
    }

    private final class Reader: GesChangeReader, GesHandleResolver {
        let type: GesHandleType
        let state: GesValue
        let authority = GesHandleAuthority.authoritative

        init(type: GesHandleType, state: GesValue) {
            self.type = type
            self.state = state
        }

        func handleType(_ typeName: String) -> GesHandleType? { type }

        func resolver(for type: GesHandleType) -> any GesHandleResolver { self }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(state) }
    }
}
