// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The sizes of a decoded delta.
public struct GesSchemaDeltaDecoded: Sendable {
    /// The bytes of the resulting full record in the buffer.
    public let byteCount: Int
    /// The bytes the delta occupied; further data may follow them.
    public let deltaByteCount: Int
}

/// Converts between full records of a schema and deltas against a baseline, the full record the receiver already holds.
/// Both directions compare wire values and allocate nothing on success. Data is untrusted: every limit is checked, and
/// invalid data fails with a `GesWireError`. The buffers must stay valid during a call.
public enum GesSchemaDelta {
    /// Writes what differs between a full record and its baseline.
    /// - Parameters:
    ///   - schema: The bound schema, of the kind `schema`.
    ///   - record: The full record to send.
    ///   - baseline: The full record the receiver holds.
    ///   - buffer: The buffer that receives the delta, separate from both records; `maxByteCount` of the schema always suffices.
    ///     Encoding also uses it as scratch space, so a smaller buffer can fail with `wire.bufferTooSmall` even when the delta would fit.
    /// - Returns: The number of bytes written.
    /// - Throws: `GesWireError` when a record is invalid, their keys differ, the buffer overlaps a record or the schema is no `schema`.
    public static func encode(_ schema: GesBoundSchema, record: UnsafeRawBufferPointer, baseline: UnsafeRawBufferPointer, into buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> Int {
        try check(schema)
        try checkSeparate(buffer, record, baseline)
        var encoder = GesSchemaDeltaEncoder(schema, record, baseline, buffer)
        return try encoder.run()
    }

    /// Writes the full record that a delta produces against its baseline.
    /// - Parameters:
    ///   - schema: The bound schema, of the kind `schema`.
    ///   - delta: The delta; it may continue after it.
    ///   - baseline: The full record this side holds.
    ///   - buffer: The buffer that receives the record, separate from the delta and the baseline; `maxByteCount` of the schema always suffices.
    ///   - byteLimit: An optional limit on the bytes of this delta.
    /// - Returns: The bytes of the record and of the delta.
    /// - Throws: `GesWireError` when the data is no valid delta for this baseline, the buffer overlaps an input or the schema is no `schema`.
    public static func decode(_ schema: GesBoundSchema, delta: UnsafeRawBufferPointer, baseline: UnsafeRawBufferPointer, into buffer: UnsafeMutableRawBufferPointer, byteLimit: Int = .max) throws(GesWireError) -> GesSchemaDeltaDecoded {
        var bit = 0
        return try decode(schema, delta: delta, baseline: baseline, into: buffer, byteLimit: byteLimit, bit: &bit)
    }

    // `bit` holds the position in the delta when it fails, for the dump.
    static func decode(_ schema: GesBoundSchema, delta: UnsafeRawBufferPointer, baseline: UnsafeRawBufferPointer, into buffer: UnsafeMutableRawBufferPointer, byteLimit: Int, bit: inout Int) throws(GesWireError) -> GesSchemaDeltaDecoded {
        try check(schema)
        try checkSeparate(buffer, delta, baseline)
        var decoder = GesSchemaDeltaDecoder(schema, delta, baseline, buffer, byteLimit)
        do throws(GesWireError) {
            return try decoder.run()
        } catch {
            bit = decoder.bitPosition
            throw error
        }
    }

    private static func check(_ schema: GesBoundSchema) throws(GesWireError) {
        if schema.kind != .schema { throw GesWireError(GesWireError.typeMismatch) }
    }

    // A target that overlaps an input would overwrite bytes that are still to be read.
    private static func checkSeparate(_ buffer: UnsafeMutableRawBufferPointer, _ first: UnsafeRawBufferPointer, _ second: UnsafeRawBufferPointer) throws(GesWireError) {
        if overlap(buffer, first) || overlap(buffer, second) { throw GesWireError(GesWireError.overlappingBuffers) }
    }

    private static func overlap(_ buffer: UnsafeMutableRawBufferPointer, _ input: UnsafeRawBufferPointer) -> Bool {
        guard let target = buffer.baseAddress, let source = input.baseAddress, !buffer.isEmpty, !input.isEmpty else { return false }
        return UnsafeRawPointer(target) < source + input.count && source < UnsafeRawPointer(target) + buffer.count
    }

    // The difference of two indices without overflow; a wrapping field takes the shorter way, and an exact half period is negative.
    static func difference(_ node: GesSchemaNode, _ index: UInt64, _ baseline: UInt64) -> (magnitude: UInt64, negative: Bool) {
        GesWireRules.difference(index, baseline, node.maxIndex, node.wrapping)
    }
}

// A key of a keyed list where it was read: the sort value of a scalar key, or the first bit and count of a Text key's bytes.
struct GesSchemaKeyMark {
    var order: UInt64
    var bytes: Int
    var count: Int
}

// What the encoder and decoder share: one schema's nodes, read in the full encoding.
struct GesSchemaFullCopy {
    let nodes: [GesSchemaNode]
    let infos: [GesSchemaNodeInfo]

    func path(_ index: Int) -> String { infos[index].path }

    // One validated value of a fixed width, or the bits of a number.
    func wire(_ source: inout GesSchemaReader, _ index: Int) throws(GesWireError) -> UInt64 {
        let node = nodes[index]
        let value = try source.getBits(node.width, index)
        if node.kind != .float {
            if value > node.maxIndex { throw GesWireError(GesWireError.invalidIndex, path(index)) }
            return value
        }
        let number = Double(bitPattern: value)
        if number.isNaN || value == 1 << 63 || (node.hasRange && number.isInfinite) { throw GesWireError(GesWireError.invalidNumber, path(index)) }
        if node.hasRange && (number < node.lowerValue || number > node.upperValue) { throw GesWireError(GesWireError.outOfRange, path(index)) }
        return value
    }

