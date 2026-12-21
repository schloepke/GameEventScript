// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime
import NIOCore
import NIOPosix
import XCTest

@testable import GameEventScriptNetworkSockets

final class SocketAddressTests: XCTestCase {
    private static let source = """
        wire schema :State as { v: :Number integer between 0 and 255 }
        network :Game as { server publishes :State reliable }
        """

    private static let limit: Int64 = 10_000_000

    private static var now: Int64 { Int64(NIODeadline.now().uptimeNanoseconds / 1000) }

    private static func game() throws -> GesBoundNetwork { try GesSchemaSet(parsing: source).network("Game").bind() }

    private static func options(_ transport: GesNetworkTransport) -> GesNetworkOptions {
        var options = GesNetworkOptions()
        options.transport = transport
        options.clientSecurity = .unencrypted
        options.serverSecurity = .unencrypted
        return options
    }

    private static func webSocketListener(_ trustedProxies: [String]?) async throws -> GesNetworkSocketListener {
        try await .listenWebSocket(host: "127.0.0.1", port: 0, path: "/game", network: game(), options: options(.message), trustedProxies: trustedProxies)
    }

    private static func acceptOne(_ listener: GesNetworkSocketListener) throws -> GesNetworkSocketSession {
        let deadline = now + limit
        while now < deadline {
            if let session = try listener.accept(now: now) { return session }
            sched_yield()
        }
        throw GesNetworkSocketError("No client was accepted in time.")
    }

    // A TCP socket without a session, for requests a session never sends.
    private struct Raw {
        let channel: Channel
        let inbox: GesNetworkSocketInbox

        // Sends an upgrade request with the header lines and returns the status code of the answer; the socket stays open.
        func upgrade(_ headers: String = "", path: String = "/game") async throws -> String {
            let head =
                "GET \(path) HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                + "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\n\(headers)\r\n"
            var buffer = channel.allocator.buffer(capacity: head.utf8.count)
            buffer.writeString(head)
            try await channel.writeAndFlush(buffer).get()
            var answer: [UInt8] = []
            var chunks: [ByteBuffer] = []
            let deadline = SocketAddressTests.now + SocketAddressTests.limit
            while answer.count < 12 && SocketAddressTests.now < deadline {
                _ = inbox.take(into: &chunks)
                for chunk in chunks { answer += chunk.readableBytesView }
                chunks.removeAll()
                if answer.count < 12 { sched_yield() }
            }
            return String(decoding: answer.prefix(12).dropFirst(9), as: UTF8.self)
        }
    }

    private static func connect(_ listener: GesNetworkSocketListener) async throws -> Raw {
        let inbox = GesNetworkSocketInbox()
        let channel = try await ClientBootstrap(group: MultiThreadedEventLoopGroup.singleton)
            .channelInitializer { channel in
                channel.eventLoop.makeCompletedFuture { try channel.pipeline.syncOperations.addHandler(InboxHandler(inbox: inbox)) }
            }
            .connect(host: "127.0.0.1", port: listener.localEndPoint.port!).get()
        return Raw(channel: channel, inbox: inbox)
    }

    private func address(_ text: String) throws -> GesNetworkAddress { try XCTUnwrap(GesNetworkAddress(text), text) }

    func testATcpSessionHasTheAddressOfItsClient() async throws {
        let listener = try await GesNetworkSocketListener.listenTcp(host: "127.0.0.1", port: 0, network: Self.game(), options: Self.options(.stream))
        defer { listener.close() }
        let client = try await Self.connect(listener)
        let session = try Self.acceptOne(listener)
        XCTAssertEqual(session.remoteAddress?.description, "127.0.0.1:\(client.channel.localAddress!.port!)")
        session.close()
        let connection = try GesNetworkConnection.makeClient(network: Self.game(), token: [], now: 0, options: Self.options(.stream))
        let connected = try await GesNetworkSocketSession.connectTcp(host: "127.0.0.1", port: listener.localEndPoint.port!, connection: connection)
        XCTAssertNil(connected.remoteAddress)
        connected.close()
        try? await client.channel.close()
    }

