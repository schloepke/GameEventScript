// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

// What the wire cannot show of a handle type with several views (specs/Network.md#owns-blocks): the calls the one resolver
// answers for all of them, and how the receiver's API and its one resolver choose a view. The frames themselves belong to the
// conformance suite network/views. Mirrors the C# tests (GesNetworkViewTests).
final class NetworkViewTests: XCTestCase {
    private static let source = """
        schema :Flow as { title: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }
        projection :FlowPublic of :Flow as { title }
        projection :FlowTitle of :FlowPublic as { title }
        projection :OldFlow of :Flow as { title, owner } where archived
        projection :NewFlow of :Flow as { title } where not archived
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Hidden of :Flow with id :Number integer between 0 and 999 versioned by revision
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Desk as {
          party viewer: :Number integer between 0 and 99
          server sends :Note reliable
          server owns @Flow {
            as @Flow visible where owner = party.viewer
            as :FlowPublic
            as :OldFlow
          }
          server owns @Hidden {
            as :FlowPublic
            as :OldFlow
          }
        }
        """

    func testOneResolveAnswersEveryViewOfAGroup() throws {
        let desk = try Desk(Self.source, [1, 1, 2])
        for id in 0..<3 { try desk.flows.set(id, owner: 1, archived: id == 0) }
        for client in desk.clients {
            XCTAssertTrue(try client.changeRoute.subscribe(.forStore("Flow")))
            XCTAssertTrue(try client.changeRoute.subscribe(.forStore("Flow", projection: "FlowPublic")))
            XCTAssertTrue(try client.changeRoute.subscribe(.forStore("Flow", projection: "OldFlow")))
        }

        try desk.settle()
        XCTAssertEqual(try counts(desk, desk.clients[0]), [3, 3, 1])
        XCTAssertEqual(try counts(desk, desk.clients[2]), [0, 3, 1])
        for client in desk.clients { _ = drain(client) }

        // Flow 1 enters the filtered view: two groups, one call each for the full state, without a held version.
        desk.flows.calls.removeAll()
        try desk.flows.set(1, owner: 1, archived: true)
        try desk.push(1)
        XCTAssertEqual(desk.flows.calls, ["full", "full"])
        try desk.settle()
        XCTAssertEqual(drain(desk.clients[0]), ["storeUpdated 0", "storeUpdated 2"])
        XCTAssertEqual(drain(desk.clients[2]), ["storeUpdated 2"])
        XCTAssertEqual(try counts(desk, desk.clients[1]), [3, 3, 2])

        // A party change resolves each entry once for the three views.
        desk.flows.calls.removeAll()
        try desk.servers[2].setParty(try GesValue(literal: "[viewer: 1]"))
        XCTAssertEqual(desk.flows.calls.count, 3)
        try desk.settle()
        XCTAssertEqual(drain(desk.clients[2]), ["storeUpdated 0"])
        XCTAssertEqual(try counts(desk, desk.clients[2]), [3, 3, 2])
    }

    func testAPushedViewWithoutChangesOfItsFieldsSendsNothing() throws {
        let desk = try Desk(Self.source, [1])
        try desk.flows.set(1, owner: 1, archived: false)
        XCTAssertTrue(try desk.clients[0].changeRoute.subscribe(.forHandle(flow(1), root: false, projection: "FlowPublic")))
        try desk.settle()
        _ = drain(desk.clients[0])
        let table = desk.servers[0].ownerShare!.entries(desk.network.findStore("Flow", "OldFlow")!, frameLimit: Int(Int32.max))

        try desk.flows.set(1, owner: 2, archived: false)
        try desk.push(1)
        try desk.settle()
        XCTAssertEqual(drain(desk.clients[0]), [])
        XCTAssertEqual(try desk.clients[0].store(desk.type, projection: "FlowPublic")["1"]?.handle.version.isNothing, true)
        XCTAssertEqual(table.count, 0, "A view nobody subscribes to keeps no entry.")
    }

