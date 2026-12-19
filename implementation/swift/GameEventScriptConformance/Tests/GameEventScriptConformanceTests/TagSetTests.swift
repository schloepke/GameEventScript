// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import ConformanceInstrumentation
import GameEventScriptRuntime
import XCTest

/// Sets of tags in one word (specs/PublicApi.md#tag-sets), compared with the standard set.
final class TagSetTests: XCTestCase {
    private typealias Medium = TagSetsModel.Medium
    private typealias Media = GesTagSet<TagSetsModel.Medium>

    /// A hand-written tag whose last ordinal no generated enum of the protocol has.
    private enum Loose: GesTag {
        case low, high, beyond

        var ordinal: UInt8 {
            switch self {
            case .low: 0
            case .high: 63
            case .beyond: 64
            }
        }
    }

    func testATagSetIsOneTrivialWord() {
        XCTAssertTrue(_isPOD(Media.self))
        XCTAssertEqual(MemoryLayout<Media>.size, 8)
        XCTAssertEqual(MemoryLayout<Media>.stride, 8)
    }

    func testEveryOperationEqualsThatOfAStandardSet() {
        let tags = Array(Medium.allCases)
        let subsets = (0..<(1 << tags.count)).map { mask in Set(tags.indices.filter { mask >> $0 & 1 == 1 }.map { tags[$0] }) }
        for first in subsets {
            let set = Media(first)
            XCTAssertEqual(set.tags, first)
            XCTAssertEqual(set, Media(Array(first)))
            XCTAssertEqual(set.isEmpty, first.isEmpty)
            for tag in tags {
                XCTAssertEqual(set.contains(tag), first.contains(tag))
                var (inserted, updated, removed) = (set, set, set)
                let result = inserted.insert(tag)
                XCTAssertEqual(result.inserted, !first.contains(tag))
                XCTAssertEqual(result.memberAfterInsert, tag)
                XCTAssertEqual(inserted.tags, first.union([tag]))
                XCTAssertEqual(updated.update(with: tag), first.contains(tag) ? tag : nil)
                XCTAssertEqual(updated, inserted)
                XCTAssertEqual(removed.remove(tag), first.contains(tag) ? tag : nil)
                XCTAssertEqual(removed.tags, first.subtracting([tag]))
            }
            for second in subsets {
                let other = Media(second)
                XCTAssertEqual(set.union(other).tags, first.union(second))
                XCTAssertEqual(set.intersection(other).tags, first.intersection(second))
                XCTAssertEqual(set.symmetricDifference(other).tags, first.symmetricDifference(second))
                XCTAssertEqual(set.subtracting(other).tags, first.subtracting(second))
                XCTAssertEqual(set.isSubset(of: other), first.isSubset(of: second))
                XCTAssertEqual(set.isDisjoint(with: other), first.isDisjoint(with: second))
                XCTAssertEqual(set == other, first == second)
                var (united, common, either) = (set, set, set)
                united.formUnion(other)
                common.formIntersection(other)
                either.formSymmetricDifference(other)
                XCTAssertEqual([united, common, either], [set.union(other), set.intersection(other), set.symmetricDifference(other)])
            }
        }
        XCTAssertEqual(Set(subsets.map { Media($0) }).count, subsets.count)
    }

    func testEnumsOfAtMost64TagsAreTags() {
        XCTAssertTrue(TagSetsModel.Word.t0 as Any is any GesTag)
        XCTAssertFalse(TagSetsModel.OverWord.t0 as Any is any GesTag)
        XCTAssertFalse(TagSetsModel.OverByte.t0 as Any is any GesTag)
        XCTAssertTrue(TagSetsModel.Orders.Member.scan as Any is any GesTag)
        let word = GesTagSet<TagSetsModel.Word>(TagSetsModel.Word.allCases)
        XCTAssertEqual(word.tags.count, 64)
        XCTAssertTrue(word.contains(.t63))
        let last: GesTagSet<TagSetsModel.Word> = [.t63]
        XCTAssertTrue(last.contains(.t63))
        XCTAssertFalse(last.contains(.t0))
    }

    func testNoSetContainsATagOfAnOrdinalAbove63() {
        var all: GesTagSet<Loose> = [.low, .high]
        XCTAssertFalse(all.contains(.beyond))
        XCTAssertNil(all.remove(.beyond))
        XCTAssertEqual(all.tags, [.low, .high])
    }

    func testTagSetsAllocateNothing() throws {
        #if !canImport(Darwin)
            throw XCTSkip("The allocation counter uses libmalloc.")
        #else
            guard ges_allocation_install(), ges_allocation_controls() else { throw XCTSkip("The allocation counter is not available.") }
            let tags = Array(Medium.allCases)
            var found = 0

            func round() {
                var set: Media = [.radio, .infrared, .airSound]
                for tag in tags where set.contains(tag) { found += 1 }
                set.insert(.hash)
                set.remove(.radio)
                set.formUnion([.default])
                found += set.isDisjoint(with: Media(tags)) ? 1 : 0
                var hasher = Hasher()
                hasher.combine(set)
                found &+= hasher.finalize() & 1
            }

            round()
            XCTAssertTrue(ges_allocation_begin())
            for _ in 0..<1000 { round() }
            let sample = ges_allocation_end()
            XCTAssertTrue(sample.valid)
            XCTAssertEqual(sample.allocations, 0)
            XCTAssertEqual(sample.bytes, 0)
            XCTAssertGreaterThan(found, 0)
        #endif
    }
}
