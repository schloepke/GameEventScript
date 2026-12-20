// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

// Store subscriptions on a connection through the embedding API (specs/Network.md#store-subscriptions), which the Markdown
// transport cannot drive: the limit options, the owner's holds in its host, the route's store coverage before the
// handshake, a static or script subscription waiting for the owner's source, refusals ending in the receiving host and
// the owner's holds surviving a host reset.
final class NetworkSubscriptionTests: XCTestCase {
    private static let source = """
        schema :Contact as { label: :Text max 16 }
        handle @Unit of :Contact with id :Text max 32 versioned by hash(#ges)
        handle @Drone of :Contact with id :Number integer between 0 and 99
        handle @Target of :Contact with id :Number integer between 0 and 65535
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Game as {
          server sends :Note reliable
          server owns @Unit sending state
          server owns @Drone
          client owns @Target
          client subscribes @Unit
        }
        """

    // A type with several views beside one with an only view.
    private static let views = """
        schema :Workflow as { title: :Text max 8, isArchived: :Boolean }
        projection :WorkflowPublic of :Workflow as { title }
        projection :Archived of :Workflow where isArchived
        handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by hash(#ges)
        handle @Note of :Workflow with id :Number integer between 0 and 99
        wire schema :World as { tick: :Number integer between 0 and 9 }
        network :Game as {
          server publishes :World latest
          server owns @Workflow {
            as :WorkflowPublic
            as @Workflow
            as :Archived sending state
          }
          server owns @Note { as :WorkflowPublic }
          client subscribes @Workflow
          client subscribes @Workflow(:WorkflowPublic)
          client subscribes @Note
        }
        """

    private func drones() throws -> GesSubscriptionTarget { try .forStore("Drone") }

    func testTheLimitsHaveDefaultsAndRanges() throws {
        let defaults = GesNetworkOptions()
        XCTAssertEqual(defaults.maxSubscriptions, 256)
        XCTAssertEqual(defaults.maxSubscribedBytes, 67_108_864)

        let network = try GesSchemaSet(parsing: Self.source).network("Game").bind()
        for invalid in [-1, 1_048_577] {
            XCTAssertThrowsError(try GesNetworkConnection.makeServer(network: network, now: 0, options: options { $0.maxSubscriptions = invalid }))
        }
        for invalid: Int64 in [-1, (1 << 30) + 1] {
            XCTAssertThrowsError(try GesNetworkConnection.makeServer(network: network, now: 0, options: options { $0.maxSubscribedBytes = invalid }))
        }
        _ = try GesNetworkConnection.makeServer(
            network: network,
            now: 0,
            options: options {
                $0.maxSubscriptions = 0
                $0.maxSubscribedBytes = 0
            }
        )
    }

    func testAnOwnerLimitOfTheEmbeddingRefusesTheSubscription() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let loop = try connected(set.network("Game").bind(), options { $0.maxSubscriptions = 0 })
        try loop.server.own(type(set, "Drone"), resolver: Objects())
        var now: Int64 = 0
        try settle(loop, &now)
        _ = drain(loop.client)

        XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
        try settle(loop, &now)

