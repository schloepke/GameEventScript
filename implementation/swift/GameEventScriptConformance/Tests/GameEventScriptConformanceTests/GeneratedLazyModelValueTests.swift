// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// The generated `toGesValue()` of a model record gives a lazy Record over a copy of the record (specs/Schemas.md#lazy-model-values)
/// that equals the eager Record the generated values enum builds: equal, with the same hash, text, JSON and map, read back as
/// an equal record without a map, and unchanged by later changes of the model. A record whose computed field or kept field
/// gives nothing gives the eager Record. Nested records and the records of Lists are lazy Records of their own, in values and in
/// message arguments. Mirrors the C# tests (GesLazyModelValueTests).
final class GeneratedLazyModelValueTests: XCTestCase {
    private typealias ScannerValues = ScannerModel.__GesModelValues28d100524ec1ac72
    private typealias ComputedValues = ComputedModel.__GesModelValuesb29fc79dc88aecce
    private typealias ContactValues = ContactsModel.__GesModelValues9e399d0aa060ccdf

    func testScannerModelsGiveTheirEagerRecordsLazily() throws {
        let resolver = try GeneratedHandleStateBenchmarkTests.Resolver()
        for tick in 0..<3 {
            resolver.advance()
            try assertLazy(resolver.scannerState.toGesValue(), ScannerValues.value(resolver.scannerState, stored: false), "ScannerState")
            try assertLazy(resolver.heatState.toGesValue(), ScannerValues.value(resolver.heatState, stored: false), "HeatState")
            try assertLazy(resolver.partDefinition.toGesValue(), ScannerValues.value(resolver.partDefinition, stored: false), "PartDefinition")
            try assertLazy(resolver.partView.toGesValue(), ScannerValues.value(resolver.partView, stored: false), "PartView")
            let sweep = ScannerModel.ScannerSweep(bearing: Double(tick * 10), angle: 30, origin: GesPoint(x: Double(tick), y: 2))
            try assertLazy(sweep.toGesValue(), ScannerValues.value(sweep, stored: false), "ScannerSweep")
            XCTAssertEqual(try ScannerModel.ScannerState(gesValue: resolver.scannerState.toGesValue()), resolver.scannerState)
            XCTAssertEqual(try ScannerModel.PartView(gesValue: resolver.partView.toGesValue()), resolver.partView)
            XCTAssertEqual(try ScannerModel.HeatState(gesValue: resolver.heatState.toGesValue()), resolver.heatState)
        }
    }

    /// The value is a copy taken by `toGesValue()`: changing the model afterwards changes neither the value nor the record read
    /// back from it.
    func testTheValueIsACopyOfTheModel() throws {
        let resolver = try GeneratedHandleStateBenchmarkTests.Resolver()
        resolver.advance()
        let expected = ScannerValues.value(resolver.scannerState, stored: false)
        let heat = ScannerValues.value(resolver.heatState, stored: false)
        let value = resolver.scannerState.toGesValue()
        let heatValue = resolver.heatState.toGesValue()
        let before = try ScannerModel.ScannerState(gesValue: value)
        resolver.advance()
        XCTAssertEqual(value, expected)
        XCTAssertEqual(heatValue, heat)
        XCTAssertEqual(heatValue.asMap?.get("margin"), heat.asMap?.get("margin"))
        XCTAssertEqual(try ScannerModel.ScannerState(gesValue: value), before)
        XCTAssertNotEqual(try ScannerModel.ScannerState(gesValue: value), resolver.scannerState)
    }

    /// A nested record, optional or not, and every record of a List, in a value and in a message argument, is a lazy Record over
    /// a copy of its own that equals the eager Record, taken with the outer copy.
    func testNestedModelRecordsAreLazy() throws {
        let resolver = try GeneratedHandleStateBenchmarkTests.ContactResolver()
        for _ in 0..<3 {
            resolver.advance()
            let readings = resolver.readings.toGesValue()
            try assertLazy(readings, ContactValues.value(resolver.readings, stored: false), "ScannerReadings")
            try assertLazy(readings["latestReading"], ContactValues.value(resolver.readings.latestReading!, stored: false), "latestReading")
            try assertLazy(readings["previousReading"], ContactValues.value(resolver.readings.previousReading!, stored: false), "previousReading")
            XCTAssertEqual(try ContactsModel.ScannerReadings(gesValue: readings), resolver.readings)
            let passive = resolver.passive.toGesValue()
            try assertLazy(passive, ContactValues.value(resolver.passive, stored: false), "PassiveSignals")
            let signals = passive["signals"].asList
            XCTAssertEqual(signals.count, resolver.passive.signals.count)
            for (index, signal) in signals.enumerated() { try assertLazy(signal, ContactValues.value(resolver.passive.signals[index], stored: false), "signal") }
            XCTAssertEqual(try ContactsModel.PassiveSignals(gesValue: passive), resolver.passive)
            let contacts = resolver.contacts.toGesValue()
            try assertLazy(contacts, ContactValues.value(resolver.contacts, stored: false), "ScannerContacts")
            XCTAssertEqual(try ContactsModel.ScannerContacts(gesValue: contacts), resolver.contacts)
            let message = resolver.sweep().toMessage()
            let arguments = message.arguments[1].asList
            XCTAssertEqual(arguments.count, resolver.contacts.contacts.count)
            for (index, argument) in arguments.enumerated() { try assertLazy(argument, ContactValues.value(resolver.contacts.contacts[index], stored: false), "argument") }
            XCTAssertEqual(try ContactsModel.SweepCompleted(message: message), resolver.sweep())
        }
        // The nested copies are taken with the outer one: changing a nested record of the model afterwards changes no value.
        var readings = resolver.readings
        let expected = ContactValues.value(readings, stored: false)
        let value = readings.toGesValue()
        readings.latestReading!.range = -1
        readings.previousReading = nil
        XCTAssertEqual(value, expected)
        XCTAssertEqual(try ContactsModel.ScannerReadings(gesValue: value), resolver.readings)
        XCTAssertNotEqual(try ContactsModel.ScannerReadings(gesValue: value), readings)
    }

