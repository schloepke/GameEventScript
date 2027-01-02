// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// A named root of a store and the root-relative path of its root file (specs/Documents.md#reading-a-store).
public struct GesStoreRoot: Sendable, Hashable {
    /// The root's name, which the host's file source and every origin carry.
    public let name: String
    /// The path of the root file, relative to the root.
    public let path: String

    /// Creates a root.
    /// - Parameters:
    ///   - name: The root's name, which the host's file source and every origin carry.
    ///   - path: The path of the root file, relative to the root.
    public init(name: String, path: String) {
        self.name = name
        self.path = path
    }
}

/// The files of a store's roots. GES reads no files itself: it asks for the text of each file a store reaches.
public protocol GesStoreFiles {
    /// Returns the text of a file of a root.
    /// - Parameters:
    ///   - root: The root's name.
    ///   - path: The root-relative path, segments joined by `/`, without `.` or `..` segments.
    /// - Returns: The file's text, or nil when the root has no such file (`store.importMissing`).
    func read(root: String, path: String) -> String?
}

/// A root of a store read from versioned sources (specs/Documents.md#reading-from-handles): a root handle, whose id names
/// the source logically, and the path of the root file within it.
public struct GesStoreSourceRoot: Hashable, Sendable {
    /// The root handle, which carries no part, optionally with a version or a ref.
    public let handle: GesHandle
    /// The path of the root file, relative to the root.
    public let path: String

    /// Creates a root.
    /// - Parameters:
    ///   - handle: The root handle, which carries no part, optionally with a version or a ref.
    ///   - path: The path of the root file, relative to the root.
    public init(handle: GesHandle, path: String) {
        self.handle = handle
        self.path = path
    }
}

/// A file a ``GesStoreSource`` answers: its text, or missing, and optionally the version of its root it comes from.
public struct GesStoreFile: Hashable {
    /// The file's text, or nil when the root has no such file (`store.importMissing`).
    public let text: String?
    /// The version of the root the file comes from, or Nothing.
    public let version: GesValue

    /// Creates an answer.
    /// - Parameters:
    ///   - text: The file's text, or nil when the root has no such file.
    ///   - version: The version of the root the file comes from, an integer Number or 20 or 32 Bytes; Nothing for none.
    public init(text: String?, version: GesValue = .nothing) {
        self.text = text
        self.version = version
    }

    /// The answer of a file the root does not have, without a version.
    public static var missing: GesStoreFile { GesStoreFile(text: nil) }
}

/// The versioned sources of a store's roots, such as repositories at a commit. GES reads no files itself: it asks for the
/// file of each root handle and root-relative path a store reaches.
public protocol GesStoreSource {
    /// Returns a file of a root.
    /// - Parameters:
    ///   - root: The root handle: as given while the root has no known version, a ref included, afterwards with the
    ///     version of the root's first answer.
    ///   - path: The root-relative path, segments joined by `/`, without `.` or `..` segments, at most 256 UTF-8 bytes.
    /// - Returns: The file, or ``GesStoreFile/missing``; an unknown ref answers missing.
    /// - Throws: Any error of the source, which reading the store propagates unchanged.
    func read(root: GesHandle, path: String) throws -> GesStoreFile
}

/// One object of a store: its id, its handle, its checked state and where it is declared.
public struct GesStoreEntry {
    /// The entry's id: its module name, a `.` and its key, or only its key at the root.
    public let id: String
    /// The entry's handle, which carries the content hash of `value` for a type `versioned by hash(#ges)`.
    public let handle: GesHandle
    /// The state: a Record of the state type with the schema's defaults applied, as a resolver's state.
    public let value: GesValue
    /// The position of the entry's key: `moduleName` is the root, `sourceName` the root-relative path of the file, with
    /// line and column.
    public let origin: GesSourceLocation
    /// The entry hash of the encoded view state of a network cache entry, which the next sync compares; a zero hash elsewhere.
    @_spi(Network) public let entryHash: GesHash32
    /// The native version of a network cache entry; Nothing elsewhere.
    @_spi(Network) public let native: GesValue
    /// The encoding of a network cache entry, which deltas start from; nil elsewhere.
    @_spi(Network) public let encoded: [UInt8]?

    init(id: String, handle: GesHandle, value: GesValue, origin: GesSourceLocation) {
        self.id = id
        self.handle = handle
        self.value = value
        self.origin = origin
        entryHash = Self.zeroHash
        native = .nothing
        encoded = nil
    }

    /// Creates an entry of a network cache (specs/Network.md#stores).
    /// - Parameters:
    ///   - id: The entry's id.
    ///   - handle: The entry's handle with its answer version.
    ///   - value: The view state.
    ///   - origin: The origin.
    ///   - entryHash: The entry hash of the encoded view state (specs/Schemas.md#entry-deltas).
    ///   - native: The native version, or Nothing.
    ///   - encoded: The encoding of the view state.
    @_spi(Network)
    public init(id: String, handle: GesHandle, value: GesValue, origin: GesSourceLocation, entryHash: GesHash32, native: GesValue, encoded: [UInt8]) {
        self.id = id
        self.handle = handle
        self.value = value
        self.origin = origin
        self.entryHash = entryHash
        self.native = native
        self.encoded = encoded
    }

    private static let zeroHash = GesHash32(bytes: [UInt8](repeating: 0, count: GesHash32.length))!
}

/// One error of reading a store (specs/Documents.md#reading-a-store).
public struct GesStoreDiagnostic: Sendable, CustomStringConvertible {
    /// The stable code, a `store.*` or `document.*` code.
    public let code: String
    /// A message for people, which is not part of the contract.
    public let message: String
    /// The position: `moduleName` is the root, `sourceName` the root-relative path, and line and column, which a missing
    /// root file has none of.
    public let location: GesSourceLocation
    /// The field path of a schema error, such as `weapons[].range`; otherwise empty.
    public let fieldPath: String
    /// The second position of an error, the first key of a `store.duplicateId` or the key of the entry that a name does not
    /// fit (specs/Schemas.md#names-in-another-entry) or that fails the rule of a restricted handle
    /// (specs/Schemas.md#restricted-handles); otherwise nil.
    public let other: GesSourceLocation?
    /// The suggested id of a `store.unknownReference`, or nil when no id is close or the error stands behind the first 100 unknown
    /// references of the read (specs/Documents.md#references).
    public let suggestion: String?

    /// The position, the code and the message.
    public var description: String { "\(Self.text(location)): \(code): \(message)" }

    // A location as text: `root@path`, then the line and column when known.
    static func text(_ location: GesSourceLocation) -> String {
        let name = location.moduleName.allSatisfy(\.isWhitespace) ? location.sourceName : "\(location.moduleName)@\(location.sourceName)"
        guard let line = location.line else { return name }
        guard let column = location.column else { return "\(name) (line \(line))" }
        return "\(name) (line \(line), col \(column))"
    }
}

/// A store could not be read; `diagnostics` holds every error found.
public struct GesStoreError: Error, CustomStringConvertible {
    /// The code of a file the host does not have.
    public static let importMissing = "store.importMissing"
    /// The code of an import path that steps above its root.
    public static let importOutsideRoot = "store.importOutsideRoot"
    /// The code of an import of a file on its own import chain.
    public static let importCycle = "store.importCycle"
    /// The code of an imported file of the wrong kind.
    public static let importKind = "store.importKind"
    /// The code of an imported file of another handle or state type.
    public static let importType = "store.importType"
    /// The code of a key that does not fit the type's id form: a Text id longer than its `max`, an integer id that is no
    /// integer or outside its range, or a part that is missing or not allowed.
    public static let invalidId = "store.invalidId"
    /// The code of a repeated id.
    public static let duplicateId = "store.duplicateId"
    /// The code of a reference or handle that names no entry of a known store.
    public static let unknownReference = "store.unknownReference"
    /// The code of a one-segment reference that names both a module entry and a root entry.
    public static let ambiguousReference = "store.ambiguousReference"
    /// The code of a pin to a type without content hashes or without a known store.
    public static let invalidPin = "store.invalidPin"
    /// The code of pinned references that form a cycle.
    public static let dependencyCycle = "store.dependencyCycle"
    /// The code of a section whose type the file's header does not name.
    public static let sectionType = "store.sectionType"
    /// The code of a requested type that no root file's header names.
    public static let typeNotInHeader = "store.typeNotInHeader"
    /// The code of a module block in the section of a type whose id is no Text or which has a root.
    public static let unexpectedModule = "store.unexpectedModule"

    /// Every error, ordered by file in reading order and by position within a file; never empty.
    public let diagnostics: [GesStoreDiagnostic]

    /// A message for people: the first error and the number of further ones; it is not part of the contract.
    public var message: String { diagnostics.count == 1 ? diagnostics[0].description : "\(diagnostics[0]) (and \(diagnostics.count - 1) more errors)" }

    /// The message.
    public var description: String { message }
}

/// The entries of one handle type read from store documents (specs/Documents.md#stores): every object under a stable
/// id, with references between entries replaced by handles and every state checked against the state schema. A
/// store is the handle resolver of its type (specs/Documents.md#stores-as-resolvers).
public final class GesStore: GesHandleResolver {
    /// The handle type of every entry.
    public let type: GesHandleType
    /// The root handles a store read from handles was read from, each with the version it was read at, in the given
    /// order; empty for a store read from named roots.
    public let sources: [GesHandle]
    /// Every entry, sorted by id in Unicode scalar order.
    public let entries: [GesStoreEntry]

    /// The view a network cache holds, the owner's projection or the full state; nil for a store read from documents.
    let view: GesResolvedDeclaration?

    init(_ type: GesHandleType, _ entries: [GesStoreEntry], _ sources: [GesHandle], _ view: GesResolvedDeclaration? = nil) {
        self.type = type
        self.entries = entries
        self.sources = sources
        self.view = view
    }

    /// Creates an empty network cache of an owned type (specs/Network.md#stores).
    /// - Parameters:
    ///   - type: The handle type.
    ///   - view: The view the cache holds, the owner's projection or the full state.
    /// - Returns: The empty cache.
    @_spi(Network)
    public static func cache(_ type: GesHandleType, view: GesSchema) -> GesStore { GesStore(type, [], [], view.declaration) }

    /// Returns a copy of a network cache with entries put by id and ids removed; the receiver replaces its cache by it.
    /// - Parameters:
    ///   - puts: The entries to put.
    ///   - removes: The ids to remove.
    /// - Returns: The new cache.
    @_spi(Network)
    public func apply(_ puts: [GesStoreEntry], _ removes: [String]) -> GesStore {
        var replaced: [IdKey: GesStoreEntry] = [:]
        var order: [IdKey] = []
        for put in puts {
            let key = IdKey(put.id)
            if replaced.updateValue(put, forKey: key) == nil { order.append(key) }
        }
        let removed = Set(removes.map(IdKey.init))
        var result: [GesStoreEntry] = []
        result.reserveCapacity(entries.count + puts.count)
        for entry in entries {
            let key = IdKey(entry.id)
            if !removed.contains(key) && replaced[key] == nil { result.append(entry) }
        }
        for key in order { result.append(replaced[key]!) }
        result.sort { Self.idLess($0.id, $1.id) }
        return GesStore(type, result, sources, view)
    }

