// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
@_spi(Builtin) import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import XCTest

/// The Swift details of external declarations and of the check of external types, whose rules the shared corpus owns
/// (api/schema-externals.md): the defaults of the protocol member, thrown errors, that neither a load nor a call reads the list,
/// the lifetime of the declarations, and the geometry types, which only GES's own sources declare.
final class ExternalTypeCheckTests: XCTestCase {
    enum Failure: Error { case resolver }

    private static func makeArc() throws -> GesExternalTypeDefinition {
        let size = try GesExternalTypeParameterDefinition(name: "size", typeName: "Number")
        return try GesExternalTypeDefinition(name: "Arc", fields: [.init(name: "size", typeName: "Number")], constructors: [.init(typeName: "Arc", parameters: [size])])
    }

    // As written before the list existed: it resolves one constructor.
    private struct HandwrittenRegistry: GesExternalTypeRegistry, GesExternalTypeConstructor {
        let definition: GesExternalTypeConstructorDefinition

        init() throws { definition = try makeArc().constructors[0] }

        func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? { reference.signatureID == "Arc(size)" ? self : nil }

        func invoke(_ call: GesExternalTypeConstructorCall) throws { call.setNothing() }
    }

    private struct FailingRegistry: GesExternalTypeRegistry {
        func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? { throw Failure.resolver }
    }

    private final class CountingRegistry: GesExternalTypeRegistry {
        var reads = 0

        var types: [GesExternalTypeDefinition]? {
            reads += 1
            return try? [makeArc()]
        }

        func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? { try HandwrittenRegistry().resolve(reference) }
    }

    // A catalog and registry in one, as the Bridge's is, without a list of its own for the registry.
    private struct CatalogRegistry: GesExternalTypeCatalog, GesExternalTypeRegistry {
        let types: [GesExternalTypeDefinition]

        func resolve(_ typeName: String) throws -> GesExternalTypeDefinition? { types.first { $0.name == typeName } }

        func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? { try GesGeometryLibrary.externalTypes().resolve(reference) }
    }

    private static let source = "external :Arc as {\n  size: :Number\n  constructor (size)\n  constructor ()\n}\nexternal :Mark as { size: :Number }"

    private static let geometry = """
        module ges.geometry
        external :Box as {
          lower: :Point(unit)
          upper: :Point(unit)
          center: :Point(unit)
          size: :Vector(unit)
          constructor (lower, upper)
          constructor (center, size)
        }
        external :Poly as { points: :List(:Point(unit)), constructor (points) }
        external :Disc as {
          center: :Point(unit)
          radius: :Quantity(unit) | :Number
          constructor (center, radius)
          constructor (radius)
        }
        """

    func testARegistryWithoutTheListIsCheckedForConstructorsOnly() throws {
        let schemas = try GesSchemaSet(parsing: Self.source)
        let registry = try HandwrittenRegistry()
        for checked: any GesExternalTypeRegistry in [registry, GesGeometryLibrary.externalTypes(next: registry)] {
            XCTAssertNil(checked.types)
            let issues = try schemas.checkExternalTypes(checked)
            XCTAssertEqual(issues.map(\.kind), [.missing])
            XCTAssertEqual(issues.map(\.typeName), ["Arc"])
            XCTAssertEqual(issues.map(\.fieldName), [""])
            XCTAssertEqual(issues.map(\.constructor?.signatureID), ["Arc()"])
        }
        XCTAssertEqual(GesGeometryLibrary.externalTypes().types?.count, 0)
    }

    func testRegistryErrorsAndUnknownTypesAreThrown() throws {
        let schemas = try GesSchemaSet(parsing: "external :AK as { constructor () }")
        XCTAssertThrowsError(try schemas.checkExternalTypes(FailingRegistry())) { XCTAssertEqual($0 as? Failure, .resolver) }
        XCTAssertThrowsError(try schemas.checkExternalTypes(HandwrittenRegistry(), types: ["A\u{212A}"]), "A Kelvin sign equals K for Swift's String, not by Unicode scalars.") {
            guard case GesApiError.invalidArgument = $0 else { return XCTFail("\($0)") }
        }
    }

