// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The states a host holds across handlers (specs/HostRuntime.md#state-cache): the limit, the least recently used order,
/// the states a running handler keeps, forgetting and the diagnostics. Markdown Conformance covers the unchanged read
/// itself. Mirrors the C# tests.
final class HandleCacheTests: XCTestCase {
    private static let schemas =
        "schema :DroneState as { altitude: :Number integer between 0 and 1000 }\n"
        + "handle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\n"
        + "handle @Rover of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\n"
        + "handle @Plain of :DroneState with id :Number integer between 0 and 255\n"

    private static let script = """
        module main
        on Seen(drone as @Drone) { emit Out(altitude: drone.altitude) }
        on Driven(rover as @Rover) { emit Out(altitude: rover.altitude) }
        on Aimed(plain as @Plain) { emit Out(altitude: plain.altitude) }
        on Fleet(drones as :List) {
          let first be drones[1]
          let second be drones[2]
          emit Out(altitude: first.altitude + second.altitude)
        }
        on Guarded(drone as @Drone resolved) { emit Out(altitude: drone.altitude) }
        on Swarm(first as @Drone, second as @Drone, third as @Drone) { emit Out(altitude: first.altitude + second.altitude + third.altitude) }
        """

    func testTheNextHandlerPassesTheHeldVersion() throws {
        let (host, resolver, out) = try Self.host()
        try Self.read(host, out, "Seen", "Drone", 7)
        try Self.read(host, out, "Seen", "Drone", 7)
        XCTAssertEqual(resolver.calls, ["Drone:7 held -", "Drone:7 held 1"])
        XCTAssertEqual(resolver.unchanged, 1)
        XCTAssertEqual(host.handleCacheCount, 1)

        // A new revision answers the state again, and the next handler holds that one.
        resolver.revision = 2
        try Self.read(host, out, "Seen", "Drone", 7)
        try Self.read(host, out, "Seen", "Drone", 7)
        XCTAssertEqual(resolver.calls, ["Drone:7 held -", "Drone:7 held 1", "Drone:7 held 1", "Drone:7 held 2"])
        XCTAssertEqual(resolver.unchanged, 2)
    }

    func testBatchesAndResolvedArgumentsPassTheHeldVersion() throws {
        let (host, resolver, out) = try Self.host()
        for _ in 0..<2 {
            XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Fleet", arguments: [try GesMessageArgument(name: "drones", value: .list([try Self.drone(1), try Self.drone(2)]))])))
            _ = try host.runToCompletion()
        }
        XCTAssertEqual(resolver.calls, ["Drone:1 held -", "Drone:2 held -", "Drone:1 held 1", "Drone:2 held 1"])
        resolver.calls.removeAll()
        try Self.read(host, out, "Guarded", "Drone", 3)
        try Self.read(host, out, "Guarded", "Drone", 3)
        XCTAssertEqual(resolver.calls, ["Drone:3 held -", "Drone:3 held 1"])
        XCTAssertEqual(resolver.unchanged, 3)
    }

    func testTheLeastRecentlyUsedStatesGoBeyondTheLimit() throws {
        let (host, resolver, out) = try Self.host(limit: 2)
        for id: Int64 in [1, 2, 1, 3] { try Self.read(host, out, "Seen", "Drone", id) }
        XCTAssertEqual(host.handleCacheCount, 2)
        XCTAssertEqual(host.handleCacheEvictions, 1)

        // Drone 2 was used least recently; 1 and 3 stay held.
        resolver.calls.removeAll()
        try Self.read(host, out, "Seen", "Drone", 2)
        try Self.read(host, out, "Seen", "Drone", 3)
        XCTAssertEqual(resolver.calls, ["Drone:2 held -", "Drone:3 held 1"])
    }

    func testAHandlerKeepsTheStatesItReadBeyondTheLimit() throws {
        let (host, resolver, _) = try Self.host(limit: 1)
        resolver.host = host
        let arguments = [try GesMessageArgument(name: "first", value: try Self.drone(1)), try GesMessageArgument(name: "second", value: try Self.drone(2)), try GesMessageArgument(name: "third", value: try Self.drone(3))]
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Swarm", arguments: arguments)))
        _ = try host.runToCompletion()
        // Each read of the handler found the states it read before still held.
        XCTAssertEqual(resolver.counts, [0, 1, 2])
        XCTAssertEqual(host.handleCacheCount, 1)
        XCTAssertEqual(host.handleCacheEvictions, 2)
    }

    func testForgettingDropsHeldStates() throws {
        let (host, resolver, out) = try Self.host()
        try Self.read(host, out, "Seen", "Drone", 1)
        try Self.read(host, out, "Seen", "Drone", 2)
        try Self.read(host, out, "Driven", "Rover", 1)
        XCTAssertEqual(host.handleCacheCount, 3)

        host.forgetHandleStates(of: try GesHandle(typeName: "Drone", id: .integer(1), version: .integer(1)))
        XCTAssertEqual(host.handleCacheCount, 2)
        host.forgetHandleStates(of: "Rover")
        XCTAssertEqual(host.handleCacheCount, 1)
        host.forgetHandleStates()
        XCTAssertEqual(host.handleCacheCount, 0)
        XCTAssertEqual(host.handleCacheEvictions, 0)

        resolver.calls.removeAll()
        try Self.read(host, out, "Seen", "Drone", 2)
        XCTAssertEqual(resolver.calls, ["Drone:2 held -"])
    }

