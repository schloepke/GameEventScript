// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

final class NetworkReconnectTests: XCTestCase {
    private static let source = """
        wire schema :State as { v: :Number integer between 0 and 255 }
        wire messages Commands as (Move)
        message Move(x: :Number integer between 0 and 255)

        network :Game as {
          client sends Commands reliable
          server publishes :State reliable
        }
        """

    private let commands = 0
    private let state = 1

    // The jittered delays of attempts 1 to 4 with test seed 7, draws 0 to 3, of the policy 500 ms, 200 %, 30 s, 20 %,
    // shared with the C# and TypeScript ports.
    private static let seed7: [Int64] = [565681, 1_070_138, 2_133_463, 4_030_772]

    private func network() throws -> GesBoundNetwork { try GesSchemaSet(parsing: Self.source).network("Game").bind() }

    private final class Recorder {
        var events: [String] = []
        var onEvent: ((GesNetworkEndEventKind) throws -> Void)?

        func handle(_ event: GesNetworkEndEvent) throws {
            switch event.kind {
            case .message:
                events.append("message \(event.route) \(Self.hex(event.payload))")
            case .reconnecting:
                events.append("reconnecting \(event.attempt) \(event.delayMicroseconds) \(event.code) \(event.detail) \(event.byPeer ? "True" : "False")")
            case .reconnected:
                events.append("reconnected \(event.resumed ? "True" : "False") \(event.security)")
            case .disconnected, .clientDisconnected:
                events.append("\(Self.name(event.kind)) \(event.client) \(event.code) \(event.byPeer ? "True" : "False")")
            case .connecting:
                events.append("connecting \(Self.hex(event.payload))")
            default:
                events.append("\(Self.name(event.kind)) \(event.client)")
            }
            try onEvent?(event.kind)
        }

        func take() -> [String] {
            let taken = events
            events.removeAll()
            return taken
        }

        static func name(_ kind: GesNetworkEndEventKind) -> String {
            let text = "\(kind)"
            return text.prefix(1).uppercased() + text.dropFirst()
        }

        static func hex(_ bytes: UnsafeRawBufferPointer) -> String {
            let digits = Array("0123456789ABCDEF")
            var text = ""
            for byte in bytes {
                text.append(digits[Int(byte >> 4)])
                text.append(digits[Int(byte & 15)])
            }
            return text
        }
    }

    private func poll(_ pair: GesNetworkPair, _ client: Recorder, _ server: Recorder) throws {
        try pair.client.poll(client.handle)
        try pair.server.poll(server.handle)
    }

