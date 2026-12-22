// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Dispatch moves queue entries instead of copying them and clears only what a handler used. These tests hold what that must
/// not change: nothing a message, a handler or a call held outlives its dispatch, and the limits apply to every handler.
final class DispatchLifetimeTests: XCTestCase {
    private static let source = """
        module main
        on Take(value) { let list be [value, value] }
        on Work(value) { let count be :Range(1, 400)[:count i where i > 0]
          if count = 400 { emit Out(value: count) } }
        on Call(value) { let made be :app.make(value) }
        on Construct(value) { let made be :Tracked(value: [value]) }
        on Deep(value) { let list be [[[[1]]]]
          emit Out(value: 0) }
        """

    // A tracked value as a message argument, an extension result and a constructor's argument and result.
    private final class Tracked: GesExternalValue {
        nonisolated(unsafe) static let declaration = try! GesExternalTypeDefinition(
            name: "Tracked",
            fields: [.init(name: "value", typeName: "List")],
            constructors: [.init(typeName: "Tracked", parameters: [.init(name: "value", typeName: "List")])]
        )
        var definition: GesExternalTypeDefinition { Self.declaration }

        func field(_ name: String) throws -> GesValue? { .integer(1) }
    }

    private struct Failure: Error {}

    private final class Weak {
        weak var value: Tracked?

        init(_ value: Tracked) { self.value = value }
    }

    private final class Embedding: GesExtensionRegistry, GesExtensionFunction, GesExternalTypeRegistry, GesExternalTypeConstructor, GesExternalTypeCatalog, GesNativeMessageHandler {
        var made: [Weak] = []
        var fails = false
        var outputs: [GesValue] = []
        weak var context: GesContext?

        var definition: GesExternalTypeConstructorDefinition { Tracked.declaration.constructors[0] }
        var types: [GesExternalTypeDefinition] { [Tracked.declaration] }

        func make() -> GesValue {
            let value = Tracked()
            made.append(Weak(value))
            return .external(value)
        }

        func resolve(_ typeName: String) throws -> GesExternalTypeDefinition? { typeName == "Tracked" ? Tracked.declaration : nil }

        func resolve(_ reference: GesExtensionReference) throws -> (any GesExtensionFunction)? { self }

        func resolve(_ reference: GesExternalTypeConstructorReference) throws -> (any GesExternalTypeConstructor)? { self }

        func invoke(_ call: GesExtensionCall) throws {
            context = call.context
            call.setValue(make())
            if fails { throw Failure() }
        }

        func invoke(_ call: GesExternalTypeConstructorCall) throws {
            let value = Tracked()
            made.append(Weak(value))
            try call.setExternalValue(value)
            if fails { throw Failure() }
        }

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws {
            if message.name == "Out" { outputs.append(message.arguments[0]) }
        }

        var alive: Int { made.filter { $0.value != nil }.count }
    }

    private func started(_ embedding: Embedding, _ limits: GesRuntimeLimits = .init()) throws -> GameEventScriptHost {
        let host = try GameEventScriptHost.makeBuilder().withRuntimeLimits(limits).withExtensionRegistry(embedding).withExternalTypeRegistry(embedding).build()
        _ = try host.load(try GesProgramBuilder().withExternalTypeCatalog(embedding).addScript(Self.source).compile())
        _ = try host.subscribeMessageName("Take", handler: embedding)
        _ = try host.subscribeMessageName("Out", handler: embedding)
        return try host.startForTest()
    }

    private func send(_ host: GameEventScriptHost, _ name: String, _ value: GesValue = .integer(1)) throws {
        XCTAssertTrue(try host.receive(.init(name: name, arguments: [.init(name: "value", value: value)])))
    }

    // More messages than the queue first holds, in several rounds, so that it grows and wraps around with entries in it.
    func testADispatchedMessageIsReleased() throws {
        let embedding = Embedding()
        let host = try started(embedding)
        for round in 1...3 {
            for _ in 0..<7 { try send(host, "Take", embedding.make()) }
            XCTAssertEqual(try host.runToCompletion().state, .completed)
            for _ in 0..<(15 * round) { try send(host, "Take", embedding.make()) }
            XCTAssertEqual(embedding.alive, 15 * round)
            XCTAssertEqual(try host.runToCompletion().processedMessages, 15 * round)
            XCTAssertEqual(embedding.alive, 0)
        }
    }