    /// The id of an entry for a handle: the handle's text after `@Name:`, without version or projection.
    /// - Parameter handle: The handle.
    /// - Returns: The entry id.
    @_spi(Network)
    public static func entryId(_ handle: GesHandle) -> String {
        let text = handle.withView(.nothing, "").description
        return String(text.unicodeScalars.dropFirst(handle.typeName.unicodeScalars.count + 2))
    }

    /// Returns whether the store holds an entry for a handle's identity, its id and part; its version is not compared.
    /// - Parameter handle: The handle.
    /// - Returns: true when the store has an entry of the handle's type with its identity.
    public func contains(_ handle: GesHandle) -> Bool {
        if !GesText.scalarEqual(handle.typeName, type.name) { return false }
        if view != nil { return self[Self.entryId(handle)] != nil }
        guard let id = Self.idOf(type, handle) else { return false }
        return self[id] != nil
    }

    /// The entry with an id, or nil when the store has none with that id.
    public subscript(_ id: String) -> GesStoreEntry? {
        let index = lowerBound(id)
        return index < entries.count && GesText.scalarEqual(entries[index].id, id) ? entries[index] : nil
    }

    /// Returns the entries of a module: those whose id starts with the module name and `.`, sorted by id.
    /// - Parameter name: The module name, such as `drone`.
    /// - Returns: The module's entries; empty when it has none.
    public func module(_ name: String) -> [GesStoreEntry] {
        let prefix = name + "."
        let start = lowerBound(prefix)
        var end = start
        while end < entries.count && GesText.scalarStarts(entries[end].id, with: prefix) { end += 1 }
        return Array(entries[start..<end])
    }

    /// Returns the handles of every entry through a projection (specs/Schemas.md#projections), sorted by id, each carrying
    /// the projection and its version: the content hash of the projected state for a type `versioned by hash(#ges)`, the entry's
    /// version otherwise. A filtered projection lists only the entries that pass its rules. The list is computed on each call.
    /// - Parameter projection: A projection of the store's state, one of ``GesHandleType/projections``.
    /// - Returns: The projected handles, as a script receives them as `@Name(:P)~`.
    /// - Throws: `GesApiError.invalidArgument` when `projection` is no projection of the store's state.
    public func index(_ projection: GesSchema) throws -> [GesHandle] {
        if !projection.declaration.narrows(type.resolved.state!) {
            throw GesApiError.invalidArgument("':\(projection.name)' is no projection of '@\(type.name)'.")
        }
        let hashed = Self.hashed(type)
        let filtered = projection.declaration.isFiltered
        var result: [GesHandle] = []
        result.reserveCapacity(entries.count)
        for entry in entries {
            var version = entry.handle.version
            if hashed || filtered {
                let projected = try GesSchemaValues.project(projection.declaration, entry.value)
                if projected.isNothing { continue }
                if hashed { version = .bytes(try GesSchemaValues.projectedHash(type, projection.declaration, projected).bytes) }
            }
            result.append(entry.handle.withView(version, projection.name))
        }
        return result
    }

    /// Reads a store of a handle type from its roots.
    /// - Parameters:
    ///   - type: The handle type, which has a state.
    ///   - roots: The roots, read in this order.
    ///   - files: The source of every file's text.
    ///   - dependencies: The stores of other types whose handles entries may name or pin.
    ///   - limits: The limits of each file.
    /// - Returns: The store.
    /// - Throws: `GesApiError.invalidArgument` when the type has no state, two roots share a name, or two stores share a
    ///   type; `GesStoreError` listing every error when the store has errors.
    public static func read(_ type: GesHandleType, roots: [GesStoreRoot], files: some GesStoreFiles, dependencies: [GesStore] = [], limits: GesDocumentLimits = .default) throws -> GesStore {
        try read([type], roots: roots, files: files, dependencies: dependencies, limits: limits)[0]
    }

    /// Reads the stores of several handle types from the same roots (specs/Documents.md#reading-a-store): each file holds
    /// the entries of the types its header names, and only the requested types are checked.
    /// - Parameters:
    ///   - types: The handle types, each with a state, with distinct names.
    ///   - roots: The roots, read in this order.
    ///   - files: The source of every file's text.
    ///   - dependencies: The stores of other types whose handles entries may name or pin.
    ///   - limits: The limits of each file.
    /// - Returns: The stores, one per type in the order of `types`.
    /// - Throws: `GesApiError.invalidArgument` when no type is given, a type has no state, two types share a name, two roots
    ///   share a name, or two stores share a type; `GesStoreError` listing every error when
    ///   the stores have errors.
    public static func read(_ types: [GesHandleType], roots: [GesStoreRoot], files: some GesStoreFiles, dependencies: [GesStore] = [], limits: GesDocumentLimits = .default) throws -> [GesStore] {
        try read(types, roots: roots, files: files, dependencies: dependencies, limits: limits, states: nil)
    }

    // Reads named roots; internal types are allowed only with the host's builder of their states.
    static func read(_ types: [GesHandleType], roots: [GesStoreRoot], files: some GesStoreFiles, dependencies: [GesStore] = [], limits: GesDocumentLimits, states: GesInternalStates?) throws -> [GesStore] {
        try checkTypes(types, internals: states != nil)
        let others = try Self.dependencies(types, dependencies)
        var names = Set<[UInt8]>()
        for root in roots where !names.insert(Array(root.name.utf8)).inserted {
            throw GesApiError.invalidArgument("Two roots are named '\(root.name)'.")
        }
        var reading = Reading(types: types, fetch: { root, path in files.read(root: root, path: path) }, dependencies: others, limits: limits, states: states)
        return try reading.stores(roots, nil)
    }

    /// Reads a state document of a handle type alone, outside a store (specs/Documents.md#state-documents): its header names
    /// the type's state, and its references and handles name entries of the given stores as those of a root entry of the
    /// type do, the type's own store included.
    /// - Parameters:
    ///   - type: The handle type, which has a state and is not internal.
    ///   - text: The document text.
    ///   - stores: The stores whose entries the document may name or pin, of distinct types.
    ///   - limits: The limits of the document.
    /// - Returns: The state, its references read as handles of the named entries.
    /// - Throws: `GesApiError.invalidArgument` when the type has no state or is internal, or two stores share a type;
    ///   `GesStoreError` listing every error, without root or path, when the document has errors.
    public static func readState(_ type: GesHandleType, text: String, stores: [GesStore] = [], limits: GesDocumentLimits = .default) throws -> GesValue {
        try checkTypes([type])
        var reading = Reading(types: [], fetch: { _, _ in nil }, dependencies: try Self.dependencies([], stores), limits: limits)
        return try reading.state(type, text)
    }

    /// Reads a store of a handle type from versioned sources (specs/Documents.md#reading-from-handles): each root is a root
    /// handle and the path of its root file, and every file is requested from the source by the root handle and the file's
    /// root-relative path.
    /// - Parameters:
    ///   - type: The handle type, which has a state.
    ///   - roots: The roots, read in this order; a root without a version is pinned by the version of its first answer.
    ///   - source: The source of every file.
    ///   - dependencies: The stores of other types whose handles entries may name or pin.
    ///   - limits: The limits of each file.
    /// - Returns: The store, whose `sources` are the root handles with the versions they were read at.
    /// - Throws: `GesApiError.invalidArgument` when the type has no state, a root handle carries a part, two roots have equal handles, or two stores share a type; `GesHandleError` with
    ///   `runtime.handleResolveFailed` when the source passed an invalid version and with `runtime.handleVersionMismatch`
    ///   when it passed another version than the root's; `GesStoreError` listing every error when the store has errors.
    ///   Errors the source throws propagate unchanged.
    public static func read(_ type: GesHandleType, roots: [GesStoreSourceRoot], source: some GesStoreSource, dependencies: [GesStore] = [], limits: GesDocumentLimits = .default) throws -> GesStore {
        try read([type], roots: roots, source: source, dependencies: dependencies, limits: limits)[0]
    }

    /// Reads the stores of several handle types from versioned sources (specs/Documents.md#reading-from-handles), as
    /// ``read(_:roots:files:dependencies:limits:)-([GesHandleType],_,_,_,_)`` reads them from named roots.
    /// - Parameters:
    ///   - types: The handle types, each with a state, with distinct names.
    ///   - roots: The roots, read in this order; a root without a version is pinned by the version of its first answer.
    ///   - source: The source of every file.
    ///   - dependencies: The stores of other types whose handles entries may name or pin.
    ///   - limits: The limits of each file.
    /// - Returns: The stores, one per type in the order of `types`, whose `sources` are the root handles with the versions
    ///   they were read at.
    /// - Throws: `GesApiError.invalidArgument` when no type is given, a type has no state, two types share a name, a root
    ///   handle carries a part, two roots have equal handles, or two stores share a type;
    ///   `GesHandleError` with `runtime.handleResolveFailed` when the source passed an invalid version and with
    ///   `runtime.handleVersionMismatch` when it passed another version than the root's; `GesStoreError` listing every
    ///   error when the stores have errors. Errors the source throws propagate unchanged.
    public static func read(_ types: [GesHandleType], roots: [GesStoreSourceRoot], source: some GesStoreSource, dependencies: [GesStore] = [], limits: GesDocumentLimits = .default) throws -> [GesStore] {
        try checkTypes(types)
        let others = try Self.dependencies(types, dependencies)
        let sources = HandleSources(source, roots.count)
        var names: [GesStoreRoot] = []
        names.reserveCapacity(roots.count)
        for root in roots {
            if root.handle.hasPart { throw GesApiError.invalidArgument("The root \(root.handle) carries a part.") }
            if !sources.add(root.handle) { throw GesApiError.invalidArgument("The root \(root.handle) is given twice.") }
            names.append(GesStoreRoot(name: root.handle.description, path: root.path))
        }
        var reading = Reading(types: types, fetch: { root, path in try sources.read(root, path) }, dependencies: others, limits: limits)
        return try reading.stores(names, sources)
    }

    /// Answers a handle of a known id with its entry's state and, for a type `versioned by hash(#ges)`, its content hash; any other as
    /// missing. A network cache (specs/Network.md#stores) answers its entries with their versions, unchanged when the call's held
    /// version is the one it would answer, and a view it does not hold, wider than the owner's projection, as not visible.
    /// - Parameter call: The call holding the handle.
    /// - Throws: `GesApiError.invalidOperation` outside the resolver invocation.
    public func resolve(_ call: GesHandleResolveCall) throws {
        let handle = call.handle
        if let view {
            guard let cached = self[Self.entryId(handle)] else {
                try call.setMissing()
                return
            }
            let requested = call.projection?.declaration ?? type.resolved.state!
            if requested !== view && !requested.narrows(view) {
                try call.setNotVisible()
                return
            }
            // The asker holds the answer of this entry's version: the entry is unchanged since.
            if holds(call.heldVersion, cached) {
                try call.setUnchanged()
                return
            }
            // An entry of a versioned type without one comes from a store that hides its versions (specs/Network.md#stores).
            if cached.native.isNothing { try call.setUnversioned(cached.value) } else { try call.setState(cached.value, version: cached.native) }
            return
        }
        guard let id = Self.idOf(type, handle), let entry = self[id] else {
            try call.setMissing()
            return
        }
        if Self.hashed(type) {
            try call.setState(entry.value, version: entry.handle.version)
        } else {
            try call.setState(entry.value)
        }
    }

