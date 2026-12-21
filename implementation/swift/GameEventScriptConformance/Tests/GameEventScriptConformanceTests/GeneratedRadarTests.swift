// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/radar.gess: ranges per power in meters per watt, which a document
/// writes with `m/kW`, and computed fields that derive meters, watts and meters per watt from them.
final class GeneratedRadarTests: XCTestCase {
    func testARangePerPowerPassesFromADocumentOverTheWireIntoTheModel() throws {
        let radar = try RadarModel.Radar(document: ":Schema(:Radar)\npower: 2kW\nshare: 25%\nperPower: [focus: 100m/kW, full: 50m/kW]\n")
        XCTAssertEqual(radar.perPower, RadarModel.ScanRange(focus: 0.1, full: 0.05))
        XCTAssertEqual([radar.range, radar.measured, radar.needed], [125, 0.025, 2000])
        XCTAssertEqual(radar.beam, GesVector(x: 100, y: 200, z: 0))
        XCTAssertEqual(radar.spread, GesVector(x: 0.025, y: 0.05, z: 0))
        XCTAssertEqual(try RadarModel.Radar(document: radar.document()), radar)

        var wire = RadarWire.Radar()
        wire.read(model: radar)
        let bytes = try wire.encoded()
        XCTAssertEqual(bytes, [0xd0, 0x47, 0x86, 0x0c, 0x19, 0x00])
        var read = RadarWire.Radar()
        _ = try read.read(from: bytes)
        XCTAssertEqual(read.toModel(), radar)
        XCTAssertEqual(read.range, 125)

        let value = try read.toGesValue()
        XCTAssertEqual(value.asMap?.get("perPower")?.asMap?.get("full")?.unit, .meterPerWatt)
        XCTAssertEqual(value.asMap?.get("measured")?.unit, .meterPerWatt)
        XCTAssertEqual(value.asMap?.get("spread")?.unit, .meterPerWatt)
        XCTAssertEqual(try RadarModel.Radar(gesValue: value), radar)
    }
}
