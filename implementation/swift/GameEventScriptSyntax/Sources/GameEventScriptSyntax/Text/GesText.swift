// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Unicode-scalar operations used by the portable value and identifier models.
/// Swift's canonical-equivalence string comparison is deliberately not used.
@_spi(Syntax) public enum GesText {
    /// Compares the exact scalar sequence, without Unicode normalization.
    public static func scalarEqual(_ left: String, _ right: String) -> Bool {
        // UTF-8 encodes scalar sequences bijectively, so byte equality is scalar equality.
        let leftBytes = left.utf8
        let rightBytes = right.utf8
        if leftBytes.count != rightBytes.count { return false }
        if let contiguous = leftBytes.withContiguousStorageIfAvailable({ l in rightBytes.withContiguousStorageIfAvailable { r in firstDifference(l, r) == l.count } }), let equal = contiguous { return equal }
        return leftBytes.elementsEqual(rightBytes)
    }

    /// Whether two texts share their storage or are the same few bytes held in place, which makes them equal; false says nothing.
    @inlinable @inline(__always)
    public static func sameStorage(_ left: String, _ right: String) -> Bool {
        #if _pointerBitWidth(_64)
            return unsafeBitCast(left, to: (UInt64, UInt64).self) == unsafeBitCast(right, to: (UInt64, UInt64).self)
        #else
            return scalarEqual(left, right)
        #endif
    }

    /// Orders text lexicographically by Unicode scalar value.
    public static func scalarLess(_ left: String, _ right: String) -> Bool {
        scalarCompare(left, right) < 0
    }

    /// Compares text lexicographically by Unicode scalar value: negative, 0 or positive, 0 exactly for ``scalarEqual(_:_:)``.
    public static func scalarCompare(_ left: String, _ right: String) -> Int {
        // UTF-8 byte order preserves scalar value order, including for prefixes.
        let leftBytes = left.utf8
        let rightBytes = right.utf8
        if let contiguous = leftBytes.withContiguousStorageIfAvailable({ l in rightBytes.withContiguousStorageIfAvailable { r in compare(l, r) } }), let order = contiguous { return order }
        return Array(leftBytes).withUnsafeBufferPointer { l in Array(rightBytes).withUnsafeBufferPointer { r in compare(l, r) } }
    }

    /// Compares a text with the UTF-8 bytes of another, as ``scalarCompare(_:_:)`` does.
    public static func compare(_ left: String, _ right: UnsafeBufferPointer<UInt8>) -> Int {
        if let order = left.utf8.withContiguousStorageIfAvailable({ compare($0, right) }) { return order }
        return Array(left.utf8).withUnsafeBufferPointer { compare($0, right) }
    }

    /// Compares the UTF-8 bytes of two texts, as ``scalarCompare(_:_:)`` does.
    public static func compare(_ left: UnsafeBufferPointer<UInt8>, _ right: UnsafeBufferPointer<UInt8>) -> Int {
        let index = firstDifference(left, right)
        return index < left.count && index < right.count ? Int(left[index]) - Int(right[index]) : left.count - right.count
    }

    // The first position at which two texts differ, or the length of the shorter one. Compares eight bytes at a time.
    private static func firstDifference(_ left: UnsafeBufferPointer<UInt8>, _ right: UnsafeBufferPointer<UInt8>) -> Int {
        let count = min(left.count, right.count)
        var index = 0
        if count >= 8 {
            let l = UnsafeRawPointer(left.baseAddress!)
            let r = UnsafeRawPointer(right.baseAddress!)
            while index <= count - 8 {
                let difference = UInt64(littleEndian: l.loadUnaligned(fromByteOffset: index, as: UInt64.self) ^ r.loadUnaligned(fromByteOffset: index, as: UInt64.self))
                if difference != 0 { return index + difference.trailingZeroBitCount / 8 }
                index += 8
            }
        }
        if index <= count - 4 {
            let l = UnsafeRawPointer(left.baseAddress!).loadUnaligned(fromByteOffset: index, as: UInt32.self)
            let r = UnsafeRawPointer(right.baseAddress!).loadUnaligned(fromByteOffset: index, as: UInt32.self)
            let difference = UInt32(littleEndian: l ^ r)
            if difference != 0 { return index + difference.trailingZeroBitCount / 8 }
            index += 4
        }
        while index < count && left[index] == right[index] { index += 1 }
        return index
    }

    /// Hashes the exact scalar sequence as its UTF-8 bytes, the byte count first, so that the hash agrees with
    /// ``scalarEqual(_:_:)``; the hash is process-local, not transport data.
    public static func hashScalars(_ text: String, into hasher: inout Hasher) {
        let bytes = text.utf8
        hasher.combine(bytes.count)
        if bytes.withContiguousStorageIfAvailable({ hasher.combine(bytes: UnsafeRawBufferPointer($0)) }) != nil { return }
        // A bridged string without contiguous UTF-8 hashes a native copy, so that both forms feed the hasher the same bytes.
        var native = text
        native.makeContiguousUTF8()
        native.utf8.withContiguousStorageIfAvailable { hasher.combine(bytes: UnsafeRawBufferPointer($0)) }
    }

    /// Whether text starts with a prefix, comparing exact scalars.
    public static func scalarStarts(_ text: String, with prefix: String) -> Bool {
        let bytes = text.utf8
        let prefixBytes = prefix.utf8
        if bytes.count < prefixBytes.count { return false }
        if let contiguous = bytes.withContiguousStorageIfAvailable({ t in prefixBytes.withContiguousStorageIfAvailable { p in t.starts(with: p) } }), let starts = contiguous { return starts }
        return bytes.starts(with: prefixBytes)
    }

    /// Whether text is a lowercase-starting ASCII field, tag, or argument label.
    public static func isLowerName(_ text: String) -> Bool {
        var bytes = text.utf8.makeIterator()
        guard let first = bytes.next(), first >= 97, first <= 122 else { return false }
        while let byte = bytes.next() { if !(byte >= 65 && byte <= 90 || byte >= 97 && byte <= 122 || byte >= 48 && byte <= 57) { return false } }
        return true
    }

    /// Whether text is an ASCII type or message name: segments that each start uppercase, joined by single underscores.
    public static func isUpperName(_ text: String) -> Bool {
        var atSegmentStart = true
        for byte in text.utf8 {
            if atSegmentStart {
                if !(byte >= 65 && byte <= 90) { return false }
                atSegmentStart = false
            } else if byte == 95 {
                atSegmentStart = true
            } else if !(byte >= 65 && byte <= 90 || byte >= 97 && byte <= 122 || byte >= 48 && byte <= 57) {
                return false
            }
        }
        return !atSegmentStart
    }

    /// Quotes a GES text literal by doubling embedded double quotes.
    public static func quoted(_ text: String) -> String {
        var result = "\""
        for scalar in text.unicodeScalars {
            if scalar == "\"" { result.append("\"") }
            result.unicodeScalars.append(scalar)
        }
        result.append("\"")
        return result
    }
}
