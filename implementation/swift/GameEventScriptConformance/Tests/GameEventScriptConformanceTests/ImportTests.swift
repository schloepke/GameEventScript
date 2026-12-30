// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The Conformance suite compile.imports covers what imports bring and refuse; these tests cover what only the API shows: `imported`,
/// also after a failure, equal bytes with debug sections, replaced sets, and a clash with the external type catalog. Mirrors the C#
/// tests.
final class ImportTests: XCTestCase {
    private static let world = """
        module engine.world
        schema :Team as { title: :Text }
        schema :UnitState as { name: :Text, team: :Team }
        projection :UnitDisplay of :UnitState as { name }
        handle @Unit of :UnitState with id :Number integer between 0 and 9
        schema :Report as { amount: :Number }
        """

    private static let damage = """
        module engine.damage
        message Hit(part: :Tag, _ damage: :Number)
        message Miss()
        message Fire(charge: :Tag)
        messages DamageEvents as (Hit, Miss)
        messages Orders(unit: :Number integer between 0 and 9) as (Fire)
        extension :engine.math { function near(a: :Number, b: :Number) → :Number }
        """

    private func set() throws -> GesSchemaSet { try GesSchemaSet(sources: [.init(name: "world.gess", text: Self.world), .init(name: "damage.gess", text: Self.damage)]) }

    private func diagnostics(_ builder: GesProgramBuilder) -> [GesDiagnostic] {
        do {
            _ = try builder.compile()
            return []
        } catch { return (error as? GesCompileError)?.diagnostics ?? [] }
    }

    private func place(_ diagnostic: GesDiagnostic?) -> String {
        "\(diagnostic?.sourceLocation?.sourceName ?? "")(\(diagnostic?.sourceLocation?.line ?? 0),\(diagnostic?.sourceLocation?.column ?? 0))"
    }

    // Scripts and schemas are enough: types, handle types, extensions and messages compile without a host or a registry.
    func testImportedDescribesWhatAllImportsBring() throws {
        let builder = GesProgramBuilder().withSchemas(try set()).withImports("inbound DamageEvents partial leading (drone)", ":engine.math")
        XCTAssertTrue(builder.imported.schemas.isEmpty)
        builder.addScript(
            """
            module main
            import @Unit from engine.world
            import outbound Orders, Miss
            on Hit(drone, part) { emit Miss() }
            on Go(unit as @Unit, report as :UnitDisplay) { emit Out(name: unit.name, near: :engine.math.near(a: 1, b: 2), other: report.name) }
            """,
            sourceName: "main.ges"
        )
        _ = try builder.compile()
        let imported = builder.imported
        XCTAssertEqual(imported.schemas.map(\.name), ["Team", "UnitState", "UnitDisplay"])
        XCTAssertEqual(imported.handleTypes.map(\.name), ["Unit"])
        XCTAssertEqual(imported.extensions.map { ":\($0.namespace).\($0.name)(\($0.reference.argumentLabels.joined(separator: ",")))" }, [":engine.math.near(a,b)"])
        XCTAssertEqual(imported.inbound.map(\.description), ["Hit partial leading (drone)", "Miss partial leading (drone)"])
        XCTAssertEqual(imported.inbound[0].signature.parameters, ["drone", "part", "_"])
        XCTAssertTrue(imported.inbound[0].isPartial)
        XCTAssertEqual(imported.inbound[0].leading, ["drone"])
        XCTAssertEqual(Set(imported.outbound.map(\.schema.name)), ["Miss", "Orders"])
        XCTAssertEqual(imported.outbound.first { $0.schema.name == "Orders" }?.signature.parameters, ["unit", "message"])
        XCTAssertFalse(imported.outbound[0].isPartial)
    }

