// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import XCTest

@testable @_spi(Network) import GameEventScriptRuntime

/// Markdown Conformance covers store reading (api/stores.md); these tests keep the argument checks, the lookups of the
/// result and the path arithmetic that the corpus reaches only through its file table.
final class StoreTests: XCTestCase {
    private static let schemas = """
        schema :Hull as { armor: :Number integer between 0 and 100 }
        handle @Hull of :Hull with id :Text max 32 versioned by hash(#ges)
        schema :Composition as { name: :Text max 64, hull: @Hull~, escort: @Unit optional }
        handle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)
        schema :Contact as { label: :Text max 16 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        handle @Slot of :Contact attached to @Unit with part :Number integer between 0 and 15

        """

    private struct Files: GesStoreFiles {
        let files: [(root: String, path: String, text: String)]

        init(_ files: (root: String, path: String, text: String)...) { self.files = files }

        func read(root: String, path: String) -> String? { files.first { $0.root == root && $0.path == path }?.text }
    }

    private func type(_ name: String) throws -> GesHandleType { try GesSchemaSet(sources: [GesSchemaSource(name: "units.gess", text: Self.schemas)]).handleType(name) }

    private func hulls() throws -> GesStore {
        try GesStore.read(
            type("Hull"),
            roots: [GesStoreRoot(name: "content", path: "hulls.gesd")],
            files: Files(("content", "hulls.gesd", ":Store(@Hull)\nlight: [armor: 20]\nheavy: [armor: 80]\n"))
        )
    }

    func testReadsEntriesWithPinnedDependenciesAndOrdersThemById() throws {
        let hulls = try hulls()
        let files = Files(
            ("content", "units.gesd", ":Store(@Unit)\nimport 'drones/all.gesd'\nscout: [name: 'Scout', hull: @Hull:light~]\n"),
            ("content", "drones/all.gesd", ":Store(@Unit)\nmodule drone {\n  gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escort: @scout]\n  brakk: import 'brakk.gesd'\n}\n"),
            ("content", "drones/brakk.gesd", ":Schema(:Composition)\nname: 'Brakk', hull: @Hull:light~, escort: @gnabblo\n")
        )

        let store = try GesStore.read(type("Unit"), roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: files, dependencies: [hulls])

        XCTAssertEqual(store.entries.map(\.id), ["drone.brakk", "drone.gnabblo", "scout"])
        XCTAssertEqual(store.module("drone").map(\.id), ["drone.brakk", "drone.gnabblo"])
        XCTAssertTrue(store.module("dron").isEmpty)
        XCTAssertNil(store["drone"])
        let brakk = try XCTUnwrap(store["drone.brakk"])
        XCTAssertEqual(brakk.origin.sourceName, "drones/all.gesd")
        XCTAssertEqual(brakk.origin.moduleName, "content")
        XCTAssertEqual(brakk.origin.line, 4)
        XCTAssertEqual(brakk.origin.column, 3)
        XCTAssertTrue(brakk.handle.hasVersion)
        let fields = try XCTUnwrap(brakk.value.asMap)
        XCTAssertEqual(fields.get("hull")?.handleValue, hulls["light"]?.handle)
        XCTAssertEqual(fields.get("escort")?.handleValue?.description, "@Unit:drone.gnabblo")
        XCTAssertNotEqual(store["drone.gnabblo"]?.handle, store["scout"]?.handle)
    }

