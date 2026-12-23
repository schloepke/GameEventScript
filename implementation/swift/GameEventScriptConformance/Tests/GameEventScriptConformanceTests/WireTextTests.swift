// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import Foundation
import GameEventScriptRuntime
import XCTest

/// Text and bytes on the wire move a word at a time; every result, error and position must be that of a reference that moves one
/// byte after another. Mirrors the C# and TypeScript tests (`GesWireTextTests`, `wire-text.test.ts`).
final class WireTextTests: XCTestCase {
    private static let maxLength = 20

    // Characters of one to four bytes.
    private static let characters = ["a", "é", "\u{7FF}", "\u{800}", "日", "\u{FFFF}", "😀"]

    func testBytesAreWrittenAsOneAfterAnotherAtEveryBitOffset() throws {
        for offset in 0..<64 {
            for length in 0...Self.maxLength {
                let bytes = Self.bytes(length, offset)
                for size in Self.sizes(offset, length) {
                    try assertSameWrites(offset, size, bytes) { writer throws(GesWireError) in try writer.writeBytes(bytes) }
                    try assertSameWrites(offset, size, bytes) { writer throws(GesWireError) in
                        try bytes.withUnsafeBufferPointer { (bytes) throws(GesWireError) in try writer.writeBytes(UnsafeRawBufferPointer(bytes)) }
                    }
                }
                var counting = GesBitWriter.counting()
                try counting.write(0, width: offset)
                try counting.writeBytes(bytes)
                XCTAssertEqual(counting.bitPosition, offset + length * 8)
                XCTAssertEqual(try counting.finish(), (offset + length * 8 + 7) / 8)
            }
        }
    }

    func testTextsAreWrittenAsTheirBytesAtEveryBitOffset() throws {
        var small = 0
        for text in Self.texts() {
            let bytes = Array(text.utf8)
            // A string that Foundation bridges has no contiguous bytes.
            let bridged = NSString(string: text) as String
            small = (small + 11) % 64
            for offset in stride(from: small % 5, to: 64, by: 5) {
                for size in offset == small ? Self.sizes(offset, bytes.count) : [(offset + bytes.count * 8 + 7) / 8] {
                    try assertSameWrites(offset, size, bytes) { writer throws(GesWireError) in try GesWireRules.writeText(&writer, text, width: 0, maxCount: 100, path: "p") }
                    try assertSameWrites(offset, size, bytes) { writer throws(GesWireError) in try GesWireRules.writeText(&writer, bridged, width: 0, maxCount: 100, path: "p") }
                }
                var counting = GesBitWriter.counting()
                try counting.write(0, width: offset)
                try GesWireRules.writeText(&counting, text, width: 0, maxCount: 100, path: "p")
                XCTAssertEqual(counting.bitPosition, offset + bytes.count * 8)
            }
            if !bytes.isEmpty {
                assertWire(GesWireError.tooLong, "p") {
                    var writer = GesBitWriter.counting()
                    try GesWireRules.writeText(&writer, text, width: 7, maxCount: bytes.count - 1, path: "p")
                }
            }
        }
    }

    func testBytesAreReadAsOneAfterAnotherUpToTheEndOfTheData() throws {
        for offset in 0..<8 {
            for length in 0...Self.maxLength {
                let bytes = Self.bytes(length, offset)
                let exact = Self.reference(offset, bytes)
                for after in [0, 1, 7, 8, 9] {
                    let data = exact + [UInt8](repeating: 0xFF, count: after)
                    try data.withUnsafeBytes { data in
                        var reader = GesBitReader(data: data)
                        _ = try reader.read(offset, path: "")
                        var target = [UInt8](repeating: 0, count: length + 2)
                        try target.withUnsafeMutableBytes { try reader.readBytes(into: UnsafeMutableRawBufferPointer(rebasing: $0[1..<(length + 1)]), path: "p") }
                        XCTAssertEqual(target, [0] + bytes + [0], "Nothing is stored beside the destination.")
                        XCTAssertEqual(reader.bitPosition, offset + length * 8)
                        for held in [[], [1, 2, 3], [UInt8](repeating: 7, count: 25)] {
                            var storage: [UInt8] = held
                            reader.seek(to: offset)
                            try reader.readBytes(length, into: &storage, path: "p")
                            XCTAssertEqual(storage, bytes)
                            XCTAssertEqual(reader.bitPosition, offset + length * 8)
                        }
                    }
                }
                if length == 0 { continue }
                for missing in 1...length {
                    try assertUnread(GesWireError.truncated, Array(exact.dropLast(missing)), .max, offset, length)
                    try assertUnread(GesWireError.limitExceeded, exact, exact.count - missing, offset, length)
                }
            }
        }
    }

