// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

final class NetworkAddressTests: XCTestCase {
    private func address(_ text: String) throws -> GesNetworkAddress { try XCTUnwrap(GesNetworkAddress(text), text) }

    func testTextIsReadAndWritten() throws {
        let texts = [
            ("203.0.113.7", "203.0.113.7"),
            ("203.0.113.7:4711", "203.0.113.7:4711"),
            ("0.0.0.0", "0.0.0.0"),
            ("255.255.255.255:65535", "255.255.255.255:65535"),
            ("203.0.113.7:0", "203.0.113.7"),
            ("::", "::"),
            ("::1", "::1"),
            ("1::", "1::"),
            ("[::1]", "::1"),
            ("[2001:DB8::1]:4711", "[2001:db8::1]:4711"),
            ("2001:0db8:0000:0000:0000:0000:0000:0001", "2001:db8::1"),
            ("2001:db8:0:1:1:1:1:1", "2001:db8:0:1:1:1:1:1"),
            ("2001:db8::1:1:1:1:1", "2001:db8:0:1:1:1:1:1"),
            ("2001:0:0:1:0:0:0:1", "2001:0:0:1::1"),
            ("2001:db8:0:0:1:0:0:1", "2001:db8::1:0:0:1"),
            ("1:2:3:4:5:6:0:0", "1:2:3:4:5:6::"),
            ("1:2:3:4:5:6:7:8", "1:2:3:4:5:6:7:8"),
            ("::ffff:203.0.113.7", "203.0.113.7"),
            ("::FFFF:cb00:7107", "203.0.113.7"),
            ("[::ffff:203.0.113.7]:80", "203.0.113.7:80"),
            ("64:ff9b::192.0.2.33", "64:ff9b::c000:221"),
            ("1:2:3:4:5:6:1.2.3.4", "1:2:3:4:5:6:102:304"),
        ]
        for (text, canonical) in texts {
            let value = try address(text)
            XCTAssertEqual(value.description, canonical)
            XCTAssertEqual(value, try address(canonical))
            XCTAssertEqual(value, try GesNetworkAddress(bytes: value.bytes, port: value.port))
        }
    }

    func testOtherTextIsNoAddress() {
        let texts = [
            "",
            " 203.0.113.7",
            "203.0.113.7 ",
            "203.0.113",
            "203.0.113.7.1",
            "203.0.113.07",
            "203.0.113.256",
            "203.0.113.",
            "203.0.113.+7",
            "203.0.113.7:",
            "203.0.113.7:080",
            "203.0.113.7:65536",
            "203.0.113.7:-1",
            "[203.0.113.7]",
            "203.0.113.0/24",
            "0x7f.0.0.1",
            "٢٠٣.0.113.7",
            ":",
            ":::",
            ":1",
            ":1:2:3:4:5:6:7",
            "1:2:3:4:5:6:7:",
            "1:2:3:4:5:6:7",
            "1:2:3:4:5:6:7:8:9",
            "1:2:3:4::5:6:7:8",
            "1::2::3",
            "12345::",
            "g::",
            "fe80::1%en0",
            "1:2:3:4:5:6:7:1.2.3.4",
            "1.2.3.4::",
            "::1.2.3",
            "[::1",
            "::1]",
            "[::1]80",
            "[::1]:",
            "[ ::1]",
            "localhost",
            "unknown",
        ]
        for text in texts { XCTAssertNil(GesNetworkAddress(text), text) }
    }