    func testATrustedProxyNamesItsClient() throws {
        let cases = [
            ("", "198.51.100.1"),
            ("X-Forwarded-For: 203.0.113.7", "203.0.113.7"),
            ("x-forwarded-for:\t203.0.113.7:4711 ", "203.0.113.7:4711"),
            ("X-Forwarded-For: \"203.0.113.7\"", "198.51.100.1"),
            ("X-Forwarded-For: 2001:db8::7", "2001:db8::7"),
            ("X-Forwarded-For: [2001:db8::7]", "2001:db8::7"),
            ("X-Forwarded-For: [2001:db8::7]:4711", "[2001:db8::7]:4711"),
            ("X-Forwarded-For: ::ffff:203.0.113.7", "203.0.113.7"),
            // A client's own entries lie left of the one its proxy appended.
            ("X-Forwarded-For: 192.0.2.66, 203.0.113.7", "203.0.113.7"),
            ("X-Forwarded-For: 198.51.100.2, 203.0.113.7", "203.0.113.7"),
            ("X-Forwarded-For: 192.0.2.66\r\nX-Forwarded-For: 203.0.113.7", "203.0.113.7"),
            // Several trusted proxies, also in several lines.
            ("X-Forwarded-For: 192.0.2.66, 203.0.113.7, 198.51.100.2", "203.0.113.7"),
            ("X-Forwarded-For: 192.0.2.66, 203.0.113.7\r\nOther: 1.2.3.4\r\nX-Forwarded-For: 198.51.100.2 , 2001:db8:f::5", "203.0.113.7"),
            ("X-Forwarded-For: 198.51.100.3, 198.51.100.2", "198.51.100.3"),
            // Reading stops at an entry that is no address; the last address reached counts.
            ("X-Forwarded-For: 203.0.113.7, unknown", "198.51.100.1"),
            ("X-Forwarded-For: 203.0.113.7, ", "198.51.100.1"),
            ("X-Forwarded-For:", "198.51.100.1"),
            ("X-Forwarded-For: 203.0.113.7, _hidden, 198.51.100.2", "198.51.100.2"),
            ("X-Forwarded-For: 203.0.113.7 198.51.100.2", "198.51.100.1"),
            // Other names are other headers.
            ("X-Forwarded-For : 203.0.113.7", "198.51.100.1"),
            ("X-Forwarded-Host: 203.0.113.7\r\nForwarded: for=203.0.113.7\r\nX-Real-IP: 203.0.113.7", "198.51.100.1"),
        ]
        let proxies = try GesNetworkSocketProxies(["198.51.100.0/24", "2001:db8:f::/48"])
        // The header of any other peer changes nothing, also with a trusted address in it.
        let peer = try address("192.0.2.1:99")
        for (headers, expected) in cases {
            let request = "GET /game HTTP/1.1\r\nHost: x\r\n\(headers)\r\n\r\n"
            XCTAssertEqual(proxies.client(try address("198.51.100.1"), request).description, expected, headers)
            XCTAssertEqual(proxies.client(peer, request), peer, headers)
            XCTAssertEqual(try GesNetworkSocketProxies(nil).client(peer, request), peer, headers)
        }
    }

    func testATrustedProxyIsAnAddressOrNetwork() async throws {
        let texts = [
            "",
            "10.0.0.0/",
            "10.0.0.0/08",
            "10.0.0.0/33",
            "10.0.0.0/-1",
            "10.0.0.0/+8",
            "10.0.0.0/8/8",
            "10.0.0.1/8",
            "10.0.0.0:80",
            "10.0.0.0:0",
            "10.0.0.0/8 ",
            "[2001:db8::1]",
            "2001:db8::/129",
            "2001:db8::1/64",
            "::ffff:10.0.0.0/104",
            "proxy.example",
        ]
        for text in texts {
            do {
                try await Self.webSocketListener([text]).close()
                XCTFail("No error was thrown for '\(text)'.")
            } catch GesApiError.invalidArgument {
            }
        }
    }

    func testTrustedNetworksHoldTheirAddresses() throws {
        let proxies = try GesNetworkSocketProxies(["10.0.0.5", "::ffff:10.0.0.6", "172.16.0.0/12", "2001:db8::/32", "::1"])
        for text in ["10.0.0.5", "10.0.0.5:80", "10.0.0.6", "172.31.255.255", "::ffff:172.16.0.1", "2001:db8:ffff::1", "::1"] {
            XCTAssertTrue(proxies.trusts(try address(text)), text)
        }
        for text in ["10.0.0.7", "172.32.0.0", "2001:db9::", "::2", "0.0.0.1"] { XCTAssertFalse(proxies.trusts(try address(text)), text) }
        XCTAssertFalse(try GesNetworkSocketProxies([]).trusts(address("127.0.0.1")))
    }

