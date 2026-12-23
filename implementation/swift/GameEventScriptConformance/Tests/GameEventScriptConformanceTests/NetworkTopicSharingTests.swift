// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import XCTest

@testable import GameEventScriptNetwork
@testable @_spi(Network) import GameEventScriptRuntime

// The states and deltas a server end encodes once for all its clients (GesNetworkStateShare): every client receives exactly
// the bytes a connection of its own encodes, which an end with sharing off and the checked-in digests of the encoder before
// sharing both show; the bounds of the kept states; the counts that return every state to the pool; no allocations. The tests
// live here rather than in the Network package for Release and the allocation counter; scripts/test-swift.sh runs them in Debug
// too, where a use of a pooled state traps and only the quick scenarios run. Mirrors the C# tests (GesNetworkTopicSharingTests).
final class NetworkTopicSharingTests: XCTestCase {
    private let world = TopicSimulation.world
    private let sensors = TopicSimulation.sensors
    private let match = TopicSimulation.match

    private struct Scenario {
        var transport = GesNetworkTransport.stream
        var encrypted = false
        var loss = 0
        var bytes = 3000
        var percent = 10
        var ticks = false
        var baseline: Int64?
        var budget: Int64 = 0
        var packet = 0
        var direct = false
        var clients = false
    }

    // The digests come from the encoder of commit 9c4563295, which encoded every state per connection.
    private static let scenarios: [(name: String, scenario: Scenario, digest: String)] = [
        ("stream", Scenario(), "fef1b8223d64f12d"),
        ("stream end publish", Scenario(direct: true), "165e8f8a63c8e275"),
        ("stream ticks", Scenario(ticks: true), "f9bc208a361c0f38"),
        ("stream ticks end publish", Scenario(ticks: true, direct: true), "868e8315912ebeca"),
        ("stream encrypted", Scenario(encrypted: true), "d9a8a82aec51101d"),
        ("message half changed", Scenario(transport: .message, percent: 50), "e09422c12a5058b"),
        ("small ring", Scenario(baseline: 7000), "1d00b4a934c1c915"),
        ("no ring", Scenario(baseline: 0), "26969d07cd9fd4e"),
        ("budget", Scenario(budget: 40_000), "c8594e03ff432daa"),
        ("small packets", Scenario(bytes: 9000, percent: 40, packet: 1200), "487e8db37b409d5e"),
        ("datagram", Scenario(transport: .datagram), "4a408e7edb5ee38a"),
        ("datagram loss", Scenario(transport: .datagram, loss: 30), "b9f121069dc2f914"),
        ("datagram loss ticks", Scenario(transport: .datagram, loss: 30, ticks: true), "846cf5991d6ab71f"),
        ("datagram loss encrypted", Scenario(transport: .datagram, encrypted: true, loss: 10), "ecb72bc16d1b3141"),
        ("datagram loss large", Scenario(transport: .datagram, loss: 10, bytes: 12000, percent: 50), "dc04077b739e8526"),
        ("clients publish", Scenario(packet: 1200, clients: true), "8a6f0ad7af8f0b9c"),
        ("clients publish datagram", Scenario(transport: .datagram, loss: 20, packet: 1200, clients: true), "99cd97f57a45aff6"),
    ]

    // A Debug build encodes about forty times slower.
    private static let quick = ["stream ticks end publish", "small ring", "no ring", "budget", "datagram loss ticks"]

    func testEveryClientReceivesTheBytesOfAConnectionOfItsOwn() throws {
        for (name, scenario, digest) in Self.scenarios {
            #if DEBUG
                if !Self.quick.contains(name) { continue }
            #endif
            XCTAssertEqual(try run(scenario, shares: true), digest, "\(name), shared")
            XCTAssertEqual(try run(scenario, shares: false), digest, "\(name), not shared")
        }
    }

