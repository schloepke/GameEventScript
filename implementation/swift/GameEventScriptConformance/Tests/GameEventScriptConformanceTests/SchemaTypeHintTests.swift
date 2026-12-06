// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The schema types a program knows through its declared handle types serve as parameter hints, casts and tests like script
/// records, with their fields known to the validator; they have no constructor (specs/Schemas.md#schema-types-in-scripts).
/// Mirrors the C# tests.
final class SchemaTypeHintTests: XCTestCase {
    private static let schemas = """
        schema :SensorContact as {
          range: :Quantity(m) between 0m and 1000m step 1cm
          hostile: :Boolean
        }
        schema :Radar as { contacts: :List(:SensorContact) max 8 }
        schema :Escort as { leader: @Ship, scout: @Ship(:ShipView), pilot: @Pilot, wingmen: :List(@Ship) max 4 }
        schema :Ship as {
          speed: :Number integer between 0 and 100
          radar: :Radar
          escorts: :Map(@Ship -> :Escort) max 2
          fast: :Boolean computed by speed > 50
        }
        projection :ShipView of :Ship as { speed }
        schema :Pilot as { name: :Text }
        schema :Lonely as { value: :Number integer between 0 and 9 }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        handle @Pilot of :Pilot with id :Number integer between 0 and 65535
        """

    private static let script = """
        module main
        on Seen(contact as :SensorContact) {
          if contact is :SensorContact { emit Out(value: contact.range as :Text) } else { emit Out(value: "nothing") }
        }
        on Probe(value) {
          let contact be value as :SensorContact
          emit Out(value: (value is :SensorContact) as :Text)
          emit Out(value: (contact is :SensorContact) as :Text)
        }
        """

    func testAHintReachableOnlyThroughAFieldPassesItsRecords() throws {
        XCTAssertEqual(try run("Seen", "contact", contact(12.5)), ["12.5m"])
    }

    func testAHintTurnsAnotherSchemasRecordOrANumberIntoNothing() throws {
        XCTAssertEqual(try run("Seen", "contact", .record(typeName: "Radar", [("contacts", .list([]))])), ["nothing"])
        XCTAssertEqual(try run("Seen", "contact", .integer(3)), ["nothing"])
    }

    func testCastsAndTestsWorkAsForScriptRecords() throws {
        XCTAssertEqual(try run("Probe", "value", contact(1)), ["true", "true"])
        XCTAssertEqual(try run("Probe", "value", .integer(3)), ["false", "false"])
    }

    func testAnUnreachableSchemaTypeIsUnknown() throws {
        XCTAssertEqual(try failure("on Go(value as :Lonely) { emit Out(value: value) }"), GesDiagnosticCodes.validateInvalidTypeConstructor)
    }

    func testASchemaTypeHasNoConstructor() throws {
        XCTAssertEqual(try failure("on Go { emit Out(value: :SensorContact(range: 1m, hostile: true)) }"), GesDiagnosticCodes.validateInvalidTypeConstructor)
    }

    func testAScriptRecordNamedLikeASchemaTypeIsADuplicate() throws {
        XCTAssertEqual(try failure("record :SensorContact as { range: :Number }\non Go { emit Out(value: 1) }"), GesDiagnosticCodes.validateDuplicateType)
    }

    // The validator knows the fields with their types: a predicate over a Quantity field fails as over a script record's.
    func testFieldsAreCheckedAsForScriptRecords() throws {
        XCTAssertEqual(
            try failure("record :Contact as { range: :Quantity(m) }\npredicate far(contact as :Contact) be contact.range", withHandles: false),
            GesDiagnosticCodes.validateInvalidPredicate
        )
        XCTAssertEqual(try failure("predicate far(contact as :SensorContact) be contact.range"), GesDiagnosticCodes.validateInvalidPredicate)
        XCTAssertNoThrow(try compile("predicate hostile(contact as :SensorContact) be contact.hostile"))
    }

    // A projection is a schema type too, with only the fields it takes.
    func testAProjectionIsASchemaTypeWithItsFields() throws {
        XCTAssertEqual(try failure("predicate p(view as :ShipView) be view.speed"), GesDiagnosticCodes.validateInvalidPredicate)
        XCTAssertNoThrow(try compile("on Go(view as :ShipView) { if view is :ShipView { emit Out(value: view.speed) } }"))
    }

    // :Escort is reached only as the value of a Map field; a computed field reads with its result type.
    func testMapValuesAndComputedFieldsAreKnown() throws {
        XCTAssertNoThrow(try compile("on Go(escort as :Escort) { emit Out(value: escort) }"))
        XCTAssertNoThrow(try compile("predicate p(ship as :Ship) be ship.fast"))
        XCTAssertEqual(try failure("predicate p(ship as :Ship) be ship.speed"), GesDiagnosticCodes.validateInvalidPredicate)
    }

