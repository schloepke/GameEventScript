// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/unitunions.gess: Quantities that differ by unit are alternatives
/// of one union, each named after its unit, and a value's unit selects its alternative.
final class GeneratedUnitUnionsTests: XCTestCase {
    private func panel(width: GesValue, gap: GesValue) -> GesValue {
        .record(typeName: "UI_Panel", keys: ["width", "gap", "inset", "sizes"], values: [width, gap, .nothing, .list([])])
    }

    func testEachQuantityIsNamedAfterItsUnit() throws {
        let panel = UnitUnionsModel.UI_Panel(width: .em(1.5), gap: .quantity(4), inset: .displayPoint(8), sizes: [.displayPoint(12), .wide(2), .percentage(0.5)])
        let wire = UnitUnionsWire.UI_Panel()
        wire.read(model: panel)
        XCTAssertEqual(wire.width, .em)
        XCTAssertEqual(wire.widthEm, 1.5)
        XCTAssertEqual(wire.inset, .displayPoint)
        let read = UnitUnionsWire.UI_Panel()
        _ = try read.read(from: try wire.encoded())
        XCTAssertEqual(read.toModel(), panel)
    }

    func testTheUnitOfAValueSelectsTheAlternative() throws {
        let panel = UnitUnionsModel.UI_Panel(width: .displayPoint(3), gap: .number(2))
        XCTAssertEqual(try UnitUnionsModel.UI_Panel(gesValue: panel.toGesValue()), panel)
        let em = try UnitUnionsModel.UI_Panel(gesValue: self.panel(width: .float(2, unit: .em), gap: .float(5, unit: .displayPoint)))
        XCTAssertEqual(em.width, .em(2))
        XCTAssertEqual(em.gap, .quantity(5))
        // No unit converts: a value in meters fits neither alternative.
        XCTAssertThrowsError(try UnitUnionsModel.UI_Panel(gesValue: self.panel(width: .float(2, unit: .meter), gap: .float(5, unit: .none)))) { error in
            XCTAssertEqual((error as? GesWireError)?.code, GesWireError.typeMismatch)
            XCTAssertEqual((error as? GesWireError)?.path, "width")
        }
    }
}
