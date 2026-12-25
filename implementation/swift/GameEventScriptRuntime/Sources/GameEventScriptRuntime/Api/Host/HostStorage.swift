// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GameEventScriptHost {
    /// The storage limit: the logical bytes all internal stores of this host may hold together
    /// (specs/HostRuntime.md#storage). A transaction that would exceed it is rejected with `#storageLimit`.
    ///
    /// 0 or less means no limit. Lowering the limit below the current usage keeps the stored entries; only later
    /// transactions that grow the storage are rejected.
    public var storageLimit: Int64 {
        get { storage.limit }
        set { storage.limit = newValue }
    }

    /// How large a store document this host loads and prints (specs/HostRuntime.md#store-document-limits). A change applies from
    /// the next load or print on, also to the next print of a commit writer that makes it during its call. Set
    /// ``GesDocumentLimits/default`` before loading a text of a party you do not trust.
    public var storeDocumentLimits: GesDocumentLimits {
        get { storage.documentLimits }
        set { storage.documentLimits = newValue }
    }

    /// The logical bytes all internal stores of this host hold now.
    public var storageBytes: Int64 { storage.bytes }

    /// The number of writes a transaction dropped because their value could not be stored, such as an arithmetic result
    /// that is not a number; the transaction kept the field's previous value.
    public var droppedWrites: Int64 { storage.droppedWrites }

    /// The id of the latest transaction of this host, or 0 before the first one.
    public var lastTransactionId: Int64 { storage.log.lastId }

    /// Returns the logical bytes the internal store of one handle type holds now.
    ///
    /// - Parameter typeName: The handle type name without `@`.
    /// - Returns: The bytes of the store, or 0 when no loaded Program declares the type.
    public func storageBytes(of typeName: String) -> Int64 { storage.store(typeName)?.bytes ?? 0 }

    /// Returns the logical bytes of one entry of an internal handle type with full lists, as the declaring Program carries it
    /// (``GameEventScriptProgram/entryBytes(of:)``), so that an embedding can check against ``storageLimit`` before it starts
    /// that the entries it expects fit.
    ///
    /// - Parameter typeName: The handle type name without `@`.
    /// - Returns: The bytes of one entry, or 0 when no loaded Program declares an internal type of that name.
    public func entryBytes(of typeName: String) -> Int64 { storage.store(typeName)?.maxEntryBytes ?? 0 }

    /// Returns the resolver of a handle type whose source is this host's own storage
    /// (``GesHostBuilder/withHandleStorage(_:)``), for a network connection or another reader that serves its entries
    /// (specs/HostRuntime.md#reading-the-storage). It is authoritative, answers each entry with its committed state and
    /// revision, lists handles in key order and the parts of one root, and is the same object for the life of the host.
    ///
    /// The resolver is used from the host's serial path, like the host itself.
    ///
    /// - Parameter type: The handle type registered with ``GesHostBuilder/withHandleStorage(_:)``.
    /// - Returns: The resolver.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type's source in this host is not its own storage.
    public func storageResolver(_ type: GesHandleType) throws(GesApiError) -> any GesHandleResolver {
        try ownStore(type.name)
    }

    /// Reads one committed entry of this host's own storage without copying it (specs/HostRuntime.md#reading-the-storage). A
    /// running transaction block is not seen: its changes count once it commits.
    ///
    /// - Parameter handle: The entry's handle; a version, ref or projection it carries is ignored.
    /// - Returns: The entry, or nil when the storage holds none of that handle.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the handle's type has another source in this host than its own
    ///   storage.
    public func storedState(_ handle: GesHandle) throws(GesApiError) -> GesStoredEntry? {
        let store = try ownStore(handle.typeName)
        // An id of several values that is not spelled canonically names no entry.
        if !store.type.takesId(handle) { return nil }
        let key = handle.hasVersion || !handle.ref.isNothing || !handle.projection.isEmpty ? handle.withView(.nothing, "") : handle
        let slot = store.find(key)
        return slot < 0 ? nil : store.storedEntry(slot)
    }

    /// Returns the committed entries of a handle type of this host's own storage in key order, or the parts of one root,
    /// read lazily without copying them (specs/HostRuntime.md#reading-the-storage). The iteration ends before the type's next
    /// change: going on with it after a commit, store load or reset that changed the type's entries is a programming error
    /// that traps, so take an `Array` first to keep the entries across a change.
    ///
    /// - Parameters:
    ///   - type: The handle type registered with ``GesHostBuilder/withHandleStorage(_:)``.
    ///   - root: The root whose parts are read, or nil for every entry.
    /// - Returns: The entries.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type's source in this host is not its own storage.
    public func storedEntries(_ type: GesHandleType, root: GesHandle? = nil) throws(GesApiError) -> GesStoredEntries {
        let store = try ownStore(type.name)
        return GesStoredEntries(store: store, root: root.flatMap { store.type.takesId($0) ? $0 : nil }, empty: root.map { !store.type.takesId($0) } ?? false)
    }

    // The store of a type whose source is the host's own storage.
    private func ownStore(_ typeName: String) throws(GesApiError) -> GesInternalStore {
        guard let binding = handleResolvers[typeName], binding.kind == .storage, let store = binding.resolver as? GesInternalStore else {
            throw GesApiError.invalidArgument("The source of @\(typeName) in this host is not its own storage.")
        }
        return store
    }

    /// Takes a read-only snapshot of the internal stores of this host, one table per handle type in type-name order, for
    /// tools and consoles; `@Conflict` appears only while it holds parked conflicts.
    ///
    /// - Returns: The stores with their entries in key order; the snapshot does not change with later transactions.
    /// - Throws: ``GesApiError/invalidOperation(_:)`` when the host is executing a callback.
    public func snapshotStores() throws(GesApiError) -> [GesStoreSnapshot] {
        guard callbackDepth == 0, !pumping else { throw GesApiError.invalidOperation("A host cannot be inspected from its own callback.") }
        var stores: [GesStoreSnapshot] = []
        for store in storage.allStores {
            // A native source's entries are its own, not the host's storage.
            if store.source != nil { continue }
            // `@Conflict` always exists, but appears only while it holds parked conflicts.
            if store === storage.conflicts && store.count == 0 { continue }
            let fields = (0..<store.fieldCount).map { store.fieldName($0) }
            let handles = (0..<store.count).map { store.key($0) }
            let records = (0..<store.count).map { store.record($0) }
            stores.append(GesStoreSnapshot(typeName: store.type.name, fieldNames: fields, handles: handles, records: records, bytes: store.bytes))
        }
        stores.sort { GesText.scalarLess($0.typeName, $1.typeName) }
        return stores
    }
}

