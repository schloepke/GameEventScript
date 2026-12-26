// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// Native code that writes each commit of a host's own storage, for example to files, before the commit counts
/// (specs/HostRuntime.md#commit-writer). Register it with ``GesHostBuilder/withCommitWriter(_:keepsTexts:)``.
public protocol GesCommitWriter: AnyObject {
    /// Writes one transaction that changes entries of types the host keeps with ``GesHostBuilder/withHandleStorage(_:)``.
    /// The host calls it once per transaction on its serial path, after every check and before anything changes; when it
    /// returns, the host commits.
    ///
    /// - Parameter commit: The transaction; valid only during this invocation.
    /// - Throws: Any error, which rejects the whole transaction with `#sourceFailed`, or with `#documentLimit` when it is the
    ///   `document.limitExceeded` of a print the host could not load, and promises that nothing of the transaction was kept;
    ///   the host does not report the error. A writer that cannot tell whether it kept something throws a
    ///   `GesFatalRuntimeError`, after which the host must not be used any further.
    func write(_ commit: GesStorageCommit) throws
}

/// What kind of transaction a ``GesStorageCommit`` is.
public enum GesStorageCommitKind: Sendable {
    /// A transaction block of a script of the host.
    case block

    /// A change request the host decided as the owner.
    case changeRequest

    /// The compensation of a change request.
    case compensation

    /// A store load (``GameEventScriptHost/loadStores(_:types:)``).
    case load
}

/// One entry a ``GesStorageCommit`` creates, changes or removes.
public struct GesCommitChange {
    /// How the entry changes.
    public let kind: GesHandleChangeKind
    /// The entry's handle, without a version.
    public let handle: GesHandle
    /// The entry's new state: its normalized Record without computed fields and without absent optional fields; Nothing for
    /// a removal.
    public let state: GesValue
    /// The revision the change takes, also for a removal, where the type is `versioned by revision`; 0 for every other type.
    public let revision: Int64
}

/// One transaction of a host's own storage that a ``GesCommitWriter`` writes before it counts
/// (specs/HostRuntime.md#commit-writer). It is valid only during ``GesCommitWriter/write(_:)``: reading a property afterwards
/// stops the program, and ``printStores(_:format:)`` throws. The lists, handles and states it gave are values and may be kept.
public final class GesStorageCommit {
    private unowned let owner: GameEventScriptHost
    private var active = false
    private var currentKind = GesStorageCommitKind.block
    private var currentTransactionId: Int64 = 0
    private var currentAuthor = 0
    private var readTypes: [String]?
    private var readChanges: [GesCommitChange]?

    init(_ owner: GameEventScriptHost) { self.owner = owner }

    /// The host. Its ``GameEventScriptHost/storedState(_:)`` and ``GameEventScriptHost/storedEntries(_:)`` read the state
    /// before the transaction; it refuses to pump, reset, load or print stores during the call.
    public var host: GameEventScriptHost {
        requireActive()
        return owner
    }

    /// What kind of transaction it is.
    public var kind: GesStorageCommitKind {
        requireActive()
        return currentKind
    }

    /// The id the transaction takes, which `@Transaction` will show.
    public var transactionId: Int64 {
        requireActive()
        return currentTransactionId
    }

    /// The party whose change request the transaction applies or compensates; 0 for the host's own blocks and loads.
    public var author: Int {
        requireActive()
        return currentAuthor
    }

    /// The names of the types with changes, without `@`, in the order the transaction first changes them.
    public var types: [String] {
        requireActive()
        if let readTypes { return readTypes }
        let types = owner.storage.commitTypes()
        readTypes = types
        return types
    }

    /// The changes of all types in application order, in which they take their revisions and store listeners hear them; the
    /// entries removed with their root come last. They are built at the first access.
    public var changes: [GesCommitChange] {
        requireActive()
        if let readChanges { return readChanges }
        let changes = owner.storage.commitChanges()
        readChanges = changes
        return changes
    }

    /// Prints types of the host's own storage as they will be after the transaction: the text that
    /// ``GameEventScriptHost/printStores(_:format:)`` gives once it is committed. Each call prints the whole types,
    /// but formats only the entries changed since the last call with the same layout, whose text the host keeps unless
    /// ``GesHostBuilder/withCommitWriter(_:keepsTexts:)`` says otherwise; types printed alone and together have different
    /// layouts.
    ///
    /// - Parameters:
    ///   - types: The handle type names without `@`, in section order, unchanged types included; nil prints every type the
    ///     host's own storage keeps, as ``GameEventScriptHost/printStores(_:format:)`` does.
    ///   - format: The layout options.
    /// - Returns: The store document, or an empty text when no type is printed.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `types` names a type twice or a type the host's own storage does not
    ///   keep: an unknown type, a cache or one with a native source; ``GesApiError/invalidOperation(_:)`` when the call of the
    ///   writer has ended; ``GesDocumentError`` with `document.limitExceeded` when the host could not load the document back
    ///   because it exceeds the host's ``GameEventScriptHost/storeDocumentLimits`` or nests too deep, which leaving the writer
    ///   rejects the transaction with `#documentLimit`.
    public func printStores(_ types: [String]? = nil, format: GesDocumentFormat = .init()) throws -> String {
        if !active { throw GesApiError.invalidOperation("A storage commit is valid only while its commit writer is called.") }
        return try owner.printCommitStores(types, format: format)
    }

    /// Prints types of the host's own storage as they will be after the transaction as UTF-8 bytes, ready for a file: exactly the
    /// UTF-8 form of what ``printStores(_:format:)`` gives for the same arguments, without a byte order mark and without building
    /// that text. A repeated print formats only the changed entries, like ``printStores(_:format:)``, whose kept texts it shares.
    ///
    /// - Parameters:
    ///   - types: The handle type names without `@`, in section order, unchanged types included; nil prints every type the
    ///     host's own storage keeps, as ``GameEventScriptHost/printStores(_:format:)`` does.
    ///   - format: The layout options.
    /// - Returns: The bytes of the store document; none when no type is printed.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `types` names a type twice or a type the host's own storage does not
    ///   keep: an unknown type, a cache or one with a native source; ``GesApiError/invalidOperation(_:)`` when the call of the
    ///   writer has ended; ``GesDocumentError`` with `document.limitExceeded` when the host could not load the document back
    ///   because it exceeds the host's ``GameEventScriptHost/storeDocumentLimits``, which count characters and not bytes, or
    ///   nests too deep, which leaving the writer rejects the transaction with `#documentLimit`.
    public func printStoresUtf8(_ types: [String]? = nil, format: GesDocumentFormat = .init()) throws -> [UInt8] {
        if !active { throw GesApiError.invalidOperation("A storage commit is valid only while its commit writer is called.") }
        return try owner.printCommitStoresUtf8(types, format: format)
    }

    func begin(_ kind: GesStorageCommitKind, _ transactionId: Int64, _ author: Int) {
        currentKind = kind
        currentTransactionId = transactionId
        currentAuthor = author
        active = true
    }

    func end() {
        active = false
        readTypes = nil
        readChanges = nil
    }

    private func requireActive() {
        if !active { preconditionFailure("A storage commit is valid only while its commit writer is called.") }
    }
}