        XCTAssertEqual(drain(loop.client), ["refused @Drone limit"])
    }

    func testTheOwnersSubscribersAreWatchesOfItsHostUntilTheConnectionCloses() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let drone = type(set, "Drone")
        let objects = Objects()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(objects, for: drone).build()
        XCTAssertEqual(try host.start().state, .ready)
        let loop = try connected(set.network("Game").bind())
        try loop.server.own(drone, resolver: objects, party: 0, host: host)
        var now: Int64 = 0

        XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
        try settle(loop, &now)
        XCTAssertTrue(host.isWatched("Drone"))
        XCTAssertNil(host.watchedHandles("Drone"))
        XCTAssertEqual(objects.watchChanges, 1)

        try loop.client.changeRoute.unsubscribe(drones())
        try settle(loop, &now)
        XCTAssertFalse(host.isWatched("Drone"))
        XCTAssertEqual(objects.watchChanges, 2)

        XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
        try settle(loop, &now)
        XCTAssertTrue(host.isWatched("Drone"))
        loop.server.close("done")
        XCTAssertFalse(host.isWatched("Drone"))
        XCTAssertEqual(objects.watchChanges, 4)
    }

    func testEveryEndOfAConnectionReleasesTheOwnersWatchesOnce() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let drone = type(set, "Drone")
        let ends: [(String, (GesNetworkSimulator) throws -> Void)] = [
            ("the client closes", { $0.client.close("done") }),
            ("the server closes", { $0.server.close("done") }),
            ("the transport ends", { $0.server.transportClosed() }),
            ("the client falls silent", { try $0.server.advance($0.server.now + 60_000_000) }),
        ]
        for (name, end) in ends {
            let objects = Objects()
            objects.states[try GesHandle(typeName: "Drone", id: .integer(1))] = .record(typeName: "Contact", [("label", .text("one"))])
            let host = try GameEventScriptHost.makeBuilder().withHandleResolver(objects, for: drone).build()
            XCTAssertEqual(try host.start().state, .ready)
            let loop = try connected(set.network("Game").bind())
            try loop.server.own(drone, resolver: objects, party: 0, host: host)
            var now: Int64 = 0
            XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
            try settle(loop, &now)
            let link = loop.server.storeLinks[loop.server.network.findStore("Drone")!.index]
            XCTAssertTrue(host.isWatched("Drone"), name)
            XCTAssertEqual(link.held.count, 1, name)

            try end(loop)
            now = max(now, loop.server.now)
            try settle(loop, &now)
            XCTAssertEqual(loop.server.state, .closed, name)
            XCTAssertFalse(host.isWatched("Drone"), name)
            XCTAssertEqual(objects.watchChanges, 2, name)
            XCTAssertEqual(link.held.count, 0, name)
            loop.server.transportClosed()
            XCTAssertEqual(objects.watchChanges, 2, name)
        }
    }

    func testAReleasedEndReleasesTheOwnersWatches() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let drone = type(set, "Drone")
        let objects = Objects()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(objects, for: drone).build()
        XCTAssertEqual(try host.start().state, .ready)
        let pair = try GesNetworkPair.synchronous(network: set.network("Game").bind(), token: Array("t".utf8))
        try pair.server.connection(client: 0).own(drone, resolver: objects, party: 0, host: host)
        XCTAssertTrue(try pair.client.connection.changeRoute.subscribe(drones()))
        try pair.advance(by: 0)
        XCTAssertTrue(host.isWatched("Drone"))
        pair.server.release()
        XCTAssertFalse(host.isWatched("Drone"))
        XCTAssertEqual(objects.watchChanges, 2)

        // The client's side of the same: its end owns the targets.
        let target = type(set, "Target")
        let targets = Objects()
        let owner = try GameEventScriptHost.makeBuilder().withHandleResolver(targets, for: target).build()
        XCTAssertEqual(try owner.start().state, .ready)
        let other = try GesNetworkPair.synchronous(network: set.network("Game").bind(), token: Array("t".utf8))
        try other.client.connection.own(target, resolver: targets, party: 0, host: owner)
        XCTAssertTrue(try other.server.connection(client: 0).changeRoute.subscribe(.forStore("Target")))
        try other.advance(by: 0)
        XCTAssertTrue(owner.isWatched("Target"))
        other.client.release()
        XCTAssertFalse(owner.isWatched("Target"))
    }

    func testTheRouteCoversAStaticallySubscribedStoreFromTheStart() throws {
        let network = try GesSchemaSet(parsing: Self.source).network("Game").bind()
        let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: .plain)
        XCTAssertTrue(try client.changeRoute.subscribesStore("Unit", projection: ""))
        XCTAssertFalse(try client.changeRoute.subscribesStore("Drone", projection: ""))

        let loop = try connected(network)
        XCTAssertTrue(try loop.client.changeRoute.subscribesStore("Unit", projection: ""))
        XCTAssertFalse(try loop.server.changeRoute.subscribesStore("Unit", projection: ""), "The owner subscribes to none of its own stores.")
        loop.client.close("done")
        XCTAssertFalse(try loop.client.changeRoute.subscribesStore("Unit", projection: ""))
    }

    func testStoresAreFoundByTypeAndView() throws {
        let network = try GesSchemaSet(parsing: Self.views).network("Game").bind()
        let full = try XCTUnwrap(network.findStore("Workflow"))
        XCTAssertEqual(full.view.name, "Workflow")
        XCTAssertNil(full.projection)
        XCTAssertTrue(network.findStore("Workflow", "Workflow") === full)
        XCTAssertEqual(network.findStore("Workflow", "Archived")?.projection?.name, "Archived")
        XCTAssertEqual(network.findStore("Workflow", "Archived")?.index, full.index + 1)
        XCTAssertEqual(network.findStore("Workflow", "WorkflowPublic")?.index, full.index + 2)
        XCTAssertEqual(network.findStore("Note")?.projection?.name, "WorkflowPublic")
        XCTAssertNil(network.findStore("Note", "Workflow"))
        XCTAssertNil(network.findStore("Missing"))
        XCTAssertNil(network.findStore("Missing", "Workflow"))

        let source = Self.views.replacingOccurrences(of: "    as @Workflow\n", with: "").replacingOccurrences(of: "  client subscribes @Workflow\n", with: "")
        let unnamed = try GesSchemaSet(parsing: source).network("Game").bind()
        XCTAssertNil(unnamed.findStore("Workflow"), "Several views without the full state need a name.")
        XCTAssertNotNil(unnamed.findStore("Workflow", "WorkflowPublic"))
    }

    func testASourceServesEveryViewOfItsType() throws {
        let set = try GesSchemaSet(parsing: Self.views)
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let objects = Objects()
        objects.states[try GesHandle(typeName: "Workflow", id: .integer(1))] = .record(typeName: "Workflow", [("title", .text("A")), ("isArchived", .boolean(true))])
        try loop.server.own(type(set, "Workflow"), resolver: objects)
        var now: Int64 = 0
        try settle(loop, &now)

        // One call of own serves the static subscriptions of both views, in view order.
        XCTAssertEqual(drain(loop.client), ["store \(network.findStore("Workflow")!.index)", "store \(network.findStore("Workflow", "WorkflowPublic")!.index)"])
        XCTAssertTrue(try loop.client.changeRoute.subscribesStore("Workflow", projection: ""))
    }

    func testAStaticSubscriptionWaitsForTheOwnersSource() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        var now: Int64 = 0
        try settle(loop, &now)
        XCTAssertEqual(drain(loop.client), [])

        let objects = Objects()
        objects.states[try GesHandle(typeName: "Unit", id: .text("alpha"))] = .record(typeName: "Contact", [("label", .text("A"))])
        try loop.server.own(type(set, "Unit"), resolver: objects)
        try settle(loop, &now)

        XCTAssertEqual(drain(loop.client), ["store \(network.findStore("Unit")!.index)"])
        XCTAssertTrue(try loop.client.changeRoute.subscribesStore("Unit", projection: ""))
    }

    func testAStaticRefusalReachesTheReceivingHostsObserver() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let loop = try connected(set.network("Game").bind(), options { $0.maxSubscriptions = 0 })
        let observer = Refusals()
        let host = try GameEventScriptHost.makeBuilder().withChangeRoute(loop.client.changeRoute, for: type(set, "Unit")).withRuntimeObserver(observer).build()
        XCTAssertEqual(try host.start().state, .ready)
        loop.client.receivingHost = host
        let objects = Objects()
        objects.states[try GesHandle(typeName: "Unit", id: .text("alpha"))] = .record(typeName: "Contact", [("label", .text("A"))])
        try loop.server.own(type(set, "Unit"), resolver: objects)
        var now: Int64 = 0
        try settle(loop, &now)

        XCTAssertEqual(observer.seen, ["@Unit limit"])
        XCTAssertEqual(drain(loop.client), ["refused @Unit limit"])
        XCTAssertFalse(try loop.client.changeRoute.subscribesStore("Unit", projection: ""))
        XCTAssertFalse(host.refuseSubscription(try .forStore("Unit"), reason: .limit), "The host counted no static subscription.")
    }

    func testASubscriptionBeforeTheOwnersSourceWaitsForIt() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let drone = type(set, "Drone")
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        var now: Int64 = 0
        try settle(loop, &now)
        _ = drain(loop.client)

        XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
        try settle(loop, &now)
        XCTAssertEqual(drain(loop.client), [], "The subscription waits instead of being refused.")

        let objects = Objects()
        objects.states[try GesHandle(typeName: "Drone", id: .integer(7))] = .record(typeName: "Contact", [("label", .text("D"))])
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(objects, for: drone).build()
        XCTAssertEqual(try host.start().state, .ready)
        try loop.server.own(drone, resolver: objects, party: 0, host: host)
        XCTAssertTrue(host.isWatched("Drone"), "Own serves the waiting subscription.")
        try settle(loop, &now)

        XCTAssertEqual(drain(loop.client), ["store \(network.findStore("Drone")!.index)"])
    }

    func testAnUnsubscribeEndsAWaitingSubscription() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let drone = type(set, "Drone")
        let loop = try connected(set.network("Game").bind(), options { $0.maxSubscriptions = 1 })
        var now: Int64 = 0
        try settle(loop, &now)
        _ = drain(loop.client)

        XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
        XCTAssertTrue(try loop.client.changeRoute.subscribe(.forHandle(GesHandle(typeName: "Drone", id: .integer(7)), root: false)))
        try settle(loop, &now)
        XCTAssertEqual(drain(loop.client), ["refused @Drone:7 limit"], "Waiting subscriptions count toward the limit.")

        try loop.client.changeRoute.unsubscribe(drones())
        try settle(loop, &now)
        let objects = Objects()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(objects, for: drone).build()
        XCTAssertEqual(try host.start().state, .ready)
        try loop.server.own(drone, resolver: objects, party: 0, host: host)
        try settle(loop, &now)
        XCTAssertFalse(host.isWatched("Drone"))
        XCTAssertEqual(drain(loop.client), [])
    }

    func testAResetKeepsTheConnectionsOwnedSubscriptions() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let drone = type(set, "Drone")
        let objects = Objects()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(objects, for: drone).build()
        XCTAssertEqual(try host.start().state, .ready)
        let loop = try connected(set.network("Game").bind())
        try loop.server.own(drone, resolver: objects, party: 0, host: host)
        var now: Int64 = 0

        XCTAssertTrue(try loop.client.changeRoute.subscribe(drones()))
        try settle(loop, &now)
        XCTAssertTrue(host.isWatched("Drone"))

        try host.reset()
        XCTAssertTrue(host.isWatched("Drone"), "A reset keeps the holds of the connection.")

        try loop.client.changeRoute.unsubscribe(drones())
        try settle(loop, &now)
        XCTAssertFalse(host.isWatched("Drone"))
    }

    private func options(_ change: (inout GesNetworkOptions) -> Void) -> GesNetworkOptions {
        var options = GesNetworkOptions.plain
        change(&options)
        return options
    }

    private func type(_ set: GesSchemaSet, _ name: String) -> GesHandleType { set.handleTypes.first { $0.name == name }! }

    private func connected(_ network: GesBoundNetwork, _ options: GesNetworkOptions = .plain) throws -> GesNetworkSimulator {
        let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: options)
        let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: options)
        let loop = try GesNetworkSimulator(client: client, server: server, seed: 0, latencyMicroseconds: 1000, jitterMicroseconds: 0, lossPerMille: 0)
        var now: Int64 = 0
        while server.state != .awaitAccept && now < 10_000_000 {
            now += 1_000
            try loop.advance(now)
        }
        XCTAssertEqual(server.nextEvent().kind, .connecting)
        try server.accept()
        while client.state != .connected && now < 10_000_000 {
            now += 1_000
            try loop.advance(now)
        }
        XCTAssertEqual(client.nextEvent().kind, .connected)
        XCTAssertEqual(server.nextEvent().kind, .connected)
        return loop
    }

    private func settle(_ loop: GesNetworkSimulator, _ now: inout Int64) throws {
        for _ in 0..<400 {
            now += 10_000
            try loop.advance(now)
        }
    }

    private func drain(_ connection: GesNetworkConnection) -> [String] {
        var events: [String] = []
        while true {
            let next = connection.nextEvent()
            switch next.kind {
            case .none: return events
            case .storeUpdated: events.append("store \(next.route)")
            case .subscriptionRefused: events.append("refused \(next.subscription.map { "\($0)" } ?? "nil") \(next.refusal)")
            default: events.append("\(next.kind)")
            }
        }
    }

    // Records the refusals the host's observer hears.
    private final class Refusals: GesRuntimeObserver {
        var seen: [String] = []

        func subscriptionRefused(_ target: GesSubscriptionTarget, reason: GesSubscriptionRefusal) { seen.append("\(target) \(reason)") }
    }

    // An owner's objects by identity; counts how often its host told it that the watches changed.
    private final class Objects: GesHandleResolver {
        var states: [GesHandle: GesValue] = [:]
        private(set) var watchChanges = 0

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }

        func watchesChanged(_ host: GameEventScriptHost) throws { watchChanges += 1 }
    }
}