    // Late joiners, a stalled client, drops with a resumption, a declined one and none, and clients that unsubscribe and
    // subscribe again, over a latest topic for all, a latest topic with three groups and a reliable one.
    private func run(_ scenario: Scenario, shares: Bool) throws -> String {
        let simulation = try TopicSimulation(
            scenario.transport,
            encrypted: scenario.encrypted,
            baseline: scenario.baseline,
            budget: scenario.budget,
            packet: scenario.packet,
            shares: shares
        )
        defer { simulation.dispose() }
        let end = simulation.end
        let records = try TopicRecords(scenario.bytes, scenario.percent, 48, 3)
        let other = try TopicRecords(scenario.bytes / 2, scenario.percent, 48, 4)

        func add() throws {
            let count = simulation.clients.count
            try simulation.add(Int64(5000 + count * 7000), Int64(count % 3 * 9000), scenario.loss, resume: count % 4 != 3)
        }

        func publishAll(_ route: Int, _ record: [UInt8]) throws {
            if scenario.direct { try simulation.publish(route, record) } else { for id in simulation.ids { try simulation.publish(route, record, id) } }
        }

        for _ in 0..<10 { try add() }
        for state in 1...160 {
            if state == 40 || state == 90 { try add() }
            if state == 50 { simulation.clients[1].stalled = true }
            if state == 70 { simulation.clients[1].stalled = false }
            if state == 60 || state == 130 { simulation.clients[2].drop() }
            if state == 60 { simulation.clients[3].drop() }
            if state == 130 { simulation.clients[5].drop() }
            if state == 100 {
                try end.unsubscribe(client: 4, route: world)
                try end.unsubscribe(client: 6, route: match)
            }
            if state == 120 {
                try end.subscribe(client: 4, route: world)
                try end.subscribe(client: 6, route: match)
            }
            if scenario.ticks { try end.beginTick() }
            try publishAll(world, records[state])
            if state % 6 == 0 {
                for id in simulation.ids { try simulation.publish(sensors, other.own(state, id % 3), id) }
            } else if scenario.ticks && scenario.direct && state > 12 && state % 2 == 0 {
                try end.include(route: world)
            }
            if state % 20 == 0 { try publishAll(match, other[state]) }
            if scenario.ticks { try end.endTick() }
            if scenario.clients {
                for client in simulation.clients {
                    simulation.publish(from: client, TopicSimulation.aim, records[state])
                    simulation.publish(from: client, TopicSimulation.track, other[state])
                    if state % 7 == 0 { simulation.publish(from: client, TopicSimulation.log, other[state]) }
                }
            }
            try simulation.run()
        }
        XCTAssertEqual(simulation.foreign, 0)
        XCTAssertGreaterThan(simulation.resumed, 1)
        XCTAssertTrue(simulation.clients.allSatisfy { $0.states > 30 })
        XCTAssertEqual(simulation.serverStates > 1000, scenario.clients)
        return simulation.digest()
    }

    private static let special = [
        ("twice", "f421b7241ff7ecb3"), ("many groups", "eda85a94dcc79df2"), ("many groups again", "4b2538f67b70ecda"), ("small groups", "c334efabb479ea1c"),
        ("hidden differences", "8237be63b03a9008"), ("large records", "3093995ae44b21b7"), ("again latest", "f946b15dd0a819a"),
        ("again reliable", "7107e868d44eed3b"), ("again datagram", "87a219dc975a490"),
    ]

    func testSpecialStatesKeepTheBytes() throws {
        for (name, digest) in Self.special {
            XCTAssertEqual(try runSpecial(name, shares: true), digest, "\(name), shared")
            XCTAssertEqual(try runSpecial(name, shares: false), digest, "\(name), not shared")
        }
    }