    // A field in its full encoding with its presence bit, validated and written only when asked for.
    func fullField(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, write: Bool) throws(GesWireError) {
        if nodes[index].optional {
            let present = try source.getBits(1, index)
            if write { try target.putBits(present, 1) }
            if present == 0 { return }
        }
        try fullValue(&source, index, &target, write: write)
    }

    func fullValue(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, write: Bool) throws(GesWireError) {
        let node = nodes[index]
        switch node.kind {
        case .nothing:
            break
        case .boolean:
            let flag = try source.getBits(1, index)
            if write { try target.putBits(flag, 1) }
        case .text:
            try fullText(&source, index, &target, write: write)
        case .list:
            let count = node.fixed ? UInt64(node.maxCount) : try source.getBits(node.width, index)
            if count > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, path(index)) }
            if write { try target.putBits(count, node.width) }
            var item: UInt64 = 0
            while item < count {
                try fullField(&source, index + 1, &target, write: write)
                item += 1
            }
        case .group:
            var child = index + 1
            while child < node.next {
                try fullField(&source, child, &target, write: write)
                child = nodes[child].next
            }
        case .union:
            let position = try wire(&source, index)
            if write { try target.putBits(position, node.width) }
            try fullValue(&source, GesSchemaNumbers.alternative(nodes, index, Int(position)), &target, write: write)
        default:
            let value = try wire(&source, index)
            if write { try target.putBits(value, node.width) }
        }
    }

    // The bytes need not start at a byte boundary, so they are checked as they pass, without a buffer.
    func fullText(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, write: Bool) throws(GesWireError) {
        let node = nodes[index]
        let count = node.fixed ? UInt64(node.maxCount) : try source.getBits(node.width, index)
        if count > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, path(index)) }
        try source.require(Int(count) * 8, index)
        if write { try target.putBits(count, node.width) }
        if node.holdsIdValues { return try idText(&source, index, &target, write: write, Int(count)) }
        var text = GesSchemaUtf8Scanner()
        var valid = node.isBytes || !node.isTagText || count > 0
        var left = Int(count)
        while left > 0 {
            var bytes = min(left, 8)
            var word = try source.getBits(bytes * 8, index)
            if write { try target.putBits(word, bytes * 8) }
            if valid && !node.isBytes {
                if node.isTagText {
                    valid = (left < Int(count) || (0x61...0x7A).contains(word & 0xFF)) && GesWireRules.areLettersOrDigits(word, bytes)
                } else if !text.isComplete || !GesWireRules.isASCII(word) {
                    while bytes > 0 && valid {
                        valid = text.next(UInt8(truncatingIfNeeded: word))
                        word >>= 8
                        bytes -= 1
                    }
                }
            }
            left -= 8
        }
        if !valid { throw GesWireError(node.isTagText ? GesWireError.invalidTag : GesWireError.invalidText, path(index)) }
        if !node.isTagText && !node.isBytes && !text.isComplete { throw GesWireError(GesWireError.invalidText, path(index)) }
    }

    // The canonical text of an id of several values is checked as a whole; its form limits its length.
    private func idText(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, write: Bool, _ count: Int) throws(GesWireError) {
        let failure: GesWireError? = withUnsafeTemporaryAllocation(byteCount: count, alignment: 1) { text in
            do throws(GesWireError) {
                let bytes = UnsafeMutableRawBufferPointer(rebasing: text[0..<count])
                try source.getBytes(into: bytes)
                if write { try target.putBytes(UnsafeRawBufferPointer(bytes)) }
            } catch {
                return error
            }
            let bytes = UnsafeRawBufferPointer(rebasing: text[0..<count])
            let accepted = GesWireRules.isValidUTF8(bytes) && infos[index].idForm!.accepts(bytes)
            return accepted ? nil : GesWireError(GesWireError.invalidText, path(index))
        }
        if let failure { throw failure }
    }

    // The sort value of a key: an integer without a range compares with its sign, every other key by its index.
    func keyOrder(_ index: Int, _ value: UInt64) -> UInt64 {
        let key = nodes[index]
        return key.kind == .integer && !key.hasRange ? value ^ (UInt64(1) << 63) : value
    }

    // Reads, validates and, when asked, writes a key of a keyed list.
    func readKey(_ source: inout GesSchemaReader, _ key: Int, _ target: inout GesSchemaWriter, write: Bool) throws(GesWireError) -> GesSchemaKeyMark {
        let node = nodes[key]
        if node.kind != .text {
            let value = try wire(&source, key)
            if write { try target.putBits(value, node.width) }
            return GesSchemaKeyMark(order: keyOrder(key, value), bytes: 0, count: 0)
        }
        let bytes = source.bitPosition + (node.fixed ? 0 : node.width)
        try fullText(&source, key, &target, write: write)
        return GesSchemaKeyMark(order: 0, bytes: bytes, count: (source.bitPosition - bytes) / 8)
    }

    // Compares two keys of one reader: scalars by their sort value, Text by its UTF-8 bytes, which is Unicode scalar order,
    // a prefix first. The reader keeps its position.
    func compareKeys(_ key: Int, _ source: inout GesSchemaReader, _ first: GesSchemaKeyMark, _ second: GesSchemaKeyMark) throws(GesWireError) -> Int {
        if nodes[key].kind != .text { return first.order < second.order ? -1 : first.order > second.order ? 1 : 0 }
        let at = source.bitPosition
        defer { source.seek(at) }
        let shared = min(first.count, second.count)
        var index = 0
        while index < shared {
            let width = min(shared - index, 8) * 8
            source.seek(first.bytes + index * 8)
            let left = try source.getBits(width, key)
            source.seek(second.bytes + index * 8)
            let right = try source.getBits(width, key)
            // The first byte is the lowest of a word and the highest of its order.
            if left != right { return left.byteSwapped < right.byteSwapped ? -1 : 1 }
            index += 8
        }
        return first.count < second.count ? -1 : first.count > second.count ? 1 : 0
    }

    // Compares two keys of two readers, as above; both keep their positions.
    func compareKeys(_ key: Int, _ first: inout GesSchemaReader, _ a: GesSchemaKeyMark, _ second: inout GesSchemaReader, _ b: GesSchemaKeyMark) throws(GesWireError) -> Int {
        if nodes[key].kind != .text { return a.order < b.order ? -1 : a.order > b.order ? 1 : 0 }
        let firstAt = first.bitPosition
        let secondAt = second.bitPosition
        defer {
            first.seek(firstAt)
            second.seek(secondAt)
        }
        let shared = min(a.count, b.count)
        var index = 0
        while index < shared {
            let width = min(shared - index, 8) * 8
            first.seek(a.bytes + index * 8)
            let left = try first.getBits(width, key)
            second.seek(b.bytes + index * 8)
            let right = try second.getBits(width, key)
            if left != right { return left.byteSwapped < right.byteSwapped ? -1 : 1 }
            index += 8
        }
        return a.count < b.count ? -1 : a.count > b.count ? 1 : 0
    }

    // Writes a key that was read from `source` again; `source` keeps its position.
    func writeKey(_ key: Int, _ source: inout GesSchemaReader, _ mark: GesSchemaKeyMark, _ target: inout GesSchemaWriter) throws(GesWireError) {
        let node = nodes[key]
        if node.kind != .text {
            try target.putBits(keyOrder(key, mark.order), node.width)
            return
        }
        if !node.fixed { try target.putBits(UInt64(mark.count), node.width) }
        let at = source.bitPosition
        defer { source.seek(at) }
        source.seek(mark.bytes)
        try copyBits(&source, mark.count * 8, &target)
    }

    // A keyed list in its full encoding, validated and written only when asked for; returns whether its keys ascend strictly.
    func ascending(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, write: Bool) throws(GesWireError) -> Bool {
        let node = nodes[index]
        let count = try source.getBits(node.width, index)
        if count > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, path(index)) }
        if write { try target.putBits(count, node.width) }
        var ascending = true
        var previous = GesSchemaKeyMark(order: 0, bytes: 0, count: 0)
        var item: UInt64 = 0
        while item < count {
            let mark = try readKey(&source, index + 2, &target, write: write)
            if item > 0, try compareKeys(index + 2, &source, mark, previous) <= 0 { ascending = false }
            previous = mark
            try rest(&source, index, &target, write: write)
            item += 1
        }
        return ascending
    }

    // Reads the next key of one list; returns whether it follows the previous one strictly.
    func advance(_ source: inout GesSchemaReader, _ key: Int, _ mark: inout GesSchemaKeyMark, _ writer: inout GesSchemaWriter) throws(GesWireError) -> Bool {
        let next = try readKey(&source, key, &writer, write: false)
        let follows = try compareKeys(key, &source, next, mark) > 0
        mark = next
        return follows
    }

    // The fields of a keyed list's element after its key.
    func rest(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, write: Bool) throws(GesWireError) {
        let end = nodes[index + 1].next
        var child = nodes[index + 2].next
        while child < end {
            try fullField(&source, child, &target, write: write)
            child = nodes[child].next
        }
    }

    // The first pass over a keyed list validates the rest of an element it does not write; later passes only skip it.
    func pass(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter, validate: Bool) throws(GesWireError) {
        if validate {
            try rest(&source, index, &target, write: false)
        } else {
            try skipRest(&source, index)
        }
    }

    // Passes the fields of a keyed list's element after its key, which an earlier pass validated, without checking them again.
    func skipRest(_ source: inout GesSchemaReader, _ index: Int) throws(GesWireError) {
        let end = nodes[index + 1].next
        var child = nodes[index + 2].next
        while child < end {
            try skip(&source, child)
            child = nodes[child].next
        }
    }

    // Copies the fields of a keyed list's element after its key, which an earlier pass validated, as raw bits.
    func copyRest(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter) throws(GesWireError) {
        let start = source.bitPosition
        try skipRest(&source, index)
        let count = source.bitPosition - start
        source.seek(start)
        try copyBits(&source, count, &target)
    }

    // Copies bits that an earlier pass validated.
    func copyBits(_ source: inout GesSchemaReader, _ count: Int, _ target: inout GesSchemaWriter) throws(GesWireError) {
        var left = count
        while left > 0 {
            let width = min(left, 64)
            try target.putBits(source.getBits(width, -1), width)
            left -= width
        }
    }

    func skip(_ source: inout GesSchemaReader, _ index: Int) throws(GesWireError) {
        if nodes[index].optional, try source.getBits(1, index) == 0 { return }
        try skipValue(&source, index)
    }

    func skipValue(_ source: inout GesSchemaReader, _ index: Int) throws(GesWireError) {
        let node = nodes[index]
        switch node.kind {
        case .text:
            let length = node.fixed ? UInt64(node.maxCount) : try source.getBits(node.width, index)
            source.seek(source.bitPosition + Int(length) * 8)
        case .list:
            let count = node.fixed ? UInt64(node.maxCount) : try source.getBits(node.width, index)
            var item: UInt64 = 0
            while item < count {
                try skip(&source, index + 1)
                item += 1
            }
        case .group:
            var child = index + 1
            while child < node.next {
                try skip(&source, child)
                child = nodes[child].next
            }
        case .union:
            let position = try source.getBits(node.width, index)
            try skipValue(&source, GesSchemaNumbers.alternative(nodes, index, Int(position)))
        default:
            source.seek(source.bitPosition + node.width)
        }
    }

    static func equal(_ first: inout GesSchemaReader, _ firstStart: Int, _ firstEnd: Int, _ second: inout GesSchemaReader, _ secondStart: Int, _ secondEnd: Int) throws(GesWireError) -> Bool {
        if firstEnd - firstStart != secondEnd - secondStart { return false }
        var equal = true
        first.seek(firstStart)
        second.seek(secondStart)
        var left = firstEnd - firstStart
        while left > 0 && equal {
            let width = min(left, 64)
            equal = try first.getBits(width, -1) == second.getBits(width, -1)
            left -= width
        }
        first.seek(firstEnd)
        second.seek(secondEnd)
        return equal
    }
}