    func testAddressesCompareByValue() throws {
        let value = try GesNetworkAddress(bytes: [203, 0, 113, 7], port: 4711)
        XCTAssertTrue(value.isIPv4)
        XCTAssertEqual(value.port, 4711)
        XCTAssertEqual(value.bytes, [203, 0, 113, 7])
        XCTAssertEqual(value.hashValue, try address("[::ffff:203.0.113.7]:4711").hashValue)
        XCTAssertEqual(value, try address("203.0.113.7:4711"))
        XCTAssertNotEqual(value, value.withoutPort)
        XCTAssertEqual(value.withoutPort, try address("203.0.113.7"))
        XCTAssertNotEqual(try address("0.0.0.1"), try address("::1"))
        XCTAssertFalse(try address("::1").isIPv4)
        XCTAssertEqual(try address("::1").bytes.count, 16)
        XCTAssertThrowsError(try GesNetworkAddress(bytes: [1, 2, 3]))
        XCTAssertThrowsError(try GesNetworkAddress(bytes: [1, 2, 3, 4], port: 65536))
        XCTAssertThrowsError(try GesNetworkAddress(bytes: [1, 2, 3, 4], port: -1))
    }

    func testANetworkKeepsTheFirstBits() throws {
        let networks = [
            ("203.0.113.7:4711", 0, "0.0.0.0"),
            ("203.0.113.7:4711", 8, "203.0.0.0"),
            ("203.0.113.7:4711", 30, "203.0.113.4"),
            ("203.0.113.7:4711", 32, "203.0.113.7"),
            ("[2001:db8:1:2:3:4:5:6]:80", 0, "::"),
            ("[2001:db8:1:2:3:4:5:6]:80", 1, "::"),
            ("[2001:db8:1:2:3:4:5:6]:80", 48, "2001:db8:1::"),
            ("[2001:db8:1:2:3:4:5:6]:80", 64, "2001:db8:1:2::"),
            ("[2001:db8:1:2:3:4:5:6]:80", 65, "2001:db8:1:2::"),
            ("[2001:db8:1:2:3:4:5:6]:80", 127, "2001:db8:1:2:3:4:5:6"),
            ("[2001:db8:1:2:3:4:5:6]:80", 128, "2001:db8:1:2:3:4:5:6"),
        ]
        for (text, length, network) in networks {
            let value = try address(text)
            XCTAssertEqual(try value.prefix(length).description, network, "\(text) \(length)")
            XCTAssertTrue(try value.isIn(address(network), length: length))
            XCTAssertTrue(try value.isIn(value, length: length))
        }
    }

    func testAddressesOutsideANetworkAreNotInIt() throws {
        let value = try address("10.1.2.3")
        XCTAssertFalse(try value.isIn(address("10.1.2.2"), length: 32))
        XCTAssertFalse(try value.isIn(address("11.0.0.0"), length: 8))
        XCTAssertFalse(try value.isIn(address("::"), length: 0))
        XCTAssertFalse(try address("::1").isIn(address("0.0.0.0"), length: 0))
        XCTAssertFalse(try address("2001:db8::1").isIn(address("2001:db8::"), length: 128))
        for length in [-1, 33] {
            XCTAssertThrowsError(try value.prefix(length))
            XCTAssertThrowsError(try value.isIn(value, length: length))
        }
        XCTAssertThrowsError(try address("::1").prefix(129))
        XCTAssertThrowsError(try address("::1").isIn(value, length: 33))
    }

    private static let source = """
        wire schema :State as { v: :Number integer between 0 and 255 }
        network :Game as { server publishes :State reliable }
        """

    private func network() throws -> GesBoundNetwork { try GesSchemaSet(parsing: Self.source).network("Game").bind() }

    // Gives the links of another acceptor an address each.
    private final class Addressed: GesNetworkAcceptor {
        private let inner: any GesNetworkAcceptor
        private var addresses: [GesNetworkAddress]

        init(_ inner: any GesNetworkAcceptor, _ addresses: [GesNetworkAddress]) {
            self.inner = inner
            self.addresses = addresses
        }

        func accept(now: Int64) throws -> Link? {
            guard let link = try inner.accept(now: now) else { return nil }
            return Link(link, addresses.removeFirst())
        }

        func close() { inner.close() }