    private func runSpecial(_ name: String, shares: Bool) throws -> String {
        let simulation = try TopicSimulation(name == "again datagram" ? .datagram : .stream, shares: shares)
        defer { simulation.dispose() }
        var count = 8
        var bytes = 1000
        var states = 32
        switch name {
        case "many groups", "many groups again": (count, bytes, states) = (140, 100, 12)
        case "small groups": (count, bytes, states) = (80, 27, 12)
        case "hidden differences": count = 20
        case "large records": (count, bytes, states) = (30, 45_000, 4)
        default: break
        }
        // Different delays let the clients confirm different states.
        for index in 0..<count { try simulation.add(Int64(index % 5 * 14_000)) }
        while simulation.ids.count < count { try simulation.run() }
        let records = try TopicRecords(bytes, 20, 12, 5)
        // The numbers of the states in turn: each comes back while clients confirmed it or an older one.
        let again = [0, 1, 0, 1, 1, 0, 2, 0, 0, 3, 2, 1, 0, 4, 4, 0, 5, 1, 6, 0, 1, 0, 7, 6, 7, 6, 5, 6, 0, 0, 0, 1]
        for state in 1...states {
            for id in simulation.ids {
                switch name {
                case "twice":
                    try simulation.publish(world, records[state], id)
                    try simulation.publish(world, records[state], id)
                    try simulation.publish(match, records[state], id)
                    try simulation.publish(match, records[state], id)
                case "many groups", "large records":
                    try simulation.publish(world, records.own(state, id), id)
                case "many groups again":
                    // More different states than the end keeps, and some that come back a round later.
                    try simulation.publish(world, records.own(state / 2, id), id)
                case "small groups":
                    try simulation.publish(world, records.own(state, id % 40), id)
                    try simulation.publish(match, records.own(state, id % 40), id)
                case "hidden differences":
                    try simulation.publish(world, records.own(state, id % 10, hidden: true), id)
                default:
                    try simulation.publish(name == "again reliable" ? match : world, records[again[state - 1]], id)
                }
            }
            try simulation.run()
        }
        try simulation.run(200)
        XCTAssertEqual(simulation.foreign, 0)
        XCTAssertTrue(simulation.clients.allSatisfy { $0.states >= min(states, 10) })
        return simulation.digest()
    }

    // One encoding per state and base, whoever publishes: 64 clients confirm the same states, or four different ones.
    func testAStateIsEncodedOncePerBase() throws {
        for (direct, bases, groups) in [(true, 1, 1), (false, 1, 1), (false, 4, 1), (false, 1, 40)] {
            let session = try TopicSession(clients: 64, bases: bases)
            defer { session.dispose() }
            let records = try TopicRecords(200, 20, 48, 1)
            for round in 0..<20 {
                let state = try session.next()
                let before = session.end.states.encodedDeltas
                if direct {
                    _ = session.end.publish(route: world, payload: records[state])
                } else {
                    for client in 0..<64 { _ = try session.end.connection(client: client).publish(route: world, payload: records.own(state, client % groups)) }
                }
                try session.poll()
                try session.deliver()
                if round >= 8 { XCTAssertEqual(session.end.states.encodedDeltas - before, Int64(bases * groups), "\(direct) \(bases) \(groups)") }
            }
        }
    }

    // Two topics of 9000 bytes over packets of 1200 bytes: the second one's first fragment waits for a packet with room, and
    // its state is encoded only then, on a connection without a server end too.
    func testAFullPacketEncodesNothing() throws {
        for transport in [GesNetworkTransport.stream, .datagram] {
            let simulation = try TopicSimulation(transport, packet: 1200, shares: false)
            defer { simulation.dispose() }
            try simulation.add()
            while simulation.ids.isEmpty { try simulation.run() }
            let records = try TopicRecords(9000, 50, 16, 1)
            for state in 1...20 {
                let before = simulation.end.states.encodedDeltas
                try simulation.publish(world, records[state])
                try simulation.publish(sensors, records[state])
                try simulation.run()
                if state > 2 { XCTAssertEqual(simulation.end.states.encodedDeltas - before, 2, "\(transport)") }
            }
        }
    }

    private func take(_ share: GesNetworkStateShare, _ route: Int, _ record: [UInt8]) -> GesNetworkTopicState {
        let state = record.withUnsafeBytes { share.take(route, $0) }
        share.release(state)
        return state
    }