    // Whether a held version is the one the cache answers for the entry: its native version, the content hash for a hash type.
    private func holds(_ held: GesValue, _ cached: GesStoreEntry) -> Bool {
        !held.isNothing && !cached.native.isNothing && GesHandleStates.versionEquals(held, cached.native)
    }

    /// Lists the handle of every entry, sorted by id, without versions; for a root, a type with that root lists the entries
    /// with the root's id, any other type none.
    /// - Parameter root: nil for every entry, else the root whose keyed entries are listed.
    /// - Returns: The entry handles.
    public func handles(root: GesHandle?) -> [GesHandle]? {
        var result: [GesHandle] = []
        result.reserveCapacity(root == nil ? entries.count : 0)
        for entry in entries {
            // Only a type with a root has entries with a root: those with the root's id.
            if let root, type.root.map({ !GesText.scalarEqual($0.name, root.typeName) }) ?? true || !GesHandle.keyEquals(entry.handle.id, root.id) { continue }
            result.append(entry.handle.withView(.nothing, ""))
        }
        return result
    }

    /// Enumerates the entries `handles(root:)` lists, in key order, each with its state and, for a type versioned by
    /// `#ges`, its version; a view of a network cache returns nil, so that the host resolves each state through
    /// `resolve(_:)` and its narrowing check.
    /// - Parameter root: nil for every entry, else the root whose keyed entries are enumerated.
    /// - Returns: The entries in key order, or nil for a view.
    public func enumerate(root: GesHandle?) -> GesHandleEnumeration? {
        if view != nil { return nil }
        var result: [(handle: GesHandle, state: GesValue)] = []
        result.reserveCapacity(root == nil ? entries.count : 0)
        let hashed = Self.hashed(type)
        for entry in entries {
            if let root, type.root.map({ !GesText.scalarEqual($0.name, root.typeName) }) ?? true || !GesHandle.keyEquals(entry.handle.id, root.id) { continue }
            result.append((entry.handle.withView(hashed ? entry.handle.version : .nothing, ""), entry.value))
        }
        // Entries are sorted by id text, which orders Number ids differently from their keys.
        result.sort { GesHandle.compare($0.handle, $1.handle) < 0 }
        return GesHandleEnumeration(result)
    }

    // Whether the type's entries carry a content hash: a type `versioned by hash(#ges)` of its own or keyed; an attached type
    // has its root's version.
    static func hashed(_ type: GesHandleType) -> Bool { type.version == .gesHash && (type.root == nil || type.isKeyed) }

    // Whether the type's entries have plain Text ids, which module blocks group and which `module` lists; the id of several values
    // has no name a module could prefix.
    static func plainText(_ type: GesHandleType) -> Bool { type.root == nil && type.id?.isText == true && type.idForm == nil }

    // The entry id of a handle of a type: its Text id for a type with a Text id and no root, its text without type and
    // version otherwise; nil for a handle whose form does not fit the type.
    static func idOf(_ type: GesHandleType, _ handle: GesHandle) -> String? {
        if !GesText.scalarEqual(handle.typeName, type.name) { return nil }
        if plainText(type) { return !handle.hasPart && handle.id.valueKind == .text ? handle.id.asText : nil }
        return entryId(handle)
    }

    // Checks the read types: at least one, each with a state, with distinct names.
    private static func checkTypes(_ types: [GesHandleType], internals: Bool = false) throws {
        if types.isEmpty { throw GesApiError.invalidArgument("A read needs at least one type.") }
        var names = Set<[UInt8]>()
        for type in types {
            if !type.hasState { throw GesApiError.invalidArgument("@\(type.name) has no state; a store needs a type with one.") }
            if type.isInternal && !internals { throw GesApiError.invalidArgument("@\(type.name) is internal; only its host reads its stores.") }
            if !names.insert(Array(type.name.utf8)).inserted { throw GesApiError.invalidArgument("@\(type.name) is requested twice.") }
        }
    }

    // The dependencies by type name, after checking that their types are distinct and none is read.
    private static func dependencies(_ types: [GesHandleType], _ dependencies: [GesStore]) throws -> [String: GesStore] {
        var others: [String: GesStore] = [:]
        for dependency in dependencies {
            if types.contains(where: { $0.name == dependency.type.name }) || others[dependency.type.name] != nil {
                throw GesApiError.invalidArgument("More than one store of @\(dependency.type.name).")
            }
            others[dependency.type.name] = dependency
        }
        return others
    }

    private func lowerBound(_ id: String) -> Int {
        var low = 0
        var high = entries.count
        while low < high {
            let middle = (low + high) >> 1
            if Self.idLess(entries[middle].id, id) { low = middle + 1 } else { high = middle }
        }
        return low
    }

    /// Orders entry ids by Unicode scalar value, the order of a store's entries (specs/Semantics/Determinism.md#text-order).
    /// - Parameters:
    ///   - left: The first id.
    ///   - right: The second id.
    /// - Returns: Whether `left` orders before `right`.
    @_spi(Network)
    public static func idLess(_ left: String, _ right: String) -> Bool { GesText.scalarLess(left, right) }

    /// An entry id or other text as a dictionary key that compares and hashes its exact scalars over UTF-8. A `String` key
    /// compares by canonical equivalence and would take `é` and `e` with a combining acute for one id.
    @_spi(Network)
    public struct IdKey: Hashable {
        /// The text, with contiguous UTF-8 storage.
        public let text: String

        /// Creates the key of a text; a bridged text is copied to contiguous UTF-8 once here.
        /// - Parameter text: The text.
        public init(_ text: String) {
            var native = text
            native.makeContiguousUTF8()
            self.text = native
        }

        /// Whether two keys hold the same scalars.
        public static func == (left: IdKey, right: IdKey) -> Bool { GesText.scalarEqual(left.text, right.text) }

        /// Hashes the text's UTF-8 bytes.
        public func hash(into hasher: inout Hasher) { GesText.hashScalars(text, into: &hasher) }
    }

    /// A root-relative import path (specs/Documents.md#import-paths), or nil when it steps above the root.
    static func combine(_ from: String, _ path: String) -> String? {
        var segments: [Substring.UnicodeScalarView] = []
        let pathScalars = path.unicodeScalars
        if pathScalars.first != "/" {
            let fromScalars = from.unicodeScalars
            if let directory = fromScalars.lastIndex(of: "/"), directory > fromScalars.startIndex {
                segments.append(contentsOf: fromScalars[..<directory].split(separator: "/", omittingEmptySubsequences: false))
            }
        }
        for segment in pathScalars.split(separator: "/", omittingEmptySubsequences: false) {
            if segment.isEmpty || segment.elementsEqual(".".unicodeScalars) { continue }
            if !segment.elementsEqual("..".unicodeScalars) {
                segments.append(segment)
                continue
            }
            if segments.isEmpty { return nil }
            segments.removeLast()
        }
        var result = String.UnicodeScalarView()
        for (index, segment) in segments.enumerated() {
            if index > 0 { result.append("/") }
            result.append(contentsOf: segment)
        }
        return String(result)
    }

    // A file a store reached, numbered in reading order; a missing root file has no text.
    private final class SourceFile {
        let index: Int
        let root: String
        let path: String
        let bytes: [UInt8]?
        // The locations of the file's offsets.
        private(set) lazy var lines = GesDocumentLines(bytes!)
        // Where the containers of the file begin in which an entry failed to read.
        let broken: Set<Int>
        // The errors of the file behind those its entries report one by one.
        var uncounted = 0

        init(_ index: Int, _ root: String, _ path: String, _ text: String?, _ broken: Set<Int>) {
            self.broken = broken
            self.index = index
            self.root = root
            self.path = path
            bytes = text.map { Array($0.utf8) }
        }

        func at(_ offset: Int) -> GesSourceLocation {
            guard bytes != nil, offset >= 0 else { return GesSourceLocation(sourceName: path, moduleName: root) }
            let (line, column) = lines.location(offset)
            return GesSourceLocation(sourceName: path, line: line, column: column, moduleName: root)
        }
    }

    // An entry before its check: the key in its store file and the value, written there or in an imported state document.
    private final class Pending {
        // The read type the entry belongs to.
        let owner: TypeReading
        let keyFile: SourceFile
        let item: GesStoreItem
        let valueFile: SourceFile
        let value: GesDocumentNode
        // The offset of the value: the entry's value in its store file, or the start of an imported state document.
        let valueStart: Int
        // The entry id and the handle without version, once the key is checked against the type's id form.
        var id: String
        var identity: GesHandle?
        // The root handle without version and the part of a type with a root.
        var root: GesHandle?
        var part = GesValue.nothing
        // The resolved references and handles of the value, in reading order.
        var links: [Link] = []
        // The numbers of the references that stand where only a `:Type` value fits, which name a type instead
        // (specs/Documents.md#references).
        var typeNames: Set<Int> = []
        var broken = false
        // The references of the value and its Map keys that name nothing, where all errors are asked for.
        var unknown: Set<Site> = []
        // Whether the entry is a state document read alone (readState), which has no id and whose own references name
        // entries of its type's given store.
        var alone = false
        // The state of a document read alone, once it is checked.
        var aloneState = GesValue.nothing
        // Whether the id check kept the entry: its key fits its type's id form and its id is the first of its store.
        var kept = false
        // 0 unvisited, 1 on the current pin chain, 2 checked, 3 failed or skipped.
        var state = 0
        // The link the walk along the pin chain looks at next.
        var nextLink = 0
        var entry: GesStoreEntry?
        // The check of an entry whose values name entries of a List in another entry, with its text, compared after every entry.
        var names: (check: GesSchemaDocumentCheck, syntax: GesDocumentSyntax)?

        init(_ owner: TypeReading, _ keyFile: SourceFile, _ item: GesStoreItem, _ valueFile: SourceFile, _ value: GesDocumentNode, _ valueStart: Int) {
            self.owner = owner
            self.keyFile = keyFile
            self.item = item
            self.valueFile = valueFile
            self.value = value
            self.valueStart = valueStart
            id = item.module.isEmpty ? item.key : item.module + "." + item.key
        }
    }

    // A store file on the import chain with the types read from it and the item that is read next.
    private struct OpenFile {
        let key: [UInt8]
        let file: SourceFile
        let syntax: GesStoreSyntax
        let wanted: [String]
        var nextItem = 0
    }