    func testAWebSocketListenerReadsTheHeaderOfATrustedPeerOnly() async throws {
        let trusting = try await Self.webSocketListener(["127.0.0.0/8"])
        let forwarded = try await Self.connect(trusting)
        let status = try await forwarded.upgrade("X-Forwarded-For: 192.0.2.66, 203.0.113.7\r\n")
        XCTAssertEqual(status, "101")
        let session = try Self.acceptOne(trusting)
        XCTAssertEqual(session.remoteAddress?.description, "203.0.113.7")
        session.close()
        trusting.close()
        for proxies in [nil, [], ["203.0.113.7"]] as [[String]?] {
            let listener = try await Self.webSocketListener(proxies)
            let client = try await Self.connect(listener)
            let status = try await client.upgrade("X-Forwarded-For: 203.0.113.7\r\n")
            XCTAssertEqual(status, "101")
            let session = try Self.acceptOne(listener)
            XCTAssertEqual(session.remoteAddress?.description, "127.0.0.1:\(client.channel.localAddress!.port!)")
            session.close()
            listener.close()
        }
    }

    func testClientsOfATrustedProxyCountForTheirOwnAddress() async throws {
        let listener = try await Self.webSocketListener(["127.0.0.1"])
        defer { listener.close() }
        var clients: [Raw] = []

        func expect(_ status: String, _ address: String, path: String = "/game") async throws {
            let client = try await Self.connect(listener)
            clients.append(client)
            let answer = try await client.upgrade("X-Forwarded-For: \(address)\r\n", path: path)
            XCTAssertEqual(answer, status, address)
        }

        // More sockets than one address may hold wait in their upgrade without a request.
        for _ in 0..<9 { clients.append(try await Self.connect(listener)) }
        for _ in 0..<3 {
            // Refused upgrades hold no place, whatever their count.
            for _ in 0..<9 { try await expect("404", "203.0.113.7", path: "/other") }
            for index in 1...8 { try await expect("101", "203.0.113.7:\(index)") }
            try await expect("429", "203.0.113.7")
            try await expect("429", "203.0.113.7:99")
            try await expect("101", "203.0.113.8")
            // Taking the clients gives the places back.
            for _ in 0..<9 { try Self.acceptOne(listener).close() }
        }
        // The silent sockets were kept: they still get an answer.
        for index in 0..<9 {
            let answer = try await clients[index].upgrade("X-Forwarded-For: 203.0.113.9\r\n")
            XCTAssertEqual(answer, index < 8 ? "101" : "429")
        }
        for client in clients { try? await client.channel.close() }
    }

    // Closes the transport of refused addresses before the server end sees it, the recipe of docs/guide/Network.md.
    private final class Refusing: GesNetworkAcceptor {
        private let inner: GesNetworkSocketListener
        var refuses: (GesNetworkAddress) -> Bool
        var refused = 0

        init(_ inner: GesNetworkSocketListener, refuses: @escaping (GesNetworkAddress) -> Bool) {
            self.inner = inner
            self.refuses = refuses
        }

        func accept(now: Int64) throws -> GesNetworkSocketSession? {
            while let link = try inner.accept(now: now) {
                guard let address = link.remoteAddress, refuses(address) else { return link }
                link.close()
                refused += 1
            }
            return nil
        }

        func close() { inner.close() }
    }

    private final class Recorder {
        var events: [String] = []
        weak var end: GesNetworkServerEnd?

        func handle(_ event: GesNetworkEndEvent) throws {
            if event.kind == .received { return }
            let address = event.remoteAddress?.withoutPort.description ?? "none"
            guard let end else { return events.append("\(event.kind) \(address)") }
            let known = try end.remoteAddress(client: event.client)
            events.append("\(event.kind) \(address) \(known?.withoutPort.description ?? "none")")
        }
    }

    private static func run(
        _ client: GesNetworkClientEnd,
        _ clientEvents: Recorder,
        _ server: GesNetworkServerEnd,
        _ serverEvents: Recorder,
        until done: () -> Bool
    ) throws {
        let deadline = now + limit
        while now < deadline {
            try client.poll(clientEvents.handle)
            try server.poll(serverEvents.handle)
            if done() { return }
            sched_yield()
        }
        XCTFail("Not done in time: client \(clientEvents.events); server \(serverEvents.events).")
    }

