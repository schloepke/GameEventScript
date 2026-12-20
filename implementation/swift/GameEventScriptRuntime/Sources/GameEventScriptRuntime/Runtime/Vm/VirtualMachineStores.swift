// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private let storeEntryKeys = ["key", "value"]

// Makes a store read of keys, values or entries write an iterator that reads the store lazily, or Nothing, instead of a List.
private let storeIterateFlag: UInt8 = 0x20

// Store reads `@X[:count]`, `@X[:keys]`, `@X[:values]`, `@X[:entries]` and the same of one root's parts `@X(root)`
// (specs/Language.md#stores, specs/HostRuntime.md#stores).
extension GesVirtualMachine {
    enum StoreSelector {
        case count
        case keys
        case values
        case entries
    }

    // Keys of the per-invocation listing cache: the type and the root of the parts, absent for the whole store. Of a resolver
    // with several views each projection has handles of its own, which carry it; of any other the view is empty.
    struct StoreKey: Hashable {
        let type: String
        let root: GesHandle?
        var view = ""
    }

    func clearStoreHandles() {
        if !storeHandles.isEmpty { storeHandles.removeAll(keepingCapacity: true) }
    }

    // The opcode handlers of the eight store reads; with the Iterate flag a read of keys, values or entries writes an
    // iterator that reads the store lazily (specs/Bytecode.md#canonical-opcode-field-map).
    func executeCountStore(_ destination: Int, _ typeText: String) throws { try readStore(destination, typeText, .count, 0) }

    func executeKeysOfStore(_ destination: Int, _ typeText: String, _ flags: UInt8) throws { try readStore(destination, typeText, .keys, flags) }

    func executeValuesOfStore(_ destination: Int, _ typeText: String, _ flags: UInt8) throws { try readStore(destination, typeText, .values, flags) }

    func executeEntriesOfStore(_ destination: Int, _ typeText: String, _ flags: UInt8) throws { try readStore(destination, typeText, .entries, flags) }