        final class Link: GesNetworkLink {
            private let inner: any GesNetworkLink
            let remoteAddress: GesNetworkAddress?

            init(_ inner: any GesNetworkLink, _ address: GesNetworkAddress) {
                self.inner = inner
                remoteAddress = address
            }

            var connection: GesNetworkConnection { inner.connection }

            func receive(now: Int64) throws { try inner.receive(now: now) }

            func transmit() throws { try inner.transmit() }

            func close() { inner.close() }
        }
    }

    // Records each event with its address and with the address the end gives while the handler runs.
    private final class Recorder {
        var events: [String] = []
        let end: GesNetworkServerEnd

        init(_ end: GesNetworkServerEnd) { self.end = end }

        func handle(_ event: GesNetworkEndEvent) throws {
            if event.client < 0 { return }
            let known = try end.remoteAddress(client: event.client)
            events.append("\(event.kind) \(event.client) \(event.remoteAddress?.description ?? "none") \(known?.description ?? "none")")
            if event.kind == .connecting && event.previous >= 0 { try end.resume(client: event.client, previous: event.previous) }
        }
    }

    private func run(_ client: GesNetworkClientEnd, _ recorder: Recorder, until done: () -> Bool) throws {
        let clock = GesSystemClock()
        let deadline = clock.elapsedMicroseconds + 10_000_000
        while clock.elapsedMicroseconds < deadline {
            try client.poll { _ in }
            try recorder.end.poll(recorder.handle)
            if done() { return }
            sched_yield()
        }
        XCTFail("Not done in time: \(recorder.events).")
    }

    func testAServerEndReportsTheAddressOfItsClients() throws {
        let reconnect = try GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 100, maxDelayMicroseconds: 1000, jitterPercent: 0)
        var options = GesNetworkOptions.inProcess()
        options.resumeWindowMicroseconds = 60_000_000
        let pair = try GesNetworkPair.realtime(network: network(), token: Array("t".utf8), options: options, reconnect: reconnect)
        let acceptor = try Addressed(pair.server.acceptor, [address("203.0.113.7:1000"), address("198.51.100.2:2000")])
        let server = try GesNetworkServerEnd(network: network(), acceptor: acceptor, clock: GesSystemClock())
        defer {
            server.release()
            pair.release()
        }
        let recorder = Recorder(server)

        try run(pair.client, recorder) { recorder.events.count == 2 }
        // A client end reconnects once it reported its first connection.
        try pair.client.poll { _ in }
        XCTAssertEqual(try server.remoteAddress(client: 0)?.description, "203.0.113.7:1000")
        try pair.dropTransport()
        try run(pair.client, recorder) { recorder.events.count == 5 }
        XCTAssertEqual(try server.remoteAddress(client: 0)?.description, "198.51.100.2:2000")
        XCTAssertThrowsError(try server.remoteAddress(client: 1))
        try server.close(client: 0, detail: "bye")
        try run(pair.client, recorder) { server.clientCount == 0 }
        XCTAssertThrowsError(try server.remoteAddress(client: 0))
        XCTAssertEqual(
            recorder.events,
            [
                "connecting 0 203.0.113.7:1000 203.0.113.7:1000",
                "clientConnected 0 203.0.113.7:1000 203.0.113.7:1000",
                "clientSuspended 0 none 203.0.113.7:1000",
                "connecting 1 198.51.100.2:2000 198.51.100.2:2000",
                "clientResumed 0 198.51.100.2:2000 198.51.100.2:2000",
                "clientDisconnected 0 none 198.51.100.2:2000",
            ]
        )
    }

    func testATransportWithoutAnAddressReportsNone() throws {
        let pair = try GesNetworkPair.synchronous(network: network(), token: Array("t".utf8))
        defer { pair.release() }
        let recorder = Recorder(pair.server)
        try pair.server.poll(recorder.handle)
        XCTAssertEqual(recorder.events, ["clientConnected 0 none none"])
    }
}
