// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesStore {
    /// The position of a created entry, which no document declares.
    private static let createdOrigin = GesSourceLocation(sourceName: "", moduleName: "")

    /// Creates a store of a handle type from its entries (specs/Documents.md#creating-and-printing-stores), as a native
    /// source or a database holds them: each a handle and its state, checked against the state schema like a resolver's
    /// answer. The store holds the entries as `read(_:roots:files:dependencies:)` would read them
    /// and prints them with ``text(format:)`` without a host: entries sorted by id with their states, defaults applied,
    /// their handles without version, or with the content hash of their state for a type `versioned by hash(#ges)`, and an
    /// origin without root, path or position.
    ///
    /// - Parameters:
    ///   - type: The handle type, which has a state and is not internal.
    ///   - entries: The entries in any order: each handle of the type, without projection or ref, whose version is not
    ///     kept, and its state, a Record of the state type.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when the type has no state or is internal, a handle is no handle of
    ///   the type or carries a projection or ref, two handles have the same identity, or a state does not fit the state
    ///   schema.
    public convenience init(_ type: GesHandleType, entries: [(handle: GesHandle, state: GesValue)]) throws {
        if !type.hasState { throw GesApiError.invalidArgument("@\(type.name) has no state; a store needs a type with one.") }
        if type.isInternal { throw GesApiError.invalidArgument("@\(type.name) is internal; only its host keeps its entries.") }
        var created: [GesStoreEntry] = []
        created.reserveCapacity(entries.count)
        var ids = Set<GesStore.IdKey>()
        let hashed = Self.hashed(type)
        for (handle, state) in entries {
            guard Self.fits(type, handle), let id = Self.idOf(type, handle) else {
                throw GesApiError.invalidArgument("\(handle) is no handle of @\(type.name).")
            }
            if !handle.projection.isEmpty || !handle.ref.isNothing { throw GesApiError.invalidArgument("\(handle) carries a projection or a ref.") }
            if !ids.insert(GesStore.IdKey(id)).inserted { throw GesApiError.invalidArgument("Two entries are \(handle.withoutVersion()).") }
            guard let normalized = GesHandleStates.normalized(type, state) else {
                throw GesApiError.invalidArgument("The state of \(handle.withoutVersion()) does not fit :\(type.stateName).")
            }
            var identity = handle.withView(.nothing, "")
            if hashed { identity = try identity.withVersion(.bytes(try GesSchemaValues.contentHash(type, state: normalized).bytes)) }
            created.append(GesStoreEntry(id: id, handle: identity, value: normalized, origin: Self.createdOrigin))
        }
        created.sort { Self.idLess($0.id, $1.id) }
        self.init(type, created, [])
    }

    /// Prints the store as a store document of its type (specs/HostRuntime.md#printing-stores), exactly as a host that owns
    /// the entries prints them with ``GameEventScriptHost/printStores(_:format:)``: entries in key order, without fields equal to
    /// their default or computed fields, nested records as Maps. `read(_:roots:files:dependencies:)`
    /// reads the document back to the same entries.
    ///
    /// - Parameter format: The layout options.
    /// - Returns: The store document.
    /// - Throws: ``GesApiError/invalidOperation(_:)`` when the store is a network cache.
    public func text(format: GesDocumentFormat = .init()) throws -> String {
        if view != nil { throw GesApiError.invalidOperation("The store of @\(type.name) is a network cache.") }
        return GesDocumentFormatter.printStores([printed()], format)
    }

    /// Prints stores of several handle types as one store document (specs/HostRuntime.md#printing-stores), as a host
    /// prints the types it owns: the header names every type in the given order, a single type writes its entries at the
    /// root, several types one section each, and a type without entries none.
    ///
    /// - Parameters:
    ///   - stores: The stores, of distinct types, in header and section order.
    ///   - format: The layout options.
    /// - Returns: The store document, or an empty text for no store.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when two stores share a type or a store is a network cache.
    public static func text(_ stores: [GesStore], format: GesDocumentFormat = .init()) throws -> String {
        var printed: [(typeName: String, state: GesResolvedDeclaration?, names: GesSchemaSet.Names?, entries: [(key: String, fields: GesValue)])] = []
        printed.reserveCapacity(stores.count)
        var names = Set<[UInt8]>()
        for store in stores {
            if !names.insert(Array(store.type.name.utf8)).inserted { throw GesApiError.invalidArgument("More than one store of @\(store.type.name).") }
            if store.view != nil { throw GesApiError.invalidArgument("The store of @\(store.type.name) is a network cache.") }
            printed.append(store.printed())
        }
        return GesDocumentFormatter.printStores(printed, format)
    }

    // The type name, state schema, names and printed entries of the store, in key order, as the host prints an owned
    // external type.
    private func printed() -> (typeName: String, state: GesResolvedDeclaration?, names: GesSchemaSet.Names?, entries: [(key: String, fields: GesValue)]) {
        let shape = GesInternalStore(type: type, source: nil, writable: true)
        let written = [Bool](repeating: true, count: shape.fieldCount)
        var fields = [GesValue](repeating: .nothing, count: shape.fieldCount)
        var result: [(key: String, fields: GesValue)] = []
        result.reserveCapacity(entries.count)
        for entry in entries.sorted(by: { GesHandle.compare($0.handle, $1.handle) < 0 }) {
            shape.readState(entry.value, into: &fields, 0)
            result.append((Self.keyText(entry.handle), Self.printedRecord(shape, written, fields)))
        }
        return (type.name, type.resolved.state, type.names, result)
    }

    // Whether a handle has the type's form: its name, a part exactly when the type has one, and an id and part a store
    // document could declare (specs/Documents.md#ids).
    @_spi(Network) public static func fits(_ type: GesHandleType, _ handle: GesHandle) -> Bool {
        if !GesText.scalarEqual(handle.typeName, type.name) || handle.hasPart != (type.part != nil) { return false }
        if let form = type.part == nil ? type.id : type.root?.id, !keyFits(form, handle.id) { return false }
        guard let part = type.part else { return true }
        return keyFits(part, handle.part)
    }

    // Whether a key value lies in its form: a Text of at most its UTF-8 bytes, or an integer Number in its range.
    private static func keyFits(_ form: GesHandleKey, _ value: GesValue) -> Bool {
        if form.isText { return value.valueKind == .text && Int64(value.asText.utf8.count) <= form.maxLength }
        return value.valueKind == .integer && value.asInteger >= form.minimum && value.asInteger <= form.maximum
    }

    // The Map of the written fields that hold a value other than their default; shared with the host's printing.
    static func printedRecord(_ store: GesInternalStore, _ written: [Bool], _ fields: [GesValue]) -> GesValue {
        var keys: [String] = []
        var values: [GesValue] = []
        for field in 0..<fields.count {
            if !written[field] || fields[field].isNothing { continue }
            if store.hasDefaults && fields[field] == store.defaults[field] { continue }
            keys.append(store.fieldName(field))
            values.append(fields[field])
        }
        return .map(keys: keys, values: values)
    }

    // An entry's key as a store document writes it: the handle's text without type and version.
    static func keyText(_ handle: GesHandle) -> String {
        String(handle.withoutVersion().description.unicodeScalars.dropFirst(handle.typeName.unicodeScalars.count + 2))
    }
}
