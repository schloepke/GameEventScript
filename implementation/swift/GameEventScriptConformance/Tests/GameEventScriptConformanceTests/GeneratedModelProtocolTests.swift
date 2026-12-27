// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Generic code over the checked-in generated models: every message model and every set with parameters converts to a message
/// of its name and back through `GesMessageModel`, and schema models read back from both values they give through `GesModel`
/// (specs/Schemas.md#generic-code-over-models). Mirrors the C# tests (GesModelReaderTests).
final class GeneratedModelProtocolTests: XCTestCase {
    private struct Registry {
        var handlers: [String: (GameEventScriptMessage) throws -> Void] = [:]

        mutating func on<Message: GesMessageModel>(_: Message.Type, _ handle: @escaping (Message) throws -> Void) {
            handlers[Message.messageName] = { message in try handle(try Message(message: message)) }
        }
    }

    private func check<Model: GesMessageModel & Equatable>(_ model: Model, _ name: String, line: UInt = #line) throws {
        let message = model.toMessage()
        XCTAssertEqual(Model.messageName, name, line: line)
        XCTAssertEqual(message.name, name, line: line)
        XCTAssertEqual(try Model(message: message), model, line: line)
        do throws(GesWireError) {
            _ = try Model(message: try! GameEventScriptMessage(name: "Other", arguments: []))
            XCTFail("\(name) read another message.", line: line)
        } catch {
            XCTAssertEqual(error.code, GesWireError.typeMismatch, line: line)
            XCTAssertEqual(error.path, "", line: line)
        }
    }

    private func check<Model: GesModel & Equatable>(_ model: Model, _ name: String, line: UInt = #line) throws {
        XCTAssertEqual(Model.schemaName, name, line: line)
        XCTAssertEqual(try Model(gesValue: model.toGesValue()), model, line: line)
        XCTAssertEqual(try Model(gesValue: model.toStoredValue()), model, line: line)
        do throws(GesWireError) {
            _ = try Model(gesValue: .integer(1))
            XCTFail("\(name) read a number.", line: line)
        } catch {
            XCTAssertEqual(error.code, GesWireError.typeMismatch, line: line)
        }
    }