    // An editor still learns what the valid imports bring, those of a source that fails to parse included.
    func testImportedRemainsAfterAFailure() throws {
        let builder = GesProgramBuilder().withSchemas(try set()).withImports("inbound Hit").addScript("import :Report, :Nowhere\non Go { emit }\n", sourceName: "broken.ges")
        XCTAssertEqual(diagnostics(builder).first?.phase, .parse)
        XCTAssertEqual(builder.imported.schemas.map(\.name), ["Report"])
        XCTAssertEqual(builder.imported.inbound.count, 1)
    }

    // A handle type given directly, imported by the host or by the source compiles to the same bytes, debug sections included
    // between the first two.
    func testEveryRouteGivesTheSameBytes() throws {
        let body = "on Go(unit as @Unit) { emit Out(name: unit.name, title: unit.team.title, view: unit as :UnitDisplay) }\n"
        let set = try set()
        let given = try GesProgramBuilder().withHandleTypes(set.handleTypes).addScript(body, sourceName: "main.ges").compile()
        let standard = try GesProgramBuilder().withSchemas(set).withImports("engine.damage", "@Unit", "inbound Hit", ":Report").addScript(body, sourceName: "main.ges").compile()
        XCTAssertEqual(try given.encode(), try standard.encode())
        let plain = try GesProgramBuilder().withHandleTypes(set.handleTypes).withDebugInfo(.none).addScript(body, sourceName: "main.ges").compile()
        let written = try GesProgramBuilder().withSchemas(set).withDebugInfo(.none).addScript("import engine.world\nimport outbound Miss\n" + body, sourceName: "main.ges").compile()
        XCTAssertEqual(try plain.encode(), try written.encode())
    }

    // The builder has one set; a later one replaces it together with what is open.
    func testALaterSetReplacesTheFirst() throws {
        let builder = GesProgramBuilder().withSchemas(try set(), open: []).addScript("import :Report\n", sourceName: "main.ges")
        XCTAssertEqual(diagnostics(builder).map(\.code), [GesDiagnosticCodes.validateImportNotOpen])
        XCTAssertNoThrow(try builder.withSchemas(try set()).compile())
        builder.withSchemas(try GesSchemaSet(parsing: "schema :Other as { a: :Number }"))
        XCTAssertEqual(diagnostics(builder).map(\.code), [GesDiagnosticCodes.validateUnknownImport])
        XCTAssertTrue(builder.imported.schemas.isEmpty)
    }

    // The import that brings a type is what clashes with the catalog, a standard import at its place in the list.
    func testACatalogTypeClashesAtTheImport() throws {
        let catalog = try GesDeclaredExternalTypeCatalog([try GesExternalTypeDefinition(name: "Report", fields: [.init(name: "x", kind: .float)], constructors: [])])
        let written = diagnostics(GesProgramBuilder().withSchemas(try set()).withExternalTypeCatalog(catalog).addScript("module main\nimport :Team, :Report\n", sourceName: "main.ges"))
        XCTAssertEqual(written.map(\.code), [GesDiagnosticCodes.validateDuplicateType])
        XCTAssertEqual(place(written.first), "main.ges(2,15)")
        let standard = diagnostics(GesProgramBuilder().withSchemas(try set()).withImports(":Team", ":Report").withExternalTypeCatalog(catalog).addScript("module main\n", sourceName: "main.ges"))
        XCTAssertEqual(place(standard.first), "imports(2,1)")
    }

    // An imported handle type takes its access mark from the same type given directly.
    func testAGivenHandleTypeKeepsItsMarkBesideAnImport() throws {
        let set = try set()
        let body = "\non Go(unit as @Unit) { transaction { set unit.name to 'x' } }\n"
        let builder = GesProgramBuilder().withSchemas(set).withHandleTypes(set.handleTypes, access: .readOnly).addScript("import @Unit" + body, sourceName: "main.ges")
        let marked = diagnostics(builder)
        XCTAssertFalse(marked.isEmpty)
        XCTAssertEqual(marked.map(\.code), diagnostics(GesProgramBuilder().withHandleTypes(set.handleTypes, access: .readOnly).addScript(body, sourceName: "main.ges")).map(\.code))
        XCTAssertEqual(builder.imported.handleTypes.count, 1)
    }
}