    // The entries of one read type by id. GES compares ids by Unicode scalars, while a String key compares by canonical
    // equivalence and would take `é` and `e` with a combining acute for one id.
    private struct IdTable {
        private var entries: [IdKey: Pending] = [:]

        var keys: [String] { entries.keys.map(\.text) }

        subscript(_ id: String) -> Pending? {
            get { entries[IdKey(id)] }
            set { entries[IdKey(id)] = newValue }
        }
    }

    // The entries of one read type: in reading order, by id and, once the ids are checked, the sorted ids.
    private final class TypeReading {
        let type: GesHandleType
        var pending: [Pending] = []
        var ids = IdTable()
        var sortedIds: [String] = []
        // Whether the store may hold more ids than were read, because an error hides them, so that an unknown one is no error.
        var isIncomplete = false
        // The Text ids of entries that were left out because their id is too long.
        var rejected: Set<IdKey> = []
        // The state declaration as the one schema type of an entry's value.
        let stateTypes: [GesResolvedType]

        func mayHold(_ id: String) -> Bool { isIncomplete || !rejected.isEmpty && rejected.contains(IdKey(id)) }

        init(_ type: GesHandleType) {
            self.type = type
            if !type.isInternal, let state = type.resolved.state {
                let resolved = GesResolvedType(
                    kind: .reference,
                    unit: .none,
                    tags: nil,
                    max: nil,
                    element: nil,
                    constraints: GesResolvedConstraints(),
                    axes: nil,
                    reference: state,
                    referenceName: state.name,
                    offset: 0
                )
                stateTypes = [resolved]
            } else {
                stateTypes = []
            }
        }
    }

    // The place of a link in a value: the node's number in depth-first reading order and the index of a Map key, or -1
    // when the node itself is replaced.
    private struct Site: Hashable {
        let node: Int
        let key: Int
    }

    // A reference or complete handle with its target: an own entry or one of a dependency.
    private struct Link {
        let site: Site
        let offset: Int
        let pinned: Bool
        let own: Pending?
        let other: GesStoreEntry?
    }

    // A reference that names no entry of a known store, one that is read or a dependency: as written, its id, which is empty for a
    // handle that does not fit the type, and the module a short one stands in.
    private struct UnknownReference {
        enum Owner {
            case reading(TypeReading)
            case store(GesStore)
        }

        let written: String
        let id: String
        let module: String
        let owner: Owner
    }

    // The text of a root's file, or nil when the root has none.
    typealias Fetch = (_ root: String, _ path: String) throws -> String?

    // The roots of a store read from handles, by the text form of each root handle, with the version each is read at.
    final class HandleSources {
        private final class Source {
            let handle: GesHandle
            var version: GesValue

            init(_ handle: GesHandle) {
                self.handle = handle
                version = handle.version
            }
        }

        private static let maxPathLength = 256
        private let source: any GesStoreSource
        private var ordered: [Source] = []
        private var byName: [[UInt8]: Source] = [:]

        init(_ source: any GesStoreSource, _ capacity: Int) {
            self.source = source
            ordered.reserveCapacity(capacity)
        }

        func add(_ root: GesHandle) -> Bool {
            let entry = Source(root)
            let name = Array(root.description.utf8)
            if byName[name] != nil { return false }
            byName[name] = entry
            ordered.append(entry)
            return true
        }

        // The roots with the versions they were read at, in the given order.
        func read() throws -> [GesHandle] {
            try ordered.map { $0.version.isNothing ? $0.handle : try $0.handle.withVersion($0.version) }
        }

        func read(_ root: String, _ path: String) throws -> String? {
            let entry = byName[Array(root.utf8)]!
            if path.utf8.count > Self.maxPathLength { return nil }
            let handle = entry.version.isNothing ? entry.handle : try entry.handle.withVersion(entry.version)
            let file = try source.read(root: handle, path: path)
            let passed = file.version
            if !passed.isNothing {
                let symbol = root + "/" + path
                if !Self.isVersion(passed) {
                    throw GesHandleError(code: GesDiagnosticCodes.runtimeHandleResolveFailed, symbol: symbol, message: "The source of \(root) passed no valid version.")
                }
                if entry.version.isNothing {
                    entry.version = passed
                } else if !GesHandleStates.versionEquals(entry.version, passed) {
                    throw GesHandleError(code: GesDiagnosticCodes.runtimeHandleVersionMismatch, symbol: symbol, message: "The source of \(root) delivered another version.")
                }
            }
            return file.text
        }

        private static func isVersion(_ version: GesValue) -> Bool {
            version.valueKind == .integer && version.unit == .none
                || version.valueKind == .bytes && (version.asBytes.count == GesHash20.length || version.asBytes.count == GesHash32.length)
        }
    }

    struct Reading {
        // The unknown references of one read that search all ids of a store for a suggestion (specs/Documents.md#references). Both
        // the wrong references and the ids come from the documents, so searching for each would take their product.
        private static let maximumSuggestionSearches = 100

        let types: [GesHandleType]
        let fetch: Fetch
        let dependencies: [String: GesStore]
        // The limits of each store file and state document.
        private let limits: GesDocumentLimits
        // Builds the states of internal types; only the host reads them (GameEventScriptHost.loadStores).
        private let states: GesInternalStates?
        // A host snapshot may hold parts whose root a transaction removed (GameEventScriptHost.loadStores).
        private let missingRoots: Bool
        private var reading: [String: TypeReading] = [:]
        private let names: [String]
        private var diagnostics: [(file: SourceFile, diagnostic: GesStoreDiagnostic)] = []
        // The unknown references among the errors, by index in `diagnostics`.
        private var unknown: [Int: UnknownReference] = [:]
        private var sourceFiles: [SourceFile] = []
        // Every store file read so far by root and path, nil when it failed; each is read and reports its errors once.
        private var parsed: [[UInt8]: (file: SourceFile, syntax: GesStoreSyntax)?] = [:]
        // The root, path and type of every part of a file read so far.
        private var visited = Set<[UInt8]>()
        private var chain = Set<[UInt8]>()
        // The files of the import chain being read, the root file first.
        private var open: [OpenFile] = []
        private var pendingEntries: [Pending] = []
        private let facts = GesSchemaDocumentCheck.SchemaFacts()
        // Whether reading goes on behind errors. The first reading ends at them and a second one finds them all, from the texts the
        // first one was given.
        private var all = false
        private var texts: [[UInt8]: String?] = [:]

        // The reading that finds all errors behind one that ended.
        private init(behind first: Reading) {
            self.init(types: first.types, fetch: first.fetch, dependencies: first.dependencies, limits: first.limits, states: first.states, missingRoots: first.missingRoots)
            all = true
            texts = first.texts
        }

        init(types: [GesHandleType], fetch: @escaping Fetch, dependencies: [String: GesStore], limits: GesDocumentLimits, states: GesInternalStates? = nil, missingRoots: Bool = false) {
            self.limits = limits
            self.states = states
            self.missingRoots = missingRoots
            self.types = types
            self.fetch = fetch
            self.dependencies = dependencies
            names = types.map(\.name)
            for type in types { reading[type.name] = TypeReading(type) }
        }

        mutating func stores(_ roots: [GesStoreRoot], _ sources: HandleSources?) throws -> [GesStore] { try read { try $0.run(roots, sources) } }

        mutating func state(_ type: GesHandleType, _ text: String) throws -> GesValue { try read { try $0.runState(type, text) } }

        // What a reading gives, or all errors of a second one.
        private mutating func read<Result>(_ run: (inout Reading) throws -> Result?) throws -> Result {
            if let result = try run(&self) { return result }
            var all = Reading(behind: self)
            _ = try run(&all)
            throw GesStoreError(diagnostics: (all.diagnostics.isEmpty ? self : all).sorted())
        }

        private mutating func text(_ root: String, _ path: String) throws -> String? {
            let key = Self.key(root, path)
            if let known = texts[key] { return known }
            let text = try fetch(root, path)
            texts[key] = .some(text)
            return text
        }

        // The stores, or nil with an error.
        private mutating func run(_ roots: [GesStoreRoot], _ sources: HandleSources?) throws -> [GesStore]? {
            defer { release() }
            var named = Set<String>()
            var complete = true
            for root in roots {
                guard let path = combine("", root.path) else {
                    let file = addFile(root.name, root.path, nil)
                    report(file, -1, GesStoreError.importOutsideRoot, "The root file path '\(root.path)' steps above the root.")
                    complete = false
                    continue
                }
                if let header = try readStoreFile(root.name, path) {
                    named.formUnion(header)
                } else {
                    complete = false
                }
            }
            if !complete { incomplete(names) }
            // A requested type that no root file names, once every root file was read: at the header of the first.
            if complete, let firstRoot = roots.first, let first = parsed[Self.key(firstRoot.name, combine("", firstRoot.path)!)] ?? nil {
                for name in names where !named.contains(name) {
                    report(first.file, first.syntax.headerOffset, GesStoreError.typeNotInHeader, "No root file's header names @\(name).")
                }
            }
            // Ids and entries are checked in one pass: an entry whose key the id check rejects is skipped by the entry check,
            // so a duplicate id and an unknown reference elsewhere are reported together.
            if diagnostics.isEmpty || all {
                checkIds()
                try checkEntries()
            }
            if !diagnostics.isEmpty { return nil }
            let read = try sources?.read() ?? []
            return types.map { type in
                let entries = reading[type.name]!.pending.map { $0.entry! }.sorted { idLess($0.id, $1.id) }
                return GesStore(type, entries, read)
            }
        }

        // Entries hold their type's reading and the entries they name, so they form cycles and chains as long as the store. Each is
        // cut here while `pendingEntries` still holds all entries: they are freed, one after the other and not along a chain.
        private func release() {
            for pending in pendingEntries where !pending.links.isEmpty { pending.links = [] }
            for owner in reading.values {
                owner.pending = []
                owner.ids = IdTable()
            }
        }

        private static func key(_ root: String, _ path: String) -> [UInt8] { Array((root + "\n" + path).utf8) }

        // Reads a state document of `type` alone: its references resolve against the dependencies, the type's own store
        // included.
        private mutating func runState(_ type: GesHandleType, _ text: String) throws -> GesValue? {
            let owner = TypeReading(type)
            let syntax = readDocument(text)
            let file = addFile("", "", text, syntax.broken)
            var pending: Pending?
            if GesDocumentReader.readStore(text, maximumInputScalars: limits.scalars, maximumItems: limits.items).isStore {
                report(file, -1, GesStoreError.importKind, "The document is a store file, not a state document.")
            } else if reportDocument(file, syntax), !goes(syntax) {
                return nil
            } else if case .type(let name) = syntax.schema {
                if name != type.stateName {
                    report(file, -1, GesStoreError.importType, "The document is a :\(name) document, not a :\(type.stateName) state.")
                } else {
                    let entry = Pending(owner, file, .standalone(type.name), file, syntax.root!, 0)
                    entry.alone = true
                    entry.kept = true
                    var counter = 0
                    collect(entry, entry.value, owner.stateTypes, &counter)
                    if try holds(entry) || all { checkNames(entry) }
                    pending = entry
                }
            } else {
                report(file, -1, GesStoreError.importKind, "The document names no state type in a :Schema header.")
            }
            return diagnostics.isEmpty ? pending!.aloneState : nil
        }

