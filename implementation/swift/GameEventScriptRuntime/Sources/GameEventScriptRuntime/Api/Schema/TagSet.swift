// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A tag enum of at most 64 cases whose sets fit one word, as `GesTagSet` holds them. Generated model code adopts it for
/// every closed Tag's enum, and for the `Member` enum of a message set, of at most 64 cases; a larger enum does not adopt
/// it, so the compiler rejects a `GesTagSet` of it.
public protocol GesTag: Hashable, CaseIterable, Sendable {
    /// The tag's place in declared order: from 0 to 63 and different for every tag.
    ///
    /// Generated enums meet this. A hand-written one whose ordinals repeat would mix its tags up, and a set rejects an
    /// ordinal above 63 when the tag is put into it.
    var ordinal: UInt8 { get }
}

/// A set of tags as one 64-bit word: bit `i` is set when the tag of ordinal `i` is a member.
///
/// It is a trivial value that never allocates, and a membership test costs a shift and a mask. Its bits follow the declared
/// order of the tags, so they change when the schema's tags are reordered; store or send `tags`, not the set's memory.
///
/// Putting a tag whose ordinal is above 63 into a set stops the program with a message; only a hand-written `GesTag` can
/// have one. No set contains such a tag, so testing for or removing it gives false and nil.
@frozen
public struct GesTagSet<Tag: GesTag>: SetAlgebra, Hashable, Sendable {
    @usableFromInline
    var bits: UInt64

    @inlinable
    init(bits: UInt64) { self.bits = bits }

    /// Creates an empty set.
    @inlinable
    public init() { self.init(bits: 0) }

    /// Creates a set of the tags of a sequence, such as a `Set<Tag>` or an array.
    @inlinable
    public init<Tags: Sequence>(_ tags: Tags) where Tags.Element == Tag {
        self.init(bits: 0)
        for tag in tags { bits |= Self.bit(tag) }
    }

    /// Creates a set of the tags of an array literal.
    @inlinable
    public init(arrayLiteral tags: Tag...) { self.init(tags) }

    /// The members as a standard set, which allocates.
    @inlinable
    public var tags: Set<Tag> {
        var tags = Set<Tag>(minimumCapacity: bits.nonzeroBitCount)
        for tag in Tag.allCases where contains(tag) { tags.insert(tag) }
        return tags
    }

    /// Whether the set has no member.
    @inlinable
    public var isEmpty: Bool { bits == 0 }

    /// Whether the tag is a member.
    @inlinable
    public func contains(_ tag: Tag) -> Bool { bits >> UInt64(tag.ordinal) & 1 != 0 }

    /// Adds a tag.
    /// - Returns: Whether the tag was no member before, and the tag.
    @inlinable
    @discardableResult
    public mutating func insert(_ tag: Tag) -> (inserted: Bool, memberAfterInsert: Tag) {
        let bit = Self.bit(tag)
        let inserted = bits & bit == 0
        bits |= bit
        return (inserted, tag)
    }

    /// Adds a tag.
    /// - Returns: The tag when it was a member before, else nil.
    @inlinable
    @discardableResult
    public mutating func update(with tag: Tag) -> Tag? { insert(tag).inserted ? nil : tag }

    /// Removes a tag.
    /// - Returns: The tag when it was a member, else nil.
    @inlinable
    @discardableResult
    public mutating func remove(_ tag: Tag) -> Tag? {
        guard contains(tag) else { return nil }
        bits &= ~Self.bit(tag)
        return tag
    }

    /// The tags that are members of this set, the other one or both.
    @inlinable
    public func union(_ other: Self) -> Self { Self(bits: bits | other.bits) }

    /// The tags that are members of both sets.
    @inlinable
    public func intersection(_ other: Self) -> Self { Self(bits: bits & other.bits) }

    /// The tags that are members of exactly one of both sets.
    @inlinable
    public func symmetricDifference(_ other: Self) -> Self { Self(bits: bits ^ other.bits) }

    /// Adds the members of another set.
    @inlinable
    public mutating func formUnion(_ other: Self) { bits |= other.bits }

    /// Keeps only the tags that are members of another set too.
    @inlinable
    public mutating func formIntersection(_ other: Self) { bits &= other.bits }

    /// Keeps the tags that are members of exactly one of both sets.
    @inlinable
    public mutating func formSymmetricDifference(_ other: Self) { bits ^= other.bits }

    @inlinable
    static func bit(_ tag: Tag) -> UInt64 {
        let ordinal = tag.ordinal
        precondition(ordinal < 64, "A GesTagSet holds tags of ordinals from 0 to 63.")
        return 1 &<< UInt64(ordinal)
    }
}
