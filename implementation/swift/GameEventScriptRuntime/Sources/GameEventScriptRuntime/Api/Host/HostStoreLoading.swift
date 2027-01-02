// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GameEventScriptHost {
    // The root path a loaded document is read under; it names the document in diagnostics.
    private static let loadedDocumentPath = "snapshot.gesd"

    /// Replaces the entries of handle types with those of a store document (specs/HostRuntime.md#loading-stores), as one
    /// ordinary transaction: it gets an id and an `@Transaction` entry, commits all types or none, follows the rules of a
    /// block and fires the creation, change and removal sends of the replaced entries.
    ///
    /// - Parameters:
    ///   - document: The text of a store document whose header names the types.
    ///   - types: The handle type names without `@` to replace; nil replaces every type of the header that the host knows.
    ///     Types the list does not name stay untouched.
    /// - Returns: The transaction's id and outcome.
    /// - Throws: ``GesApiError/invalidArgument(_:)`` when `types` names a type twice;
    ///   ``GesApiError/invalidOperation(_:)`` when the host is executing a callback, pumping, or has a paused script
    ///   handler; ``GesStoreError`` when the document cannot be read for the types, for example because it exceeds
    ///   ``storeDocumentLimits``, or its header does not name a requested type, in which case nothing was loaded.
    @discardableResult
    public func loadStores(_ document: String, types: [String]? = nil) throws -> GesStoreLoadResult {
        let limits = storeDocumentLimits
        let names = try loadedTypeNames(document, types, limits)
        try requireStoreAccess("load stores")
        operationDepth += 1
        defer { operationDepth -= 1 }

        // A type the host cannot replace rejects the whole load before the document is read.
        var reason = GesTransactionReason.none
        var handleTypes: [GesHandleType] = []
        var constructors: [String: (GesLinkedProgram, GesBindingSegment.Entry)] = [:]
        for name in names {
            let refusal = loadRefusal(name, &constructors)
            if refusal != .none {
                if reason == .none { reason = refusal }
                continue
            }
            handleTypes.append(handleResolvers[name]!.type)
        }
        if reason != .none { return try commitLoad(nil, reason) }
        // Parked conflicts are read without a constructor, but through the host's builder like every internal type.
        let conflicts = handleTypes.contains { $0 === GesHandleType.conflict }
        let builder = constructors.isEmpty && !conflicts ? nil : InternalStates(self, constructors)
        if let builder {
            // The defaults of an internal store come from its constructor without arguments.
            for type in handleTypes {
                let store = storage.store(type.name)!
                if !type.isInternal || store.hasDefaults { continue }
                guard let defaults = builder.defaults(type) else { return try commitLoad(nil, .fieldRule) }
                store.setDefaults(defaults)
            }
        }
        let path = Self.loadedDocumentPath
        var reading = GesStore.Reading(types: handleTypes, fetch: { _, file in file == path ? document : nil }, dependencies: [:], limits: limits, states: builder, missingRoots: true)
        let read = try reading.stores([GesStoreRoot(name: "", path: path)], nil)
        return try commitLoad(read, .none)
    }

    /// Reads store files as `ges document check --program` does: an internal type of a loaded Program is built by its
    /// record constructor, as ``loadStores(_:types:)`` builds it, and every other type as
    /// ``GesStore/read(_:roots:files:dependencies:limits:)`` reads it,
    /// each file with the host's ``storeDocumentLimits``. The host's state stays unchanged.
    /// - Throws: As ``GesStore/read(_:roots:files:dependencies:limits:)``.
    @_spi(Tool)
    public func readStores(_ types: [GesHandleType], roots: [GesStoreRoot], files: some GesStoreFiles) throws -> [GesStore] {
        var constructors: [String: (GesLinkedProgram, GesBindingSegment.Entry)] = [:]
        for type in types where type.isInternal {
            if let constructor = stateConstructor(type) { constructors[type.name] = constructor }
        }
        return try GesStore.read(types, roots: roots, files: files, limits: storeDocumentLimits, states: constructors.isEmpty ? nil : InternalStates(self, constructors))
    }

    /// The internal handle type that a loaded Program declares under the name, or nil.
    @_spi(Tool)
    public func internalHandleType(_ name: String) -> GesHandleType? {
        guard let type = handleResolvers[name]?.type, type.isInternal else { return nil }
        return type
    }

    /// Whether the name is the state of an internal handle type that a loaded Program declares.
    @_spi(Tool)
    public func isInternalState(_ name: String) -> Bool {
        handleResolvers.values.contains { $0.type.isInternal && GesText.scalarEqual($0.type.stateName, name) }
    }

    // The requested names, or the types of the header the host knows; a header that cannot be read yields none, so that
    // reading reports its error. A requested type the readable header does not name is store.typeNotInHeader.
    private func loadedTypeNames(_ document: String, _ types: [String]?, _ limits: GesDocumentLimits) throws -> [String] {
        let syntax = GesDocumentReader.readStore(document, maximumInputScalars: limits.scalars, maximumItems: limits.items)
        let readable = syntax.isStore && syntax.diagnostic == nil
        guard let types else { return readable ? syntax.typeNames.filter { handleResolvers[$0] != nil } : [] }
        var seen = Set<[UInt8]>()
        for name in types where !seen.insert(Array(name.utf8)).inserted {
            throw GesApiError.invalidArgument("The type name \(name) is given twice.")
        }
        for name in types where readable && !syntax.typeNames.contains(where: { GesText.scalarEqual($0, name) }) {
            let (line, column) = GesDocumentSyntax.location(syntax.bytes, syntax.headerOffset)
            let location = GesSourceLocation(sourceName: Self.loadedDocumentPath, line: line, column: column, moduleName: "")
            let diagnostic = GesStoreDiagnostic(code: GesStoreError.typeNotInHeader, message: "The header does not name @\(name).", location: location, fieldPath: "", other: nil, suggestion: nil)
            throw GesStoreError(diagnostics: [diagnostic])
        }
        return types
    }

    // Loading and printing stores read and replace committed state, so they wait for the host to be idle. A block is open
    // here only while a load stages the entries of a native source, which could call them.
    func requireStoreAccess(_ action: String) throws {
        if callbackDepth > 0 || pumping || starting || executingScript || scriptActive || storage.inBlock {
            throw GesApiError.invalidOperation("A host cannot \(action) from its own callback, while it pumps or while a script handler is paused.")
        }
    }

    // Why a type cannot be loaded: no known store, a cache, a read-only source or the log, or an internal type whose
    // declaring Program is gone. An internal type records its constructor.
    private func loadRefusal(_ name: String, _ constructors: inout [String: (GesLinkedProgram, GesBindingSegment.Entry)]) -> GesTransactionReason {
        guard let binding = handleResolvers[name] else { return .notOwned }
        if binding.type === GesHandleType.transaction { return .readOnly }
        guard let store = storage.store(name) else { return .notOwned }
        if store.readOnly { return .readOnly }
        if !binding.type.isInternal || binding.type === GesHandleType.conflict { return .none }
        guard let constructor = stateConstructor(binding.type) else { return .notOwned }
        constructors[name] = constructor
        return .none
    }

    // The record constructor of an internal type's state in a loaded Program that declares the type.
    func stateConstructor(_ type: GesHandleType) -> (GesLinkedProgram, GesBindingSegment.Entry)? {
        for instance in instances.values.sorted(by: { $0.registrationID < $1.registrationID }) {
            let linked = instance.linked
            let program = linked.program
            let declares = program.bindings.contains { $0.kind == .storeType && program.stringConstants[Int($0.name)] == type.name }
            if declares, let constructor = linked.recordsByName[type.stateName] { return (linked, constructor) }
        }
        return nil
    }

    // Runs the load's transaction: each read type is replaced by its entries, or the block is rejected with `reason`.
    private func commitLoad(_ read: [GesStore]?, _ reason: GesTransactionReason) throws -> GesStoreLoadResult {
        storage.begin()
        storage.beginLoad()
        let id: Int64
        do {
            try stageLoad(read, reason)
            id = try storage.commit(context.runtimeObserver, vm)
        } catch {
            // A fatal error leaves nothing of the load behind.
            storage.discard()
            throw error
        }
        if !storage.events.isEmpty { fireStoreWatchers() }
        return GesStoreLoadResult(transactionId: id, reason: storage.log.outcome(id) ?? .none, orphans: orphans(read ?? []))
    }

    private func stageLoad(_ read: [GesStore]?, _ reason: GesTransactionReason) throws {
        if reason != .none { storage.reject(reason) }
        for loaded in read ?? [] {
            if storage.rejected { break }
            let store = storage.store(loaded.type.name)!
            if try !shadowSource(store) { break }
            storage.replace(store)
            for entry in loaded.entries {
                let row = storage.upsert(store, entry.handle.withoutVersion())
                if !storage.readRecord(row, entry.value) {
                    storage.reject(.typeMismatch)
                    break
                }
            }
        }
    }

    // The entries the load would leave without their root, each with its position in the document that holds it.
    private func orphans(_ read: [GesStore]) -> [GesStoreOrphan] {
        if storage.orphans.isEmpty { return [] }
        var positions: [GesHandle: GesSourceLocation] = [:]
        for store in read {
            for entry in store.entries { positions[entry.handle.withoutVersion()] = entry.origin }
        }
        return storage.orphans.map { GesStoreOrphan(handle: $0, origin: positions[$0]) }
    }

    // Loads every entry of a writable native source into its shadow, so the commit hands the source what changed; a
    // source that does not list or resolve its entries rejects the load, while a fatal error it throws goes through.
    private func shadowSource(_ store: GesInternalStore) throws -> Bool {
        if store.source == nil { return true }
        do {
            let binding = handleResolvers[store.type.name]!
            guard let handles = try GesHandleStates.handles(binding, nil) else {
                storage.reject(.sourceFailed)
                return false
            }
            let call = GesHandleResolveCall()
            var states: [(handle: GesHandle, state: GesValue)] = []
            for handle in handles where !storage.hasRow(store, handle) {
                let state = try GesHandleStates.resolve(binding, call, handle, nil, 0, modelChecks: modelChecks)
                if state.notVisible {
                    storage.reject(.sourceFailed)
                    return false
                }
                states.append((handle, state.state))
            }
            // In key order each entry goes to the end, whatever order the source lists them in; the first answer of a handle counts.
            let order = states.indices.sorted { left, right in
                let compared = GesHandle.compare(states[left].handle, states[right].handle)
                return compared == 0 ? left < right : compared < 0
            }
            for index in order { storage.shadow(store, states[index].handle, states[index].state) }
            return true
        } catch  where GesHandleStates.isSourceFailure(error) {
            storage.reject(.sourceFailed)
            return false
        }
    }

    // Builds the state of an internal entry with its type's record constructor, which applies defaults, clamps and
    // computes fields, as a write in a block does.
    private final class InternalStates: GesInternalStates {
        private unowned let host: GameEventScriptHost
        private let constructors: [String: (GesLinkedProgram, GesBindingSegment.Entry)]

        init(_ host: GameEventScriptHost, _ constructors: [String: (GesLinkedProgram, GesBindingSegment.Entry)]) {
            self.host = host
            self.constructors = constructors
        }

        func defaults(_ type: GesHandleType) -> GesValue? {
            let (program, constructor) = constructors[type.name]!
            if case .success(let state) = construct(program, constructor, [GesValue](repeating: .nothing, count: constructor.argumentNames.count)) { return state }
            return nil
        }

        func build(_ type: GesHandleType, _ written: GesValue) -> Result<GesValue, GesInternalStateFailure> {
            if type === GesHandleType.conflict { return Self.buildConflict(written) }
            let (program, constructor) = constructors[type.name]!
            let map = written.asMap!
            let strings = program.program.stringConstants
            let names = constructor.argumentNames.map { strings[Int($0)] }

            // Computed fields are no constructor arguments, so a document never writes them.
            for index in 0..<map.textCount {
                let key = map.keyStorage[index]
                if names.contains(where: { GesText.scalarEqual($0, key) }) { continue }
                return .failure(GesInternalStateFailure(field: key, code: GesSchemaDocumentCheck.unknownField, message: "The state :\(type.stateName) of @\(type.name) has no written field \(key)."))
            }
            let arguments = names.map { map.get($0) ?? .nothing }
            let state: GesValue
            switch construct(program, constructor, arguments) {
            case .success(let value): state = value
            case .failure(let failure): return .failure(GesInternalStateFailure(field: nil, code: failure.diagnostic.code, message: failure.diagnostic.message))
            }

            // A field rule turned a written value into nothing.
            let built = state.asMap!
            for index in names.indices where !arguments[index].isNothing && (built.get(names[index])?.isNothing ?? true) {
                return .failure(GesInternalStateFailure(field: names[index], code: GesSchemaRules.outOfRange, message: "The field \(names[index]) of :\(type.stateName) breaks its rule."))
            }
            return .success(state)
        }

        // A parked conflict: its author and transaction are integral Numbers, its other fields Texts, each one optional.
        private static func buildConflict(_ written: GesValue) -> Result<GesValue, GesInternalStateFailure> {
            let map = written.asMap!
            let names = GesInternalStore.conflictFields
            var values = [GesValue](repeating: .nothing, count: names.count)
            for index in map.keyStorage.indices {
                let name = map.keyStorage[index]
                guard index < map.textCount, let slot = names.firstIndex(where: { GesText.scalarEqual($0, name) }) else {
                    return .failure(GesInternalStateFailure(field: name, code: GesSchemaDocumentCheck.unknownField, message: "A parked conflict has no field \(name)."))
                }
                let value = map.value(at: index)
                let number = name == "author" || name == "transaction"
                let fits = number ? value.valueKind == .integer && value.unit == .none : value.valueKind == .text
                if !fits {
                    return .failure(
                        GesInternalStateFailure(field: name, code: GesSchemaDocumentCheck.fieldType, message: "The field \(name) of a parked conflict is \(number ? "an integral :Number" : "a :Text").")
                    )
                }
                values[slot] = value
            }
            return .success(.record(typeName: GesHandleType.conflictTypeName, fields: GesValueMap(canonicalKeys: names, values: values)))
        }

        private func construct(_ program: GesLinkedProgram, _ constructor: GesBindingSegment.Entry, _ arguments: [GesValue]) -> Result<GesValue, GesRuntimeError> {
            let context: GesContext = host.context
            let boundary = context.beginHandler()
            defer { _ = context.endBoundary(boundary) }
            return host.vm!.construct(program, entry: Int(constructor.entryAddress), arguments: arguments, context: context)
        }
    }
}

/// The outcome of ``GameEventScriptHost/loadStores(_:types:)``: the id of its transaction and why it was rejected.
public struct GesStoreLoadResult: Sendable, Hashable {
    /// The id of the load's transaction, which `@Transaction` lists.
    public let transactionId: Int64

    /// Why the load was rejected, or ``GesTransactionReason/none`` when it was committed.
    public let reason: GesTransactionReason

    /// Whether the load was committed.
    public var isCommitted: Bool { reason == .none }

    /// Every entry the load would have left without its root, in handle order, when ``reason`` is
    /// ``GesTransactionReason/missingRoot``; empty otherwise (specs/HostRuntime.md#loading-stores).
    public let orphans: [GesStoreOrphan]
}

/// An entry that a rejected load would have left without its root: one of the document, or one the host keeps.
public struct GesStoreOrphan: Sendable, Hashable {
    /// The handle of the entry, without a version.
    public let handle: GesHandle

    /// The position of the entry's key in the loaded document, as ``GesStoreEntry/origin`` gives it; nil for an entry of the
    /// host's storage that the document does not hold.
    public let origin: GesSourceLocation?
}
