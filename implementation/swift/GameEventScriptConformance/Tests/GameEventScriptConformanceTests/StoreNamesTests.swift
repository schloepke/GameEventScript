// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The printed text of a store is a recommendation that only its round trip makes normative, so the Markdown corpus checks
/// that printed stores load back; these tests pin the bare names a schema-typed store prints (specs/Documents.md#printing),
/// as C# `GesStoreNamesTests`.
final class StoreNamesTests: XCTestCase {
    private static let schemas = """
        schema :GeneratorState as { level: :Percentage, mode: :Tag(#eco, #boost) }
        handle @Generator of :GeneratorState with id :Number integer between 0 and 7
        message SetLevel(level: :Percentage)
        message Stop()
        messages GeneratorActions as (SetLevel, Stop)
        messages Halt as (Stop)
        schema :ViewState as {
          source: :Type handle
          actions: :HandlerSet optional
          label: :Text max 32 optional
          body: :Node optional
          nodes: :List(:Node) max 4 optional
          next: @View optional
        }
        schema :Node as {
          path: :Text max 64 path in source optional
          send: :Handler in actions optional
        }
        handle @View of :ViewState with id :Text max 32
        """

    private static func viewType() throws -> GesHandleType {
        try XCTUnwrap(try GesSchemaSet(sources: [GesSchemaSource(name: "views.gess", text: schemas)]).handleTypes.first { $0.name == "View" })
    }

    func testSchemaTypedStoresPrintBareNamesThatLoadBack() throws {
        let host = try start()
        let loaded = try load(
            host,
            """
            :Store(@View)
            main: [source: @Generator, actions: GeneratorActions, label: 'level', body: [path: level, send: SetLevel(level)], nodes: [[path: mode, send: Stop()]], next: @other]
            other: [source: :Type(@Generator), actions: :HandlerSet(Stop()), label: 'mode']
            plain: [source: :Type(@View), actions: :HandlerSet(Stop(), SetLevel(level)), body: [path: 'next']]
            """
        )
        XCTAssertEqual(loaded.reason, .none)
        let printed = try host.printStores()
        // Types, handlers, declared message sets and anchored Text print bare, also in nested records, which print as Maps; a
        // handler set no message set declares and a Text without an anchor keep their explicit forms.
        XCTAssertEqual(
            printed,
            """
            :Store(@View)
            main: [
              actions: GeneratorActions
              body: [path: level, send: SetLevel(level)]
              label: "level"
              next: @View:other
              nodes: [[path: mode, send: Stop()]]
              source: @Generator
            ]
            other: [actions: Halt, label: "mode", source: @Generator]
            plain: [actions: :HandlerSet(Stop(), SetLevel(level)), body: [path: next], source: @View]

            """
        )
        XCTAssertTrue(try host.loadStores(printed).isCommitted)
        XCTAssertEqual(try host.printStores(), printed)
    }

    func testAReferenceWhereOnlyATypeFitsNamesTheType() throws {
        let host = try start()
        // `@Generator` is the type under `source`, a reference under `next`, where `@Generator` names no entry.
        XCTAssertEqual(try load(host, ":Store(@View)\nGenerator: [source: @Generator, next: @Generator]\n").reason, .none)
        XCTAssertThrowsError(try host.loadStores(":Store(@View)\na: [source: @Generator, next: @missing]\n")) { error in
            XCTAssertEqual((error as? GesStoreError)?.diagnostics.map(\.code), ["store.unknownReference"])
        }
        XCTAssertThrowsError(try host.loadStores(":Store(@View)\na: [source: @Missing]\n")) { error in
            let diagnostics = (error as? GesStoreError)?.diagnostics ?? []
            XCTAssertEqual(diagnostics.count, 1)
            XCTAssertEqual(diagnostics.first?.code, "document.unknownName")
            XCTAssertEqual(diagnostics.first?.location.line, 2)
            XCTAssertEqual(diagnostics.first?.location.column, 13)
        }
    }

    private func load(_ host: GameEventScriptHost, _ document: String) throws -> GesStoreLoadResult {
        do {
            return try host.loadStores(document)
        } catch let error as GesStoreError {
            XCTFail(error.diagnostics.map { "\($0.code) \($0.location.line ?? 0):\($0.location.column ?? 0) \($0.message)" }.joined(separator: "; "))
            throw error
        }
    }

    private func start() throws -> GameEventScriptHost {
        let type = try Self.viewType()
        let program = try GesProgramBuilder().withHandleTypes([type], access: .writable).addScript("on Read(view as @View) { }").compile()
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
        _ = try host.load(program)
        return try host.startForTest()
    }
}
