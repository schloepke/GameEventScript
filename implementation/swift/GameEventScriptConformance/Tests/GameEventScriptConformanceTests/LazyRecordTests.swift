// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The Swift details of lazy Records that the value-based corpus cannot observe: which fields a source is asked for and how
/// often, the validation of shapes and sources, and that a field read neither builds the map nor reads other fields.
/// Mirrors the C# tests (GesLazyRecordTests).
final class LazyRecordTests: XCTestCase {
    private static let shape = try! GesRecordShape(typeName: "Contact", fieldNames: ["label", "range", "target", "trail"], fieldKinds: [.cached, .plain, .handle, .nested])

    // label: "rock", range: absent, target: a handle, trail: a List; counts the reads of each field.
    private final class CountingSource: GesRecordSource {
        var reads = [0, 0, 0, 0]
        let presentFieldCount: Int

        init(present: Int = 3) { presentFieldCount = present }

        var shape: GesRecordShape { LazyRecordTests.shape }

        func field(_ index: Int) -> GesValue {
            reads[index] += 1
            switch index {
            case 0: return .text("rock")
            case 2: return .handle(try! GesHandle(typeName: "Target", id: .integer(7)))
            case 3: return .list([.integer(1)])
            default: return .nothing
            }
        }
    }

    func testShapesRejectInvalidDeclarations() throws {
        XCTAssertThrowsError(try GesRecordShape(typeName: "Contact", fieldNames: ["a", "a"], fieldKinds: [.plain, .plain]))
        XCTAssertThrowsError(try GesRecordShape(typeName: "Contact", fieldNames: ["a"], fieldKinds: []))
        XCTAssertEqual(Self.shape.index(of: "target"), 2)
        XCTAssertNil(Self.shape.index(of: "missing"))
        XCTAssertEqual(Self.shape.fieldCount, 4)
    }

    func testCreationReadsOnlyHandleAndNestedFields() throws {
        let source = CountingSource()
        let value = try GesValue.record(source)
        XCTAssertEqual(source.reads, [0, 0, 1, 1])
        XCTAssertTrue(value.recordSource === source)
        XCTAssertEqual(value.length, 3)
        XCTAssertEqual(source.reads, [0, 0, 1, 1])
    }

    func testCachedAndNestedFieldsAreReadOncePlainAndHandleFieldsOnEachRead() throws {
        let source = CountingSource()
        let value = try GesValue.record(source)
        for _ in 0..<3 {
            XCTAssertEqual(value["label"], .text("rock"))
            XCTAssertTrue(value["range"].isNothing)
            XCTAssertEqual(value["target"].valueKind, .handle)
            XCTAssertEqual(value["trail"].length, 1)
        }
        XCTAssertEqual(source.reads, [1, 3, 4, 1])
    }

    func testScriptFieldReadsDoNotBuildTheRecord() throws {
        let source = CountingSource()
        let program = try GesProgramBuilder().addScript("module main\non Seen(contact) { emit Out(label: contact.label, again: contact.label, other: contact.missing) }").compile()
        let host = try GameEventScriptHost.makeBuilder().build()
        _ = try host.load(program)
        _ = try host.startForTest()
        XCTAssertTrue(try host.receive(.init(name: "Seen", arguments: [.init(name: "contact", value: .record(source))])))
        _ = try host.runToCompletion()
        // The handle field is read at creation and once more by the ref scan of Receive.
        XCTAssertEqual(source.reads, [1, 0, 2, 1])
    }

    func testWholeRecordUsesBuildTheMapOnce() throws {
        let source = CountingSource()
        let value = try GesValue.record(source)
        let eager = GesValue.record(
            typeName: "Contact",
            [("label", .text("rock")), ("target", .handle(try GesHandle(typeName: "Target", id: .integer(7)))), ("trail", .list([.integer(1)]))]
        )
        XCTAssertEqual(eager, value)
        XCTAssertEqual(eager.hashValue, value.hashValue)
        XCTAssertEqual(eager.toText, value.toText)
        XCTAssertEqual(try eager.json(), try value.json())
        XCTAssertEqual(source.reads, [1, 1, 2, 1])
    }

    func testANestedLazyRecordSharedByTwoRecordsChargesTheDeliveredOne() throws {
        // The instructions of `Show` fit a budget of 5 with an eager child; building the four declared fields of a lazy
        // child exceeds it.
        let script = "on Show(squad) { emit Out(text: squad.leader as :Text) }"
        let eager = try host(script, maxExecutionSteps: 5)
        try show(eager, squad(.record(typeName: "Contact", [("label", .text("rock"))])))
        XCTAssertEqual(try eager.runToCompletion().state, .completed)

        let unshared = try host(script, maxExecutionSteps: 5)
        try show(unshared, squad(.record(CountingSource())))
        XCTAssertEqual(try unshared.runToCompletion().state, .runtimeLimitReached)

        let child = try GesValue.record(CountingSource())
        let first = try squad(child)
        let shared = try host(script, maxExecutionSteps: 5)
        try show(shared, squad(child))
        XCTAssertEqual(try shared.runToCompletion().state, .runtimeLimitReached)
        withExtendedLifetime(first) {}
    }

