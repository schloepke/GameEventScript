// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax
import XCTest

@testable import GameEventScriptRuntime

/// Keeps the hand-written unit-suffix precheck of the text decoder in step with the suffix table.
final class UnitSuffixSetTests: XCTestCase {
    func testTextDecoderPrecheckAcceptsTheEndOfEverySuffix() {
        for suffix in GesQuantityUnit.suffixes {
            XCTAssertTrue(GesNumberLiteral.possibleSuffixEnd("1" + suffix.text), suffix.text)
        }
    }

    // The six UnitId bits accept the defined ids 0 to 48 and reject the reserved rest.
    func testUnitIdsZeroToFortyEightAreDefinedAndTheRestReserved() {
        for raw in UInt8(0)..<64 {
            XCTAssertEqual(GesQuantityUnit(unitID: raw) != nil, raw <= 48, "\(raw)")
            guard let unit = GesQuantityUnit(unitID: raw) else { continue }
            XCTAssertEqual(unit.unitID, raw)
            // The root search relies on every unit having its symbol in the spelling table.
            guard unit != .none else { continue }
            XCTAssertTrue(GesQuantityUnit.suffixes.contains { $0.unit == unit && $0.exponent == 0 && $0.text == unit.suffix }, unit.rawValue)
            XCTAssertEqual(GesQuantityUnit(typeName: unit.rawValue), unit)
        }
    }

    func testEverySpellingPrecedesTheShorterSpellingsItStartsOrEndsWith() {
        let suffixes = GesQuantityUnit.suffixes
        for later in suffixes.indices {
            for earlier in suffixes.indices where earlier < later {
                let longer = suffixes[later].scalars
                let shorter = suffixes[earlier].scalars
                let contains = longer.starts(with: shorter) || longer.reversed().starts(with: shorter.reversed())
                XCTAssertFalse(longer.count > shorter.count && contains, "\(suffixes[later].text) after \(suffixes[earlier].text)")
            }
        }
    }
}
