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