    // A holder links itself to the lazy Records it holds without a reference and leaves them when it is freed (Doctrine-2, R6):
    // a child that outlives its holders charges a later holder or itself, and walking its holders touches no freed one. A map
    // is charged once, so each check takes a child of its own. Address Sanitizer reports a missed removal as a use after free.
    func testANestedLazyRecordOutlivesItsHolders() throws {
        let held = try GesValue.record(CountingSource())
        let alone = try GesValue.record(CountingSource())
        // Read by two holders each, one directly, one through a List; all four are freed.
        do {
            for child in [held, alone] {
                let first = try squad(child)
                let second = try squad(.list([child, .integer(1)]))
                XCTAssertEqual(first["leader"].length, 3)
                XCTAssertEqual(second["leader"].length, 2)
            }
        }
        let script = "on Show(squad) { emit Out(text: squad.leader as :Text) }"
        let later = try host(script, maxExecutionSteps: 5)
        try show(later, squad(held))
        XCTAssertEqual(try later.runToCompletion().state, .runtimeLimitReached)

        let whole = "on Show(squad) { emit Out(text: squad as :Text) }"
        let eager = try host(whole, maxExecutionSteps: 5)
        try show(eager, .record(typeName: "Contact", [("label", .text("rock"))]))
        XCTAssertEqual(try eager.runToCompletion().state, .completed)
        let itself = try host(whole, maxExecutionSteps: 5)
        try show(itself, alone)
        XCTAssertEqual(try itself.runToCompletion().state, .runtimeLimitReached)
    }

    // A chain of holders whose top is freed: the middle one leaves it, and a new top above it pays for the bottom Record.
    func testAChainOfLazyRecordsChargesANewTopAfterTheOldOneIsFreed() throws {
        let script = "on Show(squad) { emit Out(text: squad.leader.leader as :Text) }"
        let eager = try host(script, maxExecutionSteps: 6)
        try show(eager, squad(squad(.record(typeName: "Contact", [("label", .text("rock"))]))))
        XCTAssertEqual(try eager.runToCompletion().state, .completed)

        let child = try GesValue.record(CountingSource())
        let middle = try squad(child)
        do {
            let top = try squad(middle)
            XCTAssertEqual(top["leader"]["leader"].length, 3)
        }
        let lazy = try host(script, maxExecutionSteps: 6)
        try show(lazy, squad(middle))
        XCTAssertEqual(try lazy.runToCompletion().state, .runtimeLimitReached)
    }

    // Many holders of one child, some freed from the front, the middle and the end: the walk over the live ones finds the
    // delivered holder.
    func testAChildWithManyHoldersChargesALiveOne() throws {
        let child = try GesValue.record(CountingSource())
        var holders: [GesValue] = try (0..<8).map { _ in try squad(child) }
        for holder in holders { XCTAssertEqual(holder["leader"].length, 3) }
        holders.remove(at: 3)
        holders.remove(at: 0)
        holders.removeLast()
        let shared = try host("on Show(squad) { emit Out(text: squad.leader as :Text) }", maxExecutionSteps: 5)
        try show(shared, holders[2])
        XCTAssertEqual(try shared.runToCompletion().state, .runtimeLimitReached)
    }

    private static let squadShape = try! GesRecordShape(typeName: "Squad", fieldNames: ["leader"], fieldKinds: [.nested])

    private final class SquadSource: GesRecordSource {
        let leader: GesValue

        init(_ leader: GesValue) { self.leader = leader }

        var shape: GesRecordShape { LazyRecordTests.squadShape }
        var presentFieldCount: Int { 1 }

        func field(_ index: Int) -> GesValue { leader }
    }

    private func squad(_ leader: GesValue) throws -> GesValue { try .record(SquadSource(leader)) }

    private func show(_ host: GameEventScriptHost, _ squad: GesValue) throws {
        XCTAssertTrue(try host.receive(.init(name: "Show", arguments: [.init(name: "squad", value: squad)])))
    }

    private func host(_ script: String, maxExecutionSteps: Int) throws -> GameEventScriptHost {
        let program = try GesProgramBuilder().addScript("module main\n" + script).compile()
        var limits = GesRuntimeLimits()
        limits.maxExecutionSteps = maxExecutionSteps
        let host = try GameEventScriptHost.makeBuilder().withRuntimeLimits(limits).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        return host
    }

    func testAPresentFieldCountOutsideTheShapeIsRejected() {
        XCTAssertThrowsError(try GesValue.record(CountingSource(present: 5)))
        XCTAssertThrowsError(try GesValue.record(CountingSource(present: -1)))
    }
}
