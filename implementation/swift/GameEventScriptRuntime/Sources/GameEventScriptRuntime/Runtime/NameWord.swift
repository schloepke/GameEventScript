// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A short name of ASCII letters and digits packed into one integer: 6 bits per character, codes 1 to 62 in ASCII order,
/// left aligned in 60 bits. Two packed names are equal, and ordered, exactly as their words are. A word is an internal
/// speedup in every port: it never reaches bytes, text, an order or a result, and native code never sees it.
enum GesNameWord {
    /// The word of a text without one: empty, too long or with another character.
    static let none: UInt64 = 0

    /// The most characters a packed name has.
    static let maxLength = 10

    private static let firstShift: UInt64 = 54
    private static let firstLowercaseCode: UInt64 = 37
    private static let hashFactor: UInt64 = 0x9E37_79B9_7F4A_7C15
    private static let hashMark: UInt64 = 1 << 63

    // The code of an ASCII letter or digit: digits 1 to 10, uppercase letters 11 to 36, lowercase letters 37 to 62; others 0.
    @inline(__always)
    private static func code(_ byte: UInt8) -> UInt64 {
        if byte &- 97 < 26 { return UInt64(byte &- 60) }
        if byte &- 48 < 10 { return UInt64(byte &- 47) }
        if byte &- 65 < 26 { return UInt64(byte &- 54) }
        return 0
    }

    /// Packs a name, or returns `none` for bytes that have no packed word.
    static func pack(_ bytes: UnsafeBufferPointer<UInt8>) -> UInt64 {
        guard bytes.count &- 1 < maxLength, bytes.count > 0 else { return none }
        var word: UInt64 = 0
        for byte in bytes {
            let code = code(byte)
            if code == 0 { return none }
            word = word &<< 6 | code
        }
        return word &<< UInt64(6 &* (maxLength &- bytes.count))
    }

    /// Packs a text, or returns `none` for one that has no packed word.
    static func pack(_ text: String) -> UInt64 {
        if let word = text.utf8.withContiguousStorageIfAvailable(pack) { return word }
        // Only a bridged text has no contiguous bytes.
        return Array(text.utf8).withUnsafeBufferPointer(pack)
    }

    /// The word of a tag name: the packed name up to `maxLength` characters, otherwise a hash with the top bit set, which
    /// only two different names can share; `none` when the bytes are no tag name.
    static func tag(_ bytes: UnsafeBufferPointer<UInt8>) -> UInt64 {
        if bytes.count <= maxLength {
            let word = pack(bytes)
            return word &>> firstShift >= firstLowercaseCode ? word : none
        }
        let first = pack(UnsafeBufferPointer(rebasing: bytes[..<maxLength]))
        if first &>> firstShift < firstLowercaseCode { return none }
        // The shifts keep the last ten characters, so names of up to 20 characters take part completely.
        var last = first
        for index in maxLength..<bytes.count {
            let code = code(bytes[index])
            if code == 0 { return none }
            last = last &<< 6 | code
        }
        return first &* hashFactor ^ last | hashMark
    }

    /// The word of a text that is a tag name, `none` for another one.
    static func tag(_ text: String) -> UInt64 {
        if let word = text.utf8.withContiguousStorageIfAvailable(tag) { return word }
        // Only a bridged text has no contiguous bytes.
        return Array(text.utf8).withUnsafeBufferPointer(tag)
    }

    /// Whether a word is a packed name, so that equal words mean equal texts and words order as the texts do.
    @inline(__always)
    static func isPacked(_ word: UInt64) -> Bool { Int64(bitPattern: word) > 0 }

    /// The number of characters of a packed name.
    @inline(__always)
    static func length(_ word: UInt64) -> Int { maxLength &- word.trailingZeroBitCount / 6 }

    // The characters of the first eight codes of a word whose first code stands at bit 54, the first one in the lowest byte.
    @inline(__always)
    private static func characters(_ word: UInt64) -> UInt64 {
        // Spreads 48 bits to eight bytes of 6 bits, then adds the distance of each code to its character in every byte at once.
        var codes = word &>> 12
        codes = (codes & 0xFFFF_FF00_0000) &<< 8 | codes & 0xFF_FFFF
        codes = (codes & 0x00FF_F000_00FF_F000) &<< 4 | codes & 0x0000_0FFF_0000_0FFF
        codes = (codes & 0x0FC0_0FC0_0FC0_0FC0) &<< 2 | codes & 0x003F_003F_003F_003F
        let every: UInt64 = 0x0101_0101_0101_0101
        let letters = (codes &+ every &* 117) &>> 7 & every
        let lowercase = (codes &+ every &* 91) &>> 7 & every
        return (codes &+ every &* 47 &+ letters &* 7 &+ lowercase &* 6).byteSwapped
    }

    /// Calls `body` with the characters of a packed name.
    @inline(__always)
    static func withBytes<Result>(_ word: UInt64, _ body: (UnsafeRawBufferPointer) -> Result) -> Result {
        let bytes = (characters(word).littleEndian, characters(word &<< 48).littleEndian)
        return withUnsafeBytes(of: bytes) { body(UnsafeRawBufferPointer(rebasing: $0[..<length(word)])) }
    }

    /// The text of a packed name; at most ten bytes, so it needs no storage of its own.
    static func text(_ word: UInt64) -> String { withBytes(word) { String(decoding: $0, as: UTF8.self) } }

    /// The tag literal of a packed name, with its leading `#`.
    static func literal(_ word: UInt64) -> String {
        let first = characters(word)
        let bytes = ((first &<< 8 | 35).littleEndian, (characters(word &<< 48) &<< 8 | first &>> 56).littleEndian)
        return withUnsafeBytes(of: bytes) { String(decoding: UnsafeRawBufferPointer(rebasing: $0[..<(length(word) &+ 1)]), as: UTF8.self) }
    }
}
