// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptCompiler
import GameEventScriptRuntime
import XCTest

/// The checked-in code of conformance/fixtures/SchemaGeneration/open.gess: models of open schemas, whose `addedFields` keep what the
/// schemas of a further source add, read and written with a set built on theirs (specs/Schemas.md#added-fields). Mirrors the C#
/// tests (GesOpenGeneratedCodeTests).
final class GeneratedOpenCodeTests: XCTestCase {
    private struct Files: GesStoreFiles {
        let text: String

        func read(root: String, path: String) -> String? { text }
    }

    private static let contract = Result { try GesSchemaSet(sources: [source("open.gess")]) }

    private static let extended = Result { try GesSchemaSet(extending: contract.get(), sources: [source("opencontent.gess")]) }

    private static let kit = "repairKit: [charges: 5, extras: [note: 'spare']]"

    private static let storeText =
        ":Store(@Composition)\nraft: [name: 'Raft', components: [slots: 3], spares: []]\n"
        + "tug: [name: 'Tug', components: [heat: [limit: 40], \(kit), mode: #slow], spares: [[slots: 1], [repairKit: [:]]], "
        + "part: [slots: 4, zone: [lower: :Point(0m, 0m), upper: :Point(2m, 1m)]], extras: [note: 'red']]\n"

    private let roots = [GesStoreRoot(name: "content", path: "compositions.gesd")]

