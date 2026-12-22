// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Receiving one message with three arguments and four tags and running its handler, whose body reads one argument: in a host
/// of 30 handlers of different message names, and of 30 handlers of one name of which the tag filter of one matches, each with
/// short and long tags; and one message for 30 handlers without filters. Dispatch allocates nothing; the times, the best of
/// several samples, are printed, not asserted.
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
            print("Receive and run (Swift), per message:\n" + lines.joined(separator: "\n"))
        #endif
    }

    #if canImport(Darwin)
        private func measure(_ row: String, _ handlers: [String], _ tags: [String]) throws -> String {
            let host = try GameEventScriptHost.makeBuilder().build()
            _ = try host.load(try GesProgramBuilder().addScript("module bench\n" + handlers.joined(separator: "\n")).compile())
            _ = try host.startForTest()
            let arguments = [("part", GesValue.text("radar")), ("contact", .integer(4)), ("range", .float(120.5))]
            let message = try GameEventScriptMessage(name: "Sensed7", arguments: arguments.map { try GesMessageArgument(name: $0.0, value: $0.1) }, tags: tags)

            func run(_ count: Int) throws {
                for _ in 0..<count {
                    guard try host.receive(message), try host.runToCompletion().processedMessages == 1 else { return XCTFail(row) }
                }
            }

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
            XCTAssertEqual(sample.allocations, 0, row)
            return "\(row): \(best / 500) ns"
        }
    #endif
}
