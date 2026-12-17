// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// `GameEventScriptHost.wants(_:tags:)` and `handlerRevision` (specs/HostRuntime.md#message-semantics): the answers against
/// `receive`, invalid input, the equivalence of both overloads, the revision changes and the allocation-free query. Mirrors
/// the C# tests (GesHostWantsTests).
final class HostWantsTests: XCTestCase {
    private static let filters = """
        module filters
        on Signal(value) matching #radio, #command { }
        on Signal(value) matching #radio without #blocked { }
        on Probe(value) matching #lidar | #ultrasonic, #front | #rear without #stale { }
        on Plain(value) { }
        """

    private final class Sink: GesNativeMessageHandler {
        var count = 0

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { count += 1 }
    }

    func testScriptFiltersDecideTheAnswerAsDispatchDoes() throws {
        let host = try started(Self.filters)

        XCTAssertTrue(try wants(host, "Signal", "radio", "command"))
        XCTAssertTrue(try wants(host, "Signal", "radio"))
        XCTAssertFalse(try wants(host, "Signal", "radio", "blocked"))
        XCTAssertTrue(try wants(host, "Signal", "radio", "blocked", "command"))
        XCTAssertFalse(try wants(host, "Signal"))
        XCTAssertTrue(try wants(host, "Probe", "ultrasonic", "rear"))
        XCTAssertFalse(try wants(host, "Probe", "ultrasonic"))
        XCTAssertFalse(try wants(host, "Probe", "lidar", "front", "stale"))
        XCTAssertTrue(try wants(host, "Plain", "anything"))
        XCTAssertTrue(try wants(host, "Plain"))
        XCTAssertFalse(try wants(host, "Unknown"))

        // Every false answer is a refused receive, also with the arguments the handlers expect.
        XCTAssertFalse(try host.receive(message("Signal", "radio", "blocked")))
        XCTAssertFalse(try host.receive(message("Probe", "ultrasonic")))
        XCTAssertTrue(try host.receive(message("Signal", "radio")))
    }

    func testArgumentLabelsAreNotConsidered() throws {
        let host = try started(Self.filters)

        XCTAssertTrue(try host.wants("Plain"))
        XCTAssertFalse(try host.receive(GameEventScriptMessage(name: "Plain", arguments: [GesMessageArgument(name: "other", value: .integer(1))])))
    }

    func testNativeSubscriptionsCountUntilTheyAreRemoved() throws {
        let host = try started(nil)
        let exact = try host.subscribe(GesMessageSignature(name: "Ping", parameters: ["value"]), handler: Sink(), matchingTags: ["radio"], withoutTags: ["muted"])
        let byName = try host.subscribeMessageName("Pong", handler: Sink())

        XCTAssertTrue(try host.wants("Ping", tags: ["#radio"]))
        XCTAssertFalse(try host.wants("Ping", tags: ["#radio", "#muted"]))
        XCTAssertFalse(try host.wants("Ping"))
        XCTAssertTrue(try host.wants("Pong", tags: ["anything"]))

        XCTAssertTrue(exact.unsubscribe())
        XCTAssertTrue(byName.unsubscribe())
        XCTAssertFalse(try host.wants("Ping", tags: ["radio"]))
        XCTAssertFalse(try host.wants("Pong"))
    }

    func testUndeliverableAppliesItsOwnFilters() throws {
        let filtered = try started("module fallback\non undeliverable as rejected matching #radio | #wire without #muted { }")
        XCTAssertTrue(try wants(filtered, "Anything", "radio"))
        XCTAssertFalse(try wants(filtered, "Anything", "radio", "muted"))
        XCTAssertFalse(try wants(filtered, "Anything"))
        XCTAssertFalse(try filtered.receive(message("Anything", "radio", "muted")))
        XCTAssertTrue(try filtered.receive(message("Anything", "wire")))

        let unfiltered = try started("module fallback\non undeliverable as rejected { }")
        XCTAssertTrue(try wants(unfiltered, "Anything", "muted"))
        XCTAssertTrue(try unfiltered.wants("Anything"))
    }

    func testOnlyAReadyHostWantsMessages() throws {
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(compile(Self.filters))
        XCTAssertFalse(try host.wants("Plain"))
        XCTAssertEqual(try host.start().state, .ready)
        XCTAssertTrue(try host.wants("Plain"))
        try host.reset()
        XCTAssertFalse(try host.wants("Plain"))
        XCTAssertEqual(try host.start().state, .ready)
        XCTAssertTrue(try host.wants("Plain"))
    }

