// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import XCTest

@testable import GameEventScriptRuntime

/// The lifetime of a resolver's enumeration (specs/HostRuntime.md#stores), which the Markdown transport cannot observe:
/// the host releases the enumeration when it completes, fails, the read ends early or the invocation ends, and reads of
/// the same store share one running enumeration, as in the C# tests.
final class StoreEnumerationTests: XCTestCase {
    private static let schemas = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        """

    private static func schemaSet() throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "targets.gess", text: schemas)]) }

    private static func handleTypes() throws -> [GesHandleType] { try schemaSet().handleTypes }

    func testACompleteEnumerationIsReleasedAndAnsweredOnce() throws {
        let source = Entries(3)
        let (host, seen, errors) = try start("on Go { for target in @Target[:values] { emit Out(value: target.label) }\n  emit Out(value: @Target[:count]) }", source)

        try run(host)

        XCTAssertEqual(seen.seen, ["T1", "T2", "T3", "3"])
        XCTAssertEqual(errors.codes, [])
        XCTAssertEqual(source.enumerations, 1)
        XCTAssertEqual(source.released, 1)
        XCTAssertEqual(source.listings, 0)
    }

    func testAnEarlyEndReleasesTheEnumeration() throws {
        let source = Entries(3)
        let (host, seen, _) = try start("on Go { let hit be @Target[:values][:first c where c.label = 'T2']\n  emit Out(value: hit.label) }", source)

        try run(host)

        XCTAssertEqual(seen.seen, ["T2"])
        XCTAssertEqual(source.taken, 2)
        XCTAssertEqual(source.released, 1)
    }

    func testAThrowingEnumerationFailsTheHandlerAndIsReleased() throws {
        let source = Entries(3, throwAt: 2)
        let (host, seen, errors) = try start("on Go { for target in @Target[:values] { emit Out(value: target.label) } }", source)

        try run(host)

        XCTAssertEqual(seen.seen, ["T1"])
        XCTAssertEqual(errors.codes, [GesDiagnosticCodes.runtimeHandleResolveFailed])
        XCTAssertEqual(source.released, 1)
    }

    func testAnEntryOutOfKeyOrderFailsTheHandlerAndIsReleased() throws {
        let source = Entries(3, reversed: true)
        let (host, seen, errors) = try start("on Go { for target in @Target[:values] { emit Out(value: target.label) } }", source)

        try run(host)

        XCTAssertEqual(seen.seen, ["T3"])
        XCTAssertEqual(errors.codes, [GesDiagnosticCodes.runtimeHandleResolveFailed])
        XCTAssertEqual(source.released, 1)
    }

    func testNestedReadsShareTheRunningEnumeration() throws {
        let source = Entries(3)
        let (host, seen, errors) = try start(
            """
            on Go {
              for target in @Target[:values] {
                for key in @Target[:keys] { emit Out(value: target.label, key: key) }
                emit Out(value: @Target[:count])
              }
            }
            """,
            source
        )

        try run(host)

        XCTAssertEqual(errors.codes, [])
        XCTAssertEqual(seen.seen.count, 12)
        XCTAssertEqual(source.enumerations, 1)
        XCTAssertEqual(source.taken, 3)
        XCTAssertEqual(source.listings, 0)
        XCTAssertEqual(source.released, 1)
    }

    func testAFaultInTheLoopBodyReleasesTheRunningEnumeration() throws {
        let source = Entries(3)
        let (host, seen, errors) = try start("on Go(other as @Target) { for target in @Target[:values] { emit Out(value: other.label) } }", source)

        XCTAssertTrue(try host.receive(.init(name: "Go", arguments: [.init(name: "other", value: .handle(target(99)))])))
        _ = try host.runToCompletion()

        XCTAssertEqual(seen.seen, [])
        XCTAssertEqual(errors.codes, [GesDiagnosticCodes.runtimeHandleResolveFailed])
        XCTAssertEqual(source.released, 1)
    }

    func testACommitDuringAReadEndsTheEnumerationAndFailsTheReader() throws {
        let source = Entries(3)
        let (host, seen, errors) = try start("on Go { for target in @Target[:values] { emit Out(value: target.label) } }", source)
        XCTAssertTrue(try host.receive(.init(name: "Go")))
        for _ in 0..<1000 where source.taken == 0 { _ = try host.executeFrame(opcodeBudget: 1) }
        XCTAssertEqual(source.taken, 1)

        // No public path commits while a handler is paused; the VM hook stands in for a commit to the type.
        host.vm!.forgetHandleState(try target(1), -1, false)
        XCTAssertEqual(source.released, 1)
        _ = try host.runToCompletion()

        XCTAssertEqual(seen.seen, ["T1"])
        XCTAssertEqual(errors.codes, [GesDiagnosticCodes.runtimeHandleResolveFailed])
        XCTAssertEqual(source.taken, 1)
        XCTAssertEqual(source.enumerations, 1)
    }

    private func start(_ script: String, _ source: Entries) throws -> (GameEventScriptHost, SeenHandler, Errors) {
        let program = try GesProgramBuilder().importHandles(Self.schemaSet()).addScript("module main\n" + script).compile()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(source, for: Self.handleTypes()[0]).withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let seen = SeenHandler()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        _ = try host.subscribe(.init(name: "Out", parameters: ["value", "key"]), handler: seen)
        return (host, seen, errors)
    }

    private func run(_ host: GameEventScriptHost) throws {
        XCTAssertTrue(try host.receive(.init(name: "Go")))
        _ = try host.runToCompletion()
    }

    private func target(_ id: Int64) throws -> GesHandle { try GesHandle(typeName: "Target", id: .integer(id)) }

    private struct OfflineError: Error {}

    // Targets 1 to `count` labelled T1, T2, …; it resolves no single object, so every state comes from the enumeration.
    private final class Entries: GesHandleResolver {
        let count: Int64
        let throwAt: Int64
        let reversed: Bool
        var enumerations = 0
        var listings = 0
        var taken = 0
        var released = 0

        init(_ count: Int64, throwAt: Int64 = 0, reversed: Bool = false) {
            self.count = count
            self.throwAt = throwAt
            self.reversed = reversed
        }

        func resolve(_ call: GesHandleResolveCall) throws { throw OfflineError() }

        func handles(root: GesHandle?) throws -> [GesHandle]? {
            listings += 1
            return try (1...count).map { try GesHandle(typeName: "Target", id: .integer($0)) }
        }

        func enumerate(root: GesHandle?) throws -> GesHandleEnumeration? {
            enumerations += 1
            let release = Release(self)
            var index: Int64 = 0
            return GesHandleEnumeration { [self] in
                _ = release
                index += 1
                if index > count { return nil }
                if index == throwAt { throw OfflineError() }
                let id = reversed ? count + 1 - index : index
                taken += 1
                let state = GesValue.record(typeName: "Contact", [(key: "label", value: .text("T\(id)")), (key: "strength", value: .integer(id))])
                return (try GesHandle(typeName: "Target", id: .integer(id)), state)
            }
        }
    }

    // Counts the release of an enumeration, which ends it.
    private final class Release {
        let owner: Entries

        init(_ owner: Entries) { self.owner = owner }

        deinit { owner.released += 1 }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }

    private final class SeenHandler: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws {
            seen.append((0..<message.arguments.count).map { message.arguments.getAsText($0) }.joined())
        }
    }
}