        private func readDocument(_ text: String) -> GesDocumentSyntax {
            all
                ? GesDocumentReader.readAll(text, references: true, names: true, maximumInputScalars: limits.scalars, maximumItems: limits.items)
                : GesDocumentReader.read(text, references: true, names: true, maximumInputScalars: limits.scalars, maximumItems: limits.items)
        }

        // Whether the entries of a document with reading errors are checked as far as they were read.
        private func goes(_ syntax: GesDocumentSyntax) -> Bool { all && syntax.hasReadableHeader && syntax.root != nil }

        // Step 1: the parts of a root file of the read types and, at each import, the imported file. Returns the header's types,
        // or nil when the root file failed or holds none of the read types. An import chain can be as long as the store has files,
        // so its files stand in `open`, not on the native stack.
        private mutating func readStoreFile(_ root: String, _ path: String) throws -> [String]? {
            let header = try openStoreFile(root, path, nil, -1, names, nil, nil)
            while let current = open.last {
                let depth = open.count
                let file = current.file
                let items = current.syntax.items
                let wanted = current.wanted
                var next = current.nextItem
                while next < items.count && open.count == depth {
                    let item = items[next]
                    next += 1
                    switch item.kind {
                    case .section:
                        break
                    case .import where item.section.isEmpty:
                        let rooted = imported(file, item)
                        if try rooted.flatMap({ try openStoreFile(root, $0, file, item.pathOffset, wanted, nil, current.syntax.typeNames) }) == nil { incomplete(wanted) }
                    case .import:
                        if !wanted.contains(item.section) { break }
                        let imported = imported(file, item)
                        if try imported.flatMap({ try openStoreFile(root, $0, file, item.pathOffset, [item.section], item.section, nil) }) == nil { incomplete([item.section]) }
                    case .entry:
                        if wanted.contains(item.section) { add(Pending(reading[item.section]!, file, item, file, item.value!, item.valueOffset)) }
                    case .entryImport:
                        if wanted.contains(item.section), try !readStateDocument(file, item, reading[item.section]!), all {
                            add(Pending(reading[item.section]!, file, item, file, .error(item.pathOffset), item.pathOffset))
                        }
                    }
                }
                // An import opened a file, which is read before the rest of this one.
                if open.count > depth {
                    open[depth - 1].nextItem = next
                    continue
                }
                chain.remove(current.key)
                open.removeLast()
            }
            return header
        }

        // Puts a store file on the import chain when it holds parts of the wanted types that are not read yet. An import in the body
        // of `section` needs that type in the imported header; a root import of a file of several types needs the imported
        // types `within` the importer's. Returns the header's types, or nil when the file failed or holds none of the wanted
        // types.
        private mutating func openStoreFile(
            _ root: String,
            _ path: String,
            _ importer: SourceFile?,
            _ importOffset: Int,
            _ want: [String],
            _ section: String?,
            _ within: [String]?
        ) throws -> [String]? {
            let key = Self.key(root, path)
            if chain.contains(key) {
                report(importer!, importOffset, GesStoreError.importCycle, "'\(path)' imports itself through its import chain.")
                return nil
            }
            let known: (file: SourceFile, syntax: GesStoreSyntax)?
            if let entry = parsed[key] {
                known = entry
            } else {
                known = try parse(root, path, importer, importOffset)
                parsed[key] = .some(known)
            }
            guard let (file, syntax) = known else { return nil }
            var mismatch: String?
            if let section, !syntax.typeNames.contains(section) {
                mismatch = "'\(path)' is a store of \(Self.names(syntax.typeNames)), which holds no @\(section)."
            } else if let within {
                if let name = syntax.typeNames.first(where: { !within.contains($0) }) {
                    mismatch = "'\(path)' holds @\(name), which the header of the importing file does not name."
                }
            } else if importer == nil && !syntax.typeNames.contains(where: want.contains) {
                mismatch = "'\(path)' is a store of \(Self.names(syntax.typeNames)), not of \(Self.names(want))."
            }
            if let mismatch {
                report(importer ?? file, importer == nil ? syntax.headerOffset : importOffset, GesStoreError.importType, mismatch)
                return nil
            }
            var wanted: [String] = []
            for name in syntax.typeNames where want.contains(name) && visited.insert(key + [10] + Array(name.utf8)).inserted { wanted.append(name) }
            if wanted.isEmpty { return syntax.typeNames }
            chain.insert(key)
            open.append(OpenFile(key: key, file: file, syntax: syntax, wanted: wanted))
            return syntax.typeNames
        }

        // Reads a store file the first time it is reached and reports its kind, its reading errors and its sections of
        // types its header does not name.
        private mutating func parse(_ root: String, _ path: String, _ importer: SourceFile?, _ importOffset: Int) throws -> (file: SourceFile, syntax: GesStoreSyntax)? {
            let fetched = try self.text(root, path)
            guard let text = fetched else {
                report(importer ?? addFile(root, path, nil), importer == nil ? -1 : importOffset, GesStoreError.importMissing, "The root '\(root)' has no file '\(path)'.")
                return nil
            }
            let syntax =
                all
                ? GesDocumentReader.readStoreAll(text, maximumInputScalars: limits.scalars, maximumItems: limits.items)
                : GesDocumentReader.readStore(text, maximumInputScalars: limits.scalars, maximumItems: limits.items)
            let file = addFile(root, path, text, syntax.broken)
            guard syntax.isStore else {
                report(importer ?? file, importer == nil ? syntax.headerOffset : importOffset, GesStoreError.importKind, "'\(path)' is no store file.")
                return nil
            }
            if let diagnostic = syntax.diagnostic {
                for error in all ? syntax.diagnostics : [diagnostic] { reportDocument(file, error) }
                if !all || !syntax.hasReadableHeader || syntax.diagnostics.last?.limitName != nil { return nil }
                incomplete(syntax.typeNames)
            }
            for item in syntax.items where item.kind == .section && !syntax.typeNames.contains(item.key) {
                report(file, item.keyOffset, GesStoreError.sectionType, "The header of '\(path)' does not name @\(item.key).")
            }
            return (file, syntax)
        }

        private static func names(_ names: [String]) -> String { names.map { "@" + $0 }.joined(separator: ", ") }

        // Notes that stores may hold ids nobody knows.
        private func incomplete(_ types: [String]) {
            for type in types { reading[type]?.isIncomplete = true }
        }

        private mutating func add(_ pending: Pending) {
            pendingEntries.append(pending)
            pending.owner.pending.append(pending)
        }

        // The state document of `key: import 'path'`; false when it gives no value to check.
        private mutating func readStateDocument(_ file: SourceFile, _ item: GesStoreItem, _ owner: TypeReading) throws -> Bool {
            func refuse(_ code: String, _ message: String) -> Bool {
                report(file, item.pathOffset, code, message)
                return false
            }

            guard let path = imported(file, item) else { return false }
            let fetched = try self.text(file.root, path)
            guard let text = fetched else { return refuse(GesStoreError.importMissing, "The root '\(file.root)' has no file '\(path)'.") }
            let syntax = readDocument(text)
            if GesDocumentReader.readStore(text, maximumInputScalars: limits.scalars, maximumItems: limits.items).isStore {
                return refuse(GesStoreError.importKind, "'\(path)' is a store file, not a state document.")
            }
            let document = addFile(file.root, path, text, syntax.broken)
            if reportDocument(document, syntax) && !goes(syntax) { return false }
            guard case .type(let name) = syntax.schema else { return refuse(GesStoreError.importKind, "'\(path)' names no state type in a :Schema header.") }
            if name != owner.type.stateName { return refuse(GesStoreError.importType, "'\(path)' is a :\(name) document, not a :\(owner.type.stateName) state.") }
            add(Pending(owner, file, item, document, syntax.root!, 0))
            return true
        }

        private mutating func imported(_ file: SourceFile, _ item: GesStoreItem) -> String? {
            if let path = combine(file.path, item.path) { return path }
            report(file, item.pathOffset, GesStoreError.importOutsideRoot, "The import path '\(item.path)' steps above the root.")
            return nil
        }

        // Step 2: every key fits its type's id form and every id occurs once within its type.
        private mutating func checkIds() {
            var modules = Set<ModuleBlock>()
            for pending in pendingEntries {
                let owner = pending.owner
                let type = owner.type
                let name = pending.item.name!
                if !pending.item.module.isEmpty && !GesStore.plainText(type) {
                    if modules.insert(ModuleBlock(file: ObjectIdentifier(pending.keyFile), offset: name.moduleOffset)).inserted {
                        report(pending.keyFile, name.moduleOffset, GesStoreError.unexpectedModule, "@\(type.name) has no Text ids of its own; its entries are not grouped in modules.")
                    }
                    owner.isIncomplete = true
                    continue
                }
                if let problem = Self.identity(pending, type, name) {
                    // The key of an entry that could not be read may go on behind its colon.
                    if !pending.value.isError { report(pending.keyFile, pending.item.keyOffset, GesStoreError.invalidId, problem) }
                    if GesStore.plainText(type) && name.part == nil { owner.rejected.insert(IdKey(pending.id)) } else { owner.isIncomplete = true }
                    continue
                }
                if let first = owner.ids[pending.id] {
                    let firstLocation = first.keyFile.at(first.item.keyOffset)
                    let diagnostic = GesStoreDiagnostic(
                        code: GesStoreError.duplicateId,
                        message: "The id '\(pending.id)' is already declared at \(GesStoreDiagnostic.text(firstLocation)).",
                        location: pending.keyFile.at(pending.item.keyOffset),
                        fieldPath: "",
                        other: firstLocation,
                        suggestion: nil
                    )
                    diagnostics.append((pending.keyFile, diagnostic))
                    continue
                }
                owner.ids[pending.id] = pending
                pending.kept = true
            }
        }

        // A module block of a file, by the offset of its name.
        private struct ModuleBlock: Hashable {
            let file: ObjectIdentifier
            let offset: Int
        }

