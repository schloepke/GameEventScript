// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Network) import GameEventScriptRuntime
import XCTest

@testable import GameEventScriptNetwork

// Stores on a connection (specs/Network.md#stores): index and resolve requests, entries in full and as deltas, the
// receiver cache, sending state and the order of store frames before latest messages.
final class NetworkStoreTests: XCTestCase {
    private static let source = """
        schema :Composition as { name: :Text max 64, mass: :Number integer between 0 and 999 default 5, tags: :List(:Number integer between 0 and 9) max 4 }
        schema :Contact as { label: :Text max 16 }
        schema :Brain as { level: :Number integer between 0 and 9 }
        projection :UnitPublic of :Composition as { name, tags }
        handle @Unit of :Composition with id :Text max 64 versioned by hash(#ges)
        handle @Drone of :Composition with id :Number integer between 0 and 99 versioned by revision max 65535
        handle @Target of :Contact with id :Number integer between 0 and 65535
        handle @UnitSlot of :Contact attached to @Unit with part :Number integer between 0 and 15
        handle @Body of :Contact attached to @Drone
        handle @Stats of :Brain keyed by @Target with part :Number integer between 0 and 9 versioned by revision
        handle @Mind of :Brain keyed by @Target
        wire schema :World as { units: :List(@Unit(:UnitPublic)) max 8, fleet: :List(:List(@Drone) max 2) max 2, slots: :List(@UnitSlot) max 4, body: @Body, stats: :Map(@Stats → :Number integer between 0 and 9) max 4, mind: @Mind }
        wire schema :Tick as { units: :List(@Unit(:UnitPublic)) max 8 }
        wire schema :Order as { unit: @Unit, drone: @Drone~ }
        network :Game as {
          server sends :World reliable
          server publishes :Tick latest
          client sends :Order reliable
          server owns @Unit as :UnitPublic sending state
          server owns @Drone sending state
          server owns @Stats sending state
          server owns @Mind
          client owns @Target
        }
        """

    private func set() throws -> GesSchemaSet { try GesSchemaSet(parsing: Self.source) }

    private func type(_ set: GesSchemaSet, _ name: String) -> GesHandleType { set.handleTypes.first { $0.name == name }! }