/// A read-only snapshot of one internal store of a host (``GameEventScriptHost/snapshotStores()``): its entries in key
/// order, each a handle and the Record of its fields.
public final class GesStoreSnapshot {
    private let handles: [GesHandle]
    private let records: [GesValue]

    init(typeName: String, fieldNames: [String], handles: [GesHandle], records: [GesValue], bytes: Int64) {
        self.typeName = typeName
        self.fieldNames = fieldNames
        self.handles = handles
        self.records = records
        self.bytes = bytes
    }

    /// The handle type name without `@`.
    public let typeName: String

    /// The logical bytes the store held when the snapshot was taken.
    public let bytes: Int64

    /// The field names in canonical field order, the columns of the table; empty before the first write.
    public let fieldNames: [String]

    /// The number of entries.
    public var count: Int { handles.count }

    /// Returns the handle of an entry.
    ///
    /// - Parameter index: The zero-based entry index in key order; it must lie within `0..<count`, otherwise the call traps.
    /// - Returns: The entry's handle.
    public func handle(at index: Int) -> GesHandle { handles[index] }

    /// Returns the Record of an entry's fields.
    ///
    /// - Parameter index: The zero-based entry index in key order; it must lie within `0..<count`, otherwise the call traps.
    /// - Returns: The entry's state Record.
    public func record(at index: Int) -> GesValue { records[index] }
}
