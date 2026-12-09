// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/unions.gess: a named union is one model type beside the records,
/// which every field, argument and List element that names it takes, while a named union flattened into a bigger one keeps
/// a type of its field. Wire code converts to these models directly.
final class GeneratedUnionsTests: XCTestCase {
    private func message(_ name: String, _ arguments: (String, GesValue)...) throws -> GameEventScriptMessage {
        try GameEventScriptMessage(name: name, arguments: arguments.map { try GesMessageArgument(name: $0.0, value: $0.1) })
    }

    func testEveryUseOfANamedUnionTakesItsOneType() {
        XCTAssertTrue(type(of: \UnionsModel.Head.speed) == WritableKeyPath<UnionsModel.Head, UnionsModel.Speed?>.self)
        XCTAssertTrue(type(of: \UnionsModel.Head.turnSpeed) == WritableKeyPath<UnionsModel.Head, UnionsModel.Speed?>.self)
        XCTAssertTrue(type(of: \UnionsModel.Patrol.legs) == WritableKeyPath<UnionsModel.Patrol, [UnionsModel.Speed]>.self)
        XCTAssertTrue(type(of: \UnionsModel.Cruise.speed) == WritableKeyPath<UnionsModel.Cruise, UnionsModel.Speed>.self)
        XCTAssertTrue(type(of: \UnionsModel.Patrol.reach) == WritableKeyPath<UnionsModel.Patrol, UnionsModel.Reach>.self)
        // Flattened into a bigger union, the name gives way to a type of the field.
        XCTAssertTrue(type(of: \UnionsModel.Cruise.other) == WritableKeyPath<UnionsModel.Cruise, UnionsModel.Cruise.OtherAlternative>.self)
        XCTAssertTrue(type(of: \UnionsModel.Cruise.reach) == WritableKeyPath<UnionsModel.Cruise, UnionsModel.Cruise.ReachAlternative?>.self)
    }

    func testMessagesRoundTrip() throws {
        let head = UnionsModel.Head(bearing: .degrees(90), speed: .tag(.max))
        XCTAssertEqual(try UnionsModel.Head(message: head.toMessage()), head)
        let modes = UnionsModel.Patrol(legs: [.quantity(2), .percentage(0.5)], reach: .mode(.far), course: .boolean(true))
        XCTAssertEqual(try UnionsModel.Patrol(message: modes.toMessage()), modes)
        let list = UnionsModel.Patrol(reach: .list([.text("x"), .tag(.stop)]), course: .tag(.reverse))
        XCTAssertEqual(try UnionsModel.Patrol(message: list.toMessage()), list)
        let cruise = UnionsModel.Cruise(speed: .quantity(3), reach: .mode(.near), other: .text("far"))
        XCTAssertEqual(try UnionsModel.Cruise(message: cruise.toMessage()), cruise)
        let commands = UnionsModel.Commands(.patrol(list))
        XCTAssertEqual(try UnionsModel.Commands(message: commands.toMessage()), commands)
    }

    func testLenientReadLeavesOptionalArgumentsAbsent() throws {
        let head = try UnionsModel.Head(lenientMessage: message("Head", ("bearing", .tag("north"))))
        XCTAssertEqual(head, UnionsModel.Head(bearing: .point("north")))
        XCTAssertNil(head.speed)
        XCTAssertNil(head.turnSpeed)
    }

    func testWireCodeConvertsToTheModels() throws {
        let patrol = UnionsModel.Patrol(legs: [.tag(.fullReverse), .quantity(4)], reach: .list([.text("x")]), course: .percentage(0.25))
        let wire = UnionsWire.Patrol()
        wire.read(model: patrol)
        let read = UnionsWire.Patrol()
        _ = try read.read(from: try wire.encoded())
        XCTAssertEqual(read.toModel(), patrol)
        XCTAssertEqual(UnionsModel.Patrol(wire: read), patrol)
        let head = UnionsModel.Head(bearing: .point("north"), turnSpeed: .quantity(1.5))
        let headWire = UnionsWire.Head()
        headWire.read(model: head)
        XCTAssertEqual(headWire.toModel(), head)
    }
}