    func testNeitherALoadNorACallReadsTheList() throws {
        let registry = CountingRegistry()
        let program = try GesProgramBuilder().withExternalTypeCatalog(GesDeclaredExternalTypeCatalog([Self.makeArc()])).addScript("on Start() { emit Done(value: :Arc(size: 7)) }").compile()
        let host = try GameEventScriptHost.makeBuilder().withExternalTypeRegistry(GesGeometryLibrary.externalTypes(next: registry)).build().startForTest()
        _ = try host.load(program)
        XCTAssertTrue(try host.receive(.init(name: "Start")))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(registry.reads, 0)
        _ = try GesSchemaSet(parsing: Self.source).checkExternalTypes(registry)
        XCTAssertEqual(registry.reads, 1)
    }

    func testOnlyGesDeclaresTheGeometryTypesAndTheLibraryFitsThem() throws {
        for name in ["Box", "Poly", "Disc", "Point"] {
            XCTAssertThrowsError(try GesSchemaSet(parsing: "external :\(name) as {}")) { XCTAssertEqual(($0 as? GesSchemaError)?.code, "schema.duplicateName") }
        }
        XCTAssertThrowsError(try GesSchemaSet(builtinSources: [GesSchemaSource(name: "a.gess", text: "external :Point as {}")])) { XCTAssertEqual(($0 as? GesSchemaError)?.code, "schema.duplicateName") }

        let geometry = try GesSchemaSet(builtinSources: [GesSchemaSource(name: "geometry.gess", text: Self.geometry)])
        XCTAssertEqual(geometry.externalTypes.map(\.name), ["Box", "Poly", "Disc"])
        XCTAssertTrue(geometry.externalTypes.allSatisfy { $0.module == "ges.geometry" })
        XCTAssertEqual(try geometry.checkExternalTypes(GesGeometryLibrary.externalTypes()).count, 0, "The library resolves the constructors it does not list.")
        let listed = CatalogRegistry(types: GesGeometryLibrary.types)
        XCTAssertEqual((listed as any GesExternalTypeRegistry).types?.count, 3, "A registry that is a catalog lists the catalog's types.")
        XCTAssertEqual(try geometry.checkExternalTypes(listed).count, 0)
        // What extends the set is a project's source again.
        XCTAssertThrowsError(try GesSchemaSet(extending: geometry, sources: [GesSchemaSource(name: "own.gess", text: "module ges.geometry\nexternal :Other as {}")]))
    }

    func testExternalTypesChangeNoHashOfASchemaAndOutliveTheirSet() throws {
        let plain = "schema :Unit as { name: :Text }\nhandle @Unit of :Unit with id :Text max 8\nwire message Hit(by: @Unit)\nnetwork :Game as { client sends Hit reliable }"
        let without = try GesSchemaSet(parsing: plain)
        var with: GesSchemaSet? = try GesSchemaSet(parsing: plain + "\nexternal :Arc as { unit: :Unit, constructor (unit) }")
        XCTAssertEqual(without.schemas.count, with?.schemas.count)
        XCTAssertEqual(try without.schema(":Unit").hash, try with?.schema(":Unit").hash)
        XCTAssertEqual(try without.handleType("Unit").hash, try with?.handleType("Unit").hash)
        XCTAssertEqual(try without.network("Game").bind().hash, try with?.network("Game").bind().hash)
        let arc = try XCTUnwrap(with?.externalTypes.first)
        weak let released = with
        with = nil
        XCTAssertNil(released)
        XCTAssertEqual(arc.fields[0].alternatives[0].schema?.name, "Unit")
        XCTAssertEqual(arc.constructors[0].arguments[0].alternatives[0].schema?.name, "Unit")
    }
}