        // Reads an entry's key by its type's id form and sets the entry's id and identity; returns the problem of a key that
        // does not fit it.
        private static func identity(_ pending: Pending, _ type: GesHandleType, _ name: GesStoreKey) -> String? {
            guard let root = type.root else {
                if let part = name.part { return "@\(type.name) has no part; '\(name.id)/\(part)' is no id of it." }
                if GesStore.plainText(type) {
                    let maximum = type.id!.maxLength
                    if Int64(pending.id.utf8.count) > maximum { return "The id '\(pending.id)' is longer than \(maximum) bytes." }
                    pending.identity = try? GesHandle(typeName: type.name, id: .text(pending.id))
                    return nil
                }
                let (id, problem) = key(name.id, name.idQuoted, type.id!, "id")
                if let problem { return problem }
                let identity = try? GesHandle(typeName: type.name, id: id)
                pending.identity = identity
                pending.id = identity.map(entryId) ?? pending.id
                return nil
            }
            let (rootId, rootProblem) = key(name.id, name.idQuoted, root.id!, "root id")
            if let rootProblem { return rootProblem }
            if (type.part != nil) != (name.part != nil) {
                return type.part == nil ? "@\(type.name) has no part; '\(name.id)/\(name.part!)' is no id of it." : "@\(type.name) needs a part after '\(name.id)/'."
            }
            var part = GesValue.nothing
            if let form = type.part {
                let (value, problem) = key(name.part!, name.partQuoted, form, "part")
                if let problem { return problem }
                part = value
            }
            guard let rootHandle = try? GesHandle(typeName: root.name, id: rootId) else { return "The root id '\(name.id)' is no id of @\(root.name)." }
            let identity =
                type.isKeyed
                ? try? GesHandle(typeName: type.name, keyedBy: rootHandle, part: part)
                : try? GesHandle(typeName: type.name, attachedTo: rootHandle, part: part)
            guard let identity else { return "'\(name.id)/\(name.part ?? "")' is no id of @\(type.name)." }
            pending.root = rootHandle
            pending.part = part
            pending.identity = identity
            pending.id = entryId(identity)
            return nil
        }

        // One segment of a key in an id form: a Text no longer than its max, or an unquoted integer in its range.
        private static func key(_ text: String, _ quoted: Bool, _ form: GesHandleKey, _ what: String) -> (GesValue, String?) {
            if let values = form.form {
                if values.accepts(text) { return (.text(text), nil) }
                if let spelling = values.spelling(text) { return (.nothing, "The \(what) '\(text)' is written '\(spelling)'.") }
                return (.nothing, "The \(what) '\(text)' is no value of the id.")
            }
            if form.isText {
                return Int64(text.utf8.count) > form.maxLength ? (.nothing, "The \(what) '\(text)' is longer than \(form.maxLength) bytes.") : (.text(text), nil)
            }
            guard !quoted, GesHandleLiteral.readsAsInteger(Array(text.utf8)[...]), let integer = Int64(text) else {
                return (.nothing, "The \(what) '\(text)' is no integer.")
            }
            if integer < form.minimum || integer > form.maximum { return (.nothing, "The \(what) \(text) lies outside \(form.minimum)...\(form.maximum).") }
            return (.integer(integer), nil)
        }

        // Step 3: references resolve, pinned entries are checked before the entries that pin them, every state is checked.
        private mutating func checkEntries() throws {
            for owner in reading.values { owner.sortedIds = owner.ids.keys.sorted(by: idLess) }
            for pending in pendingEntries where pending.kept {
                checkRoot(pending)
                var counter = 0
                collect(pending, pending.value, pending.owner.stateTypes, &counter)
            }
            var chain: [Pending] = []
            for pending in pendingEntries where pending.kept { try visit(pending, &chain) }
            // A host snapshot may hold names that a later change of the other entry left without meaning.
            if missingRoots { return }
            for pending in pendingEntries { checkNames(pending) }
        }

        // Step 4: what an entry names in the states of other entries fits them (specs/Schemas.md#names-in-another-entry,
        // #restricted-handles). It runs after every entry, so entries may name each other in a circle, and every misfit is an error.
        private mutating func checkNames(_ pending: Pending) {
            guard let (check, syntax) = pending.names else { return }
            for (error, entry) in check.checkEntries(syntax, named) { reportError(pending.valueFile, error, other: entry) }
        }

        // The entry a handle names; nil when the entry is missing, failed its check or has no store here,
        // and for a network cache that holds only a part of it.
        private func named(_ text: String) -> GesSchemaNamedEntry? {
            guard let handle = GesHandle.read(text) else { return nil }
            var entry: GesStoreEntry?
            if let owner = reading[handle.typeName] {
                entry = GesStore.idOf(owner.type, handle).flatMap { owner.ids[$0] }?.entry
            } else if let store = dependencies[handle.typeName], store.view == nil || store.view === store.type.resolved.state {
                entry = GesStore.idOf(store.type, handle).flatMap { store[$0] }
            }
            guard let entry else { return nil }
            return GesSchemaNamedEntry(
                handle: entry.handle.withView(.nothing, "").description,
                state: entry.value,
                origin: entry.origin.line == nil ? nil : entry.origin
            )
        }

        // The root of an entry of a type with a root is an entry of the root type's store when that store is read here or
        // known as a dependency, unless a host snapshot is loaded.
        private mutating func checkRoot(_ pending: Pending) {
            guard !missingRoots, let root = pending.root else { return }
            let rootType = pending.owner.type.root!
            let found: Bool
            if let owner = reading[rootType.name] {
                found = GesStore.idOf(rootType, root).map { owner.ids[$0] != nil || all && owner.mayHold($0) } ?? (all && owner.isIncomplete)
            } else if let store = dependencies[rootType.name] {
                found = store.contains(root)
            } else {
                return
            }
            if found { return }
            pending.broken = true
            report(pending.keyFile, pending.item.keyOffset, GesStoreError.unknownReference, "The root \(root) of '\(pending.id)' names no entry.")
        }

        // Records the links of a value and reports the references that name nothing. `types` are the schema types the value
        // may have; their handle types name the store of a short reference (specs/Documents.md#references). Nodes are
        // numbered depth-first in reading order, as `replace` numbers them.
        private mutating func collect(_ pending: Pending, _ node: GesDocumentNode, _ types: [GesResolvedType], _ counter: inout Int) {
            let number = counter
            counter += 1
            switch node {
            case .reference(_, let pinned, _) where !pinned && Self.takesTypeName(types):
                pending.typeNames.insert(number)
            case .reference(let name, let pinned, let offset):
                resolve(pending, Site(node: number, key: -1), name, offset, pinned, Self.handleTypes(types, key: false))
            case .handle(let text, let pinned, let offset):
                resolveHandle(pending, Site(node: number, key: -1), text, offset, pinned)
            case .list(let items, _):
                var elements: [GesResolvedType] = []
                for type in types where type.kind == .list { elements.append(contentsOf: type.element ?? []) }
                for item in items { collect(pending, item, elements, &counter) }
            case .map(let keys, let values, let keyOffsets, _, let handleKeys):
                for index in values.indices {
                    let isHandleKey = !handleKeys.isEmpty && handleKeys[index]
                    if isHandleKey {
                        let label = keys[index]
                        let site = Site(node: number, key: index)
                        if !label.utf8.contains(58) {
                            resolve(pending, site, String(label.unicodeScalars.dropFirst()), keyOffsets[index], false, Self.handleTypes(types, key: true))
                        } else {
                            resolveHandle(pending, site, label, keyOffsets[index], false)
                        }
                    }
                    collect(pending, values[index], Self.mapChildTypes(types, keys[index], isHandleKey), &counter)
                }
            case .form(let type, let labels, let arguments, _, _):
                let record = !types.isEmpty && type == "record" ? GesLiteralForms.positions("record", labels) : nil
                for index in arguments.indices {
                    var children: [GesResolvedType] = []
                    if let record, record[index] == 1 {
                        children = types.filter { $0.kind == .reference }
                    } else if type == "failure" {
                        // The details of a failure have the schema its alternative names.
                        children = types.flatMap { $0.details ?? [] }
                    }
                    collect(pending, arguments[index], children, &counter)
                }
            case .message(_, _, let arguments, _):
                for argument in arguments { collect(pending, argument, [], &counter) }
            case .block(let block):
                // A block's parts have the types of the fields they fill in the block-form schemas its head names.
                if let positional = block.positional { collect(pending, positional, GesSchemaBlocks.partTypes(types, block.head, .value), &counter) }
                for (index, part) in block.values.enumerated() { collect(pending, part, GesSchemaBlocks.partTypes(types, block.head, .none, block.labels[index]), &counter) }
                if let body = block.body { collect(pending, body, GesSchemaBlocks.partTypes(types, block.head, .body), &counter) }
            default:
                break
            }
        }

        // The schema types a Map's value may have: a field of a record, or the value of a handle Map. A Map without declared
        // values gives none.
        private static func mapChildTypes(_ types: [GesResolvedType], _ label: String, _ isHandleKey: Bool) -> [GesResolvedType] {
            var result: [GesResolvedType] = []
            for type in types {
                if type.kind == .reference {
                    if let field = type.reference!.fields.first(where: { $0.name == label }) { result.append(contentsOf: field.alternatives) }
                } else if type.kind == .map, type.handle != nil, isHandleKey, let values = type.element {
                    result.append(contentsOf: values)
                }
            }
            return result
        }

        // Whether `@Name` names a type there: a `:Type` value fits and no handle does.
        private static func takesTypeName(_ types: [GesResolvedType]) -> Bool {
            var type = false
            for candidate in types {
                if candidate.kind == .handle { return false }
                if candidate.kind == .type { type = true }
            }
            return type
        }

        // The distinct handle types of a value's or, for `key`, a Map key's schema types.
        private static func handleTypes(_ types: [GesResolvedType], key: Bool) -> [String] {
            var names: [String] = []
            for type in types {
                let handle = key ? (type.kind == .map ? type.handle : nil) : (type.kind == .handle ? type.handle : nil)
                if let handle, !names.contains(handle.name) { names.append(handle.name) }
            }
            return names
        }

        // A short reference names an entry of the handle type its schema type declares, or of the referring entry's own type
        // when none is declared. Within the own type a name without `.` names the entry of the referring module first.
        private mutating func resolve(_ pending: Pending, _ site: Site, _ name: String, _ offset: Int, _ pinned: Bool, _ types: [String]) {
            if types.count > 1 {
                let sorted = types.sorted(by: GesText.scalarLess)
                fail(pending, site, offset, GesStoreError.ambiguousReference, "@\(name) may name an entry of @\(sorted.joined(separator: ", @")); write the complete handle.")
                return
            }
            let owner = pending.owner
            let typeName = types.first ?? owner.type.name
            // A document read alone names entries of its own type's store like those of any other type.
            if typeName != owner.type.name || pending.alone {
                resolveOther(pending, site, name, offset, pinned, typeName)
                return
            }
            let target: Pending?
            if name.utf8.contains(46) || pending.item.module.isEmpty {
                target = owner.ids[name]
            } else {
                let inModule = owner.ids[pending.item.module + "." + name]
                let atRoot = owner.ids[name]
                if let inModule, let atRoot {
                    fail(pending, site, offset, GesStoreError.ambiguousReference, "@\(name) names both \(inModule.id) and the root entry \(atRoot.id).")
                    return
                }
                target = inModule ?? atRoot
            }
            guard let target else {
                failUnknown(pending, site, offset, "@" + name, name, pending.item.module, .reading(owner))
                return
            }
            if pinned && !GesStore.hashed(owner.type) {
                fail(pending, site, offset, GesStoreError.invalidPin, "@\(owner.type.name) has no content hash to pin @\(name) to.")
                return
            }
            pending.links.append(Link(site: site, offset: offset, pinned: pinned, own: target, other: nil))
        }

