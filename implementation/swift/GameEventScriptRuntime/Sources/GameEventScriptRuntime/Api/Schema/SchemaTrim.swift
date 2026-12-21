// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Trims the Texts in the encoded messages a client sends to the server of a network with `trim text from client`
/// (specs/Network.md#trimmed-text). `GesChangeTrim` does the same for the operands of change requests, which are values.
@_spi(Network) public enum GesSchemaTrim {
    /// Writes the payload with its Texts trimmed into the reused buffer. Bytes after the record stay. The first pass copies
    /// nothing.
    /// - Parameters:
    ///   - schema: The schema of the payload.
    ///   - payload: The untrusted payload.
    ///   - buffer: The caller's buffer, which is replaced when it is too small.
    /// - Returns: The trimmed payload, valid until the buffer changes; nil when there is nothing to trim or the payload is no valid
    ///   encoding, which its reader then finds.
    public static func payload(_ schema: GesBoundSchema, _ payload: UnsafeRawBufferPointer, into buffer: inout UnsafeMutableRawBufferPointer) -> UnsafeRawBufferPointer? {
        var scanner = GesSchemaTrimScanner(payload)
        if !scanner.finds(schema) { return nil }
        if buffer.count < payload.count {
            buffer.deallocate()
            buffer = .allocate(byteCount: max(payload.count, 256), alignment: 8)
        }
        do throws(GesWireError) {
            var source = GesSchemaReader(schema, data: payload)
            var target = GesSchemaWriter(schema, into: buffer)
            try GesSchemaFullCopy(nodes: schema.nodes, infos: schema.infos).trimFields(&source, 0, schema.nodes.count, &target)
            if schema.kind == .messages {
                let index = try source.getBits(schema.memberWidth, -1)
                if index >= UInt64(schema.members.count) { return nil }
                try target.putBits(index, schema.memberWidth)
                let member = schema.members[Int(index)]
                // Errors name the nodes of the reader's schema.
                let position = source.bitPosition
                source = GesSchemaReader(member, data: payload)
                source.seek(position)
                try GesSchemaFullCopy(nodes: member.nodes, infos: member.infos).trimFields(&source, 0, member.nodes.count, &target)
            }
            let end = try source.finishBits()
            let length = try target.finishBits()
            let rest = payload.count - end
            if rest > 0 { (buffer.baseAddress! + length).copyMemory(from: payload.baseAddress! + end, byteCount: rest) }
            return UnsafeRawBufferPointer(rebasing: buffer[0..<length + rest])
        } catch {
            return nil
        }
    }

    // The UTF-8 bytes of the white space scalar that the first of up to three bytes, in Little Endian order, start; 0 for
    // another one. All white space lies below U+10000 and takes at most three bytes.
    fileprivate static func whitespaceBytes(_ bytes: UInt64) -> Int {
        let first = UInt32(bytes & 0xFF)
        if first < 0x80 { return first == 0x20 || (first >= 9 && first <= 13) ? 1 : 0 }
        let second = UInt32(bytes >> 8 & 0xFF)
        if second & 0xC0 != 0x80 { return 0 }
        if first & 0xE0 == 0xC0 { return isWhitespace((first & 0x1F) << 6 | second & 0x3F) ? 2 : 0 }
        let third = UInt32(bytes >> 16 & 0xFF)
        if first & 0xF0 != 0xE0 || third & 0xC0 != 0x80 { return 0 }
        let high = (first & 0x0F) << 12
        let middle = (second & 0x3F) << 6
        return isWhitespace(high | middle | third & 0x3F) ? 3 : 0
    }

    private static func isWhitespace(_ value: UInt32) -> Bool { Unicode.Scalar(value).map(GesTextSplit.whitespace) ?? false }
}

extension GesSchemaFullCopy {
    fileprivate func trimFields(_ source: inout GesSchemaReader, _ start: Int, _ end: Int, _ target: inout GesSchemaWriter) throws(GesWireError) {
        var index = start
        while index < end {
            try trimField(&source, index, &target)
            index = nodes[index].next
        }
    }

    private func trimField(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter) throws(GesWireError) {
        if nodes[index].optional {
            let present = try source.getBits(1, index)
            try target.putBits(present, 1)
            if present == 0 { return }
        }
        try trimValue(&source, index, &target)
    }

    // Copies a value with every check of its encoding, as a delta copies a full field.
    private func trimValue(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter) throws(GesWireError) {
        let node = nodes[index]
        switch node.kind {
        case .text where node.trimmed:
            try trimText(&source, index, &target)
        case .list:
            let count = node.fixed ? UInt64(node.maxCount) : try source.getBits(node.width, index)
            if count > UInt64(node.maxCount) { throw GesWireError(GesWireError.invalidCount, path(index)) }
            try target.putBits(count, node.width)
            var item: UInt64 = 0
            while item < count {
                try trimField(&source, index + 1, &target)
                item += 1
            }
        case .group:
            try trimFields(&source, index + 1, node.next, &target)
        case .union:
            let position = try wire(&source, index)
            try target.putBits(position, node.width)
            try trimValue(&source, GesSchemaNumbers.alternative(nodes, index, Int(position)), &target)
        default:
            try fullValue(&source, index, &target, write: true)
        }
    }