    private func connected(_ network: GesBoundNetwork, _ options: GesNetworkOptions = .plain, lossPerMille: Int = 0, seed: Int64 = 0) throws -> GesNetworkSimulator {
        let client = try GesNetworkConnection.makeClient(network: network, token: Array("t".utf8), now: 0, options: options)
        let server = try GesNetworkConnection.makeServer(network: network, now: 0, options: options)
        let loop = try GesNetworkSimulator(client: client, server: server, seed: seed, latencyMicroseconds: 1000, jitterMicroseconds: 0, lossPerMille: lossPerMille)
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
            case .message: events.append("message \(next.route)")
            case .closed: events.append("closed \(next.code)")
            default: events.append("\(next.kind)")
            }
        }
    }

    private func composition(_ name: String, _ mass: Int64, _ tags: Int64...) -> GesValue {
        .record(typeName: "Composition", [("name", .text(name)), ("mass", .integer(mass)), ("tags", .list(tags.map { .integer($0) }))])
    }

    private func brain(_ level: Int64) -> GesValue { .record(typeName: "Brain", [("level", .integer(level))]) }

    // An owner's objects: states by identity in insertion order, with a revision for revision types; counts the resolve
    // calls. With answersUnchanged it answers unchanged when the held version is the current revision.
    private final class Objects: GesHandleResolver {
        var answersUnchanged = false
        private(set) var unchanged = 0
        var held: [String] = []
        private(set) var order: [GesHandle] = []
        private var states: [GesHandle: (state: GesValue, revision: Int64)] = [:]
        var hidden: [String] = []
        private(set) var calls = 0
        private(set) var projections: [GesSchema?] = []

        subscript(_ handle: GesHandle) -> (state: GesValue, revision: Int64)? {
            get { states[handle] }
            set {
                if newValue == nil {
                    order.removeAll { $0 == handle }
                } else if states[handle] == nil {
                    order.append(handle)
                }
                states[handle] = newValue
            }
        }

        func resolve(_ call: GesHandleResolveCall) throws {
            calls += 1
            projections.append(call.projection)
            let identity = call.handle
            held.append(call.heldVersion.integerValue.map { String($0) } ?? "-")
            if hidden.contains(identity.description) {
                try call.setNotVisible()
            } else if answersUnchanged, let current = states[identity], call.heldVersion.integerValue == current.revision {
                try call.setUnchanged()
                unchanged += 1
            } else if let entry = states[identity] {
                if call.handleType.name == "Drone" || call.handleType.name == "Stats" {
                    try call.setState(entry.state, version: .integer(entry.revision))
                } else {
                    try call.setState(entry.state)
                }
            } else {
                try call.setMissing()
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { order }
    }

    private func unit(_ id: String) throws -> GesHandle { try GesHandle(typeName: "Unit", id: .text(id)) }

    private func drone(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Drone", id: .integer(id)) }

    private func target(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Target", id: .integer(id)) }

    func testFetchSyncsTheIndexAndLoadsOnlyNewOrChangedEntries() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let objects = Objects()
        objects[try drone(1)] = (composition("alpha", 10, 1, 2), 1)
        objects[try drone(2)] = (composition("beta", 20), 1)
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: objects)
        var now: Int64 = 0

        XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
        try settle(loop, &now)
        let index = network.findStore("Drone")!.index
        XCTAssertEqual(drain(loop.client), ["store \(index)"])
        var store = try loop.client.store(drone)
        XCTAssertEqual(store.entries.count, 2)
        XCTAssertTrue(store[GesStore.entryId(try self.drone(1))]!.value.description.contains("alpha"))

        // A second fetch with one entry changed, one removed and one added requests only the changed and the new one.
        objects[try self.drone(1)] = (composition("alpha", 11, 1, 2), 2)
        objects[try self.drone(2)] = nil
        objects[try self.drone(3)] = (composition("gamma", 30, 3), 1)
        let calls = objects.calls
        XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
        try settle(loop, &now)
        // The index answer drops the removed entry at once; the requested entries follow.
        XCTAssertEqual(drain(loop.client), ["store \(index)", "store \(index)"])
        store = try loop.client.store(drone)
        XCTAssertEqual(store.entries.map(\.id), [GesStore.entryId(try self.drone(1)), GesStore.entryId(try self.drone(3))])
        XCTAssertTrue(store[GesStore.entryId(try self.drone(1))]!.value.description.contains("11"))
        // The index resolves both, the resolve request both again.
        XCTAssertEqual(objects.calls, calls + 4)
        XCTAssertEqual(loop.client.state, .connected)
    }

    func testTheOwnerEntryTableKeepsOnlyTheEntriesAReceiverHolds() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let objects = Objects()
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: objects)
        let store = network.findStore("Drone")!
        var now: Int64 = 0
        let tableCount = { loop.server.ownerShare!.entries(store, frameLimit: Int.max).count }

        // Entries removed one after another: the fetch after each removal lists none, and the table forgets it.
        for id in Int64(0)..<4 {
            objects[try self.drone(id)] = (composition("drone \(id)", id), 1)
            XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
            try settle(loop, &now)
            XCTAssertEqual(try loop.client.store(drone).entries.count, 1)
            XCTAssertEqual(tableCount(), 1)
            objects[try self.drone(id)] = nil
            XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
            try settle(loop, &now)
            XCTAssertTrue(try loop.client.store(drone).entries.isEmpty)
            XCTAssertEqual(tableCount(), 0)
        }

        // A receiver that resolves an entry holds it until its connection closes.
        objects[try self.drone(7)] = (composition("drone 7", 7), 1)
        XCTAssertEqual(try loop.client.resolve([try self.drone(7)]), .queued)
        try settle(loop, &now)
        XCTAssertEqual(tableCount(), 1)
        loop.server.close("")
        XCTAssertEqual(tableCount(), 0)
    }

    func testFetchListsOneModuleAndTheCacheHoldsTheProjection() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let objects = Objects()
        objects[try unit("fleet.alpha")] = (composition("alpha", 10, 1), 0)
        objects[try unit("fleet.beta")] = (composition("beta", 20), 0)
        objects[try unit("base.home")] = (composition("home", 30), 0)
        let unit = type(set, "Unit")
        try loop.server.own(unit, resolver: objects)
        var now: Int64 = 0

        XCTAssertEqual(try loop.client.fetch(unit, module: "fleet"), .queued)
        try settle(loop, &now)
        let store = try loop.client.store(unit)
        XCTAssertEqual(store.entries.map(\.id), [GesStore.entryId(try self.unit("fleet.alpha")), GesStore.entryId(try self.unit("fleet.beta"))])
        // The owner resolves the projection the route names; the cache holds it without the hidden field.
        XCTAssertTrue(objects.projections.allSatisfy { $0?.name == "UnitPublic" })
        let alpha = store[GesStore.entryId(try self.unit("fleet.alpha"))]!
        XCTAssertTrue(alpha.value.description.contains("alpha"))
        XCTAssertFalse(alpha.value.description.contains("mass"))
        XCTAssertTrue(store.contains(try self.unit("fleet.alpha")))
        XCTAssertFalse(store.contains(try self.unit("base.home")))
        XCTAssertThrowsError(try loop.client.fetch(unit, module: String(repeating: "m", count: 257)))
        XCTAssertThrowsError(try loop.server.fetch(unit, module: ""))
        XCTAssertThrowsError(try loop.client.own(unit, resolver: objects))
    }

    func testTheReceiverResolverAnswersMissingAndRequestsTheEntry() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let objects = Objects()
        objects[try drone(7)] = (.record(typeName: "Composition", [("name", .text("seven")), ("tags", .list([]))]), 3)
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: objects)
        let resolver = try loop.client.resolver(drone)
        XCTAssertTrue((resolver as AnyObject) === (try loop.client.resolver(drone) as AnyObject))
        let binding = GesHandleBinding(type: drone, resolver: resolver)
        var now: Int64 = 0

        XCTAssertTrue(try read(binding, drone, try self.drone(7)).state.isNothing)
        try settle(loop, &now)
        let state = try read(binding, drone, try self.drone(7))
        XCTAssertTrue(state.state.description.contains("seven"))
        // The default of a field the owner left out is part of the state.
        XCTAssertTrue(state.state.description.contains("5"))
        XCTAssertEqual(state.version.integerValue, 3)

        // An object the owner no longer shows leaves the cache.
        objects.hidden.append(try self.drone(7).description)
        XCTAssertEqual(try loop.client.resolve([try self.drone(7)]), .queued)
        try settle(loop, &now)
        XCTAssertTrue(try loop.client.store(drone).entries.isEmpty)
        XCTAssertEqual(loop.client.state, .connected)
    }

    func testTheOwnerPassesTheHeldVersionAndAnswersUnchangedWithoutResolving() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let objects = Objects()
        objects.answersUnchanged = true
        objects[try drone(1)] = (composition("alpha", 10, 1, 2), 1)
        objects[try drone(2)] = (composition("beta", 20), 1)
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: objects)
        var now: Int64 = 0

        XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
        try settle(loop, &now)
        XCTAssertEqual(objects.held, ["-", "-", "-", "-"])
        XCTAssertEqual(objects.unchanged, 0)

        // The owner passes the version of what the receiver holds; unchanged entries list the held content hash, and the
        // receiver requests only the changed one.
        objects[try self.drone(2)] = (composition("beta", 21), 2)
        objects.held.removeAll()
        XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
        try settle(loop, &now)
        XCTAssertEqual(objects.held, ["1", "1", "1"])
        XCTAssertEqual(objects.unchanged, 1)
        XCTAssertTrue(try loop.client.store(drone)[GesStore.entryId(try self.drone(2))]!.value.description.contains("21"))

        // A resolve request of an unchanged entry answers it unchanged; the receiver keeps its entry.
        _ = drain(loop.client)
        objects.held.removeAll()
        XCTAssertEqual(try loop.client.resolve([try self.drone(1), try self.drone(2)]), .queued)
        try settle(loop, &now)
        XCTAssertEqual(objects.held, ["1", "2"])
        XCTAssertEqual(objects.unchanged, 3)
        XCTAssertEqual(drain(loop.client), [])
        XCTAssertTrue(try loop.client.store(drone)[GesStore.entryId(try self.drone(1))]!.value.description.contains("alpha"))
        XCTAssertEqual(loop.client.state, .connected)
    }

    func testTheCacheResolverAnswersUnchangedForTheVersionItHolds() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let drones = Objects()
        drones[try drone(4)] = (composition("four", 4), 6)
        let units = Objects()
        units[try unit("u")] = (composition("unit", 1, 2), 0)
        let drone = type(set, "Drone")
        let unit = type(set, "Unit")
        try loop.server.own(drone, resolver: drones)
        try loop.server.own(unit, resolver: units)
        var now: Int64 = 0
        XCTAssertEqual(try loop.client.resolve([try self.drone(4), try self.unit("u")]), .queued)
        try settle(loop, &now)
        let droneBinding = GesHandleBinding(type: drone, resolver: try loop.client.resolver(drone))
        let unitBinding = GesHandleBinding(type: unit, resolver: try loop.client.resolver(unit))

        XCTAssertEqual(try answer(droneBinding, drone, try self.drone(4), .integer(6)), .unchanged)
        XCTAssertEqual(try answer(droneBinding, drone, try self.drone(4), .integer(5)), .state)
        // A hash type holds its content hash, the version its answer carries.
        let view = set.schemas.first { $0.name == "UnitPublic" }!
        let unitState = try read(unitBinding, unit, try self.unit("u"), view)
        XCTAssertEqual(try answer(unitBinding, unit, try self.unit("u"), unitState.version, view), .unchanged)
        XCTAssertEqual(try answer(unitBinding, unit, try self.unit("u"), .bytes([UInt8](repeating: 0, count: 32)), view), .state)
    }

    private func answer(_ binding: GesHandleBinding, _ type: GesHandleType, _ handle: GesHandle, _ held: GesValue, _ projection: GesSchema? = nil) throws -> GesHandleResolveCall.AnswerKind {
        let batch = GesHandleResolveBatch()
        defer { batch.end() }
        _ = batch.add(handle, type, projection, 0, heldVersion: held)
        try GesHandleStates.resolveMany(binding, batch)
        return batch[0].answer
    }

    private func read(_ binding: GesHandleBinding, _ type: GesHandleType, _ handle: GesHandle, _ projection: GesSchema? = nil) throws -> GesHandleState {
        let batch = GesHandleResolveBatch()
        defer { batch.end() }
        _ = batch.add(handle, type, projection, 0)
        try GesHandleStates.resolveMany(binding, batch)
        return try GesHandleStates.check(type, batch[0], modelChecks: false)
    }

    private func world(_ body: GesHandle, _ drones: Int64...) throws -> GesValue {
        .record(
            typeName: "World",
            [
                ("units", .list([.handle(try unit("fleet.alpha"))])),
                ("fleet", .list([.list(try drones.map { .handle(try drone($0)) }), .list([])])),
                ("slots", .list([.handle(try GesHandle(typeName: "UnitSlot", attachedTo: try unit("fleet.alpha"), part: .integer(2)))])),
                ("body", .handle(body)),
                ("stats", try .map(keyValues: [.handle(try GesHandle(typeName: "Stats", keyedBy: try target(4), part: .integer(1)))], values: [.integer(3)])),
                ("mind", .handle(try GesHandle(typeName: "Mind", keyedBy: try target(4)))),
            ]
        )
    }

    func testSendingStateSendsTheEntriesTheReceiverLacksBeforeTheMessage() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let units = Objects()
        units[try unit("fleet.alpha")] = (composition("alpha", 10, 1), 0)
        let drones = Objects()
        drones[try drone(1)] = (composition("one", 1), 1)
        drones[try drone(2)] = (composition("two", 2), 1)
        let stats = Objects()
        stats[try GesHandle(typeName: "Stats", keyedBy: try target(4), part: .integer(1))] = (brain(6), 2)
        let minds = Objects()
        minds[try GesHandle(typeName: "Mind", keyedBy: try target(4))] = (brain(1), 0)
        try loop.server.own(type(set, "Unit"), resolver: units)
        try loop.server.own(type(set, "Drone"), resolver: drones)
        try loop.server.own(type(set, "Stats"), resolver: stats)
        try loop.server.own(type(set, "Mind"), resolver: minds)
        let root = network.roots[0]
        var now: Int64 = 0

        // Attached and keyed handles with and without a part, nested bounded lists and a handle-keyed Map travel.
        let world = try world(try GesHandle(typeName: "Body", attachedTo: try drone(1)), 1, 2)
        let payload = try GesSchemaValues.encode(root, world)
        XCTAssertEqual(loop.server.send(route: 0, payload: payload), .queued)
        try settle(loop, &now)
        let events = drain(loop.client)

        func store(_ name: String) -> String { "store \(network.findStore(name)!.index)" }

        // Every store event comes before the message; @Mind does not send state.
        XCTAssertEqual(events.sorted(), [store("Unit"), store("Drone"), store("Stats"), "message 0"].sorted())
        XCTAssertEqual(events.last, "message 0")
        XCTAssertEqual(try loop.client.store(type(set, "Drone")).entries.count, 2)
        XCTAssertEqual(try loop.client.store(type(set, "Stats")).entries.count, 1)
        XCTAssertTrue(try loop.client.store(type(set, "Mind")).entries.isEmpty)

        // The same value again sends no entries; a changed object sends its entry alone.
        XCTAssertEqual(loop.server.send(route: 0, payload: payload), .queued)
        try settle(loop, &now)
        XCTAssertEqual(drain(loop.client), ["message 0"])
        drones[try drone(2)] = (composition("two", 22), 2)
        XCTAssertEqual(loop.server.send(route: 0, payload: payload), .queued)
        try settle(loop, &now)
        XCTAssertEqual(drain(loop.client), [store("Drone"), "message 0"])
        XCTAssertTrue(try loop.client.store(type(set, "Drone"))[GesStore.entryId(try drone(2))]!.value.description.contains("22"))
    }

    func testTheDerivedSendQueueHoldsTheLargestMessageWithTheStateOfOneEntry() throws {
        // Message and store frame each exceed half the default send queue; the derived limit holds both together.
        let set = try GesSchemaSet(
            parsing: """
                schema :Big as { text: :Text max 600000 }
                handle @Item of :Big with id :Number integer between 0 and 99
                wire schema :Carry as { text: :Text max 600000, item: @Item }
                network :Large as {
                  server sends :Carry reliable
                  server owns @Item sending state
                }
                """
        )
        let network = try set.network("Large").bind()
        let loop = try connected(network)
        let items = Objects()
        let text = String(repeating: "x", count: 600000)
        let item = try GesHandle(typeName: "Item", id: .integer(1))
        items[item] = (.record(typeName: "Big", [("text", .text(text))]), 0)
        try loop.server.own(type(set, "Item"), resolver: items)
        let payload = try GesSchemaValues.encode(network.roots[0], .record(typeName: "Carry", [("text", .text(text)), ("item", .handle(item))]))
        XCTAssertEqual(loop.server.send(route: 0, payload: payload), .queued)
        var now: Int64 = 0
        try settle(loop, &now)
        XCTAssertEqual(drain(loop.client), ["store \(network.findStore("Item")!.index)", "message 0"])
    }

    func testANetworkBindsAfterItsSchemaSetIsGone() throws {
        let set = try set()
        let expected = try set.network("Game").bind()
        let network = try self.set().network("Game")
        let bound = try network.bind()
        XCTAssertEqual(bound.canonicalForm, expected.canonicalForm)
        XCTAssertEqual(bound.stores.map(\.type.name), expected.stores.map(\.type.name))
    }

    func testTheWireCarriesEveryHandleFormUnchanged() throws {
        let network = try set().network("Game").bind()
        let root = network.roots[0]
        for world in [try world(try GesHandle(typeName: "Body", attachedTo: try drone(1)), 1, 2), try world(try GesHandle(typeName: "Body", attachedTo: try drone(99)))] {
            let payload = try GesSchemaValues.encode(root, world)
            let decoded = try GesSchemaValues.decode(root, payload).value
            XCTAssertEqual(decoded.description, world.description)
            XCTAssertEqual(try GesSchemaValues.encode(root, decoded), payload)
        }
    }

    func testAStateNeverArrivesAfterTheLatestMessageThatNamesIt() throws {
        for seed: Int64 in 1...8 {
            let set = try set()
            let network = try set.network("Game").bind()
            var datagram = GesNetworkOptions.plain
            datagram.transport = .datagram
            let loop = try connected(network, datagram, lossPerMille: 300, seed: seed)
            let units = Objects()
            try loop.server.own(type(set, "Unit"), resolver: units)
            try loop.server.subscribe(route: 1)
            var seen = Set<String>()
            var now: Int64 = 10_000_000
            var checkedMessages = 0
            for round in 0..<20 {
                let id = "fleet.u\(round)"
                units[try unit(id)] = (composition(id, Int64(round)), 0)
                let tick = GesValue.record(typeName: "Tick", [("units", .list([.handle(try unit(id))]))])
                XCTAssertEqual(loop.server.publish(route: 1, payload: try GesSchemaValues.encode(network.roots[1], tick)), .queued)
                for _ in 0..<20 {
                    now += 5_000
                    try loop.advance(now)
                }
                while true {
                    let next = loop.client.nextEvent()
                    if next.kind == .none { break }
                    if next.kind != .message { continue }
                    checkedMessages += 1
                    let named = try GesSchemaValues.decode(network.roots[1], Array(next.payload)).value.description
                    for entry in try loop.client.store(type(set, "Unit")).entries { seen.insert(entry.id) }
                    XCTAssertTrue(seen.contains { named.contains($0[$0.index(after: $0.firstIndex(of: ".")!)...]) }, "seed \(seed): \(named)")
                }
            }

            XCTAssertEqual(loop.client.state, .connected, "seed \(seed)")
            XCTAssertGreaterThan(checkedMessages, 0, "seed \(seed)")
        }
    }

    func testAReceiverStoreBeyondItsLimitClosesTheConnection() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        var options = GesNetworkOptions.plain
        options.maxStoreBytes = 64
        let loop = try connected(network, options)
        let drones = Objects()
        for id in 0..<20 { drones[try drone(Int64(id))] = (composition("drone number \(id)", Int64(id)), 1) }
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: drones)
        var now: Int64 = 0
        XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
        try settle(loop, &now)
        XCTAssertTrue(drain(loop.client).contains("closed network.queueFull"))
    }

    private final class Waiter: GesHandleWaiter {
        private(set) var arrivals = 0

        func arrived() { arrivals += 1 }
    }

    // Asks the resolver for the current answer of one handle, as a host does for a resolved parameter.
    private func current(_ resolver: any GesHandleResolver, _ type: GesHandleType, _ handle: GesHandle, _ waiter: Waiter, _ repeated: Bool) throws -> GesHandleResolveCall.AnswerKind {
        let batch = GesHandleResolveBatch()
        defer { batch.end() }
        let call = batch.add(handle, type, nil, 0)
        if repeated { call.markRepeated() }
        try resolver.resolveCurrent(batch, waiter: waiter)
        return call.answer
    }

    func testTheCacheResolverWaitsForWhatIsNotCurrentAndAnswersFromTheCacheOtherwise() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let handle = try GesHandle(typeName: "Mind", keyedBy: try target(4))
        let minds = Objects()
        minds[handle] = (brain(3), 0)
        let drones = Objects()
        drones[try drone(2)] = (composition("two", 2), 4)
        let mind = type(set, "Mind")
        let drone = type(set, "Drone")
        try loop.server.own(mind, resolver: minds)
        try loop.server.own(drone, resolver: drones)
        let mindResolver = try loop.client.resolver(mind)
        let droneResolver = try loop.client.resolver(drone)
        XCTAssertEqual(mindResolver.authority, .cache)
        let waiter = Waiter()
        var now: Int64 = 0

        // A store without sending state is asked; the waiter hears of the answer, and the repeated ask takes it.
        XCTAssertEqual(try current(mindResolver, mind, handle, waiter, false), .pending)
        XCTAssertEqual(try current(mindResolver, mind, handle, waiter, false), .pending)
        try settle(loop, &now)
        XCTAssertEqual(waiter.arrivals, 1)
        XCTAssertEqual(try current(mindResolver, mind, handle, waiter, true), .state)
        XCTAssertEqual(try mindResolver.contains(handle), true)

        // A later message asks again even though the cache holds the entry.
        XCTAssertEqual(try current(mindResolver, mind, handle, waiter, false), .pending)
        try settle(loop, &now)
        XCTAssertEqual(waiter.arrivals, 2)

        // A store with sending state already sent what the message names: its cache answers at once, missing included.
        XCTAssertEqual(try current(droneResolver, drone, try self.drone(2), waiter, false), .missing)
        XCTAssertEqual(try loop.client.resolve([try self.drone(2)]), .queued)
        try settle(loop, &now)
        XCTAssertEqual(try current(droneResolver, drone, try self.drone(2), waiter, false), .state)
        XCTAssertEqual(try droneResolver.contains(try GesHandle(typeName: "Drone", id: .integer(2), version: .integer(4))), true)
        XCTAssertEqual(try droneResolver.contains(try GesHandle(typeName: "Drone", id: .integer(2), version: .integer(5))), false)

        // A closed connection answers from the cache and wakes every waiter.
        XCTAssertEqual(try current(mindResolver, mind, handle, waiter, false), .pending)
        loop.client.close("")
        XCTAssertEqual(waiter.arrivals, 3)
        XCTAssertEqual(try current(mindResolver, mind, handle, waiter, true), .state)
    }

    func testAConnectionThePeerClosesWakesEveryWaiter() throws {
        let set = try set()
        let loop = try connected(try set.network("Game").bind())
        let mind = type(set, "Mind")
        let minds = Objects()
        try loop.server.own(mind, resolver: minds)
        let resolver = try loop.client.resolver(mind)
        let waiter = Waiter()
        var now: Int64 = 0
        let handle = try GesHandle(typeName: "Mind", keyedBy: try target(4))
        XCTAssertEqual(try current(resolver, mind, handle, waiter, false), .pending)
        loop.server.close("done")
        try settle(loop, &now)
        XCTAssertEqual(loop.client.state, .closed)
        XCTAssertEqual(waiter.arrivals, 1)
        XCTAssertEqual(try current(resolver, mind, handle, waiter, true), .missing)
    }

    func testAResolvedArgumentWaitsForItsRequestWhileTheSendQueueIsFull() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        var options = GesNetworkOptions.plain
        options.maxFramesPerSecond = 1_000_000
        let loop = try connected(network, options)
        let handle = try GesHandle(typeName: "Mind", keyedBy: try target(4))
        let minds = Objects()
        minds[handle] = (brain(2), 0)
        let mind = type(set, "Mind")
        try loop.server.own(mind, resolver: minds)
        let resolver = try loop.client.resolver(mind)
        let waiter = Waiter()
        var now: Int64 = 0
        XCTAssertEqual(try current(resolver, mind, handle, waiter, false), .pending)
        try settle(loop, &now)
        XCTAssertEqual(try current(resolver, mind, handle, waiter, true), .state)

        // The owner changes the entry while the client's send queue holds its largest number of messages: the request
        // cannot be sent, so the cached state is not current and the call waits.
        minds[handle] = (brain(3), 0)
        while loop.client.send(route: 2, payload: [0]) == .queued {}
        XCTAssertEqual(try current(resolver, mind, handle, waiter, false), .pending)
        XCTAssertEqual(try current(resolver, mind, handle, waiter, true), .pending)
        XCTAssertEqual(waiter.arrivals, 1)

        // Once the queue has room the request goes out, and the answer that arrives is the current one.
        var step = 0
        while step < 2000 && waiter.arrivals == 1 {
            step += 1
            now += 10_000
            try loop.advance(now)
            while loop.server.nextEvent().kind != .none {}
        }

        XCTAssertEqual(waiter.arrivals, 2)
        XCTAssertEqual(try current(resolver, mind, handle, waiter, true), .state)
        XCTAssertTrue(try loop.client.store(mind)[GesStore.entryId(handle)]!.value.description.contains("level: 3"))
    }

    func testAFullCacheEvictsTheLeastRecentlyUsedEntriesAndTheOwnerForgetsThem() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        var options = GesNetworkOptions.plain
        options.maxStoreBytes = 25
        let loop = try connected(network, options)
        let drones = Objects()
        for id in 0..<3 { drones[try self.drone(Int64(id))] = (composition("drone \(id)", Int64(id)), 1) }
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: drones)
        let resolver = try loop.client.resolver(drone)
        let binding = GesHandleBinding(type: drone, resolver: resolver)
        var now: Int64 = 0
        let link = loop.server.storeLinks[network.findStore("Drone")!.index]

        XCTAssertEqual(try loop.client.resolve([try self.drone(0)]), .queued)
        try settle(loop, &now)
        XCTAssertEqual(try loop.client.resolve([try self.drone(1)]), .queued)
        try settle(loop, &now)
        XCTAssertEqual(try loop.client.store(drone).entries.count, 2)
        // Each entry takes 10 bytes, so a third exceeds the limit. Reading drone 0 makes drone 1 the least recently used entry.
        XCTAssertFalse(try read(binding, drone, try self.drone(0)).state.isNothing)
        XCTAssertEqual(link.held.count, 2)

        XCTAssertEqual(try loop.client.resolve([try self.drone(2)]), .queued)
        try settle(loop, &now)
        XCTAssertEqual(loop.client.state, .connected)
        let cached = try loop.client.store(drone).entries.map { $0.handle.withView(.nothing, "") }
        XCTAssertEqual(Set(cached), Set([try self.drone(0), try self.drone(2)]))
        XCTAssertEqual(cached.count, 2)
        XCTAssertEqual(link.held.count, 2)
        let evicted = GesStore.entryId(try self.drone(1))
        XCTAssertFalse(link.held.values.contains { $0.slot.id.text == evicted })
        // The owner entry table forgets the evicted entry with the last connection that held it.
        XCTAssertEqual(loop.server.ownerShare!.entries(network.findStore("Drone")!, frameLimit: Int.max).count, 2)

        // The owner sends a forgotten entry in full again.
        XCTAssertTrue(try read(binding, drone, try self.drone(1)).state.isNothing)
        try settle(loop, &now)
        XCTAssertEqual(loop.client.state, .connected)
        XCTAssertTrue(try read(binding, drone, try self.drone(1)).state.description.contains("drone 1"))
    }

    func testAnOwnerWithoutAResolverAnswersAnEmptyIndex() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let drone = type(set, "Drone")
        var now: Int64 = 0
        XCTAssertEqual(try loop.client.fetch(drone, module: ""), .queued)
        XCTAssertEqual(try loop.client.resolve([try self.drone(1)]), .queued)
        try settle(loop, &now)
        let events = drain(loop.client)
        let expected = "store \(network.findStore("Drone")!.index)"
        XCTAssertTrue(!events.isEmpty && events.allSatisfy { $0 == expected }, events.joined(separator: ", "))
        XCTAssertTrue(try loop.client.store(drone).entries.isEmpty)
    }

    func testAFailingOwnerResolverClosesWithStoreFailed() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        let drone = type(set, "Drone")
        try loop.server.own(drone, resolver: Failing())
        var now: Int64 = 0
        XCTAssertEqual(try loop.client.resolve([try self.drone(1)]), .queued)
        try settle(loop, &now)
        // The owner keeps the resolver's error as its local cause; the peer receives only the type name.
        XCTAssertTrue(closes(loop.server).contains("network.storeFailed local \"Drone\" runtime.handleResolveFailed: The resolver of @Drone failed. Broken()"))
        XCTAssertTrue(closes(loop.client).contains("network.storeFailed peer \"Drone\" "))
    }

    func testAVersionForATypeWithoutVersionsFailsTheStoreWithItsCause() throws {
        let set = try set()
        let network = try set.network("Game").bind()
        let loop = try connected(network)
        try loop.server.own(type(set, "Mind"), resolver: Versioning(state: brain(1)))
        var now: Int64 = 0
        XCTAssertEqual(try loop.client.resolve([try GesHandle(typeName: "Mind", keyedBy: try target(4))]), .queued)
        try settle(loop, &now)
        let server = closes(loop.server)
        XCTAssertTrue(server.contains("network.storeFailed local \"Mind\" runtime.handleResolveFailed: The resolver of @Mind failed. invalidArgument(\"@Mind has no version.\")"), server.joined(separator: ", "))
        XCTAssertTrue(closes(loop.client).contains("network.storeFailed peer \"Mind\" "))
    }

    /// The closed events of a connection as code, side, detail and cause.
    private func closes(_ connection: GesNetworkConnection) -> [String] {
        var closes: [String] = []
        while true {
            let next = connection.nextEvent()
            if next.kind == .none { return closes }
            if next.kind == .closed { closes.append("\(next.code) \(next.byPeer ? "peer" : "local") \"\(next.detail)\" \(next.cause)") }
        }
    }

    func testTheOwningSideNeedsAnAuthoritativeSource() throws {
        let set = try set()
        let loop = try connected(try set.network("Game").bind())
        let drone = type(set, "Drone")
        XCTAssertThrowsError(try loop.server.own(drone, resolver: Cached())) { error in
            guard case .invalidArgument = error as? GesApiError else { return XCTFail("Expected invalidArgument, got \(error)") }
        }
        try loop.server.own(drone, resolver: Failing())
    }

    private final class Cached: GesHandleResolver {
        var authority: GesHandleAuthority { .cache }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setMissing() }
    }

    private struct Broken: Error {}

    private final class Failing: GesHandleResolver {
        func resolve(_ call: GesHandleResolveCall) throws { throw Broken() }
    }

    /// Answers a type without versions with a revision, which the call rejects.
    private final class Versioning: GesHandleResolver {
        let state: GesValue

        init(state: GesValue) { self.state = state }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(state, version: .integer(1)) }
    }
}