    func testTextsAreReadBackWithAndWithoutAHeldString() throws {
        for text in Self.texts() {
            let count = text.utf8.count
            for offset in 0..<8 {
                try withBytes(count + 2) { buffer in
                    var writer = GesBitWriter(into: buffer)
                    try writer.write(0, width: offset)
                    try GesWireRules.writeText(&writer, text, width: 7, maxCount: 100, path: "p")
                    let data = UnsafeRawBufferPointer(rebasing: buffer[0..<(try writer.finish())])
                    for held in [nil, text, text + "a", String(text.dropLast()), "é" + text, String(repeating: "x", count: count), NSString(string: text) as String] {
                        var reader = GesBitReader(data: data)
                        _ = try reader.read(offset, path: "")
                        let read = try GesWireRules.readText(&reader, width: 7, maxCount: 100, current: held, path: "p")
                        XCTAssertEqual(Array(read.utf8), Array(text.utf8))
                        XCTAssertEqual(reader.bitPosition, offset + 7 + count * 8)
                    }
                }
            }
        }
    }

    func testTextsThatEndEarlyOrAreInvalidNameTheirField() throws {
        for length in 1...Self.maxLength {
            for place in 0..<length {
                var bytes = [UInt8](repeating: 0x61, count: length)
                bytes[place] = 0xFF
                let data = [UInt8(length)] + bytes
                try data.withUnsafeBytes { data in
                    var reader = GesBitReader(data: data)
                    assertWire(GesWireError.invalidText, "p") { _ = try GesWireRules.readText(&reader, width: 8, maxCount: 100, current: nil, path: "p") }
                    XCTAssertEqual(reader.bitPosition, 8 + length * 8)
                    reader = GesBitReader(data: UnsafeRawBufferPointer(rebasing: data[0...place]))
                    assertWire(GesWireError.truncated, "p") { _ = try GesWireRules.readText(&reader, width: 8, maxCount: 100, current: nil, path: "p") }
                    XCTAssertEqual(reader.bitPosition, 8)
                }
            }
        }
    }

    func testUtf8IsCheckedLikeAStrictDecoderAtEveryPlaceOfAWord() {
        let sequences: [[UInt8]] = [
            [0x80], [0xBF], [0xC0, 0x80], [0xC1, 0xBF], [0xC2], [0xC2, 0x7F], [0xC2, 0xC0], [0xDF, 0xBF], [0xE0, 0x9F, 0xBF], [0xE0, 0xA0, 0x80], [0xE1, 0x80], [0xE1, 0x80, 0x41], [0xED, 0x9F, 0xBF],
            [0xED, 0xA0, 0x80], [0xED, 0xBF, 0xBF], [0xEE, 0x80, 0x80], [0xEF, 0xBF, 0xBF], [0xF0, 0x8F, 0xBF, 0xBF], [0xF0, 0x90, 0x80, 0x80], [0xF0, 0x90, 0x80], [0xF4, 0x8F, 0xBF, 0xBF], [0xF4, 0x90, 0x80, 0x80],
            [0xF5, 0x80, 0x80, 0x80], [0xFF], [0x00], [0x7F],
        ]
        for sequence in sequences {
            for bytes in Self.placed(sequence) {
                // The second form follows a valid character of two bytes, which ends the run of ASCII words.
                for bytes in [bytes, [0xC3, 0xA9] + bytes] {
                    let valid = String(bytes: bytes, encoding: .utf8) != nil
                    XCTAssertEqual(bytes.withUnsafeBytes { GesWireRules.isValidUTF8($0) }, valid, "\(bytes)")
                }
            }
        }
    }

