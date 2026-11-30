// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// Host configuration of the storage (limit, log capacity, reset) has no Conformance transport, as in the C# tests.
final class TransactionTests: XCTestCase {
    private static let declarations = """
        record :Wave as { origin: :Number default 0, direction: :Number default 1, speed: :Number default 0 }
        handle @Wave of :Wave with id :Number integer between 0 and 65535
        """

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.isNothingAt(0) ? "" : message.arguments.getAsText(0)) }
    }

    func testAStorageLimitRejectsAGrowingTransaction() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              let result be transaction { set @Wave(key as :Number).speed to 1 }
              emit Seen(reason: result.reason)
            }
            """,
            GameEventScriptHost.makeBuilder().withStorageLimit(100)
        )
        let seen = try subscribe(host)
        try send(host, 1)
        try send(host, 2)
        XCTAssertEqual(host.storageBytes, 2 * (try entry(host)))
        try send(host, 3)
        try send(host, 1)
        XCTAssertEqual(seen.seen, ["", "", "storageLimit", ""])
        XCTAssertEqual(host.storageBytes, host.storageBytes(of: "Wave"))
        XCTAssertEqual(host.lastTransactionId, 4)
    }

    func testTheProgramAndTheHostReportTheEntryBytesTheScriptReads() throws {
        let program = try GesProgramBuilder().addScript(
            """
            \(Self.declarations)
            on Go(key) {
              emit Seen(reason: @Wave[:entryBytes] as :Text)
            }
            """
        ).compile()
        let host = try GameEventScriptHost.makeBuilder().build()
        XCTAssertEqual(host.entryBytes(of: "Wave"), 0)
        _ = try host.load(program)
        _ = try host.startForTest()
        let seen = try subscribe(host)
        try send(host, 1)
        let bytes = try XCTUnwrap(Int64(seen.seen[0]))
        XCTAssertEqual(program.entryBytes(of: "Wave"), bytes)
        XCTAssertEqual(host.entryBytes(of: "Wave"), bytes)
        XCTAssertEqual(program.entryBytes(of: "Other"), 0)
        XCTAssertEqual(host.entryBytes(of: "Other"), 0)
        XCTAssertTrue(program.dump().contains(" entryBytes=" + String(bytes)))
    }

    func testResetClearsTheStoresAndRestartsTransactionIdsUnlessKept() throws {
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              transaction { set @Wave(key as :Number).speed to 1 }
            }
            """
        )
        try send(host, 1)
        try send(host, 2)
        let bytes = 2 * (try entry(host))
        try host.reset(keepStorage: true)
        XCTAssertEqual(host.lastTransactionId, 2)
        XCTAssertEqual(host.storageBytes, bytes)
        try host.reset()
        XCTAssertEqual(host.lastTransactionId, 0)
        XCTAssertEqual(host.storageBytes, 0)
    }

    func testTheLogCapacityFollowsTheRuntimeLimit() throws {
        var limits = GesRuntimeLimits()
        limits.maxTransactionLog = 3
        let host = try start(
            """
            \(Self.declarations)
            on Go(key) {
              transaction { set @Wave(1).speed to key }
              emit Seen(reason: @Transaction[:count] as :Text)
            }
            """,
            GameEventScriptHost.makeBuilder().withRuntimeLimits(limits)
        )
        let seen = try subscribe(host)
        for key in 1...5 { try send(host, Int64(key)) }
        XCTAssertEqual(seen.seen, ["1", "2", "3", "3", "3"])
    }

    private func start(_ source: String, _ builder: GesHostBuilder = GameEventScriptHost.makeBuilder()) throws -> GameEventScriptHost {
        let program = try GesProgramBuilder().addScript(source).compile()
        let host = try builder.build()
        _ = try host.load(program)
        return try host.startForTest()
    }

    private func subscribe(_ host: GameEventScriptHost) throws -> SeenHandler {
        let handler = SeenHandler()
        _ = try host.subscribe(.init(name: "Seen", parameters: ["reason"]), handler: handler)
        return handler
    }

    private func send(_ host: GameEventScriptHost, _ key: Int64) throws {
        XCTAssertTrue(try host.receive(.init(name: "Go", arguments: [.init(name: "key", value: .integer(key))])))
        XCTAssertEqual(try host.runToCompletion().state, .completed)
    }

    // The logical bytes of one @Wave entry, as the script reads them.
    private func entry(_ host: GameEventScriptHost) throws -> Int64 { host.storageBytes(of: "Wave") / Int64(max(1, try host.snapshotStores()[0].count)) }
}