        // A short reference to another type names its complete id in that type's store, read here or known as a dependency.
        private mutating func resolveOther(_ pending: Pending, _ site: Site, _ name: String, _ offset: Int, _ pinned: Bool, _ typeName: String) {
            let type: GesHandleType
            var own: Pending?
            var other: GesStoreEntry?
            if let owner = reading[typeName] {
                type = owner.type
                own = owner.ids[name]
                if own == nil {
                    failUnknown(pending, site, offset, "@" + name, name, "", .reading(owner))
                    return
                }
            } else if let store = dependencies[typeName] {
                type = store.type
                other = store[name]
                if other == nil {
                    failUnknown(pending, site, offset, "@" + name, name, "", .store(store))
                    return
                }
            } else {
                fail(pending, site, offset, GesStoreError.unknownReference, "No store of @\(typeName) is known to resolve @\(name).")
                return
            }
            if pinned && !GesStore.hashed(type) {
                fail(pending, site, offset, GesStoreError.invalidPin, "@\(typeName) has no content hash to pin @\(name) to.")
                return
            }
            pending.links.append(Link(site: site, offset: offset, pinned: pinned, own: own, other: other))
        }

        // A complete handle names an entry of its type's store when the store is read here or known as a dependency. An
        // unpinned handle may name a missing entry, as a handle whose entry a transaction removed does; a pinned one may not.
        private mutating func resolveHandle(_ pending: Pending, _ site: Site, _ text: String, _ offset: Int, _ pinned: Bool) {
            guard let handle = try? GesHandle(parsing: text) else {
                if pinned { fail(pending, site, offset, GesStoreError.invalidPin, "\(text) names no store entry to pin to.") }
                return
            }
            if let owner = reading[handle.typeName] {
                let id = GesStore.idOf(owner.type, handle)
                guard let id, let target = owner.ids[id] else {
                    if pinned || id == nil { failUnknown(pending, site, offset, text, id ?? "", "", .reading(owner)) }
                    return
                }
                if pinned && !GesStore.hashed(owner.type) {
                    fail(pending, site, offset, GesStoreError.invalidPin, "@\(owner.type.name) has no content hash to pin \(text) to.")
                    return
                }
                if pinned { pending.links.append(Link(site: site, offset: offset, pinned: true, own: target, other: nil)) }
                return
            }
            guard let store = dependencies[handle.typeName] else {
                if pinned { fail(pending, site, offset, GesStoreError.invalidPin, "No store of @\(handle.typeName) is known to pin \(text) to.") }
                return
            }
            let known = GesStore.idOf(store.type, handle)
            guard let known, let entry = store[known] else {
                if !pinned && known != nil { return }
                failUnknown(pending, site, offset, text, known ?? "", "", .store(store))
                return
            }
            if pinned && !GesStore.hashed(store.type) {
                fail(pending, site, offset, GesStoreError.invalidPin, "@\(handle.typeName) has no content hash to pin \(text) to.")
                return
            }
            if pinned { pending.links.append(Link(site: site, offset: offset, pinned: true, own: nil, other: entry)) }
        }

        // Checks an entry after the entries it pins. A chain of pins can be as long as the store, so the entries on it stand in
        // `chain`, not on the native stack; an entry goes on with the link it stopped at once that link's target is checked.
        private mutating func visit(_ first: Pending, _ chain: inout [Pending]) throws {
            if first.state != 0 { return }
            if first.links.isEmpty {
                first.state = try holds(first) ? 2 : 3
                return
            }
            first.state = 1
            chain.append(first)
            while let pending = chain.last {
                if let next = unchecked(pending) {
                    next.state = 1
                    chain.append(next)
                    continue
                }
                chain.removeLast()
                pending.state = try holds(pending) ? 2 : 3
            }
        }

        // Checks an entry; one with an error is checked as far as it was read where all errors are asked for.
        private mutating func holds(_ pending: Pending) throws -> Bool {
            if !all { return try !pending.broken && check(pending) }
            if pending.value.isError { return false }
            let found = diagnostics.count
            checkAll(pending)
            return try diagnostics.count == found && !pending.broken && !pending.value.holdsErrors(pending.valueFile.broken, at: pending.valueStart) && check(pending)
        }

        // The next entry on a pin chain: the first pinned one that is not checked yet. An entry that pins itself through the chain or
        // pins a failed entry is broken, and its other links are not looked at.
        private mutating func unchecked(_ pending: Pending) -> Pending? {
            while pending.nextLink < pending.links.count {
                let link = pending.links[pending.nextLink]
                guard link.pinned, let target = link.own, target.state != 2 else {
                    pending.nextLink += 1
                    continue
                }
                if target.state == 0 { return target }
                if target.state == 1 {
                    report(pending.valueFile, link.offset, GesStoreError.dependencyCycle, "Pinning @\(target.owner.type.name):\(target.id) closes a cycle of pinned references.")
                }
                pending.broken = true
                return nil
            }
            return nil
        }

        // The value with handles in place of its links, and error nodes in place of those that name nothing. `broken` takes where the
        // containers begin that lose an entry with them.
        private static func linked(_ pending: Pending, _ broken: inout Set<Int>) -> GesDocumentNode {
            var links = Replacements(typeNames: pending.typeNames, unknown: pending.unknown, broken: broken)
            for link in pending.links {
                let handle: GesHandle
                if let other = link.other {
                    handle = link.pinned ? other.handle : other.handle.withoutVersion()
                } else if link.pinned {
                    guard let entry = link.own!.entry else {
                        links.unknown.insert(link.site)
                        continue
                    }
                    handle = entry.handle
                } else {
                    handle = link.own!.identity!
                }
                links.values[link.site] = handle.description
            }
            let root = replace(pending.value, pending.valueStart, &links)
            broken = links.broken
            return root
        }

        // What takes the place of the links in a value.
        private struct Replacements {
            var values: [Site: String] = [:]
            let typeNames: Set<Int>
            var unknown: Set<Site>
            var broken: Set<Int>
            var counter = 0
        }

        // Reports all errors of an entry's value, as far as it was read and its references name entries.
        private mutating func checkAll(_ pending: Pending) {
            let file = pending.valueFile
            let type = pending.owner.type
            var broken = file.broken
            let root = Self.linked(pending, &broken)
            let syntax = GesDocumentSyntax(bytes: file.bytes!, root: root, lines: file.lines)
            if type.isInternal { reportNames(file, root) }
            var unknown: Set<Int> = []
            let forms = GesDocumentReading.errors(syntax, root, unknown: &unknown)
            for error in forms { reportDocument(file, error) }
            if type.isInternal || forms.last?.limitName != nil { return }
            let (errors, names) = GesSchemaDocumentCheck.errors(syntax, type.resolved.state!, nil, names: type.names, unknown: unknown, broken: broken, rootStart: pending.valueStart, facts: facts)
            let shown = GesDocumentValidation.maximumDiagnostics + 1
            for error in errors.prefix(shown) { reportError(file, GesSchemaDocumentCheck.error(syntax, error.code, error.offset, error.path, error.detail)) }
            file.uncounted += max(0, errors.count - shown)
            pending.names = names.map { ($0, syntax) }
        }

        // The plain reading error of every bare name of an internal entry.
        private mutating func reportNames(_ file: SourceFile, _ node: GesDocumentNode) {
            switch node {
            case .name(_, _, _, let error, _): reportDocument(file, error)
            case .block(let block): reportDocument(file, block.pending)
            case .list(let nodes, _), .map(_, let nodes, _, _, _), .form(_, _, let nodes, _, _), .message(_, _, let nodes, _): for node in nodes { reportNames(file, node) }
            default: break
            }
        }

        // Replaces the links by handles, builds the state and checks it against the state schema.
        private mutating func check(_ pending: Pending) throws -> Bool {
            var broken: Set<Int> = []
            let root = Self.linked(pending, &broken)
            let file = pending.valueFile
            let type = pending.owner.type
            let syntax = GesDocumentSyntax(bytes: file.bytes!, root: root, lines: file.lines)
            if type.isInternal { return checkInternal(pending, syntax, root) }
            let declaration = type.resolved.state!
            do {
                // Bare names have their values once the check gave them (specs/Documents.md#type-directed-names).
                let hasNames = GesDocumentNode.firstName(root) != nil
                var value = GesValue.nothing
                if hasNames {
                    try GesDocumentReading.validate(syntax, root)
                } else {
                    value = try GesDocumentReading.entries(syntax, root, recordType: type.stateName)
                }
                let (failure, chosen, names, entries) = try GesSchemaDocumentCheck.choosing(syntax, declaration, nil, names: type.names, rootStart: pending.valueStart, facts: facts)
                if let failure {
                    reportError(file, failure)
                    return false
                }
                if hasNames { value = try GesDocumentReading.entries(syntax, root, recordType: type.stateName, names: names) }
                let state = try GesSchemaValues.normalizeState(declaration, GesSchemaValues.documentShapes(declaration, value, chosen: chosen), type.declarations, chosen: chosen)
                pending.names = entries.map { ($0, syntax) }
                if pending.alone {
                    pending.aloneState = state
                    return true
                }
                var handle = pending.identity!
                if GesStore.hashed(type) {
                    handle = try handle.withVersion(.bytes(try GesSchemaValues.contentHash(type, state: state).bytes))
                }
                pending.entry = GesStoreEntry(id: pending.id, handle: handle, value: state, origin: pending.keyFile.at(pending.item.keyOffset))
                return true
            } catch let error as GesDocumentError {
                reportError(file, error)
                return false
            } catch let error as GesWireError {
                let message = error.detail.isEmpty ? "\(error.code) at '\(error.path)'" : "\(error.code) at '\(error.path)': \(error.detail)"
                diagnostics.append((file, GesStoreDiagnostic(code: error.code, message: message, location: file.at(pending.valueStart), fieldPath: error.path, other: nil, suggestion: nil)))
                return false
            }
        }

        // An internal entry: its record constructor builds the state from the written fields.
        private mutating func checkInternal(_ pending: Pending, _ syntax: GesDocumentSyntax, _ root: GesDocumentNode) -> Bool {
            let file = pending.valueFile
            // An internal type has no schema, which alone gives bare names a meaning; each keeps its plain reading error.
            let first = GesDocumentNode.firstName(root)
            var plain: GesDocumentDiagnostic?
            if case .name(_, _, _, let error, _)? = first { plain = error }
            if case .block(let block)? = first { plain = block.pending }
            if let plain {
                reportDocument(file, plain)
                return false
            }
            let written: GesValue
            do {
                written = try GesDocumentReading.entries(syntax, root, recordType: nil)
            } catch let error as GesDocumentError {
                reportError(file, error)
                return false
            } catch {
                preconditionFailure("Document reading throws only GesDocumentError.")
            }
            // Only the host reads internal types, and it always passes its builder.
            switch states!.build(pending.owner.type, written) {
            case .success(let state):
                pending.entry = GesStoreEntry(id: pending.id, handle: pending.identity!, value: state.withoutFailures, origin: pending.keyFile.at(pending.item.keyOffset))
                return true
            case .failure(let failure):
                var offset = pending.valueStart
                if let field = failure.field, case .map(let keys, _, let keyOffsets, _, _) = pending.value, let index = keys.firstIndex(where: { GesText.scalarEqual($0, field) }), index < keyOffsets.count {
                    offset = keyOffsets[index]
                }
                diagnostics.append((file, GesStoreDiagnostic(code: failure.code, message: failure.message, location: file.at(offset), fieldPath: failure.field ?? "", other: nil, suggestion: nil)))
                return false
            }
        }

