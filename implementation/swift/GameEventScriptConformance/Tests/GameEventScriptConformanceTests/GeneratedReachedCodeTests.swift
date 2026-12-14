// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/reached.gess, whose item names an entry of the document around
/// it and binds as a reached type, and from fills.gess, whose fixed Lists a model fills with their defaults.
final class GeneratedReachedCodeTests: XCTestCase {
    private func set(_ name: String) throws -> GesSchemaSet {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let text = try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/" + name), encoding: .utf8)
        return try GesSchemaSet(sources: [GesSchemaSource(name: name, text: text)])
    }

    func testAReachedTypeConvertsItsValuesOnItsOwn() throws {
        // The item cannot be a root: its anchor `vars` is a field of the document around it.
        let set = try set("reached.gess")
        XCTAssertThrowsError(try set.schema("Item").bind()) { XCTAssertEqual(($0 as? GesSchemaError)?.code, "schema.unknownName") }
        XCTAssertEqual(try set.schema("Item").bindReached().bindingHash, ReachedWire.Item.bindingHash)

        let item = ReachedWire.Item()
        item.ref = "speed"
        item.count = 42
        let value = try item.toGesValue()
        let fields = try XCTUnwrap(value.asMap)
        XCTAssertEqual(value.customTypeName, "Item")
        XCTAssertEqual(fields.get("ref"), .text("speed"))
        XCTAssertEqual(fields.get("count"), .integer(42, unit: .none))
        let copy = ReachedWire.Item()
        try copy.read(gesValue: value)
        XCTAssertTrue(try copy.wireEquals(item))

        // Its bytes are those it has inside the document, since a dependent field encodes as its base type.
        let bytes = try item.encoded()
        let read = ReachedWire.Item()
        _ = try read.read(from: bytes)
        XCTAssertTrue(try read.wireEquals(item))
        XCTAssertEqual(try GesSchemaValues.decode(try set.schema("Item").bindReached(), bytes).value.json(), try value.json())

        let doc = ReachedWire.Doc()
        let entry = ReachedWire.Var()
        entry.name = "speed"
        entry.weight = 3
        doc.vars = [entry]
        doc.item.copy(from: item)
        let whole = try doc.toGesValue()
        XCTAssertEqual(try whole.asMap?.get("item")?.json(), try value.json())
        let again = ReachedWire.Doc()
        try again.read(gesValue: whole)
        XCTAssertTrue(try again.wireEquals(doc))
    }

    func testAFixedListLeftOutOfAValueIsFilledWithItsDefault() throws {
        // The value path fills every element of a left-out fixed List with the default; the model reads the same Lists.
        let schema = try set("fills.gess").schema("Gear").bind()
        let expected = try GesSchemaValues.decode(schema, try GesSchemaValues.encode(schema, .map([]))).value
        let gear = try FillsModel.Gear(gesValue: .record(typeName: "Gear", []))
        XCTAssertEqual(gear.weapons, [.none, .none])
        XCTAssertEqual(gear.ranks, [.guest, .guest])
        XCTAssertEqual(gear.marks, ["mark", "mark"])
        XCTAssertEqual(gear.flags, [true, true, true])
        XCTAssertEqual(gear.levels, [3, 3])
        XCTAssertEqual(gear.scales, [0.5, 0.5])
        XCTAssertEqual(gear.names, ["-", "-"])
        XCTAssertEqual(gear, FillsModel.Gear())
        XCTAssertEqual(try gear.toGesValue().json(), try expected.json())
        XCTAssertEqual(try FillsModel.Gear(gesValue: .map([])), gear)
    }
}
