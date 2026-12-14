// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

// The two recipes of docs/guide/Network.md#an-owner-without-a-program: a server that owns its units without a Program
// decides the change requests of its clients with an owner host it pumps beside the server end, or with the public check
// it calls itself (specs/HostRuntime.md#change-checks).
final class NetworkChangeOwnerTests: XCTestCase {
    private static let source = """
        schema :UnitState as { name: :Text max 32, health: :Number integer between 0 and 100 }
        handle @Unit of :UnitState with id :Text max 32 conflicts keep max 8
        wire schema :Tick as { v: :Number integer between 0 and 255 }

        network :Game as {
          server publishes :Tick latest
          server owns @Unit accepting changes from client
        }
        """

    private static let schemas = try! GesSchemaSet(parsing: source)

    private static var unit: GesHandleType { schemas.handleTypes.first { $0.name == "Unit" }! }

    private static let scout = try! GesHandle(typeName: "Unit", id: .text("scout"))

    private static func state(_ name: String, _ health: Int64) -> GesValue {
        .record(typeName: "UnitState", [(key: "name", value: .text(name)), (key: "health", value: .integer(health))])
    }

    // A client without a host sends a field write based on what it read.
    private static func sendHealth(_ pair: GesNetworkPair, _ transaction: Int64, _ health: Int64, read: GesValue) throws {
        let base = try GesChangeBase(of: unit, state: read, field: "health")
        let operation = try GesChangeOperation(verb: .set, typeName: "Unit", entry: scout, field: "health", operand: .integer(health), base: base)
        try pair.client.connection.changeRoute.send(transaction, key: nil, operations: [operation], overwrite: false)
    }

    func testAnOwnerHostWithoutAProgramDecidesBesideTheServerEnd() throws {
        let pair = try GesNetworkPair.synchronous(network: Self.schemas.network("Game").bind(), token: Array("t".utf8))
        defer { pair.release() }
        let units = Units()
        units.states[Self.scout] = Self.state("Scout", 80)
        // The recipe: a writable source commits, the store listener pushes the commits to subscribed clients.
        let host = try GameEventScriptHost.makeBuilder()
            .withHandleSource(units, for: Self.unit)
            .withStoreListener(pair.server.storeListener, for: "Unit")
            .build()
        _ = try host.start()
        var answers: [String] = []

        func pump() throws {
            try pair.client.poll { answers.append(contentsOf: Self.answer($0)) }
            var requests: [(client: Int, request: GesChangeRequest)] = []
            try pair.server.poll { event in
                if event.kind == .changeRequested, let request = event.changeRequest { requests.append((event.client, request)) }
            }
            for (client, request) in requests { host.submitChangeRequest(request, sink: try pair.server.connection(client: client).changeAnswers) }
            _ = try host.executeFrame(opcodeBudget: 10_000)
            try pair.server.poll { _ in }
            try pair.client.poll { answers.append(contentsOf: Self.answer($0)) }
        }

        try pump()
        try pair.server.connection(client: 0).own(Self.unit, resolver: units, party: 1)

        try Self.sendHealth(pair, 1, 60, read: Self.state("Scout", 80))
        try pump()
        try Self.sendHealth(pair, 2, 40, read: Self.state("Scout", 80))
        try pump()

        XCTAssertEqual(answers, ["1 none", "2 conflict 1"])
        XCTAssertEqual(units.states[Self.scout], Self.state("Scout", 60))
        XCTAssertEqual(units.commits, 1)
    }

    func testTheCheckDecidesWithoutAHost() throws {
        let pair = try GesNetworkPair.synchronous(network: Self.schemas.network("Game").bind(), token: Array("t".utf8))
        defer { pair.release() }
        let units = Units()
        units.states[Self.scout] = Self.state("Scout", 80)
        let reader = Owned(units: units)
        var answers: [String] = []

        func pump() throws {
            try pair.client.poll { answers.append(contentsOf: Self.answer($0)) }
            var requests: [(client: Int, request: GesChangeRequest)] = []
            try pair.server.poll { event in
                if event.kind == .changeRequested, let request = event.changeRequest { requests.append((event.client, request)) }
            }
            for (client, request) in requests {
                // The recipe: rights first, then the check; the embedding applies an accepted proposal itself.
                let connection = try pair.server.connection(client: client)
                let result = try GesChangeCheck.check(request, reader: reader)
                guard result.accepted else {
                    _ = try connection.answerChange(request, reason: result.reason)
                    continue
                }
                for change in result.changes { units.states[change.entry] = change.proposed }
                try pair.server.storeListener.storeChanged("Unit", created: [], changed: result.changes.map(\.entry), removed: [])
                _ = try connection.answerChange(request, reason: .none)
            }
            try pair.server.poll { _ in }
            try pair.client.poll { answers.append(contentsOf: Self.answer($0)) }
        }

        try pump()
        try pair.server.connection(client: 0).own(Self.unit, resolver: units, party: 1)

        try Self.sendHealth(pair, 1, 60, read: Self.state("Scout", 80))
        try pump()
        try Self.sendHealth(pair, 2, 40, read: Self.state("Scout", 80))
        try pump()

        // The check neither parks nor keeps a log: the stale write is a plain conflict.
        XCTAssertEqual(answers, ["1 none", "2 conflict 0"])
        XCTAssertEqual(units.states[Self.scout], Self.state("Scout", 60))
    }

    private static func answer(_ event: GesNetworkEndEvent) -> [String] {
        guard event.kind == .changeAnswered else { return [] }
        return ["\(event.transaction) \(event.reason)\(event.reason == .conflict ? " \(event.conflicts)" : "")"]
    }

    // The server's own units: an authoritative resolver, and a writable source for the host.
    private final class Units: GesHandleSource {
        var states: [GesHandle: GesValue] = [:]
        var commits = 0

        func resolve(_ call: GesHandleResolveCall) throws {
            if let state = states[call.handle] { try call.setState(state) } else { try call.setMissing() }
        }

        func commit(_ changes: [GesHandleChange]) throws {
            commits += 1
            for change in changes { states[change.handle] = change.kind == .removed ? nil : change.state }
        }
    }

    private struct Owned: GesChangeReader {
        let units: Units

        func handleType(_ typeName: String) -> GesHandleType? { typeName == "Unit" ? NetworkChangeOwnerTests.unit : nil }

        func resolver(for type: GesHandleType) -> any GesHandleResolver { units }
    }
}
