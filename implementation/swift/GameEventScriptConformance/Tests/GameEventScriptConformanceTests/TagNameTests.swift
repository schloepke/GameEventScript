// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import XCTest

@testable import GameEventScriptRuntime

/// The words of tag names (`GesNameWord`), which must never show: values, names and message tags compare, order and hash as
/// their texts do. The word vectors are the same in both ports, so both compute the same words. Portable behavior belongs to
/// the conformance suite runtime/tag-names.md. Mirrors the C# tests (GesTagNameTests).
final class TagNameTests: XCTestCase {
    // Names of equal length that share the first ten and the last eleven characters, which are all their hash takes part in.
    private static let colliding = "collidingtag1sharedending"
    private static let collided = "collidingtag2sharedending"

    private static let vectors: [(name: String, word: UInt64)] = [
        ("a", 0x0940_0000_0000_0000),
        ("z", 0x0F80_0000_0000_0000),
        ("a0", 0x0941_0000_0000_0000),
        ("a9", 0x094A_0000_0000_0000),
        ("aA", 0x094B_0000_0000_0000),
        ("aZ", 0x0964_0000_0000_0000),
        ("az", 0x097E_0000_0000_0000),
        ("tracked", 0x0E36_967B_E9A0_0000),
        ("contactabc", 0x09F3_CB89_67E2_59A7),
        ("zzzzzzzzzz", 0x0FBE_FBEF_BEFB_EFBE),
        ("contactabcd", 0xB759_A974_14D2_575B),
        ("contactstatetracked", 0xF8A8_6E26_2DEB_BF61),
        ("abcdefghij0123456789", 0xA87D_96B6_8CB7_7A4C),
        ("aLongTagNameWithMoreThanTwentyCharacters9", 0xDD19_21A6_BCEF_B0C3),
        (colliding, 0xB1DA_49A9_B124_7AF3),
        (collided, 0xB1DA_49A9_B124_7AF3),
    ]

    // A small deterministic generator, so that every run checks the same names.
    private struct Seeded: RandomNumberGenerator {
        var state: UInt64

        mutating func next() -> UInt64 {
            state &+= 0x9E37_79B9_7F4A_7C15
            var z = state
            z = (z ^ (z >> 30)) &* 0xBF58_476D_1CE4_E5B9
            z = (z ^ (z >> 27)) &* 0x94D0_49BB_1331_11EB
            return z ^ (z >> 31)
        }
    }

    func testWordsAreTheSameInEveryPort() {
        for (name, word) in Self.vectors {
            XCTAssertEqual(GesNameWord.tag(name), word, name)
            XCTAssertEqual(GesNameWord.isPacked(word), name.utf8.count <= GesNameWord.maxLength, name)
            guard GesNameWord.isPacked(word) else { continue }
            XCTAssertEqual(GesNameWord.length(word), name.utf8.count)
            XCTAssertEqual(GesNameWord.text(word), name)
            XCTAssertEqual(GesNameWord.literal(word), "#" + name)
        }
    }

    // Every character at every place of a packed name comes back.
    func testPackedNamesUnpackToTheirText() {
        let characters = Array("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz")
        for length in 1...GesNameWord.maxLength {
            for shift in characters.indices {
                let name = String((0..<length).map { characters[(shift + $0 * 7) % characters.count] })
                let word = Array(name.utf8).withUnsafeBufferPointer(GesNameWord.pack)
                XCTAssertEqual(GesNameWord.text(word), name)
                XCTAssertEqual(GesNameWord.literal(word), "#" + name)
            }
        }
    }

