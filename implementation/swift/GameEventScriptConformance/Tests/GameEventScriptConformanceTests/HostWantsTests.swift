// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// `GameEventScriptHost.wants(_:tags:)` and `handlerRevision` (specs/HostRuntime.md#message-semantics): input normalization
/// and invalid input, the equivalence of both overloads and the allocation-free query. The answers and the revision changes
/// themselves belong to the conformance suite runtime/host-wants.md. Mirrors the C# tests (GesHostWantsTests).
final class HostWantsTests: XCTestCase {
    private static let filters = """
        module filters
        on Signal(value) matching #radio, #command { }
        on Signal(value) matching #radio without #blocked { }
        on Probe(value) matching #lidar | #ultrasonic, #front | #rear without #stale { }
        on Plain(value) { }
        on Long(value) matching #contactstatetracked { }
        """

    func testNamesAreNormalizedAsMessageConstructionDoes() throws {
        let host = try started("module system\non Other { }")

        XCTAssertFalse(try host.wants(""))
        XCTAssertFalse(try host.wants("  \t"))
        XCTAssertTrue(try host.wants(" Other\t"))
        XCTAssertTrue(try host.wants("Other", tags: ["  #radio ", "", "#", " ", " # "]))
        XCTAssertEqual(try GameEventScriptHost.makeBuilder().build().handlerRevision, 0)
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
        assertThrows(.invalidName) { () throws(GesMessageError) in try host.wants("plain", tag: GesTagName("radio")) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["Radio"]) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["#réady"]) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["ok", "no tag"]) }
        assertThrows(.invalidTag) { () throws(GesMessageError) in try host.wants("Plain", tags: ["# radio"]) }
        XCTAssertThrowsError(try GesMessageTags(["ok", "no tag"]))

        // A not yet ready host checks its input as well.
        let loading = try GameEventScriptHost.makeBuilder().build()
        assertThrows(.invalidTag) { () throws(GesMessageError) in try loading.wants("Plain", tags: ["Radio"]) }
        assertThrows(.invalidName) { () throws(GesMessageError) in try loading.wants("plain") }
    }

    func testBothOverloadsGiveTheSameAnswers() throws {
        let host = try started(Self.filters + "\non undeliverable as rejected matching #wire without #muted { }")
        let sets: [[String]] = [[], ["radio"], ["radio", "command"], ["radio", "blocked"], ["lidar", "front"], ["ultrasonic", "rear", "stale"], ["wire"], ["wire", "muted"], ["other"], ["contactstatetracked"], ["contactstatetracker"]]
        for name in ["Signal", "Probe", "Plain", "Long", "Unknown"] {
            for set in sets {
                let expected = try host.wants(name, tags: GesMessageTags(set))
                XCTAssertEqual(expected, try host.wants(name, tags: set), "\(name) \(set)")
                XCTAssertEqual(expected, try host.wants(name, tags: set.map { " #" + $0 + "\t" }), "\(name) raw \(set)")
                XCTAssertEqual(expected, try host.wants(name, tags: Array(GesMessageTags(set))))
                if set.count == 1 { XCTAssertEqual(expected, try host.wants(name, tag: GesTagName(set[0])), "\(name) name \(set[0])") }
                if !expected { XCTAssertFalse(try host.receive(message(name, set)), "\(name) \(set)") }
            }
        }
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
            let radio = try GesTagName("radio")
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
                    if try host.wants("Signal", tag: radio) { answers += 1 }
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
            XCTAssertEqual(answers, 4000)
        #endif
    }

    func testAnUnsubscribedHandlerIsNotKeptByTheIndex() throws {
        let host = try started(nil)
        weak var unsubscribed: IgnoringHandler?
        var subscription = try subscribeAndAsk(host) { unsubscribed = $0 }
        XCTAssertTrue(subscription.unsubscribe())
        XCTAssertNil(unsubscribed)

        // A host that is not ready answers false without rebuilding the index.
        weak var reset: IgnoringHandler?
        subscription = try subscribeAndAsk(host) { reset = $0 }
        try host.reset()
        XCTAssertTrue(subscription.unsubscribe())
        XCTAssertNil(reset)
    }

    // Subscribes a native handler with a tag filter and asks wants, which indexes the filter.
    private func subscribeAndAsk(_ host: GameEventScriptHost, _ observe: (IgnoringHandler) -> Void) throws -> GesSubscription {
        let handler = IgnoringHandler()
        observe(handler)
        let subscription = try host.subscribe(GesMessageSignature(name: "Signal", parameters: ["value"]), handler: handler, matchingTags: ["radio"])
        XCTAssertTrue(try host.wants("Signal", tags: ["radio"]))
        return subscription
    }

    private final class IgnoringHandler: GesNativeMessageHandler {
        func handle(_ message: GameEventScriptMessage, context: GesContext) {}
    }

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