    func testTagNamesAreCheckedByteByByteAtEveryPlaceOfAWord() {
        let characters = Array("az09AZ".utf8)
        for length in 1...Self.maxLength {
            for place in 0..<length {
                for value in UInt8.min...UInt8.max {
                    var bytes = (0..<length).map { $0 == 0 ? characters[0] : characters[($0 + place) % 6] }
                    bytes[place] = value
                    let valid = (0x61...0x7A).contains(value) || place > 0 && ((0x30...0x39).contains(value) || (0x41...0x5A).contains(value))
                    XCTAssertEqual(bytes.withUnsafeBytes { GesWireRules.isTagName($0) }, valid, "\(length) \(place) \(value)")
                }
            }
        }
        XCTAssertFalse(GesWireRules.isTagName(UnsafeRawBufferPointer(start: nil, count: 0)))
    }

    func testDeltasCheckTextsLikeReadersAtEveryPlaceOfAWord() throws {
        let schema = try GesSchemaSet(parsing: "schema :Texts as { shift: :Number integer between 0 and 7, text: :Text max 31, tag: :Tag max 31 }").schema("Texts").bind()
        let sequences: [[UInt8]] = [
            [0x80], [0xC3], [0xC3, 0xA9], [0xE2, 0x82], [0xE2, 0x82, 0xAC], [0xED, 0xA0, 0x80], [0xF0, 0x9F, 0x98, 0x80], [0xF0, 0x9F, 0x98], [0x40], [0x5B], [0x60], [0x7B], [0x2F], [0x3A],
        ]
        let a: [UInt8] = [0x61]
        let baseline = try record([0x62], [0x62])
        for sequence in sequences {
            for bytes in Self.placed(sequence) {
                try assertDelta(record(bytes, a), bytes.withUnsafeBytes { GesWireRules.isValidUTF8($0) } ? nil : GesWireError.invalidText, "text")
                try assertDelta(record(a, bytes), bytes.withUnsafeBytes { GesWireRules.isTagName($0) } ? nil : GesWireError.invalidTag, "tag")
            }
        }
        try assertDelta(record(a, []), GesWireError.invalidTag, "tag")

        func assertDelta(_ record: [UInt8], _ code: String?, _ path: String) throws {
            if let code {
                assertWire(code, path) { _ = try Self.encodeDelta(schema, record, baseline) }
            } else {
                XCTAssertEqual(try Self.decodeDelta(schema, Self.encodeDelta(schema, record, baseline), baseline), record)
            }
        }

        func record(_ text: [UInt8], _ tag: [UInt8]) throws -> [UInt8] {
            try withBytes(64) { buffer in
                var writer = GesBitWriter(into: buffer)
                try writer.write(5, width: 3)
                try writer.write(UInt64(text.count), width: 5)
                for value in text { try writer.write(UInt64(value), width: 8) }
                try writer.write(UInt64(tag.count), width: 5)
                for value in tag { try writer.write(UInt64(value), width: 8) }
                return Array(buffer[0..<(try writer.finish())])
            }
        }
    }

    func testKeyedListsOrderTextKeysByTheirBytes() throws {
        let set = try GesSchemaSet(parsing: "schema :Item as { id: :Text max 20 key, n: :Number integer between 0 and 7 }\nschema :Items as { list: :List(:Item) max 2 }")
        let schema = try set.schema("Items").bind()
        let keys = [
            "", "a", "b", "ab", "aaaaaaa", "aaaaaaaa", "aaaaaaab", "baaaaaaa", "aaaaaaaaa", "aaaaaaaaz", "aaaaaaaéa", "aaaaaaa😀", "aaaaaaa\u{FFFF}", "aaaaaaaaaaaaaaab", "aaaaaaaaaaaaaaaa", "é", "日", "😀",
        ]
        for first in keys {
            for second in keys {
                // Only a list whose keys ascend is written by element, so a changed list shows the order.
                let before = try record(first, second, 1)
                let after = try record(first, second, 2)
                let delta = try Self.encodeDelta(schema, after, before)
                XCTAssertEqual(delta[0] & 2 == 0, first.utf8.lexicographicallyPrecedes(second.utf8), "\(first) \(second)")
                XCTAssertEqual(try Self.decodeDelta(schema, delta, before), after)
            }
        }

        func record(_ first: String, _ second: String, _ value: UInt64) throws -> [UInt8] {
            try withBytes(64) { buffer in
                var writer = GesBitWriter(into: buffer)
                try writer.write(2, width: 2)
                for key in [first, second] {
                    try GesWireRules.writeText(&writer, key, width: 5, maxCount: 20, path: "")
                    try writer.write(value, width: 3)
                }
                return Array(buffer[0..<(try writer.finish())])
            }
        }
    }