    func executeCountParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue) throws { try readStoreParts(destination, typeText, rootValue, .count, 0) }

    func executeKeysOfParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ flags: UInt8) throws { try readStoreParts(destination, typeText, rootValue, .keys, flags) }

    func executeValuesOfParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ flags: UInt8) throws { try readStoreParts(destination, typeText, rootValue, .values, flags) }

    func executeEntriesOfParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ flags: UInt8) throws { try readStoreParts(destination, typeText, rootValue, .entries, flags) }

    func readStore(_ destination: Int, _ typeText: String, _ selector: StoreSelector, _ flags: UInt8) throws {
        guard let (binding, projection) = storeBinding(HandleTypeText(typeText)) else {
            setNothing(destination)
            return
        }

        try readStore(destination, binding, projection, nil, selector, flags)
    }

    func readStoreParts(_ destination: Int, _ typeText: String, _ rootValue: GesValue, _ selector: StoreSelector, _ flags: UInt8) throws {
        // Only a handle of the root type names a root; any other value, like a type without a resolver, reads nothing.
        guard let (binding, projection) = storeBinding(HandleTypeText(typeText)), binding.type.part != nil, let rootType = binding.type.root, let given = rootValue.handleValue, !given.hasPart,
            given.typeName.utf8.elementsEqual(rootType.name.utf8)
        else {
            setNothing(destination)
            return
        }

        try readStore(destination, binding, projection, given.withView(.nothing, ""), selector, flags)
    }

    private func readStore(_ destination: Int, _ binding: GesHandleBinding, _ projection: GesSchema?, _ root: GesHandle?, _ selector: StoreSelector, _ flags: UInt8) throws {
        // A filtered view lists only the objects that pass its rules, which its states tell.
        let filtered = projection?.declaration.isFiltered == true
        if flags & storeIterateFlag == 0 {
            let handles = try listStoreHandles(binding, projection, root, states: filtered || selector == .values || selector == .entries)
            if let projection, let handles { try writeStoreView(destination, binding, projection, handles, selector) } else { try writeStore(destination, binding, handles, selector) }
            return
        }

        // A lazy read takes the handles once, then reads each state when the iteration reaches it; a source that
        // enumerates delivers each state with its handle, unless only the keys are read.
        var iterator: StoreIterator?
        let key = StoreKey(type: binding.type.name, root: root)
        let states = filtered || selector != .keys
        if !binding.hasViews, states || storeEnumerations[key] != nil, storeHandles[key] == nil, let enumeration = try storeEnumeration(binding, root) {
            iterator = StoreIterator(self, binding, projection, selector, nil, enumeration)
        }
        if iterator == nil, let handles = try listStoreHandles(binding, projection, root, states: states) { iterator = StoreIterator(self, binding, projection, selector, handles, nil) }
        if let iterator { setIterator(destination, iterator) } else { setNothing(destination) }
    }

    // The binding of a store's type and the projection it is read through, if any; nil when the host has no resolver of
    // the type or the type no such projection.
    private func storeBinding(_ text: HandleTypeText) -> (GesHandleBinding, GesSchema?)? {
        guard let resolvers = linked!.handleResolvers else { return nil }
        let name = String(decoding: text.text.dropFirst().prefix(text.nameLength), as: UTF8.self)
        guard let binding = resolvers[name] else { return nil }
        if !text.projected { return (binding, nil) }
        guard let projection = binding.type.findProjection(text.projection) else { return nil }
        return (binding, projection)
    }

    // A store read through a projection: the handles carry the view, the states are projected, and a filtered view keeps
    // only the objects that pass its rules.
    private func writeStoreView(_ destination: Int, _ binding: GesHandleBinding, _ projection: GesSchema, _ handles: [GesHandle], _ selector: StoreSelector) throws {
        let filtered = projection.declaration.isFiltered
        if selector == .count && !filtered {
            setInteger(destination, Int64(handles.count))
            return
        }

        let states = filtered || selector != .keys
        if states { _ = try storeStates(binding, handles, binding.hasViews ? projection : nil) }
        var elements: [GesValue] = []
        elements.reserveCapacity(handles.count)
        for handle in handles {
            let state = states ? try storeView(binding, projection, handle).state : GesValue.nothing
            if filtered && state.isNothing { continue }
            elements.append(selector == .count ? .nothing : storeElement(selector, handle.withView(.nothing, projection.name), state))
        }

        if selector == .count { setInteger(destination, Int64(elements.count)) } else { setList(destination, elements) }
    }

    // The state of an object through a projection, narrowed from the full state the invocation read and cached for the
    // view's handle; a resolver with several views answered it itself.
    fileprivate func storeView(_ binding: GesHandleBinding, _ projection: GesSchema, _ handle: GesHandle) throws -> GesHandleState {
        let view = handle.withView(.nothing, projection.name)
        let key = GesHandleStateComparer(view)
        if let known = handleStates[key] { return known }
        let narrowed = try narrowUncharged(binding.type, view, projection, handleStates[GesHandleStateComparer(handle)]!)
        handleStateUsed = true
        handleStates[key] = narrowed
        return narrowed
    }

    private func writeStore(_ destination: Int, _ binding: GesHandleBinding, _ handles: [GesHandle]?, _ selector: StoreSelector) throws {
        guard let handles else {
            setNothing(destination)
            return
        }

        switch selector {
        case .count:
            setInteger(destination, Int64(handles.count))
            return
        case .keys:
            setList(destination, handles.map { .handle($0) })
            return
        case .values, .entries:
            break
        }

        let states = try storeStates(binding, handles, nil)
        if selector == .values {
            setList(destination, states)
            return
        }

        var entries: [GesValue] = []
        entries.reserveCapacity(handles.count)
        for index in 0..<handles.count {
            entries.append(.map(GesValueMap(canonicalKeys: storeEntryKeys, values: [.handle(handles[index]), states[index]])))
        }
        setList(destination, entries)
    }

    // The resolver's handles of the store, or of one root's parts, checked, without version or view and in key order; the
    // first answer of the invocation is reused. A read of states prefers the source's enumeration, a read of keys or the
    // count its listing, which reads no state.
    private func listStoreHandles(_ binding: GesHandleBinding, _ projection: GesSchema?, _ root: GesHandle?, states: Bool) throws -> [GesHandle]? {
        let type = binding.type
        let view = binding.hasViews ? projection?.name ?? "" : ""
        let key = StoreKey(type: type.name, root: root, view: view)
        if let cached = storeHandles[key] { return cached }
        // A running enumeration answers every read of its store, so the invocation lists it once. Several views are only listed.
        var listed = !binding.hasViews && (states || storeEnumerations[key] != nil) ? nil : try GesHandleStates.handles(binding, root, projection: view)
        if listed == nil, !binding.hasViews, let enumeration = try storeEnumeration(binding, root) {
            // An enumerating source lists its handles with their states; draining it caches both.
            let drain = StoreIterator(self, binding, nil, .keys, nil, enumeration)
            defer { drain.close() }
            while try drain.step() != nil {}
            return storeHandles[key]!
        }

        if states && !binding.hasViews { listed = try GesHandleStates.handles(binding, root) }
        var handles: [GesHandle]?
        if let listed {
            let hasPart = type.part != nil
            var checked: [GesHandle] = []
            checked.reserveCapacity(listed.count)
            for handle in listed {
                if !handle.typeName.utf8.elementsEqual(type.name.utf8) || handle.hasPart != hasPart {
                    throw GesHandleStates.invalidHandles(type, "the handle \(handle) of another type")
                }
                if let root, GesHandle.fromWire(typeName: root.typeName, id: handle.id, version: .nothing, part: .nothing, isKeyed: false) != root {
                    throw GesHandleStates.invalidHandles(type, "the handle \(handle) of another root")
                }
                checked.append(handle.withView(.nothing, view))
            }

            checked.sort { GesHandle.compare($0, $1) < 0 }
            for index in checked.indices.dropFirst() where checked[index] == checked[index - 1] {
                throw GesHandleStates.invalidHandles(type, "the handle \(checked[index]) twice")
            }
            handles = checked
        }

        handleStateUsed = true
        storeHandles[key] = .some(handles)
        return handles
    }

    // The full state of the handle at `index`, or of its view with a projection, resolving it with up to storeBatch uncached
    // handles after it in one batch.
    fileprivate func storeState(_ binding: GesHandleBinding, _ handles: [GesHandle], at index: Int, _ projection: GesSchema?) throws -> GesValue {
        if let known = handleStates[GesHandleStateComparer(handles[index])] { return known.state }
        let batch = handleResolveBatch
        do {
            defer { batch.end() }
            var next = index
            while next < handles.count && batch.count < storeBatch {
                if handleStates[GesHandleStateComparer(handles[next])] == nil { addHandleCall(batch, binding, handles[next], projection) }
                next += 1
            }
            try GesHandleStates.resolveMany(binding, batch)
            for call in 0..<batch.count { try cacheCheckedHandleState(binding, batch[call]) }
        }

        return handleStates[GesHandleStateComparer(handles[index])]!.state
    }

    // The state an enumerating source delivered with its handle, checked and normalized like a resolver's answer and
    // cached, unless the invocation already holds one.
    fileprivate func storeStateDelivered(_ binding: GesHandleBinding, _ listed: GesHandle, _ handle: GesHandle, _ state: GesValue) throws -> GesValue {
        if let known = handleStates[GesHandleStateComparer(handle)] { return known.state }
        let batch = handleResolveBatch
        do {
            defer { batch.end() }
            let call = batch.add(handle, binding.type, nil, handleParty)
            if listed.hasVersion { try call.setState(state, version: listed.version) } else { try call.setState(state) }
            try cacheCheckedHandleState(binding, call)
        }

        return handleStates[GesHandleStateComparer(handle)]!.state
    }

    // The full states of the handles, or those of their view with a projection, nothing for a missing or invisible one;
    // uncached ones resolve in one batch.
    private func storeStates(_ binding: GesHandleBinding, _ handles: [GesHandle], _ projection: GesSchema?) throws -> [GesValue] {
        let batch = handleResolveBatch
        do {
            defer { batch.end() }
            for handle in handles where handleStates[GesHandleStateComparer(handle)] == nil {
                addHandleCall(batch, binding, handle, projection)
            }
            if batch.count > 0 {
                try GesHandleStates.resolveMany(binding, batch)
                for index in 0..<batch.count { try cacheCheckedHandleState(binding, batch[index]) }
            }
        }

        return handles.map { handleStates[GesHandleStateComparer($0)]!.state }
    }

    // The enumeration of the store or of one root's parts that runs in the invocation, or a new one when the source
    // enumerates; nil when it does not.
    private func storeEnumeration(_ binding: GesHandleBinding, _ root: GesHandle?) throws -> StoreEnumeration? {
        let key = StoreKey(type: binding.type.name, root: root)
        if let running = storeEnumerations[key] { return running }
        guard let source = try GesHandleStates.enumerate(binding, root) else { return nil }
        let enumeration = StoreEnumeration(self, binding, root, source)
        handleStateUsed = true
        storeEnumerations[key] = enumeration
        return enumeration
    }

    // Ends the running enumerations of one type, whose entries a commit changed: a later read enumerates afresh, and a
    // read still running fails when it needs another entry.
    func endStoreEnumerations(of type: String) {
        if storeEnumerations.isEmpty { return }
        var stale: [StoreEnumeration] = []
        for (key, enumeration) in storeEnumerations where key.type.utf8.elementsEqual(type.utf8) { stale.append(enumeration) }
        for enumeration in stale { enumeration.endChanged() }
    }

    // Ends the enumerations still running when the invocation ends, also after a fault.
    func endStoreEnumerations() {
        if storeEnumerations.isEmpty { return }
        let open = Array(storeEnumerations.values)
        storeEnumerations.removeAll(keepingCapacity: true)
        for enumeration in open { enumeration.end() }
    }
}

