// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GameEventScriptHost {
    /// Prints the entries of handle types the host owns as one store document (specs/HostRuntime.md#printing-stores),
    /// which ``loadStores(_:types:)`` reads back: entries in key order, without fields equal to their default or computed
    /// fields.
    ///
    /// - Parameter types: The handle type names without `@`, in section order; nil prints every type the host owns in
    ///   code-point order of the names, `@Conflict` only while it holds parked conflicts.
    /// - Returns: The store document, or an empty text when no type is printed.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `types` names a type twice or a type the host does not own: an
    ///   unknown type, a cache, `@Transaction` or an internal type no loaded Program declares;
    ///   ``GesApiError/invalidOperation(_:)`` when the host is executing a callback, pumping, or has a paused script
    ///   handler; a runtime error when a native source fails to list or resolve its entries.
    public func printStores(_ types: [String]? = nil) throws -> String {
        var names: [String]
        if let types {
            var seen = Set<[UInt8]>()
            for name in types where !seen.insert(Array(name.utf8)).inserted {
                throw GesApiError.invalidArgument("The type name \(name) is given twice.")
            }
            names = types
        } else {
            // `@Conflict` always exists, but is printed by default only while it holds parked conflicts.
            names = storage.allStores.filter { $0 !== storage.conflicts || $0.count > 0 }.map(\.type.name).filter { printedFields($0) != nil }
            names.sort { $0.unicodeScalars.lexicographicallyPrecedes($1.unicodeScalars) }
        }

        try requireStoreAccess("print stores")
        var stores: [(typeName: String, state: GesResolvedDeclaration?, names: GesSchemaSet.Names?, entries: [(key: String, fields: GesValue)])] = []
        for name in names {
            guard let written = printedFields(name) else { throw GesApiError.invalidArgument("The host does not own the handle type @\(name).") }
            // A type with a state schema writes bare names where its fields read them (specs/Documents.md#type-directed-names).
            let type = handleResolvers[name]!.type
            let state = type.isInternal ? nil : type.resolved.state
            stores.append((name, state, type.names, try printedEntries(storage.store(name)!, written)))
        }
        return GesDocumentFormatter.printStores(stores, GesDocumentFormat())
    }

    // Whether each field of an owned store is written, in its canonical field order: an internal type writes its
    // constructor's arguments, so never a computed field. Nil when the host does not own the type.
    private func printedFields(_ name: String) -> [Bool]? {
        guard let binding = handleResolvers[name], binding.type !== GesHandleType.transaction, let store = storage.store(name) else { return nil }
        // Parked conflicts have no constructor; a document writes all their fields.
        if !binding.type.isInternal || binding.type === GesHandleType.conflict { return [Bool](repeating: true, count: store.fieldCount) }
        guard let (program, constructor) = stateConstructor(binding.type) else { return nil }
        let strings = program.program.stringConstants
        let arguments = Set(constructor.argumentNames.map { Array(strings[Int($0)].unicodeScalars) })
        return (0..<store.fieldCount).map { arguments.contains(Array(store.fieldName($0).unicodeScalars)) }
    }

    // The entries of a store in key order, each its key text and the Map of its written fields that differ from their
    // defaults. A native source lists and resolves its entries as it reads between reports, a read-only one only after
    // its first applied report; an entry it does not list or answers not visible for is left out.
    private func printedEntries(_ store: GesInternalStore, _ written: [Bool]) throws -> [(key: String, fields: GesValue)] {
        var entries: [(key: String, fields: GesValue)] = []
        var fields = [GesValue](repeating: .nothing, count: store.fieldCount)
        guard store.source != nil else {
            for slot in 0..<store.count {
                for field in 0..<fields.count { fields[field] = store.field(slot, field) }
                entries.append((Self.keyText(store.key(slot)), Self.printedRecord(store, written, fields)))
            }
            return entries
        }

        if store.readOnly && !store.reported { return entries }
        let binding = handleResolvers[store.type.name]!
        guard let listed = try GesHandleStates.handles(binding, nil) else { return entries }
        let call = GesHandleResolveCall()
        for handle in listed.sorted(by: { GesHandle.compare($0, $1) < 0 }) {
            let state = try GesHandleStates.resolve(binding, call, handle, nil, 0, modelChecks: modelChecks)
            if state.notVisible { continue }
            store.readState(state.state, into: &fields, 0)
            entries.append((Self.keyText(handle), Self.printedRecord(store, written, fields)))
        }
        return entries
    }

    // The Map of the written fields that hold a value other than their default.
    private static func printedRecord(_ store: GesInternalStore, _ written: [Bool], _ fields: [GesValue]) -> GesValue {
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
    private static func keyText(_ handle: GesHandle) -> String {
        String(handle.withoutVersion().description.unicodeScalars.dropFirst(handle.typeName.unicodeScalars.count + 2))
    }
}
