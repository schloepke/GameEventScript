// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

// The generic server of docs/guide/Network.md#11-generic-servers: a registry of command handlers over the model protocol, the
// session steps, a party and the stores, over two networks it knows nothing about (specs/Network.md#decoded-messages). It
// uses no generated wire code. Mirrors the C# tests (GesGenericServerTests).
final class GenericServerTests: XCTestCase {
    // The wire form of the messages of sensed.gess, whose model has no bounds.
    private static let scan = """
        tags :SensorFamily as (#proximity, #radar, #passive, #field)
        handle @Target with id :Number integer between 0 and 2_147_483_647
        schema :SensorContact as {
          family: :SensorFamily
          class: :Tag(#ultrasonic, #lidar, #search, #tracking)
          part: :Text max 32
          time: :Quantity(s)
          bearing: :Quantity(°)
          kind: :Tag max 16
          strength: :Number
          tracked: :Boolean
          change: :Tag(#entered, #left, #moved) optional
          range: :Quantity(m) optional
          position: :Point(m) optional
          elevation: :Quantity(°) optional
          level: :Quantity(dB) optional
          revision: :Number integer optional
          label: :Text max 32 optional
          target: @Target optional
        }
        message Sensed(part: :Text max 32, contact: :SensorContact)
        wire messages SensedEvents as (Sensed)

        schema :TrackState as { name: :Text max 16, open: :Boolean }
        handle @Track of :TrackState with id :Number integer between 0 and 99

        network :Scan as {
          party operator: :Boolean
          client sends SensedEvents reliable
          server owns @Track accepting changes from client visible where open or party.operator
        }
        """

    // Beside sets.gess: the route carries a set with parameters, whose message is the envelope.
    private static let fleet = """
        schema :HangarState as { name: :Text max 16, open: :Boolean }
        handle @Hangar of :HangarState with id :Number integer between 0 and 99

        network :Fleet as {
          party rank: :Number integer between 0 and 9
          client sends DroneCommands reliable
          server owns @Hangar accepting changes from client visible where open or party.rank > 5
        }
        """

    // The library: what it serves is registered, the network and the accounts come from the application.
    private final class GenericServer {
        private let end: GesNetworkServerEnd
        private let account: (String) -> GesValue?
        private var commands: [String: (GameEventScriptMessage, Int) throws -> Void] = [:]
        private var parts: [(type: GesHandleType, source: any GesHandleResolver, host: GameEventScriptHost)] = []
        private var users: [Int: String] = [:]
        var log: [String] = []

        init(end: GesNetworkServerEnd, account: @escaping (String) -> GesValue?) {
            self.end = end
            self.account = account
        }

        func on<Model: GesMessageModel>(_ model: Model.Type, handle: @escaping (Model, Int) throws -> Void) {
            commands[model.messageName] = { message, client in try handle(Model(message: message), client) }
        }

        func own(_ type: GesHandleType, source: any GesHandleResolver, host: GameEventScriptHost) { parts.append((type, source, host)) }

        func poll() throws { try end.pollValues { try handle($0, $1) } }

        private func handle(_ event: GesNetworkEndEvent, _ value: GesValue) throws {
            let client = event.client
            switch event.kind {
            case .connecting:
                let user = String(decoding: event.payload, as: UTF8.self)
                if account(user) == nil {
                    try end.refuse(client: client, detail: "unknown user")
                } else if event.previous >= 0 && users[event.previous] == user {
                    try end.resume(client: client, previous: event.previous)
                } else {
                    users[client] = user
                }
            case .clientConnected:
                let user = users[client]!
                try end.setParty(account(user)!, client: client)
                for (type, source, host) in parts { try end.connection(client: client).own(type, resolver: source, party: client + 1, host: host) }
                log.append("connected \(client) \(user)")
            case .clientSuspended: log.append("suspended \(client)")
            case .clientResumed: log.append("resumed \(client)")
            case .clientDisconnected:
                users[client] = nil
                log.append("disconnected \(client) \(event.detail)")
            case .message:
                if let message = value.messageValue, let command = commands[message.name] { try command(message, client) }
            case .changeRequested:
                // The route counts views, so the operation's type finds the part.
                let request = event.changeRequest!
                if let part = parts.first(where: { $0.type.name == request.operations[0].typeName }) {
                    part.host.submitChangeRequest(request, sink: try end.connection(client: client).changeAnswers)
                }
            default: break
            }
        }
    }

    func testOneServerServesANetworkWhoseModelsHoldAbsentOptionalFields() throws {
        let set = try GesSchemaSet(parsing: Self.scan)
        // The second contact lacks half of its optional fields, the first one others.
        for contact in try GeneratedSensedMessageBenchmarkTests.contacts() {
            try serve(
                set,
                "Scan",
                "Track",
                SensedModel.Sensed(part: "nose", contact: contact),
                guest: .map([(key: "operator", value: .boolean(false))]),
                trusted: .map([(key: "operator", value: .boolean(true))])
            )
        }
    }

