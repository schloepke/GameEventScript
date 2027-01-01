// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable import GameEventScriptNetwork

// The shared push round of an owning side (specs/Network.md#push-work), whose resolver calls the wire cannot show: one call
// per changed entry and group of connections with the same resolve inputs, and one more without a held version for a
// connection that holds another version than its group's. Mirrors the C# tests (GesNetworkPushRoundTests).
final class NetworkPushRoundTests: XCTestCase {
    private static let source = """
        schema :Bot as { health: :Number integer between 0 and 100 }
        handle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Arena as {
          party viewer: :Number integer between 0 and 99
          server sends :Note reliable
          server owns @Bot
          client subscribes @Bot
        }
        """

    func testARoundResolvesEachChangedEntryOncePerGroup() throws {
        let (network, type) = try arena()
        let bots = Bots()
        for bot in 0..<3 { try bots.set(bot, 50) }
        // Two connections per viewer: two groups.
        var (loops, servers, now) = try connect(network, type, bots, [1, 1, 2, 2])
        bots.calls = 0

        var changed: [GesHandle] = []
        for bot in 0..<3 {
            try bots.set(bot, 60 + bot)
            changed.append(try GesHandle(typeName: "Bot", id: .integer(Int64(bot))))
        }
        GesNetworkConnection.pushRound(servers, "Bot", [], changed, [])
        XCTAssertEqual(bots.calls, 6)
        try settle(loops, &now)
        for loop in loops {
            XCTAssertEqual(drain(loop.client), ["storeUpdated"])
            for bot in 0..<3 {
                XCTAssertEqual(try loop.client.store(type)[String(bot)]?.value.asMap?.value(at: 0).description, String(60 + bot))
            }
        }
    }

    func testAConnectionHoldingAnotherVersionTakesTheAnswerWithoutAHeldVersion() throws {
        let (network, type) = try arena()
        let bots = Bots()
        for bot in 0..<3 { try bots.set(bot, 50) }
        var (loops, servers, now) = try connect(network, type, bots, [1, 1])
        // The second connection holds the same state under an older version: the group's unchanged answer does not cover it.
        let link = servers[1].storeLinks[0]
        for holding in link.held.values { holding.answer = .integer(0) }
        bots.calls = 0

        GesNetworkConnection.pushRound(servers, "Bot", [], [try GesHandle(typeName: "Bot", id: .integer(1))], [])
        XCTAssertEqual(bots.calls, 2)
        try settle(loops, &now)
        // The state is the one both hold: nothing is pushed.
        for loop in loops { XCTAssertEqual(drain(loop.client), []) }
    }

    func testAnAnswerOfTheStateAConnectionHoldsRefreshesItsHeldEncoding() throws {
        let (network, type) = try arena()
        let bots = Bots()
        for bot in 0..<3 { try bots.set(bot, 50) }
        var (loops, servers, now) = try connect(network, type, bots, [1, 2])
        let table = servers[0].ownerShare!.entries(network.findStore("Bot")!, frameLimit: Int.max)
        let slot = try XCTUnwrap(table.find(.init("1")))
        let before = try XCTUnwrap(servers[0].storeLinks[0].heldOf(slot)).encoding

        // A new answer object of the same state: equal bytes under a new encoding of the table.
        try bots.set(1, 50)
        GesNetworkConnection.pushRound(servers, "Bot", [], [try GesHandle(typeName: "Bot", id: .integer(1))], [])
        let current = try table.encode(XCTUnwrap(slot.owned))
        XCTAssertFalse(before === current)
        XCTAssertEqual(before.hash, current.hash)
        for server in servers { XCTAssertTrue(try XCTUnwrap(server.storeLinks[0].heldOf(slot)).encoding === current) }
        try settle(loops, &now)
        for loop in loops { XCTAssertEqual(drain(loop.client), []) }
    }