    func testSensedContactsGiveTheirEagerRecordsLazily() throws {
        for contact in try GeneratedSensedMessageBenchmarkTests.contacts() {
            try assertLazy(contact.toGesValue(), SensedModel.__GesModelValuesea1004d0a4a4b37b.value(contact, stored: false), "SensorContact")
            XCTAssertEqual(try SensedModel.SensorContact(gesValue: contact.toGesValue()), contact)
        }
    }

    /// Computed fields are evaluated with the copy; a record with a computed field that gives nothing (an absent trim) gives
    /// the eager Record, which keeps that field as a Nothing entry.
    func testComputedModelsGiveTheirEagerRecordsLazilyOrEagerly() throws {
        var random = SeededGenerator(seed: 23)
        var lazy = 0
        var eager = 0
        for index in 0..<40 {
            let cells = (0..<Int.random(in: 0..<4, using: &random)).map { _ in ComputedModel.Cell(draw: Double(Int.random(in: 0..<5000, using: &random))) }
            let trim: Double? = index % 3 == 0 ? nil : Double(Int.random(in: -20...20, using: &random)) / 2
            let reactor = ComputedModel.Reactor(
                energy: Double(Int.random(in: 0..<1_000_000, using: &random)),
                duration: Double(Int.random(in: 0..<60_000, using: &random)) / 1000,
                boost: Double(Int.random(in: 0...50, using: &random)) / 100,
                trim: trim,
                cells: cells,
                ticks: Int64.random(in: -1000..<1000, using: &random),
                span: Double(Int.random(in: 0..<10_000, using: &random)) / 100,
                heading: Double(Int.random(in: 0...720, using: &random)) / 2,
                length: Double(Int.random(in: 0...20, using: &random)) / 2
            )
            let value = reactor.toGesValue()
            let expected = ComputedValues.value(reactor, stored: false)
            if value.recordSource == nil {
                XCTAssertEqual(value, expected)
                XCTAssertEqual(value.toText, expected.toText)
                XCTAssertTrue(value.asMap!.contains { $0.value.isNothing }, "an eager reactor keeps a computed Nothing entry")
                eager += 1
            } else {
                try assertLazy(value, expected, "Reactor")
                lazy += 1
            }
            XCTAssertEqual(try ComputedModel.Reactor(gesValue: value), reactor)
            for cell in cells { try assertLazy(cell.toGesValue(), ComputedValues.value(cell, stored: false), "Cell") }
        }
        XCTAssertGreaterThan(lazy, 0)
        XCTAssertGreaterThan(eager, 0)
        let viewers: [ComputedModel.ProfileHandle?] = [nil, try ComputedModel.ProfileHandle(id: 1, version: 7), try ComputedModel.ProfileHandle(id: 2, version: 3)]
        for viewer in viewers {
            for team in [nil, ComputedModel.Card.TeamTag.red, .boss] {
                let card = ComputedModel.Card(kind: .boss, rank: .public, team: team, owner: try ComputedModel.ProfileHandle(id: 1), viewer: viewer, isPublic: viewer == nil)
                try assertLazy(card.toGesValue(), ComputedValues.value(card, stored: false), "Card")
                XCTAssertEqual(try ComputedModel.Card(gesValue: card.toGesValue()), card)
                let tally = ComputedModel.Tally(ticks: 3, kind: .boss, owner: try ComputedModel.ProfileHandle(id: 1), viewer: viewer)
                try assertLazy(tally.toGesValue(), ComputedValues.value(tally, stored: false), "Tally")
            }
        }
    }

    /// A lazy Record and the eager Record of the same record: one value in every whole-record use.
    private func assertLazy(_ lazy: GesValue, _ eager: GesValue, _ what: String, file: StaticString = #filePath, line: UInt = #line) throws {
        XCTAssertNotNil(lazy.recordSource, what, file: file, line: line)
        XCTAssertNil(eager.recordSource, what, file: file, line: line)
        XCTAssertEqual(lazy.length, eager.length, what, file: file, line: line)
        XCTAssertEqual(lazy.hashValue, eager.hashValue, what, file: file, line: line)
        XCTAssertEqual(lazy, eager, what, file: file, line: line)
        XCTAssertEqual(lazy.toText, eager.toText, what, file: file, line: line)
        XCTAssertEqual(try lazy.json(), try eager.json(), what, file: file, line: line)
        XCTAssertEqual(lazy.customTypeName, eager.customTypeName, what, file: file, line: line)
        XCTAssertEqual(lazy.asMap, eager.asMap, what, file: file, line: line)
    }
}

/// A deterministic generator for the random models (SplitMix64).
private struct SeededGenerator: RandomNumberGenerator {
    private var state: UInt64

    init(seed: UInt64) { state = seed }

    mutating func next() -> UInt64 {
        state &+= 0x9E37_79B9_7F4A_7C15
        var z = state
        z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
        z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
        return z ^ (z >> 31)
    }
}
