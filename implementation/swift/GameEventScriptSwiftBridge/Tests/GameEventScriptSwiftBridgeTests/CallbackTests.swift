// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import XCTest

final class CallbackTests: XCTestCase {
    enum Failure: Error { case unexpected }

    func testClosureSubscriptionsPreservePriorityTagsAndCapturedDelivery() throws {
        let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).build().startForTest()
        let signature = try GesMessageSignature(name: "Start", parameters: ["value"])
        var received: [String] = []
        let low = try host.subscribe(signature) { message, _ in received.append("low:\(message.arguments[0])") }
        _ = try host.subscribe(signature, matchingTags: ["ready"], withoutTags: ["skip"], priority: 5) { _, _ in received.append("high") }
        _ = try host.subscribeMessageName("Start", priority: -1) { _, _ in received.append("name") }
        try host.receive(.init(name: "Start", nativeArguments: [("value", 42)], tags: ["ready"]))
        XCTAssertTrue(low.unsubscribe())
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(received, ["high", "low:42", "name"])
        received.removeAll()
        try host.receive(.init(name: "Start", nativeArguments: [("value", 43)], tags: ["skip"]))
        _ = try host.runToCompletion()
        XCTAssertEqual(received, ["name"])
    }

    func testClosureFailuresRetainRuntimeClassification() throws {
        for explicit in [false, true] {
            let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).build().startForTest()
            _ = try host.subscribeMessageName("Start") { _, _ in
                if explicit { throw try GesExtensionFaultError(code: "app.failed", message: "Failed") }
                throw Failure.unexpected
            }
            try host.receive(.init(name: "Start"))
            let result = try host.runToCompletion()
            XCTAssertEqual(result.state, .runtimeError)
            XCTAssertEqual(result.diagnostic?.phase, .runtime)
            XCTAssertEqual(result.diagnostic?.code, explicit ? "app.failed" : "runtime.nativeHandlerFailure")
            XCTAssertEqual(result.diagnostic?.handlerName, "Start(*)")
        }
    }

    func testNamedDictionaryBindingUsesSignatureOrderAndRejectsMissingOrPositionalLabels() throws {
        let signature = try GesMessageSignature(name: "Done", parameters: ["z", "a"])
        let message = try signature.withNativeArguments(["a": "hello", " z ": 12])
        XCTAssertEqual(message.signatureId, "Done(z,a)")
        XCTAssertEqual(message.arguments[0], .integer(12))
        XCTAssertEqual(message.arguments[1], .text("hello"))
        XCTAssertThrowsError(try signature.withNativeArguments(["a": 1]))
        XCTAssertThrowsError(try signature.withNativeArguments(["a": 1, "other": 2]))
        XCTAssertThrowsError(try signature.withNativeArguments(["a": 1, " a ": 2]))
        XCTAssertThrowsError(try GesMessageSignature(name: "Done", parameters: ["_"]).withNativeArguments(["_": 1]))
        let positional = try GameEventScriptMessage(name: "Done", nativeArguments: [(nil, 1), (nil, "two")])
        XCTAssertEqual(positional.signatureId, "Done(_,_)")
    }

    func testContextAndPublishClosureUsePortableDelivery() throws {
        var outbound: [GameEventScriptMessage] = []
        var local: [GameEventScriptMessage] = []
        let sink = GesBridgePublishSink {
            outbound.append($0)
            return true
        }
        let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).withPublishSink(sink).build().startForTest()
        _ = try host.subscribeMessageName("Done") { message, _ in local.append(message) }
        _ = try host.subscribeMessageName("Start") { _, context in
            try context.emit("Done", nativeArguments: [("value", 1)])
            let result = try context.publish("Done", nativeArguments: [("value", "published")], tags: ["ready"])
            XCTAssertTrue(result.localAccepted)
            XCTAssertTrue(result.outboundAccepted)
        }
        try host.receive(.init(name: "Start"))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(local.count, 2)
        XCTAssertEqual(outbound, [local[1]])
    }

    func testExtensionRegistryValidatesIdentityAndFallsBack() throws {
        let function = try GesBridgeExtension(namespace: "app", name: "value", parameters: ["a", "b"]) { try $0.setNativeValue(42) }
        let fallback = try GesBridgeExtensionRegistry([function])
        let registry = try GesBridgeExtensionRegistry([], fallback: fallback)
        let call = GesExtensionCall()
        try XCTUnwrap(registry.resolve(function.reference)).invoke(call)
        XCTAssertEqual(call.result, .integer(42))
        XCTAssertNil(try registry.resolve(.init(extensionName: "app", functionName: "value", argumentLabels: ["b", "a"])))
        XCTAssertThrowsError(try GesBridgeExtensionRegistry([function, function]))
        XCTAssertThrowsError(try GesBridgeExtensionRegistry([GesBridgeExtension(namespace: GesHostLibrary.namespace, name: "storage") { _ in }]))
        XCTAssertThrowsError(try GesBridgeExtension(namespace: "app", name: "value", parameters: ["a", "a"]) { _ in })
        XCTAssertNoThrow(try GesBridgeExtension(namespace: "app", name: "value", parameters: ["_", "_"]) { _ in })
        XCTAssertThrowsError(try GesValueArguments().nativeValue(at: 0, as: Int?.self))
    }

    func testNestedNamespacesAreNamespacesOfTheirOwn() throws {
        let nested = try GesBridgeExtension(namespace: "navigation.core", name: "distance", parameters: ["from"]) { try $0.setNativeValue(42) }
        XCTAssertEqual(nested.reference.extensionName, "navigation.core")
        XCTAssertEqual(nested.reference.functionName, "distance")
        XCTAssertEqual(nested.reference.signatureID, "navigation.core.distance(from)")
        let registry = try GesBridgeExtensionRegistry([nested])
        XCTAssertNotNil(try registry.resolve(.init(extensionName: " navigation.core ", functionName: "distance", argumentLabels: ["from"])))
        XCTAssertNil(try registry.resolve(.init(extensionName: "navigation", functionName: "distance", argumentLabels: ["from"])))
        for name in ["", ".", "a.", ".a", "a..b", "a.B", "a.b_1", "a. b", "a.1"] { XCTAssertThrowsError(try GesBridgeExtension(namespace: name, name: "distance") { _ in }, name) }
        XCTAssertThrowsError(try GesBridgeExtension(namespace: "navigation", name: "core.distance") { _ in })
        XCTAssertThrowsError(try GesBridgeExtensionRegistry([GesBridgeExtension(namespace: "host.time", name: "zone") { _ in }]))
        XCTAssertNoThrow(try GesBridgeExtensionRegistry([GesBridgeExtension(namespace: "hosted.time", name: "zone") { _ in }]))
    }

    func testRegistriesListTheirMembersAndThoseOfTheirFallback() throws {
        func function(_ namespace: String, _ name: String, _ parameters: [String] = []) throws -> GesBridgeExtension { try .init(namespace: namespace, name: name, parameters: parameters) { _ in } }

        func listed(_ registry: any GesExtensionRegistry) throws -> [String] { try XCTUnwrap(registry.references).map(\.signatureID).sorted() }

        let twice = try function("game", "twice", ["_"])
        let base = try GesBridgeExtensionRegistry([twice, function("navigation.core", "half", ["value"])])
        XCTAssertEqual(try listed(base), ["game.twice(_)", "navigation.core.half(value)"])
        XCTAssertEqual(try listed(GesBridgeExtensionRegistry([])), [])

        // The `twice` in front of that of the fallback is listed once.
        let chained = try GesBridgeExtensionRegistry([twice, function("game", "damage", ["_"])], fallback: base)
        XCTAssertEqual(try listed(chained), ["game.damage(_)", "game.twice(_)", "navigation.core.half(value)"])
        XCTAssertEqual(try listed(GesHostLibrary.extensions(next: GesGeometryLibrary.extensions(next: chained))), try listed(chained))
        XCTAssertEqual(try listed(GesBridgeExtensionRegistry([twice], fallback: GesGeometryLibrary.extensions())), ["game.twice(_)"])

        let schemas = try GesSchemaSet(parsing: "extension :game { function damage(_ amount: :Number integer) → :Number integer }\nextension :navigation.core { function half(value: :Number) → :Number }")
        let issues = try schemas.checkExtensions(chained)
        XCTAssertEqual(issues.map(\.kind), [.undeclared])
        XCTAssertEqual(issues.map(\.reference.signatureID), ["game.twice(_)"])
    }

    func testARegistryInFrontOfOneThatCannotListCannotListEither() throws {
        struct SilentRegistry: GesExtensionRegistry {
            func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { nil }
        }

        let chained = try GesBridgeExtensionRegistry([GesBridgeExtension(namespace: "game", name: "twice") { _ in }], fallback: SilentRegistry())
        XCTAssertNil(chained.references)
        XCTAssertNil(GesHostLibrary.extensions(next: chained).references)
        let schemas = try GesSchemaSet(parsing: "extension :game { function damage(_ amount: :Number integer) → :Number integer }")
        XCTAssertEqual(try schemas.checkExtensions(chained).map(\.kind), [.missing], "Only what is missing is found.")
    }

    func testTheHostLibraryKeepsEveryNamespaceBelowHost() throws {
        final class RecordingRegistry: GesExtensionRegistry {
            var asked: [String] = []

            func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? {
                asked.append(reference.extensionName)
                return nil
            }
        }

        let recording = RecordingRegistry()
        let registry = GesHostLibrary.extensions(next: recording)
        XCTAssertNotNil(try registry.resolve(.init(extensionName: "host", functionName: "storage", argumentLabels: [])))
        for name in ["host.time", "host.host", "hosted.time", "app.host"] { XCTAssertNil(try registry.resolve(.init(extensionName: name, functionName: "storage", argumentLabels: []))) }
        XCTAssertEqual(recording.asked, ["hosted.time", "app.host"])
    }
}
