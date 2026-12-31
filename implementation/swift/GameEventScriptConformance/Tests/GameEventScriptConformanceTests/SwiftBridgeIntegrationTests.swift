// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import XCTest

/// Native binding tests live outside the portable Markdown oracle. Compiler is a test-only dependency of the bridge consumer.
final class SwiftBridgeIntegrationTests: XCTestCase {
    /// Another thread calls an exported function through the runner's gate, its message is pumped without another receive, and a
    /// native handler on the pump's thread is refused.
    func testAnotherThreadCallsAnExportedFunctionThroughTheGate() throws {
        final class Shared: @unchecked Sendable {
            private let gate = NSLock()
            private var completed = 0
            private var inside: GesFunctionStatus?
            var function: GesBridgeFunction!

            func count() { gate.withLock { completed += 1 } }

            func enter(_ status: GesFunctionStatus) { gate.withLock { inside = inside ?? status } }

            var seen: (Int, GesFunctionStatus?) { gate.withLock { (completed, inside) } }
        }

        let source = """
            record :Unit as { hp: :Number default 0 }
            handle @Unit of :Unit with id :Number integer between 1 and 9
            export function add(_ by, unit) {
              transaction { add by to @Unit(unit).hp }
              emit Added(hp: @Unit(unit).hp)
              return @Unit(unit).hp
            }
            """
        let runner = try GesBridgeHostRunner(GameEventScriptHost.makeBuilder().build())
        let program = try runner.load(GesProgramBuilder().addScript(source, sourceName: "add.ges").compile())
        let function = try program.prepareFunction("add", labels: ["_", "unit"])
        let shared = Shared()
        shared.function = function
        let last = expectation(description: "The last message was pumped")
        let subscription = try runner.subscribe(.init(name: "Added", parameters: ["hp"])) { message, _ in
            shared.enter(try shared.function.call(.integer(1), .integer(1)).status)
            if message.arguments[0].asInteger == 200 { last.fulfill() }
        }
        XCTAssertEqual(try function.call(.integer(1), .integer(1)).diagnostic?.code, "runtime.functionNotReady")
        XCTAssertEqual(try runner.start().state, .ready)

        DispatchQueue.concurrentPerform(iterations: 200) { _ in if (try? function.call(.integer(1), .integer(1)).isCompleted) == true { shared.count() } }
        XCTAssertEqual(shared.seen.0, 200)
        wait(for: [last], timeout: 5)
        XCTAssertEqual(shared.seen.1, .refused)
        XCTAssertTrue(subscription.detach())
        XCTAssertEqual(try function.call(arguments: [.integer(0), .integer(1)]).value, .integer(200))

        XCTAssertThrowsError(try function.call(.integer(1)))
        XCTAssertThrowsError(try subscription.prepareFunction("add", labels: ["_", "unit"]))
        XCTAssertTrue(program.detach())
        XCTAssertEqual(try function.call(.integer(1), .integer(1)).diagnostic?.code, "runtime.functionNotReady")
        XCTAssertThrowsError(try program.prepareFunction("add", labels: ["_", "unit"]))
        runner.close()
        XCTAssertThrowsError(try function.call(.integer(1), .integer(1)))
        shared.function = nil
    }

    func testRunnerWakesForDelayedMessagesWithoutFurtherInput() throws {
        let program = try GesProgramBuilder().addScript("on Start { emit after 0.02s Done() }").compile()
        let runner = try GesBridgeHostRunner(GameEventScriptHost.makeBuilder().build())
        defer { runner.close() }
        let done = expectation(description: "Delayed delivery without another Receive")
        _ = try runner.subscribe(.init(name: "Done")) { _, _ in done.fulfill() }
        _ = try runner.load(program)
        XCTAssertEqual(try runner.start().state, .ready)
        XCTAssertTrue(try runner.receive(.init(name: "Start")))
        wait(for: [done], timeout: 5)
    }

    func testDelayedWorkOutlivesTheLastReferenceToTheRunner() throws {
        let program = try GesProgramBuilder().addScript("on Start { emit after 0.02s Done() }").compile()
        var runner: GesBridgeHostRunner? = try GesBridgeHostRunner(GameEventScriptHost.makeBuilder().build())
        let done = expectation(description: "Delayed delivery after the runner was released")
        _ = try runner?.subscribe(.init(name: "Done")) { _, _ in done.fulfill() }
        _ = try runner?.load(program)
        XCTAssertEqual(try runner?.start().state, .ready)
        XCTAssertTrue(try runner?.receive(.init(name: "Start")) ?? false)
        runner = nil
        wait(for: [done], timeout: 5)
    }