    private static func source(_ name: String) throws -> GesSchemaSource {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        return GesSchemaSource(name: name, text: try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/\(name)"), encoding: .utf8))
    }

    private func store() throws -> OpenModel.CompositionStore {
        try OpenModel.CompositionStore.read(roots: roots, files: Files(text: Self.storeText), schemas: Self.extended.get())
    }

    private func added(_ fields: (String, GesValue)...) -> GesDataMap { GesDataMap(value: .map(keys: fields.map { $0.0 }, values: fields.map { $0.1 }))! }

    /// What a server does: the contract's generated store, read with the content's schemas.
    func testAStoreReadWithAnExtendedSetKeepsAddedFieldsAtAnyDepth() throws {
        let extended = try Self.extended.get()
        let store = try store()
        XCTAssertTrue(store.store.type === (try extended.handleType("Composition")))
        let tug = try XCTUnwrap(store["tug"]).value
        let kit = try XCTUnwrap(tug.components.addedFields.get("repairKit"))
        XCTAssertEqual(kit.customTypeName, "RepairKit")
        XCTAssertEqual(kit.asMap?.get("charges")?.integerValue, 5)
        XCTAssertEqual(kit.asMap?.get("extras")?.customTypeName, "Extras")
        XCTAssertEqual(tug.components.addedFields.get("mode")?.textValue, "slow")
        XCTAssertEqual(tug.components.addedFields.length, 2)
        XCTAssertEqual(tug.components.heat?.limit, 40)

        // Defaults are filled in, in a List as well; a component without added fields has none.
        XCTAssertEqual(tug.spares[0].addedFields.length, 0)
        XCTAssertEqual(tug.spares[1].addedFields.get("repairKit")?.asMap?.get("charges")?.integerValue, 3)
        // In a union, a Map that names no schema is the first alternative it fits, and a spatial value stays one.
        guard case .components(let part)? = tug.part else { return XCTFail("The part is no component.") }
        let zone = try XCTUnwrap(part.addedFields.get("zone"))
        XCTAssertEqual(GesBox(zone, unit: .meter), GesBox(GesPoint(x: 0, y: 0), GesPoint(x: 2, y: 1)))
        // An open schema without fields of its own.
        XCTAssertEqual(tug.extras?.addedFields.get("note")?.textValue, "red")
        XCTAssertEqual(store["raft"]?.value.components.addedFields, .empty)

        // The entries make the same store again, but not without the set.
        let entries = store.entries.map { (handle: $0.handle, state: $0.value) }
        XCTAssertEqual(try OpenModel.CompositionStore(entries: entries, schemas: extended).text(), try store.text())
        XCTAssertThrowsError(try OpenModel.CompositionStore(entries: entries)) { XCTAssertTrue($0 is GesApiError, "\($0)") }
        XCTAssertThrowsError(try OpenModel.CompositionStore.read(roots: roots, files: Files(text: Self.storeText))) { XCTAssertTrue($0 is GesStoreError, "\($0)") }

        // A projection that takes the open field keeps its added fields.
        XCTAssertEqual(OpenModel.CompositionView(tug).components, tug.components)
        XCTAssertEqual(try OpenModel.CompositionView(gesValue: OpenModel.CompositionView(tug).toGesValue()).components.addedFields.length, 2)
    }

    /// What an editor does: a document and the content's schemas arrive as Text, and the changed document goes back.
    func testADocumentReadWithTheSetComesBackChanged() throws {
        let extended = try Self.extended.get()
        var composition = try OpenModel.Composition(document: ":Schema(:Composition)\nname: 'Tug'\ncomponents: [slots: 3, \(Self.kit)]\nspares: []\n", schemas: extended)
        XCTAssertEqual(composition.components.slots, 3)
        composition.name = "Tug II"
        composition.components.slots = 4
        composition.components.addedFields = added(("repairKit", .record(typeName: "RepairKit", keys: ["charges"], values: [.integer(1)])), ("mode", try .tag("fast")))
        let changed = try composition.document(schemas: extended)
        let back = try OpenModel.Composition(document: changed, schemas: extended)
        XCTAssertEqual(back, composition, changed)
        XCTAssertEqual(try back.document(schemas: extended), changed)
        XCTAssertEqual(try OpenModel.Document(document: changed, schemas: extended), .composition(back))

        // Without the set neither direction loses the field: both fail.
        XCTAssertThrowsError(try OpenModel.Composition(document: changed)) { XCTAssertEqual(($0 as? GesDocumentError)?.code, "document.unknownField") }
        XCTAssertThrowsError(try composition.document()) { XCTAssertTrue($0 is GesApiError, "\($0)") }
        // A plain document needs no set, and gives the same model with one.
        let plain = try OpenModel.Composition(document: ":Schema(:Composition)\nname: 'Raft'\ncomponents: [:]\nspares: []\n")
        XCTAssertEqual(try OpenModel.Composition(document: plain.document(), schemas: extended), plain)
        XCTAssertEqual(try plain.document(schemas: extended), try plain.document())
    }

    func testASetThatDeclaresTheTypeDifferentlyIsAUsageError() throws {
        let text = try Self.source("open.gess").text
        let other = try GesSchemaSet(parsing: text.replacingOccurrences(of: "max 32", with: "max 33"))
        let none = try GesSchemaSet(parsing: "schema :Other as { }")
        let document = ":Schema(:Composition)\nname: 'a'\ncomponents: [:]\nspares: []\n"
        let model = try OpenModel.Composition(document: document)
        for set in [other, none] {
            XCTAssertThrowsError(try OpenModel.Composition(document: document, schemas: set)) {
                XCTAssertEqual(($0 as? GesDocumentError)?.code, GesSchemaDocument.schemaMismatch)
                XCTAssertTrue("\($0)".contains(":Composition"), "\($0)")
            }
            XCTAssertThrowsError(try OpenModel.Document(document: document, schemas: set)) { XCTAssertEqual(($0 as? GesDocumentError)?.code, GesSchemaDocument.schemaMismatch) }
            XCTAssertThrowsError(try model.document(schemas: set)) { XCTAssertTrue("\($0)".contains(":Composition"), "\($0)") }
        }
        XCTAssertThrowsError(try OpenModel.CompositionStore.read(roots: roots, files: Files(text: Self.storeText), schemas: none)) { XCTAssertTrue("\($0)".contains("@Composition"), "\($0)") }
        XCTAssertThrowsError(try OpenModel.CompositionStore(entries: [], schemas: none)) { XCTAssertTrue("\($0)".contains("@Composition"), "\($0)") }
    }

    func testValuesKeepAddedFieldsAndAreLazyOnlyWithoutThem() throws {
        let plain = OpenModel.Components(heat: OpenModel.Heat(limit: 1), slots: 3)
        XCTAssertNotNil(plain.toGesValue().recordSource)
        let components = OpenModel.Components(heat: OpenModel.Heat(limit: 1), slots: 3, addedFields: added(("tow", .integer(2))))
        let value = components.toGesValue()
        XCTAssertNil(value.recordSource)
        XCTAssertEqual(value.asMap?.get("tow")?.integerValue, 2)
        XCTAssertEqual(value.asMap?.get("room")?.asNumber, 5)
        XCTAssertNil(components.toStoredValue().asMap?.get("room"))

        // The computed field of the read value is known, so only the added one is kept, from a Record and from a Map.
        XCTAssertEqual(try OpenModel.Components(gesValue: value), components)
        XCTAssertEqual(try OpenModel.Components(gesValue: .map(try XCTUnwrap(value.asMap).map { (key: $0.key, value: $0.value) })), components)
        XCTAssertEqual(Set([components, try OpenModel.Components(gesValue: value), plain]).count, 2)

        // Whatever holds the record holds the field.
        let composition = OpenModel.Composition(name: "a", components: components, spares: [components, plain], part: .components(components))
        XCTAssertEqual(try OpenModel.Composition(gesValue: composition.toGesValue()), composition)
        XCTAssertEqual(try OpenModel.Composition(gesValue: composition.toStoredValue()), composition)
        let equip = OpenModel.Equip(components: components, count: 1)
        XCTAssertEqual(try OpenModel.Equip(message: equip.toMessage()), equip)
        XCTAssertEqual(try OpenModel.Orders(message: equip.toMessage()).message, .equip(equip))
        XCTAssertEqual(OpenModel.Components(externalValue: components.externalValue()), components)

        // A field that holds nothing is absent, and a closed neighbour takes none.
        let heat = OpenModel.Heat(limit: 1)
        XCTAssertEqual(try OpenModel.Components(gesValue: .record(typeName: "Components", keys: ["heat", "slots", "tow"], values: [heat.toGesValue(), .integer(3), .nothing])), plain)
        XCTAssertEqual(try OpenModel.Heat(gesValue: .record(typeName: "Heat", keys: ["limit", "tow"], values: [.integer(1), .integer(3)])), heat)
        // Added fields of a union alternative without a type name: the closed schema fits first when it knows every field.
        XCTAssertEqual(try Self.part("limit"), .heat(heat))
        XCTAssertEqual(try Self.part("slots", "tow"), .components(OpenModel.Components(slots: 1, addedFields: added(("tow", .integer(1))))))
    }

    private static func part(_ keys: String...) throws -> OpenModel.Composition.PartAlternative? {
        let part = GesValue.map(keys: keys, values: keys.map { _ in .integer(1) })
        return try OpenModel.Composition(gesValue: .map(keys: ["name", "components", "spares", "part"], values: [.text("a"), .map(keys: [], values: []), .list([]), part])).part
    }

    /// Codable keeps added fields, spatial values included, and reads what was written before a schema was open.
    func testCodableKeepsAddedFields() throws {
        let tug = try XCTUnwrap(store()["tug"]).value
        XCTAssertEqual(try JSONDecoder().decode(OpenModel.Composition.self, from: JSONEncoder().encode(tug)), tug)
        let plain = OpenModel.Components(heat: OpenModel.Heat(limit: 1), slots: 3)
        let json = try JSONEncoder().encode(plain)
        XCTAssertFalse(String(decoding: json, as: UTF8.self).contains("addedFields"))
        XCTAssertEqual(try JSONDecoder().decode(OpenModel.Components.self, from: json), plain)
        for name in ["slots", "room"] {
            let data = try JSONEncoder().encode(added((name, .integer(1))))
            let text = "{\"slots\":3,\"addedFields\":\(String(decoding: data, as: UTF8.self))}"
            XCTAssertThrowsError(try JSONDecoder().decode(OpenModel.Components.self, from: Data(text.utf8)), name) { XCTAssertTrue($0 is DecodingError, "\($0)") }
        }
    }

    /// Generated code whose own sources hold the blocks knows their fields without a given set.
    func testEmbeddedBlocksAreKnownWithoutAGivenSet() throws {
        let content = try OpenContent.CompositionStore.read(roots: roots, files: Files(text: Self.storeText))
        let tug = try XCTUnwrap(content["tug"]).value
        XCTAssertEqual(tug.components.addedFields.get("repairKit")?.asMap?.get("charges")?.integerValue, 5)
        XCTAssertEqual(try OpenContent.CompositionStore(entries: content.entries.map { (handle: $0.handle, state: $0.value) }).text(), try content.text())
        XCTAssertEqual(try OpenContent.Composition(document: tug.document()), tug)
        XCTAssertEqual(try store().text(), try content.text())
        XCTAssertEqual(OpenContent.Composition.schemaHash, OpenModel.Composition.schemaHash)
        // A plain set lacks them, but is no other contract.
        XCTAssertThrowsError(try OpenContent.Composition(document: tug.document(), schemas: Self.contract.get())) { XCTAssertEqual(($0 as? GesDocumentError)?.code, "document.unknownField") }
    }

    /// Added fields have no encoding: a wire record refuses a model that holds one and writes any other as before.
    func testWireRecordsRefuseAddedFields() throws {
        let fields = added(("tow", .integer(2)))
        var composition = OpenFull.Composition(name: "a", components: OpenFull.Components(slots: 3), spares: [OpenFull.Components(slots: 1)], extras: OpenFull.Extras())
        let wire = OpenWire.Composition()
        try wire.read(model: composition)
        XCTAssertEqual(wire.toModel(), composition)

        composition.spares.append(OpenFull.Components(slots: 2, addedFields: fields))
        XCTAssertThrowsError(try wire.read(model: composition)) {
            XCTAssertEqual(($0 as? GesWireError)?.code, GesWireError.typeMismatch)
            XCTAssertTrue(($0 as? GesWireError)?.path.contains("tow") == true, "\($0)")
        }
        composition.spares.removeLast()
        composition.extras?.addedFields = fields
        XCTAssertThrowsError(try wire.read(model: composition))
        var equip = OpenWire.Equip()
        XCTAssertThrowsError(try equip.read(model: OpenFull.Equip(components: OpenFull.Components(slots: 2, addedFields: fields), count: 1)))
        // The value path as well.
        composition.extras = nil
        composition.components.addedFields = fields
        XCTAssertThrowsError(try GesSchemaValues.encode(Self.contract.get().schema("Composition").bind(), composition.toGesValue())) { XCTAssertEqual(($0 as? GesWireError)?.path, "components.tow") }
    }

    /// A host takes the handle type of the extended set, for the generated store and for a resolver that answers models.
    func testAHostReadsAddedFieldsThroughTheExtendedHandleType() throws {
        let extended = try Self.extended.get()
        let store = try store()
        let expected = [":Record(\"RepairKit\", [charges: 5, extras: :Record(\"Extras\", [note: \"spare\"]), used: 4])", "4", "6"]
        var (seen, codes) = try run(store, extended)
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, expected)

        // A model a resolver gives: what its added fields hold is checked and normalized.
        var tug = try XCTUnwrap(store["tug"]).value
        (seen, codes) = try run(ModelAnswer(tug), extended)
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen, expected)
        tug.components.addedFields = added(("repairKit", .map([(key: "charges", value: .integer(12))])))
        XCTAssertEqual(try run(ModelAnswer(tug), extended).1, ["runtime.invalidHandleState"])

