// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

#if canImport(Darwin)
    import Darwin
    import ObjectiveC
#endif

/// A host keeps working with the handle types of a schema set that its caller dropped, as in C#, where the declarations hold
/// their public schemas strongly; and the set, its schemas and types are freed with the host, without a cycle between them.
final class SchemaSetLifetimeTests: XCTestCase {
    private final class Gone {
        weak var set: GesSchemaSet?
        weak var schema: GesSchema?
        weak var type: GesHandleType?
        weak var host: GameEventScriptHost?
    }

    func testAHostAcceptsModelAnswersAfterItsSchemaSetIsDroppedAndFreesTheSetWithIt() throws {
        let gone = Gone()
        try {
            let resolver = try GeneratedHandleStateBenchmarkTests.ContactResolver()
            let host = try Self.host(resolver, gone)
            // Bot has no projections, and its state, which holds a Map, binds to no base schema, so nothing but the set held
            // the public schema of its state.
            XCTAssertNil(gone.set)
            XCTAssertNil(gone.schema)
            XCTAssertNotNil(gone.type)
            let out = GeneratedHandleStateBenchmarkTests.Out()
            _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: out)
            for _ in 0..<2 {
                resolver.advance()
                XCTAssertTrue(try host.receive(try GeneratedHandleStateBenchmarkTests.contactMessage()))
                XCTAssertEqual(try host.runToCompletion().state, .completed)
            }
            XCTAssertEqual(out.messages.count, 2)
            let value = out.messages.last?.arguments[0]
            XCTAssertEqual(value?["range"], .float(resolver.readings.latestReading!.range!, unit: .meter))
            XCTAssertEqual(value?["parts"], .integer(2))
        }()
        XCTAssertNil(gone.host)
        XCTAssertNil(gone.type)
    }

    #if canImport(Darwin)
        // What a set resolves is internal, so the test measures the memory in use: a kept set takes 15 KB and more.
        func testAFailedLoadAndADroppedSetKeepNoMemory() throws {
            let start = "schema :State as { n: :Number integer between 0 and 9, other: @Page optional }\nhandle @Page of :State with id :Text max 8 versioned by revision\n"
            let sources: [(text: String, code: String?)] = [
                (start + "schema :Broken as { a: :Missing }\n", "schema.unknownName"),
                (start + "schema :Broken as { a: :Text max 8, a: :Text max 8 }\n", "schema.duplicateName"),
                (start + "schema :Broken as { a: :Text max 8 name in slots }\n", "schema.unknownName"),
                (start + "schema :Broken as { own: :Number, all: :List(:Broken) max 3 depth 3, total: :Number computed by own + all[:sum b => b.total] }\n", "schema.cycle"),
                (
                    "schema :State as { n: :Number integer between 0 and 9, at: :State_Place default [x: 1] }\nschema :State_Place as { x: :Number integer between 0 and 9 }\n"
                        + "handle @Page of :State with id :Text max 8 versioned by revision\nhandle @Note of :State attached to @Page\n", nil
                ),
            ]
            for (text, code) in sources {
                func load() {
                    // Casting an error leaves autoreleased objects.
                    autoreleasepool {
                        do {
                            _ = try GesSchemaSet(sources: [GesSchemaSource(name: "state.gess", text: text)])
                            XCTAssertNil(code)
                        } catch {
                            XCTAssertEqual((error as? GesSchemaError)?.code, code, text)
                        }
                    }
                }

                for _ in 0..<5 { load() }
                let before = Self.memoryInUse()
                for _ in 0..<100 { load() }
                XCTAssertLessThan(Self.memoryInUse() - before, 200_000, text)
            }
        }

        private static func memoryInUse() -> Int {
            var statistics = malloc_statistics_t()
            malloc_zone_statistics(nil, &statistics)
            return Int(statistics.size_in_use)
        }
    #endif

    // A ready host with the fixture's types, built while only this function holds the set.
    private static func host(_ resolver: GeneratedHandleStateBenchmarkTests.ContactResolver, _ gone: Gone) throws -> GameEventScriptHost {
        let set = try GeneratedHandleStateBenchmarkTests.contactSet()
        gone.set = set
        gone.schema = try set.schema("BotView")
        gone.type = try set.handleType("Bot")
        let builder = GameEventScriptHost.makeBuilder()
        for type in set.handleTypes where type.hasState { try builder.withHandleResolver(resolver, for: type) }
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown)
            .addScript("module main\non Tick(readings as @Readings, passive as @Passive, bot as @Bot) { emit Out(value: [range: readings.latestReading.range, parts: bot.parts[:count]]) }")
            .compile()
        let host = try builder.build()
        gone.host = host
        _ = try host.load(program)
        _ = try host.startForTest()
        return host
    }
}