private struct GesSchemaUtf8Scanner {
    private var more = 0
    private var least: UInt32 = 0
    private var value: UInt32 = 0

    var isComplete: Bool { more == 0 }

    mutating func next(_ next: UInt8) -> Bool {
        if more > 0 {
            if next & 0xC0 != 0x80 { return false }
            value = (value << 6) | UInt32(next & 0x3F)
            more -= 1
            return more > 0 || (value >= least && value <= 0x10FFFF && !(0xD800...0xDFFF).contains(value))
        }
        if next < 0x80 { return true }
        if (0xC2...0xDF).contains(next) {
            (more, least, value) = (1, 0x80, UInt32(next & 0x1F))
        } else if (0xE0...0xEF).contains(next) {
            (more, least, value) = (2, 0x800, UInt32(next & 0x0F))
        } else if (0xF0...0xF4).contains(next) {
            (more, least, value) = (3, 0x10000, UInt32(next & 0x07))
        } else {
            return false
        }
        return true
    }
}

private struct GesSchemaDeltaEncoder {
    private enum Section { case removed, added, changed }

    private let full: GesSchemaFullCopy
    private let fieldCount: Int
    private let packed: Bool
    private var record: GesSchemaReader
    private var baseline: GesSchemaReader
    private var writer: GesSchemaWriter