        // The value at `start` with every linked node and key replaced by its handle text, and every reference that names a type by a
        // bare type name that keeps a field type error until the schema check gives it its value. What names nothing becomes an error
        // node, and its entry goes with a key.
        private static func replace(_ node: GesDocumentNode, _ start: Int, _ links: inout Replacements) -> GesDocumentNode {
            let number = links.counter
            links.counter += 1

            func replaced(_ nodes: [GesDocumentNode], _ offsets: [Int], _ links: inout Replacements) -> [GesDocumentNode] {
                var children: [GesDocumentNode] = []
                children.reserveCapacity(nodes.count)
                for (index, node) in nodes.enumerated() { children.append(replace(node, index < offsets.count ? offsets[index] : start, &links)) }
                return children
            }

            switch node {
            case .reference(let name, _, let offset) where links.typeNames.contains(number):
                let pending = GesDocumentDiagnostic(GesSchemaDocumentCheck.fieldType, offset, offset + 1)
                return .name(form: .type, name: "@" + name, labels: [], pending: pending, offset: offset)
            case .reference(_, _, let offset), .handle(_, _, let offset):
                let site = Site(node: number, key: -1)
                if !links.unknown.isEmpty && links.unknown.contains(site) { return .error(offset) }
                guard let text = links.values[site] else { return node }
                return .handle(text, pinned: false, offset: offset)
            case .list(let items, let offsets):
                return .list(replaced(items, offsets, &links), offsets: offsets)
            case .map(var keys, let values, let keyOffsets, let valueOffsets, let handleKeys):
                var children: [GesDocumentNode] = []
                children.reserveCapacity(values.count)
                var unknown: Set<Int> = []
                for index in values.indices {
                    let site = Site(node: number, key: index)
                    if let key = links.values[site] { keys[index] = key } else if !links.unknown.isEmpty && links.unknown.contains(site) { unknown.insert(index) }
                    children.append(replace(values[index], index < valueOffsets.count ? valueOffsets[index] : start, &links))
                }
                let map = GesDocumentNode.map(keys: keys, values: children, keyOffsets: keyOffsets, valueOffsets: valueOffsets, handleKeys: handleKeys)
                if unknown.isEmpty { return map }
                // Nobody knows the entry of a key that names nothing.
                links.broken.insert(start)
                return map.without(unknown)
            case .form(let type, let labels, let arguments, let offset, let offsets):
                return .form(type: type, labels: labels, arguments: replaced(arguments, offsets, &links), offset: offset, offsets: offsets)
            case .message(let name, let labels, let arguments, let offset):
                return .message(name: name, labels: labels, arguments: replaced(arguments, [], &links), offset: offset)
            case .block(let block):
                let positional = block.positional.map { replace($0, block.positionalOffset, &links) }
                let values = replaced(block.values, block.valueOffsets, &links)
                let body = block.body.map { replace($0, block.open, &links) }
                return .block(block.with(positional: positional, values: values, body: body))
            default:
                return node
            }
        }

        // An unknown reference; `sorted` searches its suggestion once the errors stand in their order.
        private mutating func failUnknown(_ pending: Pending, _ site: Site, _ offset: Int, _ written: String, _ id: String, _ module: String, _ owner: UnknownReference.Owner) {
            if all, case .reading(let reading) = owner, reading.mayHold(id) || !module.isEmpty && reading.mayHold(module + "." + id) {
                // An error may hide the entry it names.
                pending.broken = true
                pending.unknown.insert(site)
                return
            }
            unknown[diagnostics.count] = UnknownReference(written: written, id: id, module: module, owner: owner)
            fail(pending, site, offset, GesStoreError.unknownReference, "\(written) names no entry.")
        }

        // The error of an unknown reference with the suggestion of specs/Documents.md#references, or as it is without a close id.
        private static func suggested(_ diagnostic: GesStoreDiagnostic, _ unknown: UnknownReference) -> GesStoreDiagnostic {
            let id = unknown.id
            let ids: [String]
            switch unknown.owner {
            case .reading(let reading): ids = reading.sortedIds
            case .store(let store): ids = store.entries.map(\.id)
            }
            guard let suggestion = suggest(id, !id.utf8.contains(46) && !unknown.module.isEmpty ? unknown.module + "." + id : nil, ids) else { return diagnostic }
            return GesStoreDiagnostic(
                code: diagnostic.code,
                message: "\(diagnostic.message) Did you mean \(written(unknown.written, suggestion))?",
                location: diagnostic.location,
                fieldPath: diagnostic.fieldPath,
                other: diagnostic.other,
                suggestion: suggestion
            )
        }

        // A suggested id in the form of the written reference: with the type when it named one.
        private static func written(_ written: String, _ id: String) -> String {
            let scalars = written.unicodeScalars
            guard let colon = scalars.firstIndex(of: ":") else { return "@" + id }
            return String(scalars[...colon]) + id
        }

        // A search passes all ids, so neither loop allocates for ASCII ids and a distance stops where it cannot win any more.
        private static func suggest(_ id: String, _ qualified: String?, _ ids: [String]) -> String? {
            let last = lastSegment(id)
            for candidate in ids where lastSegment(candidate).elementsEqual(last) { return candidate }
            var best: String?
            var bestDistance = GesNameDistance.limit
            for candidate in ids {
                var distance = GesNameDistance.distance(id, candidate, bestDistance)
                if let qualified { distance = min(distance, GesNameDistance.distance(qualified, candidate, bestDistance)) }
                if distance >= bestDistance { continue }
                best = candidate
                bestDistance = distance
            }
            return best
        }

        // The last segment in UTF-8, whose equality is that of the C# port's chars.
        private static func lastSegment(_ id: String) -> Substring.UTF8View {
            guard let dot = id.utf8.lastIndex(of: 46) else { return id[...].utf8 }
            return id.utf8[id.utf8.index(after: dot)...]
        }

        private mutating func fail(_ pending: Pending, _ site: Site, _ offset: Int, _ code: String, _ message: String) {
            pending.broken = true
            if all { pending.unknown.insert(site) }
            report(pending.valueFile, offset, code, message)
        }

        private mutating func addFile(_ root: String, _ path: String, _ text: String?, _ broken: Set<Int> = []) -> SourceFile {
            let file = SourceFile(sourceFiles.count, root, path, text, broken)
            sourceFiles.append(file)
            return file
        }

        private mutating func report(_ file: SourceFile, _ offset: Int, _ code: String, _ message: String) {
            diagnostics.append((file, GesStoreDiagnostic(code: code, message: message, location: file.at(offset), fieldPath: "", other: nil, suggestion: nil)))
        }

        // Reports the reading errors of a document: the first, or all where they are asked for. False without one.
        private mutating func reportDocument(_ file: SourceFile, _ syntax: GesDocumentSyntax) -> Bool {
            guard let diagnostic = syntax.diagnostic else { return false }
            for error in all ? syntax.diagnostics : [diagnostic] { reportDocument(file, error) }
            return true
        }

        private mutating func reportDocument(_ file: SourceFile, _ diagnostic: GesDocumentDiagnostic) {
            let (line, column) = file.lines.location(diagnostic.start)
            let limit = diagnostic.limitName == nil ? nil : diagnostic.limitValue
            let error = GesDocumentError(code: diagnostic.code, line: line, column: column, limitName: diagnostic.limitName, limit: limit)
            diagnostics.append((file, GesStoreDiagnostic(code: diagnostic.code, message: error.message, location: file.at(diagnostic.start), fieldPath: "", other: nil, suggestion: nil)))
        }

        // A document error, which carries its line and column; it sorts by them within its file.
        private mutating func reportError(_ file: SourceFile, _ error: GesDocumentError, other: GesSourceLocation? = nil) {
            let location = GesSourceLocation(sourceName: file.path, line: error.line, column: error.column, moduleName: file.root)
            diagnostics.append((file, GesStoreDiagnostic(code: error.code, message: error.message, location: location, fieldPath: error.path, other: other, suggestion: nil)))
        }

        // The errors in the order they are reported, by file and position whatever order they were found in; the first unknown
        // references of that order get their suggestions.
        private func sorted() -> [GesStoreDiagnostic] {
            let order = diagnostics.indices.sorted { left, right in
                let a = diagnostics[left]
                let b = diagnostics[right]
                if a.file.index != b.file.index { return a.file.index < b.file.index }
                let lineA = a.diagnostic.location.line ?? 0
                let lineB = b.diagnostic.location.line ?? 0
                if lineA != lineB { return lineA < lineB }
                let columnA = a.diagnostic.location.column ?? 0
                let columnB = b.diagnostic.location.column ?? 0
                if columnA != columnB { return columnA < columnB }
                return left < right
            }
            var result: [GesStoreDiagnostic] = []
            var searches = 0
            var index = 0
            while index < order.count {
                // The errors of one file, of which the first ones are reported one by one.
                let file = diagnostics[order[index]].file
                var end = index
                while end < order.count && diagnostics[order[end]].file === file { end += 1 }
                let shown = min(end, index + GesDocumentValidation.maximumDiagnostics)
                for position in order[index..<shown] {
                    var diagnostic = diagnostics[position].diagnostic
                    if searches < Self.maximumSuggestionSearches, let reference = unknown[position] {
                        searches += 1
                        diagnostic = Self.suggested(diagnostic, reference)
                    }
                    result.append(diagnostic)
                }
                if shown < end {
                    result.append(
                        GesStoreDiagnostic(
                            code: GesDocumentValidation.moreErrors,
                            message: GesDocumentValidation.more(end - shown + file.uncounted),
                            location: diagnostics[order[shown]].diagnostic.location,
                            fieldPath: "",
                            other: nil,
                            suggestion: nil
                        )
                    )
                }
                index = end
            }
            return result
        }
    }
}

// Builds the state Record of an internal entry from its written fields with the record constructor of a loaded Program, which
// fills omitted fields with their defaults and recomputes computed ones (specs/Documents.md#reading-a-store).
protocol GesInternalStates: AnyObject {
    // The state, or the failing field (nil for the entry as a whole), a stable code and a message.
    func build(_ type: GesHandleType, _ written: GesValue) -> Result<GesValue, GesInternalStateFailure>
}

// Why an internal entry's state could not be built.
struct GesInternalStateFailure: Error {
    let field: String?
    let code: String
    let message: String
}
