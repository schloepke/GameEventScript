// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
@_spi(Tool) import GameEventScriptCompiler
@_spi(Builtin) @_spi(Compiler) import GameEventScriptRuntime
import XCTest

/// The schema modules that the compiler ships, `ges.geometry` and `ges.host`, and that they equal the libraries. Mirrors the C#
/// `GesSchemaLibraryTests`, which also keeps their texts current.
final class SchemaLibraryTests: XCTestCase {
    private static let shapes = "on Go(p, q) { let box be :Box(upper: q, lower: p)\n emit Out(size: :geometry.size(box), disc: q is :Disc, low: box.lower) }\n"

    // The registry of a library that also lists its types.
    private struct Listed: GesExternalTypeRegistry {
        let types: [GesExternalTypeDefinition]?
        let constructors: (any GesExternalTypeRegistry)?

        func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? { try constructors?.resolve(reference) }
    }

    // The declarations say exactly what the libraries implement: names, fields, constructors, labels, kinds and units.
    func testTheShippedModulesEqualTheLibraries() throws {
        XCTAssertEqual(GesSchemaLibrary.modules.map(\.module), ["ges.geometry", "ges.host"])
        let geometry = try GesSchemaSet(builtinSources: [GesSchemaLibrary.modules[0].source])
        let host = try GesSchemaSet(builtinSources: [GesSchemaLibrary.modules[1].source])

        let text = { (issue: GesExternalTypeIssue) in "\(issue.kind) \(issue.typeName).\(issue.fieldName ?? "") \(issue.constructor?.signatureID ?? "")" }
        XCTAssertEqual(try geometry.checkExternalTypes(Listed(types: GesGeometryLibrary.types, constructors: GesGeometryLibrary.externalTypes())).map(text), [])
        XCTAssertTrue(try geometry.checkExtensions(GesGeometryLibrary.extensions()).isEmpty)
        XCTAssertEqual(GesGeometryLibrary.functions.map(\.signatureID).sorted(), geometry.extensions.map(\.reference.signatureID).sorted())

        XCTAssertEqual(try host.checkExternalTypes(Listed(types: GesHostLibrary.types, constructors: nil)).map(text), [])
        XCTAssertTrue(try host.checkExtensions(GesHostLibrary.extensions()).isEmpty)
        for function in host.extensions { XCTAssertTrue(GesHostLibrary.hasFunction(function.namespace, function.name, function.arguments.count), function.name) }
        XCTAssertEqual(host.extensions.map(\.reference.signatureID), ["host.storage()", "host.now()"])
    }

    // The catalogs, a standard import and the library's own namespace and types give one Program; an `import` line changes only the
    // debug sections.
    func testCatalogAndImportsGiveTheSameBytes() throws {
        let script = Self.shapes + "on Look { emit Out(storage: :host.storage().free, now: :host.now()) }\n"
        let catalog = { GesProgramBuilder().withExternalTypeCatalog(GesHostLibrary.catalog(next: GesGeometryLibrary.catalog())) }
        let bytes = { (builder: GesProgramBuilder, text: String) in try builder.addScript(text, sourceName: "main.ges").compile().encode() }
        let expected = try bytes(catalog(), script)
        XCTAssertEqual(try bytes(GesProgramBuilder().withImports("ges.geometry", "ges.host"), script), expected)
        XCTAssertEqual(try bytes(GesProgramBuilder().withImports(":host", ":geometry, :Box, :Disc from ges.geometry"), script), expected)
        let plain = try bytes(catalog().withDebugInfo(.none), script)
        XCTAssertEqual(try bytes(GesProgramBuilder().withDebugInfo(.none), "import ges.geometry\nimport ges.host\n" + script), plain)
    }

    // What the imports bring, also of a compilation with errors.
    func testImportedListsTheShippedDeclarations() throws {
        let builder = GesProgramBuilder().withImports("ges.host", ":Box").addScript("on Go(p) { emit Out(a: :Box(size: p, lower: p), b: :HostStorage()) }\n", sourceName: "main.ges")
        XCTAssertEqual(messages(builder).count, 2)
        XCTAssertEqual(builder.imported.externalTypes.map(\.name), ["Box", "HostStorage"])
        XCTAssertEqual(builder.imported.extensions.map(\.name), ["storage", "now"])
    }

