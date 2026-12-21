// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/stores.gess: typed stores that read their entries into
/// models, look them up by id and module, take the stores they depend on and resolve their handles like GesStore.
final class GeneratedStoreCodeTests: XCTestCase {
    private struct Files: GesStoreFiles {
        let files: [(root: String, path: String, text: String)]

        init(_ files: (String, String, String)...) { self.files = files.map { (root: $0.0, path: $0.1, text: $0.2) } }

        func read(root: String, path: String) -> String? { files.first { $0.root == root && $0.path == path }?.text }
    }

    private func hulls() throws -> StoreModel.HullStore {
        try StoreModel.HullStore.read(
            roots: [GesStoreRoot(name: "content", path: "hulls.gesd")],
            files: Files(("content", "hulls.gesd", ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n"))
        )
    }

    private let units = Files(
        (
            "content", "units.gesd",
            ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:light~, escorts: [], speed: 120m/s]\nmodule drone {\n"
                + "  gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escorts: [@scout], speed: 40m/s]\n"
                + "  brakk: [name: 'Brakk', hull: @Hull:light~, escorts: [@scout, @gnabblo], speed: 60m/s]\n}\n"
        )
    )

    func testReadsEntriesIntoModelsAndLooksThemUp() throws {
        let hulls = try hulls()
        let store = try StoreModel.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: units, hull: hulls)

        XCTAssertEqual(store.entries.map(\.id), ["drone.brakk", "drone.gnabblo", "scout"])
        XCTAssertEqual(store.entries.map(\.handle), store.index)
        XCTAssertEqual(store.module("drone").map(\.id), ["drone.brakk", "drone.gnabblo"])
        XCTAssertTrue(store.module("dron").isEmpty)
        XCTAssertNil(store["drone"])
        XCTAssertTrue(store.sources.isEmpty)
        let brakk = try XCTUnwrap(store["drone.brakk"])
        XCTAssertEqual(brakk.handle, StoreModel.UnitHandle(uncheckedId: "drone.brakk"))
        XCTAssertEqual(brakk.value.name, "Brakk")
        XCTAssertEqual(brakk.value.speed, 60)
        XCTAssertEqual(brakk.value.hull.withoutVersion(), try XCTUnwrap(hulls["light"]).handle)
        XCTAssertNotNil(brakk.value.hull.version)
        XCTAssertEqual(brakk.value.escorts, [StoreModel.UnitHandle(uncheckedId: "scout"), StoreModel.UnitHandle(uncheckedId: "drone.gnabblo")])
        XCTAssertEqual(brakk.origin.line, 5)
        XCTAssertEqual(hulls["heavy"]?.value.armor, 80)
        XCTAssertEqual(store.store.type.name, "Unit")
    }

    func testWritesDocumentsAndStoresThatReadBackToTheSameEntries() throws {
        let hulls = try hulls()
        let store = try StoreModel.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: units, hull: hulls)

        // A model prints the document that init(document:) and the document type read back.
        let gnabblo = try XCTUnwrap(store["drone.gnabblo"]).value
        let text = try gnabblo.document()
        XCTAssertTrue(text.hasPrefix(":Schema(:Unit)\n"), text)
        XCTAssertEqual(try StoreModel.Unit(document: text), gnabblo)
        XCTAssertEqual(try StoreModel.Document(document: text), .unit(gnabblo))
        XCTAssertEqual(try StoreModel.Unit(document: try gnabblo.document(format: GesDocumentFormat(indentation: 4, lineWidth: 20))), gnabblo)

        // A store created from typed entries in any order holds them as the read one does and prints the same document.
        let created = try StoreModel.UnitStore(entries: store.entries.reversed().map { (handle: $0.handle, state: $0.value) })
        XCTAssertEqual(created.entries.map(\.id), store.entries.map(\.id))
        XCTAssertEqual(created.entries.map(\.handle), store.entries.map(\.handle))
        XCTAssertEqual(created.entries.map(\.value), store.entries.map(\.value))
        XCTAssertEqual(created.index, store.index)
        XCTAssertEqual(created.index(StoreModel.UnitDisplay.self), store.index(StoreModel.UnitDisplay.self))
        XCTAssertEqual(created.entries[0].origin.sourceName, "")
        XCTAssertEqual(created.store.type.name, "Unit")
        XCTAssertEqual(try created.text(), try store.text())
        XCTAssertEqual(try created.text(), try created.store.text())

        // Reading the printed store gives the same entries back.
        let reread = try StoreModel.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: Files(("content", "units.gesd", try created.text())), hull: hulls)
        XCTAssertEqual(reread.entries.map(\.id), created.entries.map(\.id))
        XCTAssertEqual(reread.entries.map(\.handle), created.entries.map(\.handle))
        XCTAssertEqual(reread.entries.map(\.value), created.entries.map(\.value))

        // Several typed stores print as one document through their untyped stores.
        let createdHulls = try StoreModel.HullStore(entries: [(handle: StoreModel.HullHandle(uncheckedId: "light"), state: StoreModel.Hull(name: "Light", armor: 20))])
        XCTAssertTrue(try GesStore.text([createdHulls.store, created.store]).hasPrefix(":Store(@Hull, @Unit)\n"))