    init(_ schema: GesBoundSchema, _ record: UnsafeRawBufferPointer, _ baseline: UnsafeRawBufferPointer, _ buffer: UnsafeMutableRawBufferPointer) {
        full = GesSchemaFullCopy(nodes: schema.nodes, infos: schema.infos)
        fieldCount = schema.deltaFieldCount
        packed = schema.schema.packedWidth > 0
        self.record = GesSchemaReader(schema, data: record)
        self.baseline = GesSchemaReader(schema, data: baseline)
        writer = GesSchemaWriter(schema, into: buffer)
    }

    mutating func run() throws(GesWireError) -> Int {
        var start = 0
        if full.nodes.first?.key == true {
            let value = try full.readKey(&record, 0, &writer, write: false)
            let held = try full.readKey(&baseline, 0, &writer, write: false)
            if try full.compareKeys(0, &record, value, &baseline, held) != 0 { throw GesWireError(GesWireError.keyMismatch, full.path(0)) }
            try full.writeKey(0, &record, value, &writer)
            start = full.nodes[0].next
        }
        if packed {
            try whole()
        } else {
            _ = try group(start, full.nodes.count, fieldCount)
        }
        _ = try record.finishBits()
        _ = try baseline.finishBits()
        return try writer.finishBits()
    }

    // A packed record changes as a whole, also as the root: a change bit, then its word when it differs.
    private mutating func whole() throws(GesWireError) {
        let recordStart = record.bitPosition
        var index = 0
        while index < full.nodes.count {
            try full.fullField(&record, index, &writer, write: false)
            index = full.nodes[index].next
        }
        let recordEnd = record.bitPosition
        let baselineStart = baseline.bitPosition
        index = 0
        while index < full.nodes.count {
            try full.fullField(&baseline, index, &writer, write: false)
            index = full.nodes[index].next
        }
        if try GesSchemaFullCopy.equal(&record, recordStart, recordEnd, &baseline, baselineStart, baseline.bitPosition) {
            try writer.putBits(0, 1)
            return
        }
        try writer.putBits(1, 1)
        record.seek(recordStart)
        index = 0
        while index < full.nodes.count {
            try full.fullField(&record, index, &writer, write: true)
            index = full.nodes[index].next
        }
    }

    // The change bits come first and are set as the fields turn out to differ.
    private mutating func group(_ start: Int, _ end: Int, _ count: Int) throws(GesWireError) -> Bool {
        let first = writer.bitPosition
        var left = count
        while left > 0 {
            try writer.putBits(0, min(left, 64))
            left -= 64
        }
        var changed = false
        var ordinal = 0
        var index = start
        while index < end {
            if try field(index) {
                writer.setBit(first + ordinal)
                changed = true
            }
            ordinal += 1
            index = full.nodes[index].next
        }
        return changed
    }

