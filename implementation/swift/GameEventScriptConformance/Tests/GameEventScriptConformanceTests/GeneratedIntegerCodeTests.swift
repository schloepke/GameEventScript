// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime
import XCTest

/// Code generated from conformance/fixtures/SchemaGeneration/integers.gess: a model integer is an `Int` where both bounds lie
/// within Int32 and an `Int64` where a bound is missing or lies beyond, as a field, list element, handle Map value, message
/// argument, set parameter, packed field and let, so that it holds every value on a 32-bit platform too.
final class GeneratedIntegerCodeTests: XCTestCase {
    private func counts() throws -> IntegersModel.Counts {
        let slot = try IntegersModel.SlotHandle(id: 3)
        return IntegersModel.Counts(
            full: Int(Int32.min),
            above: 2_147_483_648,
            below: -2_147_483_649,
            unbounded: Int64.max,
            maybe: 2_147_483_648,
            small: [Int(Int32.min), Int(Int32.max)],
            large: [4_294_967_295],
            narrow: [slot: Int(Int32.max)],
            wide: [slot: Int64.min]
        )
    }

    func testTheTypeOfAnIntegerFollowsItsRange() throws {
        // Each annotation fails to compile when the generated type changes.
        let most: Int = IntegersModel.Counts.most
        let beyond: Int64 = IntegersModel.Counts.beyond
        let negative: Int64 = IntegersModel.Counts.negative
        XCTAssertEqual(most, Int(Int32.max))
        XCTAssertEqual(beyond, Int64(Int32.max) + 1)
        XCTAssertEqual(negative, Int64(Int32.min) - 1)
        let model = try counts()
        let full: Int = model.full
        let above: Int64 = model.above
        let below: Int64 = model.below
        let unbounded: Int64 = model.unbounded
        let maybe: Int64? = model.maybe
        let small: [Int] = model.small
        let large: [Int64] = model.large
        let narrow: [IntegersModel.SlotHandle: Int] = model.narrow
        let wide: [IntegersModel.SlotHandle: Int64] = model.wide
        XCTAssertEqual(full, Int(Int32.min))
        XCTAssertEqual([above, below, unbounded, maybe], [2_147_483_648, -2_147_483_649, Int64.max, 2_147_483_648])
        XCTAssertEqual(small, [Int(Int32.min), Int(Int32.max)])
        XCTAssertEqual(large, [4_294_967_295])
        XCTAssertEqual(narrow.values.first, Int(Int32.max))
        XCTAssertEqual(wide.values.first, Int64.min)
        let tally = IntegersModel.Tally(narrow: Int(Int32.max), wide: -2_147_483_649)
        let tallies = IntegersModel.Tallies(round: 2_147_483_648, .tally(tally))
        let round: Int64 = tallies.round
        XCTAssertEqual(round, 2_147_483_648)
        let word = IntegersModel.Word(narrow: Int(Int32.min), wide: 4_294_967_295)
        let packedNarrow: Int = word.narrow
        let packedWide: Int64 = word.wide
        XCTAssertEqual(packedNarrow, Int(Int32.min))
        XCTAssertEqual(packedWide, 4_294_967_295)
    }

    func testIntegersBeyondInt32RoundTripThroughValuesMessagesAndWireCode() throws {
        let model = try counts()
        XCTAssertEqual(try IntegersModel.Counts(gesValue: model.toGesValue()), model)
        let wire = IntegersWire.Counts()
        wire.read(model: model)
        let bytes = try wire.encoded()
        let read = IntegersWire.Counts()
        XCTAssertEqual(try read.read(from: bytes), bytes.count)
        XCTAssertEqual(read.toModel(), model)

        let tally = IntegersModel.Tally(narrow: Int(Int32.max), wide: -2_147_483_649)
        XCTAssertEqual(try IntegersModel.Tally(message: tally.toMessage()), tally)
        let tallies = IntegersModel.Tallies(round: 2_147_483_648, .tally(tally))
        XCTAssertEqual(try IntegersModel.Tallies(message: tallies.toMessage()), tallies)

        let word = IntegersModel.Word(narrow: Int(Int32.max), wide: 4_294_967_295)
        XCTAssertEqual(try IntegersModel.Word(gesValue: word.toGesValue()), word)
        XCTAssertTrue(IntegersModel.Word.fitsWide(4_294_967_295))
        XCTAssertFalse(IntegersModel.Word.fitsWide(4_294_967_296))
    }
}