    func testAFailingResolverClosesEveryConnectionOfItsGroup() throws {
        let (network, type) = try arena()
        let bots = Bots()
        for bot in 0..<3 { try bots.set(bot, 50) }
        var (loops, servers, now) = try connect(network, type, bots, [1, 2, 1])
        bots.failingViewer = 1
        bots.calls = 0
        try bots.set(1, 70)

        GesNetworkConnection.pushRound(servers, "Bot", [], [try GesHandle(typeName: "Bot", id: .integer(1))], [])
        // One call per group: the failing one closes both of its connections with network.storeFailed, the other pushes.
        XCTAssertEqual(bots.calls, 2)
        for position in [0, 2] {
            XCTAssertEqual(servers[position].state, .closed)
            var closed = servers[position].nextEvent()
            while closed.kind != .closed && closed.kind != .none { closed = servers[position].nextEvent() }
            XCTAssertEqual(closed.kind, .closed)
            XCTAssertEqual(closed.code, GesNetworkCodes.storeFailed)
        }
        XCTAssertEqual(servers[1].state, .connected)
        try settle(loops, &now)
        XCTAssertEqual(drain(loops[1].client), ["storeUpdated"])
        XCTAssertEqual(try loops[1].client.store(type)["1"]?.value.asMap?.value(at: 0).description, "70")
    }

    func testAnEntryTakenAfterTheLastHolderLetAnotherGoTakesANewSlotNumberInTheSameRound() throws {
        let (network, type) = try arena()
        let bots = Bots()
        for bot in 0..<3 { try bots.set(bot, 50) }
        // Bot 0 is only the first viewer's: its connection is the last that holds it.
        bots.hidden.insert(Bots.Viewing(bot: 0, viewer: 2))
        var (loops, servers, now) = try connect(network, type, bots, [1, 2])
        let first = servers[0].storeLinks[0]
        let second = servers[1].storeLinks[0]
        let number = try XCTUnwrap(first.held.values.first { $0.slot.id.text == "0" }).slot.number
        XCTAssertFalse(second.held.values.contains { $0.slot.id.text == "0" })

        // In one round bot 0 leaves, which releases its slot, and bot 3 appears for the second viewer only.
        try bots.remove(0)
        try bots.set(3, 70)
        bots.hidden.insert(Bots.Viewing(bot: 3, viewer: 1))
        GesNetworkConnection.pushRound(servers, "Bot", [try GesHandle(typeName: "Bot", id: .integer(3))], [], [try GesHandle(typeName: "Bot", id: .integer(0))])
        let taken = try XCTUnwrap(second.held.values.first { $0.slot.id.text == "3" }).slot
        XCTAssertNotEqual(taken.number, number, "A number freed in a round is not taken again in the same round.")
        try settle(loops, &now)
        XCTAssertNil(try loops[0].client.store(type)["0"])
        XCTAssertNil(try loops[0].client.store(type)["3"])
        XCTAssertEqual(try loops[1].client.store(type)["3"]?.value.asMap?.value(at: 0).description, "70")
        let table = servers[0].ownerShare!.entries(network.findStore("Bot")!, frameLimit: Int.max)
        XCTAssertEqual(table.count, 3)
        // After the round the freed number serves the next new entry.
        XCTAssertEqual(table.take(.init("4"), try GesHandle(typeName: "Bot", id: .integer(4))).number, number)

        // The new slot carries the next change of bot 3 to its holder only.
        try bots.set(3, 80)
        GesNetworkConnection.pushRound(servers, "Bot", [], [try GesHandle(typeName: "Bot", id: .integer(3))], [])
        try settle(loops, &now)
        XCTAssertEqual(try loops[1].client.store(type)["3"]?.value.asMap?.value(at: 0).description, "80")
        XCTAssertFalse(first.held.values.contains { $0.slot.id.text == "3" })
    }

    func testTheCoverageOfManySubscriptionsFollowsEachStartAndEnd() throws {
        let (network, _) = try arena()
        let link = GesNetworkStoreLink(network.findStore("Bot")!, views: network.views("Bot"), owner: true, frameLimit: Int64(Int32.max))
        let identities = try (0..<100).map { try GesHandle(typeName: "Bot", id: .integer(Int64($0))) }
        var number: UInt64 = 0
        var seed: UInt64 = 12_345
        for step in 0..<2000 {
            seed = seed &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            let pick = Int(seed >> 33)
            if step == 1000 {
                link.clearSubscribers()
            } else if !link.subscribers.isEmpty && pick % 3 == 0 {
                // Ends the newest or another subscription.
                let numbers = link.subscribers.keys.sorted()
                link.removeSubscriber(pick % 2 == 0 ? numbers[numbers.count - 1] : numbers[pick / 3 % numbers.count])
            } else {
                let target = pick % 97 == 0 ? try GesSubscriptionTarget.forStore("Bot") : try GesSubscriptionTarget.forHandle(identities[pick / 7 % identities.count], root: false)
                number += 1
                link.addSubscriber(number, target, 0)
            }
            XCTAssertEqual(link.coversStore, link.subscribers.values.contains { $0.target.kind == .store }, "Step \(step).")
            if link.coversStore { continue }
            let targets = link.targets
            for identity in identities {
                XCTAssertEqual(
                    targets.contains { GesNetworkStoreLink.covers($0, identity) },
                    link.subscribers.values.contains { GesNetworkStoreLink.covers($0.target, identity) },
                    "Step \(step), \(identity)."
                )
            }
            XCTAssertEqual(targets.count, link.subscribers.count, "Step \(step).")
        }
    }

