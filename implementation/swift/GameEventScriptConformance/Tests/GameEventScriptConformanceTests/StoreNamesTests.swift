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

    private static func schemaSet() throws -> GesSchemaSet { try GesSchemaSet(sources: [GesSchemaSource(name: "views.gess", text: schemas)]) }

    private static func viewType() throws -> GesHandleType { try schemaSet().handleType("View") }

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

    func testStoresPrintWithoutAHostAsTheHostPrintsThem() throws {
        // One schema set gives the host and the stores the same types.
        let set = try GesSchemaSet(sources: [GesSchemaSource(name: "views.gess", text: Self.schemas)])
        let view = try set.handleType("View")
        let generator = try set.handleType("Generator")
        let program = try GesProgramBuilder().importHandles(set, access: .writable, "View").addScript("on Read(view as @View) { }").compile()
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(view).withHandleStorage(generator).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        let loaded = try load(
            host,
            """
            :Store(@Generator, @View)
            @Generator {
              3: [level: 40%, mode: #boost]
              1: [level: 0%, mode: #eco]
            }
            @View {
              main: [source: @Generator, actions: GeneratorActions, body: [path: level, send: SetLevel(level)], next: @other]
              other: [source: :Type(@Generator), actions: :HandlerSet(Stop()), label: 'mode']
            }
            """
        )
        XCTAssertEqual(loaded.reason, .none)
        let printed = try host.printStores()
        let single = try host.printStores(["View"])

        // Read back and printed without a host, one type or several, the text is the host's.
        let files = Files(files: [("all", "all.gesd", printed), ("views", "views.gesd", single)])
        let read = try GesStore.read([generator, view], roots: [GesStoreRoot(name: "all", path: "all.gesd")], files: files)
        XCTAssertEqual(try GesStore.text(read), printed)
        XCTAssertEqual(try GesStore.read(view, roots: [GesStoreRoot(name: "views", path: "views.gesd")], files: files).text(), single)
        XCTAssertEqual(try read[1].text(), single)
        XCTAssertEqual(try GesStore.text([read[1], read[0]]), try host.printStores(["View", "Generator"]))
        XCTAssertEqual(try GesStore.text([]), "")

        // Stores created from handles and states print the same, in any entry order; a type without entries has no section.
        var created: [GesStore] = []
        for store in read {
            var entries: [(handle: GesHandle, state: GesValue)] = []
            let enumeration = try XCTUnwrap(store.enumerate(root: nil))
            while let entry = try enumeration.next() { entries.insert(entry, at: 0) }
            created.append(try GesStore(store.type, entries: entries))
        }
        XCTAssertEqual(try GesStore.text(created), printed)
        XCTAssertEqual(created[1].entries.map(\.id), read[1].entries.map(\.id))
        XCTAssertEqual(created[1].entries.map(\.handle), read[1].entries.map(\.handle))
        XCTAssertTrue(try GesStore.text([GesStore(generator, entries: []), created[1]]).hasPrefix(":Store(@Generator, @View)\n@View {\n  main: [\n"))
        XCTAssertEqual(try GesStore(view, entries: []).text(), ":Store(@View)\n")

        // The format applies as in a document.
        XCTAssertTrue(try GesStore.text(created, format: GesDocumentFormat(indentation: 4)).hasPrefix(":Store(@Generator, @View)\n@Generator {\n    1: [level: 0%, mode: #eco]\n"))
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
        let program = try GesProgramBuilder().importHandles(Self.schemaSet(), access: .writable, "View").addScript("on Read(view as @View) { }").compile()
        let host = try GameEventScriptHost.makeBuilder().withHandleStorage(type).build()
        _ = try host.load(program)
        return try host.startForTest()
    }

    private struct Files: GesStoreFiles {
        let files: [(root: String, path: String, text: String)]

        func read(root: String, path: String) -> String? { files.first { $0.root == root && $0.path == path }?.text }
    }
}
