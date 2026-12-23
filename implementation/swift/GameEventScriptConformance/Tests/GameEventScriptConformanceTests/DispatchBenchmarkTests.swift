// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Receiving one message with three arguments and four tags and running its handler, whose body reads one argument: in a host
/// of 30 handlers of different message names, and of 30 handlers of one name of which the tag filter of one matches, each with
/// short and long tags; and one message for 30 handlers without filters. The same messages are asked for with `wants`, and made
/// from texts and from checked tags. Dispatch allocates nothing; the times, the best of several samples, are printed, not
/// asserted. Mirrors the C# tests (GesDispatchBenchmarkTests).
final class DispatchBenchmarkTests: XCTestCase {
    private static let shortTags = ["radar", "contact", "enemy", "tracked"]
    private static let longTags = ["sensorradarcontact", "detectedenemyvehicle", "relationenemyfaction", "contactstatetracked"]
    private static let body = "if range < 0 { emit Out(value: 0) }"

    func testReceiveAndRun() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var lines: [String] = []
            for (kind, tags) in [("short tags", Self.shortTags), ("long tags", Self.longTags)] {
                let names = (0..<30).map { "on Sensed\($0)(part, contact, range) matching #\(tags[3]) without #silent { \(Self.body) }" }
                let filters = (0..<30).map { "on Sensed7(part, contact, range) matching #\($0 == 17 ? tags[3] : "\(tags[0])\($0)") without #silent { \(Self.body) }" }
                lines.append(try measure("30 names, \(kind)", names, tags))
                lines.append(try measure("30 filters, \(kind)", filters, tags))
            }
            lines.append(try measure("30 handlers of one message", (0..<30).map { _ in "on Sensed7(part, contact, range) { \(Self.body) }" }, []))
            print("Dispatch (Swift), per message:\n" + lines.joined(separator: "\n"))
        #endif
    }

    // Reading by name in a handler: a constant name of one Map and of Maps that hold it at different places in turn, and the
    // keys of a List as Texts and as Tags. A read allocates nothing, so wide Maps cost the bytes of narrow ones.
    func testReadByName() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            var lines: [String] = []
            for (row, read) in [
                ("constant name", ":Range(1, 992)[:sum index => map.speed]"),
                ("constant name, two layouts in turn", ":Range(1, 62)[:sum index => maps[:sum each => each.speed]]"),
                ("Texts in turn", ":Range(1, 124)[:sum index => texts[:sum key => map[key]]]"),
                ("Tags in turn", ":Range(1, 124)[:sum index => tags[:sum key => map[key]]]"),
            ] {
                let narrow = try measureRead(row, read, 4)
                let wide = try measureRead(row, read, 64)
                XCTAssertEqual(narrow.allocations, wide.allocations, row)
                lines += [narrow.line, wide.line]
            }
            print("Reads by name (Swift), per read with its loop:\n" + lines.joined(separator: "\n"))
        #endif
    }

    #if canImport(Darwin)
        private final class MadeHandler: GesNativeMessageHandler {
            var arguments: [GesMessageArgument] = []

            func handle(_ message: GameEventScriptMessage, context: GesContext) throws { arguments = Array(message.arguments) }
        }

        private func measureRead(_ row: String, _ read: String, _ width: Int) throws -> (line: String, allocations: Int64) {
            let keys = (0..<width - 1).map { "k\($0)" } + ["speed"]
            let literal = "[" + keys.map { $0 + ": 1" }.joined(separator: ", ") + "]"
            let other = "[" + keys.map { ($0 == "speed" ? $0 : "z" + $0) + ": 1" }.joined(separator: ", ") + "]"
            let asked = (0..<8).map { keys[$0 * width / 8] }
            var limits = GesRuntimeLimits()
            limits.maxExecutionSteps = 0
            limits.maxLoopIterations = 0
            let host = try GameEventScriptHost.makeBuilder().withRuntimeLimits(limits).build()
            let source = """
                module bench
                on Make {
                  let map be \(literal)
                  let other be \(other)
                  emit Made(map: map, maps: [map, other, map, other, map, other, map, other, map, other, map, other, map, other, map, other])
                }
                on Go(texts, tags, map, maps) { if \(read) < 0 { emit Out(value: 0) } }
                """
            _ = try host.load(try GesProgramBuilder().addScript(source).compile())
            // The Maps of the literals are made once, outside the measured handler.
            let made = MadeHandler()
            _ = try host.subscribeMessageName("Made", handler: made)
            _ = try host.startForTest()
            XCTAssertTrue(try host.receive(try GameEventScriptMessage(name: "Make", arguments: [])))
            _ = try host.runToCompletion()
            let lists = [try GesMessageArgument(name: "texts", value: .list(asked.map(GesValue.text))), try GesMessageArgument(name: "tags", value: .list(try asked.map { try GesValue.tag($0) }))]
            let message = try GameEventScriptMessage(name: "Go", arguments: lists + made.arguments)

            func run() throws { guard try host.receive(message), try host.runToCompletion().processedMessages == 1 else { return XCTFail(row) } }

            for _ in 0..<20 { try run() }
            var best = UInt64.max
            for _ in 0..<100 {
                let start = ges_monotonic_nanoseconds()
                try run()
                best = min(best, ges_monotonic_nanoseconds() - start)
            }
            XCTAssertTrue(ges_allocation_begin())
            try run()
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            return ("\(width) keys, \(row): \(best / 992) ns", Int64(sample.allocations))
        }

        private func measure(_ row: String, _ handlers: [String], _ tags: [String]) throws -> String {
            let host = try GameEventScriptHost.makeBuilder().build()
            _ = try host.load(try GesProgramBuilder().addScript("module bench\n" + handlers.joined(separator: "\n")).compile())
            _ = try host.startForTest()
            let arguments = [("part", GesValue.text("radar")), ("contact", .integer(4)), ("range", .float(120.5))]
            let checked = try arguments.map { try GesMessageArgument(name: $0.0, value: $0.1) }
            let signature = try GesMessageSignature(name: "Sensed7", parameters: arguments.map(\.0))
            let values = arguments.map(\.1)
            let checkedTags = try GesMessageTags(tags)
            let message = try GameEventScriptMessage(name: "Sensed7", arguments: checked, tags: tags)
            XCTAssertEqual(message, signature.makeMessage(values, tags: checkedTags))

            func time(_ step: String, allocates: Bool, _ action: () throws -> Bool) throws -> String {
                func run(_ count: Int) throws { for _ in 0..<count where try !action() { return XCTFail("\(row), \(step)") } }

                try run(500)
                var best = UInt64.max
                for _ in 0..<20 {
                    let start = ges_monotonic_nanoseconds()
                    try run(500)
                    best = min(best, ges_monotonic_nanoseconds() - start)
                }
                XCTAssertTrue(ges_allocation_begin())
                try run(100)
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                if !allocates { XCTAssertEqual(sample.allocations, 0, "\(row), \(step)") }
                return "\(row), \(step): \(best / 500) ns, \(sample.allocations / 100) allocations, \(sample.bytes / 100) B"
            }

            return try [
                time("receive and run", allocates: false) { try host.receive(message) && host.runToCompletion().processedMessages == 1 },
                time("wants", allocates: false) { try host.wants("Sensed7", tags: checkedTags) },
                time("make from texts", allocates: true) { try GameEventScriptMessage(name: "Sensed7", arguments: checked, tags: tags).tags.count == tags.count },
                time("make from checked tags", allocates: true) { signature.makeMessage(values, tags: checkedTags) != nil },
            ].joined(separator: "\n")
        }
    #endif
}
