// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

// The decoding poll of a server end (specs/Network.md#decoded-messages) where the corpus has only one client: several
// clients in one poll, the same events as poll, errors of the handler and arbitrary bytes. Mirrors the C# tests
// (GesNetworkValueTests).
final class NetworkValueTests: XCTestCase {
    private static let source = """
        tags :Mark as (#a, #b, #c)
        handle @Unit with id :Text max 8
        handle @Seat with id :Number integer between 0 and 99
        wire schema :Part as { v: :Number integer between 0 and 9, w: :Number computed by v * 1000000 }
        wire schema :Rich as {
          mark: :Mark optional
          free: :Tag max 4
          flags: :Flags(#x, #y)
          text: :Text max 8 optional
          bytes: :Bytes max 4
          dice: :Dice max 3 optional
          number: :Number
          count: :Number integer
          share: :Percentage between 0% and 100% step 1% optional
          unit: @Unit optional
          seats: :Map(@Seat → :Number integer between 0 and 9) max 3
          choice: :Number integer between 0 and 9 | :Part | :Text max 4
          parts: :List(:Part) max 3
          area: :Box(m) { x between 0m and 9m step 1m, y between 0m and 9m step 1m } optional
          outline: :Poly(m) max 4 { x between 0m and 9m step 1m, y between 0m and 9m step 1m } optional
          circle: :Disc(m) optional
        }
        wire schema :Level as { data: :Bytes max 5000 }
        message Move(x: :Number integer between 0 and 9, part: :Part optional)
        wire messages Commands as (Move)
        wire messages Squads(squad: :Number integer between 0 and 9) as (Move)

        network :Game as {
          client sends Commands reliable
          client sends Squads reliable
          client sends :Rich reliable
          client publishes :Part latest
          client sends :Level bulk
        }
        """

    private static let network = try! GesSchemaSet(parsing: source).network("Game").bind()

    private struct HandlerError: Error {}

    private final class Recorder {
        var events: [String] = []
        var values: [String] = []
        var fails = false

        func handle(_ event: GesNetworkEndEvent) throws {
            events.append("\(event.kind) \(event.client) \(event.route) \([UInt8](event.payload)) \(event.detail) \(event.tickNumber) \(event.bytes)")
            if fails { throw HandlerError() }
        }

        func handle(_ event: GesNetworkEndEvent, _ value: GesValue) throws {
            if event.kind == .message { values.append("\(event.client) \(try value.json())") } else { XCTAssertEqual(value, .nothing) }
            try handle(event)
        }

        // The kind and client of each event.
        var kinds: [String] { events.map { $0.split(separator: " ").prefix(2).joined(separator: " ") } }
    }

    private func encode(_ route: Int, _ value: GesValue) throws -> [UInt8] { try GesSchemaValues.encode(Self.network.roots[route], value) }

    private func move(_ x: Int64, part: GesValue = .nothing) throws -> GesValue {
        .message(try GameEventScriptMessage(name: "Move", arguments: [GesMessageArgument(name: "x", value: .integer(x)), GesMessageArgument(name: "part", value: part)]))
    }

    private func part(_ v: Int64) -> GesValue { .record(typeName: "Part", [(key: "v", value: .integer(v))]) }

    func testReportsTheEventsOfPollInTheirOrder() throws {
        let plain = try run(values: false)
        let decoded = try run(values: true)
        XCTAssertEqual(plain.events, decoded.events)
        XCTAssertEqual(plain.values, [])
        XCTAssertEqual(decoded.values.count, 5)
    }

    private func run(values: Bool) throws -> Recorder {
        let pair = try GesNetworkPair.synchronous(network: Self.network, token: Array("t".utf8))
        defer { pair.release() }
        let recorder = Recorder()

        func poll() throws {
            if values { try pair.server.pollValues { try recorder.handle($0, $1) } } else { try pair.server.poll { try recorder.handle($0) } }
        }

        try poll()
        let client = pair.client
        _ = client.send(route: 0, payload: try encode(0, try move(3, part: part(2))))
        try client.beginTick()
        _ = client.publish(route: 3, payload: try encode(3, part(4)))
        _ = try client.endTick()
        let squads = try GameEventScriptMessage(
            name: "Squads",
            arguments: [GesMessageArgument(name: "squad", value: .integer(7)), GesMessageArgument(name: "message", value: try move(1))]
        )
        _ = client.send(route: 1, payload: try encode(1, .message(squads)))
        _ = client.send(route: 4, payload: [UInt8](repeating: 0, count: 2002))
        try poll()
        _ = client.send(route: 0, payload: try encode(0, try move(4)))
        try poll()
        client.close("done")
        try poll()
        return recorder
    }

