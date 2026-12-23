// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import XCTest

@testable import GameEventScriptNetwork

// The states of a latest topic a server end publishes to many clients, each through its connection: publishing plus the poll
// that sends, with the states and deltas shared between the clients (GesNetworkStateShare) and with every connection encoding
// for itself. The records hold items of about 24 bytes, 5 % of which change per state, and none comes back. Rows: every client
// the same state; every client a state of its own, which shares nothing; the same with a difference the sampled words miss; 66
// states in turn; small records of equal length in 32 groups; the clients confirm four different bases. Times are medians and
// printed, not asserted. Mirrors the C# tests (GesNetworkTopicBenchmarkTests).
final class NetworkTopicBenchmarkTests: XCTestCase {
    private static let cases: [(name: String, clients: Int, bytes: Int, groups: Int, hidden: Bool, bases: Int)] = [
        ("one client", 1, 1024, 1, false, 1),
        ("one client", 1, 8192, 1, false, 1),
        ("one state", 64, 1024, 1, false, 1),
        ("one state", 64, 8192, 1, false, 1),
        ("one state", 64, 32_768, 1, false, 1),
        ("one state", 1000, 1024, 1, false, 1),
        ("four bases", 64, 8192, 1, false, 4),
        ("66 states", 132, 1024, 66, false, 1),
        ("small groups", 64, 27, 32, false, 1),
        ("own states", 64, 8192, 64, false, 1),
        ("own, unseen by samples", 64, 8192, 64, true, 1),
    ]

    func testTopicStateCost() throws {
        guard ProcessInfo.processInfo.environment["GES_RUN_PERFORMANCE_TESTS"] == "1" else { throw XCTSkip("GES_RUN_PERFORMANCE_TESTS=1 runs the benchmark.") }
        _ = try measure(16, try TopicRecords(4096, 5, 100, 1), 4, false, 2, true, 60)
        _ = try measure(16, try TopicRecords(4096, 5, 100, 1), 4, false, 2, false, 60)
        var lines: [String] = []
        for (name, clients, bytes, groups, hidden, bases) in Self.cases {
            let rounds = min(max(3_000_000 / (clients * bytes), 10), 200)
            let records = try TopicRecords(bytes, 5, rounds + 40, 1)
            let alone = try measure(clients, records, groups, hidden, bases, false, rounds)
            let shared = try measure(clients, records, groups, hidden, bases, true, rounds)
            let perClient = Self.text(shared / Double(clients), 100)
            lines.append(
                "\(name) \(clients) clients \(bytes) bytes: shared \(Self.text(shared, 10)) µs (\(perClient) µs/client), per connection \(Self.text(alone, 10)) µs, factor \(Self.text(alone / shared, 100))"
            )
        }
        print("States of a latest topic (Swift), publish and poll per state:\n" + lines.joined(separator: "\n"))
    }

    private static func text(_ value: Double, _ scale: Double) -> String { "\((value * scale).rounded() / scale)" }

    private func measure(_ clients: Int, _ records: TopicRecords, _ groups: Int, _ hidden: Bool, _ bases: Int, _ shares: Bool, _ rounds: Int) throws -> Double {
        let session = try TopicSession(clients: clients, bases: bases, shares: shares)
        defer { session.dispose() }
        let connections = try (0..<clients).map { try session.end.connection(client: $0) }
        var times: [Double] = []
        for round in 0..<rounds + bases + 6 {
            let state = try session.next()
            let own = (0..<groups).map { groups == 1 ? records[state] : records.own(state, $0, hidden: hidden) }
            let start = DispatchTime.now().uptimeNanoseconds
            for client in 0..<clients { _ = connections[client].publish(route: TopicSimulation.world, payload: own[client % groups]) }
            try session.poll()
            if round >= bases + 6 { times.append(Double(DispatchTime.now().uptimeNanoseconds - start) / 1000) }
            try session.deliver()
        }
        times.sort()
        return times[times.count / 2]
    }
}