private let storeBatch = 32

// The value of one element of a store read: the handle, its state or an entry Map of both.
private func storeElement(_ selector: GesVirtualMachine.StoreSelector, _ handle: GesHandle, _ state: GesValue) -> GesValue {
    switch selector {
    case .keys, .count: return .handle(handle)
    case .values: return state
    case .entries: return .map(GesValueMap(canonicalKeys: storeEntryKeys, values: [.handle(handle), state]))
    }
}

// The lazy iteration of a store read: over the handles the invocation listed, reading each uncached state when it is
// reached together with the next uncached ones, or over the shared enumeration of a source. Iterator steps cannot throw,
// so a fault raises the VM's error, which stops the handler before its next instruction.
private final class StoreIterator: GesIterator {
    private unowned let vm: GesVirtualMachine
    private let binding: GesHandleBinding
    private let projection: GesSchema?
    private let filtered: Bool
    private let selector: GesVirtualMachine.StoreSelector
    private let handles: [GesHandle]?
    private var enumeration: GesVirtualMachine.StoreEnumeration?
    private var index = 0

    init(
        _ vm: GesVirtualMachine,
        _ binding: GesHandleBinding,
        _ projection: GesSchema?,
        _ selector: GesVirtualMachine.StoreSelector,
        _ handles: [GesHandle]?,
        _ enumeration: GesVirtualMachine.StoreEnumeration?
    ) {
        self.vm = vm
        self.binding = binding
        self.projection = projection
        self.filtered = projection?.declaration.isFiltered == true
        self.selector = selector
        self.handles = handles
        self.enumeration = enumeration
        enumeration?.readers += 1
        super.init(patternSequence: false)
    }