    private func trimText(_ source: inout GesSchemaReader, _ index: Int, _ target: inout GesSchemaWriter) throws(GesWireError) {
        let width = nodes[index].width
        var start = source.bitPosition + width
        try fullText(&source, index, &target, write: false)
        let end = source.bitPosition
        var last = end
        while start < last {
            source.seek(start)
            let bytes = GesSchemaTrim.whitespaceBytes(try source.getBits(min(last - start, 24), index))
            if bytes == 0 { break }
            start += bytes * 8
        }
        while start < last {
            let bytes = try trailing(&source, index, start, last)
            if bytes == 0 { break }
            last -= bytes * 8
        }
        try target.putBits(UInt64((last - start) / 8), width)
        source.seek(start)
        var left = last - start
        while left > 0 {
            let part = min(left, 64)
            try target.putBits(try source.getBits(part, index), part)
            left -= part
        }
        source.seek(end)
    }

    private func trailing(_ source: inout GesSchemaReader, _ index: Int, _ start: Int, _ end: Int) throws(GesWireError) -> Int {
        var bytes = 1
        while bytes <= 3 && end - start >= bytes * 8 {
            source.seek(end - bytes * 8)
            if GesSchemaTrim.whitespaceBytes(try source.getBits(bytes * 8, index)) == bytes { return bytes }
            bytes += 1
        }
        return 0
    }
}

// Looks for a Text to trim without copying and without errors: it passes a record of untrusted data until the first such Text,
// the end of the last field that can hold one, or an error of the counts, positions or the end of the data.
private struct GesSchemaTrimScanner {
    private var source: GesBitReader
    private var found = false

    init(_ payload: UnsafeRawBufferPointer) { source = GesBitReader(data: payload) }

    mutating func finds(_ schema: GesBoundSchema) -> Bool {
        let isSet = schema.kind == .messages
        let passed = schema.nodes.withUnsafeBufferPointer { fields($0, 0, isSet ? $0.count : schema.trimmedEnd) }
        if !passed || !isSet { return found }
        guard let index = take(schema.memberWidth), index < UInt64(schema.members.count) else { return false }
        let member = schema.members[Int(index)]
        _ = member.nodes.withUnsafeBufferPointer { fields($0, 0, member.trimmedEnd) }
        return found
    }

    private mutating func take(_ width: Int) -> UInt64? {
        if source.remainingBits < width { return nil }
        return try? source.read(width, path: "")
    }

    private mutating func skip(_ bits: Int) -> Bool {
        if source.remainingBits < bits { return false }
        source.seek(to: source.bitPosition + bits)
        return true
    }

    // Each returns false when the pass ends here, with a Text to trim or an error.
    private mutating func fields(_ nodes: UnsafeBufferPointer<GesSchemaNode>, _ start: Int, _ end: Int) -> Bool {
        var index = start
        while index < end {
            if !field(nodes, index) { return false }
            index = nodes[index].next
        }
        return true
    }

    private mutating func field(_ nodes: UnsafeBufferPointer<GesSchemaNode>, _ index: Int) -> Bool {
        if nodes[index].optional {
            guard let present = take(1) else { return false }
            if present == 0 { return true }
        }
        return value(nodes, index)
    }

    private mutating func value(_ nodes: UnsafeBufferPointer<GesSchemaNode>, _ index: Int) -> Bool {
        switch nodes[index].kind {
        case .text:
            return text(nodes, index)
        case .list:
            let most = UInt64(nodes[index].maxCount)
            guard let count = nodes[index].fixed ? most : take(nodes[index].width), count <= most else { return false }
            // The deepest level of a recursive List has no element at all.
            if count == 0 { return true }
            let element = index + 1
            if !nodes[element].optional && Self.isScalar(nodes[element].kind) { return skip(Int(count) * nodes[element].width) }
            var item: UInt64 = 0
            while item < count {
                if !field(nodes, element) { return false }
                item += 1
            }
            return true
        case .group:
            return fields(nodes, index + 1, nodes[index].next)
        case .union:
            guard let position = take(nodes[index].width), position <= nodes[index].maxIndex else { return false }
            var alternative = index + 1
            for _ in 0..<position { alternative = nodes[alternative].next }
            return value(nodes, alternative)
        default:
            return skip(nodes[index].width)
        }
    }

    private static func isScalar(_ kind: GesSchemaNodeKind) -> Bool {
        switch kind {
        case .text, .list, .group, .union: return false
        default: return true
        }
    }

    private mutating func text(_ nodes: UnsafeBufferPointer<GesSchemaNode>, _ index: Int) -> Bool {
        let most = UInt64(nodes[index].maxCount)
        guard let count = nodes[index].fixed ? most : take(nodes[index].width), count <= most else { return false }
        let bits = Int(count) * 8
        if source.remainingBits < bits { return false }
        if !nodes[index].trimmed || bits == 0 { return skip(bits) }
        let start = source.bitPosition
        guard let head = take(min(bits, 24)) else { return false }
        source.seek(to: start + bits - 8)
        guard let tail = take(8) else { return false }
        // An ASCII letter or mark at both ends, the usual case, needs no further look.
        let first = head & 0xFF
        if (first <= 0x20 || first >= 0x80) && GesSchemaTrim.whitespaceBytes(head) > 0 {
            found = true
        } else if tail <= 0x20 || tail >= 0x80 {
            found = endsInWhitespace(start, bits, tail)
        }
        return !found
    }

    private mutating func endsInWhitespace(_ start: Int, _ bits: Int, _ last: UInt64) -> Bool {
        if GesSchemaTrim.whitespaceBytes(last) == 1 { return true }
        let end = source.bitPosition
        defer { source.seek(to: end) }
        for bytes in 2...3 where bits >= bytes * 8 {
            source.seek(to: start + bits - bytes * 8)
            if let read = take(bytes * 8), GesSchemaTrim.whitespaceBytes(read) == bytes { return true }
        }
        return false
    }
}