    private static func transport(_ transport: GesNetworkTransport) async throws -> (GesNetworkSocketListener, GesNetworkSocketConnector) {
        let listener: GesNetworkSocketListener
        switch transport {
        case .stream: listener = try await .listenTcp(host: "127.0.0.1", port: 0, network: game(), options: options(transport))
        case .message: listener = try await webSocketListener(nil)
        case .datagram: listener = try await .listenUdp(host: "127.0.0.1", port: 0, network: game(), options: options(transport))
        }
        let port = listener.localEndPoint.port!
        switch transport {
        case .stream: return (listener, try .tcp(host: "127.0.0.1", port: port))
        case .message: return (listener, try .webSocket("ws://127.0.0.1:\(port)/game"))
        case .datagram: return (listener, try .udp(host: "127.0.0.1", port: port))
        }
    }

    func testAServerEndKnowsTheAddressOfASocketClient() async throws {
        for transport in [GesNetworkTransport.stream, .message, .datagram] {
            let (listener, connector) = try await Self.transport(transport)
            let clock = GesSystemClock()
            let server = try GesNetworkServerEnd(network: Self.game(), acceptor: listener, clock: clock)
            let client = try GesNetworkClientEnd(network: Self.game(), connector: connector, options: Self.options(transport), token: [], clock: clock)
            let clientEvents = Recorder()
            let serverEvents = Recorder()
            serverEvents.end = server
            try Self.run(client, clientEvents, server, serverEvents) { serverEvents.events.count == 2 && clientEvents.events.count == 1 }
            XCTAssertNotEqual(try server.remoteAddress(client: 0)?.port, 0)
            client.close("bye")
            try Self.run(client, clientEvents, server, serverEvents) { server.clientCount == 0 }
            XCTAssertEqual(serverEvents.events, ["connecting 127.0.0.1 127.0.0.1", "clientConnected 127.0.0.1 127.0.0.1", "clientDisconnected none 127.0.0.1"])
            XCTAssertEqual(clientEvents.events, ["connected none", "disconnected none"])
            client.release()
            server.release()
        }
    }

    func testAWrappedAcceptorRefusesAnAddressBeforeTheHandshake() async throws {
        let blocked = try address("127.0.0.0")
        for transport in [GesNetworkTransport.stream, .message] {
            let (listener, connector) = try await Self.transport(transport)
            let clock = GesSystemClock()
            let acceptor = Refusing(listener) { (try? $0.isIn(blocked, length: 8)) == true }
            let server = try GesNetworkServerEnd(network: Self.game(), acceptor: acceptor, clock: clock)
            let serverEvents = Recorder()
            serverEvents.end = server
            let client = try GesNetworkClientEnd(network: Self.game(), connector: connector, options: Self.options(transport), token: [], clock: clock)
            let clientEvents = Recorder()
            try Self.run(client, clientEvents, server, serverEvents) { clientEvents.events.count == 1 }
            XCTAssertEqual(clientEvents.events, ["disconnected none"])
            client.release()
            XCTAssertEqual(acceptor.refused, 1)
            XCTAssertEqual(serverEvents.events, [])
            XCTAssertEqual(server.clientCount, 0)

            acceptor.refuses = { _ in false }
            let allowed = try GesNetworkClientEnd(network: Self.game(), connector: connector, options: Self.options(transport), token: [], clock: clock)
            try Self.run(allowed, Recorder(), server, serverEvents) { serverEvents.events.count == 2 }
            allowed.release()
            server.release()
        }
    }

    func testClientsThatResetAtOnceDoNotStopTheListener() async throws {
        for transport in [GesNetworkTransport.stream, .message] {
            let (listener, connector) = try await Self.transport(transport)
            let clock = GesSystemClock()
            let server = try GesNetworkServerEnd(network: Self.game(), acceptor: listener, clock: clock)
            let events = Recorder()
            for _ in 0..<200 {
                try server.poll(events.handle)
                // A full backlog may refuse the connection itself; the listener has to go on all the same.
                guard
                    let reset = try? await ClientBootstrap(group: MultiThreadedEventLoopGroup.singleton)
                        .connect(host: "127.0.0.1", port: listener.localEndPoint.port!).get()
                else { continue }
                try? await (reset as? SocketOptionProvider)?.setSoLinger(linger(l_onoff: 1, l_linger: 0)).get()
                try? await reset.close().get()
            }

            // Lets the listener meet every reset client before the next one comes.
            let settled = Self.now + 300_000
            while Self.now < settled {
                try server.poll(events.handle)
                usleep(1000)
            }

            let client = try GesNetworkClientEnd(network: Self.game(), connector: connector, options: Self.options(transport), token: [], clock: clock)
            let clientEvents = Recorder()
            try Self.run(client, clientEvents, server, Recorder()) { clientEvents.events.contains { $0.hasPrefix("connected") } }
            client.release()
            server.release()
        }
    }

