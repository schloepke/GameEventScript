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

    #if canImport(Darwin)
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