    func testTheResolverReadsTheViewTheHandleReads() throws {
        let desk = try Desk(Self.source, [1])
        try desk.flows.set(1, owner: 1, archived: true)
        let client = desk.clients[0]
        _ = try client.resolve([flow(1)], projection: "FlowPublic")
        try desk.settle()
        let resolver = try client.resolver(desk.type)
        XCTAssertTrue(try client.resolver(desk.type) as AnyObject === resolver as AnyObject)

        func ask(_ projection: String) throws -> GesHandleResolveCall.AnswerKind {
            let batch = GesHandleResolveBatch()
            let call = batch.add(try flow(1), desk.type, projection.isEmpty ? nil : try desk.set.schema(projection), 0)
            defer { batch.end() }
            try resolver.resolve(call)
            return call.answer
        }

        // The narrower unfiltered projection reads the public view; the full state and the filtered view have caches of their own.
        XCTAssertEqual(try ask("FlowPublic"), .state)
        XCTAssertEqual(try ask("FlowTitle"), .state)
        XCTAssertEqual(try ask(""), .missing)
        XCTAssertEqual(try ask("OldFlow"), .missing)
        XCTAssertEqual(try ask("NewFlow"), .notVisible)
        XCTAssertEqual(try resolver.contains(flow(1).withProjection("FlowTitle")), true)
        XCTAssertEqual(try resolver.contains(flow(1)), false)
        XCTAssertEqual(try resolver.contains(flow(1).withProjection("NewFlow")), false)
        // The misses were requested in their own views.
        try desk.settle()
        XCTAssertEqual(try ask(""), .state)
        XCTAssertEqual(try ask("OldFlow"), .state)
    }

    func testAHeldMessageWaitsForTheViewsItsHandlesRead() throws {
        let desk = try Desk(Self.source, [1])
        try desk.flows.set(1, owner: 1, archived: true)
        let resolver = try desk.clients[0].resolver(desk.type)
        let waiter = Waiter()

        func ask(repeated: Bool) throws -> [GesHandleResolveCall.AnswerKind] {
            let batch = GesHandleResolveBatch()
            defer { batch.end() }
            for projection in ["FlowTitle", "OldFlow", "NewFlow"] {
                let call = batch.add(try flow(1), desk.type, try desk.set.schema(projection), 0)
                if repeated { call.markRepeated() }
            }
            try resolver.resolveCurrent(batch, waiter: waiter)
            return (0..<batch.count).map { batch[$0].answer }
        }

        XCTAssertEqual(try ask(repeated: false), [.pending, .pending, .notVisible])
        try desk.settle()
        XCTAssertEqual(waiter.arrivals, 2)
        XCTAssertEqual(try ask(repeated: true), [.state, .state, .notVisible])
    }

    func testAViewTheNetworkDoesNotListIsRefusedWithoutAFrame() throws {
        let desk = try Desk(Self.source, [1])
        let client = desk.clients[0]
        let hidden = desk.set.handleTypes.first { $0.name == "Hidden" }!
        let queued = client.queuedSendBytes
        let targets: [GesSubscriptionTarget] = [
            try .forStore("Flow", projection: "NewFlow"),
            try .forHandle(flow(1), root: false, projection: "FlowTitle"),
            try .forStore("Hidden"),
            try .forStore("Hidden", projection: "Flow"),
        ]
        for target in targets {
            XCTAssertFalse(try client.changeRoute.subscribe(target))
            let refused = client.nextEvent()
            XCTAssertEqual(refused.kind, .subscriptionRefused)
            XCTAssertEqual(refused.subscription, target)
            XCTAssertEqual(refused.refusal, .notShared)
            XCTAssertEqual(refused.route, -1)
            try client.changeRoute.unsubscribe(target)
        }

        XCTAssertEqual(client.queuedSendBytes, queued)
        XCTAssertThrowsError(try client.store(desk.type, projection: "NewFlow"))
        XCTAssertThrowsError(try client.store(hidden))
        XCTAssertThrowsError(try client.fetch(hidden, module: ""))
        XCTAssertThrowsError(try client.resolve([flow(1)], projection: "NewFlow"))
        XCTAssertNoThrow(try client.store(hidden, projection: "OldFlow"))
        XCTAssertTrue(try client.store(desk.type) === client.store(desk.type, projection: "Flow"))
        // The state schema names the full state; an owner has no cache of either.
        XCTAssertThrowsError(try desk.servers[0].store(desk.type, projection: "Flow"))
        XCTAssertThrowsError(try client.own(hidden, resolver: desk.flows))
        XCTAssertNil(try client.resolver(hidden).handles(root: nil))
    }

