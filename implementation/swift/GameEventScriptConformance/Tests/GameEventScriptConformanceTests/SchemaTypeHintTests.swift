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
        schema :Ship as {
          speed: :Number integer between 0 and 100
          radar: :Radar
        }
        schema :Lonely as { value: :Number integer between 0 and 9 }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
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

    private func contact(_ range: Double) -> GesValue {
        .record(typeName: "SensorContact", [("range", .float(range, unit: .meter)), ("hostile", .boolean(true))])
    }

    private func compile(_ script: String, withHandles: Bool = true) throws -> GameEventScriptProgram {
        var builder = GesProgramBuilder()
        if withHandles { builder = builder.withHandleTypes(try GesSchemaSet(parsing: Self.schemas).handleTypes, access: .unknown) }
        return try builder.addScript("module main\n" + script).compile()
    }

    private func failure(_ script: String, withHandles: Bool = true) throws -> String? {
        do {
            _ = try compile(script, withHandles: withHandles)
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
