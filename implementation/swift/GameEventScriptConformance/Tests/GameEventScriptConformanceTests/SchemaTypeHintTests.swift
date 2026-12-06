// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import XCTest

@_spi(Compiler) @testable import GameEventScriptRuntime

/// The schema types in scripts (specs/Schemas.md#schema-types-in-scripts) are covered by the Conformance suites
/// compile.schema-types and runtime.schema-types; these tests cover what one schema set cannot declare there: several
/// schema sets, an external type catalog and a filtered list of handle types. Mirrors the C# tests.
final class SchemaTypeHintTests: XCTestCase {
    private static let schemas = """
        schema :SensorContact as {
          range: :Quantity(m) between 0m and 1000m step 1cm
          hostile: :Boolean
        }
        schema :Radar as { contacts: :List(:SensorContact) max 8 }
        schema :Escort as { leader: @Ship, pilot: @Pilot }
        schema :Ship as { radar: :Radar, escort: :Escort }
        schema :Pilot as { name: :Text }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        handle @Pilot of :Pilot with id :Number integer between 0 and 65535
        """

    private static let script = "module main\non Go { emit Out(value: 1) }"

    // A field of a handle type the program does not declare reads as unknown, so its meta members are not checked.
    func testAFieldOfAnUndeclaredHandleTypeIsUnknown() throws {
        let shipsOnly = try GesSchemaSet(parsing: Self.schemas).handleTypes.filter { $0.name != "Pilot" }
        let builder = GesProgramBuilder().withHandleTypes(shipsOnly, access: .unknown)
        XCTAssertNoThrow(try builder.addScript("module main\non Go(escort as :Escort) { emit Out(value: escort.pilot.@id) }").compile())
    }

    // A catalog type named like a reachable schema type is a duplicate, as a script record is.
    func testACatalogTypeNamedLikeASchemaTypeIsADuplicate() throws {
        let catalog = try GesDeclaredExternalTypeCatalog([try GesExternalTypeDefinition(name: "SensorContact", fields: [.init(name: "x", kind: .float)], constructors: [])])
        let builder = GesProgramBuilder().withHandleTypes(try GesSchemaSet(parsing: Self.schemas).handleTypes, access: .unknown).withExternalTypeCatalog(catalog)
        XCTAssertEqual(try diagnostics { try builder.addScript(Self.script).compile() }.first?.code, GesDiagnosticCodes.validateDuplicateType)
    }

    // Two schema sets may share a schema type only with the same fields, whatever their rules and List bounds; the diagnostic names the
    // handle types through which each declaration was reached.
    func testSchemaSetsDeclaringATypeDifferentlyConflict() throws {
        let ships = try GesSchemaSet(parsing: Self.schemas).handleTypes
        let other = try buoys("schema :SensorContact as { hostile: :Boolean }")
        let builder = GesProgramBuilder().withHandleTypes(ships, access: .unknown).withHandleTypes(other.handleTypes, access: .unknown)
        let found = try diagnostics { try builder.addScript(Self.script).compile() }
        XCTAssertEqual(found.count, 1)
        XCTAssertEqual(found.first?.code, GesDiagnosticCodes.validateDuplicateType)
        XCTAssertEqual(found.first?.symbol, "SensorContact")
        XCTAssertTrue(found.first?.message.contains("'@Buoy'") == true)
        XCTAssertTrue(found.first?.message.contains("'@Ship'") == true)
        let same = try buoys("schema :SensorContact as { range: :Quantity(m) between 0m and 50m step 1m, hostile: :Boolean }")
        XCTAssertNoThrow(try GesProgramBuilder().withHandleTypes(ships).withHandleTypes(same.handleTypes).addScript(Self.script).compile())
        XCTAssertNoThrow(try GesProgramBuilder().withHandleTypes(ships).withHandleTypes(try Self.towers().handleTypes).addScript(Self.script).compile())
    }