    func testTheKeptStatesStayWithinTheirBounds() {
        let share = GesNetworkStateShare(keeps: true)

        func record(_ number: Int, _ length: Int) -> [UInt8] {
            var record = [UInt8](repeating: 0, count: length)
            record[length - 8] = UInt8(number)
            return record
        }

        // 128 states per route; one found again counts as the newest, so that it outlives those published after it.
        let first = take(share, 0, record(0, 100))
        for number in 1..<128 { _ = take(share, 0, record(number, 100)) }
        XCTAssertTrue(take(share, 0, record(0, 100)) === first)
        XCTAssertEqual(first.serial, 1)
        XCTAssertEqual(share.kept(0)!.count, 128)
        _ = take(share, 0, record(128, 100))
        XCTAssertEqual(share.heldStates, 128)
        XCTAssertTrue(take(share, 0, record(0, 100)) === first)
        XCTAssertEqual(take(share, 0, record(1, 100)).serial, 130)

        // Another route keeps states of its own.
        XCTAssertEqual(take(share, 1, record(0, 100)).serial, 131)

        // One MiB per route; the newest stays whatever its size.
        for number in 0..<5 { _ = take(share, 1, record(number, 300_000)) }
        XCTAssertEqual(share.kept(1)!.count, 3)
        XCTAssertEqual(share.kept(1)!.bytes, 900_000)
        let large = take(share, 1, record(0, 3_000_000))
        XCTAssertEqual(share.kept(1)!.count, 1)
        XCTAssertTrue(take(share, 1, record(0, 3_000_000)) === large)
        share.clear()
        XCTAssertEqual(share.heldStates, 0)
    }

    // The kept states follow the number of clients: eight or 128 KiB per client, one per client whatever its size up to the
    // bound of the route, and only the newest for a single client.
    func testTheKeptStatesFollowTheClients() throws {
        let share = GesNetworkStateShare(keeps: true)
        for (clients, kept) in [(1, 1), (2, 16), (15, 120), (16, 128), (1000, 128)] {
            share.fit(clients: clients, left: false)
            for number in 0..<200 { _ = take(share, 0, withUnsafeBytes(of: Int64(number)) { Array($0) }) }
            XCTAssertEqual(share.kept(0)!.count, kept)
        }
        for (clients, kept) in [(3, 24), (1, 1), (0, 0)] {
            share.fit(clients: clients, left: true)
            XCTAssertEqual(share.kept(0)!.count, kept)
            XCTAssertEqual(share.heldStates, kept)
        }
        for (length, kept) in [(50_000, 7), (200_000, 3), (500_000, 2)] {
            share.fit(clients: 3, left: false)
            for number in 0..<30 {
                var record = [UInt8](repeating: 0, count: length)
                record[0] = UInt8(number)
                _ = take(share, 0, record)
            }
            XCTAssertEqual(share.kept(0)!.count, kept)
            share.fit(clients: 1, left: true)
            XCTAssertEqual(share.heldStates, 1)
        }

        let session = try TopicSession(clients: 1, bases: 1)
        defer { session.dispose() }
        let records = try TopicRecords(200, 20, 48, 1)
        for _ in 0..<20 {
            _ = session.end.publish(route: world, payload: records[try session.next()])
            try session.poll()
            try session.deliver()
        }
        XCTAssertEqual(session.end.states.kept(world)!.count, 1)
    }

    func testLookingForAStateComparesAtMostFourWholeRecords() {
        let share = GesNetworkStateShare(keeps: true)

        // The records differ only where no sampled word lies, so that all of them look equal.
        func record(_ number: Int, _ length: Int) -> [UInt8] {
            var record = [UInt8](repeating: 0, count: length)
            record[20] = UInt8(number)
            return record
        }

        func serial(_ record: [UInt8]) -> Int64 { take(share, 0, record).serial }

        for number in 0..<5 { XCTAssertEqual(serial(record(number, 1000)), Int64(number + 1)) }
        XCTAssertEqual(serial(record(1, 1000)), 2)
        XCTAssertEqual(serial(record(0, 1000)), 6)

        // A record below 64 bytes is covered by its key and found among any number of its length.
        for number in 0..<100 { XCTAssertEqual(serial(record(number, 63)), Int64(number + 7)) }
        for number in 0..<100 { XCTAssertEqual(serial(record(number, 63)), Int64(number + 7)) }
        for length in 0..<64 {
            var record = [UInt8](repeating: 0, count: length)
            let known = serial(record)
            XCTAssertEqual(serial(record), known)
            for at in 0..<length {
                record[at] = 1
                XCTAssertNotEqual(serial(record), known)
                record[at] = 0
            }
        }
    }