    func testSystemEndpointsAndEmptyNamesAreNeverWanted() throws {
        let host = try started("module system\non initialization { }\non undeliverable as rejected { }")

        XCTAssertFalse(try host.wants("initialization"))
        XCTAssertFalse(try host.wants("undeliverable"))
        XCTAssertFalse(try host.wants(""))
        XCTAssertFalse(try host.wants("  \t"))
        XCTAssertTrue(try host.wants(" Other\t"))

        let initOnly = try started("module init\non initialization { }")
        XCTAssertFalse(try initOnly.wants("initialization"))
        XCTAssertFalse(try initOnly.wants("Anything"))
    }

    func testMalformedInputThrowsAsMessageConstructionDoes() throws {
        let host = try started(Self.filters)

        func assertThrows(_ expected: GesMessageError, _ call: () throws(GesMessageError) -> Bool, line: UInt = #line) {
            do {
                _ = try call()
                XCTFail("No error", line: line)
            } catch {
                XCTAssertEqual(error, expected, line: line)
            }
        }

        assertThrows(.invalidName) { () throws(GesMessageError) in try host.wants("plain") }
        assertThrows(.invalidName) { () throws(GesMessageError) in try host.wants("Bad Name", tags: .empty) }
        assertThrows(.invalidName) { () throws(GesMessageError) in try host.wants(" Bad_ ") }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["Radio"]) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["#réady"]) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["ok", "no tag"]) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["# radio"]) }
        XCTAssertThrowsError(try GesMessageTags(["ok", "no tag"]))

        // A not yet ready host checks its input as well.
        let loading = try GameEventScriptHost.makeBuilder().build()
        assertThrows(.invalidTag) { () throws(GesMessageError) in try loading.wants("Plain", tags: ["Radio"]) }
        assertThrows(.invalidName) { () throws(GesMessageError) in try loading.wants("plain") }

        // Skipped tags are no tags.
        XCTAssertTrue(try host.wants("Signal", tags: ["  #radio ", "", "#", " ", " # "]))
    }

    func testBothOverloadsGiveTheSameAnswers() throws {
        let host = try started(Self.filters + "\non undeliverable as rejected matching #wire without #muted { }")
        let sets: [[String]] = [[], ["radio"], ["radio", "command"], ["radio", "blocked"], ["lidar", "front"], ["ultrasonic", "rear", "stale"], ["wire"], ["wire", "muted"], ["other"]]
        for name in ["Signal", "Probe", "Plain", "Unknown"] {
            for set in sets {
                let expected = try host.wants(name, tags: GesMessageTags(set))
                XCTAssertEqual(expected, try host.wants(name, tags: set), "\(name) \(set)")
                XCTAssertEqual(expected, try host.wants(name, tags: set.map { " #" + $0 + "\t" }), "\(name) raw \(set)")
                XCTAssertEqual(expected, try host.wants(name, tags: Array(GesMessageTags(set))))
                if !expected { XCTAssertFalse(try host.receive(message(name, set)), "\(name) \(set)") }
            }
        }
    }

    func testPendingAndFailedLaterInitializationsChangeTheAnswer() throws {
        var limits = GesRuntimeLimits()
        limits.maxQueuedMessages = 2
        let host = try GameEventScriptHost.makeBuilder().withRuntimeLimits(limits).build().startForTest()
        var revision = host.handlerRevision
        let instance = try host.load(compile("module late\non initialization { emit Late(); emit Late(); emit Late(); emit Late() }\non Late { }"))
        XCTAssertNotEqual(revision, host.handlerRevision)
        XCTAssertNil(instance.startResult)
        XCTAssertTrue(try host.wants("Late"))

        revision = host.handlerRevision
        _ = try host.runToCompletion()
        XCTAssertEqual(instance.startResult?.state, .runtimeLimitReached)
        XCTAssertNotEqual(revision, host.handlerRevision)
        XCTAssertFalse(try host.wants("Late"))
    }

    func testTheRevisionChangesOnlyWithRegistrationsAndReadiness() throws {
        let host = try GameEventScriptHost.makeBuilder().build()
        XCTAssertEqual(host.handlerRevision, 0)

        func changed(_ expected: Bool, line: UInt = #line, _ action: () throws -> Void) rethrows {
            let before = host.handlerRevision
            try action()
            XCTAssertEqual(expected, before != host.handlerRevision, line: line)
        }

        var initOnly: GesProgramInstance?
        var filters: GesProgramInstance?
        try changed(true) { initOnly = try host.load(compile("module init\non initialization { }")) }
        try changed(true) { filters = try host.load(compile(Self.filters)) }
        try changed(true) { _ = try host.start() }
        try changed(false) { _ = try host.start() }
        var subscription: GesSubscription?
        try changed(true) { subscription = try host.subscribeMessageName("Plain", handler: Sink()) }
        try changed(false) { _ = try host.receive(message("Plain")) }
        try changed(false) { _ = try host.runToCompletion() }
        try changed(false) { _ = try host.wants("Plain") }
        changed(true) { XCTAssertTrue(subscription!.unsubscribe()) }
        changed(false) { XCTAssertFalse(subscription!.unsubscribe()) }
        changed(true) { XCTAssertTrue(initOnly!.detach()) }
        changed(true) { XCTAssertTrue(filters!.detach()) }
        changed(false) { XCTAssertFalse(filters!.detach()) }
        try changed(true) { try host.reset() }
    }

    func testADetachedInstanceStillRunsItsCapturedDeliveryWhileItIsNoLongerWanted() throws {
        let host = try GameEventScriptHost.makeBuilder().build()
        let instance = try host.load(compile("module detach\non Plain(value) { emit Ran(value: value) }"))
        let ran = Sink()
        _ = try host.subscribe(GesMessageSignature(name: "Ran", parameters: ["value"]), handler: ran)
        XCTAssertEqual(try host.start().state, .ready)
        XCTAssertTrue(try host.receive(message("Plain")))
        XCTAssertTrue(instance.detach())

        XCTAssertFalse(try host.wants("Plain"))
        _ = try host.runToCompletion()
        XCTAssertEqual(ran.count, 1)
    }

    func testAFailedStartWantsNothing() throws {
        var limits = GesRuntimeLimits()
        limits.maxQueuedMessages = 2
        let host = try GameEventScriptHost.makeBuilder().withRuntimeLimits(limits).build()
        _ = try host.load(compile("module late\non initialization { emit Late(); emit Late(); emit Late(); emit Late() }\non Late { }"))
        let revision = host.handlerRevision
        XCTAssertEqual(try host.start().state, .runtimeLimitReached)
        XCTAssertNotEqual(revision, host.handlerRevision)
        XCTAssertFalse(try host.wants("Late"))
    }

    // A normalized name with checked or raw tags allocates nothing once the index is built, hit or miss.
    func testWantsDoesNotAllocate() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let host = try started(Self.filters + "\non undeliverable as rejected matching #wire without #muted { }")
            let checkedTags = try GesMessageTags(["radio", "command"])
            let missTags = try GesMessageTags(["radio", "blocked"])
            let rawTags = ["#radio", "command"]
            let rawMiss = ["#lidar", " front ", "#stale"]
            let longName = "Signal_With_A_Name_Longer_Than_Small_Strings"
            var answers = 0

            func ask() throws {
                for _ in 0..<1000 {
                    if try host.wants("Signal", tags: checkedTags) { answers += 1 }
                    if try host.wants("Signal", tags: missTags) { answers += 1 }
                    if try host.wants("Signal", tags: rawTags) { answers += 1 }
                    if try host.wants("Probe", tags: rawMiss) { answers += 1 }
                    if try host.wants("Unknown", tags: .empty) { answers += 1 }
                    if try host.wants(longName, tags: checkedTags) { answers += 1 }
                    if try host.wants("Plain") { answers += 1 }
                }
            }

            try ask()
            answers = 0
            XCTAssertTrue(ges_allocation_begin())
            try ask()
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            XCTAssertEqual(sample.allocations, 0)
            XCTAssertEqual(sample.bytes, 0)
            XCTAssertEqual(answers, 3000)
        #endif
    }

    private func wants(_ host: GameEventScriptHost, _ name: String, _ tags: String...) throws -> Bool {
        let answer = try host.wants(name, tags: GesMessageTags(tags))
        XCTAssertEqual(answer, try host.wants(name, tags: tags))
        return answer
    }

    private func message(_ name: String, _ tags: String...) throws -> GameEventScriptMessage { try message(name, tags) }

    private func message(_ name: String, _ tags: [String]) throws -> GameEventScriptMessage {
        try GameEventScriptMessage(name: name, arguments: [GesMessageArgument(name: "value", value: .integer(1))], tags: tags)
    }

    private func compile(_ source: String) throws -> GameEventScriptProgram { try GesProgramBuilder().addScript(source).compile() }

    private func started(_ source: String?) throws -> GameEventScriptHost {
        let host = try GameEventScriptHost.makeBuilder().build()
        if let source { _ = try host.load(compile(source)) }
        XCTAssertEqual(try host.start().state, .ready)
        return host
    }
}