    // Writes the payload of a changed field and nothing for an unchanged one.
    private mutating func field(_ index: Int) throws(GesWireError) -> Bool {
        if !full.nodes[index].optional { return try payload(index) }
        let present = try record.getBits(1, index) == 1
        let held = try baseline.getBits(1, index) == 1
        if !present && !held { return false }
        if present != held {
            try writer.putBits(present ? 1 : 0, 1)
            if present {
                try full.fullValue(&record, index, &writer, write: true)
            } else {
                try full.fullValue(&baseline, index, &writer, write: false)
            }
            return true
        }
        let entry = writer.bitPosition
        try writer.putBits(1, 1)
        if try payload(index) { return true }
        writer.rewind(entry)
        return false
    }

    private mutating func payload(_ index: Int) throws(GesWireError) -> Bool {
        let node = full.nodes[index]
        switch node.kind {
        case .nothing:
            return false
        case .boolean:
            return try record.getBits(1, index) != baseline.getBits(1, index)
        case .list where node.keyedElements:
            return try keyedList(index)
        case .text, .list:
            return try whole(index)
        case .group where node.packed:
            return try whole(index)
        case .group:
            let start = writer.bitPosition
            if try group(index + 1, node.next, node.childCount) { return true }
            writer.rewind(start)
            return false
        case .union:
            return try union(index)
        default:
            return try number(index)
        }
    }

    private mutating func number(_ index: Int) throws(GesWireError) -> Bool {
        let node = full.nodes[index]
        let value = try full.wire(&record, index)
        let held = try full.wire(&baseline, index)
        if value == held { return false }
        if node.deltaRange == 0 {
            try writer.putBits(value, node.width)
            return true
        }
        let difference = GesSchemaDelta.difference(node, value, held)
        if difference.magnitude > node.deltaRange {
            try writer.putBits(1, 1)
            try writer.putBits(value, node.width)
            return true
        }
        try writer.putBits(0, 1)
        try writer.putBits(difference.negative ? node.deltaRange - difference.magnitude : node.deltaRange + difference.magnitude, node.deltaWidth)
        return true
    }

    // A Text or List is compared and replaced as a whole.
    private mutating func whole(_ index: Int) throws(GesWireError) -> Bool {
        let recordStart = record.bitPosition
        try full.fullValue(&record, index, &writer, write: false)
        let recordEnd = record.bitPosition
        let baselineStart = baseline.bitPosition
        try full.fullValue(&baseline, index, &writer, write: false)
        if try GesSchemaFullCopy.equal(&record, recordStart, recordEnd, &baseline, baselineStart, baseline.bitPosition) { return false }
        record.seek(recordStart)
        try full.fullValue(&record, index, &writer, write: true)
        return true
    }

    // Unchanged, whole when one side's keys do not ascend strictly, and otherwise by element. The first pass validates both
    // lists, finds whether they ascend and already writes the removed section, which is dropped again when the list is
    // unchanged or goes whole.
    private mutating func keyedList(_ index: Int) throws(GesWireError) -> Bool {
        let entry = writer.bitPosition
        let recordStart = record.bitPosition
        let baselineStart = baseline.bitPosition
        try writer.putBits(0, 1)
        let ascending = try section(index, recordStart, baselineStart, .removed)
        let recordEnd = record.bitPosition
        let baselineEnd = baseline.bitPosition
        if try GesSchemaFullCopy.equal(&record, recordStart, recordEnd, &baseline, baselineStart, baselineEnd) {
            writer.rewind(entry)
            return false
        }
        if !ascending {
            writer.rewind(entry)
            try writer.putBits(1, 1)
            record.seek(recordStart)
            try full.fullValue(&record, index, &writer, write: true)
            return true
        }
        _ = try section(index, recordStart, baselineStart, .added)
        _ = try section(index, recordStart, baselineStart, .changed)
        record.seek(recordEnd)
        baseline.seek(baselineEnd)
        return true
    }