    func testAResetReleasesQueuedAndPausedMessages() throws {
        let embedding = Embedding()
        let host = try started(embedding)
        for _ in 0..<3 { try send(host, "Work", embedding.make()) }
        XCTAssertEqual(try host.executeFrame(opcodeBudget: 50).state, .paused)
        XCTAssertEqual(embedding.alive, 3)
        try host.reset()
        XCTAssertEqual(embedding.alive, 0)
        _ = try host.startForTest()
        try send(host, "Work", embedding.make())
        var frames = 0
        while try host.executeFrame(opcodeBudget: 50).state == .paused { frames += 1 }
        XCTAssertGreaterThan(frames, 1)
        XCTAssertEqual(embedding.outputs, [.integer(400)])
        XCTAssertEqual(embedding.alive, 0)
    }

    // The reused call containers hold neither arguments nor result after their call, whether it returns or throws.
    func testACallReleasesItsArgumentsAndResult() throws {
        let embedding = Embedding()
        let host = try started(embedding)
        for name in ["Call", "Construct"] {
            for fails in [false, true, false] {
                embedding.fails = fails
                let count = embedding.made.count
                try send(host, name, embedding.make())
                XCTAssertEqual(try host.runToCompletion().state, fails ? .runtimeError : .completed, name)
                XCTAssertEqual(embedding.made.count, count + 2, name)
                XCTAssertEqual(embedding.alive, 0, name)
            }
        }
    }

    // The host owns its context and VM, the context its budget; none of them holds the host.
    func testAHostIsReleasedAfterItsHandlersRan() throws {
        let embedding = Embedding()
        weak var released: GameEventScriptHost?
        try {
            let host = try started(embedding)
            released = host
            try send(host, "Call")
            XCTAssertEqual(try host.runToCompletion().state, .completed)
            XCTAssertNotNil(embedding.context)
            // Released with a paused handler as well.
            try send(host, "Work", embedding.make())
            XCTAssertEqual(try host.executeFrame(opcodeBudget: 50).state, .paused)
        }()
        XCTAssertNil(released)
        XCTAssertNil(embedding.context)
        XCTAssertEqual(embedding.alive, 0)
    }

    // The step and depth limits hold for each handler anew: after a handler that reached one, one that failed, one that paused
    // and a host reset.
    func testEveryHandlerHasItsOwnBudgetAndTheHostsLimits() throws {
        var limits = GesRuntimeLimits()
        limits.maxExecutionSteps = 600
        limits.maxValueDepth = 3
        let embedding = Embedding()
        let host = try started(embedding, limits)
        for _ in 0..<2 {
            for _ in 0..<2 {
                try send(host, "Deep")
                XCTAssertEqual(try host.runToCompletion().state, .runtimeLimitReached)
                try send(host, "Work")
                XCTAssertEqual(try host.runToCompletion().state, .runtimeLimitReached)
                try send(host, "Take")
                XCTAssertEqual(try host.runToCompletion().state, .completed)
                embedding.fails = true
                try send(host, "Call")
                XCTAssertEqual(try host.runToCompletion().state, .runtimeError)
                embedding.fails = false
                try send(host, "Call")
                XCTAssertEqual(try host.runToCompletion().state, .completed)
            }
            // The steps of a paused handler add up over its frames.
            try send(host, "Work")
            var last = try host.executeFrame(opcodeBudget: 50)
            var steps = last.executedOpcodes
            while last.state == .paused {
                last = try host.executeFrame(opcodeBudget: 50)
                steps += last.executedOpcodes
            }
            XCTAssertEqual(last.state, .runtimeLimitReached)
            XCTAssertEqual(steps, 600)
            try send(host, "Work")
            XCTAssertEqual(try host.executeFrame(opcodeBudget: 50).state, .paused)
            try host.reset()
            _ = try host.startForTest()
        }
        XCTAssertEqual(embedding.outputs, [])
    }
}
