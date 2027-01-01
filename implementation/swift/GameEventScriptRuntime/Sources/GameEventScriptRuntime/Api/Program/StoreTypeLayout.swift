// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The argument words of a StoreType binding (specs/BinaryFormat.md#required-payloads): the canonical hash, the state record and
/// the root by string index, flags and the id and part forms. Words 0-3 hold the hash, least significant first; 4 the
/// state record name; 5 the flags; 6 the root name or 0xFFFF; 7-14 the id minimum and maximum; 15-16 the id's maximum
/// length; 17-24 the part minimum and maximum; 25-26 the part's maximum length; 27-30 the bytes of one entry with full
/// lists. Integers are little-endian 16-bit words.
@_spi(Compiler) public struct GesStoreTypeLayout: Sendable {
    /// The number of argument words.
    public static let wordCount = 31
    /// The flag of a store with a root.
    public static let hasRoot: UInt16 = 0x1
    /// The flag of a store with a part.
    public static let hasPart: UInt16 = 0x2
    /// The flag of a Text id.
    public static let idText: UInt16 = 0x4
    /// The flag of a Text part.
    public static let partText: UInt16 = 0x8
    /// Every defined flag.
    public static let knownFlags: UInt16 = 0xF
    /// The root name word of a store without a root.
    public static let noRoot = UInt16.max

    /// The canonical hash of the declaration.
    public let hash: UInt64
    /// The string index of the state record name.
    public let stateName: UInt16
    /// The flags.
    public let flags: UInt16
    /// The string index of the root name, or `noRoot`.
    public let rootName: UInt16
    /// The smallest integer id.
    public let idMinimum: Int64
    /// The largest integer id.
    public let idMaximum: Int64
    /// The maximum length of a Text id.
    public let idMaxLength: UInt32
    /// The smallest integer part.
    public let partMinimum: Int64
    /// The largest integer part.
    public let partMaximum: Int64
    /// The maximum length of a Text part.
    public let partMaxLength: UInt32
    /// The logical bytes of one entry with a Text key at its maximum length and every List full.
    public let entryBytes: Int64

    /// Creates a layout from its fields.
    public init(hash: UInt64, stateName: UInt16, flags: UInt16, rootName: UInt16, idMinimum: Int64, idMaximum: Int64, idMaxLength: UInt32, partMinimum: Int64, partMaximum: Int64, partMaxLength: UInt32, entryBytes: Int64) {
        self.hash = hash
        self.stateName = stateName
        self.flags = flags
        self.rootName = rootName
        self.idMinimum = idMinimum
        self.idMaximum = idMaximum
        self.idMaxLength = idMaxLength
        self.partMinimum = partMinimum
        self.partMaximum = partMaximum
        self.partMaxLength = partMaxLength
        self.entryBytes = entryBytes
    }

    /// Whether the store has a root.
    public var rooted: Bool { flags & Self.hasRoot != 0 }

    /// Whether the store has a part.
    public var parted: Bool { flags & Self.hasPart != 0 }

    // The key of the type's id, or of its part.
    func key(part: Bool) -> GesHandleKey {
        part
            ? GesHandleType.internalKey(flags & Self.partText != 0, partMinimum, partMaximum, Int64(partMaxLength))
            : GesHandleType.internalKey(flags & Self.idText != 0, idMinimum, idMaximum, Int64(idMaxLength))
    }

    static func read(_ words: [UInt16]) -> GesStoreTypeLayout {
        GesStoreTypeLayout(
            hash: word64(words, 0),
            stateName: words[4],
            flags: words[5],
            rootName: words[6],
            idMinimum: Int64(bitPattern: word64(words, 7)),
            idMaximum: Int64(bitPattern: word64(words, 11)),
            idMaxLength: UInt32(words[15]) | UInt32(words[16]) << 16,
            partMinimum: Int64(bitPattern: word64(words, 17)),
            partMaximum: Int64(bitPattern: word64(words, 21)),
            partMaxLength: UInt32(words[25]) | UInt32(words[26]) << 16,
            entryBytes: Int64(bitPattern: word64(words, 27))
        )
    }

    /// The argument words.
    public func write() -> [UInt16] {
        var words = [UInt16](repeating: 0, count: Self.wordCount)
        Self.put(&words, 0, hash, 4)
        words[4] = stateName
        words[5] = flags
        words[6] = rootName
        Self.put(&words, 7, UInt64(bitPattern: idMinimum), 4)
        Self.put(&words, 11, UInt64(bitPattern: idMaximum), 4)
        Self.put(&words, 15, UInt64(idMaxLength), 2)
        Self.put(&words, 17, UInt64(bitPattern: partMinimum), 4)
        Self.put(&words, 21, UInt64(bitPattern: partMaximum), 4)
        Self.put(&words, 25, UInt64(partMaxLength), 2)
        Self.put(&words, 27, UInt64(bitPattern: entryBytes), 4)
        return words
    }

    private static func word64(_ words: [UInt16], _ start: Int) -> UInt64 {
        var value: UInt64 = 0
        for index in 0..<4 { value |= UInt64(words[start + index]) << (16 * index) }
        return value
    }

    private static func put(_ words: inout [UInt16], _ start: Int, _ value: UInt64, _ count: Int) {
        for index in 0..<count { words[start + index] = UInt16(truncatingIfNeeded: value >> (16 * index)) }
    }
}