    // A state keeps the deltas to its 32 newest bases, and a delta counts towards the kept bytes until its state leaves.
    func testAStateKeepsItsNewestDeltas() throws {
        let schema = try GesSchemaSet(parsing: TopicSimulation.source).schema("World").bind()
        let records = try TopicRecords(500, 20, 48, 1)
        let share = GesNetworkStateShare(keeps: true)
        let bases = (1...40).map { number in records[number].withUnsafeBytes { share.take(0, $0) } }
        let state = records[0].withUnsafeBytes { share.take(0, $0) }

        func encode(_ number: Int, _ encodes: Bool) {
            let before = share.encodedDeltas
            var message = share.encode(schema, state, base: bases[number], distance: 1, flag: 0)
            XCTAssertEqual(message.mode, 1)
            XCTAssertEqual(share.encodedDeltas - before, encodes ? 1 : 0)
            share.release(&message)
        }

        for number in 0..<40 { encode(number, true) }
        for number in (8..<40).reversed() { encode(number, false) }
        encode(0, true)
        encode(8, true)
        XCTAssertEqual(share.heldDeltas, 32)
        XCTAssertGreaterThan(share.kept(0)!.bytes, 41 * records[0].count)
        share.clear()
        XCTAssertEqual(share.heldDeltas, 0)
        XCTAssertEqual(share.heldStates, 41)
        XCTAssertEqual(share.kept(0)!.bytes, 0)
        XCTAssertEqual([UInt8](bases[39].record), records[40])
        for held in bases { share.release(held) }
        share.release(state)
        XCTAssertEqual(share.heldStates, 0)
    }

    func testEveryStateReturnsAfterTheLastClientLeft() throws {
        for (transport, drops) in [(GesNetworkTransport.stream, false), (.datagram, false), (.stream, true)] {
            let simulation = try TopicSimulation(transport, packet: 1200)
            defer { simulation.dispose() }
            let end = simulation.end
            for index in 0..<8 { try simulation.add(Int64(index * 9000), resume: index % 2 == 0) }
            while simulation.ids.count < 8 { try simulation.run() }
            let records = try TopicRecords(5000, 20, 16, 1)
            for state in 1...40 {
                try end.beginTick()
                for id in simulation.ids { try simulation.publish(world, records.own(state, id % 3), id) }
                try simulation.publish(sensors, records[state])
                try end.endTick()
                try simulation.publish(world, records[state + 1])
                try simulation.publish(match, records[state])
                if state == 20 { try end.unsubscribe(client: simulation.ids[2], route: world) }
                if state == 30 && drops { for client in simulation.clients { client.drop() } }
                try simulation.run(state % 5)
            }
            XCTAssertGreaterThan(end.states.heldStates, 0)
            XCTAssertGreaterThan(end.states.heldDeltas, 0)
            // The states of the clients that left go back; the others keep theirs.
            for id in simulation.ids.dropFirst() { try end.close(client: id, detail: "") }
            try simulation.run(2)
            XCTAssertGreaterThan(end.states.heldStates, 0)
            end.close("")
            try simulation.run(2)
            XCTAssertEqual(end.clientCount, 0)
            XCTAssertEqual(end.states.heldStates, 0)
            XCTAssertEqual(end.states.heldDeltas, 0)
        }
    }

    func testAWarmedEndWith64ClientsAllocatesNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #elseif DEBUG
            throw XCTSkip("A Debug build allocates.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            for (bases, groups) in [(1, 1), (4, 1), (1, 64)] {
                let session = try TopicSession(clients: 64, bases: bases)
                defer { session.dispose() }
                let connections = try (0..<64).map { try session.end.connection(client: $0) }
                let records = try TopicRecords(2000, 10, 16, 1)
                let own = (0..<30).map { state in (0..<groups).map { records.own(state, $0) } }
                for round in 0..<300 {
                    let state = try session.next()
                    let measured = round >= 150
                    if measured { XCTAssertTrue(ges_allocation_begin()) }
                    for client in 0..<64 { _ = connections[client].publish(route: world, payload: own[state % 30][client % groups]) }
                    _ = session.end.publish(route: match, payload: own[state % 30][0])
                    try session.poll()
                    if measured {
                        let sample = ges_allocation_end()
                        XCTAssertTrue(sample.valid)
                        XCTAssertEqual(sample.allocations, 0, "\(bases) \(groups) \(round)")
                    }
                    try session.deliver()
                }
                XCTAssertGreaterThan(session.sent, 0)
            }
        #endif
    }
}
