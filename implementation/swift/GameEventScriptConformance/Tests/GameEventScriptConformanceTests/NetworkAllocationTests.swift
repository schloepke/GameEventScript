// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptNetwork
@_spi(Network) import GameEventScriptRuntime
import XCTest

/// A warmed network session allocates nothing per round, plain and encrypted, over streams and datagrams, nor does a
/// visibility rule with meta members.
final class NetworkAllocationTests: XCTestCase {
    private static let source = """
        wire schema :World as { tick: :Number integer between 0 and 65535 }
        wire schema :Blob as { data: :List(:Number integer between 0 and 255) max 6000 }
        wire schema :Pack as { data: :List(:Number integer between 0 and 255) max 6000 }
        wire messages Commands as (Move)
        message Move(x: :Number integer between 0 and 255)

        network :Game as {
          client sends Commands reliable
          server sends :Blob reliable
          server publishes :World latest at most every 50ms
          server sends :Pack bulk
        }
        """

    private let commands = 0
    private let blob = 1
    private let world = 2
    private let bulkBlob = 3

    func testWarmedStreamSessionAllocatesNothing() throws {
        try measure(transport: .stream, encrypted: false)
        try measure(transport: .stream, encrypted: true)
    }

    func testWarmedDatagramSessionAllocatesNothing() throws {
        try measure(transport: .datagram, encrypted: false)
        try measure(transport: .datagram, encrypted: true)
    }

    // The server of a network with `trim text from client` passes over each payload, and writes one with white space at an edge
    // again into a buffer it keeps (specs/Network.md#trimmed-text).
    func testWarmedTrimmingSessionAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let source = """
                wire schema :Draft as { name: :Text max 30, body: :Text max 600 }
                wire schema :Upload as { name: :Text max 30, body: :Text max 601 }
                wire message Say(text: :Text max 40)
                network :Game as {
                  trim text from client
                  client sends Say reliable
                  client publishes :Draft latest
                  client sends :Upload bulk
                }
                """
            let network = try GesSchemaSet(parsing: source).network("Game").bind()
            for edge in ["", " \n", "\u{3000}"] {
                func body(_ name: String, _ text: String) -> GesValue {
                    .record(typeName: name, [(key: "name", value: .text("Iron Wolf")), (key: "body", value: .text(edge + text + edge))])
                }

                let client = try GesNetworkConnection.makeClient(network: network, now: 0, options: try options(.stream, encrypted: false, server: false))
                let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: try options(.stream, encrypted: false, server: true))
                let simulator = try GesNetworkSimulator(client: client, server: server, seed: 3, latencyMicroseconds: 0, jitterMicroseconds: 0)
                try simulator.advance(0)
                XCTAssertEqual(server.nextEvent().kind, .connecting)
                try server.accept()
                try simulator.advance(0)
                XCTAssertEqual(client.state, .connected)
                while server.nextEvent().kind != .none {}

                let text = try GesMessageArgument(name: "text", value: .text(edge + "Hold the bridge"))
                let say = try GesSchemaValues.encode(network.roots[0], .message(GameEventScriptMessage(name: "Say", arguments: [text])))
                let drafts = [try GesSchemaValues.encode(network.roots[1], body("Draft", "one")), try GesSchemaValues.encode(network.roots[1], body("Draft", "two and more"))]
                let upload = try GesSchemaValues.encode(network.roots[2], body("Upload", String(repeating: "x", count: 500)))
                var received = 0
                var step = 0

                func round() throws {
                    step += 1
                    _ = say.withUnsafeBytes { client.send(route: 0, payload: $0) }
                    _ = drafts[step % 2].withUnsafeBytes { client.publish(route: 1, payload: $0) }
                    _ = upload.withUnsafeBytes { client.send(route: 2, payload: $0) }
                    try simulator.advance(simulator.now + 16_667)
                    while true {
                        let next = server.nextEvent()
                        if next.kind == .none { break }
                        received &+= next.payload.count
                    }
                    while client.nextEvent().kind != .none {}
                }