        // Entries are checked as the untyped store checks them.
        let light = StoreModel.HullHandle(uncheckedId: "light")
        XCTAssertThrowsError(try StoreModel.HullStore(entries: [(light, StoreModel.Hull(name: "Light", armor: 20)), (light, StoreModel.Hull(name: "Other", armor: 30))]))
        XCTAssertThrowsError(try StoreModel.HullStore(entries: [(light, StoreModel.Hull(name: "Light", armor: 2000))]))
        XCTAssertThrowsError(try StoreModel.UnitStore(entries: [(store.index(StoreModel.UnitDisplay.self)[0], gnabblo)]))
        XCTAssertTrue(try StoreModel.HullStore(entries: []).entries.isEmpty)
    }

    func testOrdersAndLooksUpIdsByScalarValue() throws {
        // U+FF01 orders before U+1F600 by scalar value, where UTF-16 code units would put U+1F600 first; the generated
        // lookup must search the entries in the order the untyped store sorts them.
        let ids = ["\u{1F600}", "z", "\u{FF01}", "m.\u{1F600}", "m.\u{FF01}", "m.z"]
        let hulls = try StoreModel.HullStore(entries: ids.map { (handle: StoreModel.HullHandle(uncheckedId: $0), state: StoreModel.Hull(name: $0, armor: 1)) })
        XCTAssertEqual(hulls.entries.map(\.value.name), ["m.z", "m.\u{FF01}", "m.\u{1F600}", "z", "\u{FF01}", "\u{1F600}"])
        for entry in hulls.entries { XCTAssertEqual(hulls[entry.id]?.value.name, entry.value.name, entry.id) }
        XCTAssertEqual(hulls.module("m").map(\.value.name), ["m.z", "m.\u{FF01}", "m.\u{1F600}"])
        XCTAssertNil(hulls["\u{FFFF}"])
    }

    func testNarrowsEntriesToProjectionsAndIndexesTheirVersions() throws {
        let files = Files(
            (
                "content", "units.gesd",
                ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:light~, escorts: [], speed: 120m/s, look: [icon: 'eye']]\n"
                    + "module drone {\n  brakk: [name: 'Brakk', hull: @Hull:light~, escorts: [@scout], speed: 60m/s]\n}\n"
            )
        )
        let store = try StoreModel.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: files, hull: try hulls())

        var scout = try XCTUnwrap(store["scout"]).value
        let display = StoreModel.UnitDisplay(scout)
        XCTAssertEqual(display, StoreModel.UnitDisplay(name: "Scout", hull: scout.hull, icon: "eye"))
        scout.look?.icon = "ear"
        XCTAssertEqual(display.icon, "eye")
        // An absent optional Record on the path leaves the taken field absent.
        XCTAssertNil(StoreModel.UnitDisplay(try XCTUnwrap(store["drone.brakk"]).value).icon)
        XCTAssertEqual(StoreModel.UnitLabel(display).name, "Scout")
        XCTAssertEqual(StoreModel.UnitLabel(display), StoreModel.UnitLabel(scout))

        let displays = store.index(StoreModel.UnitDisplay.self)
        let labels = store.index(StoreModel.UnitLabel.self)
        XCTAssertEqual(displays.map { $0.withoutVersion() }, store.index)
        XCTAssertTrue(displays.allSatisfy { $0.version != nil })
        // Each projection has its own content hash.
        XCTAssertNotEqual(displays[1].version, labels[1].version)
        XCTAssertEqual(store.module("drone", StoreModel.UnitLabel.self), [labels[0]])
        XCTAssertTrue(store.module("dron", StoreModel.UnitDisplay.self).isEmpty)

        // A projected handle keeps its projection through every conversion; equality ignores it.
        XCTAssertEqual(displays[0].projection, "UnitDisplay")
        XCTAssertEqual(displays[0].toHandle().projection, "UnitDisplay")
        XCTAssertEqual(displays[0].withoutVersion().projection, "UnitDisplay")
        XCTAssertEqual(try StoreModel.UnitHandle(displays[0].toHandle()).projection, "UnitDisplay")
        XCTAssertEqual(labels[0].projection, "UnitLabel")
        XCTAssertEqual(store.index[0].projection, "")
        XCTAssertEqual(store.index[0].toHandle().projection, "")
        XCTAssertThrowsError(try store.index[0].withProjection("Unit"))
        XCTAssertThrowsError(try StoreModel.UnitHandle(try store.index[0].toHandle().withProjection("Other")))
    }

    func testDelegatesEveryResolverMemberToTheUntypedStore() throws {
        let store = try StoreModel.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: units, hull: try hulls())
        // The protocol's defaults answer nil; the generated store answers like the untyped one.
        let resolver: any GesHandleResolver = store
        XCTAssertEqual(try resolver.handles(root: nil), store.store.handles(root: nil))
        XCTAssertNotNil(try resolver.handles(root: nil))
    }

    func testRejectsPinsWithoutTheStoreItDependsOn() {
        XCTAssertThrowsError(try StoreModel.UnitStore.read(roots: [GesStoreRoot(name: "content", path: "units.gesd")], files: units)) { error in
            guard let error = error as? GesStoreError else { return XCTFail("\(error)") }
            XCTAssertFalse(error.diagnostics.isEmpty)
            XCTAssertTrue(error.diagnostics.allSatisfy { $0.code == GesStoreError.invalidPin })
        }
    }
}