    // One merge pass over both lists writes one section; its count is set afterwards, since only the nested deltas tell
    // whether a kept element changed. Returns whether the keys of both lists ascend strictly; the merge still ends when
    // they do not, and the result is then discarded.
    private mutating func section(_ index: Int, _ recordStart: Int, _ baselineStart: Int, _ section: Section) throws(GesWireError) -> Bool {
        let node = full.nodes[index]
        let key = index + 2
        record.seek(recordStart)
        baseline.seek(baselineStart)
        var recordLeft = try record.getBits(node.width, index)
        if recordLeft > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, full.path(index)) }
        let baselineCount = try baseline.getBits(node.width, index)
        if baselineCount > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, full.path(index)) }
        let countBit = writer.bitPosition
        try writer.putBits(0, node.width)
        var count: UInt64 = 0
        var position: UInt64 = 0
        var ascending = true
        let none = GesSchemaKeyMark(order: 0, bytes: 0, count: 0)
        var recordKey = recordLeft > 0 ? try full.readKey(&record, key, &writer, write: false) : none
        var baselineKey = baselineCount > 0 ? try full.readKey(&baseline, key, &writer, write: false) : none
        while recordLeft > 0 || position < baselineCount {
            let holdsRecord = recordLeft > 0
            let holdsBaseline = position < baselineCount
            let order = holdsRecord && holdsBaseline ? try full.compareKeys(key, &record, recordKey, &baseline, baselineKey) : 0
            let useRecord = holdsRecord && (!holdsBaseline || order <= 0)
            let useBaseline = holdsBaseline && (!holdsRecord || order >= 0)
            if useRecord && useBaseline {
                if section == .changed {
                    let entry = writer.bitPosition
                    try writer.putBits(position, node.positionWidth)
                    if try group(full.nodes[key].next, full.nodes[index + 1].next, full.nodes[index + 1].childCount - 1) {
                        count += 1
                    } else {
                        writer.rewind(entry)
                    }
                } else {
                    try full.pass(&record, index, &writer, validate: section == .removed)
                    try full.pass(&baseline, index, &writer, validate: section == .removed)
                }
            } else if useRecord {
                if section == .added {
                    try full.writeKey(key, &record, recordKey, &writer)
                    try full.copyRest(&record, index, &writer)
                    count += 1
                } else {
                    try full.pass(&record, index, &writer, validate: section == .removed)
                }
            } else {
                if section == .removed {
                    try writer.putBits(position, node.positionWidth)
                    count += 1
                }
                try full.pass(&baseline, index, &writer, validate: section == .removed)
            }
            if useRecord {
                recordLeft -= 1
                if recordLeft > 0, !(try full.advance(&record, key, &recordKey, &writer)) { ascending = false }
            }
            if useBaseline {
                position += 1
                if position < baselineCount, !(try full.advance(&baseline, key, &baselineKey, &writer)) { ascending = false }
            }
        }
        var bit = 0
        while bit < node.width {
            if (count >> UInt64(bit)) & 1 != 0 { writer.setBit(countBit + bit) }
            bit += 1
        }
        return ascending
    }

    private mutating func union(_ index: Int) throws(GesWireError) -> Bool {
        let node = full.nodes[index]
        let position = try full.wire(&record, index)
        let held = try full.wire(&baseline, index)
        let alternative = GesSchemaNumbers.alternative(full.nodes, index, Int(position))
        if position != held {
            try writer.putBits(position, node.width)
            try full.fullValue(&record, alternative, &writer, write: true)
            try full.fullValue(&baseline, GesSchemaNumbers.alternative(full.nodes, index, Int(held)), &writer, write: false)
            return true
        }
        let entry = writer.bitPosition
        try writer.putBits(position, node.width)
        if try payload(alternative) { return true }
        writer.rewind(entry)
        return false
    }
}

private struct GesSchemaDeltaDecoder {
    private let full: GesSchemaFullCopy
    private let fieldCount: Int
    private let packed: Bool
    private var delta: GesSchemaReader
    private var baseline: GesSchemaReader
    private var writer: GesSchemaWriter

    init(_ schema: GesBoundSchema, _ delta: UnsafeRawBufferPointer, _ baseline: UnsafeRawBufferPointer, _ buffer: UnsafeMutableRawBufferPointer, _ byteLimit: Int) {
        full = GesSchemaFullCopy(nodes: schema.nodes, infos: schema.infos)
        fieldCount = schema.deltaFieldCount
        packed = schema.schema.packedWidth > 0
        self.delta = GesSchemaReader(schema, data: delta, byteLimit: byteLimit)
        self.baseline = GesSchemaReader(schema, data: baseline)
        writer = GesSchemaWriter(schema, into: buffer)
    }

    var bitPosition: Int { delta.bitPosition }

    mutating func run() throws(GesWireError) -> GesSchemaDeltaDecoded {
        var start = 0
        if full.nodes.first?.key == true {
            let value = try full.readKey(&delta, 0, &writer, write: false)
            let held = try full.readKey(&baseline, 0, &writer, write: false)
            if try full.compareKeys(0, &delta, value, &baseline, held) != 0 { throw GesWireError(GesWireError.invalidDelta, full.path(0)) }
            try full.writeKey(0, &delta, value, &writer)
            start = full.nodes[0].next
        }
        if packed {
            try whole()
        } else {
            _ = try group(start, full.nodes.count, fieldCount, -1)
        }
        let deltaBytes = try delta.finishBits()
        _ = try baseline.finishBits()
        return GesSchemaDeltaDecoded(byteCount: try writer.finishBits(), deltaByteCount: deltaBytes)
    }

    // A packed record's delta: its baseline when the change bit is clear, else its word, which must differ.
    private mutating func whole() throws(GesWireError) {
        var index = 0
        if try delta.getBits(1, -1) == 0 {
            while index < full.nodes.count {
                try full.fullField(&baseline, index, &writer, write: true)
                index = full.nodes[index].next
            }
            return
        }
        let deltaStart = delta.bitPosition
        while index < full.nodes.count {
            try full.fullField(&delta, index, &writer, write: true)
            index = full.nodes[index].next
        }
        let deltaEnd = delta.bitPosition
        let baselineStart = baseline.bitPosition
        index = 0
        while index < full.nodes.count {
            try full.fullField(&baseline, index, &writer, write: false)
            index = full.nodes[index].next
        }
        if try GesSchemaFullCopy.equal(&delta, deltaStart, deltaEnd, &baseline, baselineStart, baseline.bitPosition) { throw GesWireError(GesWireError.invalidDelta, "") }
    }

