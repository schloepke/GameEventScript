// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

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
