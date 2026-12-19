// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptNetwork
import XCTest

@testable import GameEventScriptRuntime

// The entries of a removed root where the corpus would need 64 KiB of frames or a state no call can produce: the removal of
// its attached entries over several pages, the removal of its keyed entries that comes with the same commit, and an entry
// that lost its root before the commit (specs/HostRuntime.md#entries-and-their-root, specs/Network.md#attached-types).
// Mirrors the C# tests (GesNetworkRootTests).
final class NetworkRootTests: XCTestCase {
    private static let seats = 500

    private static let source = """
        schema :Account as { name: :Text max 16 }
        schema :Item as { label: :Text max 16 }
        handle @Account of :Account with id :Number integer between 0 and 999
        handle @Seat of :Item attached to @Account with part :Text max 240
        handle @Inventory of :Item keyed by @Account on remove cascade
        wire schema :Tick as { v: :Number integer between 0 and 255 }
        network :Game as {
          server publishes :Tick latest
          server owns @Account {
            as @Account
            attached @Seat
          }
          server owns @Inventory
        }
        """

    private static let schemas = try! GesSchemaSet(parsing: source)

    private static let first = try! GesHandle(typeName: "Account", id: .integer(1))

    func testRemovingARootRemovesItsEntriesOverSeveralPages() throws {
        var options = GesNetworkOptions.inProcess()
        options.deflateTransfers = false
        let pair = try GesNetworkPair.synchronous(network: Self.schemas.network("Game").bind(), token: Array("t".utf8), options: options)
        defer { pair.release() }
        let host = try Self.host(pair.server.storeListener)
        var document = ":Store(@Account, @Seat, @Inventory)\n@Account {\n  1: [name: 'one']\n  2: [name: 'two']\n}\n@Seat {\n"
        for seat in 0..<Self.seats { document += "  1/'\(Self.part(seat))': [label: 'a']\n" }
        document += "  2/'\(Self.part(0))': [label: 'b']\n}\n@Inventory {\n  1: [label: 'sword']\n  2: [label: 'bow']\n}\n"
        XCTAssertTrue(try host.loadStores(document).isCommitted)
        // The entries the client heard as removed, by type.
        var removed: [String: Int] = [:]

        func poll() throws {
            for _ in 0..<5 {
                try pair.client.poll { event in
                    if event.kind == .storeUpdated { for removal in event.removed { removed[removal.handle.typeName, default: 0] += 1 } }
                }
                try pair.server.poll { _ in }
            }
        }

        func entries(_ name: String) throws -> [GesStoreEntry] {
            try pair.client.connection.store(Self.schemas.handleTypes.first { $0.name == name }!).entries
        }

        try poll()
        let owner = try pair.server.connection(client: 0)
        for type in Self.schemas.handleTypes { try owner.own(type, resolver: host.storage.store(type.name)!) }
        XCTAssertTrue(try pair.client.connection.changeRoute.subscribe(.forStore("Seat")))
        XCTAssertTrue(try pair.client.connection.changeRoute.subscribe(.forStore("Inventory")))
        try poll()
        XCTAssertEqual(try entries("Seat").count, Self.seats + 1)
        removed.removeAll()

        let answers = Answers()
        let operation = try GesChangeOperation(verb: .remove, typeName: "Account", entry: Self.first, field: nil)
        host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: 1, operations: [operation]), sink: answers)
        _ = try host.executeFrame(opcodeBudget: 10_000)
        XCTAssertEqual(answers.last?.reason, GesTransactionReason.none)
        XCTAssertGreaterThan(owner.queuedSendBytes, 65536, "The removals take more than one frame.")
        try poll()

        XCTAssertEqual(removed, ["Inventory": 1, "Seat": Self.seats])
        XCTAssertEqual(try entries("Seat").map(\.handle.description), ["@Seat:2/\(Self.part(0))"])
        XCTAssertEqual(try entries("Inventory").map(\.handle.description), ["@Inventory:2"])
    }

    func testAnEntryThatLostItsRootBeforeTheCommitMayChangeAndGo() throws {
        let host = try Self.host(nil)
        XCTAssertTrue(try host.loadStores(":Store(@Account, @Inventory)\n@Account {\n  1: [name: 'one']\n}\n@Inventory {\n  1: [label: 'sword']\n}\n").isCommitted)
        // No call leaves such an entry behind, so the root disappears beneath the storage.
        let accounts = host.storage.store("Account")!
        accounts.remove(accounts.find(Self.first))
        let inventory = try GesHandle(typeName: "Inventory", id: Self.first.id)

        func label(_ text: String) throws -> GesChangeOperation {
            try GesChangeOperation(verb: .set, typeName: "Inventory", entry: inventory, field: "label", operand: .text(text))
        }

        func decide(_ transaction: Int64, _ operations: GesChangeOperation...) throws -> GesTransactionReason? {
            let answers = Answers()
            host.submitChangeRequest(try GesChangeRequest(author: 1, transaction: transaction, operations: operations), sink: answers)
            _ = try host.executeFrame(opcodeBudget: 10_000)
            return answers.last?.reason
        }

        let remove = try GesChangeOperation(verb: .remove, typeName: "Inventory", entry: inventory, field: nil)
        XCTAssertEqual(try decide(1, label("bow")), GesTransactionReason.none)
        XCTAssertEqual(try decide(2, remove, label("new")), GesTransactionReason.none)
        XCTAssertEqual(try decide(3, remove), GesTransactionReason.none)
        // Once it is gone, creating it again needs the root.
        XCTAssertEqual(try decide(4, label("last")), .missingRoot)
    }

    private static func part(_ seat: Int) -> String {
        let digits = String(seat)
        let letter = Character(UnicodeScalar(UInt8(97 + seat % 26)))
        return String(repeating: "0", count: 3 - digits.count) + digits + String(repeating: letter, count: 220)
    }

    private static func host(_ listener: (any GesStoreListener)?) throws -> GameEventScriptHost {
        let builder = GameEventScriptHost.makeBuilder()
        for type in schemas.handleTypes {
            try builder.withHandleStorage(type)
            if let listener { try builder.withStoreListener(listener, for: type.name) }
        }
        let host = try builder.build()
        _ = try host.start()
        return host
    }

    private final class Answers: GesChangeAnswerSink {
        private(set) var last: GesChangeAnswer?

        func changeAnswered(_ request: GesChangeRequest, answer: GesChangeAnswer) { last = answer }
    }
}