    func testTheSameServerServesANetworkOfASetWithParameters() throws {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let sets = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/sets.gess"), encoding: .utf8)
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "sets.gess", text: sets), GesSchemaSource(name: "fleet.gess", text: Self.fleet)])
        let move = SetsModel.MoveTo(target: GesPoint(x: 1.5, y: -2, z: 3), note: "north", fast: true)
        try serve(
            set,
            "Fleet",
            "Hangar",
            SetsModel.DroneCommands(ids: [SetsModel.DroneId(id: 7)], .moveTo(move)),
            guest: .map([(key: "rank", value: .integer(1))]),
            trusted: .map([(key: "rank", value: .integer(6))])
        )
    }

    // A decoded message keeps the absent optional fields of its nested records as nothing, which a model's own message leaves
    // out; both read into the same model.
    func testADecodedMessageWithNothingEntriesReadsIntoTheEqualModel() throws {
        let root = try GesSchemaSet(parsing: Self.scan).network("Scan").bind().roots[0]
        for contact in try GeneratedSensedMessageBenchmarkTests.contacts() {
            let model = SensedModel.Sensed(part: "nose", contact: contact)
            let sent = model.toMessage()
            let decoded = try XCTUnwrap(try GesSchemaValues.decode(root, try GesSchemaValues.encode(root, .message(sent))).value.messageValue)
            let fields = try XCTUnwrap(decoded.arguments[1].asMap)
            XCTAssertEqual(fields.length, 16)
            XCTAssertLessThan(try XCTUnwrap(sent.arguments[1].asMap).length, 16)
            XCTAssertEqual(fields.get(contact.elevation == nil ? "elevation" : "position"), GesValue.nothing)
            XCTAssertEqual(try SensedModel.Sensed(message: decoded), model)
            XCTAssertEqual(try SensedModel.Sensed(message: sent), model)
        }
    }

    private func serve<Model: GesMessageModel & Equatable>(_ set: GesSchemaSet, _ name: String, _ store: String, _ command: Model, guest: GesValue, trusted: GesValue) throws {
        var options = GesNetworkOptions.inProcess()
        options.resumeWindowMicroseconds = 10_000_000
        let policy = try GesNetworkReconnect(firstDelayMicroseconds: 1000, maxDelayMicroseconds: 1000, jitterPercent: 0)
        let pair = try GesNetworkPair.realtime(network: set.network(name).bind(), token: Array("ann".utf8), options: options, reconnect: policy)
        defer { pair.release() }
        let type = try XCTUnwrap(set.handleTypes.first { $0.name == store })
        let rows = Rows()
        for (id, title, open) in [(Int64(1), "one", true), (2, "two", false)] {
            rows.states[try GesHandle(typeName: store, id: .integer(id))] =
                .record(typeName: store + "State", [(key: "name", value: .text(title)), (key: "open", value: .boolean(open))])
        }
        let host = try GameEventScriptHost.makeBuilder().withHandleSource(rows, for: type).withStoreListener(pair.server.storeListener, for: store).build()
        _ = try host.start()

        let server = GenericServer(end: pair.server) { $0 == "ann" ? guest : nil }
        server.own(type, source: rows, host: host)
        // The command shows its sender what was hidden: a party value changes.
        server.on(Model.self) { received, client in
            XCTAssertEqual(received, command)
            server.log.append("\(Model.messageName) \(client)")
            try pair.server.setParty(trusted, client: client)
        }
        var answers: [String] = []

        func cache() throws -> String {
            try pair.client.connection.store(type).entries.map { "\($0.id) \($0.value.asMap!.get("name")!.asText)" }.joined(separator: ", ")
        }

        // A synchronous pair connects without the connecting event that names the user, so the pair runs on the system clock.
        func until(_ done: () throws -> Bool) throws {
            let limit = Date().addingTimeInterval(10)
            while try !done() {
                if Date() > limit { throw Stalled(state: "\(try cache()); \(server.log); \(answers)") }
                try pair.client.poll { if $0.kind == .changeAnswered { answers.append("\($0.transaction) \($0.reason)") } }
                try server.poll()
                _ = try host.executeFrame(opcodeBudget: 10_000)
            }
        }

        try until { server.log.count == 1 && pair.client.connection.state == .connected }
        XCTAssertTrue(try pair.client.connection.changeRoute.subscribe(.forStore(store)))
        try until { try cache() == "1 one" }

        let payload = try GesSchemaValues.encode(pair.server.network.roots[0], .message(command.toMessage()))
        XCTAssertEqual(pair.client.send(route: 0, payload: payload), .queued)
        try until { try cache() == "1 one, 2 two" }

        let entry = try GesHandle(typeName: store, id: .integer(2))
        let rename = try GesChangeOperation(verb: .set, typeName: store, entry: entry, field: "name", operand: .text("new"))
        try pair.client.connection.changeRoute.send(1, key: nil, operations: [rename], overwrite: false)
        try until { try answers.count == 1 && cache() == "1 one, 2 new" }
        XCTAssertEqual(answers, ["1 none"])

        try pair.dropTransport()
        try until { server.log.count == 4 && pair.client.connection.state == .connected }
        XCTAssertEqual(pair.client.send(route: 0, payload: payload), .queued)
        try until { server.log.count == 5 }
        pair.client.close("bye")
        try until { server.log.count == 6 }
        XCTAssertEqual(server.log, ["connected 0 ann", "\(Model.messageName) 0", "suspended 0", "resumed 0", "\(Model.messageName) 0", "disconnected 0 bye"])
    }

    // The application's data: the host commits accepted changes into it and the store listener pushes them.
    private final class Rows: GesHandleSource {
        var states: [GesHandle: GesValue] = [:]

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { states.keys.sorted { $0.id.asInteger < $1.id.asInteger } }

        func commit(_ changes: [GesHandleChange]) throws {
            for change in changes { states[change.handle] = change.kind == .removed ? nil : change.state }
        }
    }

    private struct Stalled: Error {
        let state: String
    }
}
