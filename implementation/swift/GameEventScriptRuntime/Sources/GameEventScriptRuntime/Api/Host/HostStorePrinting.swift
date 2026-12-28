// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GameEventScriptHost {
    /// Prints the entries of handle types the host owns as one store document (specs/HostRuntime.md#printing-stores),
    /// which ``loadStores(_:types:)`` reads back: entries in key order, without fields equal to their default or computed
    /// fields.
    ///
    /// - Parameters:
    ///   - types: The handle type names without `@`, in section order; nil prints the types the host's own storage keeps in
    ///     code-point order of the names, `@Conflict` only while it holds parked conflicts. Types with a native source,
    ///     read-only or writable, and lease types are printed only by naming them.
    ///   - format: The layout options; `blocks` writes the records of state schemas with a block form as blocks.
    /// - Returns: The store document, or an empty text when no type is printed.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `types` names a type twice or a type the host does not own: an
    ///   unknown type, a cache, `@Transaction` or an internal type no loaded Program declares;
    ///   ``GesApiError/invalidOperation(_:)`` when the host is executing a callback, pumping, or has a paused script
    ///   handler; ``GesDocumentError`` with `document.limitExceeded` when ``loadStores(_:types:)`` of this host could not read
    ///   the document back because it exceeds ``storeDocumentLimits`` or nests too deep; a runtime error when a native source
    ///   fails to list or resolve its entries. The host's state is unchanged.
    public func printStores(_ types: [String]? = nil, format: GesDocumentFormat = .init()) throws -> String {
        let names = try printedNames(types, staged: false)
        try requireStoreAccess("print stores")
        let limits = storeDocumentLimits
        operationDepth += 1
        defer { operationDepth -= 1 }
        var writer = try writeNamedStores(names, format, staged: false)
        return try writer.finish(limits)
    }

    // Prints the host's own storage as the running transaction will leave it, for its commit writer.
    func printCommitStores(_ types: [String]?, format: GesDocumentFormat) throws -> String {
        var writer = try writeNamedStores(try printedNames(types, staged: true), format, staged: true)
        return try writer.finish(storeDocumentLimits)
    }

    func printCommitStoresUtf8(_ types: [String]?, format: GesDocumentFormat) throws -> [UInt8] {
        var writer = try writeNamedStores(try printedNames(types, staged: true), format, staged: true)
        return try writer.finishUtf8(storeDocumentLimits)
    }

    // The printed type names in section order: the given ones, or those of the host's own storage in code-point order; staged
    // counts the parked conflicts as the running transaction will leave them.
    private func printedNames(_ types: [String]?, staged: Bool) throws -> [String] {
        if let types {
            var seen = Set<[UInt8]>()
            for name in types where !seen.insert(Array(name.utf8)).inserted {
                throw GesApiError.invalidArgument("The type name \(name) is given twice.")
            }
            return types
        }
        // Only the host's own storage: a load of it and a native source together would write several sources. `@Conflict`
        // always exists, but is printed by default only while it holds parked conflicts.
        let conflicts = storage.conflicts
        let parked = staged ? storage.stagedCount(conflicts) : conflicts.count
        let names = storage.allStores.filter { $0.source == nil && ($0 !== conflicts || parked > 0) }.map(\.type.name).filter { printedFields($0) != nil }
        return names.sorted(by: GesText.scalarLess)
    }

    // Writes committed stores, or with staged those of the host's own storage as the running transaction will leave them, for the
    // caller to finish as a text or as UTF-8 bytes.
    private func writeNamedStores(_ names: [String], _ format: GesDocumentFormat, staged: Bool) throws -> GesStoreDocumentWriter {
        var writer = GesStoreDocumentWriter(typeNames: names, format)
        for name in names {
            guard let written = printedFields(name) else { throw GesApiError.invalidArgument("The host does not own the handle type @\(name).") }
            let store = storage.store(name)!
            if staged && store.source != nil { throw GesApiError.invalidArgument("The host's own storage does not keep the handle type @\(name).") }
            // A type with a state schema writes bare names where its fields read them (specs/Documents.md#type-directed-names).
            let type = handleResolvers[name]!.type
            let state = type.isInternal ? nil : type.resolved.state
            writer.begin(store, written: written, state: state, names: type.names)
            try writeEntries(store, to: &writer, staged: staged)
        }
        return writer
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

    // Writes the entries of a store in key order. A native source lists and resolves its entries as it reads between reports, a read-only one only after
    // its first applied report; an entry it does not list or answers not visible for is left out.
    private func writeEntries(_ store: GesInternalStore, to writer: inout GesStoreDocumentWriter, staged: Bool) throws {
        var fields = [GesValue](repeating: .nothing, count: store.fieldCount)
        guard store.source != nil else {
            // The entries of the running transaction replace the committed ones in the same key order.
            let changed = staged ? storage.stagedEntries(store) : []
            // A commit keeps the text of each entry; every print in the same format and at the same level writes it again.
            let takes = storage.takesTexts(store, writer.format, writer.level, staged: staged)
            var next = 0

            func writeStaged(_ writer: inout GesStoreDocumentWriter) {
                let entry = changed[next]
                next += 1
                guard let fields = entry.fields else { return }
                let kept = storage.rowText(entry.row)
                if kept.text != nil {
                    #if DEBUG
                        check(&writer, entry.key, fields, kept)
                    #endif
                    writer.write(kept)
                } else if takes {
                    storage.setRowText(entry.row, writer.writeKept(entry.key, fields))
                } else {
                    writer.write(entry.key, fields)
                }
            }

            #if DEBUG
                func check(_ writer: inout GesStoreDocumentWriter, _ key: GesHandle, _ current: [GesValue], _ kept: GesEntryText) {
                    if writer.prints(key, current, kept) { return }
                    if let found = storage.staleText { found(key) } else { assertionFailure("The kept text of \(key) is not what the entry prints now.") }
                }
            #endif

            for slot in 0..<store.count {
                let key = store.key(slot)
                var order = 1
                while next < changed.count {
                    order = GesHandle.compare(changed[next].key, key)
                    if order > 0 { break }
                    writeStaged(&writer)
                    if order == 0 { break }
                }
                if order == 0 { continue }
                let kept = takes ? store.text(slot) : .none
                if kept.text != nil {
                    #if DEBUG
                        for field in 0..<fields.count { fields[field] = store.field(slot, field) }
                        check(&writer, key, fields, kept)
                    #endif
                    writer.write(kept)
                    continue
                }
                for field in 0..<fields.count { fields[field] = store.field(slot, field) }
                if takes && staged { store.setText(slot, writer.writeKept(key, fields)) } else { writer.write(key, fields) }
            }
            while next < changed.count { writeStaged(&writer) }
            return
        }

        if store.readOnly && !store.reported { return }
        let binding = handleResolvers[store.type.name]!
        guard let listed = try GesHandleStates.handles(binding, nil) else { return }
        let call = GesHandleResolveCall()
        for handle in listed.sorted(by: { GesHandle.compare($0, $1) < 0 }) {
            let state = try GesHandleStates.resolve(binding, call, handle, nil, 0, modelChecks: modelChecks)
            if state.notVisible { continue }
            store.readState(state.state, into: &fields, 0)
            writer.write(handle, fields)
        }
    }
}