        // The plain type refuses the state, and takes a model without added fields as ever.
        let contract = try Self.contract.get()
        XCTAssertEqual(try run(ModelAnswer(try XCTUnwrap(store["tug"]).value), contract).1, ["runtime.invalidHandleState"])
        (seen, codes) = try run(ModelAnswer(try XCTUnwrap(store["raft"]).value), contract)
        XCTAssertEqual(codes, [])
        XCTAssertEqual(seen.last, "5")
    }

    private func run(_ resolver: any GesHandleResolver, _ schemas: GesSchemaSet) throws -> ([String], [String]) {
        let script = """
            module main
            on Read(composition as @Composition) {
              emit Out(value: composition.components.repairKit as :Text)
              emit Out(value: composition.components.repairKit.used as :Text)
              emit Out(value: composition.components.room as :Text)
            }
            """
        let program = try GesProgramBuilder().withHandleTypes(Self.extended.get().handleTypes, access: .unknown).addScript(script).compile()
        let seen = Seen()
        let errors = Errors()
        let host = try GameEventScriptHost.makeBuilder().withHandleResolver(resolver, for: schemas.handleType("Composition")).withRuntimeObserver(errors).build()
        _ = try host.load(program)
        _ = try host.startForTest()
        _ = try host.subscribe(.init(name: "Out", parameters: ["value"]), handler: seen)
        let argument = try GesMessageArgument(name: "composition", value: .handle(try GesHandle(typeName: "Composition", id: .text("tug"))))
        XCTAssertTrue(try host.receive(GameEventScriptMessage(name: "Read", arguments: [argument])))
        _ = try host.runToCompletion()
        return (seen.seen, errors.codes)
    }

    private final class ModelAnswer: GesHandleResolver {
        private let model: OpenModel.Composition

        init(_ model: OpenModel.Composition) { self.model = model }

        func resolve(_ call: GesHandleResolveCall) throws { try call.setState(model, version: .bytes([UInt8](repeating: 0, count: 32))) }
    }

    private final class Errors: GesRuntimeObserver {
        var codes: [String] = []

        func runtimeError(_ diagnostic: GesDiagnostic) { codes.append(diagnostic.code) }
    }

    private final class Seen: GesNativeMessageHandler {
        var seen: [String] = []

        func handle(_ message: GameEventScriptMessage, context: GesContext) throws { seen.append(message.arguments.getAsText(0)) }
    }
}
