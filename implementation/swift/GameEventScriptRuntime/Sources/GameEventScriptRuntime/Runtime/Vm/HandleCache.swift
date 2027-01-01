// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The states a host holds across handler invocations (specs/HostRuntime.md#state-cache): per type, identity, projection and
// party the last answered state with a version and the version its answer carried, which the first read of a later
// invocation passes to the resolver as the held version. Only types with versions are held, never the host's own stores.
// The least recently used entries go beyond the limit; an entry the running or paused invocation read stays until it ends.
final class GesHandleCache {
    static let defaultLimit = 1024

    // One held state. The entries of one object form a chain from the one the index holds.
    final class Entry {
        let handle: GesHandle
        let party: Int
        @exclusivity(unchecked) var state: GesHandleState
        // The version the answer carried, which the resolver compares a later call's held version with: for a type
        // versioned by hash(#ges) the hash of the schema it answered.
        @exclusivity(unchecked) var answerVersion = GesValue.nothing
        @exclusivity(unchecked) var next: Entry?
        // The neighbours in use order; unlinking clears both, so no cycle outlives an entry.
        @exclusivity(unchecked) var newer: Entry?
        @exclusivity(unchecked) var older: Entry?
        @exclusivity(unchecked) var pin: Int64 = 0
        @exclusivity(unchecked) private var fullAliasHandle: GesHandle?
        @exclusivity(unchecked) private var fullVersionAliasHandle: GesHandle?

        init(_ handle: GesHandle, _ party: Int, _ state: GesHandleState) {
            self.handle = handle
            self.party = party
            self.state = state
        }

        var projection: String { handle.projection }

        // The handles of the full view without and with the version, kept so a later invocation caches them without allocating.
        var fullAlias: GesHandle {
            if let alias = fullAliasHandle { return alias }
            let alias = handle.withView(.nothing, "")
            fullAliasHandle = alias
            return alias
        }

        func fullAlias(_ version: GesValue) -> GesHandle {
            if let alias = fullVersionAliasHandle, GesHandleStates.versionEquals(alias.version, version) { return alias }
            let alias = handle.withView(version, "")
            fullVersionAliasHandle = alias
            return alias
        }
    }

    @exclusivity(unchecked) private var objects: [GesHandle: Entry] = [:]
    @exclusivity(unchecked) private var newest: Entry?
    @exclusivity(unchecked) private var oldest: Entry?
    @exclusivity(unchecked) private var stamp: Int64 = 1
    @exclusivity(unchecked) private var pinning = false

    let limit: Int
    @exclusivity(unchecked) private(set) var count = 0
    @exclusivity(unchecked) private(set) var evictions: Int64 = 0

    init(limit: Int) { self.limit = limit }

    // Whether the cache holds states of the type: one with versions that is no internal store, while the limit allows any.
    static func takes(_ type: GesHandleType) -> Bool { type.version != .none && !type.isInternal }

    // The entry for the handle's object, view and the party; a handle with a version finds only an entry of that version.
    func find(_ binding: GesHandleBinding, _ handle: GesHandle, _ party: Int) -> Entry? {
        if count == 0 || !binding.isHeld { return nil }
        guard let entry = lookup(handle, party) else { return nil }
        if handle.hasVersion && !GesHandleStates.versionEquals(entry.state.version, handle.version) { return nil }
        return entry
    }

    // Keeps the checked answer to a read of the handle as the most recently used entry; an answer without a state or a
    // version drops the entry. `held` is the entry the read found, if any.
    @discardableResult func store(_ binding: GesHandleBinding, _ handle: GesHandle, _ party: Int, _ state: GesHandleState, _ held: Entry?) -> Entry? {
        if limit <= 0 || !binding.isHeld { return nil }
        let version = state.answerVersion
        let found = held ?? lookup(handle, party)
        if version.isNothing {
            if let found { remove(found) }
            return nil
        }

        let entry: Entry
        if let found {
            entry = found
            unlink(entry)
            entry.state = state
        } else {
            entry = Entry(handle.hasVersion ? handle.withView(.nothing, handle.projection) : handle, party, state)
            if let first = objects[handle] {
                entry.next = first.next
                first.next = entry
            } else {
                objects[entry.handle] = entry
            }
            count += 1
        }

        entry.answerVersion = version
        entry.pin = pinning ? stamp : 0
        entry.older = newest
        newest?.newer = entry
        newest = entry
        if oldest == nil { oldest = entry }
        if count > limit { trim() }
        return entry
    }

    // Keeps an entry whose state an unchanged answer kept as the most recently used one.
    func touch(_ entry: Entry) -> Entry {
        entry.pin = pinning ? stamp : 0
        if newest === entry { return entry }
        unlink(entry)
        entry.older = newest
        newest?.newer = entry
        newest = entry
        if oldest == nil { oldest = entry }
        return entry
    }

    private func lookup(_ handle: GesHandle, _ party: Int) -> Entry? {
        var entry = objects[handle]
        while let current = entry, current.party != party || !current.projection.utf8.elementsEqual(handle.projection.utf8) { entry = current.next }
        return entry
    }

    // A handler invocation starts: the entries it reads stay until it ends, beyond the limit if needed.
    func beginInvocation() { pinning = true }

    func endInvocation() {
        if !pinning { return }
        pinning = false
        stamp += 1
        if count > limit { trim() }
    }

    private func trim() {
        var entry = oldest
        while let current = entry, count > limit {
            entry = current.newer
            if !pinning || current.pin != stamp {
                remove(current)
                evictions += 1
            }
        }
    }

    // Drops every entry of the object, of any view and party.
    func forget(_ handle: GesHandle) {
        if count == 0 { return }
        guard let first = objects.removeValue(forKey: handle) else { return }
        var entry: Entry? = first
        while let current = entry {
            entry = current.next
            unlink(current)
            count -= 1
        }
    }

    // Drops every entry of the type.
    func forget(ofType typeName: String) {
        var entry = oldest
        while let current = entry {
            entry = current.newer
            if current.handle.typeName.utf8.elementsEqual(typeName.utf8) { remove(current) }
        }
    }

    func clear() {
        var entry = oldest
        while let current = entry {
            entry = current.newer
            current.newer = nil
            current.older = nil
        }
        objects.removeAll()
        newest = nil
        oldest = nil
        count = 0
    }

    private func remove(_ entry: Entry) {
        unlink(entry)
        count -= 1
        guard var first = objects[entry.handle] else { return }
        if first === entry {
            objects[entry.handle] = nil
            if let next = entry.next { objects[next.handle] = next }
            return
        }
        while let next = first.next, next !== entry { first = next }
        first.next = entry.next
    }

    private func unlink(_ entry: Entry) {
        if let newer = entry.newer { newer.older = entry.older } else if newest === entry { newest = entry.older }
        if let older = entry.older { older.newer = entry.newer } else if oldest === entry { oldest = entry.newer }
        entry.newer = nil
        entry.older = nil
    }
}