    func testReportsEveryErrorWithASuggestion() throws {
        let files = Files(("content", "units.gesd", ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:light~, escort: @scuot]\nmodule drone {\n  a: [name: 'A', hull: @Hull:hevy~]\n}\n"))
        let unit = try type("Unit")
        let hulls = try hulls()

        XCTAssertThrowsError(try GesStore.read(unit, roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: files, dependencies: [hulls])) { error in
            guard let error = error as? GesStoreError else { return XCTFail("\(error)") }
            XCTAssertEqual(error.diagnostics.map(\.code), [GesStoreError.unknownReference, GesStoreError.unknownReference])
            XCTAssertEqual(error.diagnostics[0].suggestion, "scout")
            XCTAssertEqual(error.diagnostics[0].location.line, 2)
            XCTAssertEqual(error.diagnostics[1].suggestion, "heavy")
        }
    }

    func testRejectsRootsAndDependenciesItCannotRead() throws {
        let files = Files()
        let hulls = try hulls()
        let unit = try type("Unit")
        for (type, roots, dependencies) in [
            (unit, [GesStoreRoot(name: "a", path: "x"), GesStoreRoot(name: "a", path: "y")], [GesStore]()),
            (unit, [], [hulls, hulls]),
        ] {
            XCTAssertThrowsError(try GesStore.read(type, roots: roots, files: files, dependencies: dependencies)) { error in
                guard case GesApiError.invalidArgument = error else { return XCTFail("\(error)") }
            }
        }
        XCTAssertTrue(try GesStore.read(unit, roots: [], files: files).entries.isEmpty)
    }

    func testIndexesEntriesThroughProjectionsOfItsStateOnly() throws {
        let set = try GesSchemaSet(sources: [
            GesSchemaSource(
                name: "units.gess",
                text: Self.schemas + "projection :Named of :Composition as { name }\nprojection :Short of :Named as { name }\nprojection :Label of :Contact as { label }\n"
            )
        ])
        let store = try GesStore.read(
            set.handleType("Unit"),
            roots: [GesStoreRoot(name: "content", path: "units.gesd")],
            files: Files(("content", "units.gesd", ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:light~]\n")),
            dependencies: [try hulls()]
        )

        let named = try store.index(set.schema("Named"))
        let scout = try XCTUnwrap(store["scout"]).handle
        XCTAssertEqual(named.count, 1)
        XCTAssertEqual(named[0].projection, "Named")
        XCTAssertEqual(try named[0].withoutVersion().withProjection(""), scout.withoutVersion())
        XCTAssertTrue(named[0].hasVersion)
        XCTAssertNotEqual(named[0].version, scout.version)
        // A projection of a projection narrows the same state.
        XCTAssertEqual(try store.index(set.schema("Short")).count, 1)
        XCTAssertThrowsError(try store.index(set.schema("Composition")))
        XCTAssertThrowsError(try store.index(set.schema("Label")))
    }

    func testCombinesImportPathsWithinTheRoot() {
        XCTAssertEqual(GesStore.combine("a/b.gesd", "c.gesd"), "a/c.gesd")
        XCTAssertEqual(GesStore.combine("a/b.gesd", "/c.gesd"), "c.gesd")
        XCTAssertEqual(GesStore.combine("a/b.gesd", "../c.gesd"), "c.gesd")
        XCTAssertEqual(GesStore.combine("a/b.gesd", "./d//c.gesd"), "a/d/c.gesd")
        XCTAssertNil(GesStore.combine("a/b.gesd", "../../c.gesd"))
        XCTAssertNil(GesStore.combine("", ".."))
    }

    private static let sourceSchemas = """
        schema :Composition as { name: :Text max 16 }
        handle @Unit of :Composition with id :Text max 16 versioned by hash(#ges)
        handle @Repository with id :Text max 16 versioned by revision max 1000
        handle @File attached to @Repository with part :Text max 64
        handle @Stateless with id :Text max 16

        """

    private struct Source: GesStoreSource {
        let answer: (GesHandle, String) throws -> GesStoreFile

        func read(root: GesHandle, path: String) throws -> GesStoreFile { try answer(root, path) }
    }

    private struct Offline: Error {}

    private func sourceType(_ name: String) throws -> GesHandleType {
        try GesSchemaSet(sources: [GesSchemaSource(name: "sources.gess", text: Self.sourceSchemas)]).handleType(name)
    }

    private func content() throws -> GesHandle { try GesHandle(parsing: "@Repository:content") }

    private func readUnits(_ answer: @escaping (GesHandle, String) throws -> GesStoreFile) throws -> GesStore {
        try GesStore.read(sourceType("Unit"), roots: [GesStoreSourceRoot(handle: content(), path: "units.gesd")], source: Source(answer: answer))
    }

    func testReadsFromRootHandlesAndPinsTheVersionOfTheFirstAnswer() throws {
        var requested: [String] = []
        let store = try readUnits { root, path in
            requested.append("\(root) \(path)")
            return path == "units.gesd"
                ? GesStoreFile(text: ":Store(@Unit)\nimport 'more.gesd'\nscout: [name: 'Scout']\n", version: .integer(9))
                : GesStoreFile(text: ":Store(@Unit)\none: [name: 'One']\n")
        }

        XCTAssertEqual(requested, ["@Repository:content units.gesd", "@Repository:content~9 more.gesd"])
        XCTAssertEqual(store.sources.map(\.description), ["@Repository:content~9"])
        XCTAssertEqual(store["one"]?.origin.moduleName, "@Repository:content")

        let unit = try sourceType("Unit")
        let call = GesHandleResolveCall()
        let scout = try XCTUnwrap(store["scout"])
        call.begin(try GesHandle(typeName: "Unit", id: .text("scout")), unit, nil, 0)
        try store.resolve(call)
        XCTAssertEqual(call.answer, .state)
        XCTAssertEqual(call.record, scout.value)
        XCTAssertEqual(call.version, scout.handle.version)
        call.begin(try GesHandle(typeName: "Unit", id: .text("ghost")), unit, nil, 0)
        try store.resolve(call)
        XCTAssertEqual(call.answer, .missing)
        call.end()
    }

    func testFailsOnInvalidOrChangingVersionsAndPassesSourceErrorsOn() {
        XCTAssertThrowsError(try readUnits { _, _ in .missing }) { error in
            XCTAssertEqual((error as? GesStoreError)?.diagnostics.first?.code, GesStoreError.importMissing, "\(error)")
        }
        XCTAssertThrowsError(try readUnits { _, _ in GesStoreFile(text: ":Store(@Unit)\n", version: .bytes([1])) }) { error in
            XCTAssertEqual((error as? GesHandleError)?.code, GesDiagnosticCodes.runtimeHandleResolveFailed, "\(error)")
        }
        var version: Int64 = 1
        XCTAssertThrowsError(
            try readUnits { _, path in
                defer { version += 1 }
                return GesStoreFile(text: path == "units.gesd" ? ":Store(@Unit)\nimport 'more.gesd'\n" : ":Store(@Unit)\n", version: .integer(version))
            }
        ) { error in
            XCTAssertEqual((error as? GesHandleError)?.code, GesDiagnosticCodes.runtimeHandleVersionMismatch, "\(error)")
        }
        XCTAssertThrowsError(try readUnits { _, _ in throw Offline() }) { error in XCTAssertTrue(error is Offline, "\(error)") }
    }

    func testRejectsRootHandlesWithAPartTwiceGivenRootsAndTypesWithoutAStore() throws {
        let source = Source { _, _ in .missing }
        let unit = try sourceType("Unit")
        let content = try content()
        for (type, roots) in [
            (unit, [GesStoreSourceRoot(handle: try GesHandle(parsing: "@File:content/units.gesd"), path: "units.gesd")]),
            (unit, [GesStoreSourceRoot(handle: content, path: "a.gesd"), GesStoreSourceRoot(handle: content, path: "b.gesd")]),
            (try sourceType("Stateless"), []),
            (try sourceType("File"), []),
        ] {
            XCTAssertThrowsError(try GesStore.read(type, roots: roots, source: source)) { error in
                guard case GesApiError.invalidArgument = error else { return XCTFail("\(error)") }
            }
        }
        XCTAssertTrue(try GesStore.read(unit, roots: [], source: source).sources.isEmpty)
    }

    func testCreatesStoresFromHandlesAndStatesThatPrintAndReadBack() throws {
        let target = try type("Target")
        let store = try GesStore(
            target,
            entries: [
                (try GesHandle(typeName: "Target", id: .integer(9)), .record(typeName: "Contact", [("label", .text("Nine"))])),
                (try GesHandle(typeName: "Target", id: .integer(3)), .record(typeName: "Contact", [("label", .text("Three"))])),
            ]
        )
        XCTAssertEqual(store.entries.map(\.id), ["3", "9"])
        XCTAssertEqual(store["3"]?.origin.sourceName, "")
        XCTAssertNil(store["3"]?.origin.line)
        let printed = try store.text()
        XCTAssertEqual(printed, ":Store(@Target)\n3: [label: \"Three\"]\n9: [label: \"Nine\"]\n")
        let read = try GesStore.read(target, roots: [GesStoreRoot(name: "content", path: "targets.gesd")], files: Files(("content", "targets.gesd", printed)))
        XCTAssertEqual(read.entries.map(\.id), store.entries.map(\.id))
        XCTAssertEqual(read.entries.map(\.handle), store.entries.map(\.handle))
        XCTAssertEqual(read.entries.map(\.value), store.entries.map(\.value))

        // A type versioned by hash gets the content hash of each state, as reading gives it; a passed version is not kept.
        let hulls = try hulls()
        let created = try GesStore(try type("Hull"), entries: hulls.entries.map { (try $0.handle.withVersion(.bytes([UInt8](repeating: 0, count: 32))), $0.value) })
        XCTAssertEqual(created.entries.map(\.handle), hulls.entries.map(\.handle))
        XCTAssertEqual(try created.text(), try hulls.text())
    }

    func testRejectsEntriesThatDoNotFitTheType() throws {
        let target = try type("Target")
        let label = GesValue.record(typeName: "Contact", [("label", .text("x"))])

        func rejects(_ type: GesHandleType, _ entries: [(handle: GesHandle, state: GesValue)], file: StaticString = #filePath, line: UInt = #line) {
            XCTAssertThrowsError(try GesStore(type, entries: entries), file: file, line: line) { error in
                guard case GesApiError.invalidArgument = error else { return XCTFail("\(error)", file: file, line: line) }
            }
        }

        rejects(try sourceType("Stateless"), [])
        for text in ["@Unit:a", "@Target:'a'", "@Target:70000", "@Target:1~#live"] { rejects(target, [(try GesHandle(parsing: text), label)]) }
        rejects(target, [(try GesHandle(typeName: "Target", id: .integer(1)).withProjection("Contact"), label)])
        let one = try GesHandle(parsing: "@Target:1")
        rejects(target, [(one, label), (one, label)])
        rejects(target, [(one, .record(typeName: "Hull", [("armor", .integer(1))]))])
        rejects(target, [(one, .record(typeName: "Contact", [("label", .text(String(repeating: "x", count: 17)))]))])
        rejects(target, [(one, .text("x"))])
        rejects(try type("Slot"), [(try GesHandle(parsing: "@Slot:a"), label)])
        XCTAssertEqual(try GesStore(try type("Slot"), entries: [(try GesHandle(parsing: "@Slot:a/3"), label)]).entries.count, 1)
        rejects(try type("Slot"), [(try GesHandle(parsing: "@Slot:a/16"), label)])
        let empty = try GesStore(target, entries: [])
        XCTAssertThrowsError(try GesStore.text([empty, try GesStore(target, entries: [])])) { error in
            guard case GesApiError.invalidArgument = error else { return XCTFail("\(error)") }
        }
    }

    // Entries of every kind of rule, one per line; some fail.
    private static let mixedSchemas = """
        schema :Data as { hp: :Number, spot: :Point(m) }
        schema :Name as { name: :Text max 8 key, type: :Type schema optional }
        schema :Node as {
          kind: :Tag(#row, #text) block word
          text: :Text max 8 optional block value
          children: :List(:Node) max 4 depth 2 optional block body
        }
        schema :View as {
          source: :Type schema
          names: :List(:Name) max 4 default []
          path: :Text max 16 path in source optional
          first: :Text max 8 name in names optional
          value: :Text max 4 | :Number integer between 0 and 9 | :List(:Text max 4 | :Number) max 3
          both: :List(:Number) exactly 2 default 0
          body: :Node optional
        }
        handle @View of :View with id :Text max 16 versioned by hash(#ges)

        """

    private static let mixedEntries = [
        "[source: :Data, value: 'a']",
        "[source: :Data, value: 5, path: hp]",
        "[path: 'spot.x', names: [[name: 'a'], [name: 'b', type: :Node]], first: b, value: ['a', 5], source: :Data]",
        "[source: :Data, path: 'none', value: 5]",
        "[source: :Data, value: 12]",
        "[source: :Data, value: ['a', 'long text']]",
        "[source: :Data, value: [1, 2], both: [3], body: row { text 'a', text 'b' }]",
        "[source: :Data, value: [1, 2], both: [3, 4, 5]]",
        "[value: 1]",
        "[source: :Missing, value: 1]",
        "[source: :Data, value: 1, first: 'b', names: [[name: 'a']]]",
        "[source: :Data, value: 1, names: [[name: 'a'], [name: 'a']]]",
        "[source: :Data, value: 1, body: row { row { row { text 'a' } } }]",
        "[source: :Data, value: 1, body: other { text 'a' }]",
        "[source: :Data, value: 1, other: 2]",
        "[source: :Data, value: 1, first: 'a', names: [[name: 'a']], body: text 'a']",
    ]

    /// The check of an entry takes nothing over from the entries before it.
    func testEveryEntryIsCheckedAsIfItWereAlone() throws {
        let type = try GesSchemaSet(parsing: Self.mixedSchemas).handleType("View")

        func read(_ entries: String) throws -> (store: GesStore?, errors: [String]) {
            do {
                let files = Files(("content", "views.gesd", ":Store(@View)\n" + entries + "\n"))
                return (try GesStore.read(type, roots: [GesStoreRoot(name: "content", path: "views.gesd")], files: files), [])
            } catch let error as GesStoreError {
                return (nil, error.diagnostics.map { "\($0.code) \($0.location.line),\($0.location.column) \($0.fieldPath) \($0.message)" })
            }
        }

        var random = SplitMix(state: 20_261_226)
        for _ in 0..<20 {
            let lines = (0..<60).map { "e\($0): \(Self.mixedEntries.randomElement(using: &random)!)" }
            var errors: [String] = []
            var states: Set<String> = []
            var valid: [String] = []
            for (index, line) in lines.enumerated() {
                // The entry stands on its line of the whole store, so that its diagnostics are the same texts.
                let alone = try read(String(repeating: "\n", count: index) + line)
                errors += alone.errors
                guard let entry = alone.store?.entries.first else { continue }
                valid.append(line)
                states.insert("\(entry.handle) \(entry.value)")
            }
            XCTAssertFalse(errors.isEmpty)
            XCTAssertEqual(try read(lines.joined(separator: "\n")).errors, errors)
            let together = try XCTUnwrap(try read(valid.joined(separator: "\n")).store)
            XCTAssertEqual(together.entries.count, valid.count)
            XCTAssertEqual(Set(together.entries.map { "\($0.handle) \($0.value)" }), states)
        }
    }

    private struct SplitMix: RandomNumberGenerator {
        var state: UInt64

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var value = state
            value = (value ^ (value >> 30)) &* 0xBF58_476D_1CE4_E5B9
            value = (value ^ (value >> 27)) &* 0x94D0_49BB_1331_11EB
            return value ^ (value >> 31)
        }
    }
}