    private final class ManualClock: GesClock {
        var elapsedMicroseconds: Int64 = 0
    }

    // Hands an end to a child task; the test touches it only there until the task ends.
    private struct Unchecked<Value>: @unchecked Sendable {
        let value: Value
    }

    // Waits on the listener and returns whether the wait ended before the limit.
    private static func waits(_ server: GesNetworkServerEnd, on listener: GesNetworkSocketListener) async -> Bool {
        let ends = Unchecked(value: (server, listener))
        return await withTaskGroup(of: Bool.self) { group in
            group.addTask {
                await ends.value.0.wait(on: ends.value.1)
                return true
            }
            group.addTask {
                try? await Task.sleep(nanoseconds: UInt64(limit) * 1000)
                return false
            }
            let ended = await group.next() ?? false
            group.cancelAll()
            return ended
        }
    }

    func testAServerEndWithAWrappedAcceptorWaitsOnItsListener() async throws {
        let listener = try await Self.webSocketListener(["127.0.0.1"])
        let blocked = try address("203.0.113.0")
        let acceptor = Refusing(listener) { (try? $0.isIn(blocked, length: 24)) == true }
        // The server's time stands still, so before the last step only its sockets can end a wait.
        let clock = ManualClock()
        let server = try GesNetworkServerEnd(network: Self.game(), acceptor: acceptor, clock: clock)
        defer { server.release() }
        do {
            try await server.wait()
            XCTFail("The acceptor is no socket listener.")
        } catch GesApiError.invalidArgument {}
        let serverEvents = Recorder()

        func waitUntil(_ done: () -> Bool) async throws {
            while !done() {
                guard await Self.waits(server, on: listener) else { return XCTFail("The wait did not end: \(serverEvents.events).") }
                try server.poll(serverEvents.handle)
            }
        }

        // A client of the refused address wakes the end, which never sees it.
        let refused = try await Self.connect(listener)
        let status = try await refused.upgrade("X-Forwarded-For: 203.0.113.7\r\n")
        XCTAssertEqual(status, "101")
        try await waitUntil { acceptor.refused == 1 }
        XCTAssertEqual(serverEvents.events, [])

        // The bytes of an accepted client wake it.
        let connector = try GesNetworkSocketConnector.webSocket("ws://127.0.0.1:\(listener.localEndPoint.port!)/game")
        let client = try GesNetworkClientEnd(network: Self.game(), connector: connector, options: Self.options(.message), token: [], clock: GesSystemClock())
        defer { client.release() }
        let clientEvents = Recorder()
        try Self.run(client, clientEvents, server, serverEvents) { serverEvents.events.count == 2 && clientEvents.events.count == 1 }
        client.close("bye")
        try client.poll(clientEvents.handle)
        try await waitUntil { server.clientCount == 0 }

        // Without further bytes the deadline ends it. A signal left over can end the first wait only.
        let second = try GesNetworkClientEnd(network: Self.game(), connector: connector, options: Self.options(.message), token: [], clock: GesSystemClock())
        defer { second.release() }
        let secondEvents = Recorder()
        try Self.run(second, secondEvents, server, serverEvents) { server.clientCount == 1 && secondEvents.events.count == 1 }
        XCTAssertNotEqual(server.nextDeadline, .max)
        clock.elapsedMicroseconds = server.nextDeadline - 20_000
        for _ in 0..<2 {
            let ended = await Self.waits(server, on: listener)
            XCTAssertTrue(ended)
        }
        try? await refused.channel.close()
    }
}

// Moves the bytes of a raw socket into an inbox.
private final class InboxHandler: ChannelInboundHandler {
    typealias InboundIn = ByteBuffer

    private let inbox: GesNetworkSocketInbox

    init(inbox: GesNetworkSocketInbox) { self.inbox = inbox }

    func channelRead(context: ChannelHandlerContext, data: NIOAny) { inbox.push(Self.unwrapInboundIn(data)) }
}