    // A store record field of a schema type counts its fields in `[:entryBytes]`, each List at the largest bound of the schema sets; the
    // towers' `max 4` is visited first, the ships' `max 8` wins.
    func testEntryBytesCountASchemaTypeFieldAtItsLargestListBound() throws {
        func entryBytes(_ sets: GesSchemaSet...) throws -> Int64 {
            let builder = GesProgramBuilder()
            for set in sets { builder.withHandleTypes(set.handleTypes) }
            return try builder.addScript(Self.slotScript).compile().entryBytes(of: "Slot")
        }

        let ships = try GesSchemaSet(parsing: Self.schemas)
        let towers = try Self.towers()
        XCTAssertGreaterThan(try entryBytes(ships), try entryBytes(towers))
        XCTAssertEqual(try entryBytes(ships, towers), try entryBytes(ships))
    }

    // The store type hash covers the fields of a schema type a stored record names, as of a nested script record, so
    // Programs compiled against schema sets that order a type's fields differently cannot share a store.
    func testTheStoreTypeHashCoversSchemaTypeFields() throws {
        func hash(_ set: GesSchemaSet) throws -> UInt64 {
            let program = try GesProgramBuilder().withHandleTypes(set.handleTypes).addScript(Self.slotScript).compile()
            let entry = try XCTUnwrap(program.bindings.entries.first { $0.kind == .storeType && program.stringConstants[Int($0.name)] == "Slot" })
            return GesStoreTypeLayout.read(entry.argumentNames).hash
        }

        let reordered = try GesSchemaSet(
            parsing: Self.schemas.replacingOccurrences(
                of: "range: :Quantity(m) between 0m and 1000m step 1cm\n  hostile: :Boolean",
                with: "hostile: :Boolean\n  range: :Quantity(m) between 0m and 1000m step 1cm"
            )
        )
        XCTAssertNotEqual(try hash(try GesSchemaSet(parsing: Self.schemas)), try hash(reordered))
    }

    // A stored record may name a schema type only when the type's fields have a bounded size, as for a script record.
    func testAStoredSchemaTypeNeedsBoundedFields() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Radar as { contacts: :List(:Boolean) }
                schema :Tower as { radar: :Radar }
                handle @Tower of :Tower with id :Number integer between 0 and 65535
                """
        )
        let builder = GesProgramBuilder().withHandleTypes(set.handleTypes).addScript(Self.slotScript)
        XCTAssertEqual(try diagnostics { try builder.compile() }.first?.code, GesDiagnosticCodes.validateInvalidHandleDeclaration)
    }

    // A schema type field without a script type, here a union holding an unbounded List, has no known size and cannot be stored.
    func testAStoredSchemaTypeNeedsScriptTypedFields() throws {
        let set = try GesSchemaSet(
            parsing: """
                schema :Radar as { marks: :Number | :List(:Boolean) }
                schema :Tower as { radar: :Radar }
                handle @Tower of :Tower with id :Number integer between 0 and 65535
                """
        )
        let builder = GesProgramBuilder().withHandleTypes(set.handleTypes).addScript(Self.slotScript)
        XCTAssertEqual(try diagnostics { try builder.compile() }.first?.code, GesDiagnosticCodes.validateInvalidHandleDeclaration)
    }

    private static let slotScript = "module main\nrecord :Slot as { radar: :Radar }\nhandle @Slot of :Slot with id :Number integer between 0 and 9\non Go { emit Out(entry: @Slot[:entryBytes]) }"

    private static func towers() throws -> GesSchemaSet {
        try GesSchemaSet(
            parsing: """
                schema :SensorContact as { range: :Quantity(m) between 0m and 50m step 1m, hostile: :Boolean }
                schema :Radar as { contacts: :List(:SensorContact) max 4 }
                schema :Tower as { radar: :Radar }
                handle @Tower of :Tower with id :Number integer between 0 and 65535
                """
        )
    }

    private func buoys(_ contact: String) throws -> GesSchemaSet {
        try GesSchemaSet(
            parsing: contact + """

                schema :Buoy as { contact: :SensorContact }
                handle @Buoy of :Buoy with id :Number integer between 0 and 65535
                """
        )
    }

    private func diagnostics(_ compile: () throws -> GameEventScriptProgram) throws -> [GesDiagnostic] {
        do {
            _ = try compile()
            XCTFail("expected a compile error")
            return []
        } catch let error as GesCompileError {
            return error.diagnostics
        }
    }
}
