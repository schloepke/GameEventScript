// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

// A server end and its clients over memory links, for the allocation test and the benchmark: a round publishes and polls the
// end, which is what they measure, and then hands the packets over. The server's packets are copied into one buffer per link,
// as a socket would take them. Mirrors the C# tests (TopicSession).
final class TopicSession: GesNetworkAcceptor {
    private let clock = GesVirtualClock()
    private let bases: Int
    private var waiting: [Link] = []
    private var links: [Link] = []
    private var buffer = [UInt8](repeating: 0, count: 70_000)
    private var state = 0
    private var ended: GesNetworkServerEnd!

    var end: GesNetworkServerEnd { ended }

    // The bytes the server sent.
    var sent: Int { links.reduce(0) { $0 + $1.sent } }

    // With several bases the clients' acknowledgements arrive up to that many states late.
    init(clients: Int, bases: Int = 1, shares: Bool = true) throws {
        self.bases = bases
        let network = try GesSchemaSet(parsing: TopicSimulation.source).network("Game").bind()
        ended = try GesNetworkServerEnd(network: network, acceptor: self, clock: clock)
        ended.sharesStates = shares
        var options = GesNetworkOptions()
        options.ackDelayMicroseconds = 0
        options.timeoutMicroseconds = 0
        options.maxFramesPerSecond = 1_000_000
        options.maxBaselineBytes = bases > 1 ? 32 * 33_000 : nil
        options.clientSecurity = .unencrypted
        options.serverSecurity = .unencrypted
        for _ in 0..<clients {
            links.append(
                Link(
                    try GesNetworkConnection.makeServer(network: network, now: 0, options: options),
                    try GesNetworkConnection.makeClient(network: network, now: 0, options: options)
                )
            )
        }
        waiting = links
        for _ in 0..<6 {
            try exchange(0)
            try poll()
        }
        XCTAssertTrue(links.allSatisfy { $0.client.state == .connected })
        XCTAssertEqual(end.clientCount, clients)
    }

    // The end holds its acceptor.
    func dispose() { ended = nil }

    // Starts the next state: what the clients sent arrives with the next poll.
    func next() throws -> Int {
        try clock.advance(by: 16_667)
        state += 1
        for link in links { link.state = state }
        return state
    }

    func poll() throws { try end.poll { _ in } }

    // Gives the clients what the server sent and takes their packets.
    func deliver() throws { try exchange(bases) }

    private func exchange(_ bases: Int) throws {
        let now = clock.elapsedMicroseconds
        for (index, link) in links.enumerated() {
            var at = 0
            for length in link.lengths {
                try link.out.withUnsafeBytes { try link.client.receive(UnsafeRawBufferPointer(rebasing: $0[at..<at + length]), now: now) }
                at += length
            }
            link.used = 0
            link.lengths.removeAll(keepingCapacity: true)
            try link.client.advance(now)
            while link.client.nextEvent().kind != .none {}
            while true {
                let length = try buffer.withUnsafeMutableBytes { try link.client.transmit(into: $0) }
                if length <= 0 { break }
                link.inbox.append((bases == 0 ? 0 : state + index % bases + 1, Array(buffer[0..<length])))
            }
        }
    }

    func accept(now: Int64) -> Link? { waiting.isEmpty ? nil : waiting.removeFirst() }

    func close() {}

    final class Link: GesNetworkLink {
        let connection: GesNetworkConnection
        let client: GesNetworkConnection
        fileprivate var lengths: [Int] = []
        fileprivate var inbox: [(state: Int, bytes: [UInt8])] = []
        fileprivate var out = [UInt8](repeating: 0, count: 1 << 17)
        fileprivate var used = 0
        fileprivate var state = 0
        fileprivate var sent = 0

        fileprivate init(_ connection: GesNetworkConnection, _ client: GesNetworkConnection) {
            self.connection = connection
            self.client = client
            lengths.reserveCapacity(256)
        }

        func receive(now: Int64) throws {
            var taken = 0
            while taken < inbox.count && inbox[taken].state <= state {
                try inbox[taken].bytes.withUnsafeBytes { try connection.receive($0, now: now) }
                taken += 1
            }
            if taken > 0 { inbox.removeSubrange(0..<taken) }
            try connection.advance(now)
        }

        func transmit() throws {
            while true {
                if out.count - used < connection.maxPacketBytes + 3 { out.append(contentsOf: [UInt8](repeating: 0, count: out.count)) }
                let length = try out.withUnsafeMutableBytes { try connection.transmit(into: UnsafeMutableRawBufferPointer(rebasing: $0[used...])) }
                if length <= 0 { return }
                used += length
                sent += length
                lengths.append(length)
            }
        }

        func close() {}
    }
}