    func testEveryMessageModelReadsItsMessageBack() throws {
        let move = SetsModel.MoveTo(target: GesPoint(x: 1.5, y: -2, z: 3), note: "north", fast: true)
        try check(move, "MoveTo")
        try check(SetsModel.MoveTo(target: GesPoint(x: 1, y: 2, z: 3)), "MoveTo")
        try check(SetsModel.Stop(), "Stop")
        try check(SetsModel.Land(slow: true), "Land")
        try check(SetsModel.DroneCommands(ids: [SetsModel.DroneId(id: 7)], urgent: true, .moveTo(move)), "DroneCommands")
        try check(SetsModel.DroneCommands(.stop(SetsModel.Stop())), "DroneCommands")
        try check(SetsModel.Landing(.land(SetsModel.Land())), "Landing")
        try check(SetsModel.Squads(squad: 3, call: "red", .stop(SetsModel.Stop())), "Squads")
        // The type takes the message suffix of its generation, the message keeps its declared name.
        try check(ShieldModel.ShieldMessage(range: 12.5), "Shield")
        for contact in try GeneratedSensedMessageBenchmarkTests.contacts() { try check(SensedModel.Sensed(part: "nose", contact: contact), "Sensed") }
        // A List of nested records, each a lazy Record of its own in the message.
        let contacts = try GeneratedHandleStateBenchmarkTests.ContactResolver()
        contacts.advance()
        try check(contacts.sweep(), "SweepCompleted")
        try check(ContactsModel.SweepCompleted(part: "radar"), "SweepCompleted")
        try check(IntegersModel.Tally(narrow: -2_147_483_648, wide: 2_147_483_647), "Tally")
        try check(IntegersModel.Tallies(round: 2_147_483_648, .tally(IntegersModel.Tally(narrow: 1, wide: 2))), "Tallies")
        try check(UnionsModel.Head(bearing: .degrees(90), speed: .percentage(0.5)), "Head")
        try check(UnionsModel.Cruise(speed: .quantity(3), other: .text("far")), "Cruise")
        try check(UnionsModel.Patrol(legs: [.tag(.max)], reach: .bound(UnionsModel.Bound(low: 1, high: 2)), course: .boolean(true)), "Patrol")
        // Failures: a reason with details in a message.
        try check(FailuresModel.Answered(order: 3, result: .failure(GesModelFailure(.refused, details: FailuresModel.Obstacle(cell: 1)))), "Answered")
        try check(FailuresModel.Asked(order: 3), "Asked")
        // Date and time arguments: the runtime's value types in the message.
        let due = TemporalModel.Due(at: GesInstant("2026-12-16T09:00Z")!, within: GesDuration("PT36H"))
        try check(due, "Due")
        try check(TemporalModel.Due(at: GesInstant()), "Due")
        try check(TemporalModel.Deadlines(week: GesYearWeek("2026-W51")!, .due(due)), "Deadlines")
        // Models of an open schema, whose added fields a message carries, in each generation of the fixture.
        let tow = GesDataMap(value: .map([("tow", .integer(2))]))!
        try check(OpenModel.Equip(components: OpenModel.Components(slots: 3, addedFields: tow), count: 1), "Equip")
        try check(OpenModel.Clear(), "Clear")
        try check(OpenFull.Equip(components: OpenFull.Components(slots: 3, addedFields: tow), count: 1), "Equip")
        try check(OpenFull.Clear(), "Clear")
        try check(OpenContent.Equip(components: OpenContent.Components(slots: 3, addedFields: tow), count: 1), "Equip")
        try check(OpenContent.Clear(), "Clear")
        // A set without parameters is the message it carries and names none itself.
        XCTAssertFalse(ShieldModel.ShieldCommands.self is any GesMessageModel.Type)
    }

    func testARegistryDispatchesByTheNameOfTheModel() throws {
        var registry = Registry()
        var seen: [String] = []
        registry.on(SetsModel.MoveTo.self) { seen.append($0.note ?? "") }
        registry.on(ShieldModel.ShieldMessage.self) { seen.append("\($0.range)") }
        for message in [ShieldModel.ShieldMessage(range: 4).toMessage(), SetsModel.MoveTo(target: GesPoint(x: 1, y: 2, z: 3), note: "north").toMessage()] {
            try registry.handlers[message.name]?(message)
        }
        XCTAssertEqual(seen, ["4.0", "north"])
    }

    func testSchemaModelsReadBothTheirValuesBack() throws {
        // Computed fields, which only toGesValue gives, with and without the optional field they read.
        for trim in [nil, 2.5] {
            let reactor = ComputedModel.Reactor(energy: 5000, duration: 2, boost: 0.1, trim: trim, cells: [ComputedModel.Cell(draw: 100)], ticks: 7, span: 12.5, heading: 90, length: 4)
            try check(reactor, "Reactor")
        }
        try check(ComputedModel.Card(kind: .boss, owner: ComputedModel.ProfileHandle(id: 4), isPublic: true), "Card")
        let cell = PackedModel.Cell(level: 9, open: false, kind: .rock, slope: 1, marks: [.seen])
        try check(cell, "Cell")
        try check(PackedModel.Pair(low: cell, high: cell), "Pair")
        // Absent optional fields, which both values leave out.
        for contact in try GeneratedSensedMessageBenchmarkTests.contacts() { try check(contact, "SensorContact") }
        // Nested records and Lists of records, which the lazy value holds as lazy Records of their own.
        let resolver = try GeneratedHandleStateBenchmarkTests.ContactResolver()
        resolver.advance()
        try check(resolver.readings, "ScannerReadings")
        try check(ContactsModel.ScannerReadings(), "ScannerReadings")
        try check(resolver.contacts, "ScannerContacts")
    }
}