    func testUndecodableBytesEndOnlyTheirClient() throws {
        // Route 1's squad and route 0's part hold values of 0 to 9 in 4 bits; a schema root is named with its colon.
        for (route, name) in [(0, "undecodable Commands"), (1, "undecodable Squads"), (2, "undecodable :Rich"), (3, "undecodable :Part")] {
            let acceptor = Acceptor()
            let end = try GesNetworkServerEnd(network: Self.network, acceptor: acceptor, clock: GesVirtualClock())
            defer { end.release() }
            let clients = try (0..<3).map { _ in try acceptor.connect() }
            let recorder = Recorder()
            for _ in 0..<3 { try end.pollValues { try recorder.handle($0, $1) } }
            recorder.events.removeAll()

            let payload = try encode(0, try move(3))
            XCTAssertEqual(clients[0].send(route: 0, payload: payload), .queued)
            if route == 3 {
                XCTAssertEqual(clients[1].publish(route: route, payload: [0xFF]), .queued)
            } else {
                // The message after the undecodable one is skipped with the closed client.
                XCTAssertEqual(clients[1].send(route: route, payload: [0xFF]), .queued)
                XCTAssertEqual(clients[1].send(route: 0, payload: payload), .queued)
            }
            XCTAssertEqual(clients[2].send(route: 0, payload: payload), .queued)
            try end.pollValues { try recorder.handle($0, $1) }

            XCTAssertEqual(recorder.kinds, ["message 0", "clientDisconnected 1", "message 2", "received -1"], name)
            XCTAssertEqual(recorder.values.count, 2, name)
            XCTAssertTrue(recorder.events[1].contains(" \(name) "), name)
            XCTAssertEqual(end.clientCount, 2)
            _ = clients[0].send(route: 0, payload: payload)
            try end.pollValues { try recorder.handle($0, $1) }
            XCTAssertEqual(recorder.values.count, 3, name)
            XCTAssertEqual(clients[1].state, .closed)
            var closed = clients[1].nextEvent()
            while closed.kind != .closed && closed.kind != .none { closed = clients[1].nextEvent() }
            XCTAssertEqual(closed.code, GesNetworkCodes.closed)
            XCTAssertEqual(closed.detail, name)
            XCTAssertTrue(closed.byPeer)
        }
    }

    func testAnErrorOfTheHandlerLeavesThePoll() throws {
        let pair = try GesNetworkPair.synchronous(network: Self.network, token: Array("t".utf8))
        defer { pair.release() }
        let recorder = Recorder()
        try pair.server.pollValues { try recorder.handle($0, $1) }
        _ = pair.client.send(route: 0, payload: try encode(0, try move(3)))
        recorder.fails = true
        XCTAssertThrowsError(try pair.server.pollValues { try recorder.handle($0, $1) }) { XCTAssertTrue($0 is HandlerError) }
        recorder.fails = false
        // The end goes on, and the event that threw is not reported again.
        _ = pair.client.send(route: 0, payload: try encode(0, try move(4)))
        try pair.server.pollValues { try recorder.handle($0, $1) }
        XCTAssertEqual(recorder.values.count, 2)
    }

    func testArbitraryBytesReachTheHandlerOrEndTheClient() throws {
        var random = Random(state: 17)
        var (decoded, refused) = (0, 0)
        for sample in 0..<20000 {
            let route = sample % 4
            let bytes = (0..<random.next(48)).map { _ in random.next(3) == 0 ? UInt8(random.next(256)) : 0 }
            var valid = false
            do {
                _ = try GesSchemaValues.decode(Self.network.roots[route], bytes)
                valid = true
                decoded += 1
            } catch {
                XCTAssertTrue(error is GesWireError, "\(error)")
                refused += 1
            }
            // The ends see a part of the samples, each in a session of its own.
            if bytes.isEmpty || sample % 50 > 3 { continue }
            let pair = try GesNetworkPair.synchronous(network: Self.network, token: Array("t".utf8))
            defer { pair.release() }
            let recorder = Recorder()
            // Bytes after the record are no error, but more than the largest record is never sent.
            let status = route == 3 ? pair.client.publish(route: route, payload: bytes) : pair.client.send(route: route, payload: bytes)
            if status != .queued { continue }
            try pair.server.pollValues { try recorder.handle($0, $1) }
            XCTAssertEqual(recorder.values.count, valid ? 1 : 0)
            XCTAssertEqual(pair.server.clientCount, valid ? 1 : 0)
        }
        XCTAssertGreaterThan(decoded, 1000)
        XCTAssertGreaterThan(refused, 1000)
    }

    // A fixed sequence of draws (SplitMix64).
    private struct Random {
        var state: UInt64

        mutating func next(_ bound: UInt64) -> Int {
            state &+= 0x9E37_79B9_7F4A_7C15
            var value = state
            value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
            value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
            return Int((value ^ (value >> 31)) % bound)
        }
    }

    // Accepts in-process clients whose packets move when the end polls.
    private final class Acceptor: GesNetworkAcceptor {
        private var waiting: [Link] = []

        func connect() throws -> GesNetworkConnection {
            let client = try GesNetworkConnection.makeClient(network: NetworkValueTests.network, token: Array("t".utf8), now: 0, options: .inProcess())
            waiting.append(try Link(client))
            return client
        }

        func accept(now: Int64) throws -> Link? { waiting.isEmpty ? nil : waiting.removeFirst() }

        func close() {}
    }

    private final class Link: GesNetworkLink {
        let connection: GesNetworkConnection
        private let client: GesNetworkConnection

        init(_ client: GesNetworkConnection) throws {
            self.client = client
            connection = try GesNetworkConnection.makeServer(network: NetworkValueTests.network, now: 0, options: .inProcess())
        }

        func receive(now: Int64) throws { try Self.move(client, connection, now) }

        func transmit() throws { try Self.move(connection, client, 0) }

        func close() {}

        private static func move(_ from: GesNetworkConnection, _ to: GesNetworkConnection, _ now: Int64) throws {
            var buffer = [UInt8](repeating: 0, count: 65536)
            while true {
                let count = try buffer.withUnsafeMutableBytes { try from.transmit(into: $0) }
                if count == 0 { return }
                try to.receive(Array(buffer[..<count]), now: now)
            }
        }
    }
}