    func testOnlyTagNamesHaveAWord() {
        for text in ["", "0", "A", "Tracked", "9a", "#a", "a b", "a_b", "a-b", "a/", "a:", "a@", "a[", "a`", "a{", "a\0", "é", "aé", "ａ", "contactabcd ", "contactabcdé", "contactab_d", "Contactabcd", "contactabcdefg_"] {
            XCTAssertEqual(GesNameWord.tag(text), GesNameWord.none, text)
            XCTAssertThrowsError(try GesTagName(text)) { XCTAssertEqual($0 as? GesMessageError, .invalidTag) }
            XCTAssertThrowsError(try GesValue.tag(text))
        }
        XCTAssertEqual(Array("Sensed".utf8).withUnsafeBufferPointer(GesNameWord.pack) == GesNameWord.none, false)
        XCTAssertEqual(Array("abcdefghijk".utf8).withUnsafeBufferPointer(GesNameWord.pack), GesNameWord.none)
    }

    // Random names, many of them sharing a prefix or an ending, compare as their texts in every form.
    func testValuesCompareAsTheirTexts() throws {
        var random = Seeded(state: 4210)
        let names = (0..<400).map { _ in Self.randomName(&random) } + [Self.colliding, Self.collided]
        let values = try names.map { try GesValue.tag($0) }
        let tagNames = try names.map { try GesTagName($0) }
        for left in names.indices {
            XCTAssertEqual(values[left].textValue, names[left])
            XCTAssertEqual(tagNames[left].text, names[left])
            for right in names.indices {
                let less = names[left].utf8.lexicographicallyPrecedes(names[right].utf8)
                let equal = names[left] == names[right]
                guard (values[left] == values[right]) == equal,
                    (tagNames[left] == tagNames[right]) == equal,
                    (tagNames[left] < tagNames[right]) == less,
                    values[left].compareText(values[right]) == (equal ? 0 : less ? -1 : 1),
                    !equal || values[left].hashValue == values[right].hashValue && tagNames[left].hashValue == tagNames[right].hashValue
                else { return XCTFail("\(names[left]) \(names[right])") }
            }
        }
        XCTAssertEqual(Set(values).count, Set(names).count)
        XCTAssertEqual(Set(tagNames).count, Set(names).count)
    }

    func testEqualHashesOfDifferentNamesDecideNothing() throws {
        let first = try GesValue.tag(Self.colliding)
        let second = try GesValue.tag(Self.collided)

        XCTAssertEqual(first.hashValue, second.hashValue)
        XCTAssertNotEqual(first, second)
        XCTAssertNotEqual(try GesTagName(Self.colliding), try GesTagName(Self.collided))
        XCTAssertEqual(Array(try GesMessageTags([Self.colliding, Self.collided, Self.colliding])), [Self.colliding, Self.collided])
        let message = try GameEventScriptMessage(name: "Ping", arguments: [], tags: [Self.colliding])
        XCTAssertEqual(try message.withTags([Self.collided]).tags, [Self.colliding, Self.collided])
        XCTAssertEqual(message.withTags(try GesMessageTags([Self.collided])).tags, [Self.colliding, Self.collided])
        XCTAssertTrue(try message.hasTag(Self.colliding))
        XCTAssertFalse(try message.hasTag(Self.collided))
        XCTAssertFalse(message.hasTag(try GesTagName(Self.collided)))
        XCTAssertNotEqual(message, try GameEventScriptMessage(name: "Ping", arguments: [], tags: [Self.collided]))
    }

    func testATagAndItsTextAreDifferentValuesAndOneMapKey() throws {
        let map = GesValue.map(keys: ["alice", "contactstatetracked"], values: [.integer(1), .integer(2)])
        for (name, value) in [("alice", 1), ("contactstatetracked", 2)] as [(String, Int64)] {
            XCTAssertNotEqual(try GesValue.tag(name), .text(name))
            XCTAssertNotEqual(GesValue.text(name), try .tag(name))
            XCTAssertEqual(Set([try GesValue.tag(name), .text(name), try .tag(String(decoding: Array(name.utf8), as: UTF8.self))]).count, 2)
            XCTAssertEqual(map[try GesTagName(name).text], .integer(value))
        }
        XCTAssertEqual(map.borrowedMapEntry(tag: try .tag("alice")), .integer(1))
        XCTAssertEqual(map.borrowedMapEntry(tag: try .tag("alic")), .nothing)
        XCTAssertNil(map.borrowedMapEntry(tag: .text("alice")))
    }

