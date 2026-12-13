// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/sharedmodels.gess: the data generation uses the models of the
/// view generation (`--use-models`), so a shape, a weather, a tag set, a named union and a handle are one type in both.
final class GeneratedSharedModelsTests: XCTestCase {
    func testReadsADocumentIntoTheModelsOfTheOtherGeneration() throws {
        let entity = try SharedData.Entity(
            document: ":Schema(:Entity)\nbody: [shape: [name: 'Box', kind: #box, extent: 2m], mass: 5kg]\n"
                + "look: [shape: [name: 'Ball', kind: #sphere, size: 3m, extent: :Vector(x: 1m, y: 2m, z: 3m)]]\nmap: @Map:north\nrain: #snow\n"
                + "shapes: [[name: 'Cone', kind: #box, extent: 1m]]\nfootprint: [length: 4m, width: 2m, cornerRadius: 50cm]\ncourse: #hail\n"
        )

        let shape: SharedView.BodyShape = entity.body.shape
        let named: any SharedView.Named = shape
        XCTAssertEqual(named.name, "Box")
        XCTAssertEqual(shape.kind, .box)
        XCTAssertEqual(shape.extent, .quantity(2))
        XCTAssertEqual(shape.span, 2)
        XCTAssertEqual(entity.look.shape.extent, .vector(GesVector(x: 1, y: 2, z: 3)))
        XCTAssertEqual(entity.weather, SharedView.Weather(wind: 2))
        XCTAssertEqual(entity.rain, SharedView.Precipitation.snow)
        XCTAssertEqual(entity.map, SharedView.MapHandle(uncheckedId: "north"))
        XCTAssertEqual(entity.shapes.map(\.name), ["Cone"])
        // The named union is the view generation's type, both as the data generation's field and within the shared weather.
        let course: SharedView.Heading = entity.course
        XCTAssertEqual(course, .tag(.hail))
        XCTAssertTrue(type(of: \SharedData.Entity.course) == WritableKeyPath<SharedData.Entity, SharedView.Heading>.self)
        XCTAssertTrue(type(of: \SharedView.Weather.heading) == WritableKeyPath<SharedView.Weather, SharedView.Heading?>.self)
        // Computed fields of a used part, one reading another, are the other generation's and travel in this one's values.
        let footprint: SharedView.Footprint = try XCTUnwrap(entity.footprint)
        XCTAssertEqual(footprint.innerHalfLength, 1.5)
        XCTAssertEqual(footprint.reach, (2.5).squareRoot() + 0.5, accuracy: 1e-12)

        // A view built from the parts holds them as they are, and both generations' values read each other's parts.
        let view = SharedView.EntityView(look: SharedView.BodyLook(shape: entity.body.shape), weather: entity.weather, map: entity.map, footprint: entity.footprint)
        XCTAssertEqual(try SharedView.BodyShape(gesValue: shape.toGesValue()), shape)
        XCTAssertEqual(try SharedData.Entity(gesValue: entity.toGesValue()), entity)
        XCTAssertEqual(try SharedView.EntityView(gesValue: view.toGesValue()), view)
    }

    func testReadsADocumentWrittenWithBlocks() throws {
        // The shape's kind is its block word, so a shape may be written as a block: the same records, the same model.
        let records =
            ":Schema(:Entity)\nbody: [shape: [name: 'Box', kind: #box, extent: 2m], mass: 5kg]\nlook: [shape: [name: 'Ball', kind: #sphere, extent: 1m]]\n"
            + "map: @Map:north\nrain: #snow\nshapes: [[name: 'Cone', kind: #box, extent: 1m], [name: 'Dot', kind: #sphere, size: 2m, extent: 1m]]\ncourse: #hail\n"
        let blocks =
            ":Schema(:Entity)\nbody: [\n  shape: box name: 'Box', extent: 2m\n  mass: 5kg\n]\nlook: [shape: sphere name: 'Ball', extent: 1m]\n"
            + "map: @Map:north\nrain: #snow\nshapes: [\n  box name: 'Cone', extent: 1m\n  sphere name: 'Dot',\n    size: 2m, extent: 1m\n]\ncourse: #hail\n"
        let entity = try SharedData.Entity(document: blocks)
        XCTAssertEqual(entity, try SharedData.Entity(document: records))
        XCTAssertEqual(entity.shapes[1].kind, .sphere)
        XCTAssertEqual(entity.shapes[1].size, 2)

        // After a comma a label continues the block, so the Map's next field becomes a part of the shape.
        XCTAssertThrowsError(try SharedData.Entity(document: ":Schema(:Entity)\nbody: [shape: box name: 'Box', extent: 2m, mass: 5kg]\n")) { error in
            guard let error = error as? GesDocumentError else { return XCTFail("\(error)") }
            XCTAssertEqual(error.code, "document.unknownField")
            XCTAssertEqual(error.path, "body.shape.mass")
            XCTAssertTrue(error.message.contains("'mass' was read as a part of the block 'box' that starts at line 2, column 15"), error.message)
        }

        // A label the enclosing record does not declare either, such as a typo, and a label of a block in a List, where the comma
        // could not have belonged to a record, get the plain message.
        for (text, path) in [
            (":Schema(:Entity)\nbody: [shape: box name: 'Box', extent: 2m, mas: 5kg]\n", "body.shape.mas"),
            (":Schema(:Entity)\nshapes: [box name: 'Cone', extent: 1m, rain: #snow]\n", "shapes[].rain"),
        ] {
            XCTAssertThrowsError(try SharedData.Entity(document: text)) { error in
                guard let error = error as? GesDocumentError else { return XCTFail("\(error)") }
                XCTAssertEqual(error.code, "document.unknownField")
                XCTAssertEqual(error.path, path)
                XCTAssertFalse(error.message.contains("was read as a part"), error.message)
            }
        }
    }