    func testValuesCarryTextsOfEveryLength() throws {
        let schema = try GesSchemaSet(parsing: "schema :Card as { shift: :Number integer between 0 and 7, text: :Text max 300 }").schema("Card").bind()
        for text in Self.texts() + ["a", "日"].flatMap({ character in [85, 86, 100].map { String(repeating: character, count: $0) } }) + [String(repeating: "a", count: 300)] {
            for text in [text, NSString(string: text) as String] {
                let data = try GesSchemaValues.encode(schema, card(text))
                XCTAssertEqual(data, Self.reference(12, Array(text.utf8), first: 5 | UInt64(text.utf8.count) << 3))
                XCTAssertEqual(try GesSchemaValues.decode(schema, data).value.asMap?.get("text")?.asText, text)
            }
        }
        assertWire(GesWireError.tooLong, "text") { _ = try GesSchemaValues.encode(schema, card(String(repeating: "a", count: 301))) }

        func card(_ text: String) -> GesValue { .map(keys: ["shift", "text"], values: [.integer(5), .text(text)]) }
    }

    // MARK: - Helpers

    /// Texts of 0 to 20 characters: ASCII alone, and every other character at every place, alone and before ASCII.
    private static func texts() -> [String] {
        let letters = Array("abcdefghijklmnopqrst").map(String.init)
        var texts: [String] = []
        for length in 0...maxLength {
            let ascii = Array(letters[0..<length])
            texts.append(ascii.joined())
            for character in characters {
                for place in 0..<length {
                    var one = ascii
                    one[place] = character
                    texts.append(one.joined())
                    if place + 2 < length {
                        one[place + 1] = character
                        texts.append(one.joined())
                    }
                }
            }
        }
        for character in characters { for count in 1...9 { texts.append(String(repeating: character, count: count)) } }
        return texts
    }

    /// A sequence at every place of `a` bytes of every length.
    private static func placed(_ sequence: [UInt8]) -> [[UInt8]] {
        (sequence.count...maxLength).flatMap { length in
            (0...(length - sequence.count)).map { [UInt8](repeating: 0x61, count: $0) + sequence + [UInt8](repeating: 0x61, count: length - sequence.count - $0) }
        }
    }

    /// Buffer sizes around the end of the bits and of their last whole word, which the writer stores alone.
    private static func sizes(_ offset: Int, _ length: Int) -> [Int] {
        let bits = offset + length * 8
        let whole = bits / 64 * 8
        return Array(Set([whole - 1, whole, (bits + 7) / 8 - 1, (bits + 7) / 8, whole + 16].filter { $0 >= 0 }))
    }

    private static func bytes(_ length: Int, _ seed: Int) -> [UInt8] { (0..<length).map { UInt8(truncatingIfNeeded: $0 * 73 + seed * 31 + 129) } }

    /// The bytes after an offset, moved bit by bit.
    private static func reference(_ offset: Int, _ bytes: [UInt8], first: UInt64 = 0) -> [UInt8] {
        var data = [UInt8](repeating: 0, count: (offset + bytes.count * 8 + 7) / 8)
        for bit in 0..<offset where first >> UInt64(bit) & 1 != 0 { data[bit / 8] |= 1 << UInt8(bit % 8) }
        for bit in 0..<(bytes.count * 8) where bytes[bit / 8] >> UInt8(bit % 8) & 1 != 0 { data[(offset + bit) / 8] |= 1 << UInt8((offset + bit) % 8) }
        return data
    }