    func testNamesServeWhereTheirTextDoes() throws {
        let short = try GesTagName("tracked")
        let long = try GesTagName("contactstatetracked")

        XCTAssertEqual(short.description, "#tracked")
        XCTAssertEqual("\(long)", "#contactstatetracked")
        XCTAssertEqual(GesValue.tag(short), try .tag("tracked"))
        XCTAssertEqual(GesValue.tag(long), try .tag("contactstatetracked"))
        let tags = GesMessageTags(short, long, try GesTagName("tracked"))
        XCTAssertEqual(Array(tags), ["tracked", "contactstatetracked"])
        XCTAssertEqual(tags, try GesMessageTags(["tracked", "contactstatetracked"]))
        let message = try GameEventScriptMessage(name: "Ping", arguments: []).withTags(tags)
        XCTAssertTrue(message.hasTag(short) && message.hasTag(long))
        XCTAssertFalse(message.hasTag(try GesTagName("contactstatetracker")))
        XCTAssertEqual([short, long].sorted().map(\.text), ["contactstatetracked", "tracked"])
    }

    // More tags than GesMessageTags keeps words for.
    func testManyTagsKeepTheirFirstOccurrence() throws {
        var random = Seeded(state: 77)
        for _ in 0..<200 {
            let given = (0..<Int.random(in: 0..<12, using: &random)).map { _ in Int.random(in: 0..<3, using: &random) == 0 ? "contactstate" + ["a", "b", "c"].randomElement(using: &random)! : "t\(Int.random(in: 0..<6, using: &random))" }
            let more = (0..<Int.random(in: 0..<6, using: &random)).map { _ in "t\(Int.random(in: 0..<9, using: &random))" }
            let tags = try GesMessageTags(given.enumerated().map { $0.offset % 3 == 0 ? " #" + $0.element : $0.element })
            XCTAssertEqual(Array(tags), Self.unique(given))
            XCTAssertEqual(tags, try GesMessageTags(Self.unique(given)))
            let merged = try GameEventScriptMessage(name: "Ping", arguments: []).withTags(tags).withTags(GesMessageTags(more))
            XCTAssertEqual(merged.tags, Self.unique(given + more))
            for tag in given + more + ["t99"] { XCTAssertEqual(merged.hasTag(try GesTagName(tag)), merged.tags.contains(tag), tag) }
        }
    }

    // Names, values and tags are immutable, so threads share them without synchronization.
    func testThreadsShareNamesAndValues() throws {
        let names = ["tracked", "contactstatetracked", Self.colliding, Self.collided]
        let tagNames = try names.map { try GesTagName($0) }
        let tags = try GesMessageTags(names)
        let shared = SharedValues(values: tagNames.map(GesValue.tag))
        DispatchQueue.concurrentPerform(iterations: 4) { _ in
            for round in 0..<20_000 {
                let index = round & 3
                let copy = shared.values[index]
                precondition(copy == .tag(tagNames[index]) && copy != shared.values[index ^ 1] && tags.contains(names[index]) && copy.textValue == names[index])
            }
        }
    }

    // Lends immutable values to several threads.
    private struct SharedValues: @unchecked Sendable { let values: [GesValue] }

    private static func unique(_ tags: [String]) -> [String] {
        var seen = Set<String>()
        return tags.filter { seen.insert($0).inserted }
    }

    private static func randomName(_ random: inout Seeded) -> String {
        let characters = Array("abcxyzABYZ0189")
        var name = ["", "a", "contactab", "contactabc", "contactabcd", "collidingtag"].randomElement(using: &random)!
        if name.isEmpty { name = String(UnicodeScalar(UInt8.random(in: 97...122, using: &random))) }
        for _ in 0..<Int.random(in: 0..<(Int.random(in: 0..<3, using: &random) == 0 ? 16 : 3), using: &random) { name.append(characters.randomElement(using: &random)!) }
        return Int.random(in: 0..<4, using: &random) == 0 ? name + "sharedending" : name
    }
}
