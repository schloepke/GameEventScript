// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

final class NetworkResumeTests: XCTestCase {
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

    private func network() throws -> GesBoundNetwork { try GesSchemaSet(parsing: Self.source).network("Game").bind() }

    private func options(_ transport: GesNetworkTransport = .message, window: Int64 = 10_000_000) -> GesNetworkOptions {
        var options = GesNetworkOptions.inProcess()
        options.transport = transport
        options.resumeWindowMicroseconds = window
        options.insecureTestKeySeed = 3
        return options
    }

    private func steady(resume: Bool = true) throws -> GesNetworkReconnect {
        try GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 200, maxDelayMicroseconds: 5000, jitterPercent: 0, resume: resume)
    }

    // Records the events; on a connecting event whose hello presented a key it resumes the previous client when asked to.
    private final class Recorder {
        var events: [String] = []
        var resumes: GesNetworkServerEnd?

        func handle(_ event: GesNetworkEndEvent) throws {
            switch event.kind {
            case .message:
                events.append("message \(event.route) \(event.payload.map { $0 })")
            case .reconnecting:
                events.append("reconnecting \(event.attempt)")
            case .reconnected:
                events.append("reconnected \(event.resumed)")
            case .disconnected, .clientDisconnected, .clientSuspended:
                events.append("\(event.kind) \(event.client) \(event.code)")
            case .connecting:
                events.append("connecting \(event.client) previous \(event.previous)")
            default:
                events.append("\(event.kind) \(event.client)")
            }
            if event.kind == .connecting && event.previous >= 0, let end = resumes {
                try end.resume(client: event.client, previous: event.previous)
            }
        }

        func take() -> [String] {
            let taken = events
            events.removeAll()
            return taken
        }
    }

    private func poll(_ pair: GesNetworkPair, _ client: Recorder, _ server: Recorder) throws {
        try pair.client.poll(client.handle)
        try pair.server.poll(server.handle)
    }

    private func connected(
        _ transport: GesNetworkTransport = .message,
        resume: Bool = true,
        window: Int64 = 10_000_000
    ) throws -> (GesNetworkPair, Recorder, Recorder) {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8), options: options(transport, window: window), reconnect: steady(resume: resume))
        let client = Recorder()
        let server = Recorder()
        server.resumes = pair.server
        try poll(pair, client, server)
        _ = client.take()
        _ = server.take()
        return (pair, client, server)
    }

    // Reconnects after a drop: the attempt's hello, the server's connecting event and the client's first data packet.
    private func reconnect(_ pair: GesNetworkPair, _ client: Recorder, _ server: Recorder) throws {
        try poll(pair, client, server)
        try pair.advance(by: 1000)
        for _ in 0..<4 { try poll(pair, client, server) }
    }

    func testOptionsCheckTheResumeWindow() throws {
        var options = GesNetworkOptions.inProcess()
        options.resumeWindowMicroseconds = -1
        XCTAssertThrowsError(try GesNetworkConnection.makeServer(network: network(), now: 0, options: options))
        options.resumeWindowMicroseconds = 3_600_000_001
        XCTAssertThrowsError(try GesNetworkConnection.makeServer(network: network(), now: 0, options: options))
        XCTAssertThrowsError(try GesNetworkServerEnd(network: network(), acceptor: NoClients(), clock: GesVirtualClock(), maxSuspended: -1))
    }

    func testUnacknowledgedMessagesArriveExactlyOnceAfterAResume() throws {
        for transport in [GesNetworkTransport.message, .stream, .datagram] {
            let (pair, client, server) = try connected(transport)
            defer { pair.release() }
            let serverConnection = try pair.server.connection(client: 0)

            // Messages in both directions that the drop catches unacknowledged, and some sent while suspended.
            XCTAssertEqual(pair.client.send(route: commands, payload: [1]), .queued)
            XCTAssertEqual(pair.server.publish(route: state, payload: [2]), .queued)
            try poll(pair, client, server)
            XCTAssertEqual(client.take(), ["message \(state) [2]", "received -1"], "\(transport)")
            XCTAssertEqual(server.take(), ["message \(commands) [1]", "received -1"], "\(transport)")

            try pair.dropTransport()
            XCTAssertEqual(pair.client.send(route: commands, payload: [3]), .queued)
            try poll(pair, client, server)
            XCTAssertEqual(client.take(), ["reconnecting 1"], "\(transport)")
            XCTAssertEqual(server.take(), ["clientSuspended 0 network.transportClosed"], "\(transport)")
            XCTAssertEqual(serverConnection.state, .suspended)
            XCTAssertEqual(pair.server.publish(route: state, payload: [4]), .queued)

            try pair.advance(by: 1000)
            for _ in 0..<4 { try poll(pair, client, server) }
            XCTAssertEqual(client.take(), ["reconnected true", "message \(state) [4]", "received -1"], "\(transport)")
            XCTAssertEqual(server.take(), ["connecting 1 previous 0", "clientResumed 0", "message \(commands) [3]", "received -1"], "\(transport)")
            XCTAssertEqual(pair.server.clientCount, 1, "The connecting client left silently.")
            XCTAssertTrue(try pair.server.connection(client: 0) === serverConnection)
            XCTAssertEqual(serverConnection.state, .connected)

            // The resumed session continues, and a second drop resumes again with the rotated key.
            XCTAssertEqual(pair.client.send(route: commands, payload: [5]), .queued)
            try poll(pair, client, server)
            XCTAssertEqual(server.take(), ["message \(commands) [5]", "received -1"], "\(transport)")
            try pair.dropTransport()
            try reconnect(pair, client, server)
            XCTAssertEqual(client.take(), ["reconnecting 1", "reconnected true"], "\(transport)")
            XCTAssertEqual(server.take(), ["clientSuspended 0 network.transportClosed", "connecting 2 previous 0", "clientResumed 0"], "\(transport)")
        }
    }

    func testAHostThatDoesNotResumeStartsANewSessionAndEndsThePrevious() throws {
        let (pair, client, server) = try connected()
        defer { pair.release() }
        server.resumes = nil
        try pair.dropTransport()
        try reconnect(pair, client, server)
        XCTAssertEqual(client.take(), ["reconnecting 1", "reconnected false"])
        XCTAssertEqual(
            server.take(),
            ["clientSuspended 0 network.transportClosed", "connecting 1 previous 0", "clientConnected 1", "clientDisconnected 0 network.notResumed"]
        )
    }

    func testAPolicyWithoutResumeStartsANewSession() throws {
        let (pair, client, server) = try connected(resume: false)
        defer { pair.release() }
        try pair.dropTransport()
        try reconnect(pair, client, server)
        XCTAssertEqual(client.take(), ["reconnecting 1", "reconnected false"])
        XCTAssertEqual(server.take(), ["clientSuspended 0 network.transportClosed", "connecting 1 previous -1", "clientConnected 1"])
    }

    func testTheWindowEndsASuspendedClient() throws {
        let (pair, _, server) = try connected(window: 5000)
        defer { pair.release() }
        try pair.dropTransport()
        try pair.server.poll(server.handle)
        XCTAssertEqual(server.take(), ["clientSuspended 0 network.transportClosed"])
        XCTAssertEqual(pair.server.nextDeadline, pair.now + 5000)
        try pair.advance(by: 4999)
        try pair.server.poll(server.handle)
        XCTAssertEqual(server.take(), [])
        try pair.advance(by: 1)
        try pair.server.poll(server.handle)
        XCTAssertEqual(server.take(), ["clientDisconnected 0 network.notResumed"])
        XCTAssertEqual(pair.server.clientCount, 0)
    }

    func testResumeChecksItsArguments() throws {
        let (pair, client, server) = try connected()
        defer { pair.release() }
        XCTAssertThrowsError(try pair.server.resume(client: 0, previous: 0))
        XCTAssertThrowsError(try pair.server.resume(client: 7, previous: 0))
        server.resumes = nil
        try pair.dropTransport()
        try poll(pair, client, server)
        try pair.advance(by: 1000)
        try pair.client.poll(client.handle)
        var threw = false
        try pair.server.poll { event in
            guard event.kind == .connecting else { return }
            do {
                try pair.server.resume(client: event.client, previous: event.client)
            } catch GesApiError.invalidArgument {
                threw = true
            }
        }
        XCTAssertTrue(threw)
    }

    private final class NoClients: GesNetworkAcceptor {
        func accept(now: Int64) throws -> GesNetworkPair.Link? { nil }

        func close() {}
    }
}