    // A handle field reads as its handle type: its members are checked against the projection and its meta members are
    // allowed, while a field of a handle type the program does not declare stays unknown.
    func testAHandleFieldReadsAsItsHandleType() throws {
        XCTAssertEqual(try failure("on Go(escort as :Escort) { emit Out(value: escort.scout.radar) }"), GesDiagnosticCodes.validateInvalidProjection)
        XCTAssertNoThrow(try compile("on Go(escort as :Escort) { emit Out(value: escort.scout.speed + escort.leader.@id) }"))
        XCTAssertEqual(try failure("on Go(escort as :Escort) { emit Out(value: escort.wingmen.@id) }"), GesDiagnosticCodes.validateInvalidHandleUse)
        let shipsOnly = try GesSchemaSet(parsing: Self.schemas).handleTypes.filter { $0.name != "Pilot" }
        XCTAssertNoThrow(try compile("on Go(escort as :Escort) { emit Out(value: escort.pilot.@id) }", handleTypes: shipsOnly))
    }

    // A catalog type named like a reachable schema type is a duplicate, as a script record is.
    func testACatalogTypeNamedLikeASchemaTypeIsADuplicate() throws {
        let catalog = try GesDeclaredExternalTypeCatalog([try GesExternalTypeDefinition(name: "SensorContact", fields: [.init(name: "x", kind: .float)], constructors: [])])
        let builder = GesProgramBuilder().withHandleTypes(try GesSchemaSet(parsing: Self.schemas).handleTypes, access: .unknown).withExternalTypeCatalog(catalog)
        XCTAssertEqual(try failure { try builder.addScript("module main\non Go { emit Out(value: 1) }").compile() }, GesDiagnosticCodes.validateDuplicateType)
    }

    // Two schema sets may share a schema type only with the same fields.
    func testSchemaSetsDeclaringATypeDifferentlyConflict() throws {
        let ships = try GesSchemaSet(parsing: Self.schemas).handleTypes
        let other = try GesSchemaSet(
            parsing: """
                schema :SensorContact as { hostile: :Boolean }
                schema :Buoy as { contact: :SensorContact }
                handle @Buoy of :Buoy with id :Number integer between 0 and 65535
                """
        )
        let builder = GesProgramBuilder().withHandleTypes(ships, access: .unknown).withHandleTypes(other.handleTypes, access: .unknown)
        XCTAssertEqual(try failure { try builder.addScript("module main\non Go { emit Out(value: 1) }").compile() }, GesDiagnosticCodes.validateDuplicateType)
        let same = try GesSchemaSet(
            parsing: """
                schema :SensorContact as {
                  range: :Quantity(m) between 0m and 1000m step 1cm
                  hostile: :Boolean
                }
                schema :Buoy as { contact: :SensorContact }
                handle @Buoy of :Buoy with id :Number integer between 0 and 65535
                """
        )
        XCTAssertNoThrow(try GesProgramBuilder().withHandleTypes(ships).withHandleTypes(same.handleTypes).addScript("module main\non Go { emit Out(value: 1) }").compile())
    }

    private func contact(_ range: Double) -> GesValue {
        .record(typeName: "SensorContact", [("range", .float(range, unit: .meter)), ("hostile", .boolean(true))])
    }

    private func compile(_ script: String, withHandles: Bool = true) throws -> GameEventScriptProgram {
        try compile(script, handleTypes: withHandles ? try GesSchemaSet(parsing: Self.schemas).handleTypes : [])
    }

    private func compile(_ script: String, handleTypes: [GesHandleType]) throws -> GameEventScriptProgram {
        try GesProgramBuilder().withHandleTypes(handleTypes, access: .unknown).addScript("module main\n" + script).compile()
    }

    private func failure(_ script: String, withHandles: Bool = true) throws -> String? {
        try failure { try compile(script, withHandles: withHandles) }
    }

    private func failure(_ compile: () throws -> GameEventScriptProgram) throws -> String? {
        do {
            _ = try compile()
            XCTFail("expected a compile error")
            return nil
        } catch let error as GesCompileError {
            return error.diagnostics.first?.code
        }
    }

    private func run(_ message: String, _ label: String, _ value: GesValue) throws -> [String] {
        let set = try GesSchemaSet(parsing: Self.schemas)
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown).addScript(Self.script).compile()
        let seen = SeenHandler()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: message, arguments: [try GesMessageArgument(name: label, value: value)])))
        _ = try host.runToCompletion()
        XCTAssertEqual(errors.codes, [])
        return seen.seen
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.getAsText(0)) }
    }
}