    private static let schemas = """
        external :Player as { name: :Text, score: :Number integer, constructor (score, name), constructor () }
        external :Reader as { value: :Number, constructor () }
        external :Builder as { constructor () }
        extension :app {
          function double(_ value: :Number integer) → :Number integer
          function fail() → :Number
        }
        """

    @GesType("Player")
    struct Player {
        @GesField
        let name: String
        @GesField
        let score: Int

        @GesConstruct
        init(score: Int, name: String) {
            self.name = name
            self.score = score
        }
    }

    enum Failure: Error { case unexpected }

    func testTypedCatalogExtensionAndExternalConstructorExecuteFromBinary() throws {
        let player = try Player.createGesType()
        let types = try GesBridgeExternalTypeRegistry([player.binding])
        let extensions = try GesBridgeExtensionRegistry([
            .init(namespace: "app", name: "double", parameters: ["_"]) { call in
                let number: Int = try call.arguments.nativeValue(at: 0)
                try call.setNativeValue(number * 2)
            }
        ])
        let source = """
            module bridge.example
            on Start() {
                let player be :Player(name: "Ada", score: :app.double(21))
                emit Done(name: player.name, score: player.score)
            }
            """
        let compiled = try GesProgramBuilder().withSchemas(GesSchemaSet(parsing: Self.schemas)).withImports(":Player", ":Reader", ":Builder", ":app").addScript(source).compile()
        let bytes = try compiled.encode()
        let program = try GameEventScriptProgram.read(bytes)
        let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).withExtensionRegistry(extensions).withExternalTypeRegistry(types).build().startForTest()
        var result: GameEventScriptMessage?
        _ = try host.subscribe(.init(name: "Done", parameters: ["name", "score"])) { message, _ in result = message }
        _ = try host.load(program)
        try host.receive(.init(name: "Start"))
        let execution = try host.runToCompletion()
        XCTAssertEqual(execution.state, .completed, "\(String(describing: execution.diagnostic))")
        XCTAssertEqual(result?.arguments[0], .text("Ada"))
        XCTAssertEqual(result?.arguments[1], .integer(42))
    }

    func testExtensionAndConstructorFailuresRetainDeclaredAndUnexpectedClassification() throws {
        for explicit in [true, false] {
            let fail: () throws -> Void = {
                if explicit { throw try GesExtensionFaultError(code: "app.failure", message: "Failed") }
                throw Failure.unexpected
            }
            let extensions = try GesBridgeExtensionRegistry([.init(namespace: "app", name: "fail") { _ in try fail() }])
            let type = try GesBridgeTypeBinding<Player>(
                "Player",
                fields: [],
                constructors: [
                    .init { _ in
                        try fail()
                        return Player(score: 0, name: "")
                    }
                ]
            )
            let types = try GesBridgeExternalTypeRegistry([type.binding])
            for (expression, unexpected) in [(":app.fail()", "runtime.extensionCallFailed"), (":Player()", "runtime.externalConstructorFailed")] {
                let program = try GesProgramBuilder().withSchemas(GesSchemaSet(parsing: Self.schemas)).withImports(":Player", ":Reader", ":Builder", ":app").addScript("on Start() { emit Done(\(expression)) }").compile()
                let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).withExtensionRegistry(extensions).withExternalTypeRegistry(types).build().startForTest()
                _ = try host.load(program)
                try host.receive(.init(name: "Start"))
                let result = try host.runToCompletion()
                XCTAssertEqual(result.state, .runtimeError)
                XCTAssertEqual(result.diagnostic?.code, explicit ? "app.failure" : unexpected)
                XCTAssertEqual(result.diagnostic?.handlerName, "Start()")
            }
        }
    }

    func testAHostsOwnFatalErrorKeepsItsDiagnosticAtEveryBoundary() throws {
        struct OwnError: GesFatalRuntimeError {
            let diagnostic: GesDiagnostic
        }

        let own = OwnError(diagnostic: try GesExtensionFaultError(code: "app.own", message: "Own").diagnostic)
        let extensions = try GesBridgeExtensionRegistry([.init(namespace: "app", name: "fail") { _ in throw own }])
        let reader = try GesBridgeTypeBinding<Player>(
            "Reader",
            fields: [try .init("value", kind: .float) { _ in throw own }],
            constructors: [.init { _ in Player(score: 0, name: "") }]
        )
        let builder = try GesBridgeTypeBinding<Player>("Builder", fields: [], constructors: [.init { _ in throw own }])
        let types = try GesBridgeExternalTypeRegistry([reader.binding, builder.binding])
        let sources = [
            "on Start() { emit Done(:app.fail()) }",
            "on Start() { emit Done(:Builder()) }",
            "on Start() { let reader be :Reader()\n emit Done(reader.value) }",
            "on Start() { emit Native() }",
        ]
        for source in sources {
            let program = try GesProgramBuilder().withSchemas(GesSchemaSet(parsing: Self.schemas)).withImports(":Player", ":Reader", ":Builder", ":app").addScript(source).compile()
            let host = try GameEventScriptHost.makeBuilder().withRandomSeed(1).withExtensionRegistry(extensions).withExternalTypeRegistry(types).build().startForTest()
            _ = try host.subscribe(.init(name: "Native")) { _, _ in throw own }
            _ = try host.load(program)
            try host.receive(.init(name: "Start"))
            let result = try host.runToCompletion()
            XCTAssertEqual(result.state, .runtimeError, source)
            XCTAssertEqual(result.diagnostic?.code, "app.own", source)
        }
    }

    func testRunnerSchedulesInitializationAndDetachesProgram() throws {
        let program = try GesProgramBuilder().addScript("on initialization { emit Ready() }\non Start() { emit Done() }").compile()
        let runner = try GesBridgeHostRunner(GameEventScriptHost.makeBuilder().withRandomSeed(1).build().startForTest())
        defer { runner.close() }
        // The shared dispatcher may drain work between an isIdle check and an explicit pump, so lastResult can
        // describe a later empty pump. Per-instance start results and native deliveries are pump-independent.
        let done = expectation(description: "Done delivered once")
        _ = try runner.subscribe(.init(name: "Done")) { _, _ in done.fulfill() }
        let instance = try runner.load(program)
        while !runner.isIdle { _ = try runner.runToCompletion() }
        XCTAssertEqual(instance.startResult?.state, .ready)
        XCTAssertEqual(instance.startResult?.emittedMessages, 1)
        XCTAssertTrue(instance.isAttached)
        try runner.receive(.init(name: "Start"))
        while !runner.isIdle { _ = try runner.runToCompletion() }
        wait(for: [done], timeout: 5)
        XCTAssertTrue(instance.detach())
        XCTAssertFalse(instance.isAttached)
        XCTAssertFalse(try runner.receive(.init(name: "Start")))
        XCTAssertEqual(try runner.runToCompletion().emittedMessages, 0)
    }

    func testImmutableProgramRemainsReusableAcrossRunners() throws {
        let program = try GesProgramBuilder().addScript("on initialization { emit Ready() }").compile()
        let first = try GesBridgeHostRunner(GameEventScriptHost.makeBuilder().withRandomSeed(1).build().startForTest())
        let second = try GesBridgeHostRunner(GameEventScriptHost.makeBuilder().withRandomSeed(2).build().startForTest())
        defer {
            first.close()
            second.close()
        }
        let firstInstance = try first.load(program)
        let secondInstance = try second.load(program)
        while !first.isIdle { _ = try first.runToCompletion() }
        while !second.isIdle { _ = try second.runToCompletion() }
        // Start results are retained per instance whichever pump ran initialization; lastResult is not.
        XCTAssertEqual(firstInstance.startResult?.state, .ready)
        XCTAssertEqual(firstInstance.startResult?.emittedMessages, 1)
        XCTAssertEqual(secondInstance.startResult?.state, .ready)
        XCTAssertEqual(secondInstance.startResult?.emittedMessages, 1)
        XCTAssertTrue(firstInstance.detach())
        XCTAssertFalse(firstInstance.isAttached)
        XCTAssertTrue(secondInstance.isAttached)
        XCTAssertNoThrow(try program.encode())
    }
}
