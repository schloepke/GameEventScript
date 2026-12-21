// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// The text-backed enums of the generated Swift models: their place in declared order, which hashes them, and the text, which
/// their raw value, coding and GES values keep (specs/Schemas.md#model-types).
final class GeneratedTagEnumTests: XCTestCase {
    /// A key of a nested tag enum and one of a named set, as a host writes it for a dictionary.
    private struct Key: Hashable {
        var medium: TagSetsModel.Medium
        var mode: TagSetsModel.Reach.ModeTag
    }

    private func hash(_ feed: (inout Hasher) -> Void) -> Int {
        var hasher = Hasher()
        feed(&hasher)
        return hasher.finalize()
    }

    private func checkHash<Tag: RawRepresentable & Hashable & CaseIterable, Ordinal: FixedWidthInteger>(_: Tag.Type, _ ordinal: (Tag) -> Ordinal) where Tag.RawValue == String {
        for (index, tag) in Tag.allCases.enumerated() {
            XCTAssertEqual(Int(ordinal(tag)), index)
            XCTAssertEqual(hash { $0.combine(tag) }, hash { $0.combine(ordinal(tag)) })
            XCTAssertNotEqual(hash { $0.combine(tag) }, hash { $0.combine(tag.rawValue) })
        }
        XCTAssertEqual(Set(Tag.allCases).count, Tag.allCases.count)
    }

    func testEveryTextBackedEnumHashesItsPlaceInDeclaredOrder() {
        checkHash(TagSetsModel.Medium.self) { $0.ordinal }
        checkHash(TagSetsModel.Reach.ModeTag.self) { $0.ordinal }
        checkHash(TagSetsModel.Orders.Member.self) { $0.ordinal }
        checkHash(TagSetsModel.Word.self) { $0.ordinal }
        checkHash(TagSetsModel.OverByte.self) { $0.ordinal }
    }

    func testAnOrdinalTakesTheNarrowestWidth() {
        let byte: UInt8 = TagSetsModel.OverWord.t64.ordinal
        let wide: UInt16 = TagSetsModel.OverByte.t256.ordinal
        XCTAssertEqual(byte, 64)
        XCTAssertEqual(wide, 256)
    }

    func testAKeyStructHashesTheOrdinalsOfItsTags() {
        let key = Key(medium: .infrared, mode: .passive)
        let ordinals = hash {
            $0.combine(key.medium.ordinal)
            $0.combine(key.mode.ordinal)
        }
        let texts = hash {
            $0.combine(key.medium.rawValue)
            $0.combine(key.mode.rawValue)
        }
        XCTAssertEqual(hash { $0.combine(key) }, ordinals)
        XCTAssertNotEqual(hash { $0.combine(key) }, texts)
        XCTAssertEqual([key: 7][Key(medium: .infrared, mode: .passive)], 7)
        XCTAssertNil([key: 7][Key(medium: .infrared, mode: .active)])
    }

    func testTagsNamedLikeTheMembersOfTheEnumKeepTheirCases() {
        XCTAssertEqual(TagSetsModel.Medium.ordinal.ordinal, 1)
        XCTAssertEqual(TagSetsModel.Medium.hash.ordinal, 2)
        XCTAssertEqual(TagSetsModel.Medium.default.ordinal, 3)
        XCTAssertEqual(TagSetsModel.Medium.ordinal.rawValue, "ordinal")
        XCTAssertNotEqual(TagSetsModel.Medium.ordinal, .hash)
    }

    func testCodingAndValuesKeepTheText() throws {
        XCTAssertEqual(String(decoding: try JSONEncoder().encode(TagSetsModel.Medium.allCases), as: UTF8.self), #"["radio","ordinal","hash","default","infrared","airSound"]"#)
        XCTAssertEqual(try JSONDecoder().decode([TagSetsModel.Medium].self, from: Data(#"["airSound","ordinal"]"#.utf8)), [.airSound, .ordinal])
        XCTAssertThrowsError(try JSONDecoder().decode([TagSetsModel.Medium].self, from: Data("[1]".utf8)))
        XCTAssertEqual(TagSetsModel.Medium(rawValue: "airSound"), .airSound)
        XCTAssertNil(TagSetsModel.Medium(rawValue: "5"))

        let reach = TagSetsModel.Reach(medium: .airSound, mode: .passive)
        XCTAssertEqual(try reach.toGesValue().formatted(), #":Record("Reach", [medium: #airSound, mode: #passive])"#)
        XCTAssertEqual(try TagSetsModel.Reach(gesValue: reach.toGesValue()), reach)
    }
}