    func testAReportedChangeAndAResetDropHeldStates() throws {
        let (host, resolver, out) = try Self.host(source: true)
        try Self.read(host, out, "Seen", "Drone", 1)
        try Self.read(host, out, "Seen", "Drone", 2)
        try host.reportChanges([GesHandleChange(kind: .changed, handle: try GesHandle(typeName: "Drone", id: .integer(1)))])
        _ = try host.runToCompletion()
        XCTAssertEqual(host.handleCacheCount, 1)

        try host.reset()
        XCTAssertEqual(host.handleCacheCount, 0)
        _ = try host.startForTest()
        resolver.calls.removeAll()
        try Self.read(host, out, "Seen", "Drone", 2)
        XCTAssertEqual(resolver.calls, ["Drone:2 held -"])
    }

    func testATypeWithoutVersionsAndALimitOfZeroHoldNothing() throws {
        let (host, resolver, out) = try Self.host()
        try Self.read(host, out, "Aimed", "Plain", 1)
        try Self.read(host, out, "Aimed", "Plain", 1)
        XCTAssertEqual(resolver.calls, ["Plain:1 held -", "Plain:1 held -"])
        XCTAssertEqual(host.handleCacheCount, 0)

        let (off, offResolver, offOut) = try Self.host(limit: 0)
        try Self.read(off, offOut, "Seen", "Drone", 1)
        try Self.read(off, offOut, "Seen", "Drone", 1)
        XCTAssertEqual(offResolver.calls, ["Drone:1 held -", "Drone:1 held -"])
        XCTAssertEqual(off.handleCacheCount, 0)
        XCTAssertThrowsError(try GameEventScriptHost.makeBuilder().withHandleCacheLimit(-1))
    }

    private static func drone(_ id: Int64) throws -> GesValue { .handle(try GesHandle(typeName: "Drone", id: .integer(id))) }

    // Sends the message and checks that its handler read the state.
    private static func read(_ host: GameEventScriptHost, _ out: Out, _ message: String, _ type: String, _ id: Int64) throws {
        let before = out.values.count
        let argument = try GesMessageArgument(name: type.lowercased(), value: .handle(try GesHandle(typeName: type, id: .integer(id))))
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: message, arguments: [argument])))
        _ = try host.runToCompletion()
        XCTAssertEqual(out.values.count, before + 1)
        XCTAssertEqual(out.values.last, .integer(100 + id))
    }

    private static func host(limit: Int? = nil, source: Bool = false) throws -> (GameEventScriptHost, Revisions, Out) {
        let set = try GesSchemaSet(parsing: schemas)
        let program = try GesProgramBuilder().withHandleTypes(set.handleTypes, access: .unknown).addScript(script).compile()
        let builder = GameEventScriptHost.makeBuilder()
        if let limit { try builder.withHandleCacheLimit(limit) }
        let resolver = Revisions()
        for type in set.handleTypes {
            if source && type.name == "Drone" { try builder.withHandleSource(resolver, for: type) } else { try builder.withHandleResolver(resolver, for: type) }
        }
        let host = try builder.build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let out = Out()
        _ = try host.subscribe(.init(name: "Out", parameters: ["altitude"]), handler: out)
        return (host, resolver, out)
    }

    private final class Out: GesNativeMessageHandler {
        var values: [GesValue] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { values.append(message.arguments.values[0]) }
    }

    // Answers unchanged while the held version is the current revision, else the state with that revision; records each
    // call with its held version and, with a host, how many states the host held when it was asked.
    private final class Revisions: GesHandleSource {
        var revision: Int64 = 1
        var calls: [String] = []
        var counts: [Int] = []
        var unchanged = 0
        weak var host: GameEventScriptHost?

        func resolve(_ call: GesHandleResolveCall) throws {
            let held = call.heldVersion
            let id = call.handle.id.integerValue!
            calls.append("\(call.handle.typeName):\(id) held \(held.isNothing ? "-" : String(held.integerValue!))")
            if let host { counts.append(host.handleCacheCount) }
            let record = GesValue.record(typeName: "DroneState", [("altitude", .integer(100 + id))])
            if call.handle.typeName == "Plain" {
                try call.setState(record)
            } else if held.integerValue == revision {
                try call.setUnchanged()
                unchanged += 1
            } else {
                try call.setState(record, version: .integer(revision))
            }
        }

        func handles(root: GesHandle?) throws -> [GesHandle]? { nil }

        func commit(_ changes: [GesHandleChange]) throws {}
    }
}