    // The corpus compares codes and places. The texts name the way out, and never what is not open.
    func testHintsNameWhatOnlyAnImportLacks() throws {
        let schemas = try GesSchemaSet(
            parsing: "module game.navigation\nexternal :Route as { length: :Number, constructor (length) }\nschema :Mark as { name: :Text max 8 }\nextension :nav { predicate far(_ route: :Route) }\n"
        )
        let script = "record :Trip as { route: :Route, mark: :Mark, shape: :Box }\non Go(p) { emit Out(a: :Route(length: 1), b: :Disc(radius: 1), c: :Mark(name: #a), d: :host.now()) }\n"
        let unknown = { (name: String, module: String) in "Unknown type ':\(name)' in this program." + (module.isEmpty ? "" : " \(module) declares :\(name), but it is not imported.") }
        XCTAssertEqual(
            messages(GesProgramBuilder().withSchemas(schemas).addScript(script)),
            [
                unknown("Route", "game.navigation"), unknown("Mark", "game.navigation"), unknown("Box", "ges.geometry"), unknown("Route", "game.navigation"), unknown("Disc", "ges.geometry"), unknown("Mark", ""),
                "':host.now' is not a function of the standard host library this compilation offers. ges.host declares :host.now, but it is not imported.",
            ]
        )
        for message in messages(GesProgramBuilder().withSchemas(schemas, open: []).addScript(script)) { XCTAssertFalse(message.contains("declares"), message) }

        XCTAssertEqual(
            messages(GesProgramBuilder().addScript("import :Discs\nimport :Box from ges.host\nimport :Route from game.navigation\non Go { }\n")),
            ["No schemas are given that ':Discs' could be imported from. The closest is :Disc.", "ges.host has no type :Box; ges.geometry has it.", "No schemas are given that ':Route' could be imported from."]
        )
        XCTAssertEqual(
            messages(GesProgramBuilder().withSchemas(schemas, open: []).addScript("import :Discs\nimport :Box from ges.host\nimport :Disc from ges.geometri\non Go { }\n")),
            ["The schemas have no type :Discs.", "ges.host has no type :Box.", "The schemas have no module ges.geometri."]
        )

        let builder = GesProgramBuilder().withSchemas(schemas).withImports(":nav").addScript("on Go(p) { emit Out(a: :geometry.size(p), b: p is :nav.far) }\n")
        _ = try builder.compile()
        XCTAssertEqual(builder.warnings.map(\.message), ["No declaration has the extension :geometry.size(_). ges.geometry declares :geometry.size, but it is not imported."])
    }

    private func messages(_ builder: GesProgramBuilder) -> [String] {
        do { _ = try builder.compile() } catch let error as GesCompileError { return error.diagnostics.map(\.message) } catch { return ["\(error)"] }
        return []
    }

    // Many compilations at once read the modules once.
    func testCompilationsOnSeveralThreadsShareTheModules() throws {
        final class Results: @unchecked Sendable {
            private let lock = NSLock()
            private var programs: [[UInt8]] = []

            func add(_ program: [UInt8]) { lock.withLock { programs.append(program) } }

            var all: [[UInt8]] { lock.withLock { programs } }
        }

        let results = Results()
        DispatchQueue.concurrentPerform(iterations: 32) { _ in
            if let program = try? GesProgramBuilder().withImports("ges.geometry").addScript(Self.shapes, sourceName: "main.ges").compile().encode() { results.add(Array(program)) }
        }
        XCTAssertEqual(results.all.count, 32)
        XCTAssertEqual(Set(results.all).count, 1)
    }

    // Prints the time of reading both modules, which a process pays once.
    func testReadingTheModulesIsCheap() throws {
        var times: [Double] = []
        for _ in 0..<50 {
            let start = DispatchTime.now().uptimeNanoseconds
            _ = try GesSchemaSet(builtinSources: GesSchemaLibrary.modules.map(\.source))
            times.append(Double(DispatchTime.now().uptimeNanoseconds - start) / 1000)
        }
        print("Shipped modules read in \(Int(times[0])) µs at first, \(Int(times.sorted()[25])) µs in the median.")
        XCTAssertLessThan(times[0], 1_000_000)
    }
}