    func testPrintsBlocksOnRequest() throws {
        // With blocks, the shapes print as blocks and read back to the same model; without, as Maps.
        let entity = try SharedData.Entity(
            document: ":Schema(:Entity)\nbody: [\n  shape: box name: 'Box', extent: 2m\n  mass: 5kg\n]\nshapes: [\n  sphere name: 'Dot', size: 2m, extent: 1m\n]\n"
                + "look: [shape: sphere name: 'Ball', extent: 1m]\nmap: @Map:north\nrain: #snow\ncourse: #hail\n"
        )
        let blocks = try entity.document(format: GesDocumentFormat(blocks: true))
        XCTAssertTrue(blocks.contains("shape: box name: \"Box\""), blocks)
        XCTAssertTrue(blocks.contains("  sphere name: \"Dot\""), blocks)
        XCTAssertEqual(entity, try SharedData.Entity(document: blocks))
        XCTAssertFalse(try entity.document().contains("box name:"))

        // An error of converting the value is located at the part of the block that holds its path.
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let set = try GesSchemaSet(parsing: try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/sharedmodels.gess"), encoding: .utf8))
        let document = try GesSchemaDocument(
            ":Schema(:Entity)\nbody: [\n  shape: box name: 'Box', extent: 2m\n  mass: 5kg\n]\nmap: @Map:north\nrain: #snow\ncourse: #hail\nlook: [shape: sphere name: 'Ball', extent: 1m]\nshapes: []\n",
            schemas: set,
            expected: ["Entity"]
        )
        let located = document.error(for: GesWireError(code: GesWireError.outOfRange, path: "body.shape.extent"))
        XCTAssertEqual(located.line, 3)
        XCTAssertEqual(located.column, 35)

        // Printing rejects a key the schema declares no field for, whose text reading would reject.
        let extra = try GesValue(literal: ":Record(\"Entity\", [rain: #snow, course: #hail, extra: 1])")
        XCTAssertThrowsError(try GesSchemaDocument.text(extra, schemas: set)) { error in
            guard case GesApiError.invalidArgument(let message) = error else { return XCTFail("\(error)") }
            XCTAssertTrue(message.contains("extra"), message)
        }
    }

    func testPrintingLeavesOutComputedFields() throws {
        // A value with computed fields, as decoding or an internal store's state gives it, prints its stored fields only, at the
        // root and in nested records, Lists and blocks, so that the text reads back.
        let entity = try SharedData.Entity(
            document: ":Schema(:Entity)\nbody: [shape: [name: 'Box', kind: #box, extent: 2m], mass: 5kg]\n"
                + "look: [shape: [name: 'Ball', kind: #sphere, extent: 1m]]\nmap: @Map:north\nrain: #snow\nshapes: [[name: 'Cone', kind: #box, extent: 1m]]\n"
                + "footprint: [length: 4m, width: 2m, cornerRadius: 50cm]\ncourse: #hail\n"
        )
        let value = entity.toGesValue()
        XCTAssertNotNil(value.asMap?.get("footprint")?.asMap?.get("reach"))
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../../../")
        let set = try GesSchemaSet(parsing: try String(contentsOf: root.appendingPathComponent("conformance/fixtures/SchemaGeneration/sharedmodels.gess"), encoding: .utf8))
        for blocks in [false, true] {
            let format = GesDocumentFormat(blocks: blocks)
            let printed = try GesSchemaDocument.text(value, schemas: set, format: format)
            XCTAssertEqual(try entity.document(format: format), printed)
            XCTAssertFalse(printed.contains("span"), printed)
            XCTAssertFalse(printed.contains("reach"), printed)
            XCTAssertEqual(entity, try SharedData.Entity(document: printed))
        }

        // A key that is neither a stored nor a computed field is still rejected.
        let extra = try GesValue(literal: ":Record(\"Entity\", [rain: #snow, course: #hail, span: 1m])")
        XCTAssertThrowsError(try GesSchemaDocument.text(extra, schemas: set)) { error in
            guard case GesApiError.invalidArgument(let message) = error else { return XCTFail("\(error)") }
            XCTAssertTrue(message.contains("span"), message)
        }
    }

    func testKeepsWhatTheOtherGenerationLaysOutDifferently() {
        // The data generation's projection converts from the body, which the view generation does not reach, so each declares
        // its own and the data generation's narrows the body.
        let body = SharedData.Body(shape: SharedView.BodyShape(name: "Box", kind: .box, extent: .quantity(1)), mass: 5)
        let look: SharedData.BodyLook = SharedData.BodyLook(body)
        let shape: SharedView.BodyShape = look.shape
        XCTAssertEqual(shape, body.shape)
        XCTAssertFalse(SharedData.BodyLook.self == SharedView.BodyLook.self)
    }
}