    private func arena() throws -> (GesBoundNetwork, GesHandleType) {
        let set = try GesSchemaSet(parsing: Self.source)
        return (try set.network("Arena").bind(), set.handleTypes.first { $0.name == "Bot" }!)
    }

    // Connects one client per viewer, sharing the owner work as the clients of a server end, and delivers the initial states.
    private func connect(_ network: GesBoundNetwork, _ type: GesHandleType, _ bots: Bots, _ viewers: [Int]) throws -> ([GesNetworkSimulator], [GesNetworkConnection], Int64) {
        let share = GesNetworkOwnerShare()
        var loops: [GesNetworkSimulator] = []
        var now: Int64 = 0
        for viewer in viewers {
            let options = GesNetworkOptions.plain
            let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: options)
            let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: options)
            server.ownerShare = share
            let loop = try GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 1000, jitterMicroseconds: 0, lossPerMille: 0)
            var time: Int64 = 0
            while server.state != .awaitAccept && time < 10_000_000 {
                time += 1_000
                try loop.advance(time)
            }
            _ = server.nextEvent()
            try server.accept()
            while client.state != .connected && time < 10_000_000 {
                time += 1_000
                try loop.advance(time)
            }
            try server.setParty(try GesValue(literal: "[viewer: \(viewer)]"))
            try server.own(type, resolver: bots)
            loops.append(loop)
            now = max(now, time)
        }
        try settle(loops, &now)
        for loop in loops { _ = drain(loop.client) }
        return (loops, loops.map(\.server), now)
    }

    private func settle(_ loops: [GesNetworkSimulator], _ now: inout Int64) throws {
        for _ in 0..<100 {
            now += 10_000
            for loop in loops { try loop.advance(now) }
        }
    }

    private func drain(_ connection: GesNetworkConnection) -> [String] {
        var events: [String] = []
        while true {
            let next = connection.nextEvent()
            if next.kind == .none { break }
            if next.kind != .connected { events.append("\(next.kind)") }
        }
        return events
    }

    // The owner's bots by id with their health and revision; answers unchanged to the current revision and counts its calls.
    private final class Bots: GesHandleResolver {
        private var states: [GesHandle: (state: GesValue, revision: Int64)] = [:]
        private var revision: Int64 = 0
        var calls = 0
        // The viewer whose reads throw, as a resolver that fails for one group of connections.
        var failingViewer: Int64 = -1

        private struct Gone: Error {}

        // A bot that answers missing to a viewer.
        struct Viewing: Hashable {
            let bot: Int64
            let viewer: Int64
        }

        // The bots that answer missing to a viewer.
        var hidden: Set<Viewing> = []

        func remove(_ bot: Int) throws {
            states.removeValue(forKey: try GesHandle(typeName: "Bot", id: .integer(Int64(bot))))
        }

        func set(_ bot: Int, _ health: Int) throws {
            revision += 1
            states[try GesHandle(typeName: "Bot", id: .integer(Int64(bot)))] = (try GesValue(literal: ":Record(\"Bot\", [health: \(health)])"), revision)
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            calls += 1
            if call.partyValues.asMap?.get("viewer")?.asInteger == failingViewer { throw Gone() }
            let viewing = Viewing(bot: call.handle.id.asInteger, viewer: call.partyValues.asMap?.get("viewer")?.asInteger ?? -1)
            guard let entry = states[call.handle], !hidden.contains(viewing) else { return try call.setMissing() }
            if !call.heldVersion.isNothing && call.heldVersion.asInteger == entry.revision {
                try call.setUnchanged()
            } else {
                try call.setState(entry.state, version: .integer(entry.revision))
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }
    }
}