    private func steady(maxAttempts: Int = 0) throws -> GesNetworkReconnect {
        try GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 200, maxDelayMicroseconds: 5000, maxAttempts: maxAttempts, jitterPercent: 0)
    }

    func testPolicyChecksItsRanges() throws {
        let policy = try GesNetworkReconnect()
        XCTAssertEqual(policy.firstDelayMicroseconds, 500_000)
        XCTAssertEqual(policy.factorPercent, 200)
        XCTAssertEqual(policy.maxDelayMicroseconds, 30_000_000)
        XCTAssertEqual(policy.maxAttempts, 0)
        XCTAssertEqual(policy.jitterPercent, 20)
        XCTAssertTrue(policy.resume)
        XCTAssertThrowsError(try GesNetworkReconnect(firstDelayMicroseconds: -1))
        XCTAssertThrowsError(try GesNetworkReconnect(firstDelayMicroseconds: 3_600_000_001, maxDelayMicroseconds: 3_600_000_000))
        XCTAssertThrowsError(try GesNetworkReconnect(factorPercent: 99))
        XCTAssertThrowsError(try GesNetworkReconnect(factorPercent: 1001))
        XCTAssertThrowsError(try GesNetworkReconnect(firstDelayMicroseconds: 10, maxDelayMicroseconds: 9))
        XCTAssertThrowsError(try GesNetworkReconnect(maxDelayMicroseconds: 3_600_000_001))
        XCTAssertThrowsError(try GesNetworkReconnect(maxAttempts: -1))
        XCTAssertThrowsError(try GesNetworkReconnect(jitterPercent: 21))
        XCTAssertThrowsError(try GesNetworkReconnect(jitterPercent: -1))
    }

    // Fixed vectors shared with the C# and TypeScript ports: the delays grow by the factor, truncated per step, up to the
    // largest delay, and a test seed draws the jitter from SHA-256("GESR", seed, draw).
    func testDelaysGrowAndDrawTheirJitterFromATestSeed() throws {
        let policy = try GesNetworkReconnect(firstDelayMicroseconds: 333, factorPercent: 150, maxDelayMicroseconds: 2000, jitterPercent: 0)
        XCTAssertEqual((1...7).map { policy.baseDelay($0) }, [333, 499, 748, 1122, 1683, 2000, 2000])
        let jittered = try GesNetworkReconnect(firstDelayMicroseconds: 500_000, factorPercent: 200, maxDelayMicroseconds: 30_000_000, jitterPercent: 20)
        XCTAssertEqual((1...4).map { jittered.delay($0, seed: 7, draw: Int64($0 - 1)) }, Self.seed7)
        for attempt in 1...4 {
            let delay = jittered.delay(attempt, seed: nil, draw: 0)
            let floor = jittered.baseDelay(attempt)
            XCTAssertTrue(delay >= floor && delay <= floor + floor / 5, "\(delay) within 20 % of \(floor)")
        }
    }

    func testADroppedTransportReconnectsWithANewSession() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8), reconnect: steady())
        defer { pair.release() }
        let client = Recorder()
        let server = Recorder()
        try poll(pair, client, server)
        _ = client.take()
        _ = server.take()

        try pair.dropTransport()
        XCTAssertEqual(pair.client.connection.state, .suspended)
        XCTAssertEqual(pair.client.nextDeadline, pair.now, "The end schedules the attempt at its next poll.")
        client.onEvent = { kind in
            if kind == .reconnecting { try pair.client.setToken(Array("u".utf8)) }
        }
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["reconnecting 1 1000 network.transportClosed  False"])
        XCTAssertEqual(server.take(), ["ClientDisconnected 0 network.transportClosed False"])
        XCTAssertTrue(pair.client.isReconnecting)
        XCTAssertEqual(pair.client.reconnectAttempt, 1)
        XCTAssertEqual(pair.client.nextDeadline, pair.now + 1000)

        // Sends wait in the suspended connection and a new session drops them.
        XCTAssertEqual(pair.client.send(route: commands, payload: [5]), .queued)
        XCTAssertEqual(pair.client.connection.queuedSendBytes, 1)
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), [], "No attempt before its time.")

        try pair.advance(by: 1000)
        try poll(pair, client, server)
        XCTAssertEqual(server.take(), ["connecting 75", "ClientConnected 1"], "The attempt carries the token set for it.")
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["reconnected False none"])
        XCTAssertFalse(pair.client.isReconnecting)
        XCTAssertEqual(pair.client.reconnectAttempt, 0)
        XCTAssertEqual(pair.client.connection.queuedSendBytes, 0, "The new session dropped the waiting send.")

        XCTAssertEqual(pair.client.send(route: commands, payload: [6]), .queued)
        XCTAssertEqual(pair.server.publish(route: state, payload: [7]), .queued)
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["message \(state) 07", "Received -1"])
        XCTAssertEqual(server.take(), ["message \(commands) 06", "Received -1"])
    }

    func testWithoutAPolicyADropCloses() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8))
        defer { pair.release() }
        let client = Recorder()
        let server = Recorder()
        try poll(pair, client, server)
        _ = client.take()
        try pair.dropTransport()
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["Disconnected -1 network.transportClosed False"])
        XCTAssertEqual(pair.client.connection.state, .closed)
    }

    func testARestartingServerReconnectsAndAClosingOneDoesNot() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8), reconnect: steady())
        defer { pair.release() }
        let client = Recorder()
        let server = Recorder()
        try poll(pair, client, server)
        _ = client.take()
        _ = server.take()
        pair.server.close("update", reconnect: true)
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["reconnecting 1 1000 network.restarting update True"])
        try pair.advance(by: 1000)
        try poll(pair, client, server)
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["reconnected False none"])

        _ = server.take()
        pair.server.close("bye")
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["Disconnected -1 network.closed True"])
        XCTAssertEqual(pair.client.connection.nextDeadline, .max)
    }

    func testTheEndGivesUpAfterItsLastAttempt() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8), reconnect: steady(maxAttempts: 2))
        defer { pair.release() }
        let client = Recorder()
        let server = Recorder()
        try poll(pair, client, server)
        _ = client.take()
        try pair.dropTransport()
        try poll(pair, client, server)
        try pair.advance(by: 1000)
        try pair.client.poll(client.handle)
        try pair.dropTransport()
        try pair.client.poll(client.handle)
        try pair.advance(by: 2000)
        try pair.client.poll(client.handle)
        try pair.dropTransport()
        try pair.client.poll(client.handle)
        XCTAssertEqual(
            client.take(),
            [
                "reconnecting 1 1000 network.transportClosed  False",
                "reconnecting 2 2000 network.transportClosed  False",
                "Disconnected -1 network.transportClosed False",
            ]
        )
        XCTAssertEqual(pair.client.connection.state, .closed)
        XCTAssertFalse(pair.client.isReconnecting)
    }

    func testClosingStopsReconnecting() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8), reconnect: steady())
        defer { pair.release() }
        let client = Recorder()
        let server = Recorder()
        try poll(pair, client, server)
        _ = client.take()
        try pair.dropTransport()
        try poll(pair, client, server)
        _ = client.take()
        pair.client.close("done")
        XCTAssertEqual(pair.client.connection.state, .closed)
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), ["Disconnected -1 network.closed False"])
        try pair.advance(by: 10_000)
        try poll(pair, client, server)
        XCTAssertEqual(client.take(), [])
        XCTAssertEqual(pair.client.send(route: commands, payload: [1]), .notConnected)
    }

    func testASessionThatNeverConnectedDoesNotReconnect() throws {
        let end = try GesNetworkClientEnd(
            network: network(),
            connector: Refusing(),
            options: .inProcess(),
            token: Array("t".utf8),
            clock: GesVirtualClock(),
            reconnect: steady()
        )
        defer { end.release() }
        let client = Recorder()
        try end.poll(client.handle)
        XCTAssertEqual(client.take(), ["Disconnected -1 network.transportClosed False"])
    }

    // A connector whose transport ends at once.
    private final class Refusing: GesNetworkConnector {
        var transport: GesNetworkTransport { .message }

        func connect(_ connection: GesNetworkConnection) throws -> any GesNetworkLink { Ended(connection) }

        private final class Ended: GesNetworkLink {
            let connection: GesNetworkConnection

            init(_ connection: GesNetworkConnection) { self.connection = connection }

            func receive(now: Int64) throws {
                try connection.advance(now)
                connection.transportClosed()
            }

            func transmit() throws {}

            func close() {}
        }
    }
}
