// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import GameEventScriptSwiftBridge
// Enumerating every runtime unit needs the UnitId initializer of the Syntax unit table.
@_spi(Syntax) import GameEventScriptSyntax
import XCTest

// One field per unit, named after its case, so the macro's mirrored unit table is checked against the runtime.
@GesType
private struct EveryUnit {
    @GesField(unit: .degree)
    var degree: Double = 1
    @GesField(unit: .meter)
    var meter: Double = 1
    @GesField(unit: .second)
    var second: Double = 1
    @GesField(unit: .meterPerSecond)
    var meterPerSecond: Double = 1
    @GesField(unit: .meterPerSecondSquared)
    var meterPerSecondSquared: Double = 1
    @GesField(unit: .kilogram)
    var kilogram: Double = 1
    @GesField(unit: .newton)
    var newton: Double = 1
    @GesField(unit: .joule)
    var joule: Double = 1
    @GesField(unit: .watt)
    var watt: Double = 1
    @GesField(unit: .volt)
    var volt: Double = 1
    @GesField(unit: .ampere)
    var ampere: Double = 1
    @GesField(unit: .hertz)
    var hertz: Double = 1
    @GesField(unit: .squareMeter)
    var squareMeter: Double = 1
    @GesField(unit: .cubicMeter)
    var cubicMeter: Double = 1
    @GesField(unit: .wattPerSquareMeter)
    var wattPerSquareMeter: Double = 1
    @GesField(unit: .kelvin)
    var kelvin: Double = 1
    @GesField(unit: .degreePerSecond)
    var degreePerSecond: Double = 1
    @GesField(unit: .decibel)
    var decibel: Double = 1
    @GesField(unit: .wattPerKelvin)
    var wattPerKelvin: Double = 1
    @GesField(unit: .joulePerKelvin)
    var joulePerKelvin: Double = 1
    @GesField(unit: .pascal)
    var pascal: Double = 1
    @GesField(unit: .kilogramPerCubicMeter)
    var kilogramPerCubicMeter: Double = 1
    @GesField(unit: .joulePerKilogram)
    var joulePerKilogram: Double = 1
    @GesField(unit: .joulePerKilogramKelvin)
    var joulePerKilogramKelvin: Double = 1
    @GesField(unit: .newtonMeter)
    var newtonMeter: Double = 1
    @GesField(unit: .kilogramSquareMeter)
    var kilogramSquareMeter: Double = 1
    @GesField(unit: .degreePerSecondSquared)
    var degreePerSecondSquared: Double = 1
    @GesField(unit: .kilogramPerSecond)
    var kilogramPerSecond: Double = 1
    @GesField(unit: .ohm)
    var ohm: Double = 1
    @GesField(unit: .coulomb)
    var coulomb: Double = 1
    @GesField(unit: .byte)
    var byte: Double = 1
    @GesField(unit: .bytePerSecond)
    var bytePerSecond: Double = 1
    @GesField(unit: .displayPoint)
    var displayPoint: Double = 1
    @GesField(unit: .em)
    var em: Double = 1
    @GesField(unit: .newtonSecond)
    var newtonSecond: Double = 1
    @GesField(unit: .newtonPerMeter)
    var newtonPerMeter: Double = 1
    @GesField(unit: .newtonSecondPerMeter)
    var newtonSecondPerMeter: Double = 1
    @GesField(unit: .cubicMeterPerSecond)
    var cubicMeterPerSecond: Double = 1
    @GesField(unit: .kilogramPerSquareMeter)
    var kilogramPerSquareMeter: Double = 1
    @GesField(unit: .decibelPerMeter)
    var decibelPerMeter: Double = 1
    @GesField(unit: .farad)
    var farad: Double = 1
    @GesField(unit: .lux)
    var lux: Double = 1
    @GesField(unit: .lumen)
    var lumen: Double = 1
    @GesField(unit: .tesla)
    var tesla: Double = 1
    @GesField(unit: .wattPerMeterKelvin)
    var wattPerMeterKelvin: Double = 1
    @GesField(unit: .joulePerSquareMeter)
    var joulePerSquareMeter: Double = 1
    @GesField(unit: .henry)
    var henry: Double = 1
    @GesField(unit: .sievert)
    var sievert: Double = 1
    @GesField(unit: .character)
    var character: Double = 1
    @GesField(unit: .meterPerWatt)
    var meterPerWatt: Double = 1
}

final class MacroUnitTableTests: XCTestCase {
    func testMacroUnitTableMatchesEveryRuntimeUnit() throws {
        let fields = try EveryUnit.createGesType().definition.fields
        let units = (1...UInt8.max).compactMap(GesQuantityUnit.init(unitID:))
        XCTAssertEqual(Set(fields.map(\.name)), Set(units.map(\.rawValue)))
        for unit in units {
            let field = try XCTUnwrap(fields.first { $0.name == unit.rawValue }, "Missing @GesField unit \(unit)")
            XCTAssertEqual(field.unit, unit)
            XCTAssertEqual(field.typeName, "Quantity(\(unit.suffix))")
        }
    }
}
