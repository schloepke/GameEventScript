// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The Swift details of the registry check, whose rules the shared corpus owns (api/extension-check.md): the default of the
/// protocol member, thrown errors, and that neither a load nor a call reads the list.
final class ExtensionCheckTests: XCTestCase {
    enum Failure: Error { case resolver }

    // As written before the list existed.
    private struct HandwrittenRegistry: GesExtensionRegistry, GesExtensionFunction {
        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { reference.signatureID == "app.keep(_)" ? self : nil }

        func invoke(_ call: GesExtensionCall) throws { call.setValue(call.arguments[0]) }
    }

    private struct FailingRegistry: GesExtensionRegistry {
        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { throw Failure.resolver }
    }

    private final class CountingRegistry: GesExtensionRegistry {
        var reads = 0

        var references: [GesExtensionReference]? {
            reads += 1
            return []
        }

        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { HandwrittenRegistry() }
    }

    private static let source = "extension :app {\n  function keep(_ value: :Number) → :Number\n  function size() → :Number\n}"

    func testARegistryWithoutTheListCannotListAlsoBehindTheLibraries() throws {
        let schemas = try GesSchemaSet(parsing: Self.source)
        let registry = HandwrittenRegistry()
        for checked: any GesExtensionRegistry in [
            registry, GesHostLibrary.extensions(next: registry), GesGeometryLibrary.extensions(next: registry), GesHostLibrary.extensions(next: GesGeometryLibrary.extensions(next: registry)),
        ] {
            XCTAssertNil(checked.references)
            let issues = try schemas.checkExtensions(checked)
            XCTAssertEqual(issues.map(\.kind), [.missing])
            XCTAssertEqual(issues.map(\.reference.signatureID), ["app.size()"])
        }
        XCTAssertEqual(GesHostLibrary.extensions().references?.count, 0)
        XCTAssertEqual(GesGeometryLibrary.extensions().references?.count, 0)
    }

    func testTheRegistryOfAHostWithoutExtensionsListsNone() throws {
        let host = try GameEventScriptHost.makeBuilder().build().startForTest()
        var listed: [GesExtensionReference]?
        _ = try host.subscribe(.init(name: "Start", parameters: [])) { _, context in listed = context.extensionRegistry.references }
        XCTAssertTrue(try host.receive(.init(name: "Start")))
        _ = try host.runToCompletion()
        XCTAssertEqual(listed?.count, 0)
    }

    func testRegistryErrorsAndUnknownNamespacesAreThrown() throws {
        let schemas = try GesSchemaSet(parsing: "extension :aK { function f() → :Nothing }")
        XCTAssertThrowsError(try schemas.checkExtensions(FailingRegistry())) { XCTAssertEqual($0 as? Failure, .resolver) }
        XCTAssertThrowsError(try schemas.checkExtensions(HandwrittenRegistry(), namespaces: ["a\u{212A}"]), "A Kelvin sign equals K for Swift's String, not by Unicode scalars.") {
            guard case GesApiError.invalidArgument = $0 else { return XCTFail("\($0)") }
        }
    }

    func testNeitherALoadNorACallReadsTheList() throws {
        let registry = CountingRegistry()
        let program = try GesProgramBuilder().withSchemas(GesSchemaSet(parsing: "extension :app { function keep(_ value: :Number) → :Number }")).withImports(":app").addScript("on Start() { emit Done(value: :app.keep(7)) }").compile()
        let host = try GameEventScriptHost.makeBuilder().withExtensionRegistry(GesHostLibrary.extensions(next: GesGeometryLibrary.extensions(next: registry))).build().startForTest()
        _ = try host.load(program)
        XCTAssertTrue(try host.receive(.init(name: "Start")))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(registry.reads, 0)
        _ = try GesSchemaSet(parsing: Self.source).checkExtensions(registry)
        XCTAssertEqual(registry.reads, 1)
    }
}
