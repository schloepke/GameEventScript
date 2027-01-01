// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Dispatch
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The cost of compiling and loading grows about linearly with the program, as `GesCompilationCostTests` checks for C#. Each case
/// compares one large program with sixteen of a sixteenth of its size, which together are as much work and may take a third of its time.
/// A step that takes quadratic time makes the large one up to sixteen times as expensive.
final class CompilationCostTests: XCTestCase {
    private static let parts = 16

    func testCompilingHandlersGrowsLinearly() throws {
        try assertLinear(compiling: 16_000) { count in [Self.module(count) { "on Event\($0)(amount) {\n    emit Event\(($0 + 1) % count)(amount)\n}\n" }] }
    }

    func testCompilingLoopsOfOneHandlerGrowsLinearly() throws {
        try assertLinear(compiling: 8_000) { count in
            ["module cost\non Main(items) {\n" + String(repeating: "    for item in items {\n        let next be item + 2\n        emit Log(next)\n    }\n", count: count) + "}\n"]
        }
    }

    func testCompilingManySourcesGrowsLinearly() throws {
        try assertLinear(compiling: 8_000) { count in (0..<count).map { "on Event\($0)(amount) {\n    emit Event\(($0 + 1) % count)(amount)\n}\n" } }
    }

    func testLoadingHandlersOfOneMessageGrowsLinearly() throws {
        func program(_ count: Int) throws -> GameEventScriptProgram { try Self.compile([Self.module(count) { _ in "on Tick(amount) { }\n" }]) }

        let (large, small) = (try program(16_000), try program(16_000 / Self.parts))
        try assertLinear(large: { try Self.load(large) }, small: { try Self.load(small) })
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments[0].description) }
    }

    /// Handlers of one signature are registered together; they still run by priority and then in the order of their registration.
    func testHandlersOfSeveralProgramsRunByPriorityAndThenInLoadOrder() throws {
        let handler = SeenHandler()
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.subscribe(.init(name: "Log", parameters: ["text"]), handler: handler)
        for (name, priority) in [("a", 0), ("b", 5), ("c", 0), ("d", -1), ("f", 5)] {
            let source = "module \(name)\non Tick(amount) { emit Log(text: \"\(name)1\") }\non Other { }\non Tick(amount) { emit Log(text: \"\(name)2\") }\non Tick as any { emit Log(text: \"\(name)3\") }\n"
            _ = try host.load(try Self.compile([source]), priority: priority)
        }

        _ = try host.startForTest()
        XCTAssertTrue(try host.receive(.init(name: "Tick", arguments: [.init(name: "amount", value: .integer(1))])))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
        XCTAssertEqual(handler.seen.joined(separator: " "), "b1 b2 b3 f1 f2 f3 a1 a2 a3 c1 c2 c3 d1 d2 d3")
    }

    private func assertLinear(compiling count: Int, _ sources: (Int) -> [String]) throws {
        let (large, small) = (sources(count), sources(count / Self.parts))
        try assertLinear(large: { _ = try Self.compile(large) }, small: { _ = try Self.compile(small) })
    }

    // Repeats until the fastest runs fit, so that other work of the machine costs rounds and no failure.
    private func assertLinear(large: () throws -> Void, small: () throws -> Void) throws {
        var (largeTime, smallTime) = (UInt64.max, UInt64.max)
        for _ in 0..<10 {
            smallTime = min(smallTime, try Self.measure { for _ in 0..<Self.parts { try small() } })
            largeTime = min(largeTime, try Self.measure(large))
            if largeTime < 3 * smallTime { return }
        }
        XCTFail("\(largeTime / 1000) µs against \(smallTime / 1000) µs.")
    }

    private static func measure(_ action: () throws -> Void) rethrows -> UInt64 {
        let start = DispatchTime.now().uptimeNanoseconds
        try action()
        return DispatchTime.now().uptimeNanoseconds - start
    }

    private static func module(_ count: Int, _ declaration: (Int) -> String) -> String { "module cost\n" + (0..<count).map(declaration).joined() }

    private static func compile(_ sources: [String]) throws -> GameEventScriptProgram {
        let builder = GesProgramBuilder()
        for (index, source) in sources.enumerated() { builder.addScript(source, sourceName: "source\(index).ges") }
        return try builder.compile()
    }

    private static func load(_ program: GameEventScriptProgram) throws {
        _ = try GameEventScriptHost.makeBuilder().build().load(program)
    }
}
