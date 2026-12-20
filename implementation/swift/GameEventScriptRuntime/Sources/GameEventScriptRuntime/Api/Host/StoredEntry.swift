// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// One committed entry of a host's own storage (``GameEventScriptHost/storedState(_:)``,
/// ``GameEventScriptHost/storedEntries(_:root:)``): its handle and its state as a script reads it. Both are the host's own
/// values, shared without a copy.
public struct GesStoredEntry {
    /// The entry's handle, with the entry's revision as its version where the type is versioned by revision.
    public let handle: GesHandle

    /// The entry's state Record as a script reads it, the computed fields of its schema included.
    public let state: GesValue
}

/// The committed entries of one handle type of a host's own storage, or of the parts of one root, in key order
/// (``GameEventScriptHost/storedEntries(_:root:)``). They are read lazily from the host while iterating; an iteration that
/// goes on after the type's entries changed traps.
public struct GesStoredEntries: Sequence {
    private let store: GesInternalStore
    private let root: GesHandle?
    private let empty: Bool

    init(store: GesInternalStore, root: GesHandle?, empty: Bool) {
        self.store = store
        self.root = root
        self.empty = empty
    }

    /// Starts an iteration at the first entry.
    ///
    /// - Returns: The iterator.
    public func makeIterator() -> Iterator { Iterator(store: store, root: root, empty: empty) }

    /// The iterator of ``GesStoredEntries``. It traps when the type's entries changed since it started.
    public struct Iterator: IteratorProtocol {
        private let store: GesInternalStore
        private let root: GesHandle?
        private let stamp: Int
        private var slot: Int
        private var done: Bool

        init(store: GesInternalStore, root: GesHandle?, empty: Bool) {
            self.store = store
            self.root = root
            stamp = store.stamp
            slot = root.map { store.findId($0.id) } ?? 0
            done = empty
        }

        /// Reads the next entry.
        ///
        /// - Returns: The entry, or nil after the last one.
        public mutating func next() -> GesStoredEntry? {
            if done { return nil }
            precondition(store.stamp == stamp, "The storage of @\(store.type.name) changed during the enumeration.")
            if slot >= store.count || (root != nil && !store.hasId(slot, root!.id)) {
                done = true
                return nil
            }
            slot += 1
            return store.storedEntry(slot - 1)
        }
    }
}