    private mutating func group(_ start: Int, _ end: Int, _ count: Int, _ owner: Int) throws(GesWireError) -> Bool {
        try delta.require(count, owner)
        var bit = delta.bitPosition
        delta.seek(bit + count)
        var changed = false
        var index = start
        while index < end {
            let payload = delta.bitPosition
            delta.seek(bit)
            let set = try delta.getBits(1, index) == 1
            delta.seek(payload)
            if set {
                try field(index)
                changed = true
            } else {
                try full.fullField(&baseline, index, &writer, write: true)
            }
            bit += 1
            index = full.nodes[index].next
        }
        return changed
    }

    private mutating func field(_ index: Int) throws(GesWireError) {
        if !full.nodes[index].optional {
            try payload(index)
            return
        }
        let present = try delta.getBits(1, index) == 1
        let held = try baseline.getBits(1, index) == 1
        if !present && !held { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
        try writer.putBits(present ? 1 : 0, 1)
        if present && held {
            try payload(index)
        } else if present {
            try full.fullValue(&delta, index, &writer, write: true)
        } else {
            try full.fullValue(&baseline, index, &writer, write: false)
        }
    }

    // The payload of a field whose change bit is set, which must be a change.
    private mutating func payload(_ index: Int) throws(GesWireError) {
        let node = full.nodes[index]
        switch node.kind {
        case .nothing:
            throw GesWireError(GesWireError.invalidDelta, full.path(index))
        case .boolean:
            try writer.putBits(try baseline.getBits(1, index) ^ 1, 1)
        case .list where node.keyedElements:
            if try delta.getBits(1, index) == 1 {
                try wholeKeyedList(index)
            } else {
                try elementKeyedList(index)
            }
        case .group where node.packed:
            // A packed record changes as a whole: its word follows the change bit.
            try wholePayload(index)
        case .text, .list:
            try wholePayload(index)
        case .group:
            if !(try group(index + 1, node.next, node.childCount, index)) { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
        case .union:
            try union(index)
        default:
            try writer.putBits(try number(index), node.width)
        }
    }

    // A field that changes as a whole: its full value, which must differ from the baseline's.
    private mutating func wholePayload(_ index: Int) throws(GesWireError) {
        let deltaStart = delta.bitPosition
        try full.fullValue(&delta, index, &writer, write: true)
        let deltaEnd = delta.bitPosition
        let baselineStart = baseline.bitPosition
        try full.fullValue(&baseline, index, &writer, write: false)
        if try GesSchemaFullCopy.equal(&delta, deltaStart, deltaEnd, &baseline, baselineStart, baseline.bitPosition) { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
    }

    private mutating func wholeKeyedList(_ index: Int) throws(GesWireError) {
        let deltaStart = delta.bitPosition
        let deltaAscending = try full.ascending(&delta, index, &writer, write: true)
        let deltaEnd = delta.bitPosition
        let baselineStart = baseline.bitPosition
        let baselineAscending = try full.ascending(&baseline, index, &writer, write: false)
        if deltaAscending && baselineAscending { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
        if try GesSchemaFullCopy.equal(&delta, deltaStart, deltaEnd, &baseline, baselineStart, baseline.bitPosition) { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
    }

    private mutating func sectionCount(_ index: Int) throws(GesWireError) -> UInt64 {
        let node = full.nodes[index]
        let count = try delta.getBits(node.width, index)
        if count > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, full.path(index)) }
        return count
    }

    // The removed positions ascending inside the baseline.
    private mutating func positions(_ index: Int, _ count: UInt64, _ baselineCount: UInt64) throws(GesWireError) {
        var previous: UInt64 = 0
        var item: UInt64 = 0
        while item < count {
            let position = try delta.getBits(full.nodes[index].positionWidth, index)
            if position >= baselineCount || (item > 0 && position <= previous) { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
            previous = position
            item += 1
        }
    }

    // Checks run in wire order; one that needs the baseline belongs to the item that triggers it. The baseline's order
    // belongs to the form bit, so it is checked first, and an added key that the baseline holds to that added element.
    // The sections are then read side by side through their own cursors. Later walks of the baseline skip what the first one
    // validated, and only copy what stays.
    private mutating func elementKeyedList(_ index: Int) throws(GesWireError) {
        let node = full.nodes[index]
        let key = index + 2
        let invalid = GesWireError(GesWireError.invalidDelta, full.path(index))
        let baselineStart = baseline.bitPosition
        if !(try full.ascending(&baseline, index, &writer, write: false)) { throw invalid }
        baseline.seek(baselineStart)
        let baselineCount = try baseline.getBits(node.width, index)
        let elementsStart = baseline.bitPosition

        var removedLeft = try sectionCount(index)
        var removedCursor = delta.bitPosition
        try positions(index, removedLeft, baselineCount)
        var addedLeft = try sectionCount(index)
        var addedCursor = delta.bitPosition
        let none = GesSchemaKeyMark(order: 0, bytes: 0, count: 0)
        var previous = none
        var heldLeft = baselineCount
        var heldKey = none
        var holds = false
        var item: UInt64 = 0
        while item < addedLeft {
            let added = try full.readKey(&delta, key, &writer, write: false)
            if item > 0, try full.compareKeys(key, &delta, added, previous) <= 0 { throw invalid }
            previous = added
            while true {
                if !holds {
                    if heldLeft == 0 { break }
                    heldKey = try full.readKey(&baseline, key, &writer, write: false)
                    try full.skipRest(&baseline, index)
                    heldLeft -= 1
                    holds = true
                }
                let order = try full.compareKeys(key, &baseline, heldKey, &delta, added)
                if order == 0 { throw invalid }
                if order > 0 { break }
                holds = false
            }
            try full.rest(&delta, index, &writer, write: false)
            item += 1
        }

        baseline.seek(elementsStart)

        var changedLeft = try sectionCount(index)
        var changedCursor = delta.bitPosition
        if removedLeft == 0 && addedLeft == 0 && changedLeft == 0 { throw invalid }
        let resultCount = baselineCount - removedLeft + addedLeft
        if resultCount > UInt64(node.maxCount) { throw invalid }
        try writer.putBits(resultCount, node.width)

        var nextRemoved = try nextPosition(index, &removedCursor, &removedLeft)
        var nextChanged = try nextPosition(index, &changedCursor, &changedLeft)
        var addedKey = addedLeft > 0 ? try self.addedKey(key, &addedCursor) : none
        var position: UInt64 = 0
        while position < baselineCount {
            let held = try full.readKey(&baseline, key, &writer, write: false)
            while addedLeft > 0, try full.compareKeys(key, &delta, addedKey, &baseline, held) < 0 { try writeAdded(index, &addedCursor, &addedLeft, &addedKey) }
            if position == nextRemoved {
                if position == nextChanged { throw invalid }
                try full.skipRest(&baseline, index)
                nextRemoved = try nextPosition(index, &removedCursor, &removedLeft)
            } else if position == nextChanged {
                try full.writeKey(key, &baseline, held, &writer)
                delta.seek(changedCursor)
                if !(try group(full.nodes[key].next, full.nodes[index + 1].next, full.nodes[index + 1].childCount - 1, index + 1)) {
                    throw GesWireError(GesWireError.invalidDelta, full.path(index + 1))
                }
                changedCursor = delta.bitPosition
                let before = nextChanged
                nextChanged = try nextPosition(index, &changedCursor, &changedLeft)
                if nextChanged <= before { throw invalid }
            } else {
                try full.writeKey(key, &baseline, held, &writer)
                try full.copyRest(&baseline, index, &writer)
            }
            position += 1
        }

        // A changed position beyond the baseline was never reached.
        if nextChanged != .max { throw invalid }
        while addedLeft > 0 { try writeAdded(index, &addedCursor, &addedLeft, &addedKey) }
        delta.seek(changedCursor)
    }

    // The next position of a section, or the largest number when it has ended.
    private mutating func nextPosition(_ index: Int, _ cursor: inout Int, _ left: inout UInt64) throws(GesWireError) -> UInt64 {
        if left == 0 { return .max }
        left -= 1
        delta.seek(cursor)
        let position = try delta.getBits(full.nodes[index].positionWidth, index)
        cursor = delta.bitPosition
        return position
    }

    private mutating func addedKey(_ key: Int, _ cursor: inout Int) throws(GesWireError) -> GesSchemaKeyMark {
        delta.seek(cursor)
        let mark = try full.readKey(&delta, key, &writer, write: false)
        cursor = delta.bitPosition
        return mark
    }

    private mutating func writeAdded(_ index: Int, _ cursor: inout Int, _ left: inout UInt64, _ key: inout GesSchemaKeyMark) throws(GesWireError) {
        try full.writeKey(index + 2, &delta, key, &writer)
        delta.seek(cursor)
        try full.copyRest(&delta, index, &writer)
        cursor = delta.bitPosition
        left -= 1
        if left > 0 { key = try addedKey(index + 2, &cursor) }
    }

    private mutating func number(_ index: Int) throws(GesWireError) -> UInt64 {
        let node = full.nodes[index]
        let held = try full.wire(&baseline, index)
        let fallback = node.deltaRange == 0 ? true : try delta.getBits(1, index) == 1
        if fallback {
            let value = try full.wire(&delta, index)
            if value == held || (node.deltaRange > 0 && GesSchemaDelta.difference(node, value, held).magnitude <= node.deltaRange) {
                throw GesWireError(GesWireError.invalidDelta, full.path(index))
            }
            return value
        }
        let range = try delta.getBits(node.deltaWidth, index)
        if range > node.deltaRange * 2 || range == node.deltaRange { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
        return range > node.deltaRange ? try forward(index, held, range - node.deltaRange) : try backward(index, held, node.deltaRange - range)
    }

    private func forward(_ index: Int, _ held: UInt64, _ difference: UInt64) throws(GesWireError) -> UInt64 {
        let node = full.nodes[index]
        if node.wrapping { return difference >= node.maxIndex + 1 - held ? held - (node.maxIndex + 1 - difference) : held + difference }
        if difference > node.maxIndex - held { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
        return held + difference
    }

    private func backward(_ index: Int, _ held: UInt64, _ difference: UInt64) throws(GesWireError) -> UInt64 {
        if difference <= held { return held - difference }
        let node = full.nodes[index]
        if !node.wrapping { throw GesWireError(GesWireError.invalidDelta, full.path(index)) }
        return node.maxIndex + 1 - (difference - held)
    }

    private mutating func union(_ index: Int) throws(GesWireError) {
        let node = full.nodes[index]
        let position = try full.wire(&delta, index)
        let held = try full.wire(&baseline, index)
        try writer.putBits(position, node.width)
        let alternative = GesSchemaNumbers.alternative(full.nodes, index, Int(position))
        if position == held {
            try payload(alternative)
            return
        }
        try full.fullValue(&delta, alternative, &writer, write: true)
        try full.fullValue(&baseline, GesSchemaNumbers.alternative(full.nodes, index, Int(held)), &writer, write: false)
    }
}