    private func flow(_ id: Int) throws -> GesHandle { try GesHandle(typeName: "Flow", id: .integer(Int64(id))) }

    private func counts(_ desk: Desk, _ client: GesNetworkConnection) throws -> [Int] {
        try ["", "FlowPublic", "OldFlow"].map { try client.store(desk.type, projection: $0).entries.count }
    }

    private final class Waiter: GesHandleWaiter {
        private(set) var arrivals = 0

        func arrived() { arrivals += 1 }
    }
}

private func drain(_ connection: GesNetworkConnection) -> [String] {
    var events: [String] = []
    while true {
        let next = connection.nextEvent()
        if next.kind == .none { return events }
        events.append("\(next.kind) \(next.route)")
    }
}

// One server end's connections over their clients, one per viewer, with one resolver for every view of @Flow.
private final class Desk {
    let set: GesSchemaSet
    let network: GesBoundNetwork
    let type: GesHandleType
    let flows = Flows()
    private(set) var servers: [GesNetworkConnection] = []
    private(set) var clients: [GesNetworkConnection] = []
    private var loops: [GesNetworkSimulator] = []
    private var now: Int64 = 0

    init(_ source: String, _ viewers: [Int]) throws {
        set = try GesSchemaSet(parsing: source)
        network = try set.network("Desk").bind()
        type = set.handleTypes.first { $0.name == "Flow" }!
        let share = GesNetworkOwnerShare()
        for viewer in viewers {
            let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: .plain)
            let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: .plain)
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
            try server.own(type, resolver: flows)
            loops.append(loop)
            servers.append(server)
            clients.append(client)
            now = max(now, time)
        }
        try settle()
        for client in clients { _ = drain(client) }
    }

    func push(_ id: Int) throws { GesNetworkConnection.pushRound(servers, "Flow", [], [try GesHandle(typeName: "Flow", id: .integer(Int64(id)))], []) }

    func settle() throws {
        for _ in 0..<100 {
            now += 10_000
            for loop in loops { try loop.advance(now) }
        }
    }
}

// The owner's flows by id with their revision; notes the projection and a held version of each call.
private final class Flows: GesHandleResolver {
    private var states: [GesHandle: (state: GesValue, revision: Int64)] = [:]
    private var revision: Int64 = 0
    var calls: [String] = []

    func set(_ id: Int, owner: Int, archived: Bool) throws {
        revision += 1
        let state = try GesValue(literal: ":Record(\"Flow\", [title: \"flow \(id)\", owner: \(owner), archived: \(archived)])")
        states[try GesHandle(typeName: "Flow", id: .integer(Int64(id)))] = (state, revision)
    }

    func resolve(_ call: GesHandleResolveCall) throws {
        calls.append((call.projection?.name ?? "full") + (call.heldVersion.isNothing ? "" : " held"))
        if let entry = states[call.handle] { try call.setState(entry.state, version: .integer(entry.revision)) } else { try call.setMissing() }
    }

    func handles(root: GesHandle?) throws -> [GesHandle]? { Array(states.keys) }
}
