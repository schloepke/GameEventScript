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

    func testAPresentFieldCountOutsideTheShapeIsRejected() {
        XCTAssertThrowsError(try GesValue.record(CountingSource(present: 5)))
        XCTAssertThrowsError(try GesValue.record(CountingSource(present: -1)))
    }
}
