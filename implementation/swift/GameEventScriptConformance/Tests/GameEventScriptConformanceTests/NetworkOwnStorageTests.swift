// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptNetwork
import GameEventScriptRuntime
import XCTest

/// A network over a host's own storage (specs/HostRuntime.md#reading-the-storage): an owner host with a `.ges` handler and no
/// native source serves two clients through its storage resolvers, decides a client's change request and pushes a block that
/// changes two stored types to both, each end hearing the commit through a store listener of its own. Mirrors the C# tests
/// (GesNetworkOwnStorageTests).
final class NetworkOwnStorageTests: XCTestCase {
    private static let source = """
        schema :Workflow as { name: :Text max 16, steps: :Number integer between 0 and 99 default 0 }
        schema :Profile as { label: :Text max 16 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 99 versioned by revision
        handle @Profile of :Profile with id :Number integer between 0 and 99
        wire schema :Tick as { v: :Number integer between 0 and 255 }
        network :Desk as {
          server publishes :Tick latest
          server owns @Workflow accepting changes from client
          server owns @Profile
        }
        """

    private static let script = """
        module desk
        on Promote(flow as @Workflow, who as @Profile) {
          transaction {
            add 1 to flow.steps
            set who.label to 'lead'
          }
        }
        export function promote(_ flow as @Workflow, who as @Profile, keep) {
          transaction { add 1 to flow.steps }
          transaction { add 1 to flow.steps; set who.label to 'boss' }
          transaction { set flow.steps to 'x' }
          if not keep { fail #no }
          return flow.steps
        }
        """

    func testAHostServesItsOwnStorageToTwoClients() throws {
        let set = try GesSchemaSet(parsing: Self.source)
        let workflow = try set.handleType("Workflow")
        let profile = try set.handleType("Profile")
        let pairs = [
            try GesNetworkPair.synchronous(network: set.network("Desk").bind(), token: Array("a".utf8)),
            try GesNetworkPair.synchronous(network: set.network("Desk").bind(), token: Array("b".utf8)),
        ]
        defer { for pair in pairs { pair.release() } }
        let builder = try GameEventScriptHost.makeBuilder().withHandleStorage(workflow).withHandleStorage(profile)
        for pair in pairs { try builder.withStoreListener(pair.server.storeListener, for: "Workflow").withStoreListener(pair.server.storeListener, for: "Profile") }
        let host = try builder.build()
        let instance = try host.load(GesProgramBuilder().importHandles(set, access: .writable, "Workflow", "Profile").addScript(Self.script).compile())
        XCTAssertEqual(try host.start().state, .ready)
        XCTAssertTrue(try host.loadStores(":Store(@Workflow, @Profile)\n@Workflow {\n  1: [name: 'plan']\n}\n@Profile {\n  7: [label: 'ann']\n}\n").isCommitted)
        var answers: [String] = []
        var updates: [String] = []

        func poll() throws {
            for _ in 0..<6 {
                for pair in pairs {
                    try pair.client.poll { event in
                        if event.kind == .changeAnswered { answers.append("\(event.transaction) \(event.reason)") }
                        if event.kind == .storeUpdated { updates.append(event.changed.map(\.description).joined(separator: ",")) }
                    }
                    try pair.server.poll { event in
                        if event.kind == .changeRequested {
                            host.submitChangeRequest(event.changeRequest!, sink: try pair.server.connection(client: event.client).changeAnswers)
                        }
                    }
                    _ = try host.executeFrame(opcodeBudget: 10_000)
                }
            }
        }

        func cache(_ pair: GesNetworkPair) throws -> String {
            let flows = try pair.client.connection.store(workflow).entries.map { held in
                "\(held.id) \(held.value.asMap?.get("name")?.asText ?? "") \(held.value.asMap?.get("steps")?.asInteger ?? -1)"
            }
            let people = try pair.client.connection.store(profile).entries.map { held in "\(held.id) \(held.value.asMap?.get("label")?.asText ?? "")" }
            return (flows + people).joined(separator: ", ")
        }

        try poll()
        for pair in pairs {
            try pair.server.connection(client: 0).own(workflow, resolver: host.storageResolver(workflow), party: 1, host: host)
            try pair.server.connection(client: 0).own(profile, resolver: host.storageResolver(profile), party: 1, host: host)
            XCTAssertTrue(try pair.client.connection.changeRoute.subscribe(.forStore("Workflow")))
            XCTAssertTrue(try pair.client.connection.changeRoute.subscribe(.forStore("Profile")))
        }
        try poll()
        for pair in pairs { XCTAssertEqual(try cache(pair), "1 plan 0, 7 ann") }

        // The first client renames the workflow; the host decides the request and both clients see it.
        let flow = try GesHandle(typeName: "Workflow", id: .integer(1))
        try pairs[0].client.connection.changeRoute.send(
            1,
            key: nil,
            operations: [try GesChangeOperation(verb: .set, typeName: "Workflow", entry: flow, path: "name", operand: .text("renamed"))],
            overwrite: false
        )
        try poll()
        XCTAssertEqual(answers, ["1 \(GesTransactionReason.none)"])
        for pair in pairs { XCTAssertEqual(try cache(pair), "1 renamed 0, 7 ann") }

        // A block of the host's script changes both types in one commit.
        let who = try GesHandle(typeName: "Profile", id: .integer(7))
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Promote", arguments: [.init(name: "flow", value: .handle(flow)), .init(name: "who", value: .handle(who))])))
        _ = try host.runToCompletion()
        try poll()
        for pair in pairs { XCTAssertEqual(try cache(pair), "1 renamed 1, 7 lead") }
        XCTAssertEqual(try host.storedState(flow)?.handle.version.asInteger, 3)

        // The blocks of a function call are one commit and reach each client as one update; an undone call reaches nobody.
        updates.removeAll()
        let promote = try instance.prepareFunction("promote", labels: ["_", "who", "keep"])
        XCTAssertEqual(try promote.call(.handle(flow), .handle(who), .boolean(false)).status, .failed)
        try poll()
        XCTAssertEqual(updates, [])
        XCTAssertEqual(try promote.call(.handle(flow), .handle(who), .boolean(true)).value, .integer(3))
        try poll()
        for pair in pairs { XCTAssertEqual(try cache(pair), "1 renamed 3, 7 boss") }
        XCTAssertEqual(updates.sorted(), ["@Profile:7", "@Profile:7", "@Workflow:1", "@Workflow:1"])
        XCTAssertEqual(try host.storedState(flow)?.handle.version.asInteger, 4)
    }
}