                for _ in 0..<200 { try round() }
                received = 0
                XCTAssertTrue(ges_allocation_begin())
                for _ in 0..<1000 { try round() }
                let sample = ges_allocation_end()
                XCTAssertTrue(sample.valid)
                XCTAssertEqual(sample.allocations, 0, edge.debugDescription)
                XCTAssertEqual(server.state, .connected)
                let sent = 1000 * (say.count + upload.count) + 500 * (drafts[0].count + drafts[1].count)
                XCTAssertEqual(received, sent - 1000 * 5 * edge.utf8.count)
            }
        #endif
    }

    func testWarmedVisibilityRulesAllocateNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let source = """
                schema :Open as { open: :Boolean, peer: @Slot }
                wire schema :Note as { value: :Number integer between 0 and 9 }
                handle @Guild with id :Number integer between 0 and 999
                handle @Slot of :Open keyed by @Guild with part :Number integer between 0 and 9
                network :Game as {
                  party guild: @Guild
                  party slot: @Slot
                  server sends :Note reliable
                  server owns @Slot visible where self.@root = party.guild and self.@part < 5 or self.@root.@id > party.slot.@root.@id + 100 or
                    peer.@root <> party.slot.@root and open
                }
                """
            let store = try GesSchemaSet(parsing: source).network("Game").bind().stores[0]

            func guild(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Guild", id: .integer(id)) }

            func slot(_ id: Int64, _ part: Int64) throws -> GesHandle { try GesHandle(typeName: "Slot", keyedBy: guild(id), part: .integer(part)) }

            let party = GesValue.map(keys: ["guild", "slot"], values: [.handle(try guild(7)), .handle(try slot(3, 1))]).asMap
            let state = GesValue.record(typeName: "Open", keys: ["open", "peer"], values: [.boolean(true), .handle(try slot(3, 9))])
            let handles = [try slot(7, 4), try slot(7, 5), try slot(8, 4), try slot(104, 0)]
            let scope = GesSchemaValues.StateScope()
            var visible = 0

            func round() {
                for handle in handles where GesSchemaValues.shows(store, state: state, handle: handle, party: party, scope: scope) { visible += 1 }
            }

            round()
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<1000 { round() }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            XCTAssertEqual(sample.allocations, 0)
            XCTAssertEqual(visible, 2 * 1001, "Part 4 of the guild and the guild whose id is large enough.")
        #endif
    }

    private func options(_ transport: GesNetworkTransport, encrypted: Bool, server: Bool) throws -> GesNetworkOptions {
        var options = GesNetworkOptions()
        options.clientSecurity = .unencrypted
        options.serverSecurity = .unencrypted
        options.transport = transport
        options.maxPacketBytes = 1200
        if encrypted {
            options.clientSecurity = .development
            options.insecureTestKeySeed = 7
            if server { options.serverSecurity = .key(try GesNetworkKey(privateKey: (1...32).map { UInt8($0) })) }
        }
        return options
    }

    private func measure(transport: GesNetworkTransport, encrypted: Bool) throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let label = "\(transport) encrypted: \(encrypted)"
            let network = try GesSchemaSet(parsing: Self.source).network("Game").bind()
            let client = try GesNetworkConnection.makeClient(network: network, now: 0, options: try options(transport, encrypted: encrypted, server: false))
            let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: try options(transport, encrypted: encrypted, server: true))
            // Datagrams travel through random loss, duplication and reordering; streams arrive in order.
            let datagram = transport == .datagram
            let simulator = try GesNetworkSimulator(
                client: client,
                server: server,
                seed: 3,
                latencyMicroseconds: datagram ? 20_000 : 0,
                jitterMicroseconds: datagram ? 15_000 : 0,
                lossPerMille: datagram ? 100 : 0,
                duplicatePerMille: datagram ? 50 : 0,
                reorder: datagram
            )
            try simulator.advance(0)
            var step = 0
            while step < 1000 && server.state == .awaitHello {
                try simulator.advance(simulator.nextDeadline)
                step += 1
            }
            XCTAssertEqual(server.nextEvent().kind, .connecting, label)
            try server.accept()
            step = 0
            while step < 1000 && client.state == .hello {
                try simulator.advance(simulator.nextDeadline)
                step += 1
            }
            XCTAssertEqual(client.state, .connected, label)
            XCTAssertEqual(client.security, encrypted ? .encrypted : .none, label)
            try server.subscribe(route: world)

            let state = UnsafeMutableRawBufferPointer.allocate(byteCount: 2, alignment: 8)
            let data = UnsafeMutableRawBufferPointer.allocate(byteCount: 3000, alignment: 8)
            let command = UnsafeMutableRawBufferPointer.allocate(byteCount: 1, alignment: 8)
            defer {
                state.deallocate()
                data.deallocate()
                command.deallocate()
            }
            state.initializeMemory(as: UInt8.self, repeating: 0)
            for index in 0..<data.count { data[index] = UInt8(truncatingIfNeeded: index * 7 + 9) }
            command[0] = 3
            var received = 0

            func round() throws {
                state[0] &+= 1
                _ = server.publish(route: world, payload: UnsafeRawBufferPointer(state))
                _ = server.send(route: blob, payload: UnsafeRawBufferPointer(data))
                _ = server.send(route: bulkBlob, payload: UnsafeRawBufferPointer(data))
                _ = client.send(route: commands, payload: UnsafeRawBufferPointer(command))
                try simulator.advance(simulator.now + 16_667)
                drain(client)
                drain(server)
            }

            func drain(_ connection: GesNetworkConnection) {
                while true {
                    let next = connection.nextEvent()
                    if next.kind == .none { break }
                    received &+= next.payload.count
                }
            }

            // Random loss reaches rare new peaks of held messages and packets in flight, and the buffers grow to each.
            // With this seed the last growth happens before round 13500; the warm-up leaves a margin for allocators
            // whose size classes move a growth to a later peak.
            for _ in 0..<15000 { try round() }
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<2500 { try round() }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid, label)
            XCTAssertEqual(sample.allocations, 0, label)
            XCTAssertEqual(sample.bytes, 0, label)
            XCTAssertEqual(client.state, .connected, label)
            XCTAssertGreaterThan(received, 0, label)
        #endif
    }
}