    private static func encodeDelta(_ schema: GesBoundSchema, _ record: [UInt8], _ baseline: [UInt8]) throws -> [UInt8] {
        try withBytes(128) { buffer in
            let size = try record.withUnsafeBytes { record in try baseline.withUnsafeBytes { try GesSchemaDelta.encode(schema, record: record, baseline: $0, into: buffer) } }
            return Array(buffer[0..<size])
        }
    }

    private static func decodeDelta(_ schema: GesBoundSchema, _ delta: [UInt8], _ baseline: [UInt8]) throws -> [UInt8] {
        try withBytes(128) { buffer in
            let decoded = try delta.withUnsafeBytes { delta in try baseline.withUnsafeBytes { try GesSchemaDelta.decode(schema, delta: delta, baseline: $0, into: buffer) } }
            return Array(buffer[0..<decoded.byteCount])
        }
    }

    private typealias Outcome = (position: Int, count: Int?, bytes: [UInt8])

    /// Compares writing with single writes of eight bits, in a buffer of any size: the bytes stored, the failure and the position.
    private func assertSameWrites(_ offset: Int, _ size: Int, _ bytes: [UInt8], _ write: (inout GesBitWriter) throws(GesWireError) -> Void) throws {
        let expected = run { writer throws(GesWireError) in for value in bytes { try writer.write(UInt64(value), width: 8) } }
        let actual = run(write)
        XCTAssertEqual(actual.position, expected.position, "offset \(offset), size \(size), \(bytes.count) bytes")
        XCTAssertEqual(actual.count, expected.count)
        XCTAssertEqual(actual.bytes, expected.bytes, "offset \(offset), size \(size), \(bytes.count) bytes")
        if let count = actual.count { XCTAssertEqual(Array(actual.bytes[0..<count]), Self.reference(offset, bytes)) }

        func run(_ write: (inout GesBitWriter) throws(GesWireError) -> Void) -> Outcome {
            withBytes(size) { buffer in
                buffer.initializeMemory(as: UInt8.self, repeating: 0xA5)
                var writer = GesBitWriter(into: buffer)
                var position = -1
                do throws(GesWireError) {
                    try writer.write(0, width: offset)
                    do throws(GesWireError) {
                        try write(&writer)
                    } catch {
                        position = writer.bitPosition
                        throw error
                    }
                    position = writer.bitPosition
                    let count = try writer.finish()
                    return (position, count, Array(buffer))
                } catch {
                    XCTAssertEqual(error.code, GesWireError.bufferTooSmall)
                    XCTAssertEqual(error.path, "")
                    return (position, nil, Array(buffer))
                }
            }
        }
    }

    private func assertUnread(_ code: String, _ data: [UInt8], _ limit: Int, _ offset: Int, _ length: Int) throws {
        try data.withUnsafeBytes { data in
            var reader = GesBitReader(data: data, byteLimit: limit)
            if offset > min(data.count, limit) * 8 { return }
            _ = try reader.read(offset, path: "")
            var target = [UInt8](repeating: 0, count: length)
            assertWire(code, "p") { try target.withUnsafeMutableBytes { try reader.readBytes(into: $0, path: "p") } }
            XCTAssertEqual(target, [UInt8](repeating: 0, count: length))
            var storage: [UInt8] = [1, 2]
            assertWire(code, "p") { try reader.readBytes(length, into: &storage, path: "p") }
            XCTAssertEqual(storage, [1, 2])
            XCTAssertEqual(reader.bitPosition, offset)
        }
    }

    private func assertWire(_ code: String, _ path: String, _ action: () throws -> Void) {
        XCTAssertThrowsError(try action()) { error in
            XCTAssertEqual((error as? GesWireError)?.code, code)
            XCTAssertEqual((error as? GesWireError)?.path, path)
        }
    }
}

private func withBytes<Result>(_ count: Int, _ body: (UnsafeMutableRawBufferPointer) throws -> Result) rethrows -> Result {
    let buffer = UnsafeMutableRawBufferPointer.allocate(byteCount: count, alignment: 8)
    defer { buffer.deallocate() }
    return try body(buffer)
}
