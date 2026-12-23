// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The registrations of one message name in dispatch order: those that take any arguments and those of each signature. Of
/// its few signatures the text decides, which a message made from a held signature shares. Contiguous arrays, because a plain
/// array of objects checks at every element whether it wraps an NSArray, which a message for many handlers pays for each.
final class GesNamedHandlers {
    let name: String
    let hash: UInt
    private(set) var names: ContiguousArray<GesSubscriptionEntry> = []
    // The first signature, which most names have alone, and the others.
    private var signatureId = ""
    private var first: ContiguousArray<GesSubscriptionEntry> = []
    private var others: ContiguousArray<(signatureId: String, entries: ContiguousArray<GesSubscriptionEntry>)> = []
    private var collected: GameEventScriptHost.GesWantEntry?

    init(name: String, hash: UInt) {
        self.name = name
        self.hash = hash
    }

    var isEmpty: Bool { names.isEmpty && first.isEmpty && others.isEmpty }

    /// The registrations of a signature, or without one those that take any arguments.
    func entries(_ signatureId: String?) -> ContiguousArray<GesSubscriptionEntry> {
        guard let signatureId else { return names }
        if Self.isEqual(self.signatureId, signatureId) { return first }
        for index in others.indices where Self.isEqual(others[index].signatureId, signatureId) { return others[index].entries }
        return []
    }

    func set(_ signatureId: String?, _ entries: ContiguousArray<GesSubscriptionEntry>) {
        // Dropped at once, so a removed registration is not kept for its tag filters.
        collected = nil
        guard let signatureId else {
            names = entries
            return
        }
        if let index = others.firstIndex(where: { Self.isEqual($0.signatureId, signatureId) }) {
            if entries.isEmpty { others.remove(at: index) } else { others[index].entries = entries }
        } else if first.isEmpty || Self.isEqual(self.signatureId, signatureId) {
            self.signatureId = signatureId
            first = entries
        } else if !entries.isEmpty {
            others.append((signatureId, entries))
        }
    }

    @inline(__always)
    private static func isEqual(_ left: String, _ right: String) -> Bool { GesText.sameStorage(left, right) || GesText.scalarEqual(left, right) }

    /// The tag filters of all registrations, collected when wants first asks after a change.
    var wants: GameEventScriptHost.GesWantEntry {
        if let collected { return collected }
        let wants = GameEventScriptHost.GesWantEntry()
        for entry in names { wants.add(entry) }
        for entry in first { wants.add(entry) }
        for (_, entries) in others { for entry in entries { wants.add(entry) } }
        collected = wants
        return wants
    }
}

/// The registrations of a host by message name: an open hash table over the bytes of the names. A Dictionary would hash
/// every name with SipHash, which costs a short name more than the rest of the lookup; here only names a host registers fill
/// the table, so nobody who sends messages can make its lookups longer. The text always confirms.
struct GesHandlerTable {
    // A power of two of places, at most half of them taken.
    private var places = ContiguousArray<GesNamedHandlers?>(repeating: nil, count: 16)
    private var count = 0

    func find(_ name: String) -> GesNamedHandlers? { find(name, Self.hash(name)) }

    private func find(_ name: String, _ hash: UInt) -> GesNamedHandlers? {
        let mask = UInt(places.count &- 1)
        var index = hash & mask
        while let handlers = places[Int(index)] {
            if handlers.hash == hash && (GesText.sameStorage(handlers.name, name) || GesText.scalarEqual(handlers.name, name)) { return handlers }
            index = (index &+ 1) & mask
        }
        return nil
    }

    mutating func findOrAdd(_ name: String) -> GesNamedHandlers {
        let hash = Self.hash(name)
        if let handlers = find(name, hash) { return handlers }
        if (count + 1) * 2 > places.count { rebuild() }
        let handlers = GesNamedHandlers(name: name, hash: hash)
        insert(handlers)
        return handlers
    }

    private mutating func insert(_ handlers: GesNamedHandlers) {
        let mask = UInt(places.count - 1)
        var index = handlers.hash & mask
        while places[Int(index)] != nil { index = (index + 1) & mask }
        places[Int(index)] = handlers
        count += 1
    }

    // Leaves out the names whose registrations were all removed; four times the places when the others need more room.
    private mutating func rebuild() {
        let old = places
        var used = 0
        for case let handlers? in old where !handlers.isEmpty { used += 1 }
        places = .init(repeating: nil, count: used * 4 >= old.count ? old.count * 4 : old.count)
        count = 0
        for case let handlers? in old where !handlers.isEmpty { insert(handlers) }
    }

    private static func hash(_ name: String) -> UInt {
        if let hash = name.utf8.withContiguousStorageIfAvailable({ hash(UnsafeRawBufferPointer($0)) }) { return hash }
        // Only a bridged text has no contiguous bytes.
        return Array(name.utf8).withUnsafeBytes(hash)
    }

    private static func hash(_ bytes: UnsafeRawBufferPointer) -> UInt {
        let factor: UInt64 = 0x9E37_79B9_7F4A_7C15
        var hash = UInt64(truncatingIfNeeded: bytes.count)
        var index = 0
        while index &+ 8 <= bytes.count {
            hash = (hash ^ bytes.loadUnaligned(fromByteOffset: index, as: UInt64.self)) &* factor
            hash ^= hash &>> 32
            index &+= 8
        }
        var rest: UInt64 = 0
        while index < bytes.count {
            rest = rest &<< 8 | UInt64(bytes[index])
            index &+= 1
        }
        hash = (hash ^ rest) &* factor
        return UInt(truncatingIfNeeded: hash ^ hash &>> 32)
    }
}