    override func next() -> GesValue? {
        do {
            return try step()
        } catch let fault as any GesFatalRuntimeError {
            close()
            vm.raiseError(fault.diagnostic)
        } catch {
            close()
            vm.raiseError("runtime.unhandledFailure", error: error)
        }
        return nil
    }

    func step() throws -> GesValue? {
        while true {
            var handle: GesHandle
            var state: GesValue
            if let handles {
                if index >= handles.count { return nil }
                handle = handles[index]
                state = selector == .keys && !filtered ? GesValue.nothing : try vm.storeState(binding, handles, at: index, binding.hasViews ? projection : nil)
                index += 1
            } else {
                guard let entry = try enumeration?.read(index) else {
                    close()
                    return nil
                }
                (handle, state) = entry
                index += 1
            }

            // Through a projection the state narrows to the view, and a filtered view skips the objects outside it.
            if let projection {
                if selector != .keys || filtered { state = try vm.storeView(binding, projection, handle).state }
                if filtered && state.isNothing { continue }
                handle = handle.withView(.nothing, projection.name)
            }
            return storeElement(selector, handle, state)
        }
    }

    // A read that ends early lets go of the enumeration, which ends with its last reader.
    override func close() {
        if let current = enumeration {
            enumeration = nil
            current.readers -= 1
            if current.readers == 0 { current.end() }
        }
        super.close()
    }
}

extension GesVirtualMachine {
    // A source's enumeration of a store or of one root's parts, read once per invocation and shared by every read of the same
    // type and root while it runs: it checks that the handles ascend strictly in key order, keeps each entry with its checked
    // state and, once complete, records the handles for the invocation. It ends, releasing the source, when it completes,
    // fails, loses its last reader, a commit changes an entry of its type or the invocation ends.
    final class StoreEnumeration {
        private unowned let vm: GesVirtualMachine
        private let binding: GesHandleBinding
        private let root: GesHandle?
        private var handles: [GesHandle] = []
        private var states: [GesValue] = []
        private var source: GesHandleEnumeration?
        private var changed = false
        var readers = 0

        init(_ vm: GesVirtualMachine, _ binding: GesHandleBinding, _ root: GesHandle?, _ source: GesHandleEnumeration) {
            self.vm = vm
            self.binding = binding
            self.root = root
            self.source = source
        }

        // The entry at `index`, enumerating up to it; nil past the last one.
        func read(_ index: Int) throws -> (handle: GesHandle, state: GesValue)? {
            while index >= handles.count {
                if source == nil {
                    if changed {
                        throw GesHandleStates.fault(
                            GesDiagnosticCodes.runtimeHandleResolveFailed,
                            "The store @\(binding.type.name) changed while a read enumerated it.",
                            "@" + binding.type.name
                        )
                    }
                    return nil
                }
                if try !advance() { return nil }
            }
            return (handles[index], states[index])
        }

        private func advance() throws -> Bool {
            do {
                guard let (given, delivered) = try nextEntry() else {
                    vm.handleStateUsed = true
                    vm.storeHandles[StoreKey(type: binding.type.name, root: root)] = .some(handles)
                    end()
                    return false
                }

                let type = binding.type
                if !given.typeName.utf8.elementsEqual(type.name.utf8) || given.hasPart != (type.part != nil) {
                    throw GesHandleStates.invalidHandles(type, "the handle \(given) of another type")
                }
                if let root, GesHandle.fromWire(typeName: root.typeName, id: given.id, version: .nothing, part: .nothing, isKeyed: false) != root {
                    throw GesHandleStates.invalidHandles(type, "the handle \(given) of another root")
                }
                try GesHandleStates.checkListed(type, given)
                let handle = given.withView(.nothing, "")
                if let last = handles.last, GesHandle.compare(last, handle) >= 0 { throw GesHandleStates.invalidHandles(type, "the handle \(handle) out of key order") }
                let state = try vm.storeStateDelivered(binding, given, handle, delivered)
                handles.append(handle)
                states.append(state)
                return true
            } catch {
                // A failed enumeration fails the read; its source is released at once.
                end()
                throw error
            }
        }

        private func nextEntry() throws -> (handle: GesHandle, state: GesValue)? {
            do {
                return try source!.next()
            } catch let fault as any GesFatalRuntimeError {
                throw fault
            } catch {
                throw GesHandleStates.fault(
                    GesDiagnosticCodes.runtimeHandleResolveFailed,
                    "The source of @\(binding.type.name) failed to enumerate.",
                    "@" + binding.type.name,
                    error
                )
            }
        }

        // Ends an enumeration whose type a commit changed: a reader that reaches past the entries already read fails
        // instead of stopping early, also when the source had none left, since an ended source is asked nothing more.
        func endChanged() {
            if source == nil { return }
            changed = true
            end()
        }

        // Releases the source and stops sharing the enumeration; the entries already read stay readable.
        func end() {
            if source == nil { return }
            source = nil
            let key = StoreKey(type: binding.type.name, root: root)
            if vm.storeEnumerations[key] === self { vm.storeEnumerations[key] = nil }
        }
    }
}
